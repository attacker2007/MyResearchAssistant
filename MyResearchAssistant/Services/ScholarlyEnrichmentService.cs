using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IScholarlyEnrichmentService
    {
        Task<ScholarlyMetadataResult?> EnrichPaperMetadataAsync(PaperModel paper);
        Task<ScholarlyMetadataResult?> LookupByTitleAsync(string title);
        Task<ScholarlyMetadataResult?> LookupByDoiAsync(string doi);
    }

    public class ScholarlyMetadataResult
    {
        public string Title { get; set; } = string.Empty;
        public List<string> Authors { get; set; } = new();
        public int Year { get; set; }
        public string Venue { get; set; } = string.Empty;
        public string Doi { get; set; } = string.Empty;
        public string Abstract { get; set; } = string.Empty;
        public int CitationCount { get; set; }
        public string BibTex { get; set; } = string.Empty;
        public string OpenAccessPdfUrl { get; set; } = string.Empty;
        public string SourceApi { get; set; } = string.Empty;
    }

    public class ScholarlyEnrichmentService : IScholarlyEnrichmentService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<ScholarlyEnrichmentService> _logger;

        public ScholarlyEnrichmentService(HttpClient httpClient, ILogger<ScholarlyEnrichmentService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
            _httpClient.Timeout = TimeSpan.FromSeconds(15);
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MyResearchAssistant/1.3 (mailto:researcher@example.com)");
        }

        public async Task<ScholarlyMetadataResult?> EnrichPaperMetadataAsync(PaperModel paper)
        {
            if (paper == null) return null;

            // 1. Try DOI lookup if available
            if (!string.IsNullOrWhiteSpace(paper.Doi))
            {
                var doiResult = await LookupByDoiAsync(paper.Doi);
                if (doiResult != null) return doiResult;
            }

            // 2. Try Title lookup
            if (!string.IsNullOrWhiteSpace(paper.Title))
            {
                return await LookupByTitleAsync(paper.Title);
            }

            return null;
        }

        public async Task<ScholarlyMetadataResult?> LookupByDoiAsync(string rawDoi)
        {
            if (string.IsNullOrWhiteSpace(rawDoi)) return null;

            var cleanDoi = rawDoi.Trim().Replace("https://doi.org/", string.Empty).Replace("http://doi.org/", string.Empty);
            try
            {
                // CrossRef by DOI
                var url = $"https://api.crossref.org/works/{Uri.EscapeDataString(cleanDoi)}";
                var response = await _httpClient.GetAsync(url);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("message", out var msg))
                    {
                        return ParseCrossRefMessage(msg);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CrossRef DOI lookup failed for {Doi}", cleanDoi);
            }

            return null;
        }

        public async Task<ScholarlyMetadataResult?> LookupByTitleAsync(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;

            var cleanTitle = CleanQueryTitle(title);

            // Strategy 1: Semantic Scholar Graph API
            try
            {
                var s2Url = $"https://api.semanticscholar.org/graph/v1/paper/search?query={Uri.EscapeDataString(cleanTitle)}&limit=1&fields=title,authors,year,abstract,venue,citationCount,openAccessPdf,externalIds";
                var s2Response = await _httpClient.GetAsync(s2Url);
                if (s2Response.IsSuccessStatusCode)
                {
                    var s2Json = await s2Response.Content.ReadAsStringAsync();
                    using var s2Doc = JsonDocument.Parse(s2Json);
                    if (s2Doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.GetArrayLength() > 0)
                    {
                        var item = dataArr[0];
                        var res = new ScholarlyMetadataResult
                        {
                            Title = item.TryGetProperty("title", out var t) ? t.GetString() ?? title : title,
                            Year = item.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : DateTime.Now.Year,
                            Venue = item.TryGetProperty("venue", out var v) ? v.GetString() ?? string.Empty : string.Empty,
                            Abstract = item.TryGetProperty("abstract", out var a) ? a.GetString() ?? string.Empty : string.Empty,
                            CitationCount = item.TryGetProperty("citationCount", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0,
                            SourceApi = "Semantic Scholar"
                        };

                        if (item.TryGetProperty("authors", out var authorsElem))
                        {
                            foreach (var auth in authorsElem.EnumerateArray())
                            {
                                if (auth.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
                                {
                                    res.Authors.Add(n.GetString()!);
                                }
                            }
                        }

                        if (item.TryGetProperty("externalIds", out var extIds) && extIds.TryGetProperty("DOI", out var doiElem))
                        {
                            res.Doi = doiElem.GetString() ?? string.Empty;
                        }

                        if (item.TryGetProperty("openAccessPdf", out var oap) && oap.TryGetProperty("url", out var pdfUrl))
                        {
                            res.OpenAccessPdfUrl = pdfUrl.GetString() ?? string.Empty;
                        }

                        res.BibTex = GenerateBibTeX(res);
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Semantic Scholar lookup failed for title: {Title}", cleanTitle);
            }

            // Strategy 2: CrossRef Works API
            try
            {
                var crossRefUrl = $"https://api.crossref.org/works?query.title={Uri.EscapeDataString(cleanTitle)}&rows=1";
                var crResponse = await _httpClient.GetAsync(crossRefUrl);
                if (crResponse.IsSuccessStatusCode)
                {
                    var crJson = await crResponse.Content.ReadAsStringAsync();
                    using var crDoc = JsonDocument.Parse(crJson);
                    if (crDoc.RootElement.TryGetProperty("message", out var msg) &&
                        msg.TryGetProperty("items", out var items) &&
                        items.GetArrayLength() > 0)
                    {
                        var res = ParseCrossRefMessage(items[0]);
                        if (res != null) return res;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CrossRef title lookup failed for title: {Title}", cleanTitle);
            }

            // Strategy 3: arXiv API Fallback
            try
            {
                var arxivUrl = $"https://export.arxiv.org/api/query?search_query=ti:{Uri.EscapeDataString(cleanTitle)}&max_results=1";
                var axResponse = await _httpClient.GetAsync(arxivUrl);
                if (axResponse.IsSuccessStatusCode)
                {
                    var xmlStr = await axResponse.Content.ReadAsStringAsync();
                    var xdoc = XDocument.Parse(xmlStr);
                    XNamespace atom = "http://www.w3.org/2005/Atom";
                    var entry = xdoc.Descendants(atom + "entry").FirstOrDefault();
                    if (entry != null)
                    {
                        var titleElem = entry.Element(atom + "title")?.Value?.Replace("\n", " ").Trim() ?? title;
                        var summaryElem = entry.Element(atom + "summary")?.Value?.Replace("\n", " ").Trim() ?? string.Empty;
                        var publishedElem = entry.Element(atom + "published")?.Value ?? string.Empty;
                        int year = DateTime.TryParse(publishedElem, out var dt) ? dt.Year : DateTime.Now.Year;

                        var authors = entry.Descendants(atom + "author")
                            .Select(a => a.Element(atom + "name")?.Value?.Trim())
                            .Where(n => !string.IsNullOrWhiteSpace(n))
                            .Select(n => n!)
                            .ToList();

                        var idVal = entry.Element(atom + "id")?.Value ?? string.Empty;

                        var res = new ScholarlyMetadataResult
                        {
                            Title = titleElem,
                            Authors = authors,
                            Year = year,
                            Venue = "arXiv Preprint",
                            Abstract = summaryElem,
                            Doi = idVal.Contains("arxiv.org/abs/") ? $"10.48550/arXiv.{idVal.Split("arxiv.org/abs/").Last()}" : string.Empty,
                            SourceApi = "arXiv"
                        };
                        res.BibTex = GenerateBibTeX(res);
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "arXiv lookup failed for title: {Title}", cleanTitle);
            }

            return null;
        }

        private ScholarlyMetadataResult? ParseCrossRefMessage(JsonElement msg)
        {
            try
            {
                var title = string.Empty;
                if (msg.TryGetProperty("title", out var titleArr) && titleArr.GetArrayLength() > 0)
                {
                    title = titleArr[0].GetString() ?? string.Empty;
                }

                var authors = new List<string>();
                if (msg.TryGetProperty("author", out var authorArr))
                {
                    foreach (var auth in authorArr.EnumerateArray())
                    {
                        var given = auth.TryGetProperty("given", out var g) ? g.GetString() : string.Empty;
                        var family = auth.TryGetProperty("family", out var f) ? f.GetString() : string.Empty;
                        var name = $"{given} {family}".Trim();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            authors.Add(name);
                        }
                    }
                }

                int year = DateTime.Now.Year;
                if (msg.TryGetProperty("published", out var pub) &&
                    pub.TryGetProperty("date-parts", out var dp) &&
                    dp.GetArrayLength() > 0 &&
                    dp[0].GetArrayLength() > 0)
                {
                    year = dp[0][0].GetInt32();
                }

                var venue = string.Empty;
                if (msg.TryGetProperty("container-title", out var cont) && cont.GetArrayLength() > 0)
                {
                    venue = cont[0].GetString() ?? string.Empty;
                }

                var doi = msg.TryGetProperty("DOI", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                var citations = msg.TryGetProperty("is-referenced-by-count", out var rc) ? rc.GetInt32() : 0;

                var abstractText = string.Empty;
                if (msg.TryGetProperty("abstract", out var ab))
                {
                    var rawAb = ab.GetString() ?? string.Empty;
                    // Strip JATS XML tags if present (<jats:p>...</jats:p>)
                    abstractText = Regex.Replace(rawAb, "<.*?>", string.Empty).Trim();
                }

                var res = new ScholarlyMetadataResult
                {
                    Title = title,
                    Authors = authors,
                    Year = year,
                    Venue = venue,
                    Doi = doi,
                    Abstract = abstractText,
                    CitationCount = citations,
                    SourceApi = "CrossRef"
                };

                res.BibTex = GenerateBibTeX(res);
                return res;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse CrossRef response message.");
                return null;
            }
        }

        private static string CleanQueryTitle(string raw)
        {
            var clean = Regex.Replace(raw, @"\.(pdf|docx|txt|html)$", string.Empty, RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"[_\-]+", " ");
            return clean.Trim();
        }

        public static string GenerateBibTeX(ScholarlyMetadataResult item)
        {
            var firstAuthorLastName = item.Authors.Count > 0
                ? item.Authors[0].Split(' ').Last().ToLowerInvariant()
                : "author";

            var cleanKey = $"{firstAuthorLastName}{item.Year}{Regex.Replace(item.Title, @"[^a-zA-Z0-9]", string.Empty).Take(8).Aggregate(string.Empty, (acc, c) => acc + c).ToLowerInvariant()}";
            var authorStr = item.Authors.Count > 0 ? string.Join(" and ", item.Authors) : "Anonymous";

            return $"@article{{{cleanKey},\n" +
                   $"  title = {{{item.Title}}},\n" +
                   $"  author = {{{authorStr}}},\n" +
                   $"  year = {{{item.Year}}},\n" +
                   $"  journal = {{{item.Venue}}},\n" +
                   (!string.IsNullOrWhiteSpace(item.Doi) ? $"  doi = {{{item.Doi}}},\n" : string.Empty) +
                   (!string.IsNullOrWhiteSpace(item.Abstract) ? $"  abstract = {{{item.Abstract.Replace("\n", " ").Replace("\"", "'")}}},\n" : string.Empty) +
                   $"}}";
        }
    }
}
