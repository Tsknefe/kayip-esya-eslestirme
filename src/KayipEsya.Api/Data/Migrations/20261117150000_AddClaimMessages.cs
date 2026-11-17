using System;
using KayipEsya.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KayipEsya.Api.Data.Migrations;

/// <summary>Additive claim-scoped message storage. Does not touch existing claims or reports.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261117150000_AddClaimMessages")]
public sealed class AddClaimMessages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ClaimMessages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnershipClaimId = table.Column<Guid>(type: "TEXT", nullable: false),
                SenderId = table.Column<Guid>(type: "TEXT", nullable: false),
                Body = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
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
