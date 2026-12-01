using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MRA.Core.Models;

namespace MRA.Core.AI;

public interface IAiClient
{
    Task<string> CompleteAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt = null,
        CancellationToken ct = default);

    IAsyncEnumerable<string> StreamCompleteAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt = null,
        CancellationToken ct = default);

    Task<(bool Ok, string Message)> TestConnectionAsync(AiProviderProfile profile, CancellationToken ct = default);
    Task<List<string>> ListModelsAsync(AiProviderProfile profile, CancellationToken ct = default);
}

public sealed class UnifiedAiClient : IAiClient
{
    private readonly HttpClient _http;

    public UnifiedAiClient(HttpClient httpClient)
    {
        _http = httpClient;
    }

    public async Task<string> CompleteAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt = null,
        CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        await foreach (var chunk in StreamCompleteAsync(profile, messages, systemPrompt, ct))
            sb.Append(chunk);
        return CleanReasoningTags(sb.ToString());
    }

    public async IAsyncEnumerable<string> StreamCompleteAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (profile.Kind == AiProviderKind.Ollama)
        {
            await foreach (var token in StreamOllamaAsync(profile, messages, systemPrompt, ct))
                yield return token;
            yield break;
        }

        if (profile.Kind == AiProviderKind.Anthropic)
        {
            yield return await CompleteAnthropicAsync(profile, messages, systemPrompt, ct);
            yield break;
        }

        await foreach (var token in StreamOpenAiCompatibleAsync(profile, messages, systemPrompt, ct))
            yield return token;
    }

    private async IAsyncEnumerable<string> StreamOllamaAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var endpoint = profile.BaseUrl.TrimEnd('/') + "/api/chat";
        var msgPayload = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            msgPayload.Add(new { role = "system", content = systemPrompt });
        foreach (var (role, content) in messages)
            msgPayload.Add(new { role, content });

        var payload = new
        {
            model = profile.Model,
            messages = msgPayload,
            stream = true,
            options = new { temperature = profile.Temperature, num_predict = profile.MaxTokens }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Ollama error ({(int)resp.StatusCode}): {err}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? chunk = null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var content))
                {
                    chunk = content.GetString();
                }
            }
            catch { /* ignore malformed partial lines */ }

            if (!string.IsNullOrEmpty(chunk))
                yield return chunk;
        }
    }

    private async IAsyncEnumerable<string> StreamOpenAiCompatibleAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var baseUrl = profile.BaseUrl.TrimEnd('/');
        var endpoint = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : baseUrl + "/chat/completions";

        var msgPayload = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            msgPayload.Add(new { role = "system", content = systemPrompt });
        foreach (var (role, content) in messages)
            msgPayload.Add(new { role, content });

        var payload = new
        {
            model = profile.Model,
            messages = msgPayload,
            temperature = profile.Temperature,
            max_tokens = profile.MaxTokens,
            stream = true
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(profile.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());

        if (profile.Kind == AiProviderKind.OpenRouter)
        {
            req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/myresearchassistant");
            req.Headers.TryAddWithoutValidation("X-Title", "MyResearchAssistant");
        }

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"{profile.Name} error ({(int)resp.StatusCode}): {err}");
        }

        var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c))
            {
                var text = c.GetString();
                if (!string.IsNullOrEmpty(text)) yield return text;
            }
            yield break;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var data = line["data:".Length..].Trim();
            if (data == "[DONE]") yield break;

            string? deltaText = null;
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var choice = choices[0];
                    if (choice.TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("content", out var content) &&
                        content.ValueKind == JsonValueKind.String)
                    {
                        deltaText = content.GetString();
                    }
                }
            }
            catch { /* ignore keepalive or partial SSE events */ }

            if (!string.IsNullOrEmpty(deltaText))
                yield return deltaText;
        }
    }

    private async Task<string> CompleteAnthropicAsync(
        AiProviderProfile profile,
        IReadOnlyList<(string Role, string Content)> messages,
        string? systemPrompt,
        CancellationToken ct)
    {
        var endpoint = profile.BaseUrl.TrimEnd('/') + "/messages";
        var msgPayload = messages.Select(m => new { role = m.Role == "assistant" ? "assistant" : "user", content = m.Content }).ToList();
        var payload = new Dictionary<string, object>
        {
            ["model"] = profile.Model,
            ["max_tokens"] = profile.MaxTokens,
            ["temperature"] = profile.Temperature,
            ["messages"] = msgPayload
        };
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            payload["system"] = systemPrompt;

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("x-api-key", profile.ApiKey.Trim());
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Anthropic error ({(int)resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("content", out var contentArr) && contentArr.GetArrayLength() > 0)
        {
            var sb = new StringBuilder();
            foreach (var part in contentArr.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var t)) sb.Append(t.GetString());
            }
            return sb.ToString();
        }
        return string.Empty;
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(AiProviderProfile profile, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var endpoint = profile.Kind == AiProviderKind.Ollama
            ? profile.BaseUrl.TrimEnd('/') + "/api/chat"
            : profile.Kind == AiProviderKind.Anthropic
                ? profile.BaseUrl.TrimEnd('/') + "/messages"
                : profile.BaseUrl.TrimEnd('/') + "/chat/completions";

        try
        {
            var probeProfile = new AiProviderProfile
            {
                Id = profile.Id,
                Name = profile.Name,
                Kind = profile.Kind,
                BaseUrl = profile.BaseUrl,
                Model = profile.Model,
                ApiKey = profile.ApiKey,
                Temperature = 0.0,
                MaxTokens = 8
            };

            var reply = await CompleteAsync(probeProfile, [("user", "Reply with OK.")], "Respond with OK only.", ct);
            sw.Stop();
            var snippet = reply.Length > 28 ? reply[..28] + "…" : reply;
            return !string.IsNullOrWhiteSpace(reply)
                ? (true, $"Connected to {profile.Model} in {sw.ElapsedMilliseconds} ms · Reply: \"{snippet}\"")
                : (false, $"Endpoint: {endpoint}\nLatency: {sw.ElapsedMilliseconds} ms\nIssue: Empty response from '{profile.Model}'.\nTip: Verify the model name is exact and supports chat completions.");
        }
        catch (Exception ex)
        {
            sw.Stop();
            var rawErr = ExtractCleanApiError(ex.Message);
            var tip = BuildDetailedDiagnosticTip(profile, rawErr, ex);
            return (false, $"Failed after {sw.ElapsedMilliseconds} ms\nEndpoint: {endpoint}\nModel: {profile.Model}\nDetails: {rawErr}\n\nQuick Tips:\n{tip}");
        }
    }

    private static string ExtractCleanApiError(string msg)
    {
        if (string.IsNullOrWhiteSpace(msg)) return "Unknown error";
        try
        {
            var jsonStart = msg.IndexOf('{');
            if (jsonStart >= 0)
            {
                using var doc = JsonDocument.Parse(msg[jsonStart..]);
                if (doc.RootElement.TryGetProperty("error", out var err))
                {
                    if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m))
                        return $"{msg[..jsonStart].Trim()} {m.GetString()}".Trim();
                    if (err.ValueKind == JsonValueKind.String)
                        return $"{msg[..jsonStart].Trim()} {err.GetString()}".Trim();
                }
            }
        }
        catch { }
        return msg.Length > 220 ? msg[..220] + "…" : msg;
    }

    private static string BuildDetailedDiagnosticTip(AiProviderProfile profile, string err, Exception ex)
    {
        if (err.Contains("401") || err.Contains("403") || err.Contains("API key", StringComparison.OrdinalIgnoreCase) || err.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase))
            return $"• Verify your {profile.Kind} API key (click 'Show' to check for spaces or typos).\n• Ensure your key has active quota/billing enabled.";
        if (err.Contains("404") || err.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return profile.Kind == AiProviderKind.Ollama
                ? $"• Run `ollama pull {profile.Model}` in terminal, or check installed models with `ollama list`."
                : $"• Model ID '{profile.Model}' was not recognized by {profile.Name}. Double-check the exact model slug.";
        if (err.Contains("429") || err.Contains("quota", StringComparison.OrdinalIgnoreCase) || err.Contains("rate", StringComparison.OrdinalIgnoreCase))
            return "• Rate limit or quota exceeded. Wait 15 seconds, check your provider billing, or switch to a free/local model.";
        if (ex is HttpRequestException || err.Contains("refused", StringComparison.OrdinalIgnoreCase) || err.Contains("No such host", StringComparison.OrdinalIgnoreCase))
            return profile.Kind == AiProviderKind.Ollama
                ? "• Start Ollama (`ollama serve`).\n• From Android, use your PC's LAN IP (e.g. `http://192.168.1.x:11434`) and set `OLLAMA_HOST=0.0.0.0`."
                : profile.Kind == AiProviderKind.LmStudio
                    ? "• Open LM Studio → Developer / Local Server → click Start Server (default port 1234)."
                    : "• Check your internet connection and verify the Base URL starts with `https://`.";
        return "• Verify Base URL, Model ID, and network access, then test again.";
    }

    public async Task<List<string>> ListModelsAsync(AiProviderProfile profile, CancellationToken ct = default)
    {
        var result = new List<string>();
        try
        {
            var url = profile.Kind == AiProviderKind.Ollama
                ? profile.BaseUrl.TrimEnd('/') + "/api/tags"
                : profile.BaseUrl.TrimEnd('/') + "/models";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(profile.ApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return result;

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            if (profile.Kind == AiProviderKind.Ollama && doc.RootElement.TryGetProperty("models", out var models))
            {
                foreach (var m in models.EnumerateArray())
                    if (m.TryGetProperty("name", out var n) && n.GetString() is { } s)
                        result.Add(s);
            }
            else if (doc.RootElement.TryGetProperty("data", out var data))
            {
                foreach (var m in data.EnumerateArray())
                    if (m.TryGetProperty("id", out var id) && id.GetString() is { } s)
                        result.Add(s);
            }
        }
        catch
        {
            // Model discovery is best-effort across providers
        }
        return result;
    }

    public static string CleanReasoningTags(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var cleaned = Regex.Replace(text, @"<think>[\s\S]*?</think>", string.Empty, RegexOptions.IgnoreCase);
        return cleaned.Trim();
    }
}
