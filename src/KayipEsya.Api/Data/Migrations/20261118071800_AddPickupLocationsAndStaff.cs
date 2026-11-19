using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KayipEsya.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPickupLocationsAndStaff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PickupLocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    BuildingName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    FloorDescription = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    PublicDirections = table.Column<string>(type: "TEXT", maxLength: 250, nullable: true),
                    OpeningHours = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Latitude = table.Column<double>(type: "REAL", nullable: false),
                    Longitude = table.Column<double>(type: "REAL", nullable: false),
                    IsVerified = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupLocations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupLocationStaff",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PickupLocationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupLocationStaff", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PickupLocationStaff_PickupLocations_PickupLocationId",
                        column: x => x.PickupLocationId,
                        principalTable: "PickupLocations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickupLocationStaff_Users_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PickupLocationStaff_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocations_BuildingName",
                table: "PickupLocations",
                column: "BuildingName");

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocations_IsActive_IsVerified",
                table: "PickupLocations",
                columns: new[] { "IsActive", "IsVerified" });

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationStaff_AssignedByUserId",
                table: "PickupLocationStaff",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationStaff_PickupLocationId_UserId",
                table: "PickupLocationStaff",
                columns: new[] { "PickupLocationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupLocationStaff_UserId_IsActive",
                table: "PickupLocationStaff",
                columns: new[] { "UserId", "IsActive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PickupLocationStaff");

            migrationBuilder.DropTable(
                name: "PickupLocations");
        }
    }
}
