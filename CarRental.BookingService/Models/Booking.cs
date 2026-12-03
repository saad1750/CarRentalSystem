using CarRental.Shared.Enums;

namespace CarRental.BookingService.Models;

public class Booking
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int CarId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    // ---------- Snapshot ----------
    // Gemmes ved oprettelse og ændres aldrig bagefter. Bookingen viser altid den
    // pris og bil, kunden bookede, selv hvis bilen senere får ny pris, ændres
    // eller slettes i Car Service.

    // Prisen på bookingtidspunktet, så en senere prisændring ikke rammer kunden.
    public decimal PricePerDay { get; set; }

    // Totalprisen låses ved oprettelse og bruges til betaling og annulleringsgebyr.
    public decimal TotalPrice { get; set; }

    public string CarMake { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public CarType CarType { get; set; }
    public string PickupLocation { get; set; } = string.Empty;

    public BookingStatus Status { get; set; } = BookingStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ---------- Saga ----------
    // Senest tidspunkt for betaling. Er bookingen stadig Pending derefter,
    // opgives den, og bilen frigives (se BookingSagaWorker).
    public DateTime PaymentDeadline { get; set; }

    // Hvorfor sagaen fejlede, fx "Payment failed." eller "Payment was not received in time.".
    public string? FailureReason { get; set; }

    // True når bilen skal frigives i Car Service, men det ikke er lykkedes endnu.
    // BookingSagaWorker prøver igen, indtil Car Service svarer.
    public bool CarReleasePending { get; set; }

    // ---------- Betaling ----------
    // Sættes når payment.succeeded er modtaget. En modtaget betaling vinder altid
    // over payment.failed, uanset hvilken rækkefølge de to events kommer i.
    public int? PaymentId { get; set; }
    public DateTime? PaidAt { get; set; }

    // True hvis kunden har betalt, men bookingen ikke kan gennemføres
    // (fx annulleret, eller bilen er booket af en anden efter timeout).
    // Personalet skal så sørge for, at pengene betales tilbage.
    public bool RefundRequired { get; set; }

    // True når booking.cancelled skal sendes til Payment Service, men det ikke er
    // lykkedes endnu (fx RabbitMQ er nede). BookingSagaWorker prøver igen, så en
    // refundering aldrig går tabt.
    public bool CancellationEventPending { get; set; }

    // Det beløb kunden skal have tilbage: totalprisen minus et evt. annulleringsgebyr.
    // Beregnes og gemmes ikke.
    public decimal RefundAmount => TotalPrice - (CancellationFee ?? 0m);
    public DateTime? CancelledAt { get; set; }
    public decimal? CancellationFee { get; set; }

    // Altid mindst 1 dag, selv ved samme-dags leje.
    public int DurationInDays => Math.Max(1, (EndDate.Date - StartDate.Date).Days);

    // Krav: pris pr. dag efter biltype. Bruges kun når snapshottet tages.
    public decimal CalculateTotalPrice() => DurationInDays * PricePerDay;

    // Krav: gratis annullering op til 48 timer før afhentning, ellers 25% gebyr.
    public bool IsWithinFreeCancellationWindow(DateTime now) => (StartDate - now).TotalHours >= 48;

    // Krav: kan ikke annulleres efter afhentning.
    public bool CanBeCancelled => Status is BookingStatus.Pending or BookingStatus.Confirmed;
}
