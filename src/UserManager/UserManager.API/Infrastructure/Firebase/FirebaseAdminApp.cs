using FirebaseAdmin;
using FirebaseAdmin.Auth;

namespace UserManager.API.Infrastructure.Firebase;

internal sealed class FirebaseAdminApp : IDisposable
{
    private readonly FirebaseApp _app;

    internal FirebaseAdminApp(FirebaseAdminSettings settings)
    {
        FirebaseApp? app = null;
        try
        {
            app = FirebaseApp.Create(new AppOptions
            {
                ProjectId = settings.ProjectId,
                Credential = FirebaseCredentialLoader.Load(settings),
                HttpClientFactory = new FirebaseAdminHttpClientFactory()
            }, $"usermanager-{Guid.NewGuid():N}");
            Auth = FirebaseAuth.GetAuth(app);
            _app = app;
        }
        catch (Exception)
        {
            app?.Delete();
            throw new InvalidOperationException("Firebase管理SDKを初期化できませんでした。");
        }
    }

    internal FirebaseAuth Auth { get; }
    internal FirebaseApp App => _app;

    /// <summary>ホスト停止時に所有する名前付きSDKインスタンスを解放する。</summary>
    public void Dispose() => _app.Delete();
}
