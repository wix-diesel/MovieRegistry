using System.Data.Common;
using System.Diagnostics;
using DotNext;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Interfaces;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>文書ごとの対応要否。</summary>
public enum DocumentActionStatus
{
    /// <summary>現行版を特定できない。</summary>
    Unavailable,
    /// <summary>現行版への対応が必要。</summary>
    Required,
    /// <summary>追加の対応は不要。</summary>
    NotRequired
}

/// <summary>文書の現行版と対応要否。</summary>
public sealed record DocumentStatus(int? CurrentVersion, DocumentActionStatus Status);

/// <summary>同一時点での両文書の判定と、最も早い次回施行日時（UTC）。</summary>
public sealed record DocumentStatusSnapshot(DateTime EvaluatedAt, DocumentStatus Terms,
    DocumentStatus Privacy, DateTime? NextEffectiveAt);

/// <summary>利用規約とプライバシーポリシーの対応要否を取得する。</summary>
public sealed class DocumentStatusService(UserDataSession db, IUserIdentityRepository identities)
{
    internal async Task<DocumentAuthorizationStatus> CheckAuthorizationAsync(Guid userId, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = DocumentAuthorizationStatus.Unavailable;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var status = await GetAsync(userId, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            if (!status.IsSuccessful ||
                status.Value.Terms.Status == DocumentActionStatus.Unavailable ||
                status.Value.Privacy.Status == DocumentActionStatus.Unavailable)
                return DocumentAuthorizationStatus.Unavailable;

            outcome = status.Value.Terms.Status == DocumentActionStatus.Required ||
                status.Value.Privacy.Status == DocumentActionStatus.Required
                ? DocumentAuthorizationStatus.ActionRequired : DocumentAuthorizationStatus.Allowed;
            return outcome;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return DocumentAuthorizationStatus.Unavailable;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                DocumentMonitoring.RecordAuthorization(started, outcome);
        }
    }

    /// <summary>内部ユーザー ID がない場合は未登録者として判定する。</summary>
    public async Task<Result<DocumentStatusSnapshot>> GetAsync(Guid? userId, CancellationToken ct)
    {
        try
        {
            return Result.FromValue(await db.ReadConsistentAsync(async () =>
            {
                var revisions = await ReadRevisionsAsync(includeChanges: false, ct);
                List<Coverage> history = [];
                if (userId is Guid id)
                {
                    var actions = await db.QueryAsync((DocumentAction a) => a.UserId == id, ct);
                    var exemptions = await ReadExemptionsAsync(id, ct);
                    history.AddRange(actions.Select(a => new Coverage(a.Kind, a.Version)));
                    history.AddRange(exemptions.Select(e => new Coverage(e.Kind, e.Version)));
                }

                return Evaluate(await db.UtcNowAsync(ct), revisions, history);
            }, ct));
        }
        catch (Exception error) when (error is DbException or TimeoutException or InvalidOperationException)
        {
            return Result.FromException<DocumentStatusSnapshot>(error);
        }
    }

    /// <summary>検証済みの発行者と UID で本人を解決し、文書対応状況と履歴を読み取る。</summary>
    public async Task<Result<UserDocumentStatusDto?>> GetForUserAsync(string issuer, string uid, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        var token = budget.Token;
        try
        {
            return await db.ReadConsistentAsync(ReadAsync, token);

            async Task<Result<UserDocumentStatusDto?>> ReadAsync()
            {
                var identity = await identities.GetActiveFirebaseAsync(issuer, uid, token);
                if (identity is null)
                    return Result.FromValue<UserDocumentStatusDto?>(null);

                var now = await db.UtcNowAsync(token);
                var revisions = await ReadRevisionsAsync(includeChanges: true, token);
                var actions = await db.QueryAsync((DocumentAction a) => a.UserId == identity.UserId && a.ActedAt <= now, token);
                var exemptions = await ReadExemptionsAsync(identity.UserId, token);
                token.ThrowIfCancellationRequested();

                var history = actions.Select(a => new Coverage(a.Kind, a.Version))
                    .Concat(exemptions.Select(e => new Coverage(e.Kind, e.Version))).ToArray();
                var snapshot = Evaluate(now, revisions, history);
                if (snapshot.Terms.CurrentVersion is not int termsVersion || snapshot.Privacy.CurrentVersion is not int privacyVersion)
                    return Result.FromException<UserDocumentStatusDto?>(new InvalidOperationException("施行済みの現行版がありません。"));

                var terms = Describe("Terms", termsVersion, snapshot.Terms.Status);
                var privacy = Describe("Privacy", privacyVersion, snapshot.Privacy.Status);
                return Result.FromValue<UserDocumentStatusDto?>(new(now, snapshot.NextEffectiveAt,
                    GetRequiredActions(snapshot), [terms, privacy]));

                UserDocumentDto Describe(string kind, int version, DocumentActionStatus status)
                {
                    var lastAction = actions.Where(a => a.Kind == kind)
                        .OrderByDescending(a => a.ActedAt).ThenByDescending(a => a.Version).FirstOrDefault();
                    var exemption = exemptions.SingleOrDefault(e => e.Kind == kind);
                    var covered = CoveredVersion(kind, history);
                    DocumentChangeDto[] changes = [];
                    if (status == DocumentActionStatus.Required)
                    {
                        changes = revisions.Where(r => r.Kind == kind && r.Version > covered && IsEffective(r, now))
                            .OrderBy(r => r.Version).Select(r => new DocumentChangeDto(r.Version, r.Changes)).ToArray();
                    }
                    return new(kind, status.ToString(), version, ToLastAction(lastAction), exemption?.Version, changes);
                }
            }
        }
        catch (Exception error) when (error is DbException or TimeoutException or InvalidOperationException ||
                                      error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            return Result.FromException<UserDocumentStatusDto?>(error);
        }
    }

