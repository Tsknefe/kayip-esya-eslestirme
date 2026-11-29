using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresMessageEditDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "PickupConversationMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAtUtc",
                table: "PickupConversationMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "PickupConversationMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "ClaimMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAtUtc",
                table: "ClaimMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "ClaimMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "PickupConversationMessages");

            migrationBuilder.DropColumn(
                name: "EditedAtUtc",
                table: "PickupConversationMessages");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "PickupConversationMessages");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "ClaimMessages");

            migrationBuilder.DropColumn(
                name: "EditedAtUtc",
                table: "ClaimMessages");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "ClaimMessages");
        }
    }
}
