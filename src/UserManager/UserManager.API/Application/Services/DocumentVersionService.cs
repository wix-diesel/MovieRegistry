using System.Data.Common;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>公開済み文書の指定版。日時はすべて UTC。</summary>
public sealed record DocumentVersionDto(string Kind, int Version, string Body, string Changes,
    DateTime PublishedAt, DateTime EffectiveAt, DateTime? CancelledAt, bool RequiresAction);

/// <summary>施行や取消の状態にかかわらず公開済みの版を取得する。</summary>
public sealed class DocumentVersionService(UserDbContext db)
{
    /// <summary>未公開の版は存在しない版と同様に扱う。</summary>
    public async Task<Result<DocumentVersionDto?>> GetAsync(string kind, int version, CancellationToken ct)
    {
        try
        {
            var document = await db.DocumentVersions
                .FromSql($"SELECT * FROM [DocumentVersions] WHERE [PublishedAt] <= SYSUTCDATETIME()")
                .AsNoTracking()
                .SingleOrDefaultAsync(d => d.Kind == kind && d.Version == version, ct);

            return Result.FromValue<DocumentVersionDto?>(document is null ? null : new(
                document.Kind, document.Version, document.Body, document.Changes,
                DateTime.SpecifyKind(document.PublishedAt, DateTimeKind.Utc),
                DateTime.SpecifyKind(document.EffectiveAt, DateTimeKind.Utc),
                document.CancelledAt is DateTime cancelled ? DateTime.SpecifyKind(cancelled, DateTimeKind.Utc) : null,
                document.RequiresAction));
        }
        catch (DbException error)
        {
            return Result.FromException<DocumentVersionDto?>(error);
        }
    }
}
