using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// マイグレーション生成などの設計時に <see cref="UserDbContext"/> を生成するファクトリ。
/// 実行時の DI とは独立し、接続文字列に依存しない。
/// </summary>
public class UserDbContextFactory : IDesignTimeDbContextFactory<UserDbContext>
{
    /// <summary>
    /// 設計時用の DbContext を生成します。
    /// </summary>
    public UserDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer("Server=localhost;Database=UserManagerDb;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        return new UserDbContext(options);
    }
}
