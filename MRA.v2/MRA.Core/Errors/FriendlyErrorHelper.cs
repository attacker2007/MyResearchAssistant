using System.Net;
using System.Net.Sockets;
using MRA.Core.Models;

namespace MRA.Core.Errors;

/// <summary>
/// Translates raw HTTP, network, filesystem, and AI provider exceptions into clear,
/// user-friendly messages with actionable quick tips.
/// </summary>
public static class FriendlyErrorHelper
{
    public static string FormatAiError(Exception ex, AiProviderProfile? profile = null)
    {
        var providerName = profile?.Name ?? "AI Provider";
        var baseUrl = profile?.BaseUrl ?? "";
        var model = profile?.Model ?? "";

        if (ex is OperationCanceledException)
            return $"Request to {providerName} was cancelled or timed out.\n\nQuick tips:\n• Check your internet or LAN connection.\n• If using a large local model, wait a moment or try a faster model in Settings.";

        var msg = ex.Message ?? string.Empty;

        if (msg.Contains("API key", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("401") || msg.Contains("403") ||
            msg.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return $"Authentication failed for {providerName}.\n\nQuick tips:\n• Open Settings → select {providerName} → verify your API key is entered without extra spaces.\n• Check that your API key has active credits/permissions.";
        }

        if (msg.Contains("429") || msg.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
        {
            return $"{providerName} rate limit reached (429).\n\nQuick tips:\n• Wait 10–30 seconds and try again.\n• Switch to another configured provider or a local Ollama/LM Studio model in Settings.";
        }

        if (msg.Contains("404") && profile?.Kind == AiProviderKind.Ollama)
        {
            return $"Model '{model}' was not found in Ollama.\n\nQuick tips:\n• Run `ollama pull {model}` in your terminal.\n• Or open Settings and pick an installed model.";
        }

        if (ex is HttpRequestException || ex.InnerException is SocketException ||
            msg.Contains("refused", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("actively refused", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("No such host", StringComparison.OrdinalIgnoreCase))
        {
            if (profile?.Kind == AiProviderKind.Ollama)
            {
                return $"Could not connect to Ollama at {baseUrl}.\n\nQuick tips:\n• Make sure Ollama is installed and running (`ollama serve`).\n• On Android, replace `localhost` with your PC's LAN IP (e.g. `http://192.168.1.x:11434`) and start Ollama with `OLLAMA_HOST=0.0.0.0`.";
            }
            if (profile?.Kind == AiProviderKind.LmStudio)
            {
                return $"Could not connect to LM Studio at {baseUrl}.\n\nQuick tips:\n• Open LM Studio → Developer / Local Server tab → click Start Server.\n• Verify the port (default `1234`) and LAN access if connecting from Android.";
            }
            return $"Could not reach {providerName} ({baseUrl}).\n\nQuick tips:\n• Check your internet connection and verify the Base URL in Settings.\n• Confirm the service is online or switch to a local model.";
        }

        return $"{providerName} returned an error: {msg}";
    }

    public static string? ValidateProfileBeforeRequest(AiProviderProfile? profile)
    {
        if (profile is null)
            return "No AI model is configured yet.\n\nQuick tip: Open Settings to add a local model (Ollama / LM Studio) or an online API (Gemini, OpenAI, OpenRouter, DeepSeek).";

        if (string.IsNullOrWhiteSpace(profile.BaseUrl))
            return $"Base URL is empty for {profile.Name}.\n\nQuick tip: Open Settings and enter a valid endpoint URL.";

        if (string.IsNullOrWhiteSpace(profile.Model))
            return $"No model name is set for {profile.Name}.\n\nQuick tip: Open Settings and enter a model ID (e.g. `llama3.2`, `gemini-2.5-flash`, `gpt-4o-mini`).";

        if (!profile.IsLocal && string.IsNullOrWhiteSpace(profile.ApiKey))
            return $"API key is required for {profile.Name}.\n\nQuick tip: Open Settings → paste your {profile.Kind} API key → Save.";

        return null;
    }

    public static string FormatNetworkOrSearchError(Exception ex)
    {
        if (ex is OperationCanceledException)
            return "Search was cancelled or timed out. Try narrowing your keywords or filtering by a single source.";
        if (ex is HttpRequestException || ex.InnerException is SocketException)
            return "Unable to reach online scholarly repositories.\n\nQuick tips:\n• Check your internet connection.\n• If a specific repository is down, switch Source filter (e.g. OpenAlex, arXiv, or CrossRef).";
        return $"Online search encountered an error: {ex.Message}";
    }

    public static string FormatFileError(Exception ex, string? path = null) => ex switch
    {
        DirectoryNotFoundException => $"Folder not found: '{path}'.\n\nQuick tip: Verify the folder path exists or use 'Pick Files' to browse.",
        UnauthorizedAccessException => $"Permission denied accessing '{path}'.\n\nQuick tip: On Android, use 'Pick Files' to grant storage access; on Windows, check folder permissions.",
        FileNotFoundException => $"File not found: '{path}'. It may have been moved or deleted.",
        _ => $"Could not read document(s): {ex.Message}"
    };
}
