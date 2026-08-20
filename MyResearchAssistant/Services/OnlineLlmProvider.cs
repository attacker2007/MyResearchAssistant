using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class OnlineLlmProvider : ILLMProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<OnlineLlmProvider> _logger;

        public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";
        public string ModelName { get; set; } = "google/gemini-2.0-flash-lite-preview-02-05:free";
        public string ApiKey { get; set; } = string.Empty;

        public OnlineLlmProvider(HttpClient httpClient, ILogger<OnlineLlmProvider> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public Task<string> GenerateTextAsync(string prompt, string systemPrompt = "", Action<string>? progressCallback = null)
        {
            return GenerateTextWithConfigAsync(prompt, systemPrompt, BaseUrl, ApiKey, ModelName, progressCallback);
        }

        public async Task<string> GenerateTextWithConfigAsync(string prompt, string systemPrompt, string baseUrl, string apiKey, string modelName, Action<string>? progressCallback = null)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return "⚠️ **Cloud AI API Key Required**\n\nTo use the API-based research assistant, please enter your API key in **⚙️ Settings > Online Cloud Model** (OpenRouter, DeepSeek, Google Gemini, or OpenAI API key).";
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));

            try
            {
                var activeModel = string.IsNullOrWhiteSpace(modelName) ? "google/gemini-2.0-flash-lite-preview-02-05:free" : modelName;
                progressCallback?.Invoke($"Connecting to {activeModel} via Online Cloud API...");
                var endpoint = baseUrl.TrimEnd('/') + "/chat/completions";

                var messages = new List<object>();
                if (!string.IsNullOrWhiteSpace(systemPrompt))
                {
                    messages.Add(new { role = "system", content = systemPrompt });
                }
                messages.Add(new { role = "user", content = prompt });

                var requestBody = new
                {
                    model = activeModel,
                    messages = messages,
                    temperature = 0.6,
                    max_tokens = 4096
                };

                var json = JsonSerializer.Serialize(requestBody);
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

                if (baseUrl.Contains("openrouter"))
                {
                    request.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/myresearchassistant");
                    request.Headers.TryAddWithoutValidation("X-Title", "MyResearchAssistant");
                }

                var response = await _httpClient.SendAsync(request, cts.Token);
                var responseContent = await response.Content.ReadAsStringAsync(cts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("Online LLM provider API error ({StatusCode}): {Content}", response.StatusCode, responseContent);
                    
                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    {
                        return $"❌ **API Key Authentication Failed ({response.StatusCode})**\n\nPlease check that your API key is valid in ⚙️ Settings.";
                    }
                    if ((int)response.StatusCode == 429)
                    {
                        return "❌ **API Rate Limit Exceeded (429)**\n\nThe selected model is currently receiving high traffic. Please try again in a few seconds or switch models in Settings (e.g. Gemini 2.0 Flash or Llama 3.3).";
                    }

                    return $"❌ **API Error ({response.StatusCode})**: {responseContent}";
                }

                using var doc = JsonDocument.Parse(responseContent);
                var root = doc.RootElement;
                if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var choice = choices[0];
                    if (choice.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var content))
                    {
                        var rawText = content.GetString() ?? string.Empty;

                        // Clean up reasoning models <think>...</think> tags if present
                        if (rawText.Contains("<think>"))
                        {
                            rawText = Regex.Replace(rawText, @"<think>[\s\S]*?</think>", "").Trim();
                        }

                        if (!string.IsNullOrWhiteSpace(rawText))
                        {
                            return rawText;
                        }
                    }
                }

                return "⚠️ Empty response returned from Online AI Provider. Please try asking again or switch model.";
            }
            catch (OperationCanceledException)
            {
                return "⏱️ **Request Timed Out**: The online AI model took longer than 2 minutes to respond. Please check your internet connection or switch to a faster model like Gemini 2.0 Flash in Settings.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to call Online LLM Provider");
                return $"❌ **Connection Error**: Failed to communicate with Cloud AI API: {ex.Message}";
            }
        }
    }
}
