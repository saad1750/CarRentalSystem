using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace CarRental.CarService.Ai;

// Abstraktion over sprogmodellen, så forretningslogikken kan testes med en fake,
// og så Ollama kan skiftes ud med fx Azure OpenAI uden at ændre CarRecommendationService.
public interface ILlmClient
{
    // Returnerer modellens rå tekstsvar (forventet JSON, se prompten).
    Task<string> GenerateJsonAsync(string prompt, CancellationToken ct = default);
}

public class OllamaOptions
{
    public const string SectionName = "Ollama";

    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "llama3.2:3b";

    // Små lokale modeller kan være langsomme på CPU. Overskrides grænsen, bruges fallback.
    public int TimeoutSeconds { get; set; } = 60;
}

// Kalder Ollamas REST API: POST /api/generate
// https://github.com/ollama/ollama/blob/main/docs/api.md#generate-a-completion
public class OllamaClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly string _model;

    public OllamaClient(HttpClient http, Microsoft.Extensions.Options.IOptions<OllamaOptions> options)
    {
        _http = http;
        _model = options.Value.Model;
    }

    public async Task<string> GenerateJsonAsync(string prompt, CancellationToken ct = default)
    {
        var request = new OllamaGenerateRequest
        {
            Model = _model,
            Prompt = prompt,
            Stream = false,
            Format = "json", // tvinger modellen til at svare med gyldig JSON
            Options = new OllamaModelOptions { Temperature = 0.2 }
        };

        using var response = await _http.PostAsJsonAsync("api/generate", request, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<OllamaGenerateResponse>(cancellationToken: ct);
        return body?.Response ?? string.Empty;
    }

    private sealed class OllamaGenerateRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
        [JsonPropertyName("prompt")] public string Prompt { get; set; } = string.Empty;
        [JsonPropertyName("stream")] public bool Stream { get; set; }
        [JsonPropertyName("format")] public string Format { get; set; } = "json";
        [JsonPropertyName("options")] public OllamaModelOptions? Options { get; set; }
    }

    private sealed class OllamaModelOptions
    {
        [JsonPropertyName("temperature")] public double Temperature { get; set; }
    }

    private sealed class OllamaGenerateResponse
    {
        [JsonPropertyName("response")] public string Response { get; set; } = string.Empty;
    }
}
