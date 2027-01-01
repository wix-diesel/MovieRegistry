using UserManager.Cosmos;

namespace UserManager.API.Cli;

internal static class InitializeCosmosEmulatorCommand
{
    internal const string Name = "initialize-cosmos-emulator";

    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("使い方: dotnet UserManager.API.dll initialize-cosmos-emulator");
            return 0;
        }
        try
        {
            var builder = Host.CreateApplicationBuilder();
            if (args.Length != 0 || !builder.Environment.IsDevelopment())
                throw new InvalidOperationException();
            var endpoint = new Uri(builder.Configuration["Cosmos:Endpoint"] ?? "");
            var path = builder.Configuration["Cosmos:EmulatorCertificatePath"] ?? "";
            using var client = UserManagerCosmosClient.CreateEmulator(endpoint, path);
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var db = await client.CreateDatabaseIfNotExistsAsync("user-manager", cancellationToken: budget.Token);
            await db.Database.CreateContainerIfNotExistsAsync("state", "/pk", cancellationToken: budget.Token);
            Console.WriteLine("Cosmos DB Emulator の user-manager/state を確認しました。");
            return 0;
        }
        catch
        {
            Console.Error.WriteLine("Emulator を初期化できません。開発環境のエンドポイントと証明書を確認してください。");
            return 1;
        }
    }
}
