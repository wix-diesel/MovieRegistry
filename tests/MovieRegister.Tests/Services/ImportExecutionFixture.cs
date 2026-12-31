using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MovieRegistry.Import.API.Application.Background;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegister.Tests.Services;

internal static class ImportExecutionFixture
{
    internal static MovieImportBackgroundService CreateWorker(IMovieImportQueue queue, IImportTaskRepository repository,
        IServiceScopeFactory scopes, IPayloadFileStorage storage, ImportPayloadCleanupService cleanup,
        IOptions<ImportMaintenanceOptions>? options = null, TimeProvider? time = null) =>
        new(queue, repository, new ImportJobExecutor(repository, scopes, storage, cleanup, time ?? TimeProvider.System,
            NullLogger<ImportJobExecutor>.Instance), NullLogger<MovieImportBackgroundService>.Instance,
            options ?? Microsoft.Extensions.Options.Options.Create(new ImportMaintenanceOptions()), time ?? TimeProvider.System);

    internal static ImportJobDispatch CreateDispatch(IImportTaskRepository repository, IMovieImportQueue queue) =>
        new(repository, new LocalImportJobLauncher(queue), NullLogger<ImportJobDispatch>.Instance);

    internal static IServiceCollection WithImportAuthorization(this IServiceCollection services, IImportTaskRepository repository)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["M2MClients:UserAuthorization:Instance"] = "https://login.microsoftonline.com/",
            ["M2MClients:UserAuthorization:BaseUrl"] = "https://usermanager.example.test/internal/v1/authorization/",
            ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["M2MClients:UserAuthorization:ClientSecret"] = "fixture-only",
            ["M2MClients:UserAuthorization:Scope"] = "api://authorization/.default"
        }).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(x => x.EnvironmentName).Returns("Testing");
        services.AddUserAuthorizationClient(config, environment.Object);
        services.AddHttpClient("UserAuthorization")
            .ConfigurePrimaryHttpMessageHandler(() => new AllowedAuthorizationTransport())
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear());
        services.AddSingleton(repository);
        services.AddScoped<ImportExecutionContext>();
        services.AddTransient<ImportExecutionAuthorization>();
        return services;
    }

    private sealed class AllowedAuthorizationTransport : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new AuthorizationCheckDecision(true, AuthorizationCheckContract.Allowed, 1, Guid.NewGuid()))
            });
    }
}
