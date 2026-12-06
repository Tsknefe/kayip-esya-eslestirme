using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresAddPrivacyConsentEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrivacyConsentEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    DocumentVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DocumentSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyConsentEvents", x => x.Id);
                    table.CheckConstraint("CK_PrivacyConsentEvents_Action", "\"Action\" IN (1, 2)");
                    table.CheckConstraint("CK_PrivacyConsentEvents_DocumentSha256", "length(\"DocumentSha256\") = 64");
                    table.CheckConstraint("CK_PrivacyConsentEvents_DocumentVersion", "length(\"DocumentVersion\") BETWEEN 1 AND 64");
                    table.CheckConstraint("CK_PrivacyConsentEvents_Purpose", "\"Purpose\" IN (1, 2, 3)");
                    table.CheckConstraint("CK_PrivacyConsentEvents_Revision", "\"Revision\" >= 1");
                    table.ForeignKey(
                        name: "FK_PrivacyConsentEvents_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentEvents_UserId_Purpose_Revision",
                table: "PrivacyConsentEvents",
                columns: new[] { "UserId", "Purpose", "Revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrivacyConsentEvents");
        }
    }
}
