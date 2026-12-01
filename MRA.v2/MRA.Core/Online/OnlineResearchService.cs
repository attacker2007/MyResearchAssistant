using System.Text.Json;
using System.Xml.Linq;
using MRA.Core.Documents;
using MRA.Core.Models;
using MRA.Core.Storage;

namespace MRA.Core.Online;

public sealed class OnlineSearchOptions
{
    public string Source { get; set; } = "All"; // All, OpenAlex, arXiv, CrossRef
    public string SearchIn { get; set; } = "All Fields"; // All Fields, Title, Abstract, Author, DOI
    public string SortBy { get; set; } = "Relevance"; // Relevance, Citations, Newest, Oldest
    public int? FromYear { get; set; }
    public int? ToYear { get; set; }
    public bool OpenAccessOnly { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed record OnlineSearchPageResult(
    List<OnlinePaperResult> Items,
    long EstimatedTotalCount,
    int Page,
    bool HasMore,
    string? WarningMessage = null
);

public sealed class OnlineResearchService
{
    private readonly HttpClient _http;
    private readonly MraDatabase _db;

    public OnlineResearchService(HttpClient http, MraDatabase db)
    {
        _http = http;
        _db = db;
    }

    public async Task<OnlineSearchPageResult> SearchPagedAsync(
        string query,
        OnlineSearchOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new OnlineSearchOptions();
        var page = Math.Max(1, options.Page);
        var perSource = Math.Clamp(options.PageSize, 10, 50);
        var tasks = new List<Task<(List<OnlinePaperResult> Items, long Total)>>();

        if (options.Source is "All" or "OpenAlex")
            tasks.Add(SearchOpenAlexAsync(query, options, page, perSource, ct));
        if (options.Source is "All" or "arXiv")
            tasks.Add(SearchArxivAsync(query, options, page, perSource, ct));
        if (options.Source is "All" or "CrossRef")
            tasks.Add(SearchCrossRefAsync(query, options, page, perSource, ct));

        var batches = await Task.WhenAll(tasks);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<OnlinePaperResult>();
        long totalEstimate = 0;

        foreach (var (items, total) in batches)
        {
            totalEstimate += total;
            foreach (var paper in items)
            {
                if (options.FromYear.HasValue && paper.Year.HasValue && paper.Year.Value < options.FromYear.Value) continue;
                if (options.ToYear.HasValue && paper.Year.HasValue && paper.Year.Value > options.ToYear.Value) continue;
                if (options.OpenAccessOnly && string.IsNullOrWhiteSpace(paper.OpenAccessPdfUrl)) continue;

                var key = !string.IsNullOrWhiteSpace(paper.Doi) ? paper.Doi : paper.Title.Trim();
                if (seen.Add(key))
                    merged.Add(paper);
            }
        }

        merged = options.SortBy switch
        {
            "Citations" => merged.OrderByDescending(p => p.CitationCount).ToList(),
            "Newest" => merged.OrderByDescending(p => p.Year ?? 0).ThenByDescending(p => p.CitationCount).ToList(),
            "Oldest" => merged.OrderBy(p => p.Year ?? int.MaxValue).ToList(),
            _ => merged
        };

        var hasMore = totalEstimate > (long)page * perSource || merged.Count >= perSource;
        return new OnlineSearchPageResult(merged, Math.Max(totalEstimate, merged.Count), page, hasMore);
    }

    public async Task<List<OnlinePaperResult>> SearchAsync(
        string query,
        OnlineSearchOptions? options = null,
        CancellationToken ct = default)
    {
        var page = await SearchPagedAsync(query, options, ct);
        return page.Items;
    }

    /// <summary>
    /// Fetches backward references (papers cited BY this paper) with multi-provider fallback:
    /// OpenAlex (ids.openalex) -> Semantic Scholar -> CrossRef reference array.
    /// </summary>
    public async Task<List<OnlinePaperResult>> GetReferencesAsync(OnlinePaperResult paper, int limit = 25, CancellationToken ct = default)
    {
        // 1. OpenAlex (direct IDs or resolved by DOI/Title)
        var resolved = await ResolveOpenAlexWorkAsync(paper, ct);
        var refIds = (resolved?.ReferencedWorkIds.Count > 0 ? resolved.ReferencedWorkIds : paper.ReferencedWorkIds)
            .Take(limit)
            .Select(ExtractOpenAlexShortId)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();

        if (refIds.Count > 0)
        {
            var (items, _) = await QueryOpenAlexFilterAsync("ids.openalex:" + string.Join("|", refIds), limit, ct);
            if (items.Count > 0) return items;
        }

        // 2. Semantic Scholar fallback (works with DOI or title)
        var s2Refs = await FetchSemanticScholarLinksAsync(paper, "references", limit, ct);
        if (s2Refs.Count > 0) return s2Refs;

        // 3. CrossRef DOI reference list fallback (never rate-limited!)
        if (!string.IsNullOrWhiteSpace(paper.Doi))
        {
            var crRefs = await FetchCrossRefReferencesAsync(paper.Doi, limit, ct);
            if (crRefs.Count > 0) return crRefs;
        }

        return [];
    }

    /// <summary>
    /// Fetches forward citations (papers that CITE this paper) with multi-provider fallback:
    /// OpenAlex (cites:) -> Semantic Scholar citations.
    /// </summary>
    public async Task<List<OnlinePaperResult>> GetCitationsAsync(OnlinePaperResult paper, int limit = 25, CancellationToken ct = default)
    {
        // 1. OpenAlex cites:
        var resolved = await ResolveOpenAlexWorkAsync(paper, ct);
        var shortId = ExtractOpenAlexShortId(resolved?.Id ?? paper.Id);
        if (!string.IsNullOrEmpty(shortId) && shortId.StartsWith("W", StringComparison.OrdinalIgnoreCase))
        {
            var (items, _) = await QueryOpenAlexFilterAsync($"cites:{shortId}", limit, ct);
            if (items.Count > 0) return items;
        }

        // 2. Semantic Scholar citations fallback
        var s2Cites = await FetchSemanticScholarLinksAsync(paper, "citations", limit, ct);
        if (s2Cites.Count > 0) return s2Cites;

        return [];
    }

    /// <summary>
    /// Fetches related material with multi-provider fallback:
    /// OpenAlex (related_works) -> Semantic Scholar recommendations -> title-keyword search.
    /// </summary>
    public async Task<List<OnlinePaperResult>> GetRelatedPapersAsync(OnlinePaperResult paper, int limit = 20, CancellationToken ct = default)
    {
        var resolved = await ResolveOpenAlexWorkAsync(paper, ct);
        var relIds = (resolved?.RelatedWorkIds.Count > 0 ? resolved.RelatedWorkIds : paper.RelatedWorkIds)
            .Take(limit)
            .Select(ExtractOpenAlexShortId)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();

        if (relIds.Count > 0)
        {
            var (items, _) = await QueryOpenAlexFilterAsync("ids.openalex:" + string.Join("|", relIds), limit, ct);
            if (items.Count > 0) return items;
        }

        // Fallback: search CrossRef + arXiv using core keywords from title
        var keywords = string.Join(" ", paper.Title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).Take(5));
        if (!string.IsNullOrWhiteSpace(keywords))
        {
            var related = await SearchAsync(keywords, new OnlineSearchOptions { Source = "All", PageSize = limit }, ct);
            return related.Where(r => !r.Title.Equals(paper.Title, StringComparison.OrdinalIgnoreCase)).Take(limit).ToList();
        }

        return [];
    }

    public async Task<ResearchDocument> ImportToLibraryAsync(
        OnlinePaperResult paper,
        string? downloadFolder = null,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        string? localPdfPath = null;
        string fullText = paper.Abstract;

        var pdfUrl = ResolveBestPdfUrl(paper);
        if (!string.IsNullOrWhiteSpace(pdfUrl) && !string.IsNullOrWhiteSpace(downloadFolder))
        {
            try
            {
                progress?.Report((0.25, $"Downloading PDF for {paper.Title}..."));
                Directory.CreateDirectory(downloadFolder);
                var safeName = string.Concat(paper.Title.Take(60).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
                localPdfPath = Path.Combine(downloadFolder, $"{safeName}_{paper.Year ?? 0}.pdf");

                using var resp = await _http.GetAsync(pdfUrl, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                    if (bytes.Length > 1024 && bytes[0] == (byte)'%' && bytes[1] == (byte)'P')
                    {
                        await File.WriteAllBytesAsync(localPdfPath, bytes, ct);
                        progress?.Report((0.7, "Extracting PDF text..."));
                        var extracted = await DocumentTextExtractor.ExtractFileAsync(localPdfPath, downloadFolder, ct);
                        if (!string.IsNullOrWhiteSpace(extracted.FullText))
                            fullText = extracted.FullText;
                    }
                    else
                    {
                        localPdfPath = null;
                    }
                }
            }
            catch
            {
                localPdfPath = null;
            }
        }

        var doc = new ResearchDocument
        {
            Id = string.IsNullOrWhiteSpace(paper.Id) ? Guid.NewGuid().ToString("N") : $"online_{Math.Abs(paper.Id.GetHashCode()):X}",
            Title = paper.Title,
            Authors = paper.AuthorsDisplay,
            Year = paper.Year,
            SourceKind = DocumentSourceKind.OnlinePaper,
            FileType = localPdfPath is not null ? "PDF" : "WEB",
            FilePath = localPdfPath,
            FolderRoot = downloadFolder,
            Doi = paper.Doi,
            ExternalId = paper.Id,
            SourceUrl = paper.Url,
            PdfUrl = pdfUrl,
            Abstract = paper.Abstract,
            FullText = string.IsNullOrWhiteSpace(fullText) ? paper.Abstract : fullText,
            CitationCount = paper.CitationCount,
            AddedUtc = DateTime.UtcNow
        };

        await _db.UpsertDocumentAsync(doc, ct);
        progress?.Report((1.0, localPdfPath is not null ? "PDF saved & added to library." : "Metadata saved to library."));
        return doc;
    }

    public static string? ResolveBestPdfUrl(OnlinePaperResult paper)
    {
        if (!string.IsNullOrWhiteSpace(paper.OpenAccessPdfUrl))
            return paper.OpenAccessPdfUrl;
        if (!string.IsNullOrWhiteSpace(paper.Url) && paper.Url.Contains("arxiv.org/abs/", StringComparison.OrdinalIgnoreCase))
            return paper.Url.Replace("/abs/", "/pdf/", StringComparison.OrdinalIgnoreCase) + ".pdf";
        return null;
    }

    private async Task<OnlinePaperResult?> ResolveOpenAlexWorkAsync(OnlinePaperResult paper, CancellationToken ct)
    {
        try
        {
            if (paper.Id.Contains("openalex.org/W", StringComparison.OrdinalIgnoreCase) && paper.ReferencedWorkIds.Count > 0)
                return paper;

            if (!string.IsNullOrWhiteSpace(paper.Doi))
            {
                var cleanDoi = paper.Doi.Replace("https://doi.org/", "", StringComparison.OrdinalIgnoreCase).Trim();
                using var resp = await _http.GetAsync($"https://api.openalex.org/works/https://doi.org/{Uri.EscapeDataString(cleanDoi)}?mailto=research@mra.local", ct);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                    return ParseOpenAlexWork(doc.RootElement);
                }
            }

            if (!string.IsNullOrWhiteSpace(paper.Title))
            {
                var url = $"https://api.openalex.org/works?search={Uri.EscapeDataString(paper.Title)}&per-page=1&mailto=research@mra.local";
                var (hits, _) = await FetchOpenAlexListAsync(url, ct);
                return hits.FirstOrDefault();
            }
        }
        catch { }
        return null;
    }

    private async Task<List<OnlinePaperResult>> FetchSemanticScholarLinksAsync(OnlinePaperResult paper, string endpoint, int limit, CancellationToken ct)
    {
        var results = new List<OnlinePaperResult>();
        try
        {
            string? paperKey = !string.IsNullOrWhiteSpace(paper.Doi) ? $"DOI:{Uri.EscapeDataString(paper.Doi)}" : null;
            if (paperKey is null && !string.IsNullOrWhiteSpace(paper.Url) && paper.Url.Contains("arxiv.org/abs/", StringComparison.OrdinalIgnoreCase))
            {
                var arxivId = paper.Url.Split("/abs/").LastOrDefault()?.Split('v').FirstOrDefault();
                if (!string.IsNullOrEmpty(arxivId)) paperKey = $"ARXIV:{Uri.EscapeDataString(arxivId)}";
            }
            if (paperKey is null && !string.IsNullOrWhiteSpace(paper.Title))
            {
                using var findResp = await _http.GetAsync($"https://api.semanticscholar.org/graph/v1/paper/search?query={Uri.EscapeDataString(paper.Title)}&limit=1&fields=paperId", ct);
                if (findResp.IsSuccessStatusCode)
                {
                    using var findDoc = JsonDocument.Parse(await findResp.Content.ReadAsStringAsync(ct));
                    if (findDoc.RootElement.TryGetProperty("data", out var arr) && arr.GetArrayLength() > 0 &&
                        arr[0].TryGetProperty("paperId", out var pid))
                        paperKey = pid.GetString();
                }
            }
            if (string.IsNullOrWhiteSpace(paperKey)) return results;

            var url = $"https://api.semanticscholar.org/graph/v1/paper/{paperKey}/{endpoint}?fields=title,authors,year,venue,citationCount,externalIds,openAccessPdf,abstract&limit={limit}";
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return results;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("data", out var data)) return results;

            var wrapperProp = endpoint == "references" ? "citedPaper" : "citingPaper";
            foreach (var row in data.EnumerateArray())
            {
                if (!row.TryGetProperty(wrapperProp, out var p) || p.ValueKind != JsonValueKind.Object) continue;
                var title = p.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;

                var authors = new List<string>();
                if (p.TryGetProperty("authors", out var aArr) && aArr.ValueKind == JsonValueKind.Array)
                    foreach (var a in aArr.EnumerateArray())
                        if (a.TryGetProperty("name", out var n) && n.GetString() is { } nm) authors.Add(nm);

                string? doi = null;
                if (p.TryGetProperty("externalIds", out var ext) && ext.ValueKind == JsonValueKind.Object && ext.TryGetProperty("DOI", out var d))
                    doi = d.GetString();

                string? pdf = null;
                if (p.TryGetProperty("openAccessPdf", out var oa) && oa.ValueKind == JsonValueKind.Object && oa.TryGetProperty("url", out var u))
                    pdf = u.GetString();

                results.Add(new OnlinePaperResult
                {
                    Id = p.TryGetProperty("paperId", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N"),
                    Source = "Semantic Scholar",
                    Title = title,
                    Authors = authors,
                    Year = p.TryGetProperty("year", out var yr) && yr.ValueKind == JsonValueKind.Number ? yr.GetInt32() : null,
                    Venue = p.TryGetProperty("venue", out var v) ? v.GetString() ?? "" : "",
                    Abstract = p.TryGetProperty("abstract", out var ab) ? ab.GetString() ?? "" : "",
                    Doi = doi,
                    Url = string.IsNullOrWhiteSpace(doi) ? null : $"https://doi.org/{doi}",
                    OpenAccessPdfUrl = pdf,
                    CitationCount = p.TryGetProperty("citationCount", out var cc) && cc.ValueKind == JsonValueKind.Number ? cc.GetInt32() : 0
                });
            }
        }
        catch { }
        return results;
    }

    private async Task<List<OnlinePaperResult>> FetchCrossRefReferencesAsync(string doi, int limit, CancellationToken ct)
    {
        var results = new List<OnlinePaperResult>();
        try
        {
            var cleanDoi = doi.Replace("https://doi.org/", "", StringComparison.OrdinalIgnoreCase).Trim();
            using var resp = await _http.GetAsync($"https://api.crossref.org/works/{Uri.EscapeDataString(cleanDoi)}", ct);
            if (!resp.IsSuccessStatusCode) return results;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("message", out var msg) ||
                !msg.TryGetProperty("reference", out var refs) || refs.ValueKind != JsonValueKind.Array)
                return results;

            foreach (var r in refs.EnumerateArray().Take(limit))
            {
                var title = r.TryGetProperty("article-title", out var at) ? at.GetString()
                    : r.TryGetProperty("volume-title", out var vt) ? vt.GetString()
                    : r.TryGetProperty("unstructured", out var un) ? un.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;

                var author = r.TryGetProperty("author", out var a) ? a.GetString() : null;
                var rDoi = r.TryGetProperty("DOI", out var d) ? d.GetString() : null;
                int? yr = r.TryGetProperty("year", out var y) && int.TryParse(y.GetString(), out var yv) ? yv : null;

                results.Add(new OnlinePaperResult
                {
                    Id = rDoi ?? Guid.NewGuid().ToString("N"),
                    Source = "CrossRef",
                    Title = title.Trim(),
                    Authors = string.IsNullOrWhiteSpace(author) ? [] : [author],
                    Year = yr,
                    Venue = r.TryGetProperty("journal-title", out var jt) ? jt.GetString() ?? "" : "",
                    Doi = rDoi,
                    Url = string.IsNullOrWhiteSpace(rDoi) ? null : $"https://doi.org/{rDoi}"
                });
            }
        }
        catch { }
        return results;
    }

