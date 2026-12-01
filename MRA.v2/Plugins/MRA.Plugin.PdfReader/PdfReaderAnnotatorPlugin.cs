using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MRA.PluginAbstractions;

namespace MRA.Plugin.PdfReader;

public sealed record PdfAnnotation(
    string Id,
    string DocumentId,
    string DocumentTitle,
    int PageNumber,
    string Tag,
    string Note,
    DateTime CreatedUtc
);

/// <summary>
/// Standalone downloadable plugin for reading PDFs page-by-page, adding persistent highlights/annotations,
/// exporting annotation notes, and saving PDFs from online URLs / arXiv / DOIs.
/// </summary>
public sealed class PdfReaderAnnotatorPlugin : IResearchToolPlugin
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.pdfreader",
        NameKey: "Plugin_PdfReader_Name",
        DescriptionKey: "Plugin_PdfReader_Desc",
        FallbackName: "PDF Reader, Annotator & Saver",
        FallbackDescription: "Read PDFs page-by-page, add persistent page annotations & highlights, export notes, and save PDFs from online links/arXiv.",
        Version: "2.7.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "◫",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.DocumentCardAction
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("read_pdf", "Pdf_Read_Title", "Read Attached PDF (Page View)", "Pdf_Read_Desc",
            "Enter page number or range (e.g. `1` or `1-3`, leave blank for Page 1).", "📖", true),
        new("add_annotation", "Pdf_Annotate_Title", "Add Page Annotation / Highlight", "Pdf_Annotate_Desc",
            "Format: `page|tag|note` (e.g. `2|Important|Key equation for scaling`).", "🖍️", true),
        new("list_annotations", "Pdf_ListAnn_Title", "View & Export Annotations", "Pdf_ListAnn_Desc",
            "Display all saved annotations and highlights as clean Markdown.", "🗒️", false),
        new("save_online_pdf", "Pdf_SaveOnline_Title", "Save PDF from Online URL / arXiv", "Pdf_SaveOnline_Desc",
            "Enter a direct PDF URL or arXiv link (e.g. https://arxiv.org/abs/1706.03762).", "💾", false)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default)
    {
        return toolId switch
        {
            "read_pdf" => ReadPdfPages(documents, input),
            "add_annotation" => await AddAnnotationAsync(documents, input, ct),
            "list_annotations" => await ListAnnotationsAsync(documents, ct),
            "save_online_pdf" => await SaveOnlinePdfAsync(input, ct),
            _ => ReadPdfPages(documents, input)
        };
    }

    public static PluginExecutionResult ReadPdfPages(IReadOnlyList<PluginDocumentInput> documents, string? pageSpec)
    {
        var doc = documents.FirstOrDefault();
        if (doc is null)
            return new PluginExecutionResult(false, "PDF Reader", "", "Attach a PDF or document to the active chat first.");

        var pages = SplitIntoPages(doc.Content);
        int start = 1, end = Math.Min(2, pages.Count);

        if (!string.IsNullOrWhiteSpace(pageSpec))
        {
            var m = Regex.Match(pageSpec.Trim(), @"^(\d+)(?:\s*-\s*(\d+))?$");
            if (m.Success)
            {
                start = Math.Clamp(int.Parse(m.Groups[1].Value), 1, pages.Count);
                end = m.Groups[2].Success ? Math.Clamp(int.Parse(m.Groups[2].Value), start, pages.Count) : start;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"## 📖 {doc.Title} (Pages {start}–{end} of {pages.Count})\n");
        for (int p = start; p <= end; p++)
        {
            sb.AppendLine($"### Page {p}");
            sb.AppendLine(pages[p - 1]);
            sb.AppendLine();
        }
        return new PluginExecutionResult(true, $"PDF Reader: {doc.Title}", sb.ToString());
    }

    private async Task<PluginExecutionResult> AddAnnotationAsync(IReadOnlyList<PluginDocumentInput> documents, string? input, CancellationToken ct)
    {
        var doc = documents.FirstOrDefault();
        if (doc is null)
            return new PluginExecutionResult(false, "PDF Annotator", "", "Attach a document to annotate first.");
        if (string.IsNullOrWhiteSpace(input))
            return new PluginExecutionResult(false, "PDF Annotator", "", "Enter annotation as `page|tag|note` (e.g. `1|Key Finding|Achieved 98% accuracy`).");

        var parts = input.Split('|', 3);
        int page = 1;
        string tag = "Note";
        string note = input.Trim();
        if (parts.Length == 3 && int.TryParse(parts[0].Trim(), out var parsedPage))
        {
            page = Math.Max(1, parsedPage);
            tag = string.IsNullOrWhiteSpace(parts[1]) ? "Note" : parts[1].Trim();
            note = parts[2].Trim();
        }
        else if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out var p2))
        {
            page = Math.Max(1, p2);
            note = parts[1].Trim();
        }

        var list = await LoadAnnotationsAsync(ct);
        var entry = new PdfAnnotation(Guid.NewGuid().ToString("N"), doc.Id, doc.Title, page, tag, note, DateTime.UtcNow);
        list.Add(entry);
        await SaveAnnotationsAsync(list, ct);

        return new PluginExecutionResult(true, "Annotation Saved",
            $"✓ Saved annotation on **{doc.Title}** (Page {page} · `{tag}`):\n> {note}");
    }

    private async Task<PluginExecutionResult> ListAnnotationsAsync(IReadOnlyList<PluginDocumentInput> documents, CancellationToken ct)
    {
        var list = await LoadAnnotationsAsync(ct);
        var attachedIds = documents.Select(d => d.Id).ToHashSet();
        var filtered = attachedIds.Count > 0 ? list.Where(a => attachedIds.Contains(a.DocumentId)).ToList() : list;

        if (filtered.Count == 0)
            return new PluginExecutionResult(true, "PDF Annotations", "No annotations saved yet. Use **Add Page Annotation / Highlight** to add notes.");

        var sb = new StringBuilder();
        sb.AppendLine($"## 🗒️ Saved PDF Annotations ({filtered.Count})\n");
        foreach (var group in filtered.GroupBy(a => a.DocumentTitle))
        {
            sb.AppendLine($"### {group.Key}");
            foreach (var a in group.OrderBy(x => x.PageNumber))
                sb.AppendLine($"- **Page {a.PageNumber}** [`{a.Tag}`]: {a.Note}");
            sb.AppendLine();
        }
        return new PluginExecutionResult(true, "PDF Annotations", sb.ToString());
    }

    public static async Task<PluginExecutionResult> SaveOnlinePdfAsync(string? rawUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return new PluginExecutionResult(false, "Save Online PDF", "", "Enter a PDF URL or arXiv link (e.g. `https://arxiv.org/abs/1706.03762`).");

        var url = rawUrl.Trim();
        if (url.Contains("arxiv.org/abs/", StringComparison.OrdinalIgnoreCase))
            url = url.Replace("/abs/", "/pdf/", StringComparison.OrdinalIgnoreCase) + (url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "" : ".pdf");

        try
        {
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return new PluginExecutionResult(false, "Save Online PDF", "", $"Server returned HTTP {(int)resp.StatusCode} for `{url}`.");

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 1024 || bytes[0] != (byte)'%' || bytes[1] != (byte)'P')
                return new PluginExecutionResult(false, "Save Online PDF", "", "The URL did not return a valid PDF file (it may require publisher login or redirect to HTML).");

            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Path.GetTempPath();
            var docsDir = Path.Combine(baseDir, "MRA_Saved_PDFs");

            Directory.CreateDirectory(docsDir);
            var slug = Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(slug)) slug = $"paper_{DateTime.Now:yyyyMMdd_HHmmss}";
            var safe = string.Concat(slug.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var outPath = Path.Combine(docsDir, $"{safe}.pdf");
            await File.WriteAllBytesAsync(outPath, bytes, ct);

            return new PluginExecutionResult(true, "PDF Saved",
                $"✓ Saved PDF ({bytes.Length / 1024:N0} KB) to:\n`{outPath}`\n\nYou can now import it from Documents or open it with your PDF reader.");
        }
        catch (Exception ex)
        {
            return new PluginExecutionResult(false, "Save Online PDF", "", $"Failed to download PDF: {ex.Message}");
        }
    }

    private static List<string> SplitIntoPages(string content)
    {
        var matches = Regex.Split(content ?? "", @"(?=\[Page \d+\])")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToList();
        return matches.Count > 0 ? matches : [string.IsNullOrWhiteSpace(content) ? "(Empty document)" : content];
    }

    private async Task<List<PdfAnnotation>> LoadAnnotationsAsync(CancellationToken ct)
    {
        if (_context is null) return [];
        var json = await _context.GetSettingAsync(Manifest.Id, "annotations_json", ct);
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<PdfAnnotation>>(json) ?? []; }
        catch { return []; }
    }

    private async Task SaveAnnotationsAsync(List<PdfAnnotation> list, CancellationToken ct)
    {
        if (_context is null) return;
        await _context.SetSettingAsync(Manifest.Id, "annotations_json", JsonSerializer.Serialize(list), ct);
    }
}
