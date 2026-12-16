using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// マイグレーション生成などの設計時に <see cref="UserDbContext"/> を生成するファクトリ。
/// 実行時の DI とは独立して接続文字列を環境変数から読み取る。
/// </summary>
public class UserDbContextFactory : IDesignTimeDbContextFactory<UserDbContext>
{
    /// <summary>
    /// 設計時用の DbContext を生成します。
    /// </summary>
    public UserDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new UserDbContext(options);
    }
}
