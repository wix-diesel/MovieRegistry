using Microsoft.EntityFrameworkCore;
using MovieRegistry.Import.API.Domain.Entities;

namespace MovieRegistry.Import.API.Infrastructures;

/// <summary>
/// インポートタスク管理用の EF Core DB コンテキスト。
/// </summary>
public class ImportTaskDbContext : DbContext
{
    /// <summary>インポートタスクのテーブル。</summary>
    public DbSet<ImportTask> ImportTasks { get; set; } = null!;

    internal DbSet<ImportPayload> ImportPayloads => Set<ImportPayload>();

    /// <inheritdoc />
    public ImportTaskDbContext(DbContextOptions<ImportTaskDbContext> options)
        : base(options)
    {
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ImportTask>()
            .HasKey(t => t.TaskId);

        // ステータスを文字列として DB に保存する
        modelBuilder.Entity<ImportTask>()
            .Property(t => t.Status)
            .HasConversion<string>();

        var payload = modelBuilder.Entity<ImportPayload>();
        payload.ToTable("ImportPayloads");
        payload.HasKey(p => p.TaskId);
        payload.HasOne<ImportTask>().WithOne().HasForeignKey<ImportPayload>(p => p.TaskId);

        var task = modelBuilder.Entity<ImportTask>();
        task.Property(t => t.ActorKind)
            .HasConversion<string>()
            .HasMaxLength(16)
            .HasDefaultValue(ImportTaskActorKind.Unknown);
        task.HasIndex(t => new { t.ActorKind, t.RequestedByAppUserId, t.CreatedAt });
        task.HasIndex(t => new { t.ActorKind, t.RequestedByUserId, t.CreatedAt });
    }
}
