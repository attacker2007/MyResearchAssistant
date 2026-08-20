using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class LocalEmbeddingService : IEmbeddingService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<LocalEmbeddingService> _logger;

        public string BaseUrl { get; set; } = "http://127.0.0.1:11434";
        public string ModelName { get; set; } = "nomic-embed-text";

        public LocalEmbeddingService(HttpClient httpClient, ILogger<LocalEmbeddingService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<float[]> GenerateEmbeddingAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || 
                string.IsNullOrWhiteSpace(ModelName) || 
                ModelName.Equals("none", StringComparison.OrdinalIgnoreCase) || 
                ModelName.Contains("Keyword", StringComparison.OrdinalIgnoreCase) ||
                ModelName.Equals("disabled", StringComparison.OrdinalIgnoreCase)) 
                return Array.Empty<float>();

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));

            try
            {
                var targetUrl = BaseUrl.Replace("localhost", "127.0.0.1").TrimEnd('/');
                var embedUrl = $"{targetUrl}/api/embed";
                var requestObj = new
                {
                    model = ModelName,
                    input = text
                };

                var response = await _httpClient.PostAsJsonAsync(embedUrl, requestObj, cts.Token);

                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(cts.Token);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("embeddings", out var embeddingsElement) &&
                        embeddingsElement.ValueKind == JsonValueKind.Array &&
                        embeddingsElement.GetArrayLength() > 0)
                    {
                        var firstEmbedding = embeddingsElement[0];
                        var resultList = new List<float>();
                        foreach (var val in firstEmbedding.EnumerateArray())
                        {
                            resultList.Add(val.GetSingle());
                        }
                        return resultList.ToArray();
                    }
                }

                // Fallback to legacy endpoint /api/embeddings
                var legacyUrl = $"{targetUrl}/api/embeddings";
                var legacyRequest = new
                {
                    model = ModelName,
                    prompt = text
                };

                var legacyResponse = await _httpClient.PostAsJsonAsync(legacyUrl, legacyRequest, cts.Token);
                if (legacyResponse.IsSuccessStatusCode)
                {
                    var json = await legacyResponse.Content.ReadAsStringAsync(cts.Token);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("embedding", out var embeddingElement) &&
                        embeddingElement.ValueKind == JsonValueKind.Array)
                    {
                        var resultList = new List<float>();
                        foreach (var val in embeddingElement.EnumerateArray())
                        {
                            resultList.Add(val.GetSingle());
                        }
                        return resultList.ToArray();
                    }
                }

                return Array.Empty<float>();
            }
            catch
            {
                // Return empty embedding instantly so LanceDbService fails over to 1ms TF-IDF keyword search
                return Array.Empty<float>();
            }
        }

        public async Task<List<float[]>> GenerateEmbeddingsAsync(List<string> texts)
        {
            if (string.IsNullOrWhiteSpace(ModelName) || 
                ModelName.Equals("none", StringComparison.OrdinalIgnoreCase) || 
                ModelName.Contains("Keyword", StringComparison.OrdinalIgnoreCase))
            {
                return texts.Select(_ => Array.Empty<float>()).ToList();
            }

            var embeddings = new List<float[]>();
            foreach (var text in texts)
            {
                embeddings.Add(await GenerateEmbeddingAsync(text));
            }
            return embeddings;
        }
    }
}
