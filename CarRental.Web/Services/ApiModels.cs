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

// Svar fra User Service (GET/POST /api/v1/users/staff) – admins og medarbejdere.
public record StaffInfo(int Id, string FullName, string Email, string Role, string? AssignedLocation);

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

    // Illustration pr. biltype (wwwroot/img/cars/*.svg) – bruges hvis der ikke er et foto.
    public static string CarImage(CarType type) => $"/img/cars/{type.ToString().ToLowerInvariant()}.svg";

    // Foto af bilen: wwwroot/img/cars/photos/<mærke>-<model>.jpg, fx "toyota-rav4-hybrid.jpg".
    // Findes filen ikke, skifter <img onerror> til illustrationen (CarImage).
    public static string CarPhoto(string make, string model) =>
        $"/img/cars/photos/{Regex.Replace($"{make} {model}".ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-')}.jpg";

    // Fællesfoto for en biltype: wwwroot/img/cars/photos/type-<biltype>.jpg, fx "type-suv.jpg".
    public static string CarTypePhoto(CarType type) => $"/img/cars/photos/type-{type.ToString().ToLowerInvariant()}.jpg";

    // Rækkefølge hvis bilens eget foto mangler: fællesfoto for typen, derefter tegningen (se carImgFallback i _Layout).
    public static string CarFallbacks(CarType type) => $"{CarTypePhoto(type)}|{CarImage(type)}";

    // Dansk talformat (1.099 kr.) uden at afhænge af containerens sprogindstilling.
    private static readonly NumberFormatInfo Danish = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Kr(decimal amount) => amount.ToString("N0", Danish) + " kr.";
    public static string Kr2(decimal amount) => amount.ToString("N2", Danish) + " kr.";

    public static string CarStatus(CarStatus status) => status switch
    {
        Services.CarStatus.Available => "Ledig",
        Services.CarStatus.Reserved => "Reserveret",
        Services.CarStatus.RentedOut => "Udlejet",
        Services.CarStatus.InMaintenance => "På værksted",
        _ => status.ToString()
    };
}
