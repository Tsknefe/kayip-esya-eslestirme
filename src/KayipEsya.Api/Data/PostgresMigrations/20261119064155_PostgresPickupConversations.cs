using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.PostgresMigrations
{
    /// <inheritdoc />
    public partial class PostgresPickupConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PickupConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupLocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PickupConversations_PickupLocations_PickupLocationId",
                        column: x => x.PickupLocationId,
                        principalTable: "PickupLocations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickupConversations_Users_RequesterId",
                        column: x => x.RequesterId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PickupConversationMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SenderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Body = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupConversationMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PickupConversationMessages_PickupConversations_PickupConver~",
                        column: x => x.PickupConversationId,
                        principalTable: "PickupConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickupConversationMessages_Users_SenderId",
                        column: x => x.SenderId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PickupConversationMessages_PickupConversationId_CreatedAtUt~",
                table: "PickupConversationMessages",
                columns: new[] { "PickupConversationId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PickupConversationMessages_SenderId",
                table: "PickupConversationMessages",
                column: "SenderId");

            migrationBuilder.CreateIndex(
                name: "IX_PickupConversations_PickupLocationId_RequesterId",
                table: "PickupConversations",
                columns: new[] { "PickupLocationId", "RequesterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupConversations_PickupLocationId_Status",
                table: "PickupConversations",
                columns: new[] { "PickupLocationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PickupConversations_RequesterId_CreatedAtUtc",
                table: "PickupConversations",
                columns: new[] { "RequesterId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PickupConversationMessages");

            migrationBuilder.DropTable(
                name: "PickupConversations");
        }
    }
}
