using System.Text;
using System.Text.Json;

namespace TeamSync.Api.Services;

public interface IAiSuggestionService
{
    Task<string> GetSuggestionAsync(string prompt, string context, string mode, CancellationToken ct = default);
}

// Wraps the Azure OpenAI Chat Completions REST API. Kept behind an interface so controllers
// and tests never depend on the concrete HTTP shape - swapping to plain OpenAI or another
// provider later only means writing a new implementation of IAiSuggestionService.
public class AzureOpenAiSuggestionService : IAiSuggestionService
{
    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<AzureOpenAiSuggestionService> _logger;

    public AzureOpenAiSuggestionService(HttpClient http, IConfiguration config, ILogger<AzureOpenAiSuggestionService> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    public async Task<string> GetSuggestionAsync(string prompt, string context, string mode, CancellationToken ct = default)
    {
        var section = _config.GetSection("AzureOpenAI");
        var endpoint = section["Endpoint"];
        var apiKey = section["ApiKey"];
        var deployment = section["Deployment"];
        var apiVersion = section["ApiVersion"];

        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(apiKey) || apiKey.StartsWith("REPLACE_"))
        {
            // Fails soft so the rest of the app (chat, boards, presence) stays fully demoable
            // even before an Azure OpenAI resource has been provisioned and keyed in.
            _logger.LogWarning("Azure OpenAI is not configured; returning a fallback suggestion.");
            return mode switch
            {
                "task-breakdown" => "Add Azure OpenAI credentials in appsettings.json to enable AI task breakdowns.",
                "summary" => "Add Azure OpenAI credentials in appsettings.json to enable AI channel summaries.",
                _ => "Add Azure OpenAI credentials in appsettings.json to enable AI-assisted replies."
            };
        }

        var systemPrompt = mode switch
        {
            "task-breakdown" => "You are a project management assistant. Break the given task into 3-6 concise actionable subtasks as a short bulleted list. No preamble.",
            "summary" => "You are a team collaboration assistant. Summarize the given chat conversation in 2-4 sentences, capturing decisions and action items. No preamble.",
            _ => "You are a helpful, concise teammate. Suggest a short, professional chat reply (1-3 sentences) given the conversation context. No preamble."
        };

        var requestBody = new
        {
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = $"Context:\n{context}\n\nRequest:\n{prompt}" }
            },
            max_tokens = 300,
            temperature = 0.6
        };

        var url = $"{endpoint!.TrimEnd('/')}/openai/deployments/{deployment}/chat/completions?api-version={apiVersion}";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("api-key", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");

        var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Azure OpenAI call failed: {Status} {Body}", response.StatusCode, body);
            return "AI suggestion is temporarily unavailable. Please try again shortly.";
        }

        using var doc = JsonDocument.Parse(body);
        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return content?.Trim() ?? "No suggestion was generated.";
    }
}
