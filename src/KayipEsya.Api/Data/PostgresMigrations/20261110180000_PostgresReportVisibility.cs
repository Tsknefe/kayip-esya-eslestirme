using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations;

public partial class PostgresReportVisibility : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Additive visibility state: existing reports remain visible.
        migrationBuilder.AddColumn<bool>(
            name: "IsHidden", table: "Reports", type: "boolean",
            nullable: false, defaultValue: false);

        migrationBuilder.CreateTable(
            name: "ReportVisibilityAudits",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                ModerationCaseId = table.Column<Guid>(type: "uuid", nullable: true),
                WasHidden = table.Column<bool>(type: "boolean", nullable: false),
                IsHidden = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_ReportVisibilityAudits", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ReportVisibilityAudits_ActorId_OccurredAtUtc",
            table: "ReportVisibilityAudits",
            columns: new[] { "ActorId", "OccurredAtUtc" });
        migrationBuilder.CreateIndex(
            name: "IX_ReportVisibilityAudits_ReportId_OccurredAtUtc",
            table: "ReportVisibilityAudits",
            columns: new[] { "ReportId", "OccurredAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ReportVisibilityAudits");
        migrationBuilder.DropColumn(name: "IsHidden", table: "Reports");
    }
}
