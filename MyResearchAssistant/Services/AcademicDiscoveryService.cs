using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class AcademicDiscoveryService : IAcademicDiscoveryService
    {
        private readonly HttpClient _httpClient;
        private readonly ICustomPaperService _customPaperService;
        private readonly ILanceDbService _lanceDb;
        private readonly IEmbeddingService _embeddingService;
        private readonly ILogger<AcademicDiscoveryService> _logger;
        private readonly string _downloadFolder;

        public AcademicDiscoveryService(
            HttpClient httpClient,
            ICustomPaperService customPaperService,
            ILanceDbService lanceDb,
            IEmbeddingService embeddingService,
            ILogger<AcademicDiscoveryService> logger)
        {
            _httpClient = httpClient;
            _customPaperService = customPaperService;
            _lanceDb = lanceDb;
            _embeddingService = embeddingService;
            _logger = logger;

            _httpClient.Timeout = TimeSpan.FromSeconds(20);
            if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
            {
                _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MyResearchAssistant/1.3 (mailto:researcher@assistant.app)");
            }

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _downloadFolder = Path.Combine(appData, "MyResearchAssistant", "Downloads");
            Directory.CreateDirectory(_downloadFolder);
        }

        public async Task<List<DiscoverySearchResult>> SearchAsync(string query, DiscoverySearchOptions? options = null, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(query)) return new List<DiscoverySearchResult>();

            options ??= new DiscoverySearchOptions();
            var cleanQuery = query.Trim();
            var searchTasks = new List<Task<List<DiscoverySearchResult>>>();

            var source = options.SourceFilter?.Trim().ToLowerInvariant() ?? "all";

            if (source == "all" || source.Contains("semantic"))
            {
                searchTasks.Add(SearchSemanticScholarAsync(cleanQuery, options.Limit, ct));
            }

            if (source == "all" || source.Contains("arxiv"))
            {
                searchTasks.Add(SearchArXivAsync(cleanQuery, options.Limit, ct));
            }

            if (source == "all" || source.Contains("crossref"))
            {
                searchTasks.Add(SearchCrossRefAsync(cleanQuery, options.Limit, ct));
            }

            if (source == "all" || source.Contains("openalex"))
            {
                searchTasks.Add(SearchOpenAlexAsync(cleanQuery, options.Limit, ct));
            }

            if (source == "all" || source.Contains("pubmed") || source.Contains("europepmc"))
            {
                searchTasks.Add(SearchEuropePmcAsync(cleanQuery, options.Limit, ct));
            }

            var rawResults = await Task.WhenAll(searchTasks);
            var merged = new List<DiscoverySearchResult>();

            foreach (var batch in rawResults)
            {
                if (batch != null) merged.AddRange(batch);
            }

            // Deduplicate across sources based on DOI and normalized Title
            var deduplicated = DeduplicateResults(merged);

            // Apply Filters (Year & Open Access)
            var filtered = deduplicated.AsEnumerable();

            if (options.FromYear.HasValue && options.FromYear.Value > 0)
            {
                filtered = filtered.Where(p => p.Year >= options.FromYear.Value);
            }

            if (options.ToYear.HasValue && options.ToYear.Value > 0)
            {
                filtered = filtered.Where(p => p.Year <= options.ToYear.Value);
            }

            if (options.OpenAccessOnly)
            {
                filtered = filtered.Where(p => p.IsOpenAccess || p.HasPdfUrl);
            }

            // Sort Results
            var sortBy = options.SortBy?.ToLowerInvariant() ?? "relevance";
            List<DiscoverySearchResult> finalResults = sortBy switch
            {
                "citations" => filtered.OrderByDescending(p => p.CitationCount).ThenByDescending(p => p.Year).ToList(),
                "newest" => filtered.OrderByDescending(p => p.Year).ThenByDescending(p => p.CitationCount).ToList(),
                "oldest" => filtered.OrderBy(p => p.Year > 0 ? p.Year : 9999).ToList(),
                _ => filtered.OrderByDescending(p => p.CitationCount > 50 ? 2 : (p.HasPdfUrl ? 1 : 0)).ThenByDescending(p => p.Year).ToList()
            };

            return finalResults;
        }

        #region Source 1: Semantic Scholar Graph API

        private async Task<List<DiscoverySearchResult>> SearchSemanticScholarAsync(string query, int limit, CancellationToken ct)
        {
            var results = new List<DiscoverySearchResult>();
            try
            {
                var fields = "paperId,title,authors,year,abstract,venue,citationCount,influentialCitationCount,openAccessPdf,externalIds,fieldsOfStudy,publicationTypes";
                var url = $"https://api.semanticscholar.org/graph/v1/paper/search?query={Uri.EscapeDataString(query)}&limit={Math.Clamp(limit, 5, 50)}&fields={fields}";

                var response = await _httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) return results;

                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in dataArr.EnumerateArray())
                    {
                        var title = item.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                        if (string.IsNullOrWhiteSpace(title)) continue;

                        var res = new DiscoverySearchResult
                        {
                            Id = item.TryGetProperty("paperId", out var pid) ? pid.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N"),
                            Title = title.Trim(),
                            Year = item.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : 0,
                            Venue = item.TryGetProperty("venue", out var v) ? v.GetString() ?? string.Empty : string.Empty,
                            Abstract = item.TryGetProperty("abstract", out var a) ? a.GetString() ?? string.Empty : string.Empty,
                            CitationCount = item.TryGetProperty("citationCount", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0,
                            InfluentialCitationCount = item.TryGetProperty("influentialCitationCount", out var ic) && ic.ValueKind == JsonValueKind.Number ? ic.GetInt32() : 0,
                            Source = "Semantic Scholar"
                        };

                        if (item.TryGetProperty("authors", out var authArr) && authArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var auth in authArr.EnumerateArray())
                            {
                                if (auth.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
                                {
                                    res.Authors.Add(n.GetString()!.Trim());
                                }
                            }
                        }

                        if (item.TryGetProperty("externalIds", out var extIds))
                        {
                            if (extIds.TryGetProperty("DOI", out var doiElem)) res.Doi = doiElem.GetString() ?? string.Empty;
                            if (extIds.TryGetProperty("ArXiv", out var arxivElem))
                            {
                                var axId = arxivElem.GetString();
                                if (!string.IsNullOrWhiteSpace(axId))
                                {
                                    res.Url = $"https://arxiv.org/abs/{axId}";
                                    if (string.IsNullOrWhiteSpace(res.PdfUrl)) res.PdfUrl = $"https://arxiv.org/pdf/{axId}.pdf";
                                }
                            }
                        }

                        if (item.TryGetProperty("openAccessPdf", out var oap) && oap.ValueKind == JsonValueKind.Object)
                        {
                            if (oap.TryGetProperty("url", out var pdfUrl))
                            {
                                res.PdfUrl = pdfUrl.GetString() ?? string.Empty;
                                res.IsOpenAccess = true;
                            }
                        }

                        if (item.TryGetProperty("fieldsOfStudy", out var fosArr) && fosArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var f in fosArr.EnumerateArray())
                            {
                                var fStr = f.GetString();
                                if (!string.IsNullOrWhiteSpace(fStr)) res.FieldsOfStudy.Add(fStr);
                            }
                        }

                        if (item.TryGetProperty("publicationTypes", out var ptArr) && ptArr.ValueKind == JsonValueKind.Array && ptArr.GetArrayLength() > 0)
                        {
                            res.ResourceType = ptArr[0].GetString() ?? "Journal Article";
                        }

                        if (string.IsNullOrWhiteSpace(res.Url))
                        {
                            res.Url = $"https://www.semanticscholar.org/paper/{res.Id}";
                        }

                        results.Add(res);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Semantic Scholar search error for {Query}", query);
            }

            return results;
        }

        #endregion

        #region Source 2: arXiv API

        private async Task<List<DiscoverySearchResult>> SearchArXivAsync(string query, int limit, CancellationToken ct)
        {
            var results = new List<DiscoverySearchResult>();
            try
            {
                var url = $"https://export.arxiv.org/api/query?search_query=all:{Uri.EscapeDataString(query)}&start=0&max_results={Math.Clamp(limit, 5, 40)}&sortBy=relevance";
                var response = await _httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) return results;

                var xml = await response.Content.ReadAsStringAsync(ct);
                var xdoc = XDocument.Parse(xml);
                XNamespace atom = "http://www.w3.org/2005/Atom";
                XNamespace arxivNs = "http://arxiv.org/schemas/atom";

                foreach (var entry in xdoc.Descendants(atom + "entry"))
                {
                    var title = entry.Element(atom + "title")?.Value?.Replace("\n", " ").Replace("\r", " ").Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(title)) continue;

                    var summary = entry.Element(atom + "summary")?.Value?.Replace("\n", " ").Replace("\r", " ").Trim() ?? string.Empty;
                    var idUrl = entry.Element(atom + "id")?.Value ?? string.Empty;
                    var published = entry.Element(atom + "published")?.Value ?? string.Empty;
                    int year = DateTime.TryParse(published, out var dt) ? dt.Year : DateTime.Now.Year;

                    var rawArxivId = idUrl.Contains("/abs/") ? idUrl.Split("/abs/").Last().Trim() : idUrl;
                    var pdfUrl = $"https://arxiv.org/pdf/{rawArxivId}.pdf";

                    var authors = entry.Descendants(atom + "author")
                        .Select(a => a.Element(atom + "name")?.Value?.Trim())
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Select(n => n!)
                        .ToList();

                    var categoryElem = entry.Element(arxivNs + "primary_category");
                    var category = categoryElem?.Attribute("term")?.Value ?? "Computer Science / Physics";

                    var doiElem = entry.Element(arxivNs + "doi");
                    var doi = doiElem?.Value ?? (idUrl.Contains("arxiv.org/abs/") ? $"10.48550/arXiv.{rawArxivId}" : string.Empty);

                    var res = new DiscoverySearchResult
                    {
                        Id = rawArxivId,
                        Title = title,
                        Authors = authors,
                        Year = year,
                        Venue = $"arXiv preprint ({category})",
                        Abstract = summary,
                        Url = idUrl,
                        PdfUrl = pdfUrl,
                        Doi = doi,
                        Source = "arXiv",
                        ResourceType = "Preprint",
                        IsOpenAccess = true
                    };
                    res.FieldsOfStudy.Add(category);

                    results.Add(res);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "arXiv search error for {Query}", query);
            }

            return results;
        }

        #endregion

        #region Source 3: CrossRef Works API

        private async Task<List<DiscoverySearchResult>> SearchCrossRefAsync(string query, int limit, CancellationToken ct)
        {
            var results = new List<DiscoverySearchResult>();
            try
            {
                var url = $"https://api.crossref.org/works?query={Uri.EscapeDataString(query)}&rows={Math.Clamp(limit, 5, 30)}";
                var response = await _httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) return results;

                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("items", out var items) &&
                    items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in items.EnumerateArray())
                    {
                        var title = string.Empty;
                        if (item.TryGetProperty("title", out var tArr) && tArr.ValueKind == JsonValueKind.Array && tArr.GetArrayLength() > 0)
                        {
                            title = tArr[0].GetString() ?? string.Empty;
                        }

                        if (string.IsNullOrWhiteSpace(title)) continue;

                        var authors = new List<string>();
                        if (item.TryGetProperty("author", out var authArr) && authArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var auth in authArr.EnumerateArray())
                            {
                                var given = auth.TryGetProperty("given", out var g) ? g.GetString() : "";
                                var family = auth.TryGetProperty("family", out var f) ? f.GetString() : "";
                                var name = $"{given} {family}".Trim();
                                if (!string.IsNullOrWhiteSpace(name)) authors.Add(name);
                            }
                        }

                        int year = 0;
                        if (item.TryGetProperty("published", out var pub) &&
                            pub.TryGetProperty("date-parts", out var dp) &&
                            dp.ValueKind == JsonValueKind.Array &&
                            dp.GetArrayLength() > 0 &&
                            dp[0].ValueKind == JsonValueKind.Array &&
                            dp[0].GetArrayLength() > 0)
                        {
                            year = dp[0][0].GetInt32();
                        }

                        var venue = string.Empty;
                        if (item.TryGetProperty("container-title", out var ctArr) && ctArr.ValueKind == JsonValueKind.Array && ctArr.GetArrayLength() > 0)
                        {
                            venue = ctArr[0].GetString() ?? string.Empty;
                        }

                        var publisher = item.TryGetProperty("publisher", out var p) ? p.GetString() ?? string.Empty : string.Empty;
                        var doi = item.TryGetProperty("DOI", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                        var citations = item.TryGetProperty("is-referenced-by-count", out var rc) && rc.ValueKind == JsonValueKind.Number ? rc.GetInt32() : 0;
                        var type = item.TryGetProperty("type", out var typ) ? typ.GetString() ?? "journal-article" : "journal-article";
                        var landingUrl = item.TryGetProperty("URL", out var u) ? u.GetString() ?? string.Empty : (string.IsNullOrWhiteSpace(doi) ? "" : $"https://doi.org/{doi}");

                        var abstractText = string.Empty;
                        if (item.TryGetProperty("abstract", out var ab))
                        {
                            var rawAb = ab.GetString() ?? string.Empty;
                            abstractText = Regex.Replace(rawAb, "<.*?>", string.Empty).Trim();
                        }

                        var res = new DiscoverySearchResult
                        {
                            Id = !string.IsNullOrWhiteSpace(doi) ? doi : Guid.NewGuid().ToString("N"),
                            Title = title.Trim(),
                            Authors = authors,
                            Year = year,
                            Venue = venue,
                            Publisher = publisher,
                            Doi = doi,
                            Url = landingUrl,
                            Abstract = abstractText,
                            CitationCount = citations,
                            Source = "CrossRef",
                            ResourceType = FormatCrossRefType(type)
                        };

                        // Check for direct link to full text PDF if provided in CrossRef resource links
                        if (item.TryGetProperty("link", out var links) && links.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var link in links.EnumerateArray())
                            {
                                if (link.TryGetProperty("content-type", out var ctType) && ctType.GetString()?.Contains("pdf") == true &&
                                    link.TryGetProperty("URL", out var linkUrl))
                                {
                                    res.PdfUrl = linkUrl.GetString() ?? string.Empty;
                                    res.IsOpenAccess = true;
                                    break;
                                }
                            }
                        }

                        results.Add(res);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CrossRef search error for {Query}", query);
            }

            return results;
        }

        private static string FormatCrossRefType(string rawType)
        {
            return rawType switch
            {
                "proceedings-article" => "Conference Paper",
                "book-chapter" => "Book Chapter",
                "book" => "Book",
                "dataset" => "Dataset",
                "report" => "Report / Statistics",
                "posted-content" => "Preprint",
                _ => "Journal Article"
            };
        }

        #endregion

        #region Source 4: OpenAlex Scholarly & Statistics API

        private async Task<List<DiscoverySearchResult>> SearchOpenAlexAsync(string query, int limit, CancellationToken ct)
        {
            var results = new List<DiscoverySearchResult>();
            try
            {
                var url = $"https://api.openalex.org/works?search={Uri.EscapeDataString(query)}&per_page={Math.Clamp(limit, 5, 30)}&mailto=researcher@assistant.app";
                var response = await _httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) return results;

                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("results", out var resArr) && resArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in resArr.EnumerateArray())
                    {
                        var title = item.TryGetProperty("display_name", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                        if (string.IsNullOrWhiteSpace(title)) continue;

                        var id = item.TryGetProperty("id", out var i) ? i.GetString() ?? string.Empty : string.Empty;
                        var year = item.TryGetProperty("publication_year", out var py) && py.ValueKind == JsonValueKind.Number ? py.GetInt32() : 0;
                        var doi = item.TryGetProperty("doi", out var d) ? d.GetString()?.Replace("https://doi.org/", "") ?? string.Empty : string.Empty;
                        var citedBy = item.TryGetProperty("cited_by_count", out var cbc) && cbc.ValueKind == JsonValueKind.Number ? cbc.GetInt32() : 0;
                        var type = item.TryGetProperty("type", out var ty) ? ty.GetString() ?? "article" : "article";

                        var authors = new List<string>();
                        if (item.TryGetProperty("authorships", out var authorships) && authorships.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var auth in authorships.EnumerateArray())
                            {
                                if (auth.TryGetProperty("author", out var authorObj) &&
                                    authorObj.TryGetProperty("display_name", out var dn) &&
                                    !string.IsNullOrWhiteSpace(dn.GetString()))
                                {
                                    authors.Add(dn.GetString()!.Trim());
                                }
                            }
                        }

                        var venue = string.Empty;
                        var pdfUrl = string.Empty;
                        var landingUrl = string.Empty;

                        if (item.TryGetProperty("primary_location", out var primLoc) && primLoc.ValueKind == JsonValueKind.Object)
                        {
                            if (primLoc.TryGetProperty("source", out var srcObj) && srcObj.ValueKind == JsonValueKind.Object &&
                                srcObj.TryGetProperty("display_name", out var sdn))
                            {
                                venue = sdn.GetString() ?? string.Empty;
                            }

                            if (primLoc.TryGetProperty("pdf_url", out var pu)) pdfUrl = pu.GetString() ?? string.Empty;
                            if (primLoc.TryGetProperty("landing_page_url", out var lpu)) landingUrl = lpu.GetString() ?? string.Empty;
                        }

                        var isOa = false;
                        if (item.TryGetProperty("open_access", out var oaObj) && oaObj.ValueKind == JsonValueKind.Object)
                        {
                            if (oaObj.TryGetProperty("is_oa", out var ioa)) isOa = ioa.GetBoolean();
                            if (string.IsNullOrWhiteSpace(pdfUrl) && oaObj.TryGetProperty("oa_url", out var oau))
                            {
                                var candPdf = oau.GetString() ?? string.Empty;
                                if (candPdf.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || isOa)
                                {
                                    pdfUrl = candPdf;
                                }
                            }
                        }

                        // Reconstruct Abstract from OpenAlex inverted index if available
                        var abstractText = string.Empty;
                        if (item.TryGetProperty("abstract_inverted_index", out var aii) && aii.ValueKind == JsonValueKind.Object)
                        {
                            abstractText = ReconstructInvertedAbstract(aii);
                        }

                        var concepts = new List<string>();
                        if (item.TryGetProperty("concepts", out var conceptArr) && conceptArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var c in conceptArr.EnumerateArray())
                            {
                                if (c.TryGetProperty("display_name", out var cdn) && !string.IsNullOrWhiteSpace(cdn.GetString()))
                                {
                                    concepts.Add(cdn.GetString()!);
                                }
                            }
                        }

                        var res = new DiscoverySearchResult
                        {
                            Id = id,
                            Title = title.Trim(),
                            Authors = authors,
                            Year = year,
                            Venue = venue,
                            Doi = doi,
                            Url = !string.IsNullOrWhiteSpace(landingUrl) ? landingUrl : (!string.IsNullOrWhiteSpace(doi) ? $"https://doi.org/{doi}" : id),
                            PdfUrl = pdfUrl,
                            Abstract = abstractText,
                            CitationCount = citedBy,
                            Source = "OpenAlex",
                            ResourceType = type == "dataset" ? "Dataset / Statistics" : (type == "book" ? "Book" : "Journal Article"),
                            IsOpenAccess = isOa,
                            FieldsOfStudy = concepts
                        };

                        results.Add(res);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpenAlex search error for {Query}", query);
            }

            return results;
        }

        private static string ReconstructInvertedAbstract(JsonElement aii)
        {
            try
            {
                var wordPositions = new SortedDictionary<int, string>();
                foreach (var prop in aii.EnumerateObject())
                {
                    var word = prop.Name;
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var pos in prop.Value.EnumerateArray())
                        {
                            if (pos.TryGetInt32(out int p))
                            {
                                wordPositions[p] = word;
                            }
                        }
                    }
                }

                return string.Join(" ", wordPositions.Values);
            }
            catch
            {
                return string.Empty;
            }
        }

        #endregion

        #region Source 5: Europe PMC / PubMed API

        private async Task<List<DiscoverySearchResult>> SearchEuropePmcAsync(string query, int limit, CancellationToken ct)
        {
            var results = new List<DiscoverySearchResult>();
            try
            {
                var url = $"https://www.ebi.ac.uk/europepmc/webservices/rest/search?query={Uri.EscapeDataString(query)}&format=json&pageSize={Math.Clamp(limit, 5, 25)}&resultType=core";
                var response = await _httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) return results;

                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("resultList", out var rList) &&
                    rList.TryGetProperty("result", out var rArr) &&
                    rArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in rArr.EnumerateArray())
                    {
                        var title = item.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                        if (string.IsNullOrWhiteSpace(title)) continue;
                        title = Regex.Replace(title, "<.*?>", string.Empty).Trim();

                        var id = item.TryGetProperty("id", out var i) ? i.GetString() ?? string.Empty : string.Empty;
                        var yearStr = item.TryGetProperty("pubYear", out var py) ? py.GetString() ?? "0" : "0";
                        int.TryParse(yearStr, out int year);

                        var authorString = item.TryGetProperty("authorString", out var aStr) ? aStr.GetString() ?? string.Empty : string.Empty;
                        var authors = authorString.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(a => a.Trim())
                            .Where(a => !string.IsNullOrWhiteSpace(a))
                            .ToList();

                        var journal = string.Empty;
                        if (item.TryGetProperty("journalInfo", out var jInfo) &&
                            jInfo.TryGetProperty("journal", out var jObj) &&
                            jObj.TryGetProperty("title", out var jt))
                        {
                            journal = jt.GetString() ?? string.Empty;
                        }

                        var doi = item.TryGetProperty("doi", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                        var citations = item.TryGetProperty("citedByCount", out var cbc) && cbc.ValueKind == JsonValueKind.Number ? cbc.GetInt32() : 0;
                        var abstractText = item.TryGetProperty("abstractText", out var ab) ? Regex.Replace(ab.GetString() ?? string.Empty, "<.*?>", string.Empty).Trim() : string.Empty;
                        var isOpenAccess = item.TryGetProperty("isOpenAccess", out var ioa) && ioa.GetString()?.Equals("Y", StringComparison.OrdinalIgnoreCase) == true;
                        var pmcid = item.TryGetProperty("pmcid", out var pmc) ? pmc.GetString() ?? string.Empty : string.Empty;

                        var pdfUrl = string.Empty;
                        if (!string.IsNullOrWhiteSpace(pmcid))
                        {
                            pdfUrl = $"https://europepmc.org/backend/ptpmcrender.fcgi?accid={pmcid}&blobtype=pdf";
                            isOpenAccess = true;
                        }

                        var landingUrl = !string.IsNullOrWhiteSpace(doi) ? $"https://doi.org/{doi}" : (!string.IsNullOrWhiteSpace(id) ? $"https://europepmc.org/article/MED/{id}" : string.Empty);

                        var res = new DiscoverySearchResult
                        {
                            Id = !string.IsNullOrWhiteSpace(pmcid) ? pmcid : id,
                            Title = title,
                            Authors = authors,
                            Year = year,
                            Venue = journal,
                            Doi = doi,
                            Url = landingUrl,
                            PdfUrl = pdfUrl,
                            Abstract = abstractText,
                            CitationCount = citations,
                            Source = "PubMed / Europe PMC",
                            ResourceType = "Journal Article",
                            IsOpenAccess = isOpenAccess
                        };

                        results.Add(res);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Europe PMC search error for {Query}", query);
            }

            return results;
        }

        #endregion

        #region Deduplication & Merging

        private static List<DiscoverySearchResult> DeduplicateResults(List<DiscoverySearchResult> list)
        {
            var result = new List<DiscoverySearchResult>();
            var seenDoi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in list)
            {
                var normTitle = NormalizeTitle(item.Title);

                // If we've seen this exact DOI or highly matched Title, merge if possible
                if (!string.IsNullOrWhiteSpace(item.Doi) && seenDoi.Contains(item.Doi))
                {
                    var existing = result.FirstOrDefault(x => string.Equals(x.Doi, item.Doi, StringComparison.OrdinalIgnoreCase));
                    if (existing != null) MergeItemMetadata(existing, item);
                    continue;
                }

                if (seenTitles.Contains(normTitle))
                {
                    var existing = result.FirstOrDefault(x => NormalizeTitle(x.Title) == normTitle);
                    if (existing != null) MergeItemMetadata(existing, item);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(item.Doi)) seenDoi.Add(item.Doi);
                if (!string.IsNullOrWhiteSpace(normTitle)) seenTitles.Add(normTitle);

                result.Add(item);
            }

            return result;
        }

        private static void MergeItemMetadata(DiscoverySearchResult target, DiscoverySearchResult source)
        {
            if (string.IsNullOrWhiteSpace(target.Abstract) && !string.IsNullOrWhiteSpace(source.Abstract))
                target.Abstract = source.Abstract;

            if (string.IsNullOrWhiteSpace(target.PdfUrl) && !string.IsNullOrWhiteSpace(source.PdfUrl))
            {
                target.PdfUrl = source.PdfUrl;
                target.IsOpenAccess = true;
            }

            if (string.IsNullOrWhiteSpace(target.Doi) && !string.IsNullOrWhiteSpace(source.Doi))
                target.Doi = source.Doi;

            if (target.CitationCount == 0 && source.CitationCount > 0)
                target.CitationCount = source.CitationCount;

            if (string.IsNullOrWhiteSpace(target.Venue) && !string.IsNullOrWhiteSpace(source.Venue))
                target.Venue = source.Venue;

            if (target.Authors.Count == 0 && source.Authors.Count > 0)
                target.Authors = source.Authors;

            if (target.Year == 0 && source.Year > 0)
                target.Year = source.Year;
        }

        private static string NormalizeTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var clean = Regex.Replace(raw.ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
            return clean.Length > 30 ? clean.Substring(0, 30) : clean;
        }

        #endregion

        #region PDF Downloader & Library Ingestion

        public async Task<string?> DownloadPdfAsync(DiscoverySearchResult item, IProgress<double>? progress = null, CancellationToken ct = default)
        {
            if (item == null) return null;

            var targetUrl = !string.IsNullOrWhiteSpace(item.PdfUrl) ? item.PdfUrl : item.Url;
            if (string.IsNullOrWhiteSpace(targetUrl))
            {
                item.DownloadState = SearchResultDownloadState.Failed;
                item.DownloadProgressText = "No direct PDF URL available";
                return null;
            }

            item.DownloadState = SearchResultDownloadState.Downloading;
            item.DownloadProgress = 0;
            item.DownloadProgressText = "Connecting...";

            try
            {
                var safeTitle = string.Join("_", item.Title.Split(Path.GetInvalidFileNameChars())).Trim();
                if (safeTitle.Length > 50) safeTitle = safeTitle.Substring(0, 50);
                var fileName = $"{safeTitle}_{item.GenerateCiteKey()}.pdf";
                var destinationPath = Path.Combine(_downloadFolder, fileName);

                // If already downloaded and exists, reuse it
                if (File.Exists(destinationPath) && new FileInfo(destinationPath).Length > 1024)
                {
                    item.DownloadState = SearchResultDownloadState.Downloaded;
                    item.DownloadProgress = 100;
                    item.LocalDownloadedPath = destinationPath;
                    item.DownloadProgressText = "Downloaded";
                    return destinationPath;
                }

                using var response = await _httpClient.GetAsync(targetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? -1L;
                using var contentStream = await response.Content.ReadAsStreamAsync(ct);
                using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

                var buffer = new byte[16384];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                    totalRead += bytesRead;

                    if (totalBytes > 0)
                    {
                        var pct = (double)totalRead / totalBytes * 100.0;
                        item.DownloadProgress = pct;
                        item.DownloadProgressText = $"{pct:F0}% ({totalRead / 1024 / 1024.0:F1}MB)";
                        progress?.Report(pct);
                    }
                    else
                    {
                        item.DownloadProgressText = $"{totalRead / 1024 / 1024.0:F1}MB";
                    }
                }

                await fileStream.FlushAsync(ct);

                item.DownloadState = SearchResultDownloadState.Downloaded;
                item.DownloadProgress = 100;
                item.LocalDownloadedPath = destinationPath;
                item.DownloadProgressText = "Downloaded";
                return destinationPath;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed downloading PDF from {Url}", targetUrl);
                item.DownloadState = SearchResultDownloadState.Failed;
                item.DownloadProgressText = "Download failed";
                return null;
            }
        }

        public async Task<PaperModel> ImportSearchResultToLibraryAsync(DiscoverySearchResult item, IProgress<ImportProgressReport>? progress = null)
        {
            item.ImportState = SearchResultImportState.Importing;

            try
            {
                // If PDF is not yet downloaded, attempt downloading it first
                if (string.IsNullOrWhiteSpace(item.LocalDownloadedPath) || !File.Exists(item.LocalDownloadedPath))
                {
                    if (item.HasPdfUrl)
                    {
                        progress?.Report(new ImportProgressReport
                        {
                            Phase = "Downloading Full-Text PDF",
                            CurrentStep = 1,
                            TotalSteps = 4,
                            Percentage = 15,
                            DetailMessage = "Downloading Open Access PDF from source..."
                        });

                        var downloadedPath = await DownloadPdfAsync(item);
                        if (!string.IsNullOrWhiteSpace(downloadedPath))
                        {
                            item.LocalDownloadedPath = downloadedPath;
                        }
                    }
                }

                PaperModel importedPaper;

                // Case 1: We have a downloaded PDF file
                if (!string.IsNullOrWhiteSpace(item.LocalDownloadedPath) && File.Exists(item.LocalDownloadedPath))
                {
                    importedPaper = await _customPaperService.ImportDocumentAsync(
                        item.LocalDownloadedPath,
                        title: item.Title,
                        author: item.AuthorsFormatted,
                        category: !string.IsNullOrWhiteSpace(item.Venue) ? item.Venue : item.Source,
                        progress: progress
                    );

                    importedPaper.Doi = item.Doi;
                    importedPaper.Abstract = item.Abstract;
                    importedPaper.Url = item.Url;
                    importedPaper.Year = item.Year > 0 ? item.Year.ToString() : DateTime.Now.Year.ToString();
                    importedPaper.Publication = item.Venue;
                    importedPaper.BibTex = item.BibTex;

                    await _customPaperService.SaveCustomPaperAsync(importedPaper);
                }
                // Case 2: No PDF available - import rich metadata & abstract into Library and LanceDB
                else
                {
                    var paperId = "paper_" + Guid.NewGuid().ToString("N");
                    importedPaper = new PaperModel
                    {
                        ItemId = paperId,
                        Title = item.Title,
                        Author = item.AuthorsFormatted,
                        Year = item.Year > 0 ? item.Year.ToString() : DateTime.Now.Year.ToString(),
                        Category = !string.IsNullOrWhiteSpace(item.Venue) ? item.Venue : item.Source,
                        Abstract = item.Abstract,
                        Publication = item.Venue,
                        Doi = item.Doi,
                        Url = item.Url,
                        BibTex = item.BibTex,
                        IsCustom = true
                    };

                    await _customPaperService.SaveCustomPaperAsync(importedPaper);

                    // Index abstract into LanceDB vector store
                    if (!string.IsNullOrWhiteSpace(item.Abstract))
                    {
                        var textToEmbed = $"[Title: {item.Title}] [Authors: {item.AuthorsFormatted}] [Year: {item.Year}] [Venue: {item.Venue}]\n{item.Abstract}";
                        var embedding = await _embeddingService.GenerateEmbeddingAsync(textToEmbed);

                        var chunk = new TextChunk
                        {
                            DocumentId = paperId,
                            ChunkIndex = 0,
                            Text = textToEmbed,
                            Embedding = embedding
                        };

                        await _lanceDb.InitializeAsync();
                        await _lanceDb.InsertChunksAsync(new List<TextChunk> { chunk });
                    }
                }

                item.ImportState = SearchResultImportState.Imported;
                return importedPaper;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to import search result to library for {Title}", item.Title);
                item.ImportState = SearchResultImportState.Failed;
                throw;
            }
        }

        #endregion

        #region Exporting (BibTeX & RIS for Zotero)

        public async Task<bool> ExportToBibTexFileAsync(IEnumerable<DiscoverySearchResult> items, string filePath)
        {
            try
            {
                var bibEntries = items.Select(i => i.BibTex);
                var content = string.Join("\n\n", bibEntries);
                await File.WriteAllTextAsync(filePath, content);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to export BibTeX file to {FilePath}", filePath);
                return false;
            }
        }

        public async Task<bool> ExportToRisFileAsync(IEnumerable<DiscoverySearchResult> items, string filePath)
        {
            try
            {
                var risEntries = items.Select(i => i.RisFormat);
                var content = string.Join("\n\n", risEntries);
                await File.WriteAllTextAsync(filePath, content);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to export RIS file to {FilePath}", filePath);
                return false;
            }
        }

        #endregion
    }
}