    /// <summary>判定結果から、現行版に対して必要な操作だけを取り出す。</summary>
    internal static IReadOnlyList<RequiredDocumentActionDto> GetRequiredActions(DocumentStatusSnapshot snapshot)
    {
        List<RequiredDocumentActionDto> required = [];
        if (snapshot.Terms.Status == DocumentActionStatus.Required && snapshot.Terms.CurrentVersion is int termsVersion)
            required.Add(new("Terms", termsVersion, "Agree"));
        if (snapshot.Privacy.Status == DocumentActionStatus.Required && snapshot.Privacy.CurrentVersion is int privacyVersion)
            required.Add(new("Privacy", privacyVersion, "Acknowledge"));
        return required;
    }

    private async Task<List<InitialDocumentExemption>> ReadExemptionsAsync(Guid id, CancellationToken ct)
    {
        if (db is CosmosUserDataSession && await db.FindAsync("exemption-run:1",
                (InitialDocumentExemptionRun r) => r.Id == 1, ct, track: false) is null)
            return [];
        return await db.QueryAsync((InitialDocumentExemption e) => e.UserId == id, ct);
    }

    private async Task<List<Revision>> ReadRevisionsAsync(bool includeChanges, CancellationToken ct) =>
        (await db.QueryAsync((DocumentVersion _) => true, ct))
            .Select(d => new Revision(d.Kind, d.Version, d.PublishedAt, d.EffectiveAt, d.CancelledAt,
                d.RequiresAction, includeChanges ? d.Changes : "")).ToList();

    private static LastDocumentActionDto? ToLastAction(DocumentAction? action) =>
        action is null ? null : new(action.Version, action.Action, DateTime.SpecifyKind(action.ActedAt, DateTimeKind.Utc));

    internal sealed record Revision(string Kind, int Version, DateTime PublishedAt, DateTime EffectiveAt,
        DateTime? CancelledAt, bool RequiresAction, string Changes = "");

    internal sealed record Coverage(string Kind, int Version);

    internal static DocumentStatusSnapshot Evaluate(DateTime now, IReadOnlyCollection<Revision> revisions,
        IReadOnlyCollection<Coverage> history)
    {
        var current = revisions.Where(d => IsEffective(d, now)).ToLookup(d => d.Kind);

        DocumentStatus Resolve(string kind)
        {
            var latest = current[kind].Max(d => (int?)d.Version);
            if (latest is null)
                return new(null, DocumentActionStatus.Unavailable);

            var covered = CoveredVersion(kind, history);
            var required = current[kind].Any(d => d.Version > covered && d.RequiresAction);
            return new(latest, required ? DocumentActionStatus.Required : DocumentActionStatus.NotRequired);
        }

        // 公開前の版も次回の再判定に含める。公開日時は必ず施行日時以前となる。
        var next = revisions.Where(d => d.CancelledAt is null && d.EffectiveAt > now).Min(d => (DateTime?)d.EffectiveAt);
        return new(now, Resolve("Terms"), Resolve("Privacy"),
            next.HasValue ? DateTime.SpecifyKind(next.Value, DateTimeKind.Utc) : null);
    }

    private static int CoveredVersion(string kind, IEnumerable<Coverage> history) =>
        history.Where(h => h.Kind == kind).Max(h => (int?)h.Version) ?? 0;

    private static bool IsEffective(Revision revision, DateTime now) =>
        revision.CancelledAt is null && revision.PublishedAt <= now && revision.EffectiveAt <= now;
}
