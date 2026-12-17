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
        migrationBuilder.DropColumn("SegmentVersion", "ReviewRunSegments");
        migrationBuilder.DropColumn("CommentsJson", "ReviewRunSegments");
        migrationBuilder.DropColumn("HistoryJson", "TranslationSegments");
        migrationBuilder.DropColumn("DecisionsJson", "TranslationSegments");
    }
}
