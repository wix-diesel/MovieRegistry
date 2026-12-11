using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations;

/// <summary>既存画像を利用可能のまま維持して非同期変換状態を追加します。</summary>
public sealed partial class AddImageProcessing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("ProcessingKey", "Images", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>("ProcessingError", "Images", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>("ProcessingStatus", "Images", type: "nvarchar(max)", nullable: false, defaultValue: "Ready");
    }
    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ProcessingKey", "Images");
        migrationBuilder.DropColumn("ProcessingError", "Images");
        migrationBuilder.DropColumn("ProcessingStatus", "Images");
    }
}
