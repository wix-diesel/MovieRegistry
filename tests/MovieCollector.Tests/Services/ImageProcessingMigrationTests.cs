using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Services;

/// <summary>画像変換状態のマイグレーションとモデルの整合性を検証する。</summary>
public sealed class ImageProcessingMigrationTests
{
    /// <summary>既存画像を Ready に補完し、最新モデルに未反映の変更を残さない。</summary>
    [Fact]
    public void MigrationPreservesExistingImages()
    {
        using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True").Options);
        Assert.False(db.Database.HasPendingModelChanges());
        var script = db.GetService<IMigrator>().GenerateScript(
            fromMigration: "20261117035013_AddLegacyUserDataOwners",
            toMigration: "20261126000000_AddImageProcessing");
        Assert.Contains("ProcessingStatus", script);
        Assert.Contains("Ready", script);
        Assert.Contains("ProcessingKey", script);
    }
}
