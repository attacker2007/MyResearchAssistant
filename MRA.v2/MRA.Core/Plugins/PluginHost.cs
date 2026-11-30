using System.Reflection;
using System.Runtime.Loader;
using MRA.Core.AI;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.Core.Plugins;

public sealed class RegisteredPluginInfo
{
    public required IMraPlugin Plugin { get; init; }
    public bool IsEnabled { get; set; }
    public bool IsInitialized { get; set; }
}

/// <summary>
/// Modular plugin host supporting both built-in optional plugins and dynamically loaded external .dll plugins.
/// Disabled plugins are never initialized and consume zero runtime overhead.
/// </summary>
public sealed class PluginHost
{
    private readonly MraDatabase _db;
    private readonly IAiClient _ai;
    private readonly Dictionary<string, RegisteredPluginInfo> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly IPluginContext _context;

    public event Action? PluginsChanged;

    public PluginHost(MraDatabase db, IAiClient ai)
    {
        _db = db;
        _ai = ai;
        _context = new HostPluginContext(db, ai);
    }

    public void RegisterBuiltIn(IMraPlugin plugin)
    {
        _plugins[plugin.Manifest.Id] = new RegisteredPluginInfo
        {
            Plugin = plugin,
            IsEnabled = false,
            IsInitialized = false
        };
    }

    /// <summary>
    /// Scans a directory for external .dll assemblies implementing IMraPlugin.
    /// </summary>
    public int DiscoverExternalPlugins(string pluginsDirectory)
    {
        if (!Directory.Exists(pluginsDirectory)) return 0;
        int loaded = 0;

        foreach (var dll in Directory.EnumerateFiles(pluginsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var alc = new AssemblyLoadContext($"MRA_Plugin_{Path.GetFileNameWithoutExtension(dll)}", isCollectible: true);
                var asm = alc.LoadFromAssemblyPath(Path.GetFullPath(dll));
                foreach (var type in asm.GetTypes().Where(t => !t.IsAbstract && typeof(IMraPlugin).IsAssignableFrom(t)))
                {
                    if (Activator.CreateInstance(type) is IMraPlugin instance)
                    {
                        _plugins[instance.Manifest.Id] = new RegisteredPluginInfo
                        {
                            Plugin = instance,
                            IsEnabled = false,
                            IsInitialized = false
                        };
                        loaded++;
                    }
                }
            }
            catch
            {
                // Skip invalid or incompatible external assemblies safely
            }
        }
        return loaded;
    }

    public async Task RestoreSavedStateAsync(CancellationToken ct = default)
    {
        foreach (var entry in _plugins.Values)
        {
            var saved = await _db.GetSettingAsync($"plugin.enabled.{entry.Plugin.Manifest.Id}", ct);
            if (string.Equals(saved, "true", StringComparison.OrdinalIgnoreCase))
            {
                await SetEnabledAsync(entry.Plugin.Manifest.Id, true, ct);
            }
        }
    }

    public async Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default)
    {
        if (!_plugins.TryGetValue(pluginId, out var entry)) return;

        if (enabled && !entry.IsInitialized)
        {
            await entry.Plugin.InitializeAsync(_context, ct);
            entry.IsInitialized = true;
        }
        else if (!enabled && entry.IsInitialized)
        {
            await entry.Plugin.ShutdownAsync(ct);
            entry.IsInitialized = false;
        }

        entry.IsEnabled = enabled;
        await _db.SetSettingAsync($"plugin.enabled.{pluginId}", enabled ? "true" : "false", ct);
        PluginsChanged?.Invoke();
    }

    public IReadOnlyList<RegisteredPluginInfo> GetAllPlugins() =>
        _plugins.Values.OrderBy(p => p.Plugin.Manifest.Category).ThenBy(p => p.Plugin.Manifest.FallbackName).ToList();

    public IReadOnlyList<T> GetEnabledCapabilities<T>() where T : class, IMraPlugin =>
        _plugins.Values
            .Where(p => p.IsEnabled && p.Plugin is T)
            .Select(p => (T)p.Plugin)
            .ToList();

    public bool IsEnabled(string pluginId) =>
        _plugins.TryGetValue(pluginId, out var entry) && entry.IsEnabled;

    private sealed class HostPluginContext : IPluginContext
    {
        private readonly MraDatabase _db;
        private readonly IAiClient _ai;

        public HostPluginContext(MraDatabase db, IAiClient ai)
        {
            _db = db;
            _ai = ai;
        }

        public async Task<string> CompletePromptAsync(
            string prompt,
            string systemPrompt = "",
            string? providerProfileId = null,
            CancellationToken ct = default)
        {
            var profiles = await _db.GetProviderProfilesAsync(ct);
            var target = !string.IsNullOrWhiteSpace(providerProfileId)
                ? profiles.FirstOrDefault(p => p.Id == providerProfileId)
                : profiles.FirstOrDefault(p => p.IsDefault) ?? profiles.FirstOrDefault();

            if (target is null)
                throw new InvalidOperationException("No AI provider profile configured. Add a local or online model in Settings.");

            return await _ai.CompleteAsync(target, [("user", prompt)], systemPrompt, ct);
        }

        public Task<string?> GetSettingAsync(string pluginId, string key, CancellationToken ct = default) =>
            _db.GetSettingAsync($"plugin.cfg.{pluginId}.{key}", ct);

        public Task SetSettingAsync(string pluginId, string key, string value, CancellationToken ct = default) =>
            _db.SetSettingAsync($"plugin.cfg.{pluginId}.{key}", value, ct);
    }
}
