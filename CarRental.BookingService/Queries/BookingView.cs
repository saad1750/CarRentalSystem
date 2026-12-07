using CarRental.BookingService.Models;
using CarRental.Shared.Enums;

namespace CarRental.BookingService.Queries;

// CQRS: læsemodellen. Det, en kunde eller en medarbejder ser om en booking.
//
// Den er adskilt fra skrivemodellen (Models/Booking.cs), som også indeholder sagaens
// interne felter (CarReleasePending, CancellationEventPending osv.). Læsemodellen
// viser kun det, klienterne skal bruge, og har færdigberegnede felter
// (DurationInDays, RefundAmount, CanBeCancelled), så frontenden ikke selv skal regne.
public class BookingView
{
    public int Id { get; init; }
    public int CustomerId { get; init; }

    // Bilen, som den så ud da bookingen blev lavet (snapshot).
    public int CarId { get; init; }
    public string CarMake { get; init; } = string.Empty;
    public string CarModel { get; init; } = string.Empty;
    public CarType CarType { get; init; }
    public string PickupLocation { get; init; } = string.Empty;

    public DateTime StartDate { get; init; }
    public DateTime EndDate { get; init; }
    public int DurationInDays { get; init; }

    public decimal PricePerDay { get; init; }
    public decimal TotalPrice { get; init; }

    public BookingStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }

    // Betaling
    public DateTime PaymentDeadline { get; init; }
    public int? PaymentId { get; init; }
    public DateTime? PaidAt { get; init; }

    // Annullering og refundering
    public DateTime? CancelledAt { get; init; }
    public decimal? CancellationFee { get; init; }
    public decimal? RefundAmount { get; init; }   // kun sat for annullerede bookinger
    public bool RefundRequired { get; init; }
    public string? FailureReason { get; init; }

    public bool CanBeCancelled { get; init; }

    public static BookingView From(Booking booking) => new()
    {
        Id = booking.Id,
        CustomerId = booking.CustomerId,
        CarId = booking.CarId,
        CarMake = booking.CarMake,
        CarModel = booking.CarModel,
        CarType = booking.CarType,
        PickupLocation = booking.PickupLocation,
        StartDate = booking.StartDate,
        EndDate = booking.EndDate,
        DurationInDays = booking.DurationInDays,
        PricePerDay = booking.PricePerDay,
        TotalPrice = booking.TotalPrice,
        Status = booking.Status,
        CreatedAt = booking.CreatedAt,
        PaymentDeadline = booking.PaymentDeadline,
        PaymentId = booking.PaymentId,
        PaidAt = booking.PaidAt,
        CancelledAt = booking.CancelledAt,
        CancellationFee = booking.CancellationFee,
        RefundAmount = booking.Status is BookingStatus.CancelledFree or BookingStatus.CancelledWithFee
            ? booking.RefundAmount
            : null,
        RefundRequired = booking.RefundRequired,
        FailureReason = booking.FailureReason,
        CanBeCancelled = booking.CanBeCancelled
    };
}
