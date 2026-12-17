using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MyTranslator.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261217030000_FormatAndPosition")]
public sealed class FormatAndPosition : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("WorkPositionJson", "TranslationTasks", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<long>("SubtitleStartMs", "TranslationSegments", type: "INTEGER", nullable: true);
        migrationBuilder.AddColumn<long>("SubtitleEndMs", "TranslationSegments", type: "INTEGER", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("WorkPositionJson", "TranslationTasks");
        migrationBuilder.DropColumn("SubtitleStartMs", "TranslationSegments");
        migrationBuilder.DropColumn("SubtitleEndMs", "TranslationSegments");
    }
}
