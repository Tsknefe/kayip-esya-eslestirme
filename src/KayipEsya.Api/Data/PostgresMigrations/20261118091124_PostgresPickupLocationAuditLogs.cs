using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresPickupLocationAuditLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PickupLocationAuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupLocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupLocationAuditLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationAuditLogs_ActorId_OccurredAtUtc",
                table: "PickupLocationAuditLogs",
                columns: new[] { "ActorId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationAuditLogs_PickupLocationId_OccurredAtUtc",
                table: "PickupLocationAuditLogs",
                columns: new[] { "PickupLocationId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationAuditLogs_TargetUserId_OccurredAtUtc",
                table: "PickupLocationAuditLogs",
                columns: new[] { "TargetUserId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PickupLocationAuditLogs");
        }
    }
}
