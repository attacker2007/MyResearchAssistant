using System.Text.RegularExpressions;
using MRA.PluginAbstractions;

namespace MRA.Plugin.WebViewer;

/// <summary>
/// Standalone downloadable Webpage Renderer & Online Resource Preview plugin.
/// When installed, unlocks the integrated in-app WebView Preview button on online search results
/// and provides quick readable text extraction for any URL.
/// </summary>
public sealed class WebViewerPlugin : IResearchToolPlugin
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.webviewer",
        NameKey: "Plugin_WebViewer_Name",
        DescriptionKey: "Plugin_WebViewer_Desc",
        FallbackName: "Webpage Renderer & Preview",
        FallbackDescription: "Preview online papers, DOIs, and web pages right inside MRA with an integrated WebView and reader extractor.",
        Version: "2.7.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "◎",
        IsBuiltIn: false,
        RequiresNetwork: true,
        PrimarySlot: PluginIntegrationSlot.DocumentCardAction
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("preview_url", "Web_Preview_Title", "Preview Webpage / Extract Reader Text", "Web_Preview_Desc",
            "Enter any webpage or DOI URL to preview or extract clean reader text.", "🌐", false)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) => Task.CompletedTask;
    public Task ShutdownAsync(CancellationToken ct = default) => Task.CompletedTask;

    public async Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default)
    {
        var url = input?.Trim() ?? documents.FirstOrDefault()?.SourceUrl;
        if (string.IsNullOrWhiteSpace(url))
            return new PluginExecutionResult(false, "Web Preview", "", "Provide a URL to preview.");

        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;

        try
        {
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return new PluginExecutionResult(false, "Web Preview", "", $"Server returned HTTP {(int)resp.StatusCode} for {url}.");

            var html = await resp.Content.ReadAsStringAsync(ct);
            var titleMatch = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var title = titleMatch.Success ? System.Net.WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim()) : url;

            var noScripts = Regex.Replace(html, @"<(script|style|noscript)[^>]*>[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase);
            var text = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(noScripts, @"<[^>]+>", " ")), @"\s+", " ").Trim();
            if (text.Length > 6000) text = text[..6000] + "...";

            return new PluginExecutionResult(true, title, $"## 🌐 {title}\n**URL:** {url}\n\n{text}");
        }
        catch (Exception ex)
        {
            return new PluginExecutionResult(false, "Web Preview", "", $"Could not load webpage: {ex.Message}");
        }
    }
}
