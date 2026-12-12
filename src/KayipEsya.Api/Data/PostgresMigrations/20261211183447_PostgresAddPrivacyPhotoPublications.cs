using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresAddPrivacyPhotoPublications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrivacyPhotoPublications",
                columns: table => new
                {
                    GenerationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorizationEvidenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ControllerProfile = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Purpose = table.Column<int>(type: "integer", nullable: false),
                    GrantRevision = table.Column<int>(type: "integer", nullable: false),
                    DocumentVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DocumentSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ArtifactSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    StagedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyPhotoPublications", x => x.GenerationId);
                    table.CheckConstraint("CK_PrivacyPhotoPublications_ArtifactHash", "length(\"ArtifactSha256\") = 64");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_Controller", "length(\"ControllerProfile\") BETWEEN 1 AND 64");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_DocumentHash", "length(\"DocumentSha256\") = 64");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_DocumentVersion", "length(\"DocumentVersion\") BETWEEN 1 AND 64");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_Purpose", "\"Purpose\" = 2");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_Revision", "\"GrantRevision\" >= 1");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_Revocation", "((\"State\" IN (0, 1) AND \"RevokedAtUtc\" IS NULL) OR (\"State\" = 2 AND \"RevokedAtUtc\" IS NOT NULL AND \"RevokedAtUtc\" >= \"StagedAtUtc\"))");
                    table.CheckConstraint("CK_PrivacyPhotoPublications_State", "\"State\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_PrivacyPhotoPublications_Reports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "Reports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyPhotoPublications_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyPhotoPublications_OwnerId_Purpose_State",
                table: "PrivacyPhotoPublications",
                columns: new[] { "OwnerId", "Purpose", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyPhotoPublications_ReportId",
                table: "PrivacyPhotoPublications",
                column: "ReportId");

            migrationBuilder.CreateIndex(
                name: "UX_PrivacyPhotoPublications_CurrentReport",
                table: "PrivacyPhotoPublications",
                column: "ReportId",
                unique: true,
                filter: "\"State\" IN (0, 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrivacyPhotoPublications");
        }
    }
}
