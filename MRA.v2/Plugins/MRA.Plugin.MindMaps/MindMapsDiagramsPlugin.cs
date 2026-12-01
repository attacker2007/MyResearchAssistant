using System.Text;
using System.Text.RegularExpressions;
using MRA.PluginAbstractions;

namespace MRA.Plugin.MindMaps;

public sealed class MindMapsDiagramsPlugin : IVisualizationPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.mindmaps",
        NameKey: "Plugin_MindMaps_Name",
        DescriptionKey: "Plugin_MindMaps_Desc",
        FallbackName: "Mind Maps & Diagrams",
        FallbackDescription: "Generate Mermaid mind maps, methodology flowcharts, concept graphs, and research timelines from documents or prompts.",
        Version: "2.7.0",
        Category: PluginCategory.Visualization,
        IconGlyph: "❖",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.ChatToolbar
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

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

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
        var directive = diagramTypeId switch
        {
            "mindmap" => "Return ONLY a valid Mermaid `mindmap` code block. Keep labels concise.",
            "flowchart" => "Return ONLY a valid Mermaid `flowchart TD` code block. Quote every node label in double quotes.",
            "concept_graph" => "Return ONLY a valid Mermaid `graph LR` code block with labeled edges. Quote every node label.",
            "timeline" => "Return ONLY a valid Mermaid `flowchart LR` code block showing chronological milestones.",
            _ => "Return ONLY a valid Mermaid `mindmap` code block."
        };

        var sb = new StringBuilder();
        var budget = Math.Max(1000, 18000 / Math.Max(1, documents.Count));
        for (int i = 0; i < documents.Count; i++)
        {
            var d = documents[i];
            sb.AppendLine($"--- [{i + 1}] {d.Title} ({d.Authors}, {d.Year?.ToString() ?? "n.d."}) ---");
            sb.AppendLine(d.Content.Length > budget ? d.Content[..budget] : d.Content);
        }
        sb.AppendLine($"\nTask:\n{directive}\nFocus: {topicOrPrompt ?? "Synthesize the attached research documents."}");

        try
        {
            var raw = await _context.CompletePromptAsync(
                sb.ToString(),
                "You are a diagram generator. Output clean, syntax-valid Mermaid code inside a single ```mermaid fenced block.",
                providerProfileId,
                ct);
            var match = Regex.Match(raw, @"```(?:mermaid)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase);
            var code = match.Success ? match.Groups[1].Value.Trim() : raw.Trim();
            return new DiagramResult(true, descriptor.FallbackTitle, DiagramFormat.Mermaid, code, Summary: "Mermaid diagram generated.");
        }
        catch (Exception ex)
        {
            return new DiagramResult(false, descriptor.FallbackTitle, DiagramFormat.Mermaid, "", ErrorMessage: ex.Message);
        }
    }
}
