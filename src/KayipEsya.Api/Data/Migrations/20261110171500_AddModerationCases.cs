using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations;

public partial class AddModerationCases : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Additive and non-destructive. Moderation does not change report/claim states.
        migrationBuilder.CreateTable(
            name: "ModerationCases",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ReporterId = table.Column<Guid>(type: "TEXT", nullable: false),
                TargetType = table.Column<int>(type: "INTEGER", nullable: false),
                TargetId = table.Column<Guid>(type: "TEXT", nullable: false),
                Reason = table.Column<int>(type: "INTEGER", nullable: false),
                Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                ReviewerId = table.Column<Guid>(type: "TEXT", nullable: true),
                ReviewNote = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                ReviewedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_ModerationCases", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ModerationCases_ReporterId_TargetType_TargetId",
            table: "ModerationCases",
            columns: new[] { "ReporterId", "TargetType", "TargetId" },
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_ModerationCases_Status_CreatedAtUtc",
            table: "ModerationCases",
            columns: new[] { "Status", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ModerationCases");
    }
}