    private async Task<(List<OnlinePaperResult>, long)> SearchOpenAlexAsync(
        string query, OnlineSearchOptions options, int page, int perPage, CancellationToken ct)
    {
        var filters = new List<string>();
        if (options.FromYear.HasValue) filters.Add($"from_publication_date:{options.FromYear.Value}-01-01");
        if (options.ToYear.HasValue) filters.Add($"to_publication_date:{options.ToYear.Value}-12-31");
        if (options.OpenAccessOnly) filters.Add("is_oa:true");

        var searchParam = "";
        switch (options.SearchIn)
        {
            case "Title":
                filters.Add($"title.search:{query}");
                break;
            case "Abstract":
                filters.Add($"abstract.search:{query}");
                break;
            case "Author":
                filters.Add($"raw_author_name.search:{query}");
                break;
            case "DOI":
                filters.Add($"doi:{query.Replace("https://doi.org/", "", StringComparison.OrdinalIgnoreCase).Trim()}");
                break;
            default:
                searchParam = $"search={Uri.EscapeDataString(query)}&";
                break;
        }

        var sortParam = options.SortBy switch
        {
            "Citations" => "&sort=cited_by_count:desc",
            "Newest" => "&sort=publication_year:desc",
            "Oldest" => "&sort=publication_year:asc",
            _ => ""
        };

        var filterParam = filters.Count > 0 ? $"&filter={Uri.EscapeDataString(string.Join(",", filters))}" : "";
        var url = $"https://api.openalex.org/works?{searchParam}page={page}&per-page={perPage}{filterParam}{sortParam}&mailto=research@mra.local";
        return await FetchOpenAlexListAsync(url, ct);
    }

    private async Task<(List<OnlinePaperResult>, long)> QueryOpenAlexFilterAsync(string filter, int limit, CancellationToken ct)
    {
        var url = $"https://api.openalex.org/works?filter={Uri.EscapeDataString(filter)}&per-page={limit}&sort=cited_by_count:desc&mailto=research@mra.local";
        return await FetchOpenAlexListAsync(url, ct);
    }

    private async Task<(List<OnlinePaperResult>, long)> FetchOpenAlexListAsync(string url, CancellationToken ct)
    {
        var results = new List<OnlinePaperResult>();
        long total = 0;
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return (results, 0);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("meta", out var meta) && meta.TryGetProperty("count", out var c) && c.TryGetInt64(out var cnt))
                total = cnt;
            if (doc.RootElement.TryGetProperty("results", out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var parsed = ParseOpenAlexWork(item);
                    if (parsed is not null) results.Add(parsed);
                }
            }
        }
        catch { }
        return (results, total);
    }

    public static OnlinePaperResult? ParseOpenAlexWork(JsonElement el)
    {
        var title = el.TryGetProperty("display_name", out var t) ? t.GetString() : null;
        if (string.IsNullOrWhiteSpace(title)) return null;

        var authors = new List<string>();
        if (el.TryGetProperty("authorships", out var authorships))
        {
            foreach (var a in authorships.EnumerateArray())
            {
                if (a.TryGetProperty("author", out var au) && au.TryGetProperty("display_name", out var n) && n.GetString() is { } name)
                    authors.Add(name);
            }
        }

        string? pdfUrl = null;
        if (el.TryGetProperty("open_access", out var oa) && oa.TryGetProperty("oa_url", out var oaUrl))
            pdfUrl = oaUrl.GetString();

        var venue = "";
        if (el.TryGetProperty("primary_location", out var pl) && pl.ValueKind == JsonValueKind.Object &&
            pl.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object &&
            src.TryGetProperty("display_name", out var v))
            venue = v.GetString() ?? "";

        var refs = new List<string>();
        if (el.TryGetProperty("referenced_works", out var rw) && rw.ValueKind == JsonValueKind.Array)
            foreach (var r in rw.EnumerateArray())
                if (r.GetString() is { } s) refs.Add(s);

        var related = new List<string>();
        if (el.TryGetProperty("related_works", out var rel) && rel.ValueKind == JsonValueKind.Array)
            foreach (var r in rel.EnumerateArray())
                if (r.GetString() is { } s) related.Add(s);

        var doiRaw = el.TryGetProperty("doi", out var d) ? d.GetString() : null;
        var doi = doiRaw?.Replace("https://doi.org/", "", StringComparison.OrdinalIgnoreCase);

        return new OnlinePaperResult
        {
            Id = el.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "",
            Source = "OpenAlex",
            Title = title,
            Authors = authors,
            Year = el.TryGetProperty("publication_year", out var yr) && yr.ValueKind == JsonValueKind.Number ? yr.GetInt32() : null,
            Venue = venue,
            Abstract = ReconstructOpenAlexAbstract(el),
            Doi = doi,
            Url = doiRaw ?? (el.TryGetProperty("id", out var idUrl) ? idUrl.GetString() : null),
            OpenAccessPdfUrl = pdfUrl,
            CitationCount = el.TryGetProperty("cited_by_count", out var cc) && cc.ValueKind == JsonValueKind.Number ? cc.GetInt32() : 0,
            ReferencedWorkIds = refs,
            RelatedWorkIds = related
        };
    }

    private static string ReconstructOpenAlexAbstract(JsonElement el)
    {
        if (!el.TryGetProperty("abstract_inverted_index", out var inv) || inv.ValueKind != JsonValueKind.Object)
            return string.Empty;

        var words = new SortedDictionary<int, string>();
        foreach (var prop in inv.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Array) continue;
            foreach (var pos in prop.Value.EnumerateArray())
                if (pos.TryGetInt32(out var idx))
                    words[idx] = prop.Name;
        }
        return string.Join(" ", words.Values);
    }

    private async Task<(List<OnlinePaperResult>, long)> SearchArxivAsync(
        string query, OnlineSearchOptions options, int page, int perPage, CancellationToken ct)
    {
        var results = new List<OnlinePaperResult>();
        long total = 0;
        try
        {
            var start = (page - 1) * perPage;
            var arxivPrefix = options.SearchIn switch
            {
                "Title" => "ti:",
                "Abstract" => "abs:",
                "Author" => "au:",
                _ => "all:"
            };
            var url = $"https://export.arxiv.org/api/query?search_query={arxivPrefix}{Uri.EscapeDataString(query)}&start={start}&max_results={Math.Min(perPage, 30)}";
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return (results, 0);
            var xml = await resp.Content.ReadAsStringAsync(ct);
            var xdoc = XDocument.Parse(xml);
            XNamespace atom = "http://www.w3.org/2005/Atom";
            XNamespace opensearch = "http://a9.com/-/spec/opensearch/1.1/";

            if (long.TryParse(xdoc.Root?.Element(opensearch + "totalResults")?.Value, out var t))
                total = t;

            foreach (var entry in xdoc.Descendants(atom + "entry"))
            {
                var id = entry.Element(atom + "id")?.Value.Trim() ?? "";
                var title = entry.Element(atom + "title")?.Value.Replace("\n", " ").Trim() ?? "";
                var summary = entry.Element(atom + "summary")?.Value.Replace("\n", " ").Trim() ?? "";
                var published = entry.Element(atom + "published")?.Value;
                int? year = DateTime.TryParse(published, out var dt) ? dt.Year : null;

                var authors = entry.Elements(atom + "author")
                    .Select(a => a.Element(atom + "name")?.Value.Trim() ?? "")
                    .Where(n => !string.IsNullOrEmpty(n)).ToList();

                var pdfLink = entry.Elements(atom + "link")
                    .FirstOrDefault(l => l.Attribute("title")?.Value == "pdf")?.Attribute("href")?.Value
                    ?? (id.Contains("/abs/") ? id.Replace("/abs/", "/pdf/") + ".pdf" : null);

                results.Add(new OnlinePaperResult
                {
                    Id = id,
                    Source = "arXiv",
                    Title = title,
                    Authors = authors,
                    Year = year,
                    Venue = "arXiv",
                    Abstract = summary,
                    Url = id,
                    OpenAccessPdfUrl = pdfLink
                });
            }
        }
        catch { }
        return (results, total);
    }

    private async Task<(List<OnlinePaperResult>, long)> SearchCrossRefAsync(
        string query, OnlineSearchOptions options, int page, int perPage, CancellationToken ct)
    {
        var results = new List<OnlinePaperResult>();
        long total = 0;
        try
        {
            var offset = (page - 1) * perPage;
            var crParam = options.SearchIn switch
            {
                "Title" => $"query.title={Uri.EscapeDataString(query)}",
                "Author" => $"query.author={Uri.EscapeDataString(query)}",
                _ => $"query={Uri.EscapeDataString(query)}"
            };
            var url = $"https://api.crossref.org/works?{crParam}&rows={Math.Min(perPage, 30)}&offset={offset}";
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return (results, 0);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("message", out var msg))
                return (results, 0);

            if (msg.TryGetProperty("total-results", out var tr) && tr.TryGetInt64(out var cnt))
                total = cnt;

            if (!msg.TryGetProperty("items", out var items))
                return (results, total);

            foreach (var item in items.EnumerateArray())
            {
                var title = item.TryGetProperty("title", out var tArr) && tArr.GetArrayLength() > 0 ? tArr[0].GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;

                var authors = new List<string>();
                if (item.TryGetProperty("author", out var aArr))
                {
                    foreach (var a in aArr.EnumerateArray())
                    {
                        var given = a.TryGetProperty("given", out var g) ? g.GetString() : "";
                        var family = a.TryGetProperty("family", out var f) ? f.GetString() : "";
                        var full = $"{given} {family}".Trim();
                        if (!string.IsNullOrEmpty(full)) authors.Add(full);
                    }
                }

                int? year = null;
                if (item.TryGetProperty("issued", out var issued) && issued.TryGetProperty("date-parts", out var dp) &&
                    dp.GetArrayLength() > 0 && dp[0].GetArrayLength() > 0 && dp[0][0].TryGetInt32(out var y))
                    year = y;

                var doi = item.TryGetProperty("DOI", out var d) ? d.GetString() : null;
                var venue = item.TryGetProperty("container-title", out var ctEl) && ctEl.GetArrayLength() > 0 ? ctEl[0].GetString() ?? "" : "";
                var cited = item.TryGetProperty("is-referenced-by-count", out var c) && c.TryGetInt32(out var cc) ? cc : 0;

                results.Add(new OnlinePaperResult
                {
                    Id = doi ?? Guid.NewGuid().ToString("N"),
                    Source = "CrossRef",
                    Title = title,
                    Authors = authors,
                    Year = year,
                    Venue = venue,
                    Doi = doi,
                    Url = string.IsNullOrWhiteSpace(doi) ? null : $"https://doi.org/{doi}",
                    CitationCount = cited
                });
            }
        }
        catch { }
        return (results, total);
    }

    private static string ExtractOpenAlexShortId(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var idx = raw.LastIndexOf('/');
        return idx >= 0 ? raw[(idx + 1)..] : raw;
    }
}
