using MRA.App.Pages;
using MRA.App.Services;

namespace MRA.App;

/// <summary>
/// Clean, responsive navigation shell: bottom tab bar on Android, collapsible flyout/tabs on Windows,
/// dynamically localized with full RTL support.
/// </summary>
public sealed class AppShell : Shell
{
    private readonly LocalizationService _loc;
    private readonly ShellContent _chatTab;
    private readonly ShellContent _docsTab;
    private readonly ShellContent _pluginsTab;
    private readonly ShellContent _settingsTab;

    public AppShell(
        LocalizationService loc,
        ChatPage chatPage,
        DocumentsPage docsPage,
        PluginsPage pluginsPage,
        SettingsPage settingsPage)
    {
        _loc = loc;
        FlyoutBehavior = DeviceInfo.Idiom == DeviceIdiom.Desktop
            ? FlyoutBehavior.Flyout
            : FlyoutBehavior.Disabled;

        _chatTab = new ShellContent { Route = "chat", Content = chatPage };
        _docsTab = new ShellContent { Route = "documents", Content = docsPage };
        _pluginsTab = new ShellContent { Route = "plugins", Content = pluginsPage };
        _settingsTab = new ShellContent { Route = "settings", Content = settingsPage };

        var tabBar = new TabBar();
        tabBar.Items.Add(_chatTab);
        tabBar.Items.Add(_docsTab);
        tabBar.Items.Add(_pluginsTab);
        tabBar.Items.Add(_settingsTab);
        Items.Add(tabBar);

        ApplyLocalization();
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["App_Title"];
        _chatTab.Title = _loc["Nav_Chat"];
        _docsTab.Title = _loc["Nav_Documents"];
        _pluginsTab.Title = _loc["Nav_Plugins"];
        _settingsTab.Title = _loc["Nav_Settings"];
    }
}
