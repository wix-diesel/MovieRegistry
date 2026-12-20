using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Cli;

/// <summary>運用担当者の原稿から文書の新版を一件登録する。</summary>
internal static class RegisterDocumentCommand
{
    internal const string Name = "register-document";

    private sealed record Manuscript(string Kind, int Version, string Body, string Changes,
        DateTime PublishedAt, DateTime EffectiveAt, bool RequiresAction);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    /// <summary>HTTP ホストを起動せず、入力の検証後に DB へ接続する。</summary>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 1 || args[0] == "--help")
        {
            Console.WriteLine("使い方: dotnet UserManager.API.dll register-document <原稿.json>");
            return args is ["--help"] ? 0 : 1;
        }

        try
        {
            var document = Parse(await File.ReadAllTextAsync(args[0]));
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = AppContext.BaseDirectory
            });
            builder.Logging.ClearProviders();
            Program.AddDatabase(builder.Services, builder.Configuration);
            using var host = builder.Build();
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
            await InsertAsync(db, document, CancellationToken.None);
            Console.WriteLine($"{document.Kind} 第 {document.Version} 版を登録しました。");
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        catch (JsonException)
        {
            Console.Error.WriteLine("原稿の JSON 形式、必須項目、値の型を確認してください。");
        }
        catch (Exception)
        {
            Console.Error.WriteLine("登録に失敗しました。原稿のパス、DB 接続と登録状況を確認してください。");
        }
        return 1;
    }

    /// <summary>必須項目と文書種別に応じた同意・再確認区分を検証する。</summary>
    internal static DocumentVersion Parse(string json)
    {
        var input = JsonSerializer.Deserialize<Manuscript>(json, Options)
            ?? throw new InvalidDataException("原稿がありません。");
        if (input.Kind is not ("Terms" or "Privacy") || input.Version < 1)
            throw new InvalidDataException("文書種別は Terms または Privacy、版番号は正の整数で指定してください。");
        if (string.IsNullOrWhiteSpace(input.Body) || string.IsNullOrWhiteSpace(input.Changes))
            throw new InvalidDataException("本文と変更点は空欄にできません。");
        if (!input.RequiresAction && (input.Kind == "Terms" || input.Version == 1))
            throw new InvalidDataException("利用規約と初版は同意または確認を必須にしてください。");
        if (input.PublishedAt.Kind != DateTimeKind.Utc || input.EffectiveAt.Kind != DateTimeKind.Utc ||
            input.PublishedAt > input.EffectiveAt)
            throw new InvalidDataException("日時は UTC（末尾 Z）で指定し、公開日時を施行日時以前にしてください。");

        return new DocumentVersion
        {
            Kind = input.Kind, Version = input.Version, Body = input.Body, Changes = input.Changes,
            PublishedAt = input.PublishedAt, EffectiveAt = input.EffectiveAt, RequiresAction = input.RequiresAction
        };
    }

    /// <summary>初版の競合も防ぐため文書単位で排他し、取消済みを含む全版と比較する。</summary>
    internal static async Task InsertAsync(UserDbContext db, DocumentVersion document, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var resource = $"UserManager:DocumentVersions:{document.Kind}";
        await db.Database.ExecuteSqlAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource},
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @result < 0 THROW 51000, N'文書登録の排他を取得できませんでした。', 1;
            """, ct);

        var versions = db.DocumentVersions.Where(d => d.Kind == document.Kind);
        if (document.Version != 1 && !await versions.AnyAsync(ct))
            throw new InvalidDataException("初版は版番号 1 で登録してください。");
        if (await versions.AnyAsync(d => d.Version >= document.Version || d.EffectiveAt >= document.EffectiveAt, ct))
            throw new InvalidDataException("版番号と施行日時はどちらも登録済みの全版より後にしてください。");

        db.DocumentVersions.Add(document);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
