using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class CustomPaperService : ICustomPaperService
    {
        private readonly IDocumentExtractorService _extractorService;
        private readonly ITextChunkerService _textChunker;
        private readonly ILanceDbService _lanceDb;
        private readonly IEmbeddingService _embeddingService;
        private readonly ILogger<CustomPaperService> _logger;
        private readonly string _storageFilePath;
        private readonly List<PaperModel> _customPapers = new();
        private readonly object _lockObj = new();

        public CustomPaperService(
            IDocumentExtractorService extractorService,
            ITextChunkerService textChunker,
            ILanceDbService lanceDb,
            IEmbeddingService embeddingService,
            ILogger<CustomPaperService> logger)
        {
            _extractorService = extractorService;
            _textChunker = textChunker;
            _lanceDb = lanceDb;
            _embeddingService = embeddingService;
            _logger = logger;

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _storageFilePath = Path.Combine(folder, "custom_papers.json");

            LoadPapersFromFile();
        }

        private void LoadPapersFromFile()
        {
            try
            {
                if (File.Exists(_storageFilePath))
                {
                    var json = File.ReadAllText(_storageFilePath);
                    var papers = JsonSerializer.Deserialize<List<PaperModel>>(json);
                    if (papers != null)
                    {
                        _customPapers.Clear();
                        _customPapers.AddRange(papers);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load custom papers from file.");
            }
        }

        private void SavePapersToFile()
        {
            try
            {
                var json = JsonSerializer.Serialize(_customPapers, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_storageFilePath, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save custom papers to file.");
            }
        }

        public Task<List<PaperModel>> GetCustomPapersAsync()
        {
            lock (_lockObj)
            {
                return Task.FromResult(_customPapers.ToList());
            }
        }

        public Task<PaperModel> ImportPdfAsync(string filePath, string? title = null, string? author = null, string? category = null, IProgress<ImportProgressReport>? progress = null)
        {
            return ImportDocumentAsync(filePath, title, author, category, progress);
        }

        public async Task<PaperModel> ImportDocumentAsync(
            string filePath, 
            string? title = null, 
            string? author = null, 
            string? category = null,
            IProgress<ImportProgressReport>? progress = null)
        {
            _logger.LogInformation("Importing document file from {FilePath}", filePath);

            return await Task.Run(async () =>
            {
                progress?.Report(new ImportProgressReport 
                { 
                    Phase = "Copying & Preparing Document", 
                    CurrentStep = 1, 
                    TotalSteps = 5, 
                    Percentage = 10, 
                    DetailMessage = $"Preparing {Path.GetFileName(filePath)}..." 
                });

                var fileExt = Path.GetExtension(filePath);
                var fileName = Path.GetFileNameWithoutExtension(filePath);
                var paperId = "doc_" + Guid.NewGuid().ToString("N");
                var paperTitle = !string.IsNullOrWhiteSpace(title) ? title : fileName;
                var paperAuthor = !string.IsNullOrWhiteSpace(author) ? author : "Uploaded Document";
                var paperCategory = !string.IsNullOrWhiteSpace(category) ? category : "Custom Documents";
                var currentYear = DateTime.Now.Year.ToString();

                // 1. Copy document file to app storage folder
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var storageDir = Path.Combine(appData, "MyResearchAssistant", "ImportedDocuments");
                Directory.CreateDirectory(storageDir);
                var destPath = Path.Combine(storageDir, $"{paperId}{fileExt}");
                File.Copy(filePath, destPath, overwrite: true);

                // 2. Create PaperModel
                var paper = new PaperModel
                {
                    ItemId = paperId,
                    Title = paperTitle,
                    Author = paperAuthor,
                    Year = currentYear,
                    Category = paperCategory,
                    PdfPath = destPath,
                    Abstract = $"Imported {fileExt.ToUpperInvariant().TrimStart('.')} document ({Path.GetFileName(filePath)})",
                    IsCustom = true
                };

                // 3. Extract structured document text & metadata
                progress?.Report(new ImportProgressReport 
                { 
                    Phase = "Extracting Document Content", 
                    CurrentStep = 2, 
                    TotalSteps = 5, 
                    Percentage = 25, 
                    DetailMessage = "Extracting pages, sections and structure..." 
                });

                int.TryParse(currentYear, out int yearInt);
                var extractedDoc = await _extractorService.ExtractDocumentAsync(destPath, paperTitle, paperAuthor, yearInt);
                extractedDoc.DocumentId = paperId;

                // 4. Chunk document into semantic text chunks
                progress?.Report(new ImportProgressReport 
                { 
                    Phase = "Chunking Document", 
                    CurrentStep = 3, 
                    TotalSteps = 5, 
                    Percentage = 35, 
                    DetailMessage = "Segmenting text into semantic passages..." 
                });

                var chunks = _textChunker.ChunkDocument(extractedDoc, maxTokens: 512, overlap: 64);

                // 5. Generate embeddings with smart throttling and rate-limiting to prevent laptop slowdown
                if (chunks.Count > 0)
                {
                    // For very large documents (e.g. 50-300+ pages), select top informative representative chunks for dense vector embedding
                    // while retaining 100% of all chunks in the store for full-text / BM25 search.
                    const int maxEmbedChunks = 120;
                    List<TextChunk> chunksToEmbed;

                    if (chunks.Count <= maxEmbedChunks)
                    {
                        chunksToEmbed = chunks;
                    }
                    else
                    {
                        // Prioritize first 20 chunks (intro/abstract), last 15 chunks (conclusion/findings),
                        // and evenly spaced representative samples across the entire body.
                        var selectedSet = new HashSet<TextChunk>();
                        
                        foreach (var c in chunks.Take(20)) selectedSet.Add(c);
                        foreach (var c in chunks.TakeLast(15)) selectedSet.Add(c);

                        int middleStep = Math.Max(1, (chunks.Count - 35) / (maxEmbedChunks - 35));
                        for (int i = 20; i < chunks.Count - 15 && selectedSet.Count < maxEmbedChunks; i += middleStep)
                        {
                            selectedSet.Add(chunks[i]);
                        }

                        chunksToEmbed = selectedSet.ToList();
                    }

                    // Process embedding generation with controlled concurrency (max 3 concurrent requests)
                    using var semaphore = new System.Threading.SemaphoreSlim(3, 3);
                    int completed = 0;
                    var tasks = new List<Task>();

                    for (int i = 0; i < chunksToEmbed.Count; i++)
                    {
                        var chunk = chunksToEmbed[i];
                        var textToEmbed = $"[Category: {paperCategory}] [Title: {paperTitle}] [Authors: {paperAuthor}] [Year: {currentYear}]\n{chunk.Text}";

                        tasks.Add(Task.Run(async () =>
                        {
                            await semaphore.WaitAsync();
                            try
                            {
                                chunk.Embedding = await _embeddingService.GenerateEmbeddingAsync(textToEmbed);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex, "Failed generating embedding for chunk");
                                chunk.Embedding = Array.Empty<float>();
                            }
                            finally
                            {
                                semaphore.Release();
                                int done = System.Threading.Interlocked.Increment(ref completed);
                                double pct = 35.0 + (50.0 * done / chunksToEmbed.Count);
                                progress?.Report(new ImportProgressReport
                                {
                                    Phase = "Generating Vector Embeddings",
                                    CurrentStep = done,
                                    TotalSteps = chunksToEmbed.Count,
                                    Percentage = pct,
                                    DetailMessage = $"Indexing embeddings ({done}/{chunksToEmbed.Count})..."
                                });
                            }
                        }));
                    }

                    await Task.WhenAll(tasks);

                    // 6. Insert all chunks into LanceDB vector store
                    progress?.Report(new ImportProgressReport 
                    { 
                        Phase = "Saving to Vector Store", 
                        CurrentStep = 4, 
                        TotalSteps = 5, 
                        Percentage = 90, 
                        DetailMessage = "Writing chunks and indexes to LanceDB..." 
                    });

                    await _lanceDb.InitializeAsync();
                    await _lanceDb.InsertChunksAsync(chunks);
                    _logger.LogInformation("Indexed {Count} text chunks ({EmbeddedCount} embedded) from {Title} into vector store.", 
                        chunks.Count, chunksToEmbed.Count, paperTitle);
                }

                lock (_lockObj)
                {
                    _customPapers.Add(paper);
                    SavePapersToFile();
                }

                progress?.Report(new ImportProgressReport 
                { 
                    Phase = "Complete", 
                    CurrentStep = 5, 
                    TotalSteps = 5, 
                    Percentage = 100, 
                    DetailMessage = $"Successfully imported '{paperTitle}'!" 
                });

                return paper;
            });
        }

        public async Task DeleteCustomPaperAsync(string itemId)
        {
            PaperModel? paper = null;
            lock (_lockObj)
            {
                paper = _customPapers.FirstOrDefault(p => p.ItemId == itemId);
                if (paper != null)
                {
                    _customPapers.Remove(paper);
                    SavePapersToFile();

                    try
                    {
                        if (File.Exists(paper.PdfPath))
                        {
                            File.Delete(paper.PdfPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to delete PDF file at {PdfPath}", paper.PdfPath);
                    }
                }
            }

            try
            {
                await _lanceDb.DeleteDocumentChunksAsync(itemId);
                _logger.LogInformation("Deleted vector chunks for custom paper {ItemId}", itemId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete vector chunks for custom paper {ItemId}", itemId);
            }
        }

        public Task SaveCustomPaperAsync(PaperModel paper)
        {
            lock (_lockObj)
            {
                var existing = _customPapers.FirstOrDefault(p => p.ItemId == paper.ItemId || p.Title.Equals(paper.Title, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    _customPapers.Remove(existing);
                }
                _customPapers.Add(paper);
                SavePapersToFile();
            }
            return Task.CompletedTask;
        }
    }
}
