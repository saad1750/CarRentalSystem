using System.Security.Cryptography;
using System.Text;
using CarRental.UserService.Auth;
using CarRental.UserService.Data;
using CarRental.UserService.Models;
using Microsoft.EntityFrameworkCore;
using UserSvc = CarRental.UserService.Services.UserService;

namespace CarRental.UserService.Tests;

[TestFixture]
public class UserServiceTests
{
    private UserSvc _sut = null!;
    private UserDbContext _db = null!;

    // Tæller, så hver test får sin egen database i hukommelsen.
    private static int _dbCounter;

    [SetUp]
    public void SetUp()
    {
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseInMemoryDatabase($"user-test-{Interlocked.Increment(ref _dbCounter)}")
            .Options;

        _db = new UserDbContext(options);
        _sut = new UserSvc(_db);
    }

    private static Customer NewCustomer(string email, DateTime dateOfBirth, DateTime licenceExpiry, string licence = "DK-12345678") => new()
    {
        FullName = "Test Kunde",
        Email = email,
        DateOfBirth = dateOfBirth,
        DriversLicenceNumber = licence,
        DriversLicenceExpiry = licenceExpiry
    };

    // ---------- Registrering og login ----------

    [Test]
    public async Task Register_NewEmail_GetsIdAndHashedPassword()
    {
        var customer = NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5));

        var result = await _sut.RegisterCustomerAsync(customer, "Secret123!");

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.GreaterThan(0));
        Assert.That(result.PasswordHash, Is.Not.EqualTo("Secret123!"));
    }

    [Test]
    public async Task Register_EmailAlreadyUsed_ReturnsNull()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw");

        var second = await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1990, 1, 1), DateTime.UtcNow.AddYears(5)), "pw");

        Assert.That(second, Is.Null);
    }

    [Test]
    public async Task Login_CorrectPassword_ReturnsUser()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "Hemmelig1!");

        var user = await _sut.LoginAsync("anna@test.dk", "Hemmelig1!");

        Assert.That(user, Is.Not.Null);
    }

    [Test]
    public async Task Login_WrongPassword_ReturnsNull()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "Hemmelig1!");

        var user = await _sut.LoginAsync("anna@test.dk", "forkert");

        Assert.That(user, Is.Null);
    }

    [Test]
    public async Task Register_StoresBcryptHash()
    {
        var result = await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "Secret123!");

        Assert.That(result!.PasswordHash, Does.StartWith("$2"));
    }

    [Test]
    public async Task Login_EmailIsCaseInsensitive()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("Anna@Test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "Hemmelig1!");

        var user = await _sut.LoginAsync("  anna@TEST.dk ", "Hemmelig1!");

        Assert.That(user, Is.Not.Null);
    }

    [Test]
    public async Task Login_LegacySha256Hash_WorksAndIsUpgradedToBcrypt()
    {
        var legacyHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("Test123!")));
        var customer = NewCustomer("gammel@test.dk", new DateTime(1990, 1, 1), DateTime.UtcNow.AddYears(5));
        customer.PasswordHash = legacyHash;
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var user = await _sut.LoginAsync("gammel@test.dk", "Test123!");

        Assert.That(user, Is.Not.Null);
        Assert.That(user!.PasswordHash, Does.StartWith("$2"));
    }

    [Test]
    public void VerifyPassword_EmptyHash_ReturnsFalse()
    {
        Assert.That(UserSvc.VerifyPassword("hvadsomhelst", "", out _), Is.False);
    }

    // ---------- Google-login ----------

    [Test]
    public async Task Google_NewEmail_CreatesCustomerWithoutPassword()
    {
        var user = await _sut.GetOrCreateGoogleUserAsync(new GoogleUserInfo("g-123", "ny@gmail.com", "Ny Bruger"));

        Assert.That(user, Is.InstanceOf<Customer>());
        Assert.That(user.Id, Is.GreaterThan(0));
        Assert.That(user.PasswordHash, Is.Empty);
        // Kan ikke logge ind med kodeord, kun via Google
        Assert.That(await _sut.LoginAsync("ny@gmail.com", ""), Is.Null);
    }

    [Test]
    public async Task Google_ExistingEmail_ReturnsSameUser()
    {
        var existing = await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw");

        var user = await _sut.GetOrCreateGoogleUserAsync(new GoogleUserInfo("g-1", "ANNA@test.dk", "Anna"));

        Assert.That(user.Id, Is.EqualTo(existing!.Id));
    }

    // ---------- Eligibility: 21+ og gyldigt kørekort ----------

    [Test]
    public async Task Eligibility_AdultWithValidLicence_IsEligible()
    {
        var customer = await _sut.RegisterCustomerAsync(
            NewCustomer("anna@test.dk", new DateTime(1995, 5, 10), DateTime.UtcNow.AddYears(5)), "pw");

        var result = await _sut.CheckEligibilityAsync(customer!.Id);

        Assert.That(result.IsEligible, Is.True);
    }

    [Test]
    public async Task Eligibility_Under21_IsRejected()
    {
        var customer = await _sut.RegisterCustomerAsync(
            NewCustomer("mads@test.dk", DateTime.UtcNow.AddYears(-19), DateTime.UtcNow.AddYears(5)), "pw");

        var result = await _sut.CheckEligibilityAsync(customer!.Id);

        Assert.That(result.IsEligible, Is.False);
        Assert.That(result.Reason, Is.EqualTo("Customer is under 21 years old"));
    }

    [Test]
    public async Task Eligibility_ExpiredLicence_IsRejected()
    {
        var customer = await _sut.RegisterCustomerAsync(
            NewCustomer("sara@test.dk", new DateTime(1988, 1, 1), DateTime.UtcNow.AddDays(-1)), "pw");

        var result = await _sut.CheckEligibilityAsync(customer!.Id);

        Assert.That(result.IsEligible, Is.False);
        Assert.That(result.Reason, Is.EqualTo("Customer does not have a valid driver's licence"));
    }

    [Test]
    public async Task Eligibility_LicenceExpiresDuringRental_IsRejected()
    {
        // Kørekortet gælder i dag, men udløber før bilen skal afleveres.
        var customer = await _sut.RegisterCustomerAsync(
            NewCustomer("ole@test.dk", new DateTime(1990, 1, 1), DateTime.UtcNow.AddDays(10)), "pw");

        var result = await _sut.CheckEligibilityAsync(customer!.Id, validUntil: DateTime.UtcNow.AddDays(15));

        Assert.That(result.IsEligible, Is.False);
        Assert.That(result.Reason, Is.EqualTo(UserSvc.LicenceExpiresDuringRental));
    }

    [Test]
    public async Task Eligibility_LicenceValidThroughWholeRental_IsEligible()
    {
        var customer = await _sut.RegisterCustomerAsync(
            NewCustomer("ole@test.dk", new DateTime(1990, 1, 1), DateTime.UtcNow.AddDays(20)), "pw");

        var result = await _sut.CheckEligibilityAsync(customer!.Id, validUntil: DateTime.UtcNow.AddDays(15));

        Assert.That(result.IsEligible, Is.True);
    }

    [Test]
    public async Task Eligibility_UnknownCustomer_IsRejected()
    {
        var result = await _sut.CheckEligibilityAsync(999);

        Assert.That(result.IsEligible, Is.False);
        Assert.That(result.Reason, Is.EqualTo("Customer not found"));
    }

    // ---------- Customer-modellen ----------

    [Test]
    public void Customer_Exactly21Today_IsEligible()
    {
        var customer = NewCustomer("x", DateTime.UtcNow.Date.AddYears(-21), DateTime.UtcNow.AddYears(1));

        Assert.That(customer.Age, Is.EqualTo(21));
        Assert.That(customer.IsEligibleToRent, Is.True);
    }

    [Test]
    public void Customer_Turns21Tomorrow_IsNotEligible()
    {
        var customer = NewCustomer("x", DateTime.UtcNow.Date.AddYears(-21).AddDays(1), DateTime.UtcNow.AddYears(1));

        Assert.That(customer.Age, Is.EqualTo(20));
        Assert.That(customer.IsEligibleToRent, Is.False);
    }

    [Test]
    public void Customer_NoLicenceNumber_IsNotEligible()
    {
        var customer = NewCustomer("x", new DateTime(1990, 1, 1), DateTime.UtcNow.AddYears(1), licence: "");

        Assert.That(customer.HasValidLicence, Is.False);
        Assert.That(customer.IsEligibleToRent, Is.False);
    }

    // ---------- Medarbejdere (oprettes af admin) ----------

    [Test]
    public async Task CreateEmployee_GetsEmployeeRole_AndCanLogIn()
    {
        var employee = await _sut.CreateEmployeeAsync("Sara Skranke", " Sara@CarRental.dk ", "Secret123!", "København");

        Assert.That(employee, Is.Not.Null);
        Assert.That(employee!.Role, Is.EqualTo(CarRental.Shared.Enums.UserRole.Employee));
        Assert.That(employee.Email, Is.EqualTo("sara@carrental.dk"));
        Assert.That(employee.PasswordHash, Is.Not.EqualTo("Secret123!"));

        var loggedIn = await _sut.LoginAsync("sara@carrental.dk", "Secret123!");
        Assert.That(loggedIn, Is.InstanceOf<Employee>());
    }

    [Test]
    public async Task CreateEmployee_EmailUsedByCustomer_ReturnsNull()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw1234");

        var employee = await _sut.CreateEmployeeAsync("Anna", "anna@test.dk", "Secret123!", "København");

        Assert.That(employee, Is.Null);
        Assert.That(await _db.Employees.CountAsync(), Is.EqualTo(0));
    }

    [Test]
    public async Task GetAllEmployees_ReturnsOnlyEmployees()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw1234");
        await _sut.CreateEmployeeAsync("Bo", "bo@carrental.dk", "Secret123!", "København");

        var employees = await _sut.GetAllEmployeesAsync();

        Assert.That(employees.Select(e => e.Email), Is.EqualTo(new[] { "bo@carrental.dk" }));
    }

    [Test]
    public async Task UpdateEmployee_ChangesDetails_AndKeepsPasswordWhenEmpty()
    {
        var employee = (await _sut.CreateEmployeeAsync("Bo", "bo@carrental.dk", "Secret123!", "København"))!;

        var (result, updated) = await _sut.UpdateEmployeeAsync(employee.Id, "Bo Hansen", "bo.hansen@carrental.dk", "Aarhus", newPassword: null);

        Assert.That(result, Is.EqualTo(CarRental.UserService.Services.EmployeeChange.Ok));
        Assert.That(updated!.FullName, Is.EqualTo("Bo Hansen"));
        Assert.That(updated.AssignedLocation, Is.EqualTo("Aarhus"));
        Assert.That(await _sut.LoginAsync("bo.hansen@carrental.dk", "Secret123!"), Is.Not.Null);
    }

    [Test]
    public async Task UpdateEmployee_NewPassword_OldNoLongerWorks()
    {
        var employee = (await _sut.CreateEmployeeAsync("Bo", "bo@carrental.dk", "Secret123!", "København"))!;

        await _sut.UpdateEmployeeAsync(employee.Id, "Bo", "bo@carrental.dk", "København", newPassword: "NytKode456!");

        Assert.That(await _sut.LoginAsync("bo@carrental.dk", "Secret123!"), Is.Null);
        Assert.That(await _sut.LoginAsync("bo@carrental.dk", "NytKode456!"), Is.Not.Null);
    }

    [Test]
    public async Task UpdateEmployee_EmailOfAnotherUser_IsRejected()
    {
        await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw1234");
        var employee = (await _sut.CreateEmployeeAsync("Bo", "bo@carrental.dk", "Secret123!", "København"))!;

        var (result, _) = await _sut.UpdateEmployeeAsync(employee.Id, "Bo", "anna@test.dk", "København", null);

        Assert.That(result, Is.EqualTo(CarRental.UserService.Services.EmployeeChange.EmailTaken));
    }

    [Test]
    public async Task UpdateOrDelete_CustomerId_IsNotFound()
    {
        // Kun medarbejdere kan rettes/slettes her – en kunde (eller admin) kan ikke rammes via disse metoder.
        var customer = (await _sut.RegisterCustomerAsync(NewCustomer("anna@test.dk", new DateTime(1995, 1, 1), DateTime.UtcNow.AddYears(5)), "pw1234"))!;

        var (result, _) = await _sut.UpdateEmployeeAsync(customer.Id, "X", "x@test.dk", "København", null);

        Assert.That(result, Is.EqualTo(CarRental.UserService.Services.EmployeeChange.NotFound));
        Assert.That(await _sut.DeleteEmployeeAsync(customer.Id), Is.False);
        Assert.That(await _db.Customers.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteEmployee_RemovesEmployee_WhoCanNoLongerLogIn()
    {
        var employee = (await _sut.CreateEmployeeAsync("Bo", "bo@carrental.dk", "Secret123!", "København"))!;

        var deleted = await _sut.DeleteEmployeeAsync(employee.Id);

        Assert.That(deleted, Is.True);
        Assert.That(await _sut.LoginAsync("bo@carrental.dk", "Secret123!"), Is.Null);
    }
}
