using System.Text;
using System.Text.Json;
using MRA.PluginAbstractions;

namespace MRA.Plugin.ResearchTools;

public sealed class ResearchCompanionPlugin : IResearchToolPlugin
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.researchtools",
        NameKey: "Plugin_ResearchTools_Name",
        DescriptionKey: "Plugin_ResearchTools_Desc",
        FallbackName: "Research Companion Pack",
        FallbackDescription: "Citation Snowballing, Hypothesis & Evidence Board, Active Recall Flashcards, and 2-Minute Voice Briefs.",
        Version: "2.7.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "✦",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.ChatToolbar
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("snowball", "Tool_Snowball_Title", "Citation Snowballing", "Tool_Snowball_Desc",
            "Fetch backward references and forward citations from OpenAlex for a seed title/DOI.", "❄️", false),
        new("hypothesis_board", "Tool_Hypothesis_Title", "Hypothesis & Evidence Board", "Tool_Hypothesis_Desc",
            "Extract testable hypotheses, supporting/refuting evidence, and next experiments.", "🧪", true),
        new("flashcards", "Tool_Flashcards_Title", "Active Recall Flashcards", "Tool_Flashcards_Desc",
            "Create 10 Anki-ready Q&A study flashcards from attached documents.", "✦", true),
        new("voice_brief", "Tool_VoiceBrief_Title", "2-Min Spoken Voice Brief", "Tool_VoiceBrief_Desc",
            "Generate a concise spoken-word research briefing for TTS playback.", "▸", true),
        new("podcast_debate", "Tool_Podcast_Title", "Two-Host Audio Debate / Podcast", "Tool_Podcast_Desc",
            "Generate a lively 2-host conversational research debate (Host + Critical Reviewer) with audio playback.", "◎", true)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default)
    {
        if (toolId == "snowball")
            return await RunSnowballAsync(documents, input, ct);

        if (_context is null)
            return new PluginExecutionResult(false, "Research Companion", "", "Plugin is not initialized.");

        var instruction = toolId switch
        {
            "hypothesis_board" => "Build a Markdown Hypothesis & Evidence Board (Hypothesis | Supporting [doc#] | Refuting [doc#] | Confidence | Suggested Experiment).",
            "flashcards" => "Create 10 high-yield Q&A flashcards formatted as `**Q:** ...` and `**A:** ...`.",
            "voice_brief" => "Write a natural 2-minute spoken audio briefing (~250 words, no tables or URLs) summarizing the key takeaways.",
            "podcast_debate" => "Write an engaging 2-host research podcast script (~400 words) between **Host** (explaining key breakthroughs clearly) and **Critic** (probing limitations, trade-offs, and open questions) grounded in the attached sources. Keep dialogue natural for spoken TTS playback.",
            _ => "Analyze the attached documents."
        };

        var sb = new StringBuilder();
        var budget = Math.Max(1000, 18000 / Math.Max(1, documents.Count));
        for (int i = 0; i < documents.Count; i++)
        {
            var d = documents[i];
            sb.AppendLine($"--- [{i + 1}] {d.Title} ({d.Authors}, {d.Year?.ToString() ?? "n.d."}) ---");
            sb.AppendLine(d.Content.Length > budget ? d.Content[..budget] : d.Content);
        }
        sb.AppendLine($"\nTask: {instruction}\nFocus: {input ?? "General"}");

        var md = await _context.CompletePromptAsync(sb.ToString(), "You are a precise academic research assistant.", ct: ct);
        return new PluginExecutionResult(true, toolId, md);
    }

    private static async Task<PluginExecutionResult> RunSnowballAsync(IReadOnlyList<PluginDocumentInput> docs, string? input, CancellationToken ct)
    {
        var seed = !string.IsNullOrWhiteSpace(input) ? input.Trim() : docs.FirstOrDefault()?.Doi ?? docs.FirstOrDefault()?.Title;
        if (string.IsNullOrWhiteSpace(seed))
            return new PluginExecutionResult(false, "Citation Snowballing", "", "Provide a paper title, DOI, or attach a document.");

        var url = $"https://api.openalex.org/works?search={Uri.EscapeDataString(seed)}&per-page=1";
        using var resp = await Http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
            return new PluginExecutionResult(false, "Citation Snowballing", "", $"OpenAlex returned HTTP {(int)resp.StatusCode}.");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0)
            return new PluginExecutionResult(false, "Citation Snowballing", "", $"No paper found on OpenAlex for '{seed}'.");

        var work = res[0];
        var title = work.TryGetProperty("display_name", out var t) ? t.GetString() ?? seed : seed;
        var id = work.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        var shortId = id.Split('/').LastOrDefault() ?? "";
        var citedBy = work.TryGetProperty("cited_by_count", out var c) ? c.GetInt32() : 0;

        var sb = new StringBuilder();
        sb.AppendLine($"## Seed: {title} ({citedBy} citations)\n");

        if (!string.IsNullOrEmpty(shortId))
        {
            using var citesResp = await Http.GetAsync($"https://api.openalex.org/works?filter=cites:{shortId}&per-page=10&sort=cited_by_count:desc", ct);
            if (citesResp.IsSuccessStatusCode)
            {
                using var cDoc = JsonDocument.Parse(await citesResp.Content.ReadAsStringAsync(ct));
                sb.AppendLine("### Top Forward Citations");
                if (cDoc.RootElement.TryGetProperty("results", out var arr))
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        var ctTitle = item.TryGetProperty("display_name", out var n) ? n.GetString() : "";
                        var yr = item.TryGetProperty("publication_year", out var y) ? y.ToString() : "n.d.";
                        var cnt = item.TryGetProperty("cited_by_count", out var cc) ? cc.GetInt32() : 0;
                        sb.AppendLine($"- **{ctTitle}** ({yr}) · {cnt} citations");
                    }
                }
            }
        }
        return new PluginExecutionResult(true, $"Snowball: {title}", sb.ToString());
    }
}
