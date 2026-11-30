using MRA.Core.AI;
using MRA.Core.Documents;
using MRA.Core.Models;

namespace MRA.Core.Analysis;

public enum BasicAnalysisKind
{
    ExecutiveSummary,
    KeyFindings,
    MethodologyOverview,
    GlossaryAndTerms,
    CitationExtraction
}

public sealed class BasicAnalysisService
{
    private readonly IAiClient _ai;
    private readonly DocumentContextBuilder _contextBuilder;

    public BasicAnalysisService(IAiClient ai, DocumentContextBuilder contextBuilder)
    {
        _ai = ai;
        _contextBuilder = contextBuilder;
    }

    public async Task<string> AnalyzeAsync(
        AiProviderProfile profile,
        BasicAnalysisKind kind,
        IReadOnlyList<string> documentIds,
        string? customInstruction = null,
        CancellationToken ct = default)
    {
        var taskInstruction = kind switch
        {
            BasicAnalysisKind.ExecutiveSummary =>
                "Provide a concise, well-structured executive summary covering the core objective, approach, main findings, and implications. Cite document numbers like [1], [2].",
            BasicAnalysisKind.KeyFindings =>
                "Extract the key empirical findings, quantitative results, and conclusions as bullet points with inline citations [1], [2].",
            BasicAnalysisKind.MethodologyOverview =>
                "Summarize the research design, datasets, tools, experimental setup, and evaluation metrics used across the provided documents.",
            BasicAnalysisKind.GlossaryAndTerms =>
                "Extract key technical terms, acronyms, and domain-specific definitions mentioned in the provided documents as a clean Markdown table.",
            BasicAnalysisKind.CitationExtraction =>
                "Identify the key references, foundational works, and citations mentioned in the provided documents and list them cleanly.",
            _ => "Analyze the provided research documents concisely."
        };

        if (!string.IsNullOrWhiteSpace(customInstruction))
            taskInstruction += $"\nAdditional focus: {customInstruction}";

        var context = await _contextBuilder.BuildContextAsync(documentIds, taskInstruction, ct: ct);
        var prompt = string.IsNullOrWhiteSpace(context)
            ? taskInstruction
            : $"{context}\n\nTask:\n{taskInstruction}";

        const string systemPrompt =
            "You are a precise, lightweight academic research assistant. Be concise, factual, and always ground claims in the provided sources using [1], [2] citations.";

        return await _ai.CompleteAsync(profile, [("user", prompt)], systemPrompt, ct);
    }
}
