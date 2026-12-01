using MRA.Core.Storage;

namespace MRA.Core.Models;

/// <summary>
/// User-customizable token, context, and chat history limits persisted in MraDatabase.
/// </summary>
public sealed class AiLimitsConfig
{
    public int MaxContextChars { get; set; } = 6000;
    public int MaxHistoryTurns { get; set; } = 4;
    public int MaxCharsPerHistoryMessage { get; set; } = 900;
    public int MaxChunksRetrieved { get; set; } = 8;
    public bool SkipContextOnGreetings { get; set; } = true;

    public int EstimatedMaxContextTokens => MaxContextChars / 4;
    public int EstimatedMaxHistoryTokens => (MaxHistoryTurns * MaxCharsPerHistoryMessage) / 4;

    public static async Task<AiLimitsConfig> LoadAsync(MraDatabase db, CancellationToken ct = default)
    {
        var cfg = new AiLimitsConfig();
        if (int.TryParse(await db.GetSettingAsync("limits.max_context_chars", ct), out var mc))
            cfg.MaxContextChars = Math.Clamp(mc, 1000, 120000);
        if (int.TryParse(await db.GetSettingAsync("limits.max_history_turns", ct), out var mh))
            cfg.MaxHistoryTurns = Math.Clamp(mh, 0, 50);
        if (int.TryParse(await db.GetSettingAsync("limits.max_history_msg_chars", ct), out var mhm))
            cfg.MaxCharsPerHistoryMessage = Math.Clamp(mhm, 150, 12000);
        if (int.TryParse(await db.GetSettingAsync("limits.max_chunks", ct), out var chunks))
            cfg.MaxChunksRetrieved = Math.Clamp(chunks, 1, 40);
        var skip = await db.GetSettingAsync("limits.skip_greetings", ct);
        if (!string.IsNullOrWhiteSpace(skip))
            cfg.SkipContextOnGreetings = !string.Equals(skip, "false", StringComparison.OrdinalIgnoreCase);
        return cfg;
    }

    public async Task SaveAsync(MraDatabase db, CancellationToken ct = default)
    {
        MaxContextChars = Math.Clamp(MaxContextChars, 1000, 120000);
        MaxHistoryTurns = Math.Clamp(MaxHistoryTurns, 0, 50);
        MaxCharsPerHistoryMessage = Math.Clamp(MaxCharsPerHistoryMessage, 150, 12000);
        MaxChunksRetrieved = Math.Clamp(MaxChunksRetrieved, 1, 40);

        await db.SetSettingAsync("limits.max_context_chars", MaxContextChars.ToString(), ct);
        await db.SetSettingAsync("limits.max_history_turns", MaxHistoryTurns.ToString(), ct);
        await db.SetSettingAsync("limits.max_history_msg_chars", MaxCharsPerHistoryMessage.ToString(), ct);
        await db.SetSettingAsync("limits.max_chunks", MaxChunksRetrieved.ToString(), ct);
        await db.SetSettingAsync("limits.skip_greetings", SkipContextOnGreetings ? "true" : "false", ct);
    }
}
