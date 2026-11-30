namespace MRA.PluginAbstractions;

/// <summary>
/// Lightweight host bridge exposed to plugins so they can invoke AI models,
/// schedule concurrent background work, and persist plugin-scoped settings
/// without depending on UI frameworks.
/// </summary>
public interface IPluginContext
{
    Task<string> CompletePromptAsync(
        string prompt,
        string systemPrompt = "",
        string? providerProfileId = null,
        CancellationToken ct = default);

    Task<string?> GetSettingAsync(string pluginId, string key, CancellationToken ct = default);
    Task SetSettingAsync(string pluginId, string key, string value, CancellationToken ct = default);
}

public interface IMraPlugin
{
    PluginManifest Manifest { get; }
    Task InitializeAsync(IPluginContext context, CancellationToken ct = default);
    Task ShutdownAsync(CancellationToken ct = default);
}
