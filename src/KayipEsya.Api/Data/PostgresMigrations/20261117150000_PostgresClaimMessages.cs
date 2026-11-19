using System;
using KayipEsya.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KayipEsya.Api.Data.PostgresMigrations;

/// <summary>Separate PostgreSQL schema migration; never applied automatically in production.</summary>
[DbContext(typeof(PostgresAppDbContext))]
[Migration("20261117150000_PostgresClaimMessages")]
public sealed class PostgresClaimMessages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ClaimMessages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnershipClaimId = table.Column<Guid>(type: "uuid", nullable: false),
                SenderId = table.Column<Guid>(type: "uuid", nullable: false),
                Body = table.Column<string>(
                    type: "character varying(500)", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTime>(
                    type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ClaimMessages", x => x.Id);
                table.ForeignKey(
                    name: "FK_ClaimMessages_OwnershipClaims_OwnershipClaimId",
                    column: x => x.OwnershipClaimId,
                    principalTable: "OwnershipClaims",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ClaimMessages_Users_SenderId",
                    column: x => x.SenderId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimMessages_OwnershipClaimId_CreatedAtUtc",
            table: "ClaimMessages",
            columns: new[] { "OwnershipClaimId", "CreatedAtUtc" });
        migrationBuilder.CreateIndex(
            name: "IX_ClaimMessages_SenderId",
            table: "ClaimMessages",
            column: "SenderId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "ClaimMessages");
}
