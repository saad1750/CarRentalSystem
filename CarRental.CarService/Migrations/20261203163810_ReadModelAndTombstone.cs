using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.CarService.Migrations
{
    /// <inheritdoc />
    public partial class ReadModelAndTombstone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "cars",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "cars",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "car_listings",
                columns: table => new
                {
                    CarId = table.Column<int>(type: "integer", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(201)", maxLength: 201, nullable: false),
                    Make = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PassengerCapacity = table.Column<int>(type: "integer", nullable: false),
                    PricePerDay = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Location = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IsAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    ProjectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_car_listings", x => x.CarId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_car_listings_IsAvailable_Type_PricePerDay",
                table: "car_listings",
                columns: new[] { "IsAvailable", "Type", "PricePerDay" });

            migrationBuilder.CreateIndex(
                name: "IX_car_listings_Location",
                table: "car_listings",
                column: "Location");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "car_listings");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "cars");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "cars");
        }
    }
}
