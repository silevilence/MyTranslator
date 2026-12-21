using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MyTranslator.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261221000000_AddSpiderBindings")]
public sealed class AddSpiderBindings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("SpiderBindings", t => new
        {
            TaskId = t.Column<Guid>("TEXT", nullable: false),
            ServiceUrl = t.Column<string>("TEXT", nullable: false),
            RemoteId = t.Column<string>("TEXT", nullable: false),
            ProtectedToken = t.Column<string>("TEXT", nullable: false),
            StateJson = t.Column<string>("TEXT", nullable: false)
        }, constraints: t =>
        {
            t.PrimaryKey("PK_SpiderBindings", x => x.TaskId);
            t.ForeignKey("FK_SpiderBindings_TranslationTasks_TaskId", x => x.TaskId,
                "TranslationTasks", "Id", onDelete: ReferentialAction.Cascade);
        });
        migrationBuilder.CreateIndex("IX_SpiderBindings_ServiceUrl_RemoteId", "SpiderBindings",
            new[] { "ServiceUrl", "RemoteId" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("SpiderBindings");
}
