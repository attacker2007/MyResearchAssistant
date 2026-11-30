using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

/// <summary>
/// Optional Plugin Hub: enable/disable plugins dynamically and launch active plugin capabilities.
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
    private readonly Editor _outputBox = new() { HeightRequest = 200, IsReadOnly = true, IsVisible = false };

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
        _subtitleLabel.Text = _loc["Plugins_Subtitle"];
        RebuildList();
    }

    private void RebuildList()
    {
        _pluginList.Children.Clear();
        foreach (var entry in _pluginHost.GetAllPlugins())
        {
            var m = entry.Plugin.Manifest;
            var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 1, Padding = new Thickness(14) };
            card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
            card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

            var header = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };

            var nameLbl = new Label { Text = $"{m.IconGlyph}  {m.FallbackName}", FontSize = 15, FontAttributes = FontAttributes.Bold };
            var toggle = new Switch { IsToggled = entry.IsEnabled };
            toggle.Toggled += async (_, e) =>
            {
                if (e.Value != entry.IsEnabled)
                    await _pluginHost.SetEnabledAsync(m.Id, e.Value);
            };

            header.Add(nameLbl, 0, 0);
            header.Add(toggle, 1, 0);

            var descLbl = new Label { Text = m.FallbackDescription, FontSize = 12 };
            descLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

            var body = new VerticalStackLayout { Spacing = 6, Children = { header, descLbl } };

            if (entry.IsEnabled && entry.Plugin is not IThemePlugin)
            {
                var runBtn = new Button
                {
                    Text = $"{_loc["Plugins_Run"]} {m.FallbackName}",
                    FontSize = 12,
                    Padding = new Thickness(10, 6),
                    HorizontalOptions = LayoutOptions.Start
                };
                runBtn.Clicked += async (_, _) => await RunPluginAsync(entry.Plugin);
                body.Children.Add(runBtn);
            }

            card.Content = body;
            _pluginList.Children.Add(card);
        }
    }

    private async Task RunPluginAsync(IMraPlugin plugin)
    {
        var docs = await _db.GetDocumentsByIdsAsync(_state.ActiveSession.AttachedDocumentIds);
        var inputs = docs.Select(d => new PluginDocumentInput(d.Id, d.Title, d.Authors, d.Year,
            string.IsNullOrWhiteSpace(d.FullText) ? d.Abstract : d.FullText, d.Doi, d.SourceUrl)).ToList();

        try
        {
            string output = "";
            if (plugin is IAnalysisPlugin analysis)
            {
                var res = await _bg.EnqueueAsync(analysis.Manifest.FallbackName, "Plugin",
                    (_, ct) => analysis.ExecuteAnalysisAsync(analysis.Actions[0].ActionId, inputs, ct: ct));
                output = res.Success ? res.ContentMarkdown : $"Error: {res.ErrorMessage}";
            }
            else if (plugin is IVisualizationPlugin viz)
            {
                var res = await _bg.EnqueueAsync(viz.Manifest.FallbackName, "Plugin",
                    (_, ct) => viz.GenerateDiagramAsync(viz.DiagramTypes[0].ActionId, inputs, ct: ct));
                output = res.Success ? $"```mermaid\n{res.DiagramCode}\n```" : $"Error: {res.ErrorMessage}";
            }
            else if (plugin is IMultiAiPlugin multiAi)
            {
                var profiles = await _db.GetProviderProfilesAsync();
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
                var res = await _bg.EnqueueAsync(tool.Manifest.FallbackName, "Plugin",
                    (_, ct) => tool.RunToolAsync(tool.Tools[0].ActionId, inputs, ct: ct));
                output = res.Success ? res.ContentMarkdown : $"Error: {res.ErrorMessage}";

                if (res.Success && tool.Manifest.Id == "mra.plugin.voicebriefs")
                {
                    _ = TextToSpeech.Default.SpeakAsync(res.ContentMarkdown);
                }
            }

            _outputBox.Text = output;
            _outputBox.IsVisible = !string.IsNullOrWhiteSpace(output);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], ex.Message, _loc["Common_Close"]);
        }
    }
}
