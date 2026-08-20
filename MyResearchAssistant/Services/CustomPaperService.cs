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

        public Task<PaperModel> ImportPdfAsync(string filePath, string? title = null, string? author = null, string? category = null)
        {
            return ImportDocumentAsync(filePath, title, author, category);
        }

        public async Task<PaperModel> ImportDocumentAsync(string filePath, string? title = null, string? author = null, string? category = null)
        {
            _logger.LogInformation("Importing document file from {FilePath}", filePath);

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
            int.TryParse(currentYear, out int yearInt);
            var extractedDoc = await _extractorService.ExtractDocumentAsync(destPath, paperTitle, paperAuthor, yearInt);
            extractedDoc.DocumentId = paperId;

            // 4. Chunk document into semantic text chunks
            var chunks = _textChunker.ChunkDocument(extractedDoc, maxTokens: 512, overlap: 64);

            // 5. If chunks exist, generate embeddings & index into LanceDB
            if (chunks.Count > 0)
            {
                foreach (var chunk in chunks)
                {
                    var textToEmbed = $"[Category: {paperCategory}] [Title: {paperTitle}] [Authors: {paperAuthor}] [Year: {currentYear}]\n{chunk.Text}";
                    chunk.Embedding = await _embeddingService.GenerateEmbeddingAsync(textToEmbed);
                }

                await _lanceDb.InitializeAsync();
                await _lanceDb.InsertChunksAsync(chunks);
                _logger.LogInformation("Indexed {Count} text chunks from imported document {Title} into vector store.", chunks.Count, paperTitle);
            }

            lock (_lockObj)
            {
                _customPapers.Add(paper);
                SavePapersToFile();
            }

            return paper;
        }

        public Task DeleteCustomPaperAsync(string itemId)
        {
            lock (_lockObj)
            {
                var paper = _customPapers.FirstOrDefault(p => p.ItemId == itemId);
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
            return Task.CompletedTask;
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
