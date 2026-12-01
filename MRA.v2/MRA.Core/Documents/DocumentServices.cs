using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MRA.Core.Models;
using MRA.Core.Storage;
using UglyToad.PdfPig;

namespace MRA.Core.Documents;

public static class DocumentTextExtractor
{
    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".txt", ".md", ".markdown", ".html", ".htm", ".csv", ".json"
    };

    public static bool IsSupported(string filePath) =>
        SupportedExtensions.Contains(Path.GetExtension(filePath));

    public static async Task<ResearchDocument> ExtractFileAsync(string filePath, string? folderRoot = null, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var title = Path.GetFileNameWithoutExtension(filePath);
        var authors = string.Empty;
        string fullText;

        if (ext == ".pdf")
        {
            (title, authors, fullText) = await Task.Run(() => ExtractPdf(filePath, title), ct);
        }
        else if (ext == ".docx")
        {
            fullText = await Task.Run(() => ExtractDocx(filePath), ct);
        }
        else if (ext is ".html" or ".htm")
        {
            var raw = await File.ReadAllTextAsync(filePath, ct);
            fullText = StripHtml(raw);
        }
        else
        {
            fullText = await File.ReadAllTextAsync(filePath, ct);
        }

        var hash = ComputeSha256(fullText);
        var wordCount = string.IsNullOrWhiteSpace(fullText) ? 0 : Regex.Matches(fullText, @"\b\w+\b").Count;
        var pageMatches = Regex.Matches(fullText, @"\[Page \d+\]").Count;
        var headings = ExtractOutlineHeadings(fullText, 6);
        var statsPrefix = pageMatches > 0
            ? $"{pageMatches} pages · {wordCount:N0} words"
            : $"{wordCount:N0} words";
        var outlineSuffix = headings.Count > 0 ? $" · Sections: {string.Join(" | ", headings)}" : "";
        var leadText = fullText.Length > 260 ? fullText[..260].Trim() + "..." : fullText.Trim();
        var previewAbstract = $"{statsPrefix}{outlineSuffix}\n{leadText}".Trim();

        return new ResearchDocument
        {
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(filePath) : title.Trim(),
            Authors = authors.Trim(),
            SourceKind = DocumentSourceKind.OfflineFile,
            FileType = ext.TrimStart('.').ToUpperInvariant(),
            FilePath = filePath,
            FolderRoot = folderRoot ?? Path.GetDirectoryName(filePath),
            Abstract = previewAbstract,
            FullText = fullText,
            ContentHash = hash,
            AddedUtc = DateTime.UtcNow
        };
    }

    private static List<string> ExtractOutlineHeadings(string text, int maxCount)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 4 || line.Length > 68) continue;
            if (Regex.IsMatch(line, @"^(#{1,3}\s+|Chapter\s+\d+|CHAPTER\s+\d+|Section\s+\d+|\d+\.\s+[A-Z])"))
            {
                list.Add(line.TrimStart('#', ' '));
                if (list.Count >= maxCount) break;
            }
        }
        return list;
    }

    private static (string Title, string Authors, string Text) ExtractPdf(string filePath, string fallbackTitle)
    {
        var sb = new StringBuilder();
        var title = fallbackTitle;
        var author = string.Empty;
        using var pdf = PdfDocument.Open(filePath, new ParsingOptions { ClipPaths = false, UseLenientParsing = true });
        try
        {
            if (!string.IsNullOrWhiteSpace(pdf.Information?.Author)) author = pdf.Information.Author;
        }
        catch { /* ignore broken PDF metadata dictionaries */ }

        int totalPages = pdf.NumberOfPages;
        for (int p = 1; p <= totalPages; p++)
        {
            try
            {
                var page = pdf.GetPage(p);
                var t = page.Text;
                if (string.IsNullOrWhiteSpace(t)) continue;
                sb.AppendLine($"[Page {p}]");
                sb.AppendLine(t);
                sb.AppendLine();
            }
            catch
            {
                // Fault-tolerant: skip a single corrupted page without aborting the rest of a large textbook!
            }
        }
        return (title, author, sb.ToString());
    }

    private static string ExtractDocx(string filePath)
    {
        using var zip = ZipFile.OpenRead(filePath);
        var entry = zip.GetEntry("word/document.xml");
        if (entry is null) return string.Empty;
        using var stream = entry.Open();
        var xdoc = XDocument.Load(stream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var sb = new StringBuilder();
        foreach (var p in xdoc.Descendants(w + "p"))
        {
            var line = string.Concat(p.Descendants(w + "t").Select(t => t.Value));
            if (!string.IsNullOrWhiteSpace(line)) sb.AppendLine(line);
        }
        return sb.ToString();
    }

    private static string StripHtml(string html)
    {
        var noScripts = Regex.Replace(html, @"<(script|style)[^>]*>[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
        var noTags = Regex.Replace(noScripts, @"<[^>]+>", " ");
        return Regex.Replace(System.Net.WebUtility.HtmlDecode(noTags), @"\s+", " ").Trim();
    }

    private static string ComputeSha256(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes);
    }
}

public sealed record FolderScanSummary(int TotalFilesFound, int IndexedCount, int SkippedUnchanged, int FailedCount, List<ResearchDocument> Documents);

public sealed class OfflineFolderService
{
    private readonly MraDatabase _db;

    public OfflineFolderService(MraDatabase db) => _db = db;

