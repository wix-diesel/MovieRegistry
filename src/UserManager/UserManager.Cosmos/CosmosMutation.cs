namespace UserManager.Cosmos;

// 保存済みの版に条件を付け、期限付きの確定でも同じ項目を操作する。
internal sealed record CosmosMutation(string Action, string Id, object? Item = null, string? ETag = null,
    bool Reservation = false);
