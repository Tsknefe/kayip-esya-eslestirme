using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations;

public partial class PostgresModerationCases : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Additive and non-destructive. Moderation does not change report/claim states.
        migrationBuilder.CreateTable(
            name: "ModerationCases",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReporterId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetType = table.Column<int>(type: "integer", nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<int>(type: "integer", nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                ReviewerId = table.Column<Guid>(type: "uuid", nullable: true),
                ReviewNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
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
