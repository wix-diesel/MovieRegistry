using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegister.Tests.Services;

/// <summary>入力とタスクの一体保存、および保存結果に応じたキュー投入を検証します。</summary>
public sealed class MovieImportApplicationServiceEnqueueTests
{
    private static readonly ImportTaskRequester Requester = new(
        ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
    private readonly Mock<IImportTaskRepository> _repository = new();
    private readonly Mock<IMovieImportQueue> _queue = new();
    private readonly MovieImportApplicationService _service;

    /// <summary>受付サービスを構成します。</summary>
    public MovieImportApplicationServiceEnqueueTests()
    {
        _service = new MovieImportApplicationService(Mock.Of<IMovieRegistrationOrchestrator>(),
            _repository.Object, NullLogger<MovieImportApplicationService>.Instance,
            ImportExecutionFixture.CreateDispatch(_repository.Object, _queue.Object));
        _repository.Setup(r => r.TryReserveLaunchAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    /// <summary>各形式の入力と重複処理モード、受付時の所有者が同時に保存されます。</summary>
    [Theory]
    [InlineData("csv", ExternalContentType.Movie)]
    [InlineData("csv", ExternalContentType.Tv)]
    [InlineData("plaintext", ExternalContentType.Movie)]
    [InlineData("plaintext", ExternalContentType.Tv)]
    [InlineData("json", null)]
    public async Task EnqueueSavesTaskAndInputTogether(string type, ExternalContentType? contentType)
    {
        ImportTask? stored = null;
        byte[]? json = null;
        _repository.Setup(r => r.CreateAsync(It.IsAny<ImportTask>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ImportTask task, byte[] payload, CancellationToken _) =>
            {
                stored = task;
                json = payload;
                return task;
            });

        var result = type switch
        {
            "csv" => await _service.EnqueueCsvImportAsync("TMDB ID\n1399", ExternalProvider.Tmdb, Requester,
                DuplicateHandlingMode.Update, CancellationToken.None, contentType),
            "plaintext" => await _service.EnqueuePlainTextImportAsync("1399", ExternalProvider.Tmdb, Requester,
                DuplicateHandlingMode.Update, CancellationToken.None, contentType),
            _ => await _service.EnqueueJsonImportAsync([new MovieImportDto { Title = "テスト映画" }], Requester,
                DuplicateHandlingMode.Update, CancellationToken.None)
        };

        result.IsSuccessful.Should().BeTrue();
        stored.Should().NotBeNull();
        stored!.TaskId.Should().Be(result.Value);
        stored.PayloadFilePath.Should().BeEmpty();
        stored.RequestedByAppUserId.Should().Be(Requester.AppUserId);
        stored.RequestedClaimsVersion.Should().Be(Requester.ClaimsVersion);
        using var payload = JsonDocument.Parse(json!);
        payload.RootElement.GetProperty("type").GetString().Should().Be(type);
        payload.RootElement.GetProperty("contentType").GetString().Should().Be(contentType?.ToString());
        payload.RootElement.GetProperty("duplicateMode").GetString().Should().Be("Update");
        _queue.Verify(q => q.Enqueue(result.Value), Times.Once);
    }

    /// <summary>保存に失敗したタスクはキューへ投入しません。</summary>
    [Fact]
    public async Task EnqueueDoesNotQueueWhenSaveFails()
    {
        _repository.Setup(r => r.CreateAsync(It.IsAny<ImportTask>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB 書き込みエラー"));

        var result = await _service.EnqueuePlainTextImportAsync("1399", ExternalProvider.Tmdb,
            Requester, DuplicateHandlingMode.Skip, CancellationToken.None);

        result.Error.Should().BeOfType<InvalidOperationException>();
        _queue.Verify(q => q.Enqueue(It.IsAny<Guid>()), Times.Never);
    }

    /// <summary>上限を超える入力は保存もキュー投入も行いません。</summary>
    [Fact]
    public async Task EnqueueRejectsOversizedSerializedInput()
    {
        var result = await _service.EnqueuePlainTextImportAsync(new string('1', MovieImportApplicationService.MaxPayloadBytes),
            ExternalProvider.Tmdb, Requester, DuplicateHandlingMode.Skip, CancellationToken.None);

        result.Error.Should().BeOfType<ImportPayloadTooLargeException>();
        _repository.VerifyNoOtherCalls();
        _queue.VerifyNoOtherCalls();
    }
}
