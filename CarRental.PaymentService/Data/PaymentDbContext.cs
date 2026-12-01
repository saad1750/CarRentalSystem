using CarRental.PaymentService.Models;
using Microsoft.EntityFrameworkCore;

namespace CarRental.PaymentService.Data;

// Payment Service ejer sin egen database (paymentdb).
public class PaymentDbContext : DbContext
{
    public PaymentDbContext(DbContextOptions<PaymentDbContext> options) : base(options) { }

    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<CancelledBooking> CancelledBookings => Set<CancelledBooking>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("payments");
            payment.HasKey(p => p.Id);

            payment.Property(p => p.Amount).HasPrecision(10, 2);
            payment.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            payment.Property(p => p.FailureReason).HasMaxLength(500);
            payment.Property(p => p.RefundedAmount).HasPrecision(10, 2);

            payment.HasIndex(p => p.BookingId);

            // Krav: gentagne betalinger må ikke give dubletter. Databasen tillader højst
            // én vellykket betaling pr. booking – også hvis to forespørgsler kommer samtidig.
            // (Fejlede forsøg må der gerne være flere af.)
            payment.HasIndex(p => p.BookingId)
                .IsUnique()
                .HasFilter("\"Status\" = 'Succeeded'")
                .HasDatabaseName("IX_payments_BookingId_succeeded");

            // Idempotency-Key: samme request sendt flere gange må kun give én betaling.
            // Unikt index, så databasen afviser en dublet, selv hvis to requests kommer samtidig.
            // PostgreSQL tillader flere NULL-værdier, så betalinger uden nøgle er ikke et problem.
            payment.Property(p => p.IdempotencyKey).HasMaxLength(100);
            payment.HasIndex(p => p.IdempotencyKey)
                .IsUnique()
                .HasDatabaseName("IX_payments_IdempotencyKey");
        });

        // Commutative handler: husker annullerede bookinger, så det er ligegyldigt
        // om booking.cancelled kommer før eller efter betalingen.
        modelBuilder.Entity<CancelledBooking>(cancelled =>
        {
            cancelled.ToTable("cancelled_bookings");
            cancelled.HasKey(c => c.BookingId);                      // én række pr. booking = idempotent
            cancelled.Property(c => c.BookingId).ValueGeneratedNever(); // id kommer fra Booking Service
            cancelled.Property(c => c.RefundAmount).HasPrecision(10, 2);
        });
    }
}