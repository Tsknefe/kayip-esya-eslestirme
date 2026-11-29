using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MessageEditDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "PickupConversationMessages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAtUtc",
                table: "PickupConversationMessages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "PickupConversationMessages",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "ClaimMessages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAtUtc",
                table: "ClaimMessages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "ClaimMessages",
                type: "INTEGER",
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
