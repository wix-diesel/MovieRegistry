using System.Security.Cryptography;
using System.Text.Json;
using DotNext;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Infrastructure.Firebase;

namespace UserManager.Tests.Firebase;

/// <summary>秘密ファイルの検証、明示構成、singletonの生存期間を外部接続なしで確認する。</summary>
[Collection("Firebase Admin environment")]
public sealed class FirebaseCredentialTests
{
    /// <summary>サービスアカウント形式から固定の資格情報だけを構築する。</summary>
    [Fact]
    public void ValidCredentialLoadsWithExplicitProjectAndPinnedEndpoint()
    {
        using var file = new CredentialFile();
        var credential = FirebaseCredentialLoader.Load(file.Settings);
        var serviceAccount = Assert.IsType<ServiceAccountCredential>(credential.UnderlyingCredential);
        Assert.Equal(CredentialFile.Project, serviceAccount.ProjectId);
        Assert.Equal($"admin@{CredentialFile.Project}.iam.gserviceaccount.com", serviceAccount.Id);
        Assert.Equal("https://oauth2.googleapis.com/token", serviceAccount.TokenServerUrl);
    }

    /// <summary>別project、外部account、不正鍵、任意token URL、空値を安全な例外で拒否する。</summary>
    [Theory]
    [InlineData("type", "external_account")]
    [InlineData("project_id", "different-project")]
    [InlineData("token_uri", "https://invalid.example/token")]
    [InlineData("client_email", "admin@different-project.iam.gserviceaccount.com")]
    [InlineData("private_key", "synthetic-private-key-marker")]
    [InlineData("private_key_id", "")]
    [InlineData("client_email", "")]
    public void InvalidCredentialIsRejectedWithoutEchoingValues(string property, string value)
    {
        using var file = new CredentialFile();
        file.Values[property] = value;
        file.Write();
        AssertRedactedFailure(file);
    }

    /// <summary>各必須プロパティが欠けた資格情報は読み込まない。</summary>
    [Theory]
    [InlineData("type")]
    [InlineData("project_id")]
    [InlineData("token_uri")]
    [InlineData("client_email")]
    [InlineData("private_key_id")]
    [InlineData("private_key")]
    public void MissingCredentialPropertyIsRejected(string property)
    {
        using var file = new CredentialFile();
        file.Values.Remove(property);
        file.Write();
        AssertRedactedFailure(file);
    }

    /// <summary>壊れたJSON、重複キー、過大入力と不正な型を拒否する。</summary>
    [Theory]
    [InlineData("broken")]
    [InlineData("duplicate")]
    [InlineData("oversized")]
    [InlineData("array")]
    [InlineData("wrong-type")]
    public void MalformedCredentialIsRedacted(string kind)
    {
        using var file = new CredentialFile();
        var json = JsonSerializer.Serialize(file.Values);
        File.WriteAllText(file.Path, kind switch
        {
            "broken" => "{synthetic-private-key-marker",
            "duplicate" => json[..^1] + ",\"type\":\"service_account\"}",
            "oversized" => new string('x', 64 * 1024 + 1),
            "array" => "[]",
            _ => json.Replace("\"type\":\"service_account\"", "\"type\":42")
        });
        AssertRedactedFailure(file);
    }

    /// <summary>読取り失敗でもパスや秘密値を例外へ含めない。</summary>
    [Fact]
    public void MissingCredentialFileIsRedacted()
    {
        using var file = new CredentialFile();
        File.Delete(file.Path);
        AssertRedactedFailure(file);
    }

    /// <summary>空または不正な設定は有効化前に固定メッセージで拒否する。</summary>
    [Theory]
    [InlineData("Firebase:ProjectId", "")]
    [InlineData("Firebase:ProjectId", "<FIREBASE_PROJECT_ID>")]
    [InlineData("FirebaseAdmin:CredentialSource", "ApplicationDefault")]
    [InlineData("FirebaseAdmin:CredentialFile", "relative.json")]
    [InlineData("FirebaseAdmin:Enabled", "synthetic-secret-marker")]
    public void InvalidConfigurationIsRejected(string key, string value)
    {
        var values = ConfigurationValues();
        values[key] = value;
        var error = Assert.Throws<InvalidOperationException>(() => Register(values));
        Assert.DoesNotContain("synthetic-secret-marker", error.ToString());
        Assert.Null(error.InnerException);
    }

