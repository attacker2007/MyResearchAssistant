using System.Text;
using MRA.PluginAbstractions;

namespace MRA.Plugins;

public sealed class DeeperAnalysisPlugin : IAnalysisPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.deepanalysis",
        NameKey: "Plugin_DeepAnalysis_Name",
        DescriptionKey: "Plugin_DeepAnalysis_Desc",
        FallbackName: "Deeper Research Analysis",
        FallbackDescription: "Comparative literature synthesis matrices, contradiction & gap detection, claim verification, and peer-review critique.",
        Version: "2.7.0",
        Category: PluginCategory.Analysis,
        IconGlyph: "◈",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.ChatToolbar
    );

    public IReadOnlyList<PluginActionDescriptor> Actions { get; } =
    [
        new("literature_matrix", "Deep_Matrix_Title", "Literature Synthesis Matrix", "Deep_Matrix_Desc",
            "Compare objectives, methodology, datasets, results, and limitations in a Markdown table.", "📊", true),
        new("contradictions_gaps", "Deep_Gaps_Title", "Contradictions & Research Gaps", "Deep_Gaps_Desc",
            "Identify conflicting findings, methodological weaknesses, and open research gaps.", "🧩", true),
        new("claim_verification", "Deep_Verify_Title", "Claim-to-Evidence Audit", "Deep_Verify_Desc",
            "Audit key claims against the exact evidence strength provided in the documents.", "✅", true),
        new("peer_review", "Deep_Review_Title", "Peer-Review Critique", "Deep_Review_Desc",
            "Generate a structured academic peer review covering novelty, rigor, clarity, and suggested improvements.", "📝", true)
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

    public async Task<PluginExecutionResult> ExecuteAnalysisAsync(
        string actionId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? userFocus = null,
        string? providerProfileId = null,
        CancellationToken ct = default)
    {
        if (_context is null)
            return new PluginExecutionResult(false, "Deeper Analysis", "", "Plugin is not initialized.");
        if (documents.Count == 0)
            return new PluginExecutionResult(false, "Deeper Analysis", "", "Attach at least one document to run deeper analysis.");

        var action = Actions.FirstOrDefault(a => a.ActionId == actionId) ?? Actions[0];
        var instruction = actionId switch
        {
            "literature_matrix" =>
                "Build a structured Markdown comparison table across all attached papers with columns: Paper | Research Question | Methodology | Datasets/Sample | Key Findings | Limitations.",
            "contradictions_gaps" =>
                "Analyze all attached papers to identify: 1) Direct contradictions or tensions between papers, 2) Methodological blind spots, 3) High-value unexplored research gaps.",
            "claim_verification" =>
                "Extract the 5-10 most significant claims across the documents and rate each claim's evidence strength (Strong / Moderate / Weak / Speculative) with exact source references.",
            "peer_review" =>
                "Write a rigorous academic peer review covering: Summary, Strengths, Weaknesses & Threats to Validity, Questions for Authors, and Actionable Recommendations.",
            _ => "Perform an in-depth academic synthesis of the attached documents."
        };

        if (!string.IsNullOrWhiteSpace(userFocus))
            instruction += $"\nUser focus: {userFocus}";

        var prompt = BuildDocumentBundle(documents, instruction);
        try
        {
            var output = await _context.CompletePromptAsync(
                prompt,
                "You are an expert senior academic reviewer and systematic literature analyst. Cite sources as [1], [2], etc.",
                providerProfileId,
                ct);
            return new PluginExecutionResult(true, action.FallbackTitle, output);
        }
        catch (Exception ex)
        {
            return new PluginExecutionResult(false, action.FallbackTitle, "", ex.Message);
        }
    }

    internal static string BuildDocumentBundle(IReadOnlyList<PluginDocumentInput> documents, string task, int maxChars = 24000)
    {
        var sb = new StringBuilder();
        var budget = Math.Max(1000, maxChars / Math.Max(1, documents.Count));
        for (int i = 0; i < documents.Count; i++)
        {
            var d = documents[i];
            sb.AppendLine($"--- [{i + 1}] {d.Title} ({d.Authors}, {d.Year?.ToString() ?? "n.d."}) ---");
            var text = d.Content.Length > budget ? d.Content[..budget] : d.Content;
            sb.AppendLine(text);
            sb.AppendLine();
        }
        sb.AppendLine("Task:");
        sb.AppendLine(task);
        return sb.ToString();
    }
}
