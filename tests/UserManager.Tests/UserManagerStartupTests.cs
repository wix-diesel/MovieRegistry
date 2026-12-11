using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;
using UserManager.API;

namespace UserManager.Tests;

/// <summary>ACA向けの起動時Migration制限とSQL接続プール初期値を検証する。</summary>
public class UserManagerStartupTests
{
    /// <summary>本番環境で起動時Migrationが有効なら起動を拒否する。</summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ShouldRunMigrations_RejectsEnabledOutsideDevelopmentOrTesting(string environmentName)
    {
        Assert.Throws<InvalidOperationException>(() =>
            Program.ShouldRunMigrations(Configuration("true"), Environment(environmentName)));
    }

    /// <summary>Migrationは明示指定がなければ実行しない。</summary>
    [Fact]
    public void ShouldRunMigrations_IsDisabledByDefault()
    {
        Assert.False(Program.ShouldRunMigrations(Configuration(null), Environment("Production")));
        Assert.False(Program.ShouldRunMigrations(Configuration("false"), Environment("Production")));
    }

    /// <summary>開発とテストのみ明示指定時のMigrationを許可する。</summary>
    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void ShouldRunMigrations_AllowsExplicitDevelopmentOrTesting(string environmentName)
    {
        Assert.True(Program.ShouldRunMigrations(Configuration("true"), Environment(environmentName)));
    }

    /// <summary>接続文字列に明示したpool設定を上書きしない。</summary>
    [Fact]
    public void ConfigureSqlConnectionPool_PreservesExplicitLimits()
    {
        var connection = Program.ConfigureSqlConnectionPool(
            "Server=localhost;Database=app;Min Pool Size=2;Max Pool Size=20");
        var builder = new SqlConnectionStringBuilder(connection);
        Assert.Equal(2, builder.MinPoolSize);
        Assert.Equal(20, builder.MaxPoolSize);
    }

    /// <summary>初期接続poolは最小0・最大10とする。</summary>
    [Fact]
    public void ConfigureSqlConnectionPool_UsesBoundedDefaults()
    {
        var connection = Program.ConfigureSqlConnectionPool("Server=localhost;Database=app");
        var builder = new SqlConnectionStringBuilder(connection);
        Assert.Equal(0, builder.MinPoolSize);
        Assert.Equal(10, builder.MaxPoolSize);
        Assert.Null(Program.ConfigureSqlConnectionPool(null));
    }

    /// <summary>接続の明示設定を保ち、最小サイズが大きい場合も有効な上限を補う。</summary>
    [Theory]
    [InlineData(2, 10)]
    [InlineData(12, 12)]
    public void ConfigureSqlConnectionPool_UsesCompatibleMaximum(int minimum, int expectedMaximum)
    {
        var connection = Program.ConfigureSqlConnectionPool(
            $"Server=localhost;Database=app;Min Pool Size={minimum};Pooling=False;Connect Timeout=5");
        var builder = new SqlConnectionStringBuilder(connection);
        Assert.Equal(minimum, builder.MinPoolSize);
        Assert.Equal(expectedMaximum, builder.MaxPoolSize);
        Assert.False(builder.Pooling);
        Assert.Equal(5, builder.ConnectTimeout);
    }

    private static IConfiguration Configuration(string? enabled)
    {
        var values = new Dictionary<string, string?>();
        if (enabled is not null) values["Migrations:RunOnStartup"] = enabled;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static IHostEnvironment Environment(string name)
    {
        var mock = new Mock<IHostEnvironment>();
        mock.SetupGet(x => x.EnvironmentName).Returns(name);
        return mock.Object;
    }
}
