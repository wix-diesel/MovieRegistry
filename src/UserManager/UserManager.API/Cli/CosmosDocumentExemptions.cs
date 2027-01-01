using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Cli;

internal static class CosmosDocumentExemptions
{
    internal static async Task<(InitialDocumentExemptionRun Run, bool Applied)> ApplyAsync(
        UserDataSession db, int expectedCount, CancellationToken ct)
    {
        var existing = await ReadRunAsync(db, ct);
        if (existing is not null)
        {
            if (existing.UserCount != expectedCount)
                throw new InvalidDataException("件数には初回実行時に照合したユーザー数を指定してください。");
            await VerifyCountsAsync(db, existing.UserCount, ct);
            return (existing, false);
        }

        var (ids, preparation) = await PrepareAsync(db, expectedCount, ct);
        foreach (var chunk in ids.Chunk(40))
        {
            await using var batch = await db.BeginAsync(ct);
            if (await ReadRunAsync(db, ct) is not null)
                break;

            await RequireBeforeFirstEditionsAsync(db, ct);
            foreach (var id in chunk)
            {
                await StageExemptionAsync(db, id, "Terms", ct);
                await StageExemptionAsync(db, id, "Privacy", ct);
            }
            await batch.CommitAsync(ct);
            db.Clear();
        }

        await using var transaction = await db.BeginAsync(ct);
        if (await ReadRunAsync(db, ct) is { } completed)
            return (completed, false);

        await RequireBeforeFirstEditionsAsync(db, ct);
        if (await UserSetHashAsync(db, expectedCount, ct) != preparation.UserSetHash)
            throw new InvalidDataException("準備開始後に免除対象のユーザーが変わりました。");
        await VerifyCountsAsync(db, expectedCount, ct, ids);
        var run = new InitialDocumentExemptionRun
        {
            CapturedAt = preparation.CapturedAt, UserCount = expectedCount,
            TermsCount = expectedCount, PrivacyCount = expectedCount
        };
        db.Add(run);
        await transaction.CommitAsync(ct);
        return (run, true);
    }

    private static async Task<(Guid[] Ids, InitialExemptionPreparation Preparation)> PrepareAsync(
        UserDataSession db, int expectedCount, CancellationToken ct)
    {
        await using var transaction = await db.BeginAsync(ct);
        await RequireBeforeFirstEditionsAsync(db, ct);
        var ids = await ReadUsersAsync(db, expectedCount, ct);
        var hash = Hash(ids);
        var existing = await db.FindAsync("exemption-preparation:1", (InitialExemptionPreparation _) => true, ct);
        if (existing is not null)
        {
            if (existing.UserSetHash != hash)
                throw new InvalidDataException("準備開始後に免除対象のユーザーが変わりました。");
            return (ids, existing);
        }

        if (await db.InitialDocumentExemptions.AnyAsync(_ => true, ct))
            throw new InvalidDataException("準備・確定の記録がない初版免除が存在します。");

        var preparation = new InitialExemptionPreparation(hash, await db.UtcNowAsync(ct));
        db.Add(preparation);
        await transaction.CommitAsync(ct);
        db.Clear();
        return (ids, preparation);
    }

    private static Task<InitialDocumentExemptionRun?> ReadRunAsync(UserDataSession db, CancellationToken ct) =>
        db.FindAsync("exemption-run:1", (InitialDocumentExemptionRun r) => r.Id == 1, ct, track: false);

    private static async Task RequireBeforeFirstEditionsAsync(UserDataSession db, CancellationToken ct)
    {
        var terms = await db.FindAsync(UserDataKeys.Document("Terms", 1),
            (DocumentVersion d) => d.Kind == "Terms" && d.Version == 1, ct, track: false);
        var privacy = await db.FindAsync(UserDataKeys.Document("Privacy", 1),
            (DocumentVersion d) => d.Kind == "Privacy" && d.Version == 1, ct, track: false);
        var now = await db.UtcNowAsync(ct);
        if (terms is not { CancelledAt: null } || privacy is not { CancelledAt: null } ||
            terms.EffectiveAt <= now || privacy.EffectiveAt <= now)
            throw new InvalidDataException("未取消の両初版を登録し、施行前に初版免除を実行してください。");
        db.RequireBefore(terms.EffectiveAt < privacy.EffectiveAt ? terms.EffectiveAt : privacy.EffectiveAt);
    }

    private static async Task StageExemptionAsync(UserDataSession db, Guid id, string kind, CancellationToken ct)
    {
        if (await db.FindAsync(UserDataKeys.Exemption(id, kind),
                (InitialDocumentExemption e) => e.UserId == id && e.Kind == kind, ct, track: false) is null)
            db.Add(new InitialDocumentExemption { UserId = id, Kind = kind, Version = 1 });
    }

    private static async Task<Guid[]> ReadUsersAsync(UserDataSession db, int count, CancellationToken ct)
    {
        var users = await db.QueryAsync((User _) => true, ct);
        if (users.Count != count)
            throw new InvalidDataException("切替時のユーザー件数が指定と一致しません。");
        return users.Select(u => u.UserId).Order().ToArray();
    }

    private static async Task<string> UserSetHashAsync(UserDataSession db, int count, CancellationToken ct) =>
        Hash(await ReadUsersAsync(db, count, ct));

    private static string Hash(Guid[] ids) => UserDataKeys.Hash(ids.Select(id => id.ToString("D")).ToArray());

    private static async Task VerifyCountsAsync(UserDataSession db, int count, CancellationToken ct, Guid[]? targets = null)
    {
        var exemptions = await db.QueryAsync((InitialDocumentExemption _) => true, ct);
        var terms = exemptions.Where(e => e is { Kind: "Terms", Version: 1 }).Select(e => e.UserId).ToHashSet();
        var privacy = exemptions.Where(e => e is { Kind: "Privacy", Version: 1 }).Select(e => e.UserId).ToHashSet();
        if (terms.Count != count || exemptions.Count != count * 2L || !terms.SetEquals(privacy) ||
            (targets is not null && !terms.SetEquals(targets)))
            throw new InvalidDataException("両文書の免除対象が一致しません。");
    }
}
