using System.Data.Common;
using DotNext;
using Microsoft.EntityFrameworkCore;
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
public sealed class DocumentStatusService(UserDbContext db)
{
    /// <summary>内部ユーザー ID がない場合は未登録者として判定する。</summary>
    public async Task<Result<DocumentStatusSnapshot>> GetAsync(Guid? userId, CancellationToken ct)
    {
        try
        {
            var now = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
            var revisions = await db.DocumentVersions
                .Select(d => new Revision(d.Kind, d.Version, d.PublishedAt, d.EffectiveAt, d.CancelledAt, d.RequiresAction))
                .ToListAsync(ct);

            List<Coverage> history = [];
            if (userId is Guid id)
            {
                var actions = db.DocumentActions.Where(a => a.UserId == id).Select(a => new { a.Kind, a.Version });
                var exemptions = db.InitialDocumentExemptions.Where(e => e.UserId == id).Select(e => new { e.Kind, e.Version });
                history = await actions.Concat(exemptions)
                    .GroupBy(d => d.Kind)
                    .Select(g => new Coverage(g.Key, g.Max(d => d.Version)))
                    .ToListAsync(ct);
            }

            return Result.FromValue(Evaluate(DateTime.SpecifyKind(now, DateTimeKind.Utc), revisions, history));
        }
        catch (DbException error)
        {
            return Result.FromException<DocumentStatusSnapshot>(error);
        }
    }

    internal sealed record Revision(string Kind, int Version, DateTime PublishedAt, DateTime EffectiveAt,
        DateTime? CancelledAt, bool RequiresAction);

    internal sealed record Coverage(string Kind, int Version);

    internal static DocumentStatusSnapshot Evaluate(DateTime now, IEnumerable<Revision> revisions,
        IReadOnlyCollection<Coverage> history)
    {
        var active = revisions.Where(d => d.CancelledAt is null).ToArray();
        var current = active.Where(d => d.PublishedAt <= now && d.EffectiveAt <= now).ToLookup(d => d.Kind);

        DocumentStatus Resolve(string kind)
        {
            var latest = current[kind].Max(d => (int?)d.Version);
            if (latest is null)
                return new(null, DocumentActionStatus.Unavailable);

            var covered = history.Where(h => h.Kind == kind).Max(h => (int?)h.Version) ?? 0;
            var required = current[kind].Any(d => d.Version > covered && d.RequiresAction);
            return new(latest, required ? DocumentActionStatus.Required : DocumentActionStatus.NotRequired);
        }

        // 公開前の版も次回の再判定に含める。公開日時は必ず施行日時以前となる。
        var next = active.Where(d => d.EffectiveAt > now).Min(d => (DateTime?)d.EffectiveAt);
        return new(now, Resolve("Terms"), Resolve("Privacy"),
            next.HasValue ? DateTime.SpecifyKind(next.Value, DateTimeKind.Utc) : null);
    }
}
