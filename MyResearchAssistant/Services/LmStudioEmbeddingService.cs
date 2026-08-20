using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class LmStudioEmbeddingService : IEmbeddingService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<LmStudioEmbeddingService> _logger;

        public string BaseUrl { get; set; } = "http://localhost:1234/v1";
        public string ModelName { get; set; } = "text-embedding-nomic-embed-text-v1.5";

        public LmStudioEmbeddingService(HttpClient httpClient, ILogger<LmStudioEmbeddingService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<float[]> GenerateEmbeddingAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<float>();

            try
            {
                var url = $"{BaseUrl.TrimEnd('/')}/embeddings";
                var request = new
                {
                    model = ModelName,
                    input = text
                };

                var response = await _httpClient.PostAsJsonAsync(url, request);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var dataArr) &&
                        dataArr.ValueKind == JsonValueKind.Array &&
                        dataArr.GetArrayLength() > 0)
                    {
                        var embeddingArr = dataArr[0].GetProperty("embedding");
                        var list = new List<float>();
                        foreach (var val in embeddingArr.EnumerateArray())
                        {
                            list.Add(val.GetSingle());
                        }
                        return list.ToArray();
                    }
                }

                _logger.LogWarning("LM Studio embedding returned status code {Code}", response.StatusCode);
                return Array.Empty<float>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate embedding using LM Studio.");
                return Array.Empty<float>();
            }
        }

        public async Task<List<float[]>> GenerateEmbeddingsAsync(List<string> texts)
        {
            var embeddings = new List<float[]>();
            foreach (var text in texts)
            {
                embeddings.Add(await GenerateEmbeddingAsync(text));
            }
            return embeddings;
        }
    }
}
