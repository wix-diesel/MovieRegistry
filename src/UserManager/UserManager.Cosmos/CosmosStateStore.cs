using System.Diagnostics.Metrics;
using Microsoft.Azure.Cosmos;

namespace UserManager.Cosmos;

/// <summary>UserManager の単一論理パーティションに対する点読みとトランザクションの実行境界。</summary>
public sealed class CosmosStateStore
{
    private const string PartitionValue = "global";
    private static readonly PartitionKey Partition = new(PartitionValue);
    private static readonly Meter Meter = new("MovieRegistry.UserManager.Cosmos");
    private static readonly Counter<double> RequestUnits = Meter.CreateCounter<double>("usermanager.cosmos.request_charge", "RU");
    private static readonly TimeSpan OperationBudget = TimeSpan.FromSeconds(5);
    private readonly Container container;

    /// <summary>共有クライアントから UserManager の業務コンテナを選ぶ。</summary>
    public CosmosStateStore(CosmosClient client)
        : this(client.GetContainer("user-manager", "state"))
    {
    }

    internal CosmosStateStore(Container container) => this.container = container;

    /// <summary>確定済みの項目を ID で点読みし、競合検出に使う ETag を含めて返す。</summary>
    public async Task<ItemResponse<T>> ReadAsync<T>(string id, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        try
        {
            var result = await container.ReadItemAsync<T>(id, Partition, cancellationToken: budget.Token);
            RecordCharge(result.RequestCharge, "read", (int)result.StatusCode);
            return result;
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "read", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB の点読みが期限を超過しました。");
        }
    }

    /// <summary>業務パーティションのバッチを生成する。読み取りに依存する更新は ETag を指定する。</summary>
    public TransactionalBatch CreateBatch() => container.CreateTransactionalBatch(Partition);

    /// <summary>バッチの結果を返す。応答喪失・タイムアウト後の再試行前には受付を照合する。</summary>
    public async Task<TransactionalBatchResponse> ExecuteAsync(TransactionalBatch batch, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        try
        {
            var result = await batch.ExecuteAsync(budget.Token);
            RecordCharge(result.RequestCharge, "batch", (int)result.StatusCode);
            return result;
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "batch", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB のバッチ応答が期限を超過しました。確定結果を受付で照合してください。");
        }
    }

    private static void RecordCharge(double charge, string operation, int status) =>
        RequestUnits.Add(charge, new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("status_code", status));
}