    /// <summary>
    /// Lists supported files inside a folder so the user can pick which ones to import and skip unwanted files.
    /// </summary>
    public List<string> ListSupportedFiles(string folderPath, bool recursive = true)
    {
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.EnumerateFiles(folderPath, "*.*", option)
            .Where(DocumentTextExtractor.IsSupported)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Indexes only the explicitly selected files (from a folder preview or multi-file picker).
    /// </summary>
    public async Task<FolderScanSummary> IndexSelectedFilesAsync(
        IReadOnlyList<string> filePaths,
        string? folderRoot = null,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        var supported = filePaths.Where(f => File.Exists(f) && DocumentTextExtractor.IsSupported(f)).Distinct().ToList();
        int indexed = 0, skipped = 0, failed = 0;
        var resultDocs = new List<ResearchDocument>();

        for (int i = 0; i < supported.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = supported[i];
            var fileName = Path.GetFileName(file);
            progress?.Report(((double)i / Math.Max(1, supported.Count), $"Importing {fileName} ({i + 1}/{supported.Count})"));

            try
            {
                var existing = await _db.GetDocumentByFilePathAsync(file, ct);
                var extracted = await DocumentTextExtractor.ExtractFileAsync(file, folderRoot ?? Path.GetDirectoryName(file), ct);

                if (existing is not null && existing.ContentHash == extracted.ContentHash)
                {
                    skipped++;
                    resultDocs.Add(existing);
                    continue;
                }

                if (existing is not null)
                    extracted.Id = existing.Id;

                await _db.UpsertDocumentAsync(extracted, ct);
                indexed++;
                resultDocs.Add(extracted);
            }
            catch
            {
                failed++;
            }
        }

        if (!string.IsNullOrWhiteSpace(folderRoot))
            await _db.SaveWatchedFolderAsync(folderRoot, ct);

        progress?.Report((1.0, $"Imported {indexed} file(s) ({skipped} unchanged)."));
        return new FolderScanSummary(supported.Count, indexed, skipped, failed, resultDocs);
    }

    public Task<FolderScanSummary> ScanAndIndexFolderAsync(
        string folderPath,
        bool recursive = true,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        var files = ListSupportedFiles(folderPath, recursive);
        return IndexSelectedFilesAsync(files, folderPath, progress, ct);
    }
}

/// <summary>
/// Token-optimized AI context builder for any number of attached documents.
/// Compresses whitespace and uses SQLite FTS5 BM25 snippet retrieval so prompts
/// consume minimal API credits while staying grounded in the most relevant passages.
/// </summary>
public sealed class DocumentContextBuilder
{
    private readonly MraDatabase _db;

    public DocumentContextBuilder(MraDatabase db) => _db = db;

    public async Task<string> BuildContextAsync(
        IReadOnlyList<string> attachedDocumentIds,
        string userQuery,
        int maxTotalChars = 6000,
        int maxChunks = 8,
        CancellationToken ct = default)
    {
        if (attachedDocumentIds.Count == 0) return string.Empty;

        // Use chunk-level FTS5 retrieval first so multi-hundred-page textbooks never load into RAM!
        var chunkHits = await _db.SearchChunksFtsAsync(userQuery, attachedDocumentIds, limit: Math.Clamp(maxChunks, 1, 40), ct);
        var allMeta = await _db.GetDocumentsMetadataAsync(ct: ct);
        var metaById = allMeta.Where(d => attachedDocumentIds.Contains(d.Id))
            .Select((d, idx) => (Doc: d, Num: idx + 1))
            .ToDictionary(x => x.Doc.Id);

        if (metaById.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine($"Sources ({metaById.Count}):");

        if (chunkHits.Count > 0)
        {
            int used = 0;
            var coveredIds = new HashSet<string>();
            foreach (var (docId, pageRange, heading, content) in chunkHits)
            {
                if (!metaById.TryGetValue(docId, out var info)) continue;
                var compact = CompactWhitespace(content);
                var remaining = maxTotalChars - used;
                if (remaining <= 200) break;
                var take = Math.Min(compact.Length, Math.Min(1400, remaining));
                var loc = string.IsNullOrWhiteSpace(pageRange) ? "" : $" · {pageRange}";
                var hd = string.IsNullOrWhiteSpace(heading) ? "" : $" ({heading})";
                sb.AppendLine($"[{info.Num}{loc}] {info.Doc.Title}{hd}: {compact[..take]}");
                used += take;
                coveredIds.Add(docId);
            }

            // Include brief summaries of any remaining attached docs if token budget still has room
            foreach (var (docId, info) in metaById.OrderBy(kv => kv.Value.Num))
            {
                if (coveredIds.Contains(docId)) continue;
                var remaining = maxTotalChars - used;
                if (remaining <= 250) break;
                var compact = CompactWhitespace(info.Doc.Abstract);
                var take = Math.Min(compact.Length, Math.Min(400, remaining));
                sb.AppendLine($"[{info.Num}] {info.Doc.Title}: {compact[..take]}");
                used += take;
            }
            return sb.ToString();
        }

        // Fallback if no chunks matched (e.g. generic "summarize everything" prompt)
        var perDocBudget = Math.Max(350, maxTotalChars / metaById.Count);
        foreach (var (_, info) in metaById.OrderBy(kv => kv.Value.Num))
        {
            var body = CompactWhitespace(info.Doc.Abstract);
            var take = Math.Min(body.Length, perDocBudget);
            sb.AppendLine($"[{info.Num}] {info.Doc.Title} ({info.Doc.Year?.ToString() ?? "n.d."}): {body[..take]}");
        }
        return sb.ToString();
    }

    private static string CompactWhitespace(string text) =>
        string.IsNullOrWhiteSpace(text) ? "" : Regex.Replace(text, @"\s+", " ").Trim();
}
