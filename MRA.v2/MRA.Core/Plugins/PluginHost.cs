using System.Runtime.Loader;
using MRA.Core.AI;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.Core.Plugins;

public sealed class RegisteredPluginInfo
{
    public required IMraPlugin Plugin { get; init; }
    public string? AssemblyFilePath { get; init; }
    public bool IsEnabled { get; set; }
    public bool IsInitialized { get; set; }
}

public sealed record PluginCatalogItem(
    string Id,
    string Name,
    string Description,
    string IconGlyph,
    PluginCategory Category,
    string DllFileName,
    string DownloadUrl,
    string Version = "2.7.0",
    string ResourceImpact = "Low",
    string HowToUse = ""
);

/// <summary>
/// Lightweight plugin host: loads only user-installed external .dll plugins on demand.
/// Supports runtime Install (download from GitHub Releases), Enable/Disable, and Uninstall.
/// </summary>
public sealed class PluginHost
{
    private readonly MraDatabase _db;
    private readonly IAiClient _ai;
    private readonly HttpClient _http;
    private readonly Dictionary<string, RegisteredPluginInfo> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AssemblyLoadContext> _contexts = new(StringComparer.OrdinalIgnoreCase);
    private readonly IPluginContext _context;

    public string PluginsDirectory { get; set; } = string.Empty;
    public event Action? PluginsChanged;

    public Task<string?> GetPluginSettingAsync(string pluginId, string key, CancellationToken ct = default)
        => _context.GetSettingAsync(pluginId, key, ct);

    public Task SetPluginSettingAsync(string pluginId, string key, string value, CancellationToken ct = default)
        => _context.SetSettingAsync(pluginId, key, value, ct);

    public const string DefaultReleaseBaseUrl = "https://github.com/attacker2007/MyResearchAssistant/releases/latest/download";

    public static IReadOnlyList<PluginCatalogItem> OfficialCatalog { get; } =
    [
        new("mra.plugin.themes", "Extra Themes Pack",
            "Curated reading palettes: Sepia Academic, Midnight OLED, Forest Focus, Solarized Paper, High Contrast.",
            "◐", PluginCategory.Theme, "MRA.Plugin.Themes.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.Themes.dll",
            "2.7.0", "Low", "Open Settings → Theme dropdown (or tap Open) to switch palettes."),
        new("mra.plugin.multiai", "Multi-AI Arena & Ensemble",
            "Query 2+ local/online models in parallel, compare side-by-side, and synthesize consensus.",
            "⊞", PluginCategory.MultiAi, "MRA.Plugin.MultiAi.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.MultiAi.dll",
            "2.7.0", "Medium (2–3x API calls)", "In Chat, type a prompt and tap '⊞ Multi-AI' to query your configured models in parallel."),
        new("mra.plugin.deepanalysis", "Deeper Research Analysis",
            "Literature Synthesis Matrix, Contradictions & Research Gaps, Claim-to-Evidence Audit, Peer Review.",
            "◈", PluginCategory.Analysis, "MRA.Plugin.DeepAnalysis.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.DeepAnalysis.dll",
            "2.7.0", "Low", "Attach documents in Chat, then tap '◈ Deep Analysis' in the Chat toolbar."),
        new("mra.plugin.mindmaps", "Mind Maps & Diagrams",
            "Generate interactive Mermaid mind maps, methodology flowcharts, concept graphs, and timelines.",
            "❖", PluginCategory.Visualization, "MRA.Plugin.MindMaps.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.MindMaps.dll",
            "2.7.0", "Medium (WebView)", "In Chat, tap '❖ Diagram' — automatically visualizes your current chat & attached papers."),
        new("mra.plugin.refmanagers", "Reference Managers (Zotero / Mendeley / BibTeX)",
            "Sync Zotero (Local or Web API), Mendeley API, or import .bib / .ris libraries straight into Documents.",
            "▤", PluginCategory.ResearchTool, "MRA.Plugin.ReferenceManagers.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.ReferenceManagers.dll",
            "2.7.0", "Low", "Tap 'Sign In' here for Zotero Web/Mendeley, or use Documents → '▤ Ref Manager'."),
        new("mra.plugin.pdfreader", "PDF Reader, Annotator & Online Saver",
            "Render actual PDF files visually, save page highlights & annotations, and download online PDFs.",
            "◫", PluginCategory.ResearchTool, "MRA.Plugin.PdfReader.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.PdfReader.dll",
            "2.7.0", "Medium (WebView)", "Tap 'Open' on any document in Documents, click an attached doc chip in Chat, or tap Open here."),
        new("mra.plugin.webviewer", "Webpage Renderer & Preview",
            "Preview online papers, DOIs, and web pages right inside MRA with an integrated WebView.",
            "◎", PluginCategory.ResearchTool, "MRA.Plugin.WebViewer.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.WebViewer.dll",
            "2.7.0", "Medium (WebView)", "In Documents → Online Search, tap '◎ Preview' on any paper, or tap Open here for any URL."),
        new("mra.plugin.researchtools", "Research Companion Pack",
            "Citation Snowballing, Hypothesis & Evidence Board, Active Recall Flashcards, Natural Voice Briefs & Podcast.",
            "✦", PluginCategory.ResearchTool, "MRA.Plugin.ResearchTools.dll", $"{DefaultReleaseBaseUrl}/MRA.Plugin.ResearchTools.dll",
            "2.7.0", "Low", "In Chat, tap '✦ Tools' — uses your open chat & attached docs with the built-in Audio Player.")
    ];

