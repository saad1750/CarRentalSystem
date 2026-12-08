using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Samme værdier som enums i CarRental.Shared (JSON sendes som tal).
public enum CarType { Economy, Compact, SUV, Luxury, Van }
public enum CarStatus { Available, Reserved, RentedOut, InMaintenance }

// Svar fra Car Service (REST: GET /api/v1/cars/{id}; GraphQL: cars(onlyAvailable: false) til flåden).
public record CarInfo(
    int Id, string Make, string Model, CarType Type, int PassengerCapacity,
    decimal PricePerDay, string Location, CarStatus Status);

// Svar fra User Service (GET /api/v1/users og /api/v1/users/{id}).
public record CustomerInfo(
    int Id, string FullName, string Email, DateTime DateOfBirth, string DriversLicenceNumber,
    DateTime DriversLicenceExpiry, int Age, bool IsEligibleToRent, bool ProfileComplete = true);

// Én side af en liste fra et API (bilsøgning via GraphQL carsPage, bookinghistorik via REST-headers).
public record PagedList<T>(List<T> Items, int Page, int PageSize, int TotalCount, int TotalPages)
{
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;
    public static PagedList<T> Empty(int pageSize) => new(new List<T>(), 1, pageSize, 0, 0);

    // Til side-navigationen (Pages/Shared/_Pager.cshtml).
    public PagerInfo ToPager(string itemName) => new(Page, TotalPages, TotalCount, itemName);
}

// Det, side-navigationen skal bruge. ItemName er fx "biler" eller "bookinger".
public record PagerInfo(int Page, int TotalPages, int TotalCount, string ItemName);

// Svar fra User Service (GET/POST /api/v1/users/employees, kun admin).
public record EmployeeInfo(int Id, string FullName, string Email, string AssignedLocation, DateTime CreatedAt);

// Resultat af et API-kald: enten en værdi, eller en fejl der kan vises til brugeren.
public record ApiResult<T>(T? Value, string? Error)
{
    public bool Ok => Error is null;
    public static ApiResult<T> Success(T value) => new(value, null);
    public static ApiResult<T> Fail(string error) => new(default, error);
}

// Fælles kode for alle API-klienter: fejlhåndtering og oversættelse af statuskoder.
public abstract class ApiClientBase
{
    protected readonly HttpClient Http;

    protected ApiClientBase(HttpClient http)
    {
        Http = http;
    }

    // T = bool bruges til kald, hvor svaret ikke har noget indhold (fx DELETE).
    protected async Task<ApiResult<T>> SendAsync<T>(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        try
        {
            using var response = await call();
            if (!response.IsSuccessStatusCode)
                return ApiResult<T>.Fail(await DescribeErrorAsync(response, ct));

            if (typeof(T) == typeof(bool))
                return ApiResult<T>.Success((T)(object)true);

            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
            return value is null ? ApiResult<T>.Fail("Tomt svar fra tjenesten.") : ApiResult<T>.Success(value);
        }
        catch (HttpRequestException)
        {
            return ApiResult<T>.Fail("Tjenesten svarer ikke lige nu. Prøv igen om lidt.");
        }
    }

    private static async Task<string> DescribeErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');

        // Services sender korte tekstbeskeder ved 400/409 (fx "Car is no longer available.").
        var text = string.IsNullOrWhiteSpace(body) || body.StartsWith('{') ? null : body;

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Du skal logge ind igen.",
            HttpStatusCode.Forbidden => "Du har ikke adgang til dette.",
            HttpStatusCode.NotFound => "Blev ikke fundet.",
            HttpStatusCode.Conflict => text ?? "Konflikt – prøv igen.",
            HttpStatusCode.BadRequest => text ?? "Ugyldige oplysninger.",
            _ => $"Tjenesten svarer ikke lige nu ({(int)response.StatusCode})."
        };
    }
}

// Danske tekster og CSS-klasser til visning.
public static class Labels
{
    // Dansk kørekortnummer: 8 cifre, evt. med "DK" foran (samme regel som User Service' UserValidation).
    // Skrevet uden (?i), så browserens JavaScript-validering også forstår det.
    public const string LicencePattern = @"^\s*([Dd][Kk][\s-]?)?\d{8}\s*$";
    public const string LicenceError = "Kørekortnummeret skal være 8 cifre, fx 12345678 eller DK-12345678.";

    public static string CarType(CarType type) => type switch
    {
        Services.CarType.Economy => "Economy",
        Services.CarType.Compact => "Compact",
        Services.CarType.SUV => "SUV",
        Services.CarType.Luxury => "Luksus",
        Services.CarType.Van => "Minibus",
        _ => type.ToString()
    };

    public static (string Text, string Css) BookingStatus(BookingStatus status) => status switch
    {
        Services.BookingStatus.Pending => ("Afventer betaling", "status-pending"),
        Services.BookingStatus.Confirmed => ("Bekræftet", "status-ok"),
        Services.BookingStatus.CancelledFree => ("Annulleret (gratis)", "status-info"),
        Services.BookingStatus.CancelledWithFee => ("Annulleret (gebyr)", "status-info"),
        Services.BookingStatus.PickedUp => ("Afhentet", "status-ok"),
        Services.BookingStatus.Completed => ("Afleveret", "status-info"),
        Services.BookingStatus.Failed => ("Fejlet", "status-error"),
        _ => (status.ToString(), "status-info")
    };

