using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Errors;
using MRA.Core.Plugins;

namespace MRA.App.Pages;

/// <summary>
/// Clean Plugin Marketplace and Manager.
/// Plugins are installed/toggled here and integrate directly into Chat, Documents, and Settings.
/// </summary>
public sealed class PluginsPage : ContentPage
{
    private readonly PluginHost _pluginHost;
    private readonly IBackgroundActivityManager _bg;
    private readonly LocalizationService _loc;

    private readonly VerticalStackLayout _pluginList = new() { Spacing = 10 };
    private readonly Label _titleLabel = new() { FontSize = 20, FontAttributes = FontAttributes.Bold };
    private readonly Label _subtitleLabel = new() { FontSize = 13 };
    private readonly Label _statusLabel = new() { FontSize = 12 };

    private static readonly Dictionary<string, string> IntegrationHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mra.plugin.themes"] = "Integrates into: Settings → Theme picker",
        ["mra.plugin.multiai"] = "Integrates into: Chat → ⊞ Multi-AI",
        ["mra.plugin.deepanalysis"] = "Integrates into: Chat → ◈ Deep Analysis",
        ["mra.plugin.mindmaps"] = "Integrates into: Chat → ❖ Diagram viewer",
        ["mra.plugin.refmanagers"] = "Integrates into: Documents → ▤ Ref Manager import",
        ["mra.plugin.pdfreader"] = "Integrates into: Documents & Chat → Visual PDF Reader & Annotator",
        ["mra.plugin.webviewer"] = "Integrates into: Documents → Online → ◎ Preview",
        ["mra.plugin.researchtools"] = "Integrates into: Chat → ✦ Tools"
    };

    public PluginsPage(
        PluginHost pluginHost,
        IBackgroundActivityManager bg,
        LocalizationService loc)
    {
        _pluginHost = pluginHost;
        _bg = bg;
        _loc = loc;

        _subtitleLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _statusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 10,
                MaximumWidthRequest = 860,
                HorizontalOptions = LayoutOptions.Fill,
                Children =
                {
                    _titleLabel,
                    _subtitleLabel,
                    new BackgroundActivityBanner(_bg, _loc),
                    _statusLabel,
                    _pluginList
                }
            }
        };

        _pluginHost.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(RebuildList);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RebuildList();
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Plugins"];
        _titleLabel.Text = _loc["Plugins_Title"];
        _subtitleLabel.Text = "Install only what you need. Enabled plugins appear automatically in Chat, Documents, and Settings.";
        RebuildList();
    }

    private void RebuildList()
    {
        _pluginList.Children.Clear();

        foreach (var catalogItem in PluginHost.OfficialCatalog)
        {
            var isInstalled = _pluginHost.IsCatalogItemInstalled(catalogItem);
            var installedEntry = _pluginHost.GetAllPlugins()
                .FirstOrDefault(p => p.Plugin.Manifest.Id.Equals(catalogItem.Id, StringComparison.OrdinalIgnoreCase));

            var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 1, Padding = new Thickness(14) };
            card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
            card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

            var header = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };

            var nameLbl = new Label { Text = $"{catalogItem.IconGlyph}  {catalogItem.Name}", FontSize = 15, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
            header.Add(nameLbl, 0, 0);

            if (isInstalled && installedEntry is not null)
            {
                var controls = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };
                var toggle = new Switch { IsToggled = installedEntry.IsEnabled };
                toggle.Toggled += async (_, e) =>
                {
                    if (e.Value != installedEntry.IsEnabled)
                        await _pluginHost.SetEnabledAsync(installedEntry.Plugin.Manifest.Id, e.Value);
                };

                var uninstallBtn = new Button { Text = "Uninstall", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                uninstallBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                uninstallBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
                uninstallBtn.Clicked += async (_, _) =>
                {
                    await _pluginHost.UninstallAsync(catalogItem.DllFileName);
                    _statusLabel.Text = $"Uninstalled {catalogItem.Name}.";
                };

                controls.Children.Add(toggle);
                controls.Children.Add(uninstallBtn);
                header.Add(controls, 1, 0);
            }
            else
            {
                var installBtn = new Button { Text = "Install", FontSize = 12, Padding = new Thickness(14, 6), CornerRadius = 8 };
                installBtn.Clicked += async (_, _) => await InstallPluginAsync(catalogItem);
                header.Add(installBtn, 1, 0);
            }

            var descLbl = new Label { Text = catalogItem.Description, FontSize = 12 };
            descLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

            var hintText = IntegrationHints.TryGetValue(catalogItem.Id, out var h) ? h : "";
            var hintLbl = new Label { Text = hintText, FontSize = 11, FontAttributes = FontAttributes.Italic };
            hintLbl.SetDynamicResource(Label.TextColorProperty, "AccentColor");

            card.Content = new VerticalStackLayout { Spacing = 5, Children = { header, descLbl, hintLbl } };
            _pluginList.Children.Add(card);
        }
    }

    private async Task InstallPluginAsync(PluginCatalogItem item)
    {
        try
        {
            var (ok, msg) = await _bg.EnqueueAsync(
                $"Install {item.Name}",
                "Plugin",
                (progress, ct) => _pluginHost.InstallFromCatalogAsync(item, progress, ct));

            _statusLabel.Text = ok ? $"✓ {msg}" : $"⚠️ {msg}";
            if (!ok) await DisplayAlertAsync("Plugin Install", msg, _loc["Common_Close"]);
        }
        catch (Exception ex)
        {
            var friendly = FriendlyErrorHelper.FormatNetworkOrSearchError(ex);
            _statusLabel.Text = $"⚠️ {friendly}";
            await DisplayAlertAsync(_loc["Common_Error"], friendly, _loc["Common_Close"]);
        }
    }
}
