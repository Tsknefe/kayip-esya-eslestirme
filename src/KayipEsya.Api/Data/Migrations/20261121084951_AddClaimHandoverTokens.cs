using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimHandoverTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClaimHandoverTokens",
                columns: table => new
                {
                    OwnershipClaimId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CodeSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ConsumedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ConsumedById = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimHandoverTokens", x => x.OwnershipClaimId);
                    table.ForeignKey(
                        name: "FK_ClaimHandoverTokens_OwnershipClaims_OwnershipClaimId",
                        column: x => x.OwnershipClaimId,
                        principalTable: "OwnershipClaims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimHandoverTokens");
        }
    }
}
