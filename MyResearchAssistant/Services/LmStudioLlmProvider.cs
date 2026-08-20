using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class LmStudioLlmProvider : ILLMProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<LmStudioLlmProvider> _logger;

        public string BaseUrl { get; set; } = "http://localhost:1234/v1";
        public string ModelName { get; set; } = "local-model";

        public LmStudioLlmProvider(HttpClient httpClient, ILogger<LmStudioLlmProvider> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<string> GenerateTextAsync(string prompt, string systemPrompt = "", Action<string>? progressCallback = null)
        {
            try
            {
                progressCallback?.Invoke($"Connecting to local LM Studio model ({ModelName})...");
                var url = $"{BaseUrl.TrimEnd('/')}/chat/completions";
                var messages = new List<object>();

                if (!string.IsNullOrWhiteSpace(systemPrompt))
                {
                    messages.Add(new { role = "system", content = systemPrompt });
                }
                messages.Add(new { role = "user", content = prompt });

                var request = new
                {
                    model = ModelName,
                    messages = messages,
                    temperature = 0.7
                };

                var response = await _httpClient.PostAsJsonAsync(url, request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("LM Studio returned status code {Code}", response.StatusCode);
                    return $"Error: LM Studio API returned status {response.StatusCode}. Ensure LM Studio local server is running at {BaseUrl}.";
                }

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var content = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                return content ?? string.Empty;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate text using LM Studio.");
                return $"Error: Unable to connect to LM Studio at {BaseUrl}. Make sure the local server is started in LM Studio.";
            }
        }
    }
}
