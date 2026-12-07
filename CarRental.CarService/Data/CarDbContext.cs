using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using Microsoft.EntityFrameworkCore;

namespace CarRental.CarService.Data;

// Car Service ejer sin egen database (cardb).
public class CarDbContext : DbContext
{
    public CarDbContext(DbContextOptions<CarDbContext> options) : base(options) { }

    // Write-model (commands): den autoritative tabel.
    public DbSet<Car> Cars => Set<Car>();

    // Read-model (queries, CQRS): flad, denormaliseret projektion til søgning/GraphQL.
    public DbSet<CarListing> CarListings => Set<CarListing>();

    // Reservationer pr. periode (kalenderen for hver bil).
    public DbSet<CarReservation> CarReservations => Set<CarReservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Car>(car =>
        {
            car.ToTable("cars");
            car.HasKey(c => c.Id);

            car.Property(c => c.Make).HasMaxLength(100).IsRequired();
            car.Property(c => c.Model).HasMaxLength(100).IsRequired();
            car.Property(c => c.Location).HasMaxLength(100).IsRequired();
            car.Property(c => c.PricePerDay).HasPrecision(10, 2);

            // Enums gemmes som tekst, så tabellen kan læses direkte i databasen.
            car.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
            car.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);

            // xmin som concurrency token (se Car.Version).
            car.Property(c => c.Version).IsRowVersion();

            // Søgning filtrerer på status, type og lokation.
            car.HasIndex(c => new { c.Status, c.Type });
            car.HasIndex(c => c.Location);

            // Tombstone: slettede biler er usynlige for alle queries, medmindre
            // man eksplicit kalder IgnoreQueryFilters() (fx admin-oversigt over slettede).
            car.HasQueryFilter(c => !c.IsDeleted);
        });

        modelBuilder.Entity<CarReservation>(reservation =>
        {
            reservation.ToTable("car_reservations");
            reservation.HasKey(r => r.Id);

            // Overlap-tjekket slår op på bil og periode.
            reservation.HasIndex(r => new { r.CarId, r.StartDate, r.EndDate });
        });

        modelBuilder.Entity<CarListing>(listing =>
        {
            listing.ToTable("car_listings");
            listing.HasKey(l => l.CarId);
            listing.Property(l => l.CarId).ValueGeneratedNever(); // samme id som i write-modellen

            listing.Property(l => l.DisplayName).HasMaxLength(201).IsRequired();
            listing.Property(l => l.Make).HasMaxLength(100).IsRequired();
            listing.Property(l => l.Model).HasMaxLength(100).IsRequired();
            listing.Property(l => l.Location).HasMaxLength(100).IsRequired();
            listing.Property(l => l.PricePerDay).HasPrecision(10, 2);
            listing.Property(l => l.Type).HasConversion<string>().HasMaxLength(20);
            listing.Property(l => l.Status).HasConversion<string>().HasMaxLength(20);

            // Indekser valgt efter de filtre søgningen faktisk bruger.
            listing.HasIndex(l => new { l.IsAvailable, l.Type, l.PricePerDay });
            listing.HasIndex(l => l.Location);
        });
    }
}
