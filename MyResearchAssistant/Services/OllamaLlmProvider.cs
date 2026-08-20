using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class OllamaLlmProvider : ILLMProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<OllamaLlmProvider> _logger;

        public string BaseUrl { get; set; } = "http://127.0.0.1:11434";
        public string ModelName { get; set; } = "llama3.2";

        public OllamaLlmProvider(HttpClient httpClient, ILogger<OllamaLlmProvider> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<string> GenerateTextAsync(string prompt, string systemPrompt = "", Action<string>? progressCallback = null)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

            try
            {
                var activeModel = string.IsNullOrWhiteSpace(ModelName) ? "llama3.2" : ModelName;
                progressCallback?.Invoke($"Connecting to local Ollama ({activeModel})...");
                var targetUrl = BaseUrl.Replace("localhost", "127.0.0.1").TrimEnd('/');
                var generateUrl = $"{targetUrl}/api/generate";

                var request = new
                {
                    model = string.IsNullOrWhiteSpace(ModelName) ? "llama3.2" : ModelName,
                    prompt = prompt,
                    system = systemPrompt,
                    stream = false,
                    options = new
                    {
                        num_ctx = 16384 // Increased from 4096 to support 20 RAG chunks + paper abstracts
                    }
                };

                var requestStartTime = DateTime.Now;
                var httpSw = Stopwatch.StartNew();
                var response = await _httpClient.PostAsJsonAsync(generateUrl, request, cts.Token);
                var jsonResponse = await response.Content.ReadAsStringAsync(cts.Token);
                httpSw.Stop();

                var jsonSw = Stopwatch.StartNew();
                OllamaGenerateResponse? result = null;
                if (response.IsSuccessStatusCode)
                {
                    result = JsonSerializer.Deserialize<OllamaGenerateResponse>(jsonResponse, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                jsonSw.Stop();

                // Compute diagnostic metrics from Ollama response
                var loadDurationMs = (result?.LoadDuration ?? 0) / 1_000_000.0;
                var promptEvalMs = (result?.PromptEvalDuration ?? 0) / 1_000_000.0;
                var promptEvalCount = result?.PromptEvalCount ?? 0;
                var promptEvalTps = (promptEvalMs > 0 && promptEvalCount > 0) ? (promptEvalCount / (promptEvalMs / 1000.0)) : 0.0;
                var evalMs = (result?.EvalDuration ?? 0) / 1_000_000.0;
                var evalCount = result?.EvalCount ?? 0;
                var evalTps = (evalMs > 0 && evalCount > 0) ? (evalCount / (evalMs / 1000.0)) : 0.0;

                var ollamaDiag =
                    $"\n[OLLAMA]\n" +
                    $"  Request Start Time:          {requestStartTime:yyyy-MM-dd HH:mm:ss.fff}\n" +
                    $"  HTTP Request Duration:       {httpSw.Elapsed.TotalMilliseconds:F2} ms\n" +
                    $"  Model Name:                  {activeModel}\n" +
                    $"  num_ctx:                     4096\n" +
                    $"  Model Load Duration:         {(result?.LoadDuration.HasValue == true ? $"{loadDurationMs:F2} ms" : "N/A")}\n" +
                    $"  Prompt Evaluation Time:      {(result?.PromptEvalDuration.HasValue == true ? $"{promptEvalMs:F2} ms" : "N/A")}\n" +
                    $"  Prompt Token Count:          {(result?.PromptEvalCount.HasValue == true ? $"{promptEvalCount} tokens (eval speed: {promptEvalTps:F1} t/s)" : "N/A")}\n" +
                    $"  Generation Duration:         {(result?.EvalDuration.HasValue == true ? $"{evalMs:F2} ms" : "N/A")}\n" +
                    $"  Generated Token Count:       {(result?.EvalCount.HasValue == true ? $"{evalCount} tokens (generation speed: {evalTps:F2} t/s)" : "N/A")}\n" +
                    $"  JSON Deserialization Time:   {jsonSw.Elapsed.TotalMilliseconds:F2} ms";

                _logger.LogInformation(ollamaDiag);
                Debug.WriteLine(ollamaDiag);

                if (response.IsSuccessStatusCode)
                {
                    if (!string.IsNullOrWhiteSpace(result?.Response))
                    {
                        return AiProviderManager.CleanAiResponse(result.Response);
                    }
                }
                else if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return $"Error: Local Ollama model '{ModelName}' is not installed. Please run 'ollama pull {ModelName}' in terminal.";
                }

                return $"Error ({response.StatusCode}): {jsonResponse}";
            }
            catch (OperationCanceledException)
            {
                return $"Error: Local Ollama request for '{ModelName}' timed out after 10 minutes.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to call local Ollama model {ModelName}", ModelName);
                return $"Error connecting to local Ollama server at {BaseUrl}: {ex.Message}";
            }
        }

        private class OllamaGenerateResponse
        {
            [JsonPropertyName("model")]
            public string? Model { get; set; }

            [JsonPropertyName("response")]
            public string? Response { get; set; }

            [JsonPropertyName("done")]
            public bool Done { get; set; }

            [JsonPropertyName("total_duration")]
            public long? TotalDuration { get; set; }

            [JsonPropertyName("load_duration")]
            public long? LoadDuration { get; set; }

            [JsonPropertyName("prompt_eval_count")]
            public int? PromptEvalCount { get; set; }

            [JsonPropertyName("prompt_eval_duration")]
            public long? PromptEvalDuration { get; set; }

            [JsonPropertyName("eval_count")]
            public int? EvalCount { get; set; }

            [JsonPropertyName("eval_duration")]
            public long? EvalDuration { get; set; }
        }
    }
}
