using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class StudentApprovalPrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RegistrationLegalAcceptances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PrivacyNoticeVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrivacyNoticeSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TermsVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TermsSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrivacyAcknowledgedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    TermsAcceptedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationLegalAcceptances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegistrationLegalAcceptances_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StudentApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StudentNumber = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    PasswordHash = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    PrivacyNoticeVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrivacyNoticeSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TermsVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TermsSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PrivacyAcknowledgedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    TermsAcceptedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DecisionReasonCode = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ApprovedUserId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentApplications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationLegalAcceptances_UserId_PrivacyNoticeVersion_TermsVersion",
                table: "RegistrationLegalAcceptances",
                columns: new[] { "UserId", "PrivacyNoticeVersion", "TermsVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_ApprovedUserId",
                table: "StudentApplications",
                column: "ApprovedUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_Email",
                table: "StudentApplications",
                column: "Email",
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_Status_CreatedAtUtc",
                table: "StudentApplications",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_StudentNumber",
                table: "StudentApplications",
                column: "StudentNumber",
                unique: true,
                filter: "\"Status\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegistrationLegalAcceptances");

            migrationBuilder.DropTable(
                name: "StudentApplications");
        }
    }
}
