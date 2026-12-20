using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Cli;

/// <summary>指定した文書の施行前の版を取り消す。</summary>
internal static class CancelDocumentCommand
{
    internal const string Name = "cancel-document";

    /// <summary>文書種別と版番号を検証し、取消結果を終了コードで返す。</summary>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 2 || args[0] is not ("Terms" or "Privacy") ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            Console.WriteLine("使い方: dotnet UserManager.API.dll cancel-document <Terms|Privacy> <版番号>");
            return args is ["--help"] ? 0 : 1;
        }

        try
        {
            using var host = DocumentCommandHost.Build();
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
            if (!await CancelAsync(db, args[0], version, CancellationToken.None))
            {
                Console.Error.WriteLine("指定した版が存在しないか、施行済みまたは取消済みです。");
                return 1;
            }

            Console.WriteLine($"{args[0]} 第 {version} 版を取り消しました。");
            return 0;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("取消に失敗しました。DB 接続と取消状況を確認してください。");
            return 1;
        }
    }

    /// <summary>DB の UTC 時刻を一度だけ取得し、施行前の判定と取消日時の記録に使用する。</summary>
    internal static async Task<bool> CancelAsync(UserDbContext db, string kind, int version, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, kind, ct);
        var count = await db.Database.ExecuteSqlAsync($"""
            DECLARE @now datetime2(7) = SYSUTCDATETIME();
            UPDATE [DocumentVersions]
            SET [CancelledAt] = @now
            WHERE [Kind] = {kind} AND [Version] = {version}
                AND [CancelledAt] IS NULL AND @now < [EffectiveAt];
            """, ct);
        await transaction.CommitAsync(ct);
        return count == 1;
    }
}
