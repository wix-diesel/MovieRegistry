namespace UserManager.API.Cli;

/// <summary>文書の運用コマンドで共通の DB 接続設定を使用する。</summary>
internal static class DocumentCommandHost
{
    /// <summary>HTTP サーバーを起動せずに DB 用のホストを構築する。</summary>
    internal static IHost Build()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Logging.ClearProviders();
        Program.AddDatabase(builder.Services, builder.Configuration);
        return builder.Build();
    }
}
