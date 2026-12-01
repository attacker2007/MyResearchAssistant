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
        var previewAbstract = fullText.Length > 400 ? fullText[..400].Trim() + "..." : fullText.Trim();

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

    private static (string Title, string Authors, string Text) ExtractPdf(string filePath, string fallbackTitle)
    {
        var sb = new StringBuilder();
        // Always keep the actual file name as Title so malformed PDF metadata never disguises an imported file
        var title = fallbackTitle;
        var author = string.Empty;
        using var pdf = PdfDocument.Open(filePath, new ParsingOptions { ClipPaths = false });
        if (!string.IsNullOrWhiteSpace(pdf.Information.Author)) author = pdf.Information.Author;

        foreach (var page in pdf.GetPages())
        {
            var t = page.Text;
            if (string.IsNullOrWhiteSpace(t)) continue;
            sb.AppendLine($"[Page {page.Number}]");
            sb.AppendLine(t);
            sb.AppendLine();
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
        int maxTotalChars = 8000,
        CancellationToken ct = default)
    {
        if (attachedDocumentIds.Count == 0) return string.Empty;

        var docs = await _db.GetDocumentsByIdsAsync(attachedDocumentIds, ct);
        if (docs.Count == 0) return string.Empty;

        var totalLen = docs.Sum(d => d.FullText.Length);
        var sb = new StringBuilder();
        sb.AppendLine($"Sources ({docs.Count}):");

        if (totalLen <= maxTotalChars)
        {
            for (int i = 0; i < docs.Count; i++)
            {
                var d = docs[i];
                var body = CompactWhitespace(string.IsNullOrWhiteSpace(d.FullText) ? d.Abstract : d.FullText);
                sb.AppendLine($"[{i + 1}] {d.Title} ({d.Year?.ToString() ?? "n.d."}): {body}");
            }
            return sb.ToString();
        }

        // Token-saving retrieval: use FTS5 BM25 snippets first, then compact lead excerpts within strict budget
        var ftsHits = await _db.SearchDocumentsFtsAsync(userQuery, attachedDocumentIds, limit: 12, ct);
        var snippetByDoc = ftsHits.GroupBy(h => h.DocumentId)
            .ToDictionary(g => g.Key, g => CompactWhitespace(string.Join(" | ", g.Select(x => x.Snippet))));

        var perDocBudget = Math.Max(350, maxTotalChars / docs.Count);
        for (int i = 0; i < docs.Count; i++)
        {
            var d = docs[i];
            sb.Append($"[{i + 1}] {d.Title} ({d.Year?.ToString() ?? "n.d."}): ");
            if (snippetByDoc.TryGetValue(d.Id, out var snippet) && !string.IsNullOrWhiteSpace(snippet))
            {
                var takeSnip = Math.Min(snippet.Length, perDocBudget);
                sb.AppendLine(snippet[..takeSnip]);
            }
            else
            {
                var body = CompactWhitespace(string.IsNullOrWhiteSpace(d.Abstract) ? d.FullText : d.Abstract);
                var take = Math.Min(body.Length, perDocBudget);
                sb.AppendLine(body[..take]);
            }
        }

        return sb.ToString();
    }

    private static string CompactWhitespace(string text) =>
        string.IsNullOrWhiteSpace(text) ? "" : Regex.Replace(text, @"\s+", " ").Trim();
}
