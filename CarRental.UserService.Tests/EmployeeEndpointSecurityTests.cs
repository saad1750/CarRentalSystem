using System.Reflection;
using CarRental.UserService.Controllers;
using Microsoft.AspNetCore.Authorization;

namespace CarRental.UserService.Tests;

// Security: kun admin må se og oprette medarbejdere. Tjekker at endpoints har [Authorize(Roles = "Admin")],
// så en kunde eller medarbejder får 403. Den rigtige 403 testes også end-to-end i CarRental.System.Tests.
[TestFixture]
public class EmployeeEndpointSecurityTests
{
    [TestCase(nameof(UserController.CreateEmployee))]
    [TestCase(nameof(UserController.GetEmployees))]
    [TestCase(nameof(UserController.UpdateEmployee))]
    [TestCase(nameof(UserController.DeleteEmployee))]
    public void EmployeeEndpoints_RequireAdminRoleOnly(string action)
    {
        var method = typeof(UserController).GetMethod(action)!;
        var roles = method.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Roles).ToList();

        Assert.That(roles, Is.EqualTo(new[] { "Admin" }));
        Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null);
    }

    [Test]
    public void ContactEndpoint_OnlyForServiceTokens()
    {
        // Kundens navn og e-mail: kun Booking Service' service-token, ikke kunder, personale eller anonyme.
        var method = typeof(UserController).GetMethod(nameof(UserController.GetContact))!;
        var roles = method.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Roles).ToList();

        Assert.That(roles, Is.EqualTo(new[] { "Service" }));
        Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null);
    }

    [TestCase(typeof(UserController.CreateEmployeeRequest))]
    [TestCase(typeof(UserController.UpdateEmployeeRequest))]
    public void EmployeeRequests_HaveNoRoleField(Type requestType)
    {
        // Klienten kan ikke vælge rollen – der findes slet ikke et felt til det.
        var properties = requestType.GetProperties().Select(p => p.Name);

        Assert.That(properties, Has.None.EqualTo("Role"));
    }
}
