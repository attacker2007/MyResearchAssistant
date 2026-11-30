using System.Text;
using MRA.Core.Models;
using MRA.Core.Online;
using MRA.Core.Plugins;
using MRA.PluginAbstractions;

namespace MRA.Plugins;

public sealed class CitationSnowballingPlugin : IResearchToolPlugin
{
    private readonly OnlineResearchService _online;

    public CitationSnowballingPlugin(OnlineResearchService online) => _online = online;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.snowballing",
        NameKey: "Plugin_Snowball_Name",
        DescriptionKey: "Plugin_Snowball_Desc",
        FallbackName: "Citation Snowballing Explorer",
        FallbackDescription: "Explore backward references, forward citations, and related papers from any seed paper or DOI.",
        Version: "1.0.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "❄️",
        IsBuiltIn: true,
        RequiresNetwork: true
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("snowball", "Tool_Snowball_Title", "Snowball Citations & References", "Tool_Snowball_Desc",
            "Fetch backward references, forward citations, and related papers for a seed paper/DOI.", "❄️", false)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) => Task.CompletedTask;
    public Task ShutdownAsync(CancellationToken ct = default) => Task.CompletedTask;

    public async Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default)
    {
        var seedQuery = !string.IsNullOrWhiteSpace(input)
            ? input.Trim()
            : documents.FirstOrDefault()?.Doi ?? documents.FirstOrDefault()?.Title;

        if (string.IsNullOrWhiteSpace(seedQuery))
            return new PluginExecutionResult(false, "Citation Snowballing", "", "Provide a paper title, DOI, or attach a document.");

        var matches = await _online.SearchAsync(seedQuery, new OnlineSearchOptions { Source = "OpenAlex", PageSize = 1 }, ct);
        var seed = matches.FirstOrDefault();
        if (seed is null)
            return new PluginExecutionResult(false, "Citation Snowballing", "", $"No OpenAlex match found for '{seedQuery}'.");

        var refsTask = _online.GetReferencesAsync(seed, 8, ct);
        var citesTask = _online.GetCitationsAsync(seed, 8, ct);
        var relTask = _online.GetRelatedPapersAsync(seed, 6, ct);
        await Task.WhenAll(refsTask, citesTask, relTask);

        var sb = new StringBuilder();
        sb.AppendLine($"## Seed Paper: {seed.Title} ({seed.Year})");
        sb.AppendLine($"**Authors:** {seed.AuthorsDisplay} | **Citations:** {seed.CitationCount}\n");

        AppendSection(sb, "Backward References (Cited By Seed)", refsTask.Result);
        AppendSection(sb, "Forward Citations (Papers Citing Seed)", citesTask.Result);
        AppendSection(sb, "Related Material", relTask.Result);

        return new PluginExecutionResult(true, $"Snowball: {seed.Title}", sb.ToString());
    }

    private static void AppendSection(StringBuilder sb, string heading, List<OnlinePaperResult> papers)
    {
        sb.AppendLine($"### {heading} ({papers.Count})");
        if (papers.Count == 0) { sb.AppendLine("- *None found.*\n"); return; }
        foreach (var p in papers)
            sb.AppendLine($"- **{p.Title}** ({p.Year?.ToString() ?? "n.d."}) — {p.AuthorsDisplay} · {p.CitationCount} citations{(string.IsNullOrWhiteSpace(p.Doi) ? "" : $" · DOI: `{p.Doi}`")}");
        sb.AppendLine();
    }
}

public sealed class HypothesisBoardPlugin : IResearchToolPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.hypothesis",
        NameKey: "Plugin_Hypothesis_Name",
        DescriptionKey: "Plugin_Hypothesis_Desc",
        FallbackName: "Hypothesis & Evidence Board",
        FallbackDescription: "Extract testable hypotheses, supporting/refuting evidence, and next-step experiments from attached papers.",
        Version: "1.0.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "🧪",
        IsBuiltIn: true
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("build_board", "Tool_Hypothesis_Title", "Build Hypothesis Board", "Tool_Hypothesis_Desc",
            "Generate a structured hypothesis-evidence matrix with open questions.", "🧪", true)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(string toolId, IReadOnlyList<PluginDocumentInput> documents, string? input = null, CancellationToken ct = default)
    {
        if (_context is null) return new PluginExecutionResult(false, "Hypothesis Board", "", "Plugin is not initialized.");
        var task = $"Build a structured Hypothesis & Evidence Board (Hypothesis | Supporting Evidence [doc#] | Counter-Evidence [doc#] | Confidence | Suggested Experiment). Focus: {input ?? "All key hypotheses"}";
        var prompt = DeeperAnalysisPlugin.BuildDocumentBundle(documents, task);
        var md = await _context.CompletePromptAsync(prompt, "You are a scientific method and experimental design assistant.", ct: ct);
        return new PluginExecutionResult(true, "Hypothesis & Evidence Board", md);
    }
}

