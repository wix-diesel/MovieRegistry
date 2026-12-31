using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Cli;

namespace MovieRegister.Tests.Services;

/// <summary>単発モードの入力と起動処理の構成を検証する。</summary>
public sealed class ImportJobLauncherTests
{
    private static readonly Guid TaskId = Guid.Parse("5a65603b-8674-4d42-ab2b-3041cb841415");

    /// <summary>環境設定に合うランチャーを選び、Azure では保守ワーカーを登録しない。</summary>
    [Theory]
    [InlineData("Local", true)]
    [InlineData("AzureContainerAppsJob", false)]
    public void ExecutionModeSelectsLauncherAndWorker(string mode, bool local)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ImportJob:ExecutionMode"] = mode,
            ["ImportJob:Azure:SubscriptionId"] = TaskId.ToString(),
            ["ImportJob:Azure:ResourceGroupName"] = "fixture-group",
            ["ImportJob:Azure:JobName"] = "fixture-job"
        }).Build();
        var services = new ServiceCollection();
        services.AddImportJobLaunching(configuration, new HostingEnvironment { EnvironmentName = Environments.Production }, true);
        using var provider = services.BuildServiceProvider();
        Assert.Equal(local, provider.GetRequiredService<IImportJobLauncher>() is LocalImportJobLauncher);
        Assert.Equal(local, services.Any(service => service.ImplementationType == typeof(MovieImportBackgroundService)));
        Assert.Equal(local, provider.GetService<IMovieImportQueue>() is not null);
    }

    /// <summary>本番では実行方式と Azure の接続先を必須にする。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("AzureContainerAppsJob")]
    public void ProductionRejectsMissingOrInvalidSettings(string? mode)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ImportJob:ExecutionMode"] = mode
        }).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddImportJobLaunching(
            configuration, new HostingEnvironment { EnvironmentName = Environments.Production }, true));
    }

    /// <summary>起動 API が受け付ける項目だけを送り、コンテナー設定とシークレット参照を保持する。</summary>
    [Theory]
    [InlineData(HttpStatusCode.OK, true, false, false)]
    [InlineData(HttpStatusCode.Accepted, true, false, true)]
    [InlineData(HttpStatusCode.Forbidden, false, false, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false, true, true)]
    public async Task AzurePostsExecutionTemplateOnce(HttpStatusCode status, bool success, bool unknown, bool hasInitContainers)
    {
        var transport = new ArmTransport(status, hasInitContainers);
        using var client = new HttpClient(transport) { BaseAddress = new Uri("https://management.azure.com") };
        var identity = new Mock<TokenCredential>();
        identity.Setup(credential => credential.GetTokenAsync(It.Is<TokenRequestContext>(scope =>
                scope.Scopes.SequenceEqual(new[] { "https://management.azure.com/.default" })), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccessToken("fixture", DateTimeOffset.UtcNow.AddMinutes(5)));
        var launcher = new AzureImportJobLauncher(client, identity.Object,
            new ImportJobAzureSettings("/subscriptions/fixture/resourceGroups/group/providers/Microsoft.App/jobs/import"));

        var result = await launcher.LaunchAsync(TaskId, CancellationToken.None);

        Assert.Equal(success, result.IsSuccessful);
        if (!success)
            Assert.Equal(unknown, Assert.IsType<ImportJobLaunchException>(result.Error).OutcomeUnknown);
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal(HttpMethod.Get, transport.Requests[0]);
        Assert.Equal(HttpMethod.Post, transport.Requests[1]);
        var expected = JsonNode.Parse(ArmTransport.Template)!.AsObject();
        expected.Remove("volumes");
        if (!hasInitContainers)
            expected.Remove("initContainers");
        expected["containers"]![0]!["args"]![2] = TaskId.ToString("D");
        Assert.True(JsonNode.DeepEquals(expected, transport.Body));
    }

    /// <summary>単発実行では空の GUID と余分な引数を拒否する。</summary>
    [Theory]
    [InlineData("5a65603b-8674-4d42-ab2b-3041cb841415", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    [InlineData("other", false)]
    public void CliAcceptsOnlyOneTaskId(string id, bool valid)
    {
        Assert.Equal(valid, ImportJobCommand.TryParse(["--task-id", id], out _));
        Assert.False(ImportJobCommand.TryParse(["--task-id", id, "--extra"], out _));
    }

    /// <summary>レート制限、恒久エラー、接続障害を区別する。</summary>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(null, true)]
    public void RetryableFailuresAreClassified(HttpStatusCode? status, bool expected) =>
        Assert.Equal(expected, ImportRetryableException.IsTransient(new HttpRequestException(null, null, status)));

    private sealed class ArmTransport(HttpStatusCode status, bool hasInitContainers) : HttpMessageHandler
    {
        internal const string Template = """
            {"containers":[{"name":"import","image":"registry.invalid/import:fixture",
            "args":["import","--task-id","00000000-0000-0000-0000-000000000000"],
            "env":[{"name":"DB","secretRef":"sql"}],"resources":{"cpu":0.5,"memory":"1Gi"}}],
            "initContainers":[{"name":"prepare","image":"registry.invalid/init:fixture"}],"volumes":null}
            """;
        internal JsonNode? Body { get; private set; }
        internal List<HttpMethod> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("?api-version=2025-07-01", request.RequestUri?.Query);
            Requests.Add(request.Method);
            if (request.Method == HttpMethod.Get)
            {
                var template = JsonNode.Parse(Template)!;
                if (!hasInitContainers)
                    template["initContainers"] = null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { properties = new { template } })
                };
            }
            Assert.EndsWith("/jobs/import/start", request.RequestUri?.AbsolutePath);
            Body = await request.Content!.ReadFromJsonAsync<JsonNode>(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }

    private sealed class HostingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "fixture";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
