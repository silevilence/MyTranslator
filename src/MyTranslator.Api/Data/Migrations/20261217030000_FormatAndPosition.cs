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
        migrationBuilder.Sql("ALTER TABLE TranslationTasks DROP COLUMN WorkPositionJson");
        migrationBuilder.Sql("ALTER TABLE TranslationSegments DROP COLUMN SubtitleStartMs");
        migrationBuilder.Sql("ALTER TABLE TranslationSegments DROP COLUMN SubtitleEndMs");
    }
}
