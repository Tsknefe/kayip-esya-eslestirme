using Microsoft.EntityFrameworkCore.Migrations;

namespace KayipEsya.Api.Data.Migrations;

public partial class AddUniqueWinningOwnershipClaim : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The named CHECK aborts the migration before the index is created if any
        // found report already has multiple winners. The temp table holds no IDs.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE "WinningOwnershipClaimPreflight" (
                "HasConflict" INTEGER CONSTRAINT "ResolveDuplicateWinningOwnershipClaimsBeforeMigration"
                    CHECK ("HasConflict" = 0)
            );
            INSERT INTO temp."WinningOwnershipClaimPreflight" ("HasConflict")
            SELECT 1
            FROM "OwnershipClaims"
            WHERE "Status" IN (1, 4)
            GROUP BY "FoundReportId"
            HAVING COUNT(*) > 1
            LIMIT 1;
            DROP TABLE temp."WinningOwnershipClaimPreflight";
            """);

        migrationBuilder.CreateIndex(
            name: "UX_OwnershipClaims_FoundReportId_Winning",
            table: "OwnershipClaims",
            column: "FoundReportId",
            unique: true,
            filter: "\"Status\" IN (1, 4)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_OwnershipClaims_FoundReportId_Winning",
            table: "OwnershipClaims");
    }
}
