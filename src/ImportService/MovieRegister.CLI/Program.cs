using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MovieRegister.Application;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegister;

internal class Program
{
	private static async Task<int> Main(string[] args)
	{
		var builder = Host.CreateApplicationBuilder(args);
		builder.Configuration
			.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
			.AddEnvironmentVariables(prefix: "MOVIEREGISTER_");

		builder.Services.Configure<TmdbOptions>(builder.Configuration.GetSection("Tmdb"));
		builder.Services.Configure<ImageRegistrationOptions>(builder.Configuration.GetSection("ImageRegistration"));
		builder.Services.Configure<ImageDownloadLimitsOptions>(builder.Configuration.GetSection("ImageDownloadLimits"));

		builder.Services.AddHttpClient<TmdbApiClient>((sp, client) =>
		{
			var options = sp.GetRequiredService<IOptions<TmdbOptions>>().Value;
			client.BaseAddress = new Uri(options.BaseUrl);
		});

		builder.Services.AddMovieRegisterCatalogClient(builder.Configuration, builder.Environment);

		// 画像ダウンロード用 HTTP クライアント
		builder.Services.Configure<ImageDownloadSecurityOptions>(builder.Configuration.GetSection("ImageDownloadSecurity"));
		builder.Services.AddHttpClient<IImageDownloader, HttpImageDownloader>()
			.ConfigurePrimaryHttpMessageHandler(sp => new SafeImageDownloadHandler(sp.GetRequiredService<IOptions<ImageDownloadSecurityOptions>>()));

		builder.Services.AddSingleton<IExternalMovieDataProvider, TmdbMovieDataProvider>();
		builder.Services.AddSingleton<IMovieRegistrationOrchestrator, MovieRegistrationOrchestrator>();
		builder.Services.AddSingleton<MovieRegistrationApplication>();

		using var host = builder.Build();
		using var scope = host.Services.CreateScope();
		var app = scope.ServiceProvider.GetRequiredService<MovieRegistrationApplication>();
		using var cts = new CancellationTokenSource();
		ConsoleCancelEventHandler? handler = null;
		handler = (_, eventArgs) =>
		{
			eventArgs.Cancel = true;
			cts.Cancel();
		};
		Console.CancelKeyPress += handler;

		try
		{
			return await app.RunAsync(args, cts.Token);
		}
		finally
		{
			if (handler is not null)
			{
				Console.CancelKeyPress -= handler;
			}
		}
	}
}
