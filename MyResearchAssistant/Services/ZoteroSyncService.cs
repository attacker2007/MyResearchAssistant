using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class PaperOverrideModel
    {
        public string ItemId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Year { get; set; } = string.Empty;
        public string Category { get; set; } = "General";
        public string Abstract { get; set; } = string.Empty;
        public string Publication { get; set; } = string.Empty;
        public string Doi { get; set; } = string.Empty;
    }

    public class ZoteroSyncService : IZoteroSyncService
    {
        private readonly ILogger<ZoteroSyncService> _logger;
        private readonly ILanceDbService _lanceDbService;
        private readonly IEmbeddingService _embeddingService;
        private readonly ICustomPaperService _customPaperService;
        private readonly IZoteroApiService _apiService;
        private readonly IDocumentExtractorService _extractorService;
        private readonly ITextChunkerService _textChunker;
        private readonly string _zoteroDbPath;
        private readonly string _overridesFilePath;
        private readonly string _deletedIdsFilePath;
        private readonly Dictionary<string, PaperOverrideModel> _overrides = new();
        private readonly HashSet<string> _deletedIds = new();
        private readonly object _lockObj = new();
        private List<PaperModel> _cachedPapers = new();

        public ZoteroSyncService(
            ILogger<ZoteroSyncService> logger,
            ILanceDbService lanceDbService,
            IEmbeddingService embeddingService,
            ICustomPaperService customPaperService,
            IZoteroApiService apiService,
            IDocumentExtractorService extractorService,
            ITextChunkerService textChunker)
        {
            _logger = logger;
            _lanceDbService = lanceDbService;
            _embeddingService = embeddingService;
            _customPaperService = customPaperService;
            _apiService = apiService;
            _extractorService = extractorService;
            _textChunker = textChunker;

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            
            var zCfgFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyResearchAssistant", "zotero_config.json");
            string dbPath = "";
            try { if (File.Exists(zCfgFile)) { var cfg = System.Text.Json.JsonSerializer.Deserialize<ZoteroConfig>(File.ReadAllText(zCfgFile)); dbPath = cfg?.DbPath ?? ""; } } catch { }
            
            _zoteroDbPath = !string.IsNullOrWhiteSpace(dbPath) ? dbPath : Path.Combine(userProfile, "Zotero", "zotero.sqlite");

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _overridesFilePath = Path.Combine(folder, "library_overrides.json");
            _deletedIdsFilePath = Path.Combine(folder, "deleted_paper_ids.json");

            LoadLocalMetadataStore();
        }

        private void LoadLocalMetadataStore()
        {
            lock (_lockObj)
            {
                try
                {
                    if (File.Exists(_overridesFilePath))
                    {
                        var json = File.ReadAllText(_overridesFilePath);
                        var list = JsonSerializer.Deserialize<List<PaperOverrideModel>>(json);
                        if (list != null)
                        {
                            _overrides.Clear();
                            foreach (var item in list)
                            {
                                _overrides[item.ItemId] = item;
                            }
                        }
                    }

                    if (File.Exists(_deletedIdsFilePath))
                    {
                        var json = File.ReadAllText(_deletedIdsFilePath);
                        var set = JsonSerializer.Deserialize<HashSet<string>>(json);
                        if (set != null)
                        {
                            _deletedIds.Clear();
                            foreach (var id in set)
                            {
                                _deletedIds.Add(id);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load library local overrides.");
                }
            }
        }

        private void SaveOverridesToFile()
        {
            lock (_lockObj)
            {
                try
                {
                    var list = _overrides.Values.ToList();
                    var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(_overridesFilePath, json);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to save library overrides to disk.");
                }
            }
        }

        private void SaveDeletedIdsToFile()
        {
            lock (_lockObj)
            {
                try
                {
                    var json = JsonSerializer.Serialize(_deletedIds, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(_deletedIdsFilePath, json);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to save deleted IDs to disk.");
                }
            }
        }

        public async Task<List<PaperModel>> GetPapersAsync()
        {
            var customPapers = await _customPaperService.GetCustomPapersAsync();
            var combined = new List<PaperModel>(_cachedPapers);
            combined.AddRange(customPapers);

            lock (_lockObj)
            {
                // Filter deleted & apply overrides
                var visible = combined.Where(p => !_deletedIds.Contains(p.ItemId)).ToList();
                foreach (var paper in visible)
                {
                    if (_overrides.TryGetValue(paper.ItemId, out var ov))
                    {
                        paper.Title = ov.Title;
                        paper.Author = ov.Author;
                        paper.Year = ov.Year;
                        paper.Category = ov.Category;
                        paper.Abstract = ov.Abstract;
                        paper.Publication = ov.Publication;
                        paper.Doi = ov.Doi;
                        paper.IsEdited = true;
                    }
                }
                return visible;
            }
        }

        public async Task UpdatePaperAsync(PaperModel paper)
        {
            if (paper == null || string.IsNullOrWhiteSpace(paper.ItemId)) return;

            lock (_lockObj)
            {
                _overrides[paper.ItemId] = new PaperOverrideModel
                {
                    ItemId = paper.ItemId,
                    Title = paper.Title,
                    Author = paper.Author,
                    Year = paper.Year,
                    Category = paper.Category,
                    Abstract = paper.Abstract,
                    Publication = paper.Publication,
                    Doi = paper.Doi
                };
                paper.IsEdited = true;
                SaveOverridesToFile();

                var cached = _cachedPapers.FirstOrDefault(p => p.ItemId == paper.ItemId);
                if (cached != null)
                {
                    cached.Title = paper.Title;
                    cached.Author = paper.Author;
                    cached.Year = paper.Year;
                    cached.Category = paper.Category;
                    cached.Abstract = paper.Abstract;
                    cached.Publication = paper.Publication;
                    cached.Doi = paper.Doi;
                    cached.IsEdited = true;
                }
            }

            await Task.CompletedTask;
        }

        public async Task DeletePaperAsync(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;

            lock (_lockObj)
            {
                _deletedIds.Add(itemId);
                SaveDeletedIdsToFile();
                _cachedPapers.RemoveAll(p => p.ItemId == itemId);
            }

            await _lanceDbService.DeleteDocumentChunksAsync(itemId);
            await _customPaperService.DeleteCustomPaperAsync(itemId);
        }

        public async Task RestorePaperAsync(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;

            lock (_lockObj)
            {
                _deletedIds.Remove(itemId);
                _overrides.Remove(itemId);
                SaveDeletedIdsToFile();
                SaveOverridesToFile();
            }

            await Task.CompletedTask;
        }

        public async Task<List<PaperModel>> SyncAsync(IProgress<(int current, int total, string message)>? progress = null)
        {
            var config = _apiService.Config;
            List<PaperModel>? papers = null;

            // Tier 1: Zotero Web API (Primary)
            if (config.SyncSource != "DbOnly" && config.SyncSource != "LocalApiOnly" &&
                !string.IsNullOrWhiteSpace(config.UserId) && !string.IsNullOrWhiteSpace(config.ApiKey))
            {
                try
                {
                    progress?.Report((5, 100, "Connecting to Zotero Web API..."));
                    papers = await _apiService.FetchPapersFromWebApiAsync(progress);
                    _logger.LogInformation("Successfully synced {Count} papers via Zotero Web API.", papers.Count);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Zotero Web API sync failed. Falling back to Local API / DB...");
                    progress?.Report((15, 100, "Web API unavailable. Falling back to Local API..."));
                }
            }

            // Tier 2: Zotero Local API (127.0.0.1:23119)
            if ((papers == null || papers.Count == 0) && config.SyncSource != "DbOnly" && config.SyncSource != "WebOnly")
            {
                try
                {
                    progress?.Report((20, 100, "Connecting to Zotero Local API (127.0.0.1:23119)..."));
                    papers = await _apiService.FetchPapersFromLocalApiAsync(progress);
                    _logger.LogInformation("Successfully synced {Count} papers via Zotero Local API.", papers.Count);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Zotero Local API sync failed. Falling back to local SQLite database...");
                }
            }

            // Tier 3: Local SQLite Database Fallback
            if (papers == null || papers.Count == 0)
            {
                progress?.Report((30, 100, "Reading local Zotero SQLite database..."));
                papers = await FetchFromLocalSqliteDbAsync(progress);
            }

            _cachedPapers = papers ?? new List<PaperModel>();

            // 4. Index papers incrementally into vector store
            progress?.Report((70, 100, $"Indexing {_cachedPapers.Count} papers into database..."));
            await IndexPapersForSearchAsync(_cachedPapers, progress);

            return await GetPapersAsync();
        }

        private async Task<List<PaperModel>> FetchFromLocalSqliteDbAsync(IProgress<(int current, int total, string message)>? progress)
        {
            if (!File.Exists(_zoteroDbPath))
            {
                _logger.LogWarning("Zotero database not found at {DbPath}", _zoteroDbPath);
                progress?.Report((0, 0, "Zotero database file not found."));
                return new List<PaperModel>();
            }

            var papers = new List<PaperModel>();
            string tempDbPath = Path.Combine(Path.GetTempPath(), "mra_zotero_temp.sqlite");

            try
            {
                progress?.Report((35, 100, "Opening local Zotero database..."));
                CopyFileWithShare(_zoteroDbPath, tempDbPath);

                string walPath = _zoteroDbPath + "-wal";
                if (File.Exists(walPath))
                {
                    CopyFileWithShare(walPath, tempDbPath + "-wal");
                }

                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = tempDbPath,
                    Mode = SqliteOpenMode.ReadOnly
                };

                using var connection = new SqliteConnection(builder.ConnectionString);
                await connection.OpenAsync();

                var categoryMap = new Dictionary<long, string>();
                string collectionQuery = @"
                    SELECT collectionID, collectionName, parentCollectionID 
                    FROM collections;";
                using (var collCmd = connection.CreateCommand())
                {
                    collCmd.CommandText = collectionQuery;
                    using var collReader = await collCmd.ExecuteReaderAsync();
                    var rawColls = new Dictionary<long, (string name, long? parentId)>();
                    while (await collReader.ReadAsync())
                    {
                        long id = collReader.GetInt64(0);
                        string name = collReader.IsDBNull(1) ? "" : collReader.GetString(1);
                        long? parentId = collReader.IsDBNull(2) ? null : collReader.GetInt64(2);
                        rawColls[id] = (name, parentId);
                    }

                    foreach (var kv in rawColls)
                    {
                        var parts = new List<string> { kv.Value.name };
                        var currParent = kv.Value.parentId;
                        while (currParent.HasValue && rawColls.TryGetValue(currParent.Value, out var parentVal))
                        {
                            parts.Insert(0, parentVal.name);
                            currParent = parentVal.parentId;
                        }
                        categoryMap[kv.Key] = string.Join(" > ", parts);
                    }
                }

                string query = @"
                    SELECT 
                        items.itemID,
                        COALESCE(
                            (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 1 LIMIT 1),
                            (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 110 LIMIT 1),
                            'Untitled Paper'
                        ) AS title,
                        (SELECT GROUP_CONCAT(
                            CASE 
                                WHEN creators.lastName IS NOT NULL AND creators.firstName IS NOT NULL AND LENGTH(creators.lastName) > 0 AND LENGTH(creators.firstName) > 0 
                                    THEN creators.lastName || ', ' || creators.firstName
                                WHEN creators.lastName IS NOT NULL AND LENGTH(creators.lastName) > 0 
                                    THEN creators.lastName
                                WHEN creators.firstName IS NOT NULL AND LENGTH(creators.firstName) > 0 
                                    THEN creators.firstName
                                ELSE NULL
                            END, '; ')
                         FROM (
                             SELECT itemCreators.itemID, creators.lastName, creators.firstName, itemCreators.orderIndex
                             FROM itemCreators 
                             JOIN creators ON itemCreators.creatorID = creators.creatorID 
                             WHERE itemCreators.itemID = items.itemID
                             ORDER BY itemCreators.orderIndex
                         )) AS author,
                        (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 6 LIMIT 1) AS date,
                        (SELECT collectionID FROM collectionItems WHERE itemID = items.itemID LIMIT 1) AS collectionID,
                        (SELECT path FROM itemAttachments WHERE parentItemID = items.itemID AND (contentType = 'application/pdf' OR path LIKE '%.pdf') LIMIT 1) AS pdfPath,
                        (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 2 LIMIT 1) AS abstractNote,
                        (SELECT key FROM items AS attachmentItems JOIN itemAttachments ON attachmentItems.itemID = itemAttachments.itemID WHERE itemAttachments.parentItemID = items.itemID LIMIT 1) AS attachmentKey,
                        (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 11 LIMIT 1) AS publication,
                        (SELECT value FROM itemData JOIN itemDataValues ON itemData.valueID = itemDataValues.valueID WHERE itemData.itemID = items.itemID AND itemData.fieldID = 26 LIMIT 1) AS doi
                    FROM items
                    WHERE items.itemTypeID NOT IN (
                        SELECT itemTypeID FROM itemTypes WHERE typeName IN ('attachment', 'note', 'annotation')
                    );";

                using var command = connection.CreateCommand();
                command.CommandText = query;

                using var reader = await command.ExecuteReaderAsync();
                var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var storageDir = Path.Combine(userProfile, "Zotero", "storage");

                while (await reader.ReadAsync())
                {
                    long itemId = reader.GetInt64(0);
                    string title = reader.IsDBNull(1) ? "Untitled Paper" : reader.GetString(1);
                    string author = reader.IsDBNull(2) ? "Unknown Author" : reader.GetString(2);
                    string rawDate = reader.IsDBNull(3) ? "Unknown" : reader.GetString(3);
                    long? collectionId = reader.IsDBNull(4) ? null : reader.GetInt64(4);
                    string rawPdfPath = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                    string abstractNote = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
                    string attachmentKey = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
                    string publication = reader.IsDBNull(8) ? string.Empty : reader.GetString(8);
                    string doi = reader.IsDBNull(9) ? string.Empty : reader.GetString(9);

                    string year = "Unknown";
                    if (!string.IsNullOrWhiteSpace(rawDate))
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(rawDate, @"\b(19|20)\d{2}\b");
                        if (match.Success) year = match.Value;
                    }

                    string category = "General";
                    if (collectionId.HasValue && categoryMap.TryGetValue(collectionId.Value, out var resolvedCategory))
                    {
                        category = resolvedCategory;
                    }

                    string fullPdfPath = string.Empty;
                    if (!string.IsNullOrWhiteSpace(rawPdfPath))
                    {
                        if (rawPdfPath.StartsWith("storage:"))
                        {
                            var filename = rawPdfPath.Substring("storage:".Length);
                            fullPdfPath = Path.Combine(storageDir, attachmentKey, filename);
                        }
                        else if (File.Exists(rawPdfPath))
                        {
                            fullPdfPath = rawPdfPath;
                        }
                    }

                    // Fallback to storage key folder if rawPdfPath was empty
                    if (string.IsNullOrWhiteSpace(fullPdfPath) && !string.IsNullOrWhiteSpace(attachmentKey) && Directory.Exists(storageDir))
                    {
                        var attachDir = Path.Combine(storageDir, attachmentKey);
                        if (Directory.Exists(attachDir))
                        {
                            var pdfs = Directory.GetFiles(attachDir, "*.pdf");
                            if (pdfs.Length > 0) fullPdfPath = pdfs[0];
                        }
                    }

                    papers.Add(new PaperModel
                    {
                        ItemId = itemId.ToString(),
                        Title = title,
                        Author = author,
                        Year = year,
                        Category = category,
                        Publication = publication,
                        Doi = doi,
                        PdfPath = fullPdfPath,
                        Abstract = abstractNote,
                        IsCustom = false
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read local SQLite database.");
            }
            finally
            {
                try
                {
                    if (File.Exists(tempDbPath)) File.Delete(tempDbPath);
                    if (File.Exists(tempDbPath + "-wal")) File.Delete(tempDbPath + "-wal");
                }
                catch { }
            }

            return papers;
        }

        private async Task IndexPapersForSearchAsync(List<PaperModel> papers, IProgress<(int current, int total, string message)>? progress)
        {
            await _lanceDbService.InitializeAsync();
            var existingDocIds = _lanceDbService.GetIndexedDocumentIds();

            var newPapers = papers.Where(p => !existingDocIds.Contains(p.ItemId)).ToList();

            if (newPapers.Count == 0)
            {
                _logger.LogInformation("All {Count} papers are already indexed in database.", papers.Count);
                progress?.Report((100, 100, $"All {papers.Count} papers are up-to-date in database."));
                return;
            }

            _logger.LogInformation("Indexing {Count} documents into search database...", newPapers.Count);
            var chunks = new List<TextChunk>();

            for (int i = 0; i < newPapers.Count; i++)
            {
                var paper = newPapers[i];
                int currentPercent = 50 + (int)((double)(i + 1) / newPapers.Count * 50);
                progress?.Report((currentPercent, 100, $"Indexing document {i + 1} of {newPapers.Count}: '{paper.Title}'"));

                int.TryParse(paper.Year, out int yearVal);

                // If PDF file exists, extract text sections
                bool extractedAny = false;
                if (!string.IsNullOrWhiteSpace(paper.PdfPath) && File.Exists(paper.PdfPath))
                {
                    try
                    {
                        var extractedDoc = await _extractorService.ExtractDocumentAsync(paper.PdfPath, paper.Title, paper.Author, yearVal);
                        extractedDoc.DocumentId = paper.ItemId;
                        var docChunks = _textChunker.ChunkDocument(extractedDoc);

                        if (docChunks.Count > 0)
                        {
                            // Cap at 20 key chunks per paper to guarantee high performance and fast retrieval
                            var topChunks = docChunks.Take(20).ToList();
                            foreach (var c in topChunks)
                            {
                                c.DocumentId = paper.ItemId;
                                c.SectionHeading = !string.IsNullOrWhiteSpace(c.SectionHeading) ? c.SectionHeading : paper.Category;
                                c.Embedding = await _embeddingService.GenerateEmbeddingAsync(c.Text);
                                chunks.Add(c);
                            }
                            extractedAny = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to extract text from {PdfPath}, falling back to metadata chunk.", paper.PdfPath);
                    }
                }

                // Fallback metadata / abstract chunk if PDF is missing, empty, or unreadable
                if (!extractedAny)
                {
                    string abstractOrInfo = !string.IsNullOrWhiteSpace(paper.Abstract)
                        ? paper.Abstract
                        : $"Paper title: '{paper.Title}'. Authors: {paper.Author}. Published: {paper.Year}.";

                    string content = $"[Category: {paper.Category}] [Title: {paper.Title}] [Authors: {paper.Author}] [Year: {paper.Year}]\n{abstractOrInfo}";

                    var chunk = new TextChunk
                    {
                        DocumentId = paper.ItemId,
                        Title = paper.Title,
                        Author = paper.Author,
                        Year = yearVal,
                        PageNumber = 1,
                        SectionHeading = paper.Category,
                        Text = content,
                        FilePath = paper.PdfPath,
                        FileName = paper.FileName,
                        FileType = !string.IsNullOrWhiteSpace(paper.PdfPath) ? Path.GetExtension(paper.PdfPath).TrimStart('.') : "pdf"
                    };

                    chunk.Embedding = await _embeddingService.GenerateEmbeddingAsync(content);
                    chunks.Add(chunk);
                }

                // Incremental database commit every 25 papers
                if (chunks.Count >= 100)
                {
                    await _lanceDbService.InsertChunksAsync(chunks);
                    chunks.Clear();
                }
            }

            if (chunks.Count > 0)
            {
                await _lanceDbService.InsertChunksAsync(chunks);
            }

            progress?.Report((100, 100, $"Successfully synced & indexed {newPapers.Count} documents."));
        }

        private static void CopyFileWithShare(string src, string dest)
        {
            using var srcStream = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var destStream = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            srcStream.CopyTo(destStream);
        }
    }
}
