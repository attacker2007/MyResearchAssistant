using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IZoteroApiService
    {
        ZoteroConfig Config { get; }
        void SaveConfig(ZoteroConfig config);
        Task<(bool success, string message, int itemCount)> TestWebApiAsync(string userId, string apiKey, string libraryType = "user");
        Task<(bool success, string message)> TestLocalApiAsync(string localApiUrl = "http://127.0.0.1:23119");
        Task<List<PaperModel>> FetchPapersFromWebApiAsync(IProgress<(int current, int total, string message)>? progress = null);
        Task<List<PaperModel>> FetchPapersFromLocalApiAsync(IProgress<(int current, int total, string message)>? progress = null);
        Task<(bool success, string message)> AddPaperToZoteroAsync(PaperModel paper);
    }

    public class ZoteroApiService : IZoteroApiService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<ZoteroApiService> _logger;
        private readonly string _configFilePath;
        private ZoteroConfig _config = new();

        public ZoteroConfig Config => _config;

        public ZoteroApiService(HttpClient httpClient, ILogger<ZoteroApiService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _configFilePath = Path.Combine(folder, "zotero_config.json");

            LoadConfig();
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    var json = File.ReadAllText(_configFilePath);
                    var cfg = JsonSerializer.Deserialize<ZoteroConfig>(json);
                    if (cfg != null) _config = cfg;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load Zotero configuration.");
            }
        }

        public void SaveConfig(ZoteroConfig config)
        {
            try
            {
                _config = config;
                var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configFilePath, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save Zotero configuration.");
            }
        }

        public async Task<(bool success, string message, int itemCount)> TestWebApiAsync(string userId, string apiKey, string libraryType = "user")
        {
            if (string.IsNullOrWhiteSpace(userId)) return (false, "User ID / Group ID cannot be empty.", 0);
            if (string.IsNullOrWhiteSpace(apiKey)) return (false, "API Key cannot be empty.", 0);

            try
            {
                var typeSegment = libraryType.Equals("group", StringComparison.OrdinalIgnoreCase) ? "groups" : "users";
                var url = $"https://api.zotero.org/{typeSegment}/{userId}/items/top?limit=1";

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Zotero-API-Version", "3");
                request.Headers.Add("Zotero-API-Key", apiKey);

                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
                var response = await _httpClient.SendAsync(request, cts.Token);

                if (response.IsSuccessStatusCode)
                {
                    int totalCount = 0;
                    if (response.Headers.TryGetValues("Total-Results", out var vals))
                    {
                        int.TryParse(vals.FirstOrDefault(), out totalCount);
                    }
                    return (true, $"Successfully connected to Zotero Web API! Found {totalCount} items in library.", totalCount);
                }
                else if (response.StatusCode == System.Net.HttpStatusCode.Forbidden || response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    return (false, "Authentication failed: Invalid API Key or insufficient permissions for this User ID.", 0);
                }
                else
                {
                    return (false, $"Zotero Web API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase})", 0);
                }
            }
            catch (Exception ex)
            {
                return (false, $"Connection error: {ex.Message}", 0);
            }
        }

        public async Task<(bool success, string message)> TestLocalApiAsync(string localApiUrl = "http://127.0.0.1:23119")
        {
            try
            {
                var url = localApiUrl.TrimEnd('/') + "/api/users/0/items?limit=1";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(3));
                var response = await _httpClient.SendAsync(request, cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    return (true, "Connected to Zotero Local API successfully!");
                }
            }
            catch { }

            // Secondary test on connector ping
            try
            {
                var url = localApiUrl.TrimEnd('/') + "/connector/ping";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(3));
                var response = await _httpClient.SendAsync(request, cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    return (true, "Connected to Zotero Local Connector!");
                }
            }
            catch { }

            return (false, "Local Zotero API not reachable. Make sure Zotero 7 is running.");
        }

        public async Task<List<PaperModel>> FetchPapersFromWebApiAsync(IProgress<(int current, int total, string message)>? progress = null)
        {
            var userId = _config.UserId;
            var apiKey = _config.ApiKey;
            var typeSegment = _config.LibraryType.Equals("group", StringComparison.OrdinalIgnoreCase) ? "groups" : "users";

            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Zotero Web API credentials are not configured.");
            }

            var papers = new List<PaperModel>();
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var localZoteroStorage = Path.Combine(userProfile, "Zotero", "storage");

            // 1. Fetch Collections
            progress?.Report((5, 100, "Web API: Fetching collection categories..."));
            var categoryMap = new Dictionary<string, string>();
            try
            {
                var collUrl = $"https://api.zotero.org/{typeSegment}/{userId}/collections?limit=100";
                using var collReq = new HttpRequestMessage(HttpMethod.Get, collUrl);
                collReq.Headers.Add("Zotero-API-Version", "3");
                collReq.Headers.Add("Zotero-API-Key", apiKey);
                var collResp = await _httpClient.SendAsync(collReq);
                if (collResp.IsSuccessStatusCode)
                {
                    var collJson = await collResp.Content.ReadAsStringAsync();
                    using var collDoc = JsonDocument.Parse(collJson);
                    var colls = new Dictionary<string, (string name, string? parent)>();
                    foreach (var el in collDoc.RootElement.EnumerateArray())
                    {
                        var key = el.GetProperty("key").GetString() ?? "";
                        var data = el.GetProperty("data");
                        var name = data.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        var parent = data.TryGetProperty("parentCollection", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                        colls[key] = (name, parent);
                    }

                    foreach (var kv in colls)
                    {
                        var parts = new List<string> { kv.Value.name };
                        var currParent = kv.Value.parent;
                        while (!string.IsNullOrWhiteSpace(currParent) && colls.TryGetValue(currParent, out var pVal))
                        {
                            parts.Insert(0, pVal.name);
                            currParent = pVal.parent;
                        }
                        categoryMap[kv.Key] = string.Join(" > ", parts);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to fetch Zotero collections via Web API.");
            }

            // 2. Build fast local storage directory map (key -> pdfPath)
            var storageMap = BuildStorageFolderMap(localZoteroStorage);

            // 3. Paginate through ALL items until fully retrieved
            int start = 0;
            int limit = 100;
            int totalResults = 0;

            var parentItemsMap = new Dictionary<string, PaperModel>();
            var parentToAttachmentKey = new Dictionary<string, string>();

            while (true)
            {
                var itemsUrl = $"https://api.zotero.org/{typeSegment}/{userId}/items?limit={limit}&start={start}";

                using var itemsReq = new HttpRequestMessage(HttpMethod.Get, itemsUrl);
                itemsReq.Headers.Add("Zotero-API-Version", "3");
                itemsReq.Headers.Add("Zotero-API-Key", apiKey);

                var itemsResp = await _httpClient.SendAsync(itemsReq);
                if (!itemsResp.IsSuccessStatusCode)
                {
                    break;
                }

                if (itemsResp.Headers.TryGetValues("Total-Results", out var tVals) && int.TryParse(tVals.FirstOrDefault(), out var total))
                {
                    totalResults = total;
                }

                var itemsJson = await itemsResp.Content.ReadAsStringAsync();
                using var itemsDoc = JsonDocument.Parse(itemsJson);

                var batchCount = itemsDoc.RootElement.GetArrayLength();
                if (batchCount == 0)
                {
                    break;
                }

                progress?.Report((start + batchCount, totalResults > 0 ? totalResults : start + batchCount, $"Web API: Processing items {start + 1} to {start + batchCount}..."));

                foreach (var el in itemsDoc.RootElement.EnumerateArray())
                {
                    var data = el.GetProperty("data");
                    var itemType = data.TryGetProperty("itemType", out var it) ? it.GetString() ?? "" : "";
                    var itemKey = el.GetProperty("key").GetString() ?? Guid.NewGuid().ToString();

                    if (itemType == "attachment")
                    {
                        if (data.TryGetProperty("parentItem", out var pItem))
                        {
                            var pKey = pItem.GetString();
                            if (!string.IsNullOrWhiteSpace(pKey))
                            {
                                parentToAttachmentKey[pKey] = itemKey;
                            }
                        }
                        continue;
                    }
                    if (itemType == "note" || itemType == "annotation") continue;

                    var title = data.TryGetProperty("title", out var t) ? t.GetString() ?? "Untitled Document" : "Untitled Document";
                    var dateStr = data.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
                    var abstractNote = data.TryGetProperty("abstractNote", out var a) ? a.GetString() ?? "" : "";
                    var publication = data.TryGetProperty("publicationTitle", out var pub) ? pub.GetString() ?? "" : "";
                    var doi = data.TryGetProperty("DOI", out var doiProp) ? doiProp.GetString() ?? "" : "";
                    var url = data.TryGetProperty("url", out var uProp) ? uProp.GetString() ?? "" : "";

                    // Authors: Parse and format full academic author list
                    var authorList = new List<string>();
                    if (data.TryGetProperty("creators", out var creatorsArr) && creatorsArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var c in creatorsArr.EnumerateArray())
                        {
                            if (c.TryGetProperty("name", out var fn) && !string.IsNullOrWhiteSpace(fn.GetString()))
                            {
                                authorList.Add(fn.GetString()!.Trim());
                            }
                            else
                            {
                                var last = c.TryGetProperty("lastName", out var ln) ? ln.GetString()?.Trim() : "";
                                var first = c.TryGetProperty("firstName", out var fst) ? fst.GetString()?.Trim() : "";

                                if (!string.IsNullOrWhiteSpace(last) && !string.IsNullOrWhiteSpace(first))
                                {
                                    authorList.Add($"{last}, {first}");
                                }
                                else if (!string.IsNullOrWhiteSpace(last))
                                {
                                    authorList.Add(last);
                                }
                                else if (!string.IsNullOrWhiteSpace(first))
                                {
                                    authorList.Add(first);
                                }
                            }
                        }
                    }
                    var author = authorList.Count > 0 ? string.Join("; ", authorList) : "Unknown Author";

                    // Year
                    var year = "Unknown";
                    if (!string.IsNullOrWhiteSpace(dateStr))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(dateStr, @"\b(19|20)\d{2}\b");
                        if (m.Success) year = m.Value;
                    }

                    // Category
                    var category = "General";
                    if (data.TryGetProperty("collections", out var collsArr) && collsArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var cKey in collsArr.EnumerateArray())
                        {
                            var ck = cKey.GetString() ?? "";
                            if (categoryMap.TryGetValue(ck, out var resolvedCat))
                            {
                                category = resolvedCat;
                                break;
                            }
                        }
                    }

                    var paper = new PaperModel
                    {
                        ItemId = itemKey,
                        Title = title,
                        Author = author,
                        Year = year,
                        Category = category,
                        Publication = publication,
                        Doi = doi,
                        Url = url,
                        Abstract = abstractNote,
                        IsCustom = false
                    };

                    parentItemsMap[itemKey] = paper;
                }

                start += batchCount;
                if (totalResults > 0 && start >= totalResults) break;
                if (batchCount < limit) break;
            }

            // 4. Link PDFs from attachments and storage map
            foreach (var (parentKey, paper) in parentItemsMap)
            {
                // Method A: Check attachment key link
                if (parentToAttachmentKey.TryGetValue(parentKey, out var attachKey) && storageMap.TryGetValue(attachKey, out var pdfByAttachKey))
                {
                    paper.PdfPath = pdfByAttachKey;
                }
                // Method B: Check item key directly in storage
                else if (storageMap.TryGetValue(parentKey, out var pdfByParentKey))
                {
                    paper.PdfPath = pdfByParentKey;
                }
                // Method C: Fuzzy match title in storage PDF filenames
                else
                {
                    var cleanTitle = new string(paper.Title.Where(char.IsLetterOrDigit).ToArray());
                    if (cleanTitle.Length > 8)
                    {
                        var match = storageMap.Values.FirstOrDefault(p =>
                        {
                            var fn = Path.GetFileNameWithoutExtension(p);
                            var cleanFn = new string(fn.Where(char.IsLetterOrDigit).ToArray());
                            return cleanFn.Contains(cleanTitle, StringComparison.OrdinalIgnoreCase) || cleanTitle.Contains(cleanFn, StringComparison.OrdinalIgnoreCase);
                        });
                        if (match != null)
                        {
                            paper.PdfPath = match;
                        }
                    }
                }

                papers.Add(paper);
            }

            return papers;
        }

        private static Dictionary<string, string> BuildStorageFolderMap(string localZoteroStorage)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(localZoteroStorage)) return map;

            try
            {
                var dirs = Directory.GetDirectories(localZoteroStorage);
                foreach (var dir in dirs)
                {
                    var folderKey = Path.GetFileName(dir);
                    var pdfs = Directory.GetFiles(dir, "*.pdf");
                    if (pdfs.Length > 0)
                    {
                        map[folderKey] = pdfs[0];
                    }
                }
            }
            catch { }
            return map;
        }

        public async Task<List<PaperModel>> FetchPapersFromLocalApiAsync(IProgress<(int current, int total, string message)>? progress = null)
        {
            var localUrl = _config.LocalApiUrl.TrimEnd('/');
            var itemsUrl = $"{localUrl}/api/users/0/items?limit=100";

            progress?.Report((10, 100, "Connecting to Zotero Local API (127.0.0.1:23119)..."));
            using var req = new HttpRequestMessage(HttpMethod.Get, itemsUrl);
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));

            var resp = await _httpClient.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Local API returned {(int)resp.StatusCode}");
            }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var localZoteroStorage = Path.Combine(userProfile, "Zotero", "storage");
            var storageMap = BuildStorageFolderMap(localZoteroStorage);

            var json = await resp.Content.ReadAsStringAsync();
            var papers = new List<PaperModel>();
            using var doc = JsonDocument.Parse(json);

            var parentItemsMap = new Dictionary<string, PaperModel>();
            var parentToAttachmentKey = new Dictionary<string, string>();

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var data = el.GetProperty("data");
                var itemType = data.TryGetProperty("itemType", out var it) ? it.GetString() ?? "" : "";
                var itemKey = el.GetProperty("key").GetString() ?? Guid.NewGuid().ToString();

                if (itemType == "attachment")
                {
                    if (data.TryGetProperty("parentItem", out var pItem))
                    {
                        var pKey = pItem.GetString();
                        if (!string.IsNullOrWhiteSpace(pKey))
                        {
                            parentToAttachmentKey[pKey] = itemKey;
                        }
                    }
                    continue;
                }
                if (itemType == "note") continue;

                var title = data.TryGetProperty("title", out var t) ? t.GetString() ?? "Untitled Document" : "Untitled Document";
                var dateStr = data.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
                var abstractNote = data.TryGetProperty("abstractNote", out var a) ? a.GetString() ?? "" : "";
                var publication = data.TryGetProperty("publicationTitle", out var pub) ? pub.GetString() ?? "" : "";
                var doi = data.TryGetProperty("DOI", out var doiProp) ? doiProp.GetString() ?? "" : "";

                // Authors
                var authorList = new List<string>();
                if (data.TryGetProperty("creators", out var creatorsArr) && creatorsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in creatorsArr.EnumerateArray())
                    {
                        if (c.TryGetProperty("name", out var fn) && !string.IsNullOrWhiteSpace(fn.GetString()))
                        {
                            authorList.Add(fn.GetString()!.Trim());
                        }
                        else
                        {
                            var last = c.TryGetProperty("lastName", out var ln) ? ln.GetString()?.Trim() : "";
                            var first = c.TryGetProperty("firstName", out var fst) ? fst.GetString()?.Trim() : "";

                            if (!string.IsNullOrWhiteSpace(last) && !string.IsNullOrWhiteSpace(first))
                            {
                                authorList.Add($"{last}, {first}");
                            }
                            else if (!string.IsNullOrWhiteSpace(last))
                            {
                                authorList.Add(last);
                            }
                            else if (!string.IsNullOrWhiteSpace(first))
                            {
                                authorList.Add(first);
                            }
                        }
                    }
                }
                var author = authorList.Count > 0 ? string.Join("; ", authorList) : "Unknown Author";

                var year = "Unknown";
                if (!string.IsNullOrWhiteSpace(dateStr))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(dateStr, @"\b(19|20)\d{2}\b");
                    if (m.Success) year = m.Value;
                }

                var paper = new PaperModel
                {
                    ItemId = itemKey,
                    Title = title,
                    Author = author,
                    Year = year,
                    Category = "General",
                    Publication = publication,
                    Doi = doi,
                    Abstract = abstractNote,
                    IsCustom = false
                };

                parentItemsMap[itemKey] = paper;
            }

            foreach (var (parentKey, paper) in parentItemsMap)
            {
                if (parentToAttachmentKey.TryGetValue(parentKey, out var attachKey) && storageMap.TryGetValue(attachKey, out var pdfByAttachKey))
                {
                    paper.PdfPath = pdfByAttachKey;
                }
                else if (storageMap.TryGetValue(parentKey, out var pdfByParentKey))
                {
                    paper.PdfPath = pdfByParentKey;
                }
                papers.Add(paper);
            }

            return papers;
        }

        public async Task<(bool success, string message)> AddPaperToZoteroAsync(PaperModel paper)
        {
            if (string.IsNullOrWhiteSpace(_config.UserId) || string.IsNullOrWhiteSpace(_config.ApiKey))
            {
                return (false, "Zotero User ID and API Key are required in Settings to sync directly to Zotero.");
            }

            try
            {
                var libraryPrefix = _config.LibraryType.Equals("group", StringComparison.OrdinalIgnoreCase)
                    ? $"groups/{_config.UserId}"
                    : $"users/{_config.UserId}";

                var url = $"https://api.zotero.org/{libraryPrefix}/items";

                var payload = new[]
                {
                    new
                    {
                        itemType = "journalArticle",
                        title = paper.Title,
                        creators = new[]
                        {
                            new
                            {
                                creatorType = "author",
                                name = string.IsNullOrWhiteSpace(paper.Author) ? "Unknown Author" : paper.Author
                            }
                        },
                        date = paper.Year,
                        abstractNote = paper.Abstract ?? string.Empty,
                        publicationTitle = paper.Publication ?? string.Empty,
                        DOI = paper.Doi ?? string.Empty
                    }
                };

                var json = JsonSerializer.Serialize(payload);
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("Zotero-API-Key", _config.ApiKey);
                request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    return (true, $"Successfully added '{paper.Title}' to your Zotero cloud library!");
                }
                else
                {
                    var err = await response.Content.ReadAsStringAsync();
                    return (false, $"Zotero Web API returned {(int)response.StatusCode}: {err}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to post item to Zotero Web API");
                return (false, $"Error adding to Zotero: {ex.Message}");
            }
        }
    }
}
