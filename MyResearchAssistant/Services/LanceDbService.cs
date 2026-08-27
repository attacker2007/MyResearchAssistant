using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class LanceDbService : ILanceDbService
    {
        private readonly ILogger<LanceDbService> _logger;
        private readonly string _storageFilePath;
        private bool _isInitialized;
        private readonly List<TextChunk> _chunks = new();
        private readonly object _lockObj = new();

        public LanceDbService(ILogger<LanceDbService> logger)
        {
            _logger = logger;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _storageFilePath = Path.Combine(folder, "indexed_chunks.json");
        }

        public Task InitializeAsync()
        {
            if (_isInitialized) return Task.CompletedTask;

            lock (_lockObj)
            {
                try
                {
                    if (File.Exists(_storageFilePath))
                    {
                        var json = File.ReadAllText(_storageFilePath);
                        var loaded = JsonSerializer.Deserialize<List<TextChunk>>(json);
                        if (loaded != null)
                        {
                            _chunks.Clear();
                            _chunks.AddRange(loaded);
                            _logger.LogInformation("Loaded {Count} persisted paper chunks into vector database store.", _chunks.Count);
                        }
                    }
                    _isInitialized = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load persisted chunks into LanceDB store.");
                }
            }
            return Task.CompletedTask;
        }

        public HashSet<string> GetIndexedDocumentIds()
        {
            lock (_lockObj)
            {
                return new HashSet<string>(_chunks.Select(c => c.DocumentId));
            }
        }

        public int ChunkCount
        {
            get
            {
                lock (_lockObj)
                {
                    return _chunks.Count;
                }
            }
        }

        public Task InsertChunksAsync(List<TextChunk> chunks)
        {
            lock (_lockObj)
            {
                try
                {
                    _logger.LogInformation("Inserting {Count} new chunks into vector store.", chunks.Count);
                    _chunks.AddRange(chunks);
                    SaveChunksToDisk();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to insert chunks into LanceDB.");
                }
            }

            return Task.CompletedTask;
        }

        public Task DeleteDocumentChunksAsync(string documentId)
        {
            lock (_lockObj)
            {
                try
                {
                    int removed = _chunks.RemoveAll(c => c.DocumentId == documentId);
                    if (removed > 0)
                    {
                        SaveChunksToDisk();
                        _logger.LogInformation("Removed {Count} chunks for document {DocId}", removed, documentId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to remove chunks for document {DocId}", documentId);
                }
            }

            return Task.CompletedTask;
        }

        private void SaveChunksToDisk()
        {
            try
            {
                var snapshot = _chunks.ToList();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var json = JsonSerializer.Serialize(snapshot);
                        await File.WriteAllTextAsync(_storageFilePath, json);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to save chunks to disk asynchronously.");
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initiate saving chunks to disk.");
            }
        }

        public async Task<List<TextChunk>> SearchAsync(float[] queryEmbedding, int limit = 10, HashSet<string>? allowedDocIds = null)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }

            lock (_lockObj)
            {
                if (_chunks.Count == 0) return new List<TextChunk>();

                var candidateChunks = allowedDocIds != null && allowedDocIds.Count > 0
                    ? _chunks.Where(c => allowedDocIds.Contains(c.DocumentId)).ToList()
                    : _chunks;

                if (candidateChunks.Count == 0) return new List<TextChunk>();

                try
                {
                    if (queryEmbedding != null && queryEmbedding.Length > 0)
                    {
                        var scored = candidateChunks
                            .Where(c => c.Embedding != null && c.Embedding.Length == queryEmbedding.Length)
                            .Select(c => new
                            {
                                Chunk = c,
                                Score = CosineSimilarity(queryEmbedding, c.Embedding!)
                            })
                            .OrderByDescending(x => x.Score)
                            .Take(limit)
                            .Select(x => x.Chunk)
                            .ToList();

                        if (scored.Count > 0)
                        {
                            return scored;
                        }
                    }
                }
                catch { }

                // Diverse multi-document fallback (<1ms)
                return candidateChunks
                    .GroupBy(c => c.DocumentId)
                    .SelectMany(g => g.Take(2))
                    .Take(limit)
                    .ToList();
            }
        }

        public async Task<List<TextChunk>> SearchHybridAsync(float[]? queryEmbedding, string queryText, int limit = 10, HashSet<string>? allowedDocIds = null)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }

            lock (_lockObj)
            {
                if (_chunks.Count == 0) return new List<TextChunk>();

                var candidateChunks = allowedDocIds != null && allowedDocIds.Count > 0
                    ? _chunks.Where(c => allowedDocIds.Contains(c.DocumentId)).ToList()
                    : _chunks;

                if (candidateChunks.Count == 0) return new List<TextChunk>();

                // 1. Vector Ranking List
                var vectorRanked = new List<TextChunk>();
                if (queryEmbedding != null && queryEmbedding.Length > 0)
                {
                    vectorRanked = candidateChunks
                        .Where(c => c.Embedding != null && c.Embedding.Length == queryEmbedding.Length)
                        .Select(c => new { Chunk = c, Score = CosineSimilarity(queryEmbedding, c.Embedding!) })
                        .OrderByDescending(x => x.Score)
                        .Take(limit * 2)
                        .Select(x => x.Chunk)
                        .ToList();
                }

                // 2. BM25 / Keyword Ranking List
                var keywordRanked = SearchByKeywordFast(queryText, limit * 2, allowedDocIds);

                // If only one list returned results, return it directly
                if (vectorRanked.Count == 0 && keywordRanked.Count > 0) return keywordRanked.Take(limit).ToList();
                if (keywordRanked.Count == 0 && vectorRanked.Count > 0) return vectorRanked.Take(limit).ToList();
                if (vectorRanked.Count == 0 && keywordRanked.Count == 0)
                {
                    return candidateChunks.GroupBy(c => c.DocumentId).SelectMany(g => g.Take(2)).Take(limit).ToList();
                }

                // 3. Reciprocal Rank Fusion (RRF with k = 60)
                const double k = 60.0;
                var rrfScores = new Dictionary<TextChunk, double>();

                for (int i = 0; i < vectorRanked.Count; i++)
                {
                    var chunk = vectorRanked[i];
                    double score = 1.0 / (k + (i + 1));
                    rrfScores[chunk] = rrfScores.GetValueOrDefault(chunk, 0.0) + score;
                }

                for (int i = 0; i < keywordRanked.Count; i++)
                {
                    var chunk = keywordRanked[i];
                    double score = 1.0 / (k + (i + 1));
                    rrfScores[chunk] = rrfScores.GetValueOrDefault(chunk, 0.0) + score;
                }

                return rrfScores
                    .OrderByDescending(kvp => kvp.Value)
                    .Take(limit)
                    .Select(kvp => kvp.Key)
                    .ToList();
            }
        }

        public async Task<List<TextChunk>> SearchByKeywordAsync(string queryText, int limit = 10, HashSet<string>? allowedDocIds = null)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }

            return SearchByKeywordFast(queryText, limit, allowedDocIds);
        }

        private List<TextChunk> SearchByKeywordFast(string queryText, int limit, HashSet<string>? allowedDocIds = null)
        {
            lock (_lockObj)
            {
                if (_chunks.Count == 0) return new List<TextChunk>();

                var candidateChunks = allowedDocIds != null && allowedDocIds.Count > 0
                    ? _chunks.Where(c => allowedDocIds.Contains(c.DocumentId)).ToList()
                    : _chunks;

                if (candidateChunks.Count == 0) return new List<TextChunk>();

                if (string.IsNullOrWhiteSpace(queryText))
                {
                    return candidateChunks
                        .GroupBy(c => c.DocumentId)
                        .SelectMany(g => g.Take(2))
                        .Take(limit)
                        .ToList();
                }

                var queryTerms = Regex.Matches(queryText.ToLowerInvariant(), @"\w+")
                    .Select(m => m.Value)
                    .Where(w => w.Length > 2 && w != "what" && w != "where" && w != "when" && w != "which" && w != "about" && w != "explain" && w != "the" && w != "and")
                    .Distinct()
                    .ToList();

                if (queryTerms.Count == 0)
                {
                    return candidateChunks
                        .GroupBy(c => c.DocumentId)
                        .SelectMany(g => g.Take(2))
                        .Take(limit)
                        .ToList();
                }

                var scored = candidateChunks
                    .Select(c =>
                    {
                        var contentLower = (c.Title + " " + c.SectionHeading + " " + c.Text).ToLowerInvariant();
                        int score = 0;
                        foreach (var term in queryTerms)
                        {
                            if (contentLower.Contains(term))
                            {
                                if (c.Title.Contains(term, StringComparison.OrdinalIgnoreCase)) score += 10;
                                if (c.SectionHeading.Contains(term, StringComparison.OrdinalIgnoreCase)) score += 5;
                                int count = Regex.Matches(contentLower, Regex.Escape(term)).Count;
                                score += count * 2;
                            }
                        }
                        return new { Chunk = c, Score = score };
                    })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .Take(limit)
                    .Select(x => x.Chunk)
                    .ToList();

                return scored.Count > 0 
                    ? scored 
                    : candidateChunks
                        .GroupBy(c => c.DocumentId)
                        .SelectMany(g => g.Take(2))
                        .Take(limit)
                        .ToList();
            }
        }

        private static float CosineSimilarity(float[] vecA, float[] vecB)
        {
            float dot = 0.0f;
            float normA = 0.0f;
            float normB = 0.0f;

            for (int i = 0; i < vecA.Length; i++)
            {
                dot += vecA[i] * vecB[i];
                normA += vecA[i] * vecA[i];
                normB += vecB[i] * vecB[i];
            }

            if (normA == 0.0f || normB == 0.0f) return 0.0f;

            return dot / (MathF.Sqrt(normA) * MathF.Sqrt(normB));
        }
    }
}
