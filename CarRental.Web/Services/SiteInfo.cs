namespace CarRental.Web.Services;

// Firmaoplysninger, der vises i header, forside og footer.
// Samlet ét sted, så de kun skal rettes her. Adresse, telefon og CVR er eksempler til semesterprojektet.
public static class SiteInfo
{
    public const string Name = "CarRental";
    public const string Tagline = "Biludlejning i København";
    public const string Slogan = "Det handler om oplevelsen";

    public const string Phone = "+45 70 12 34 56";
    public const string PhoneLink = "tel:+4570123456";
    public const string Email = "kontakt@carrental.dk";
    public const string Cvr = "12345678";

    public const string Street = "Lufthavnsboulevarden 6";
    public const string City = "2770 Kastrup";
    public static string Address => $"{Street}, {City}";

    // Google Maps uden API-nøgle (indlejret kort ud fra adressen).
    public static string MapUrl =>
        $"https://maps.google.com/maps?q={Uri.EscapeDataString(Address)}&z=14&output=embed";

    public static readonly (string Day, string Hours)[] OpeningHours =
    {
        ("Mandag", "07:00 - 21:00"),
        ("Tirsdag", "07:00 - 21:00"),
        ("Onsdag", "07:00 - 21:00"),
        ("Torsdag", "07:00 - 21:00"),
        ("Fredag", "07:00 - 21:00"),
        ("Lørdag", "08:00 - 18:00"),
        ("Søndag", "Lukket")
    };

    // Lukket om søndagen: ingen afhentning eller aflevering (samme regel som Booking Service).
    public const string ClosedDayMessage = "Vi har lukket om søndagen, så bilen kan ikke hentes eller afleveres den dag.";

    public static bool IsClosed(DateTime date) => date.DayOfWeek == DayOfWeek.Sunday;

    // Første åbne dag fra og med date.
    public static DateTime NextOpenDay(DateTime date) => IsClosed(date) ? date.Date.AddDays(1) : date.Date;
}
