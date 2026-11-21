using Microsoft.EntityFrameworkCore.Migrations;

namespace KayipEsya.Api.Data.PostgresMigrations;

public partial class PostgresUniqueWinningOwnershipClaim : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Keep writes blocked between the preflight and index creation.
        migrationBuilder.Sql("""
            LOCK TABLE "OwnershipClaims" IN SHARE ROW EXCLUSIVE MODE;
            DO $preflight$
            DECLARE conflicting_reports bigint;
            BEGIN
                SELECT COUNT(*) INTO conflicting_reports
                FROM (
                    SELECT "FoundReportId"
                    FROM "OwnershipClaims"
                    WHERE "Status" IN (1, 4)
                    GROUP BY "FoundReportId"
                    HAVING COUNT(*) > 1
                ) AS duplicates;

                IF conflicting_reports > 0 THEN
                    RAISE EXCEPTION 'Ownership approval migration blocked: % found reports have multiple Approved or Delivered claims.', conflicting_reports
                        USING HINT = 'Review the conflicting claims before retrying. No claim rows were changed.';
                END IF;
            END $preflight$;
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
