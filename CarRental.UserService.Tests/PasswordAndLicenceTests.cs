using CarRental.UserService.Services;

namespace CarRental.UserService.Tests;

// Security test: krav til kodeord, format på kørekortnummer og beskyttelse mod at gætte kodeord.
[TestFixture]
public class PasswordAndLicenceTests
{
    // ---------- Kodeord ----------

    [TestCase("Bilferie2027!")]
    [TestCase("lang sætning med mellemrum")]
    [TestCase("Test123!")] // testbrugernes kodeord skal stadig være gyldigt
    public void ValidatePassword_GoodPassword_IsAccepted(string password)
    {
        Assert.That(UserValidation.ValidatePassword(password, "lars@test.dk"), Is.Null);
    }

    [TestCase("")]
    [TestCase("kort1!")]   // 6 tegn
    [TestCase("1234567")]  // 7 tegn
    public void ValidatePassword_TooShort_IsRejected(string password)
    {
        Assert.That(UserValidation.ValidatePassword(password, "lars@test.dk"), Is.Not.Null);
    }

    [Test]
    public void ValidatePassword_TooLong_IsRejected()
    {
        Assert.That(UserValidation.ValidatePassword(new string('a', 30) + new string('b', 35), "lars@test.dk"),
            Is.Not.Null);
    }

    [TestCase("12345678")]
    [TestCase("password")]
    [TestCase("PASSWORD123")] // store/små bogstaver er ligegyldige
    [TestCase("qwerty123")]
    public void ValidatePassword_CommonPassword_IsRejected(string password)
    {
        Assert.That(UserValidation.ValidatePassword(password, "lars@test.dk"), Is.Not.Null);
    }

    [Test]
    public void ValidatePassword_SameCharacterRepeated_IsRejected()
    {
        Assert.That(UserValidation.ValidatePassword("aaaaaaaaaa", "lars@test.dk"), Is.Not.Null);
    }

    [TestCase("lars@test.dk")]
    [TestCase("Lars2027!")] // indeholder "lars" fra emailen
    public void ValidatePassword_ContainsEmail_IsRejected(string password)
    {
        Assert.That(UserValidation.ValidatePassword(password, "lars@test.dk"), Is.Not.Null);
    }

    // ---------- Kørekortnummer ----------

    [TestCase("12345678")]
    [TestCase("DK12345678")]
    [TestCase("dk 12345678")]
    [TestCase(" DK-12345678 ")]
    public void NormalizeLicenceNumber_DanishFormats_BecomeStandardForm(string input)
    {
        Assert.That(UserValidation.NormalizeLicenceNumber(input), Is.EqualTo("DK-12345678"));
    }

    [TestCase("")]
    [TestCase("1234567")]      // 7 cifre
    [TestCase("123456789")]    // 9 cifre
    [TestCase("DK-1234ABCD")]  // bogstaver
    [TestCase("SE-12345678")]  // andet land
    [TestCase("abc")]
    public void NormalizeLicenceNumber_InvalidFormat_IsRejected(string input)
    {
        Assert.That(UserValidation.NormalizeLicenceNumber(input), Is.Null);
    }

    [Test]
    public void ValidateRegistration_InvalidLicence_GivesFormatError()
    {
        var error = UserValidation.ValidateRegistration("Anna", "anna@test.dk", "Bilferie2027!",
            new DateTime(1995, 1, 1), "kørekort", DateTime.UtcNow.AddYears(5), DateTime.UtcNow);

        Assert.That(error, Is.EqualTo(UserValidation.LicenceFormatError));
    }

    [Test]
    public void ValidateRegistration_WeakPassword_GivesError()
    {
        var error = UserValidation.ValidateRegistration("Anna", "anna@test.dk", "12345678",
            new DateTime(1995, 1, 1), "12345678", DateTime.UtcNow.AddYears(5), DateTime.UtcNow);

        Assert.That(error, Is.Not.Null);
    }

    [Test]
    public void ValidateRegistration_ValidInput_GivesNoError()
    {
        var error = UserValidation.ValidateRegistration("Anna", "anna@test.dk", "Bilferie2027!",
            new DateTime(1995, 1, 1), "DK 12345678", DateTime.UtcNow.AddYears(5), DateTime.UtcNow);

        Assert.That(error, Is.Null);
    }

    // ---------- Beskyttelse mod at gætte kodeord ----------

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public void LoginThrottle_FiveFailures_BlocksFurtherAttempts()
    {
        var throttle = new LoginThrottle(new FakeTime(DateTimeOffset.UtcNow));

        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++)
            throttle.RegisterFailure("lars@test.dk");
        Assert.That(throttle.RetryAfter("lars@test.dk"), Is.Null, "4 forkerte forsøg er stadig tilladt");

        throttle.RegisterFailure("lars@test.dk");
        Assert.That(throttle.RetryAfter("lars@test.dk"), Is.Not.Null, "efter 5 forkerte forsøg er den låst");
    }

    [Test]
    public void LoginThrottle_IsPerEmail_AndIgnoresCase()
    {
        var throttle = new LoginThrottle(new FakeTime(DateTimeOffset.UtcNow));

        for (var i = 0; i < LoginThrottle.MaxFailures; i++)
            throttle.RegisterFailure(" LARS@test.dk");

        Assert.That(throttle.RetryAfter("lars@test.dk"), Is.Not.Null);
        Assert.That(throttle.RetryAfter("mette@test.dk"), Is.Null, "andre brugere påvirkes ikke");
    }

    [Test]
    public void LoginThrottle_OpensAgainAfterTheWindow()
    {
        var time = new FakeTime(DateTimeOffset.UtcNow);
        var throttle = new LoginThrottle(time);
        for (var i = 0; i < LoginThrottle.MaxFailures; i++)
            throttle.RegisterFailure("lars@test.dk");

        time.Now += LoginThrottle.Window;

        Assert.That(throttle.RetryAfter("lars@test.dk"), Is.Null);
    }

    [Test]
    public void LoginThrottle_SuccessfulLogin_ResetsTheCount()
    {
        var throttle = new LoginThrottle(new FakeTime(DateTimeOffset.UtcNow));
        for (var i = 0; i < LoginThrottle.MaxFailures - 1; i++)
            throttle.RegisterFailure("lars@test.dk");

        throttle.Reset("lars@test.dk");
        throttle.RegisterFailure("lars@test.dk");

        Assert.That(throttle.RetryAfter("lars@test.dk"), Is.Null);
    }
}
