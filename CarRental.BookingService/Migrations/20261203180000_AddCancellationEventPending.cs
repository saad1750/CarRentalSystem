using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.BookingService.Migrations
{
    /// <inheritdoc />
    // booking.cancelled sendes igen, hvis RabbitMQ var nede (se BookingSagaWorker).
    public partial class AddCancellationEventPending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CancellationEventPending",
                table: "bookings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_bookings_CancellationEventPending",
                table: "bookings",
                column: "CancellationEventPending");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_bookings_CancellationEventPending",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "CancellationEventPending",
                table: "bookings");
        }
    }
}
