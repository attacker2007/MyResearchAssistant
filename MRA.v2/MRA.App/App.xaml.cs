using MRA.App.Services;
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
    private readonly AppShell _shell;

    public App(
        AppStateService state,
        ThemeService theme,
        PluginHost plugins,
        LocalizationService loc,
        MraDatabase db,
        AppShell shell)
    {
        InitializeComponent();
        _state = state;
        _theme = theme;
        _plugins = plugins;
        _loc = loc;
        _db = db;
        _shell = shell;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _ = BootstrapAsync();
        return new Window(_shell);
    }

    private async Task BootstrapAsync()
    {
        var savedLang = await _db.GetSettingAsync("app.language");
        if (!string.IsNullOrWhiteSpace(savedLang))
            _loc.SetCulture(savedLang);

        await _plugins.RestoreSavedStateAsync();
        await _theme.RestoreSavedThemeAsync();
        await _state.InitializeAsync();
    }
}
