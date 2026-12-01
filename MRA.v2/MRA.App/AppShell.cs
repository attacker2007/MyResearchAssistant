using MRA.App.Pages;
using MRA.App.Services;

namespace MRA.App;

/// <summary>
/// Clean, professional navigation shell with monochrome icons:
/// - Windows Desktop: locked left sidebar (Chat, Documents, Plugins, Settings)
/// - Android Mobile: bottom TabBar
/// </summary>
public sealed class AppShell : Shell
{
    private readonly LocalizationService _loc;
    private readonly ShellContent _chatTab;
    private readonly ShellContent _docsTab;
    private readonly ShellContent _pluginsTab;
    private readonly ShellContent _settingsTab;
    private readonly FlyoutItem? _chatFlyout;
    private readonly FlyoutItem? _docsFlyout;
    private readonly FlyoutItem? _pluginsFlyout;
    private readonly FlyoutItem? _settingsFlyout;

    public AppShell(
        LocalizationService loc,
        ChatPage chatPage,
        DocumentsPage docsPage,
        PluginsPage pluginsPage,
        SettingsPage settingsPage)
    {
        _loc = loc;

        _chatTab = new ShellContent { Route = "chat", Content = chatPage };
        _docsTab = new ShellContent { Route = "documents", Content = docsPage };
        _pluginsTab = new ShellContent { Route = "plugins", Content = pluginsPage };
        _settingsTab = new ShellContent { Route = "settings", Content = settingsPage };

        if (DeviceInfo.Idiom == DeviceIdiom.Desktop)
        {
            // Collapsible sidebar so desktop users can hide/show it anytime via the top-left ☰ button
            FlyoutBehavior = FlyoutBehavior.Flyout;
            FlyoutWidth = 196;

            _chatFlyout = new FlyoutItem { Route = "flyout_chat" };
            _chatFlyout.Items.Add(_chatTab);
            _docsFlyout = new FlyoutItem { Route = "flyout_docs" };
            _docsFlyout.Items.Add(_docsTab);
            _pluginsFlyout = new FlyoutItem { Route = "flyout_plugins" };
            _pluginsFlyout.Items.Add(_pluginsTab);
            _settingsFlyout = new FlyoutItem { Route = "flyout_settings" };
            _settingsFlyout.Items.Add(_settingsTab);

            Items.Add(_chatFlyout);
            Items.Add(_docsFlyout);
            Items.Add(_pluginsFlyout);
            Items.Add(_settingsFlyout);
        }
        else
        {
            FlyoutBehavior = FlyoutBehavior.Disabled;
            var tabBar = new TabBar();
            tabBar.Items.Add(_chatTab);
            tabBar.Items.Add(_docsTab);
            tabBar.Items.Add(_pluginsTab);
            tabBar.Items.Add(_settingsTab);
            Items.Add(tabBar);
        }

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

        if (_chatFlyout is not null) _chatFlyout.Title = $"▸  {_loc["Nav_Chat"]}";
        if (_docsFlyout is not null) _docsFlyout.Title = $"◫  {_loc["Nav_Documents"]}";
        if (_pluginsFlyout is not null) _pluginsFlyout.Title = $"⊞  {_loc["Nav_Plugins"]}";
        if (_settingsFlyout is not null) _settingsFlyout.Title = $"≡  {_loc["Nav_Settings"]}";
    }
}