    /// <summary>本番では無効時も含めEmulator関連キーを拒否する。</summary>
    [Theory]
    [InlineData("FIREBASE_AUTH_EMULATOR_HOST", "true")]
    [InlineData("FIREBASE_AUTH_EMULATOR_HOST", "false")]
    [InlineData("Firebase:EmulatorHost", "false")]
    [InlineData("FirebaseAdmin:EmulatorHost", "false")]
    public void ProductionRejectsEmulatorConfiguration(string key, string enabled)
    {
        var values = ConfigurationValues();
        values["FirebaseAdmin:Enabled"] = enabled;
        values[key] = "localhost:9099";
        Assert.Throws<InvalidOperationException>(() => Register(values, "Production"));
    }

    /// <summary>既定ではSDKも資格情報も登録せず既存認証のまま起動できる。</summary>
    [Fact]
    public void DisabledFeatureDoesNotLoadCredentials()
    {
        using var provider = Register([], "Production").BuildServiceProvider();
        Assert.Null(provider.GetService<IFirebaseUserAdmin>());
        Assert.Null(provider.GetService<FirebaseAdminApp>());
    }

    /// <summary>明示構成のホストでのみ一つのAppとadapterを作り、停止時に解放する。</summary>
    [Fact]
    public async Task EnabledHostLoadsSingletonAndDisposesApp()
    {
        using var file = new CredentialFile();
        var values = ConfigurationValues();
        values["FirebaseAdmin:CredentialFile"] = file.Path;
        var builder = Host.CreateApplicationBuilder();
        builder.Environment.EnvironmentName = "Testing";
        builder.Configuration.AddInMemoryCollection(values);
        builder.Services.AddFirebaseUserAdmin(builder.Configuration, builder.Environment);
        string appName;
        using (var host = builder.Build())
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
            var first = host.Services.GetRequiredService<IFirebaseUserAdmin>();
            Assert.Same(first, host.Services.GetRequiredService<IFirebaseUserAdmin>());
            var owner = host.Services.GetRequiredService<FirebaseAdminApp>();
            Assert.Same(owner, host.Services.GetRequiredService<FirebaseAdminApp>());
            appName = owner.App.Name;
            Assert.Equal(CredentialFile.Project, owner.App.Options.ProjectId);
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
        Assert.Null(FirebaseAdmin.FirebaseApp.GetInstance(appName));
    }

