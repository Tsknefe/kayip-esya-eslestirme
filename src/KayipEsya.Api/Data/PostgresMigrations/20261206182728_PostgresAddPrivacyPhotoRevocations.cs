using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresAddPrivacyPhotoRevocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrivacyPhotoRevocations",
                columns: table => new
                {
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    GenerationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CleanupCompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyPhotoRevocations", x => new { x.ReportId, x.GenerationId });
                    table.CheckConstraint("CK_PrivacyPhotoRevocations_Completion", "\"CleanupCompletedAtUtc\" IS NULL OR \"CleanupCompletedAtUtc\" >= \"RevokedAtUtc\"");
                    table.ForeignKey(
                        name: "FK_PrivacyPhotoRevocations_Reports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "Reports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyPhotoRevocations_CleanupCompletedAtUtc_RevokedAtUtc",
                table: "PrivacyPhotoRevocations",
                columns: new[] { "CleanupCompletedAtUtc", "RevokedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrivacyPhotoRevocations");
        }
    }
}
