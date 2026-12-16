using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository;

/// <summary>設計時にアプリケーションを起動せずカタログのコンテキストを生成します。</summary>
public class MovieDbContextFactory : IDesignTimeDbContextFactory<MovieDbContext>
{
    /// <summary>環境変数の接続文字列を使用してコンテキストを生成します。</summary>
    public MovieDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        var options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlServer(connectionString).Options;
        return new MovieDbContext(options);
    }
}