    /// <summary>無効な資格情報で初回リクエストまで待たず起動を停止する。</summary>
    [Fact]
    public async Task HostStartupRejectsUnreadableCredential()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Environment.EnvironmentName = "Testing";
        builder.Configuration.AddInMemoryCollection(ConfigurationValues());
        builder.Services.AddFirebaseUserAdmin(builder.Configuration, builder.Environment);
        using var host = builder.Build();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("not-present.json", error.ToString());
    }

    /// <summary>SDKが直接読むプロセス環境変数も本番で拒否する。</summary>
    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void ProductionRejectsProcessEmulatorVariable(string enabled)
    {
        var previous = Environment.GetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST");
        try
        {
            Environment.SetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST", "localhost:9099");
            var values = ConfigurationValues();
            values["FirebaseAdmin:Enabled"] = enabled;
            Assert.Throws<InvalidOperationException>(() => Register(values, "Production"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST", previous);
        }
    }

    /// <summary>公開境界をfakeへ交換し、資格情報やネットワークなしで全操作を再現できる。</summary>
    [Fact]
    public async Task HostCanReplaceAdapterWithFakeForEveryOperation()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new Mock<IFirebaseUserAdmin>(MockBehavior.Strict);
        var snapshot = new FirebaseUserSnapshot { Uid = "fake-uid", CustomClaims = new Dictionary<string, object>() };
        var claims = new Dictionary<string, object> { ["role"] = "User" };
        fake.Setup(x => x.GetUserAsync("fake-uid", ct)).ReturnsAsync(Result.FromValue(snapshot));
        fake.Setup(x => x.SetCustomClaimsAsync("fake-uid", claims, ct)).ReturnsAsync(Result.FromValue(true));
        fake.Setup(x => x.SetDisabledAsync("fake-uid", true, ct)).ReturnsAsync(Result.FromValue(true));
        fake.Setup(x => x.SetDisabledAsync("fake-uid", false, ct)).ReturnsAsync(Result.FromValue(true));
        fake.Setup(x => x.RevokeRefreshTokensAsync("fake-uid", ct)).ReturnsAsync(Result.FromValue(true));
        fake.Setup(x => x.VerifyIdTokenAsync("synthetic-token", ct)).ReturnsAsync(Result.FromValue(new FirebaseVerifiedIdentity { Uid = "fake-uid" }));
        var builder = Host.CreateApplicationBuilder();
        builder.Environment.EnvironmentName = "Testing";
        builder.Configuration.AddInMemoryCollection(ConfigurationValues());
        builder.Services.AddFirebaseUserAdmin(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(fake.Object);
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        var admin = host.Services.GetRequiredService<IFirebaseUserAdmin>();
        Assert.True((await admin.GetUserAsync("fake-uid", ct)).IsSuccessful);
        Assert.True((await admin.SetCustomClaimsAsync("fake-uid", claims, ct)).Value);
        Assert.True((await admin.SetDisabledAsync("fake-uid", true, ct)).Value);
        Assert.True((await admin.SetDisabledAsync("fake-uid", false, ct)).Value);
        Assert.True((await admin.RevokeRefreshTokensAsync("fake-uid", ct)).Value);
        Assert.Equal("fake-uid", (await admin.VerifyIdTokenAsync("synthetic-token", ct)).Value.Uid);
        fake.VerifyAll();
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    private static ServiceCollection Register(Dictionary<string, string?> values, string environment = "Testing")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(x => x.EnvironmentName).Returns(environment);
        services.AddFirebaseUserAdmin(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), host.Object);
        return services;
    }

    private static Dictionary<string, string?> ConfigurationValues() => new()
    {
        ["FirebaseAdmin:Enabled"] = "true",
        ["Firebase:ProjectId"] = CredentialFile.Project,
        ["FirebaseAdmin:CredentialSource"] = "ServiceAccountFile",
        ["FirebaseAdmin:CredentialFile"] = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "not-present.json")
    };

    private static void AssertRedactedFailure(CredentialFile file)
    {
        var error = Assert.Throws<InvalidOperationException>(() => FirebaseCredentialLoader.Load(file.Settings));
        Assert.Null(error.InnerException);
        Assert.Empty(error.Data);
        Assert.DoesNotContain("synthetic-private-key-marker", error.ToString());
        Assert.DoesNotContain(file.Values.GetValueOrDefault("private_key", "not-a-key"), error.ToString());
        Assert.DoesNotContain(file.Path, error.ToString());
    }
}

/// <summary>プロセス環境変数を使う試験とSDK初期化を他の試験から分離する。</summary>
[CollectionDefinition("Firebase Admin environment", DisableParallelization = true)]
public sealed class FirebaseAdminEnvironmentCollection;

internal sealed class CredentialFile : IDisposable
{
    internal const string Project = "firebase-admin-tests";
    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"firebase-admin-{Guid.NewGuid():N}.json");
    internal Dictionary<string, string> Values { get; }
    internal FirebaseAdminSettings Settings => new() { Enabled = true, ProjectId = Project, CredentialFile = Path };

    internal CredentialFile()
    {
        using var key = RSA.Create(2048);
        Values = new()
        {
            ["type"] = "service_account", ["project_id"] = Project,
            ["client_email"] = $"admin@{Project}.iam.gserviceaccount.com",
            ["private_key_id"] = "synthetic-key-id", ["private_key"] = key.ExportPkcs8PrivateKeyPem(),
            ["token_uri"] = "https://oauth2.googleapis.com/token"
        };
        Write();
    }

    internal void Write() => File.WriteAllText(Path, JsonSerializer.Serialize(Values));

    /// <summary>試験中に生成した鍵だけを一時ファイルごと削除する。</summary>
    public void Dispose() => File.Delete(Path);
}
