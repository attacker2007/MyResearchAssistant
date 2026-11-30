using System.Text.RegularExpressions;
using MRA.PluginAbstractions;

namespace MRA.Plugins;

public sealed class MindMapsDiagramsPlugin : IVisualizationPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.mindmaps",
        NameKey: "Plugin_MindMaps_Name",
        DescriptionKey: "Plugin_MindMaps_Desc",
        FallbackName: "Mind Maps & Diagrams",
        FallbackDescription: "Generate Mermaid mind maps, methodology flowcharts, concept graphs, and research timelines from documents or prompts.",
        Version: "1.0.0",
        Category: PluginCategory.Visualization,
        IconGlyph: "🕸️",
        IsBuiltIn: true,
        RequiresNetwork: false
    );

    public IReadOnlyList<PluginActionDescriptor> DiagramTypes { get; } =
    [
        new("mindmap", "Diag_MindMap_Title", "Concept Mind Map", "Diag_MindMap_Desc",
            "Hierarchical Mermaid mindmap of themes, subtopics, and findings.", "🧠", false),
        new("flowchart", "Diag_Flowchart_Title", "Methodology Flowchart", "Diag_Flowchart_Desc",
            "Step-by-step experimental or algorithmic flowchart (flowchart TD).", "🔀", false),
        new("concept_graph", "Diag_ConceptGraph_Title", "Concept Relationship Graph", "Diag_ConceptGraph_Desc",
            "Directed graph showing causal and conceptual links between papers and ideas.", "🔗", false),
        new("timeline", "Diag_Timeline_Title", "Research Evolution Flow", "Diag_Timeline_Desc",
            "Chronological progression of milestones and breakthroughs (flowchart LR).", "⏳", false)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default)
    {
        _context = context;
        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken ct = default)
    {
        _context = null;
        return Task.CompletedTask;
    }

    public async Task<DiagramResult> GenerateDiagramAsync(
        string diagramTypeId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? topicOrPrompt = null,
        string? providerProfileId = null,
        CancellationToken ct = default)
    {
        if (_context is null)
            return new DiagramResult(false, "Mind Maps", DiagramFormat.Mermaid, "", ErrorMessage: "Plugin is not initialized.");

        var descriptor = DiagramTypes.FirstOrDefault(d => d.ActionId == diagramTypeId) ?? DiagramTypes[0];
        var mermaidDirective = diagramTypeId switch
        {
            "mindmap" => "Return ONLY a valid Mermaid `mindmap` code block. Keep labels concise and avoid special characters.",
            "flowchart" => "Return ONLY a valid Mermaid `flowchart TD` code block. Quote every node label in double quotes, e.g. A[\"Step 1\"].",
            "concept_graph" => "Return ONLY a valid Mermaid `graph LR` code block showing relationships with labeled edges. Quote every node label in double quotes.",
            "timeline" => "Return ONLY a valid Mermaid `flowchart LR` code block showing chronological milestones. Quote every node label in double quotes.",
            _ => "Return ONLY a valid Mermaid `mindmap` code block."
        };

        var task = $"{mermaidDirective}\nTopic/Focus: {topicOrPrompt ?? "Synthesize the attached research documents."}";
        var prompt = documents.Count > 0
            ? DeeperAnalysisPlugin.BuildDocumentBundle(documents, task, maxChars: 18000)
            : task;

        try
        {
            var raw = await _context.CompletePromptAsync(
                prompt,
                "You are a diagram generator. Output clean, syntax-valid Mermaid code inside a single ```mermaid fenced block.",
                providerProfileId,
                ct);

            var code = ExtractMermaidBlock(raw);
            return new DiagramResult(true, descriptor.FallbackTitle, DiagramFormat.Mermaid, code, Summary: "Mermaid diagram generated.");
        }
        catch (Exception ex)
        {
            return new DiagramResult(false, descriptor.FallbackTitle, DiagramFormat.Mermaid, "", ErrorMessage: ex.Message);
        }
    }

    public static string ExtractMermaidBlock(string raw)
    {
        var match = Regex.Match(raw, @"```(?:mermaid)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : raw.Trim();
    }
}