public sealed class ActiveRecallFlashcardsPlugin : IResearchToolPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.flashcards",
        NameKey: "Plugin_Flashcards_Name",
        DescriptionKey: "Plugin_Flashcards_Desc",
        FallbackName: "Active Recall & Flashcards",
        FallbackDescription: "Turn attached papers into spaced-repetition study cards exportable to Anki or Markdown.",
        Version: "1.0.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "🃏",
        IsBuiltIn: true
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("generate_cards", "Tool_Flashcards_Title", "Generate Study Flashcards", "Tool_Flashcards_Desc",
            "Create 10 high-yield Q&A flashcards from attached documents.", "🃏", true)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(string toolId, IReadOnlyList<PluginDocumentInput> documents, string? input = null, CancellationToken ct = default)
    {
        if (_context is null) return new PluginExecutionResult(false, "Flashcards", "", "Plugin is not initialized.");
        var task = $"Create 10 concise Q&A flashcards (format each as **Q:** ... \\n **A:** ...) covering core concepts, formulas, and results. Topic focus: {input ?? "General"}";
        var prompt = DeeperAnalysisPlugin.BuildDocumentBundle(documents, task);
        var md = await _context.CompletePromptAsync(prompt, "You are an academic learning designer creating active-recall flashcards.", ct: ct);
        return new PluginExecutionResult(true, "Study Flashcards", md);
    }
}

public sealed class VoiceBriefsPlugin : IResearchToolPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.voicebriefs",
        NameKey: "Plugin_VoiceBriefs_Name",
        DescriptionKey: "Plugin_VoiceBriefs_Desc",
        FallbackName: "Voice Briefs (Audio Summary)",
        FallbackDescription: "Generate concise 2-minute spoken research briefings ready for native Windows & Android text-to-speech.",
        Version: "1.0.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "🔊",
        IsBuiltIn: true
    );

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("audio_brief", "Tool_VoiceBrief_Title", "Create 2-Min Audio Brief", "Tool_VoiceBrief_Desc",
            "Write a natural spoken research briefing suitable for hands-free listening.", "🔊", true)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(string toolId, IReadOnlyList<PluginDocumentInput> documents, string? input = null, CancellationToken ct = default)
    {
        if (_context is null) return new PluginExecutionResult(false, "Voice Brief", "", "Plugin is not initialized.");
        var task = $"Write a clear, engaging 2-minute spoken audio briefing (~250 words, no markdown tables or raw URLs) summarizing the attached research. Focus: {input ?? "Key takeaways"}";
        var prompt = DeeperAnalysisPlugin.BuildDocumentBundle(documents, task);
        var script = await _context.CompletePromptAsync(prompt, "You are a science communicator writing clear spoken-word briefings.", ct: ct);
        return new PluginExecutionResult(true, "Audio Research Brief", script);
    }
}

public static class MraBuiltInPlugins
{
    public static void RegisterAll(PluginHost host, OnlineResearchService onlineResearchService)
    {
        host.RegisterBuiltIn(new ThemesPlugin());
        host.RegisterBuiltIn(new MultiAiArenaPlugin());
        host.RegisterBuiltIn(new DeeperAnalysisPlugin());
        host.RegisterBuiltIn(new MindMapsDiagramsPlugin());
        host.RegisterBuiltIn(new CitationSnowballingPlugin(onlineResearchService));
        host.RegisterBuiltIn(new HypothesisBoardPlugin());
        host.RegisterBuiltIn(new ActiveRecallFlashcardsPlugin());
        host.RegisterBuiltIn(new VoiceBriefsPlugin());
    }
}
