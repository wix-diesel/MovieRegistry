using System.Diagnostics.Metrics;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Linq;

namespace UserManager.Cosmos;

/// <summary>UserManager の単一論理パーティションに対する点読みとトランザクションの実行境界。</summary>
public sealed class CosmosStateStore
{
    private const string PartitionValue = "global";
    private static readonly PartitionKey Partition = new(PartitionValue);
    /// <summary>リクエストの RU を記録するメーター名。</summary>
    public const string MeterName = "MovieRegistry.UserManager.Cosmos";
    private static readonly Meter Meter = new(MeterName);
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

    /// <summary>業務パーティションに限定してクエリを実行する。</summary>
    public async Task<List<T>> QueryAsync<T>(Func<IQueryable<T>, IQueryable<T>> filter, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        using var iterator = filter(container.GetItemLinqQueryable<T>(
            requestOptions: new QueryRequestOptions { PartitionKey = Partition },
            linqSerializerOptions: new CosmosLinqSerializerOptions { PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase })).ToFeedIterator();
        List<T> results = [];
        try
        {
            while (iterator.HasMoreResults)
            {
                var page = await iterator.ReadNextAsync(budget.Token);
                RecordCharge(page.RequestCharge, "query", (int)page.StatusCode);
                results.AddRange(page);
            }
            return results;
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "query", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB のクエリが期限を超過しました。");
        }
    }

    internal async Task<int> CountAsync<T>(Func<IQueryable<T>, IQueryable<T>> filter, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        try
        {
            var response = await filter(container.GetItemLinqQueryable<T>(
                requestOptions: new QueryRequestOptions { PartitionKey = Partition },
                linqSerializerOptions: new CosmosLinqSerializerOptions { PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase }))
                .CountAsync(budget.Token);
            RecordCharge(response.RequestCharge, "count", (int)response.StatusCode);
            return response.Resource;
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "count", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB の件数取得が期限を超過しました。");
        }
    }

    internal bool UseServerDeadlines { get; init; }

    internal async Task<IReadOnlyList<string?>> ExecuteBeforeAsync(DateTime deadline, IReadOnlyList<CosmosMutation> mutations,
        CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        try
        {
            var response = await container.Scripts.ExecuteStoredProcedureAsync<string?[]>("commit-before", Partition,
                [deadline, mutations], cancellationToken: budget.Token);
            RecordCharge(response.RequestCharge, "script", (int)response.StatusCode);
            return response.Resource;
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "script", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB の期限付き書き込みの結果を確認できませんでした。");
        }
    }

    internal async Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OperationBudget);
        using var iterator = container.GetItemQueryIterator<DateTime>("SELECT VALUE GetCurrentDateTime()",
            requestOptions: new QueryRequestOptions { PartitionKey = Partition });
        try
        {
            var page = await iterator.ReadNextAsync(budget.Token);
            RecordCharge(page.RequestCharge, "clock", (int)page.StatusCode);
            return page.Single().ToUniversalTime();
        }
        catch (CosmosException ex)
        {
            RecordCharge(ex.RequestCharge, "clock", (int)ex.StatusCode);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            throw new TimeoutException("Cosmos DB の UTC 時刻を確認できませんでした。");
        }
    }

    private static void RecordCharge(double charge, string operation, int status) =>
        RequestUnits.Add(charge, new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("status_code", status));
}
