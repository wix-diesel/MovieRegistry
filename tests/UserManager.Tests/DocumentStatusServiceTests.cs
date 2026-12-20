using UserManager.API.Application.Services;
using static UserManager.API.Application.Services.DocumentActionStatus;
using static UserManager.API.Application.Services.DocumentStatusService;

namespace UserManager.Tests;

/// <summary>文書の施行境界と履歴による判定を検証する。</summary>
public sealed class DocumentStatusServiceTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Revision Terms = new("Terms", 1, Now, Now, null, true);
    private static readonly Revision Privacy = Terms with { Kind = "Privacy" };

    /// <summary>未登録者は同時公開・施行の瞬間から両方の初版への対応が必要になる。</summary>
    [Fact]
    public void BothDocumentsBecomeRequiredAtTheSameInstant()
    {
        Revision[] versions = [Terms, Privacy];
        var before = Evaluate(Now.AddTicks(-1), versions, []);
        Assert.Equal(new DocumentStatus(null, Unavailable), before.Terms);
        Assert.Equal(before.Terms, before.Privacy);
        Assert.Equal(Now, before.NextEffectiveAt);

        var at = Evaluate(Now, versions, []);
        Assert.Equal(Now, at.EvaluatedAt);
        Assert.Equal(new DocumentStatus(1, Required), at.Terms);
        Assert.Equal(at.Terms, at.Privacy);
        Assert.Null(at.NextEffectiveAt);
    }

    /// <summary>必須版が未対応なら後続の通知のみの現行版を提示し、対応済みなら再確認を求めない。</summary>
    [Theory]
    [InlineData(1, Required)]
    [InlineData(2, NotRequired)]
    [InlineData(3, NotRequired)]
    public void NoticePreservesOutstandingRequirement(int covered, DocumentActionStatus expected)
    {
        var mandatory = Privacy with { Version = 2, EffectiveAt = Now.AddDays(1) };
        var notice = Privacy with { Version = 3, EffectiveAt = Now.AddDays(2), RequiresAction = false };
        var result = Evaluate(notice.EffectiveAt, [notice, Terms, Privacy, mandatory],
            [new("Privacy", covered), new("Privacy", 1)]);
        Assert.Equal(new DocumentStatus(3, expected), result.Privacy);
        Assert.Equal(new DocumentStatus(1, Required), result.Terms);
    }

    /// <summary>初版免除は文書別に適用し、次の必須版には引き継がない。</summary>
    [Fact]
    public void InitialExemptionOnlyCoversFirstVersion()
    {
        Coverage[] exemptions = [new("Terms", 1)];
        Revision[] versions = [Terms, Privacy, Terms with { Version = 2, EffectiveAt = Now.AddTicks(1) }];
        var initial = Evaluate(Now, versions, exemptions);
        Assert.Equal(new DocumentStatus(1, NotRequired), initial.Terms);
        Assert.Equal(new DocumentStatus(1, Required), initial.Privacy);
        Assert.Equal(Now.AddTicks(1), initial.NextEffectiveAt);
        Assert.Equal(new DocumentStatus(2, Required), Evaluate(Now.AddTicks(1), versions, exemptions).Terms);
    }

    /// <summary>取消版を現行・必須・次回の候補から除き、両文書で最も近い施行を返す。</summary>
    [Fact]
    public void CancelledVersionsAreIgnoredAcrossDocuments()
    {
        var cancelled = Terms with { Version = 2, EffectiveAt = Now.AddHours(1), CancelledAt = Now };
        var next = Privacy with { Version = 2, EffectiveAt = Now.AddHours(3), RequiresAction = false };
        var result = Evaluate(Now.AddHours(1), [
            Terms, Privacy, cancelled, next,
            cancelled with { Version = 3, EffectiveAt = Now.AddHours(2) },
            Terms with { Version = 4, EffectiveAt = Now.AddHours(4) }
        ], [new("Terms", 1)]);
        Assert.Equal(new DocumentStatus(1, NotRequired), result.Terms);
        Assert.Equal(next.EffectiveAt, result.NextEffectiveAt);
    }
}
