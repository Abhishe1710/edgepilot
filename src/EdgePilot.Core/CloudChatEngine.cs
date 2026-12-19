using System.Net.Http.Json;
using System.Text.Json;

namespace EdgePilot.Core;

/// <summary>
/// Cloud engine for any OpenAI-compatible chat endpoint. Text is redacted before it leaves the device.
/// </summary>
public sealed class CloudChatEngine : ITextEngine
{
    private readonly HttpClient _http;
    private readonly string _model;

    public CloudChatEngine(HttpClient http, string model)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _model = string.IsNullOrWhiteSpace(model) ? throw new ArgumentException("Model is required.", nameof(model)) : model;
    }

    public ExecutionTarget Target => ExecutionTarget.Cloud;
    public string Name => $"cloud:{_model}";

    public async Task<string> CompleteAsync(string instruction, string text, CancellationToken cancellationToken)
    {
        var body = new
        {
            model = _model,
            messages = new object[]
            {
                new { role = "system", content = instruction },
                new { role = "user", content = PrivacyFilter.Redact(text) },
            },
        };
        using var response = await _http.PostAsJsonAsync("v1/chat/completions", body, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
               ?? throw new InvalidDataException("Cloud response had no content.");
    }
}
