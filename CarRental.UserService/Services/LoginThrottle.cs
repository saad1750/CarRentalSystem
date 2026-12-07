using System.Collections.Concurrent;

namespace CarRental.UserService.Services;

// Beskyttelse mod at gætte kodeord (brute force): efter MaxFailures forkerte forsøg på samme
// email inden for Window afvises flere login-forsøg på den email, indtil vinduet er gået (HTTP 429).
//
// Nøglen er emailen og ikke IP-adressen: alle kald kommer gennem Web og API Gateway,
// så User Service ser den samme IP for alle brugere.
// Begrænsning: tællingen ligger i hukommelsen i hver pod. Med flere pods (Kubernetes) skal den
// ligge et fælles sted (fx Redis eller databasen) – nævnt i rapporten som en mulig forbedring.
public interface ILoginThrottle
{
    // Tid til næste forsøg er tilladt, eller null hvis man må prøve nu.
    TimeSpan? RetryAfter(string email);
    void RegisterFailure(string email);
    void Reset(string email);
}

public class LoginThrottle : ILoginThrottle
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Attempts> _attempts = new();

    private sealed record Attempts(int Failures, DateTimeOffset FirstFailure);

    public LoginThrottle(TimeProvider time)
    {
        _time = time;
    }

    public TimeSpan? RetryAfter(string email)
    {
        if (!_attempts.TryGetValue(Key(email), out var attempts))
            return null;

        var windowEnds = attempts.FirstFailure + Window;
        var now = _time.GetUtcNow();
        if (now >= windowEnds)
        {
            _attempts.TryRemove(Key(email), out _);
            return null;
        }

        return attempts.Failures >= MaxFailures ? windowEnds - now : null;
    }

    public void RegisterFailure(string email)
    {
        var now = _time.GetUtcNow();
        _attempts.AddOrUpdate(Key(email),
            _ => new Attempts(1, now),
            (_, old) => now >= old.FirstFailure + Window ? new Attempts(1, now) : old with { Failures = old.Failures + 1 });
    }

    public void Reset(string email) => _attempts.TryRemove(Key(email), out _);

    private static string Key(string email) => email.Trim().ToLowerInvariant();
}
