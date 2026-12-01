using System.Diagnostics;
using System.Text;
using MRA.PluginAbstractions;

namespace MRA.Plugins;

public sealed class MultiAiArenaPlugin : IMultiAiPlugin
{
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.multiai",
        NameKey: "Plugin_MultiAi_Name",
        DescriptionKey: "Plugin_MultiAi_Desc",
        FallbackName: "Multi-AI Arena & Ensemble",
        FallbackDescription: "Query multiple local and online AI models in parallel, compare answers side-by-side, and synthesize a consensus response.",
        Version: "2.7.0",
        Category: PluginCategory.MultiAi,
        IconGlyph: "⊞",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.ChatToolbar
    );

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

    public async Task<MultiAiResult> QueryMultipleAsync(
        string prompt,
        string systemPrompt,
        IReadOnlyList<(string ProfileId, string DisplayName)> targets,
        bool synthesizeConsensus = true,
        string? synthesizerProfileId = null,
        CancellationToken ct = default)
    {
        if (_context is null)
            throw new InvalidOperationException("Multi-AI plugin is not initialized.");

        if (targets.Count == 0)
            return new MultiAiResult([]);

        var tasks = targets.Select(async target =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var answer = await _context.CompletePromptAsync(prompt, systemPrompt, target.ProfileId, ct);
                sw.Stop();
                return new MultiAiModelResponse(target.ProfileId, target.DisplayName, answer, true, null, sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new MultiAiModelResponse(target.ProfileId, target.DisplayName, string.Empty, false, ex.Message, sw.Elapsed);
            }
        });

        var responses = await Task.WhenAll(tasks);
        string? consensus = null;

        var succeeded = responses.Where(r => r.Success && !string.IsNullOrWhiteSpace(r.Content)).ToList();
        if (synthesizeConsensus && succeeded.Count >= 2)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Compare and synthesize the following independent AI responses to the same research prompt.");
            sb.AppendLine("Highlight: (1) Points of agreement, (2) Notable disagreements or nuances, (3) Best unified answer.");
            sb.AppendLine($"\nOriginal Prompt:\n{prompt}\n");
            foreach (var r in succeeded)
            {
                sb.AppendLine($"### Model: {r.DisplayName}");
                sb.AppendLine(r.Content);
                sb.AppendLine();
            }

            try
            {
                consensus = await _context.CompletePromptAsync(
                    sb.ToString(),
                    "You are an impartial research synthesizer combining multiple AI responses.",
                    synthesizerProfileId ?? succeeded[0].ProfileId,
                    ct);
            }
            catch
            {
                consensus = null;
            }
        }

        return new MultiAiResult(responses, consensus);
    }
}
