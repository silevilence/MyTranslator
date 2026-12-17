using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MyTranslator.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261217020000_ReviewHistory")]
public sealed class ReviewHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("SegmentVersion", "ReviewRunSegments", type: "INTEGER", nullable: true);
        migrationBuilder.AddColumn<string>("CommentsJson", "ReviewRunSegments", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>("HistoryJson", "TranslationSegments", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>("DecisionsJson", "TranslationSegments", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE ReviewRunSegments DROP COLUMN SegmentVersion");
        migrationBuilder.Sql("ALTER TABLE ReviewRunSegments DROP COLUMN CommentsJson");
        migrationBuilder.Sql("ALTER TABLE TranslationSegments DROP COLUMN HistoryJson");
        migrationBuilder.Sql("ALTER TABLE TranslationSegments DROP COLUMN DecisionsJson");
    }
}
