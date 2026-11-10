using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations;

public partial class AddReportVisibility : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Additive visibility state: existing reports remain visible.
        migrationBuilder.AddColumn<bool>(
            name: "IsHidden", table: "Reports", type: "INTEGER",
            nullable: false, defaultValue: false);

        migrationBuilder.CreateTable(
            name: "ReportVisibilityAudits",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ReportId = table.Column<Guid>(type: "TEXT", nullable: false),
                ActorId = table.Column<Guid>(type: "TEXT", nullable: false),
                ModerationCaseId = table.Column<Guid>(type: "TEXT", nullable: true),
                WasHidden = table.Column<bool>(type: "INTEGER", nullable: false),
                IsHidden = table.Column<bool>(type: "INTEGER", nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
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
