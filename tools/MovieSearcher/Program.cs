using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MovieSearcher.Application;
using MovieSearcher.Strategies;
using MovieSearcher.Tmdb;

namespace MovieSearcher;

internal class Program
{
	private static async Task<int> Main(string[] args)
	{
		var builder = Host.CreateApplicationBuilder(args);
		builder.Configuration
			.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
			.AddEnvironmentVariables(prefix: "MOVIESEARCHER_");

		builder.Services.Configure<TmdbOptions>(builder.Configuration.GetSection("Tmdb"));

		builder.Services.AddHttpClient<ITmdbSearchApiClient, TmdbSearchApiClient>((sp, client) =>
		{
			var options = sp.GetRequiredService<IOptions<TmdbOptions>>().Value;
			client.BaseAddress = new Uri(options.BaseUrl);
		});

		builder.Services.AddSingleton<IMovieSearchStrategy, TmdbMovieSearchStrategy>();
		builder.Services.AddSingleton<IMovieOutputStrategy, CsvConsoleOutputStrategy>();
		builder.Services.AddSingleton<MovieSearcherApplication>();

		using var host = builder.Build();
		using var scope = host.Services.CreateScope();
		var app = scope.ServiceProvider.GetRequiredService<MovieSearcherApplication>();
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
