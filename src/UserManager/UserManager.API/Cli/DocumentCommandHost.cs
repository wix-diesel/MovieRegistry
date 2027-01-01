namespace UserManager.API.Cli;

/// <summary>文書の運用コマンドで共通の接続設定を使用する。</summary>
internal static class DocumentCommandHost
{
    /// <summary>HTTP サーバーを起動せずに文書用のホストを構築する。</summary>
    internal static IHost Build()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Logging.ClearProviders();
        Program.AddCosmosDatabase(builder.Services, builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(_ => Program.CreateBlobServiceClient(builder.Configuration));
        Program.AddDocumentMarkdownStorage(builder.Services, builder.Configuration);
        return builder.Build();
    }
}