    // GraphQL sender biltypen som tekst (ECONOMY, COMPACT, ...).
    public static CarType ParseCarType(string type) =>
        Enum.TryParse<CarType>(type.Replace("_", ""), ignoreCase: true, out var t) ? t : Services.CarType.Economy;

    public static string CarType(string type) => CarType(ParseCarType(type));

    // Foto ud fra GraphQL's displayName, fx "Toyota RAV4 Hybrid".
    public static string CarPhoto(string displayName) => CarPhoto(displayName, "");

    // Neutral guld-silhuet pr. biltype (wwwroot/img/cars/silhouette-*.svg) – bruges hvis der ikke er et foto.
    // Neutral med vilje: et foto af en bestemt model under et andet navn ville snyde kunden.
    public static string CarImage(CarType type) => $"/img/cars/silhouette-{type.ToString().ToLowerInvariant()}.svg";

    // Foto af bilen: wwwroot/img/cars/photos/<mærke>-<model>.jpg, fx "toyota-rav4-hybrid.jpg".
    // Findes filen ikke, skifter <img onerror> til illustrationen (CarImage).
    public static string CarPhoto(string make, string model) =>
        $"/img/cars/photos/{Regex.Replace($"{make} {model}".ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-')}.jpg";

    // Fællesfoto for en biltype: wwwroot/img/cars/photos/type-<biltype>.jpg, fx "type-suv.jpg".
    public static string CarTypePhoto(CarType type) => $"/img/cars/photos/type-{type.ToString().ToLowerInvariant()}.jpg";

    // Hvis bilens eget foto mangler, vises silhuetten for typen (se carImgFallback i _Layout).
    public static string CarFallbacks(CarType type) => CarImage(type);

    // Lille mærke på bilkortet, fx "El" eller "Sportsvogn". Ud fra modelnavnet, da Car Service
    // ikke har et felt for brændstof eller karrosseri.
    public static string? CarBadge(string displayName, CarType type, decimal pricePerDay)
    {
        var name = displayName.ToLowerInvariant();
        string[] electric = { "taycan", "polestar", "id.", " i4", "model y", "model 3", "e-tron" };
        string[] sport = { "mustang", "911", " m4", "rs6", "amg", "corvette" };
        if (electric.Any(e => name.Contains(e))) return "El";
        if (sport.Any(e => name.Contains(e))) return "Sportsvogn";
        if (type == Services.CarType.Luxury || pricePerDay >= 1500m) return "Premium";
        return null;
    }

    // Hvad koster det at annullere nu? Samme regel som Booking Service:
    // gratis til og med 48 timer før afhentning, derefter 25 % gebyr.
    public static (bool Free, decimal Fee, decimal Refund) CancellationPreview(DateTime startUtc, decimal totalPrice, bool paid)
    {
        var free = (startUtc.ToUniversalTime() - DateTime.UtcNow).TotalHours >= 48;
        var fee = free ? 0m : Math.Round(totalPrice * 0.25m, 2);
        return (free, fee, paid ? totalPrice - fee : 0m);
    }

    // Dansk talformat (1.099 kr.) uden at afhænge af containerens sprogindstilling.
    private static readonly NumberFormatInfo Danish = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Kr(decimal amount) => amount.ToString("N0", Danish) + " kr.";
    public static string Kr2(decimal amount) => amount.ToString("N2", Danish) + " kr.";

    // "Forsinket 3 t" under et døgn, ellers "Forsinket 18 dage". end = aftalt aflevering.
    public static string Overdue(DateTime end)
    {
        var late = DateTime.UtcNow - end.ToUniversalTime();
        if (late.TotalHours < 24)
            return $"Forsinket {Math.Max(1, (int)late.TotalHours)} t";

        var days = (int)late.TotalDays;
        return $"Forsinket {days} {(days == 1 ? "dag" : "dage")}";
    }

    // De to statusser, en bil selv kan have: i drift eller på værksted.
    // Om den er udlejet eller booket, kommer fra bookingerne (se flådesiden).
    public static readonly CarStatus[] OperationalStatuses = { Services.CarStatus.Available, Services.CarStatus.InMaintenance };

    // Rollen fra JWT'en ("Customer", "Employee", "Admin") på dansk.
    public static string Role(string? role) => role switch
    {
        "Customer" => "Kunde",
        "Employee" => "Medarbejder",
        "Admin" => "Admin",
        _ => role ?? ""
    };

    public static string CarStatus(CarStatus status) => status switch
    {
        Services.CarStatus.Available => "Ledig",
        Services.CarStatus.Reserved => "Reserveret",
        Services.CarStatus.RentedOut => "Udlejet",
        Services.CarStatus.InMaintenance => "På værksted",
        _ => status.ToString()
    };
}
