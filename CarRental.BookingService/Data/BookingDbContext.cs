using CarRental.BookingService.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CarRental.BookingService.Data;

// Booking Service ejer sin egen database (bookingdb).
public class BookingDbContext : DbContext
{
    public BookingDbContext(DbContextOptions<BookingDbContext> options) : base(options) { }

    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<IdempotencyRecord> IdempotencyKeys => Set<IdempotencyRecord>();
    public DbSet<ProcessedPaymentEvent> ProcessedPaymentEvents => Set<ProcessedPaymentEvent>();

    // Afhentning/aflevering er lokale tidspunkter på den ene udlejningslokation, så de
    // gemmes som "timestamp without time zone". Kind fjernes, så både
    // "2026-11-20T10:00:00" og "2026-11-20T10:00:00Z" kan gemmes.
    private static readonly ValueConverter<DateTime, DateTime> LocalTimeConverter =
        new(v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified), v => v);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Booking>(booking =>
        {
            booking.ToTable("bookings");
            booking.HasKey(b => b.Id);

            booking.Property(b => b.StartDate).HasColumnType("timestamp without time zone").HasConversion(LocalTimeConverter);
            booking.Property(b => b.EndDate).HasColumnType("timestamp without time zone").HasConversion(LocalTimeConverter);

            // Snapshot af pris og bil på bookingtidspunktet.
            booking.Property(b => b.PricePerDay).HasPrecision(10, 2);
            booking.Property(b => b.TotalPrice).HasPrecision(10, 2);
            booking.Property(b => b.CarMake).HasMaxLength(50);
            booking.Property(b => b.CarModel).HasMaxLength(50);
            booking.Property(b => b.CarType).HasConversion<string>().HasMaxLength(20);
            booking.Property(b => b.PickupLocation).HasMaxLength(100);

            booking.Property(b => b.CancellationFee).HasPrecision(10, 2);
            booking.Property(b => b.Status).HasConversion<string>().HasMaxLength(20);
            booking.Property(b => b.FailureReason).HasMaxLength(200);

            // Saga-workeren leder efter ventende bookinger og biler, der mangler at blive frigivet.
            booking.HasIndex(b => new { b.Status, b.PaymentDeadline });
            booking.HasIndex(b => b.CarReleasePending);
            booking.HasIndex(b => b.CancellationEventPending);

            // CustomerId og CarId er id'er fra andre services' databaser –
            // ingen foreign keys på tværs af services, kun indexes til opslag.
            booking.HasIndex(b => b.CustomerId);
            booking.HasIndex(b => new { b.CarId, b.Status });

            // DurationInDays og CanBeCancelled beregnes og gemmes ikke.
        });

        modelBuilder.Entity<ProcessedPaymentEvent>(processed =>
        {
            processed.ToTable("processed_payment_events");

            // Samme event (betaling + type) kan kun registreres én gang.
            processed.HasKey(p => new { p.PaymentId, p.EventType });
            processed.Property(p => p.EventType).HasMaxLength(50);
        });

        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.ToTable("idempotency_keys");

            // Nøglen er primærnøgle, så databasen afviser den samme nøgle to gange.
            record.HasKey(r => r.Key);
            record.Property(r => r.Key).HasMaxLength(100);
            record.Property(r => r.RequestHash).HasMaxLength(64);

            // Bookingen ligger i samme database, så her må der gerne være en foreign key.
            record.HasOne(r => r.Booking).WithMany().HasForeignKey(r => r.BookingId);
        });
    }
}
