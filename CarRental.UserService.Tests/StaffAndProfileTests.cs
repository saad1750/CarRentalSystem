using CarRental.Shared.Enums;
using CarRental.UserService.Auth;
using CarRental.UserService.Data;
using CarRental.UserService.Models;
using CarRental.UserService.Services;
using Microsoft.EntityFrameworkCore;
using UserSvc = CarRental.UserService.Services.UserService;

namespace CarRental.UserService.Tests;

// Tests for "Udfyld profil" (Google-kunder). Oprettelse af medarbejdere testes i UserServiceTests.
[TestFixture]
public class StaffAndProfileTests
{
    private UserSvc _sut = null!;
    private UserDbContext _db = null!;
    private static int _dbCounter;

    [SetUp]
    public void SetUp()
    {
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseInMemoryDatabase($"staff-profile-test-{Interlocked.Increment(ref _dbCounter)}")
            .Options;

        _db = new UserDbContext(options);
        _sut = new UserSvc(_db);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static UpdateProfileRequest Profile(DateTime dateOfBirth, string licence = "DK-12345678", DateTime? expiry = null) =>
        new(null, dateOfBirth, licence, expiry ?? DateTime.UtcNow.Date.AddYears(5));

    // ---------- Udfyld profil (Google-kunder) ----------

    [Test]
    public async Task GoogleCustomer_StartsIncomplete_AndNotEligible()
    {
        var user = await _sut.GetOrCreateGoogleUserAsync(new GoogleUserInfo("g", "ny@gmail.com", "Ny"));

        Assert.That(UserDto.From(user).ProfileComplete, Is.False);
        Assert.That((await _sut.CheckEligibilityAsync(user.Id)).IsEligible, Is.False);
    }

    [Test]
    public async Task UpdateProfile_MakesGoogleCustomerEligible()
    {
        var user = await _sut.GetOrCreateGoogleUserAsync(new GoogleUserInfo("g", "ny@gmail.com", "Ny"));

        var updated = await _sut.UpdateCustomerProfileAsync(user.Id, Profile(new DateTime(1995, 6, 1)));

        Assert.That(updated!.IsProfileComplete, Is.True);
        Assert.That(UserDto.From(updated).ProfileComplete, Is.True);
        Assert.That((await _sut.CheckEligibilityAsync(user.Id)).IsEligible, Is.True);
    }

    [Test]
    public async Task UpdateProfile_Under21_IsCompleteButNotEligible()
    {
        var user = await _sut.GetOrCreateGoogleUserAsync(new GoogleUserInfo("g", "ung@gmail.com", "Ung"));

        await _sut.UpdateCustomerProfileAsync(user.Id, Profile(DateTime.UtcNow.Date.AddYears(-19)));

        var eligibility = await _sut.CheckEligibilityAsync(user.Id);
        Assert.That(eligibility.IsEligible, Is.False);
        Assert.That(eligibility.Reason, Does.Contain("under 21"));
    }

    [Test]
    public async Task UpdateProfile_UnknownCustomer_ReturnsNull()
    {
        Assert.That(await _sut.UpdateCustomerProfileAsync(999, Profile(new DateTime(1990, 1, 1))), Is.Null);
    }

    [Test]
    public async Task UpdateProfile_StaffId_ReturnsNull()
    {
        var employee = await _sut.CreateEmployeeAsync("Ny Medarbejder", "ny@carrental.dk", "Hemmelig1!", "København");

        Assert.That(await _sut.UpdateCustomerProfileAsync(employee!.Id, Profile(new DateTime(1990, 1, 1))), Is.Null);
    }

    [Test]
    public void ValidateProfile_FutureBirthDate_GivesError()
    {
        var today = new DateTime(2026, 12, 7);
        Assert.That(UserValidation.ValidateProfile(Profile(today.AddDays(1)), today), Is.Not.Null);
    }

    [Test]
    public void ValidateProfile_MissingLicence_GivesError()
    {
        Assert.That(UserValidation.ValidateProfile(Profile(new DateTime(1990, 1, 1), licence: " "), DateTime.UtcNow), Is.Not.Null);
    }

    [Test]
    public void ValidateProfile_Valid_GivesNoError()
    {
        Assert.That(UserValidation.ValidateProfile(Profile(new DateTime(1990, 1, 1)), DateTime.UtcNow), Is.Null);
    }
}
