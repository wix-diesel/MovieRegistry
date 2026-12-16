using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MovieRegistry.Import.API.Infrastructures;

/// <summary>設計時にアプリケーションを起動せずインポートのコンテキストを生成します。</summary>
public class ImportTaskDbContextFactory : IDesignTimeDbContextFactory<ImportTaskDbContext>
{
    /// <summary>環境変数の接続文字列を使用してコンテキストを生成します。</summary>
    public ImportTaskDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__ImportTasks")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        var options = new DbContextOptionsBuilder<ImportTaskDbContext>().UseSqlServer(connectionString).Options;
        return new ImportTaskDbContext(options);
    }
}
