using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MyTranslator.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261221010000_SourceLanguages")]
public sealed class SourceLanguages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("SourceLanguage", "TranslationTasks", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>("TargetLanguage", "TranslationTasks", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE TranslationTasks DROP COLUMN SourceLanguage");
        migrationBuilder.Sql("ALTER TABLE TranslationTasks DROP COLUMN TargetLanguage");
    }
}
