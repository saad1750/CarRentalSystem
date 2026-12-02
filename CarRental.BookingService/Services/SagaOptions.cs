namespace CarRental.BookingService.Services;

// Indstillinger for booking-sagaen (sektionen "Saga" i appsettings.json).
public class SagaOptions
{
    public const string SectionName = "Saga";

    // Så længe venter en booking på betaling, før den opgives og bilen frigives.
    public int PaymentTimeoutMinutes { get; set; } = 15;

    // Så ofte tjekker BookingSagaWorker for udløbne bookinger og fejlede frigivelser.
    public int CheckIntervalSeconds { get; set; } = 30;
}
