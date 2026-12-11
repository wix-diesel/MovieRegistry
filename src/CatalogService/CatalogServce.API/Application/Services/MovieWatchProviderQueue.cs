using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// 登録時取得のためのプロセス内キュー。有界チャネルを使い、満杯時は投入せずに捨てる。
    /// 捨てられた映画は状態行を持たないため、次回の定期取り込みで最優先の対象になる。
    /// </summary>
    public class MovieWatchProviderQueue : IMovieWatchProviderQueue
    {
        private readonly ILogger<MovieWatchProviderQueue> _logger;
        private readonly Channel<long> _channel;

        public MovieWatchProviderQueue(
            ILogger<MovieWatchProviderQueue> logger,
            IOptions<MovieWatchProviderOptions> options)
        {
            _logger = logger;
            _channel = Channel.CreateBounded<long>(new BoundedChannelOptions(options.Value.NormalizedRegistrationQueueCapacity)
            {
                // TryWrite は満杯時に待機せず false を返す。捨てた映画は通常の取り込みで回収される
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
            });
        }

        /// <inheritdoc />
        public bool TryEnqueue(long movieId)
        {
            if (_channel.Writer.TryWrite(movieId))
            {
                return true;
            }

            _logger.LogInformation(
                "登録時取得のキューが満杯のため、配信情報の即時取得を見送りました。movieId={MovieId}", movieId);
            return false;
        }

        /// <inheritdoc />
        public ValueTask<long> DequeueAsync(CancellationToken cancellationToken)
            => _channel.Reader.ReadAsync(cancellationToken);
    }
}
