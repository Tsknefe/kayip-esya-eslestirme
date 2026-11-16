using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations;

public partial class PostgresAdminRolesAndAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Additive schema change: all existing accounts remain ordinary users.
        migrationBuilder.AddColumn<int>(
            name: "Role", table: "Users", type: "integer",
            nullable: false, defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "AdminAuditLogs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                OldRole = table.Column<int>(type: "integer", nullable: false),
                NewRole = table.Column<int>(type: "integer", nullable: false),
                OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AdminAuditLogs", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AdminAuditLogs_ActorId_OccurredAtUtc",
            table: "AdminAuditLogs", columns: new[] { "ActorId", "OccurredAtUtc" });
        migrationBuilder.CreateIndex(
            name: "IX_AdminAuditLogs_TargetUserId_OccurredAtUtc",
            table: "AdminAuditLogs", columns: new[] { "TargetUserId", "OccurredAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "AdminAuditLogs");
        migrationBuilder.DropColumn(name: "Role", table: "Users");
    }
}
