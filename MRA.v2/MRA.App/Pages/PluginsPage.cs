using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Errors;
using MRA.Core.Plugins;

namespace MRA.App.Pages;

/// <summary>
/// Clean Plugin Marketplace and Manager with version tracking, resource impact notices,
/// and clear How-to-use instructions for every plugin.
/// </summary>
public sealed class PluginsPage : ContentPage
{
    private readonly PluginHost _pluginHost;
    private readonly IBackgroundActivityManager _bg;
    private readonly LocalizationService _loc;

    private readonly VerticalStackLayout _pluginList = new() { Spacing = 10 };
    private readonly Label _titleLabel = new() { FontSize = 20, FontAttributes = FontAttributes.Bold };
    private readonly Label _subtitleLabel = new() { FontSize = 13 };
    private readonly Border _resourceWarningBanner = new() { IsVisible = false, StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12, 8) };
    private readonly Label _resourceWarningLabel = new() { FontSize = 12 };
    private readonly Label _statusLabel = new() { FontSize = 12 };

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
        _resourceWarningBanner.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
        _resourceWarningBanner.SetDynamicResource(Border.StrokeProperty, "WarningColor");
        _resourceWarningLabel.SetDynamicResource(Label.TextColorProperty, "WarningColor");
        _resourceWarningBanner.Content = _resourceWarningLabel;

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
                    _resourceWarningBanner,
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
        _subtitleLabel.Text = "Standalone core ships lean with 0 plugins. Install only what you need to keep RAM & CPU usage minimal.";
        RebuildList();
    }

    private void RebuildList()
    {
        _pluginList.Children.Clear();

        var enabledCount = _pluginHost.GetAllPlugins().Count(p => p.IsEnabled);
        _resourceWarningBanner.IsVisible = enabledCount >= 4;
        if (_resourceWarningBanner.IsVisible)
            _resourceWarningLabel.Text = $"Resource Notice: {enabledCount} plugins are currently enabled. Disabling unused plugins (especially WebView-based ones) keeps startup and UI snappier on lower-end devices.";

        foreach (var catalogItem in PluginHost.OfficialCatalog)
        {
            var isInstalled = _pluginHost.IsCatalogItemInstalled(catalogItem);
            var installedEntry = _pluginHost.GetAllPlugins()
                .FirstOrDefault(p => p.Plugin.Manifest.Id.Equals(catalogItem.Id, StringComparison.OrdinalIgnoreCase));

            var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 1, Padding = new Thickness(12, 10) };
            card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
            card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

            var header = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };

            var installedVer = installedEntry?.Plugin.Manifest.Version;
            var hasPluginUpdate = isInstalled && installedVer is not null && !string.Equals(installedVer, catalogItem.Version, StringComparison.OrdinalIgnoreCase);
            var verText = isInstalled ? $"v{installedVer}" : $"v{catalogItem.Version}";

            var nameLbl = new Label
            {
                Text = $"{catalogItem.IconGlyph}  {catalogItem.Name}  ({verText})",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
                VerticalOptions = LayoutOptions.Center
            };
            header.Add(nameLbl, 0, 0);

            if (isInstalled && installedEntry is not null)
            {
                var controls = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };
                if (hasPluginUpdate)
                {
                    var updBtn = new Button { Text = $"Update → v{catalogItem.Version}", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                    updBtn.Clicked += async (_, _) => await InstallPluginAsync(catalogItem);
                    controls.Children.Add(updBtn);
                }

                var toggle = new Microsoft.Maui.Controls.Switch { IsToggled = installedEntry.IsEnabled };
                toggle.Toggled += async (_, e) =>
                {
                    if (e.Value != installedEntry.IsEnabled)
                        await _pluginHost.SetEnabledAsync(installedEntry.Plugin.Manifest.Id, e.Value);
                };

                var uninstallBtn = new Button { Text = "Remove", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                uninstallBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                uninstallBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
                uninstallBtn.Clicked += async (_, _) =>
                {
                    await _pluginHost.UninstallAsync(catalogItem.DllFileName);
                    _statusLabel.Text = $"Removed {catalogItem.Name}.";
                };

                controls.Children.Add(toggle);
                controls.Children.Add(uninstallBtn);
                header.Add(controls, 1, 0);
            }
            else
            {
                var installBtn = new Button { Text = "Install", FontSize = 12, Padding = new Thickness(12, 5), CornerRadius = 8 };
                installBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                installBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
                installBtn.Clicked += async (_, _) => await InstallPluginAsync(catalogItem);
                header.Add(installBtn, 1, 0);
            }

            var descLbl = new Label { Text = catalogItem.Description, FontSize = 12 };
            descLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

            var metaLbl = new Label
            {
                Text = $"How to use: {catalogItem.HowToUse}   ·   Resource impact: {catalogItem.ResourceImpact}",
                FontSize = 11
            };
            metaLbl.SetDynamicResource(Label.TextColorProperty, "AccentColor");

            card.Content = new VerticalStackLayout { Spacing = 4, Children = { header, descLbl, metaLbl } };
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

            _statusLabel.Text = ok ? $"✓ {msg}" : msg;
            if (!ok) await DisplayAlertAsync("Plugin Install", msg, _loc["Common_Close"]);
        }
        catch (Exception ex)
        {
            var friendly = FriendlyErrorHelper.FormatNetworkOrSearchError(ex);
            _statusLabel.Text = friendly;
            await DisplayAlertAsync(_loc["Common_Error"], friendly, _loc["Common_Close"]);
        }
    }
}
