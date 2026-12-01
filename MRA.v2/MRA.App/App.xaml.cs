using MRA.App.Services;
using MRA.Core.Documents;
using MRA.Core.Plugins;
using MRA.Core.Storage;

namespace MRA.App;

public partial class App : Application
{
    private readonly AppStateService _state;
    private readonly ThemeService _theme;
    private readonly PluginHost _plugins;
    private readonly LocalizationService _loc;
    private readonly MraDatabase _db;
    private readonly FolderWatcherService _watcher;
    private readonly AppShell _shell;

    public App(
        AppStateService state,
        ThemeService theme,
        PluginHost plugins,
        LocalizationService loc,
        MraDatabase db,
        FolderWatcherService watcher,
        AppShell shell)
    {
        InitializeComponent();
        _state = state;
        _theme = theme;
        _plugins = plugins;
        _loc = loc;
        _db = db;
        _watcher = watcher;
        _shell = shell;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _ = BootstrapAsync();
        return new Window(_shell);
    }

    private async Task BootstrapAsync()
    {
        try
        {
            var savedLang = await _db.GetSettingAsync("app.language");
            if (!string.IsNullOrWhiteSpace(savedLang))
                _loc.SetCulture(savedLang);
        }
        catch { /* fallback to default locale */ }

        try { await _plugins.RestoreSavedStateAsync(); }
        catch { /* isolate faulty external plugin from blocking startup */ }

        try { await _theme.RestoreSavedThemeAsync(); }
        catch { /* fallback to default dark theme */ }

        try { await _state.InitializeAsync(); }
        catch { /* recover gracefully */ }

        try { await _watcher.StartWatchingSavedFoldersAsync(); }
        catch { /* ignore on platforms without FileSystemWatcher */ }
    }
}
