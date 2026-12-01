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
/// On-Demand Plugin Marketplace: standalone app ships with 0 plugins installed;
/// users install, enable/disable, run, or uninstall tiny plugin DLLs on demand.
/// </summary>
public sealed class PluginsPage : ContentPage
{
    private readonly PluginHost _pluginHost;
    private readonly MraDatabase _db;
    private readonly IBackgroundActivityManager _bg;
    private readonly AppStateService _state;
    private readonly LocalizationService _loc;

    private readonly VerticalStackLayout _pluginList = new() { Spacing = 10 };
    private readonly Label _titleLabel = new() { FontSize = 20, FontAttributes = FontAttributes.Bold };
    private readonly Label _subtitleLabel = new() { FontSize = 13 };
    private readonly Label _statusLabel = new() { FontSize = 12 };
    private readonly Editor _outputBox = new() { HeightRequest = 220, IsReadOnly = true, IsVisible = false };

    public PluginsPage(
        PluginHost pluginHost,
        MraDatabase db,
        IBackgroundActivityManager bg,
        AppStateService state,
        LocalizationService loc)
    {
        _pluginHost = pluginHost;
        _db = db;
        _bg = bg;
        _state = state;
        _loc = loc;

        _subtitleLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _statusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 12,
                Children =
                {
                    _titleLabel,
                    _subtitleLabel,
                    new BackgroundActivityBanner(_bg, _loc),
                    _statusLabel,
                    _pluginList,
                    _outputBox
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
        _subtitleLabel.Text = "Standalone core ships with zero plugins installed. Download only what you need.";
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

            var nameLbl = new Label { Text = $"{catalogItem.IconGlyph}  {catalogItem.Name}", FontSize = 15, FontAttributes = FontAttributes.Bold };
            header.Add(nameLbl, 0, 0);

            if (isInstalled && installedEntry is not null)
            {
                var toggle = new Switch { IsToggled = installedEntry.IsEnabled };
                toggle.Toggled += async (_, e) =>
                {
                    if (e.Value != installedEntry.IsEnabled)
                        await _pluginHost.SetEnabledAsync(installedEntry.Plugin.Manifest.Id, e.Value);
                };
                header.Add(toggle, 1, 0);
            }
            else
            {
                var installBtn = new Button { Text = "Install", FontSize = 12, Padding = new Thickness(12, 6) };
                installBtn.Clicked += async (_, _) => await InstallPluginAsync(catalogItem);
                header.Add(installBtn, 1, 0);
            }

            var descLbl = new Label { Text = catalogItem.Description, FontSize = 12 };
            descLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

            var body = new VerticalStackLayout { Spacing = 6, Children = { header, descLbl } };

            if (isInstalled && installedEntry is not null)
            {
                var btnRow = new HorizontalStackLayout { Spacing = 8 };
                if (installedEntry.IsEnabled && installedEntry.Plugin is not IThemePlugin)
                {
                    var runBtn = new Button { Text = $"{_loc["Plugins_Run"]}", FontSize = 12, Padding = new Thickness(10, 6) };
                    runBtn.Clicked += async (_, _) => await RunPluginAsync(installedEntry.Plugin);
                    btnRow.Children.Add(runBtn);
                }

                var uninstallBtn = new Button { Text = "Uninstall", FontSize = 12, Padding = new Thickness(10, 6) };
                uninstallBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                uninstallBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
                uninstallBtn.Clicked += async (_, _) =>
                {
                    await _pluginHost.UninstallAsync(catalogItem.DllFileName);
                    _statusLabel.Text = $"Uninstalled {catalogItem.Name}.";
                };
                btnRow.Children.Add(uninstallBtn);
                body.Children.Add(btnRow);
            }

            card.Content = body;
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

    private async Task RunPluginAsync(IMraPlugin plugin)
    {
        var docs = await Task.Run(() => _db.GetDocumentsByIdsAsync(_state.ActiveSession.AttachedDocumentIds));
        var inputs = docs.Select(d => new PluginDocumentInput(d.Id, d.Title, d.Authors, d.Year,
            string.IsNullOrWhiteSpace(d.FullText) ? d.Abstract : d.FullText, d.Doi, d.SourceUrl)).ToList();

        try
        {
            string output = "";
            if (plugin is IAnalysisPlugin analysis)
            {
                var choice = await DisplayActionSheetAsync(analysis.Manifest.FallbackName, _loc["Common_Close"], null,
                    analysis.Actions.Select(a => a.FallbackTitle).ToArray());
                var action = analysis.Actions.FirstOrDefault(a => a.FallbackTitle == choice);
                if (action is null) return;

                var res = await _bg.EnqueueAsync(action.FallbackTitle, "Plugin",
                    (_, ct) => analysis.ExecuteAnalysisAsync(action.ActionId, inputs, ct: ct));
                output = res.Success ? res.ContentMarkdown : $"⚠️ {res.ErrorMessage}";
            }
            else if (plugin is IVisualizationPlugin viz)
            {
                var choice = await DisplayActionSheetAsync(viz.Manifest.FallbackName, _loc["Common_Close"], null,
                    viz.DiagramTypes.Select(d => d.FallbackTitle).ToArray());
                var diag = viz.DiagramTypes.FirstOrDefault(d => d.FallbackTitle == choice);
                if (diag is null) return;

                var res = await _bg.EnqueueAsync(diag.FallbackTitle, "Plugin",
                    (_, ct) => viz.GenerateDiagramAsync(diag.ActionId, inputs, ct: ct));
                output = res.Success ? $"```mermaid\n{res.DiagramCode}\n```" : $"⚠️ {res.ErrorMessage}";
            }
            else if (plugin is IMultiAiPlugin multiAi)
            {
                var profiles = await Task.Run(() => _db.GetProviderProfilesAsync());
                var targets = profiles.Take(3).Select(p => (p.Id, $"{p.Name} ({p.Model})")).ToList();
                var prompt = await DisplayPromptAsync("Multi-AI Arena", "Enter prompt to run across your configured models:");
                if (string.IsNullOrWhiteSpace(prompt)) return;

                var res = await _bg.EnqueueAsync("Multi-AI Arena", "Plugin",
                    (_, ct) => multiAi.QueryMultipleAsync(prompt, "Be concise and cite evidence.", targets, true, ct: ct));

                output = string.Join("\n\n---\n\n", res.Responses.Select(r => $"### {r.DisplayName} ({r.Duration.TotalSeconds:F1}s)\n{(r.Success ? r.Content : r.ErrorMessage)}"));
                if (!string.IsNullOrWhiteSpace(res.SynthesizedAnswer))
                    output = $"## Consensus Synthesis\n{res.SynthesizedAnswer}\n\n---\n\n{output}";
            }
            else if (plugin is IResearchToolPlugin tool)
            {
                var choice = await DisplayActionSheetAsync(tool.Manifest.FallbackName, _loc["Common_Close"], null,
                    tool.Tools.Select(t => t.FallbackTitle).ToArray());
                var selected = tool.Tools.FirstOrDefault(t => t.FallbackTitle == choice);
                if (selected is null) return;

                string? extraInput = null;
                if (!selected.RequiresDocuments || selected.ActionId is "read_pdf" or "add_annotation")
                    extraInput = await DisplayPromptAsync(selected.FallbackTitle, selected.FallbackDescription);

                var res = await _bg.EnqueueAsync(selected.FallbackTitle, "Plugin",
                    (_, ct) => tool.RunToolAsync(selected.ActionId, inputs, extraInput, ct));
                output = res.Success ? res.ContentMarkdown : $"⚠️ {res.ErrorMessage}";

                if (res.Success && selected.ActionId == "voice_brief")
                    _ = TextToSpeech.Default.SpeakAsync(res.ContentMarkdown);
            }

            _outputBox.Text = output;
            _outputBox.IsVisible = !string.IsNullOrWhiteSpace(output);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }
}
