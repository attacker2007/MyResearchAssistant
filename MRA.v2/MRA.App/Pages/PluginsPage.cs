using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Errors;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

/// <summary>
/// Clean Plugin Marketplace and Manager with version tracking, resource impact notices,
/// unified Sign-In / Configuration for IConfigurablePlugin, and one-click Open integration.
/// </summary>
public sealed class PluginsPage : ContentPage
{
    private readonly PluginHost _pluginHost;
    private readonly MraDatabase _db;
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
        MraDatabase db,
        IBackgroundActivityManager bg,
        LocalizationService loc)
    {
        _pluginHost = pluginHost;
        _db = db;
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

            var cardBody = new VerticalStackLayout { Spacing = 4, Children = { header, descLbl, metaLbl } };

            if (isInstalled && installedEntry is not null && installedEntry.IsEnabled)
            {
                var actionRow = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };

                var openBtn = new Button { Text = "Open →", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6, BorderWidth = 1 };
                openBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                openBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
                openBtn.SetDynamicResource(Button.BorderColorProperty, "BorderColor");
                openBtn.Clicked += async (_, _) => await OpenPluginAsync(installedEntry.Plugin);
                actionRow.Children.Add(openBtn);

                if (installedEntry.Plugin is IConfigurablePlugin cfgPlugin)
                {
                    var cfgBtn = new Button { Text = "Sign In / Configure", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6 };
                    cfgBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                    cfgBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
                    cfgBtn.Clicked += async (_, _) => await OpenPluginConfigAsync(cfgPlugin);
                    actionRow.Children.Add(cfgBtn);

                    var connBadge = new Label { FontSize = 11, VerticalOptions = LayoutOptions.Center };
                    connBadge.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                    actionRow.Children.Add(connBadge);

                    _ = Task.Run(async () =>
                    {
                        var (connected, statusText) = await cfgPlugin.GetConnectionStatusAsync();
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            connBadge.Text = connected ? $"● {statusText}" : $"○ {statusText}";
                            connBadge.SetDynamicResource(Label.TextColorProperty, connected ? "SuccessColor" : "WarningColor");
                        });
                    });
                }

                cardBody.Children.Add(actionRow);
            }

            card.Content = cardBody;
            _pluginList.Children.Add(card);
        }
    }

    private async Task OpenPluginConfigAsync(IConfigurablePlugin cfgPlugin)
    {
        await Navigation.PushModalAsync(new PluginConfigModalPage(
            cfgPlugin,
            key => _pluginHost.GetPluginSettingAsync(cfgPlugin.Manifest.Id, key),
            (key, val) => _pluginHost.SetPluginSettingAsync(cfgPlugin.Manifest.Id, key, val),
            onSaved: () => MainThread.BeginInvokeOnMainThread(RebuildList)));
    }

    private async Task OpenPluginAsync(IMraPlugin plugin)
    {
        // Direct launch for self-contained viewer plugins
        if (plugin.Manifest.Id == "mra.plugin.pdfreader" && plugin is IResearchToolPlugin pdfTool)
        {
            var docs = await Task.Run(() => _db.GetDocumentsMetadataAsync());
            var pdfs = docs.Where(d => (!string.IsNullOrWhiteSpace(d.FilePath) && d.FilePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) || !string.IsNullOrWhiteSpace(d.PdfUrl)).Take(15).ToList();
            if (pdfs.Count == 0)
            {
                await Shell.Current.GoToAsync("//documents");
                return;
            }
            var choice = await DisplayActionSheetAsync("Open PDF in Reader", _loc["Common_Close"], null, pdfs.Select(d => d.Title).ToArray());
            var picked = pdfs.FirstOrDefault(d => d.Title == choice);
            if (picked is null) return;
            var fullDoc = await _db.GetDocumentByIdAsync(picked.Id) ?? picked;
            await Navigation.PushModalAsync(new PdfReaderModalPage(fullDoc, pdfTool));
            return;
        }

        if (plugin.Manifest.Id == "mra.plugin.webviewer")
        {
            var url = await DisplayPromptAsync("Webpage Preview", "Enter a URL or DOI link to preview inside MRA:", placeholder: "https://arxiv.org/abs/...");
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Trim();
            await Navigation.PushModalAsync(new WebPreviewModalPage("Web Preview", url));
            return;
        }

        // Declarative slot routing for all current and future plugins
        var route = plugin.Manifest.PrimarySlot switch
        {
            PluginIntegrationSlot.ThemeProvider => "//settings",
            PluginIntegrationSlot.DocumentsToolbar => "//documents",
            PluginIntegrationSlot.DocumentCardAction => "//documents",
            _ => "//chat"
        };
        await Shell.Current.GoToAsync(route);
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
