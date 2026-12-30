using System.Text.Json;
using Azure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Cli;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書登録コマンドの原稿検証と排他制御を検証する。</summary>
public sealed class RegisterDocumentCommandTests
{
    private const string Input = """
        {"kind":"Privacy","version":1,"changes":"変更点","requiresAction":true,
         "publishedAt":"2027-01-01T00:00:00Z","effectiveAt":"2027-01-02T00:00:00Z"}
        """;

    /// <summary>空欄、不正な日時、初版と規約の通知のみ指定を拒否する。</summary>
    [Theory]
    [InlineData("変更点", " ")]
    [InlineData("Privacy", "Other")]
    [InlineData("true", "false")]
    [InlineData("true", "false", true)]
    [InlineData("01-01", "01-03")]
    [InlineData("00Z", "00")]
    public void InvalidManuscriptIsRejected(string from, string to, bool terms = false)
    {
        var json = Input.Replace(from, to);
        if (terms)
            json = json.Replace("Privacy", "Terms").Replace(":1,", ":2,");
        Assert.Throws<InvalidDataException>(() => RegisterDocumentCommand.Parse(json));
    }

    /// <summary>通知のみを選べる改定でも区分の省略を許可しない。</summary>
    [Fact]
    public void ActionFlagMustBeExplicit()
    {
        var revision = Input.Replace(":1,", ":2,");
        Assert.Throws<JsonException>(() => RegisterDocumentCommand.Parse(revision.Replace("\"requiresAction\":true,", "")));
        Assert.False(RegisterDocumentCommand.Parse(revision.Replace("true", "false")).RequiresAction);
    }

    /// <summary>本文を埋め込んだ従来の JSON は新版登録に使用できない。</summary>
    [Fact]
    public void InlineBodyIsRejected()
    {
        var json = Input.Replace("\"changes\":", "\"body\":\"本文\",\"changes\":");
        Assert.Throws<JsonException>(() => RegisterDocumentCommand.Parse(json));
    }

    /// <summary>Blob の失敗は状態コードだけを示し、例外メッセージを漏らさない。</summary>
    [Fact]
    public void BlobFailureDiagnosticDoesNotExposeResponseMessage()
    {
        const string secret = "AccountKey=secret-value";
        var error = new InvalidOperationException(secret, new RequestFailedException(403, secret));

        var diagnostic = RegisterDocumentCommand.DescribeFailure(error);

        diagnostic.Should().Be("Blob HTTP 403").And.NotContain(secret);
    }

    /// <summary>未分類の失敗も例外型だけを示し、詳細メッセージを漏らさない。</summary>
    [Fact]
    public void UnknownFailureDiagnosticDoesNotExposeExceptionMessage()
    {
        const string secret = "Password=secret-value";
        var error = new InvalidOperationException(secret);

        var diagnostic = RegisterDocumentCommand.DescribeFailure(error);

        diagnostic.Should().Be("InvalidOperationException").And.NotContain(secret);
    }

    /// <summary>版と施行日の順序が逆の同時投入は片方だけ成功し、保存済みの原稿を保持する。</summary>
    [SqlServerFact]
    public async Task ConflictingRevisionsAreSerialized()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var privacy = RegisterDocumentCommand.Parse(Input);
        privacy.MarkdownSha256 = new string('A', 64);
        await RegisterDocumentCommand.InsertAsync(db, privacy, ct);
        var terms = RegisterDocumentCommand.Parse(Input.Replace("Privacy", "Terms"));
        terms.MarkdownSha256 = new string('B', 64);
        await RegisterDocumentCommand.InsertAsync(db, terms, ct);

        var results = await Task.WhenAll(TryInsert(3, 4), TryInsert(4, 3));
        Assert.Single(results, success => success);
        var saved = await db.DocumentVersions.AsNoTracking().SingleAsync(d => d.Version > 1, ct);
        Assert.False(await TryInsert(saved.Version, 5));
        Assert.False(await TryInsert(2, 6));
        Assert.False(await TryInsert(5, saved.EffectiveAt.Day));
        Assert.False(await TryInsert(6, 1));
        Assert.Equal(3, await db.DocumentVersions.CountAsync(ct));
        var first = await db.DocumentVersions.AsNoTracking().SingleAsync(d => d.Kind == "Privacy" && d.Version == 1, ct);
        Assert.Null(first.Body);
        Assert.Equal(new string('A', 64), first.MarkdownSha256);

        async Task<bool> TryInsert(int version, int day)
        {
            await using var context = database.Open();
            var document = RegisterDocumentCommand.Parse(Input);
            document.Version = version;
            document.EffectiveAt = document.PublishedAt.AddDays(day - 1);
            document.MarkdownSha256 = new string('C', 64);
            try
            {
                await RegisterDocumentCommand.InsertAsync(context, document, ct);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }
    }
}
