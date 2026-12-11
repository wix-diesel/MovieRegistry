using DotNext;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;

namespace MovieCollector.Tests.Controllers;

/// <summary>映画の放送予定の動作を検証します。</summary>
public class MovieBroadcastsControllerTests
{
    /// <summary>通常閲覧と管理用の閲覧・更新に別のポリシーを指定する。</summary>
    [Theory]
    [InlineData(nameof(MovieBroadcastsController.GetUpcoming), FirebaseHumanDefaults.ReaderPolicy)]
    [InlineData(nameof(MovieBroadcastsController.Create), FirebaseHumanDefaults.WriterCurrentPolicy)]
    [InlineData(nameof(MovieBroadcastsController.GetForManagement), FirebaseHumanDefaults.WriterCurrentPolicy)]
    [InlineData(nameof(MovieBroadcastsController.Import), FirebaseHumanDefaults.WriterCurrentPolicy)]
    [InlineData(nameof(MovieBroadcastsController.Update), FirebaseHumanDefaults.WriterCurrentPolicy)]
    [InlineData(nameof(MovieBroadcastsController.Delete), FirebaseHumanDefaults.WriterCurrentPolicy)]
    public void BroadcastsDeclareReaderAndCurrentWriterPolicies(string method, string policy)
    {
        var attributes = typeof(MovieBroadcastsController).GetMethod(method)!.GetCustomAttributes(typeof(AuthorizeAttribute), true);
        attributes.Cast<AuthorizeAttribute>().Should().ContainSingle(x => x.Policy == policy);
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 取得の成功と見つからない場合のHTTP応答を返す()
    {
        var service = new Mock<IMovieBroadcastService>();
        service.Setup(s => s.GetUpcomingAsync(1, default)).ReturnsAsync(Result.FromValue(new MovieBroadcastListDto()));
        service.Setup(s => s.GetUpcomingAsync(2, default)).ReturnsAsync(Result.FromException<MovieBroadcastListDto>(new KeyNotFoundException("映画がありません")));
        var controller = new MovieBroadcastsController(service.Object);
        (await controller.GetUpcoming(1, default)).Result.Should().BeOfType<OkObjectResult>();
        (await controller.GetUpcoming(2, default)).Result.Should().BeOfType<NotFoundObjectResult>();
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 不正な登録は400を返し正常な登録は201を返す()
    {
        var service = new Mock<IMovieBroadcastService>();
        var input = new MovieBroadcastWriteDto();
        service.Setup(s => s.CreateAsync(1, input, default)).ReturnsAsync(Result.FromException<MovieBroadcastDto>(new ArgumentException("入力が不正")));
        var controller = new MovieBroadcastsController(service.Object);
        (await controller.Create(1, input, default)).Result.Should().BeOfType<BadRequestObjectResult>();
        service.Setup(s => s.CreateAsync(1, input, default)).ReturnsAsync(Result.FromValue(new MovieBroadcastDto { Id = 3, MovieId = 1 }));
        (await controller.Create(1, input, default)).Result.Should().BeOfType<CreatedAtActionResult>();
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 更新削除と予期しないエラーの応答を返す()
    {
        var service = new Mock<IMovieBroadcastService>();
        var input = new MovieBroadcastWriteDto();
        service.Setup(s => s.UpdateAsync(1, 3, input, default)).ReturnsAsync(Result.FromValue(new MovieBroadcastDto { Id = 3 }));
        service.Setup(s => s.DeleteAsync(1, 3, default)).ReturnsAsync(Result.FromValue(true));
        var controller = new MovieBroadcastsController(service.Object);
        (await controller.Update(1, 3, input, default)).Result.Should().BeOfType<OkObjectResult>();
        (await controller.Delete(1, 3, default)).Should().BeOfType<NoContentResult>();
        service.Setup(s => s.DeleteAsync(1, 3, default)).ReturnsAsync(Result.FromException<bool>(new InvalidOperationException("内部エラー")));
        var error = await controller.Delete(1, 3, default);
        error.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(500);
    }
    /// <summary>管理用取得と一括登録の成功・入力エラー・不明映画の応答を確認します。</summary>
    [Fact]
    public async Task 管理用APIの結果を適切なHTTP応答に変換する()
    {
        var service = new Mock<IMovieBroadcastService>();
        var input = new MovieBroadcastImportDto();
        var controller = new MovieBroadcastsController(service.Object);
        service.Setup(s => s.GetForManagementAsync(1, default)).ReturnsAsync(Result.FromValue(new List<MovieBroadcastDto>()));
        (await controller.GetForManagement(1, default)).Result.Should().BeOfType<OkObjectResult>();
        service.Setup(s => s.GetForManagementAsync(2, default)).ReturnsAsync(Result.FromException<List<MovieBroadcastDto>>(new KeyNotFoundException()));
        (await controller.GetForManagement(2, default)).Result.Should().BeOfType<NotFoundObjectResult>();
        service.Setup(s => s.ImportAsync(input, default)).ReturnsAsync(Result.FromValue(new MovieBroadcastImportResultDto { ImportedCount = 2 }));
        (await controller.Import(input, default)).Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<MovieBroadcastImportResultDto>().Which.ImportedCount.Should().Be(2);
        service.Setup(s => s.ImportAsync(input, default)).ReturnsAsync(Result.FromException<MovieBroadcastImportResultDto>(new ArgumentException("不正な入力")));
        (await controller.Import(input, default)).Result.Should().BeOfType<BadRequestObjectResult>();
        service.Setup(s => s.ImportAsync(input, default)).ReturnsAsync(Result.FromException<MovieBroadcastImportResultDto>(new KeyNotFoundException("映画IDがありません")));
        (await controller.Import(input, default)).Result.Should().BeOfType<NotFoundObjectResult>();
    }
}