    public PluginHost(MraDatabase db, IAiClient ai, HttpClient http)
    {
        _db = db;
        _ai = ai;
        _http = http;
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

    public int DiscoverExternalPlugins(string pluginsDirectory)
    {
        PluginsDirectory = pluginsDirectory;
        if (!Directory.Exists(pluginsDirectory)) return 0;
        int loaded = 0;

        foreach (var dll in Directory.EnumerateFiles(pluginsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            loaded += LoadPluginAssembly(dll);
        }
        return loaded;
    }

    public int LoadPluginAssembly(string dllPath)
    {
        int loaded = 0;
        try
        {
            var fullPath = Path.GetFullPath(dllPath);
            var key = Path.GetFileNameWithoutExtension(fullPath);
            if (_contexts.TryGetValue(key, out var oldAlc))
            {
                oldAlc.Unload();
                _contexts.Remove(key);
            }

            var alc = new AssemblyLoadContext($"MRA_Plugin_{key}_{Guid.NewGuid():N}", isCollectible: true);
            // Load from byte array so the file isn't locked on Windows (enables clean Uninstall!)
            var bytes = File.ReadAllBytes(fullPath);
            using var ms = new MemoryStream(bytes);
            var asm = alc.LoadFromStream(ms);

            foreach (var type in asm.GetTypes().Where(t => !t.IsAbstract && typeof(IMraPlugin).IsAssignableFrom(t)))
            {
                if (Activator.CreateInstance(type) is IMraPlugin instance)
                {
                    _plugins[instance.Manifest.Id] = new RegisteredPluginInfo
                    {
                        Plugin = instance,
                        AssemblyFilePath = fullPath,
                        IsEnabled = false,
                        IsInitialized = false
                    };
                    loaded++;
                }
            }

            if (loaded > 0) _contexts[key] = alc;
            else alc.Unload();
        }
        catch
        {
            // Skip invalid or incompatible assemblies cleanly
        }
        return loaded;
    }

    public async Task<(bool Ok, string Message)> InstallFromCatalogAsync(
        PluginCatalogItem item,
        IProgress<(double Progress, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(PluginsDirectory))
            return (false, "Plugins directory is not configured.");

        try
        {
            Directory.CreateDirectory(PluginsDirectory);
            progress?.Report((0.2, $"Downloading {item.Name}..."));

            using var resp = await _http.GetAsync(item.DownloadUrl, ct);
            if (!resp.IsSuccessStatusCode)
                return (false, $"Could not download {item.Name} (HTTP {(int)resp.StatusCode}). Ensure you are online and the release asset exists.");

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);

            // Verify SHA-256 against release checksums.sha256 when available
            await VerifyPluginSha256Async(bytes, item.DllFileName, ct);

            var targetPath = Path.Combine(PluginsDirectory, item.DllFileName);
            await File.WriteAllBytesAsync(targetPath, bytes, ct);

            progress?.Report((0.75, $"Loading {item.Name}..."));
            var count = LoadPluginAssembly(targetPath);
            if (count == 0)
            {
                try { File.Delete(targetPath); } catch { }
                return (false, $"Downloaded file for {item.Name} did not contain a valid MRA plugin.");
            }

            // Enable all plugins inside the installed DLL
            foreach (var p in _plugins.Values.Where(x => string.Equals(x.AssemblyFilePath, Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase)).ToList())
                await SetEnabledAsync(p.Plugin.Manifest.Id, true, ct);

            progress?.Report((1.0, $"{item.Name} installed."));
            PluginsChanged?.Invoke();
            return (true, $"{item.Name} installed and enabled.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to install {item.Name}: {ex.Message}");
        }
    }

    private async Task VerifyPluginSha256Async(byte[] dllBytes, string dllFileName, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync($"{DefaultReleaseBaseUrl}/checksums.sha256", ct);
            if (!resp.IsSuccessStatusCode) return;
            var manifest = await resp.Content.ReadAsStringAsync(ct);
            var expected = Updates.AppUpdateService.ParseExpectedHash(manifest, dllFileName);
            if (string.IsNullOrWhiteSpace(expected)) return;

            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dllBytes));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"SHA-256 integrity verification failed for {dllFileName}. Refusing to load unverified plugin binary.");
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            // Best-effort when checksums.sha256 is not present on older releases
        }
    }

    public async Task<bool> UninstallAsync(string dllFileName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(PluginsDirectory)) return false;
        var targetPath = Path.GetFullPath(Path.Combine(PluginsDirectory, dllFileName));

        var matching = _plugins.Values
            .Where(p => string.Equals(p.AssemblyFilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var entry in matching)
        {
            if (entry.IsInitialized)
                await entry.Plugin.ShutdownAsync(ct);
            _plugins.Remove(entry.Plugin.Manifest.Id);
            await _db.SetSettingAsync($"plugin.enabled.{entry.Plugin.Manifest.Id}", "false", ct);
        }

        var key = Path.GetFileNameWithoutExtension(targetPath);
        if (_contexts.TryGetValue(key, out var alc))
        {
            alc.Unload();
            _contexts.Remove(key);
        }

        try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
        PluginsChanged?.Invoke();
        return true;
    }

    public bool IsCatalogItemInstalled(PluginCatalogItem item)
    {
        if (string.IsNullOrWhiteSpace(PluginsDirectory)) return false;
        var path = Path.GetFullPath(Path.Combine(PluginsDirectory, item.DllFileName));
        return _plugins.Values.Any(p => string.Equals(p.AssemblyFilePath, path, StringComparison.OrdinalIgnoreCase))
               || _plugins.ContainsKey(item.Id);
    }

    public async Task RestoreSavedStateAsync(CancellationToken ct = default)
    {
        foreach (var entry in _plugins.Values.ToList())
        {
            var saved = await _db.GetSettingAsync($"plugin.enabled.{entry.Plugin.Manifest.Id}", ct);
            if (string.Equals(saved, "true", StringComparison.OrdinalIgnoreCase))
                await SetEnabledAsync(entry.Plugin.Manifest.Id, true, ct);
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

            var validation = Errors.FriendlyErrorHelper.ValidateProfileBeforeRequest(target);
            if (validation is not null)
                throw new InvalidOperationException(validation);

            return await _ai.CompleteAsync(target!, [("user", prompt)], systemPrompt, ct);
        }

        public Task<string?> GetSettingAsync(string pluginId, string key, CancellationToken ct = default) =>
            _db.GetSettingAsync($"plugin.cfg.{pluginId}.{key}", ct);

        public Task SetSettingAsync(string pluginId, string key, string value, CancellationToken ct = default) =>
            _db.SetSettingAsync($"plugin.cfg.{pluginId}.{key}", value, ct);
    }
}
