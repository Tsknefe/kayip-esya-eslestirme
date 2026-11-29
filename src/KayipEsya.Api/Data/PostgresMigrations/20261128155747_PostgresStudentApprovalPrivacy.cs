using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresStudentApprovalPrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RegistrationLegalAcceptances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrivacyNoticeVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrivacyNoticeSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TermsVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TermsSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrivacyAcknowledgedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TermsAcceptedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PrivacyNoticeVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrivacyNoticeSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TermsVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TermsSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PrivacyAcknowledgedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TermsAcceptedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DecisionReasonCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ApprovedUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentApplications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationLegalAcceptances_UserId_PrivacyNoticeVersion_Te~",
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
