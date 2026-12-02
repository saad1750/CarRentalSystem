using CarRental.UserService.Auth;
using CarRental.UserService.Models;
using MsOptions = Microsoft.Extensions.Options.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CarRental.UserService.Tests;

[TestFixture]
public class JwtTokenServiceTests
{
    private static readonly JwtOptions Settings = new()
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        Key = "test-key-som-er-mindst-32-tegn-lang!!",
        ExpiresMinutes = 30
    };

    private static JwtTokenService CreateSut() => new(MsOptions.Create(Settings));

    [TestCase(typeof(Customer), "Customer")]
    [TestCase(typeof(Admin), "Admin")]
    [TestCase(typeof(Employee), "Employee")]
    public async Task Token_ContainsRoleAndUserId_AndValidates(Type userType, string expectedRole)
    {
        var user = (User)Activator.CreateInstance(userType)!;
        user.Id = 42;
        user.FullName = "Test Person";
        user.Email = "test@test.dk";

        var token = CreateSut().CreateToken(user);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtTokenService.CreateValidationParameters(Settings));

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.ClaimsIdentity.FindFirst(JwtTokenService.RoleClaim)?.Value, Is.EqualTo(expectedRole));
        Assert.That(result.ClaimsIdentity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, Is.EqualTo("42"));
        Assert.That(result.ClaimsIdentity.Name, Is.EqualTo("Test Person"));
    }

    [Test]
    public async Task Token_SignedWithOtherKey_IsRejected()
    {
        var token = CreateSut().CreateToken(new Customer { Id = 1, FullName = "x", Email = "x@x.dk" });

        var otherKey = new JwtOptions { Issuer = Settings.Issuer, Audience = Settings.Audience, Key = "en-helt-anden-noegle-paa-mindst-32-tegn" };
        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtTokenService.CreateValidationParameters(otherKey));

        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ShortKey_Throws()
    {
        var bad = new JwtOptions { Key = "for-kort" };

        Assert.Throws<InvalidOperationException>(() => new JwtTokenService(MsOptions.Create(bad)));
    }
}
