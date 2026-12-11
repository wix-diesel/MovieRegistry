using Google.Apis.Http;

namespace UserManager.API.Infrastructure.Firebase;

internal sealed class FirebaseAdminHttpClientFactory(Func<CreateHttpClientArgs, HttpMessageHandler>? transport = null)
    : HttpClientFactory
{
    protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args)
    {
        // SDK の初期化後に適用し、同じ更新リクエストを SDK 内部で再送しない。
        args.Initializers.Add(SingleAttemptInitializer.Instance);
        return transport?.Invoke(args) ?? base.CreateHandler(args);
    }

    private sealed class SingleAttemptInitializer : IConfigurableHttpClientInitializer
    {
        internal static readonly SingleAttemptInitializer Instance = new();

        /// <summary>HTTP の再試行を無効にする。</summary>
        public void Initialize(ConfigurableHttpClient client)
        {
            client.MessageHandler.NumTries = 1;
        }
    }
}
