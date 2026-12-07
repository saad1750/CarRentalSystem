using System.Security.Cryptography;
using System.Text;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using CarRental.UserService.Auth;
using CarRental.UserService.Data;
using CarRental.UserService.Models;
using Microsoft.EntityFrameworkCore;

namespace CarRental.UserService.Services;

// Gemmer brugere i PostgreSQL via EF Core (UserDbContext).
public class UserService : IUserService
{
    private readonly UserDbContext _db;

    public UserService(UserDbContext db)
    {
        _db = db;
    }

    // Krav: registrering.
    public async Task<Customer?> RegisterCustomerAsync(Customer customer, string plainTextPassword) =>
        await AddUserAsync(customer, plainTextPassword) ? customer : null;

    // Krav: admin opretter admin/medarbejder. Samme tabel og samme login som kunder –
    // rollen bestemmes af klassen (Admin/Employee), så JWT'en får den rigtige rolle.
    public async Task<User?> CreateStaffAsync(CreateStaffRequest request)
    {
        User staff = request.Role.Trim().Equals(nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase)
            ? new Admin()
            : new Employee { AssignedLocation = request.AssignedLocation?.Trim() ?? string.Empty };

        staff.FullName = request.FullName.Trim();
        staff.Email = request.Email;

        return await AddUserAsync(staff, request.Password) ? staff : null;
    }

    public async Task<List<User>> GetAllStaffAsync() =>
        await _db.Users.AsNoTracking()
            .Where(u => u is Admin || u is Employee)
            .OrderBy(u => u.FullName)
            .ToListAsync();

    // Krav: Google-kunder skal kunne udfylde fødselsdato og kørekort, så 21+/kørekort-tjekket kan godkende dem.
    public async Task<Customer?> UpdateCustomerProfileAsync(int customerId, UpdateProfileRequest request)
    {
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
        if (customer is null)
            return null;

        if (!string.IsNullOrWhiteSpace(request.FullName))
            customer.FullName = request.FullName.Trim();

        customer.DateOfBirth = request.DateOfBirth.Date;
        customer.DriversLicenceNumber = request.DriversLicenceNumber.Trim();
        customer.DriversLicenceExpiry = request.DriversLicenceExpiry.Date;

        await _db.SaveChangesAsync();
        return customer;
    }

    // Fælles for kunder og personale: unik email + BCrypt-hash. false = email allerede i brug.
    private async Task<bool> AddUserAsync(User user, string plainTextPassword)
    {
        user.Email = NormalizeEmail(user.Email);

        if (await _db.Users.AnyAsync(u => u.Email == user.Email))
            return false;

        user.PasswordHash = HashPassword(plainTextPassword);
        _db.Users.Add(user);

        try
        {
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException)
        {
            // To samtidige registreringer med samme email: det unikke index i databasen
            // afviser den ene, selvom begge nåede forbi tjekket ovenfor.
            _db.Entry(user).State = EntityState.Detached;
            return false;
        }
    }

    // Krav: login – én tabel for alle roller, så ét opslag er nok.
    // BCrypt-hashen indeholder sit eget salt, så vi henter brugeren på email
    // og verificerer kodeordet bagefter (man kan ikke slå op på hashen).
    public async Task<User?> LoginAsync(string email, string plainTextPassword)
    {
        var normalized = NormalizeEmail(email);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == normalized);

        if (user is null || !VerifyPassword(plainTextPassword, user.PasswordHash, out var needsRehash))
            return null;

        // Gamle SHA256-hashes (fra før BCrypt) opgraderes stille ved første login,
        // så eksisterende databaser ikke skal nulstilles.
        if (needsRehash)
        {
            user.PasswordHash = HashPassword(plainTextPassword);
            await _db.SaveChangesAsync();
        }

        return user;
    }

    // Krav: Google-login. Google har allerede verificeret emailen (tjekket i GoogleTokenValidator),
    // så en eksisterende bruger med samme email kobles på – ellers oprettes en ny kunde.
    // Nye Google-kunder har ingen fødselsdato/kørekort endnu og er derfor ikke
    // "eligible" før profilen er udfyldt.
    public async Task<User> GetOrCreateGoogleUserAsync(GoogleUserInfo googleUser)
    {
        var email = NormalizeEmail(googleUser.Email);

        var existing = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email);
        if (existing is not null)
            return existing;

        var customer = new Customer
        {
            FullName = googleUser.FullName,
            Email = email,
            PasswordHash = string.Empty // ingen lokalt kodeord – kan kun logge ind via Google
        };

        _db.Customers.Add(customer);

        try
        {
            await _db.SaveChangesAsync();
            return customer;
        }
        catch (DbUpdateException)
        {
            // Samme Google-bruger loggede ind to gange samtidig – brug den der blev gemt.
            _db.Entry(customer).State = EntityState.Detached;
            return await _db.Users.AsNoTracking().FirstAsync(u => u.Email == email);
        }
    }

    public Task<User?> GetUserByIdAsync(int userId) =>
        _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);

    public Task<Customer?> GetCustomerByIdAsync(int customerId) =>
        _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId);

    public Task<List<Customer>> GetAllCustomersAsync() =>
        _db.Customers.AsNoTracking().OrderBy(c => c.FullName).ToListAsync();

    // Krav: eligibility-tjek som Booking Service kalder før booking oprettes.
    public async Task<CustomerEligibilityDto> CheckEligibilityAsync(int customerId)
    {
        var customer = await GetCustomerByIdAsync(customerId);

        if (customer is null)
        {
            return new CustomerEligibilityDto
            {
                CustomerId = customerId,
                IsEligible = false,
                Reason = "Customer not found"
            };
        }

        if (!customer.IsEligibleToRent)
        {
            var reason = customer.Age < 21
                ? "Customer is under 21 years old"
                : "Customer does not have a valid driver's licence";

            return new CustomerEligibilityDto
            {
                CustomerId = customerId,
                IsEligible = false,
                Reason = reason
            };
        }

        return new CustomerEligibilityDto
        {
            CustomerId = customerId,
            IsEligible = true
        };
    }

    // Krav: kodeord gemmes aldrig i klartekst. BCrypt (work factor 11) med indbygget salt.
    // internal, så testdata kan bruge samme hashing.
    internal static string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password);

    // needsRehash = true når hashen er det gamle SHA256-format og bør opgraderes.
    internal static bool VerifyPassword(string password, string storedHash, out bool needsRehash)
    {
        needsRehash = false;

        if (string.IsNullOrEmpty(storedHash))
            return false; // fx Google-brugere uden lokalt kodeord

        if (storedHash.StartsWith("$2"))
            return BCrypt.Net.BCrypt.Verify(password, storedHash);

        // Bagudkompatibilitet: usaltet SHA256 (base64) fra den første version.
        var legacy = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(legacy), Encoding.UTF8.GetBytes(storedHash)))
            return false;

        needsRehash = true;
        return true;
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
