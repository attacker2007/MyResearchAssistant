using System.Text.Json;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.AI;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

/// <summary>
/// Organized Plugin Hub with dynamic workspace sub-tabs (Marketplace, Multi-AI Arena,
/// PDF Reader, Web Preview, Reference Managers) so plugins live cleanly in their own
/// dedicated views instead of cluttering Chat.
/// </summary>
public sealed class PluginsPage : ContentPage
{
    private readonly PluginHost _pluginHost;
    private readonly MraDatabase _db;
    private readonly DocumentContextBuilder _contextBuilder;
    private readonly AppStateService _state;
    private readonly ThemeService _theme;
    private readonly IBackgroundActivityManager _bg;
    private readonly LocalizationService _loc;

    private readonly FlexLayout _subTabBar = new() { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row, JustifyContent = FlexJustify.Start, AlignItems = FlexAlignItems.Center };
    private readonly ContentView _subTabHost = new();
    private readonly Label _titleLabel = new() { FontSize = 20, FontAttributes = FontAttributes.Bold };

    // Marketplace controls
    private readonly VerticalStackLayout _pluginList = new() { Spacing = 10 };
    private readonly Label _subtitleLabel = new() { FontSize = 13 };
    private readonly Border _resourceWarningBanner = new() { IsVisible = false, StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12, 8) };
    private readonly Label _resourceWarningLabel = new() { FontSize = 12 };
    private readonly ActivityIndicator _installSpinner = new() { IsRunning = false, IsVisible = false, HeightRequest = 20, WidthRequest = 20 };
    private readonly Label _statusLabel = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };
    private readonly ScrollView _marketplaceView;

    // Multi-AI Arena state
    private readonly Dictionary<string, CheckBox> _multiAiChecks = new();
    private readonly Entry _multiAiPrompt = new() { Placeholder = "Ask a research question to compare across all selected models..." };
    private readonly CheckBox _multiAiIncludeDocsCheck = new() { IsChecked = true };
    private readonly Label _multiAiDocsInfoLbl = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };
    private readonly CheckBox _multiAiConsensusCheck = new() { IsChecked = true };
    private readonly ActivityIndicator _multiAiSpinner = new() { IsRunning = false, IsVisible = false, HeightRequest = 22, WidthRequest = 22 };
    private readonly Label _multiAiStatusLbl = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };
    private readonly VerticalStackLayout _multiAiResultsStack = new() { Spacing = 10 };
    private readonly FlexLayout _multiAiModelsWrap = new() { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row };
    private List<AiProviderProfile> _cachedProfiles = [];

    private string _activeSubTab = "marketplace";

    public PluginsPage(
        PluginHost pluginHost,
        MraDatabase db,
        DocumentContextBuilder contextBuilder,
        AppStateService state,
        ThemeService theme,
        IBackgroundActivityManager bg,
        LocalizationService loc)
    {
        _pluginHost = pluginHost;
        _db = db;
        _contextBuilder = contextBuilder;
        _state = state;
        _theme = theme;
        _bg = bg;
        _loc = loc;

        _subtitleLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _statusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _multiAiDocsInfoLbl.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _multiAiStatusLbl.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _resourceWarningBanner.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
        _resourceWarningBanner.SetDynamicResource(Border.StrokeProperty, "WarningColor");
        _resourceWarningLabel.SetDynamicResource(Label.TextColorProperty, "WarningColor");
        _resourceWarningBanner.Content = _resourceWarningLabel;

        var statusRow = new HorizontalStackLayout { Spacing = 8, Children = { _installSpinner, _statusLabel } };
        _marketplaceView = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(0, 4, 0, 14),
                Spacing = 10,
                MaximumWidthRequest = 920,
                HorizontalOptions = LayoutOptions.Fill,
                Children =
                {
                    _subtitleLabel,
                    _resourceWarningBanner,
                    new BackgroundActivityBanner(_bg, _loc),
                    statusRow,
                    _pluginList
                }
            }
        };

        var root = new Grid
        {
            Padding = new Thickness(14, 10),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            ]
        };
        root.Add(_titleLabel, 0, 0);
        root.Add(_subTabBar, 0, 1);
        root.Add(_subTabHost, 0, 2);
        Content = root;

        _pluginHost.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(RefreshAll);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshAll();
    }

    public void SelectSubTab(string tabId)
    {
        _activeSubTab = tabId;
        RefreshAll();
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Plugins"];
        _titleLabel.Text = _loc["Plugins_Title"];
        _subtitleLabel.Text = "Standalone core ships lean with 0 plugins. Each plugin maintains its own independent version.";
        RefreshAll();
    }

    private void RefreshAll()
    {
        var tabs = new List<(string Id, string Label)> { ("marketplace", "⊞ Marketplace") };

        if (_pluginHost.GetEnabledCapabilities<IMultiAiPlugin>().Count > 0)
            tabs.Add(("multiai", "⊞ Multi-AI Arena"));
        if (_pluginHost.IsEnabled("mra.plugin.pdfreader"))
            tabs.Add(("pdfreader", "◫ PDF Reader"));
        if (_pluginHost.IsEnabled("mra.plugin.webviewer"))
            tabs.Add(("webviewer", "◎ Web Preview"));
        if (_pluginHost.IsEnabled("mra.plugin.refmanagers"))
            tabs.Add(("refmanagers", "▤ References"));

        if (!tabs.Any(t => t.Id == _activeSubTab))
            _activeSubTab = "marketplace";

        _subTabBar.Children.Clear();
        foreach (var (id, label) in tabs)
        {
            var isActive = id == _activeSubTab;
            var btn = new Button
            {
                Text = label,
                FontSize = 12,
                Padding = new Thickness(12, 5),
                CornerRadius = 14,
                Margin = new Thickness(0, 0, 6, 6),
                BorderWidth = 1
            };
            btn.SetDynamicResource(Button.BackgroundColorProperty, isActive ? "PrimaryColor" : "SurfaceColor");
            btn.SetDynamicResource(Button.TextColorProperty, isActive ? "PrimaryTextColor" : "TextPrimaryColor");
            btn.SetDynamicResource(Button.BorderColorProperty, isActive ? "PrimaryColor" : "BorderColor");
            var captured = id;
            btn.Clicked += (_, _) =>
            {
                _activeSubTab = captured;
                RefreshAll();
            };
            _subTabBar.Children.Add(btn);
        }

        switch (_activeSubTab)
        {
            case "multiai":
                _subTabHost.Content = BuildMultiAiWorkspaceView();
                _ = LoadMultiAiWorkspaceStateAsync();
                break;
            case "pdfreader":
                _subTabHost.Content = BuildPdfWorkspaceView();
                break;
            case "webviewer":
                _subTabHost.Content = BuildWebWorkspaceView();
                break;
            case "refmanagers":
                _subTabHost.Content = BuildReferencesWorkspaceView();
                break;
            default:
                RebuildMarketplaceList();
                _subTabHost.Content = _marketplaceView;
                break;
        }
    }

    // ── 1. MARKETPLACE SUB-TAB ────────────────────────────────────────────────
    private void RebuildMarketplaceList()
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
                VerticalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.WordWrap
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
                var actionRow = new FlexLayout { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row, Margin = new Thickness(0, 4, 0, 0) };

                var openBtn = new Button { Text = "Open →", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6, BorderWidth = 1, Margin = new Thickness(0, 0, 8, 4) };
                openBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                openBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
                openBtn.SetDynamicResource(Button.BorderColorProperty, "BorderColor");
                openBtn.Clicked += async (_, _) => await OpenPluginAsync(installedEntry.Plugin);
                actionRow.Children.Add(openBtn);

                if (installedEntry.Plugin is IConfigurablePlugin cfgPlugin)
                {
                    var cfgBtn = new Button { Text = "Sign In / Configure", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6, Margin = new Thickness(0, 0, 8, 4) };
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

    // ── 2. REDESIGNED MULTI-AI ARENA SUB-TAB ──────────────────────────────────
    private View BuildMultiAiWorkspaceView()
    {
        var selectAllBtn = new Button { Text = "Select All", FontSize = 11, Padding = new Thickness(8, 3), CornerRadius = 6 };
        selectAllBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        selectAllBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        selectAllBtn.Clicked += (_, _) => { foreach (var cb in _multiAiChecks.Values) cb.IsChecked = true; };

        var clearBtn = new Button { Text = "Clear", FontSize = 11, Padding = new Thickness(8, 3), CornerRadius = 6 };
        clearBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        clearBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
        clearBtn.Clicked += (_, _) => { foreach (var cb in _multiAiChecks.Values) cb.IsChecked = false; };

        var pickDocsBtn = new Button { Text = "+ Pick Docs / Folder", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 8 };
        pickDocsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        pickDocsBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        pickDocsBtn.Clicked += async (_, _) =>
        {
            var allDocs = await Task.Run(() => _db.GetDocumentsMetadataAsync());
            var allFolders = await Task.Run(() => _db.GetWatchedFoldersAsync());
            var attached = _state.ActiveSession.AttachedDocumentIds.ToHashSet();
            await Navigation.PushModalAsync(new AttachDocumentsModalPage(
                allDocs, allFolders, attached,
                async ids => { await _state.AttachDocumentsAsync(ids); await LoadMultiAiWorkspaceStateAsync(); },
                async id => { await _state.DetachDocumentAsync(id); await LoadMultiAiWorkspaceStateAsync(); }));
        };

        var runBtn = new Button { Text = "⊞ Run Across All Selected Models", FontSize = 13, Padding = new Thickness(14, 8), CornerRadius = 8 };
        runBtn.Clicked += async (_, _) => await ExecuteMultiAiArenaAsync();

        var controlsCard = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 1, Padding = new Thickness(14) };
        controlsCard.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        controlsCard.SetDynamicResource(Border.StrokeProperty, "BorderColor");

        controlsCard.Content = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        new Label { Text = "1. Select Models to Query", FontSize = 13.5, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center },
                        selectAllBtn,
                        clearBtn
                    }
                },
                _multiAiModelsWrap,
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        _multiAiIncludeDocsCheck,
                        _multiAiDocsInfoLbl,
                        pickDocsBtn
                    }
                },
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        _multiAiConsensusCheck,
                        new Label { Text = "Generate consensus synthesis across all answers", FontSize = 12, VerticalOptions = LayoutOptions.Center }
                    }
                },
                _multiAiPrompt,
                new HorizontalStackLayout { Spacing = 10, Children = { runBtn, _multiAiSpinner, _multiAiStatusLbl } }
            }
        };

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Padding = new Thickness(0, 4, 0, 18),
                MaximumWidthRequest = 980,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { controlsCard, _multiAiResultsStack }
            }
        };
    }

    private async Task LoadMultiAiWorkspaceStateAsync()
    {
        _cachedProfiles = await Task.Run(() => _db.GetProviderProfilesAsync());
        var docCount = _state.ActiveSession.AttachedDocumentIds.Count;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _multiAiDocsInfoLbl.Text = docCount > 0
                ? $"Send {docCount} attached document(s) to every model"
                : "No documents attached yet (optional)";

            _multiAiModelsWrap.Children.Clear();
            _multiAiChecks.Clear();

            if (_cachedProfiles.Count == 0)
            {
                _multiAiModelsWrap.Children.Add(new Label { Text = "No AI connectors configured yet. Add models in Settings.", FontSize = 12 });
                return;
            }

            foreach (var p in _cachedProfiles)
            {
                var cb = new CheckBox { IsChecked = true, VerticalOptions = LayoutOptions.Center };
                _multiAiChecks[p.Id] = cb;
                var pill = new Border
                {
                    StrokeShape = new RoundRectangle { CornerRadius = 8 },
                    StrokeThickness = 1,
                    Padding = new Thickness(6, 3, 10, 3),
                    Margin = new Thickness(0, 0, 8, 6),
                    Content = new HorizontalStackLayout
                    {
                        Spacing = 4,
                        Children =
                        {
                            cb,
                            new Label { Text = $"{p.Name} ({p.Model})", FontSize = 12, VerticalOptions = LayoutOptions.Center }
                        }
                    }
                };
                pill.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
                pill.SetDynamicResource(Border.StrokeProperty, "BorderColor");
                _multiAiModelsWrap.Children.Add(pill);
            }
        });
    }

    private async Task ExecuteMultiAiArenaAsync()
    {
        var multi = _pluginHost.GetEnabledCapabilities<IMultiAiPlugin>().FirstOrDefault();
        if (multi is null) return;

        var prompt = _multiAiPrompt.Text?.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            _multiAiStatusLbl.Text = "Enter a prompt above first.";
            return;
        }

        var selectedProfiles = _cachedProfiles
            .Where(p => _multiAiChecks.TryGetValue(p.Id, out var cb) && cb.IsChecked)
            .ToList();

        if (selectedProfiles.Count == 0)
        {
            _multiAiStatusLbl.Text = "Select at least one model to query.";
            return;
        }

        _multiAiSpinner.IsVisible = true;
        _multiAiSpinner.IsRunning = true;
        _multiAiStatusLbl.Text = $"Querying {selectedProfiles.Count} model(s) in parallel...";
        _multiAiResultsStack.Children.Clear();

        try
        {
            var fullPrompt = prompt;
            var systemPrompt = "You are a concise, evidence-grounded research assistant. Cite sources [D1], [D2] when provided.";

            if (_multiAiIncludeDocsCheck.IsChecked && _state.ActiveSession.AttachedDocumentIds.Count > 0)
            {
                var limits = await AiLimitsConfig.LoadAsync(_db);
                var ctx = await _contextBuilder.BuildContextAsync(
                    _state.ActiveSession.AttachedDocumentIds,
                    prompt,
                    limits.MaxContextChars,
                    limits.MaxChunksRetrieved);
                if (!string.IsNullOrWhiteSpace(ctx))
                    fullPrompt = $"{ctx}\n\nUser Question:\n{prompt}";
            }

            var targets = selectedProfiles.Select(p => (p.Id, $"{p.Name} ({p.Model})")).ToList();
            var res = await _bg.EnqueueAsync($"Multi-AI ({targets.Count} models)", "Plugin",
                (_, ct) => multi.QueryMultipleAsync(fullPrompt, systemPrompt, targets, _multiAiConsensusCheck.IsChecked, ct: ct));

            var primary = Color.FromArgb(_theme.CurrentTheme.Primary);
            var accent = Color.FromArgb(_theme.CurrentTheme.Accent);

            if (!string.IsNullOrWhiteSpace(res.SynthesizedAnswer))
                _multiAiResultsStack.Children.Add(BuildMultiAiResultCard("Consensus Synthesis", "Combined", true, res.SynthesizedAnswer, primary, accent, prompt));

            foreach (var r in res.Responses)
                _multiAiResultsStack.Children.Add(BuildMultiAiResultCard(r.DisplayName, $"{r.Duration.TotalSeconds:F1}s", r.Success, r.Success ? r.Content : (r.ErrorMessage ?? "Error"), primary, accent, prompt));

            var okCount = res.Responses.Count(r => r.Success);
            _multiAiStatusLbl.Text = $"✓ Completed: {okCount}/{res.Responses.Count} models succeeded.";
        }
        catch (Exception ex)
        {
            _multiAiStatusLbl.Text = FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile);
        }
        finally
        {
            _multiAiSpinner.IsRunning = false;
            _multiAiSpinner.IsVisible = false;
        }
    }

    private Border BuildMultiAiResultCard(string title, string badge, bool ok, string body, Color primary, Color accent, string originalPrompt)
    {
        var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12) };
        card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        card.SetDynamicResource(Border.StrokeProperty, ok ? "BorderColor" : "ErrorColor");

        var sendToChatBtn = new Button { Text = "Send to Chat", FontSize = 11, Padding = new Thickness(8, 3), CornerRadius = 6 };
        sendToChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        sendToChatBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        sendToChatBtn.Clicked += async (_, _) =>
        {
            await _db.AddChatMessageAsync(new ChatMessage { SessionId = _state.ActiveSession.Id, Role = "user", Content = originalPrompt });
            await _db.AddChatMessageAsync(new ChatMessage { SessionId = _state.ActiveSession.Id, Role = $"assistant · {title}", Content = body });
            _multiAiStatusLbl.Text = $"✓ Saved '{title}' to active chat.";
        };

        var hdr = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        var titleLbl = new Label
        {
            Text = $"{(ok ? "✓" : "✗")}  {title}  ·  {badge}",
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        titleLbl.SetDynamicResource(Label.TextColorProperty, ok ? "AccentColor" : "ErrorColor");
        hdr.Add(titleLbl, 0, 0);
        hdr.Add(sendToChatBtn, 1, 0);

        card.Content = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { hdr, MarkdownLatexFormatter.BuildRichContentView(body, primary, accent) }
        };
        return card;
    }

    // ── 3. PDF READER SUB-TAB ─────────────────────────────────────────────────
    private View BuildPdfWorkspaceView()
    {
        var list = new VerticalStackLayout { Spacing = 8 };
        var loading = new ActivityIndicator { IsRunning = true, HeightRequest = 22, WidthRequest = 22 };
        list.Children.Add(loading);

        _ = Task.Run(async () =>
        {
            var docs = await _db.GetDocumentsMetadataAsync();
            var pdfs = docs.Where(d => (!string.IsNullOrWhiteSpace(d.FilePath) && d.FilePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) || !string.IsNullOrWhiteSpace(d.PdfUrl)).Take(40).ToList();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                list.Children.Clear();
                if (pdfs.Count == 0)
                {
                    list.Children.Add(new Label { Text = "No PDF documents in your library yet. Import PDFs in the Documents tab.", FontSize = 13 });
                    return;
                }
                var pdfTool = _pluginHost.GetEnabledCapabilities<IResearchToolPlugin>().FirstOrDefault(p => p.Manifest.Id == "mra.plugin.pdfreader");
                if (pdfTool is null) return;

                foreach (var d in pdfs)
                {
                    var captured = d;
                    var openBtn = new Button { Text = "Open PDF", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6 };
                    openBtn.Clicked += async (_, _) =>
                    {
                        var full = await _db.GetDocumentByIdAsync(captured.Id) ?? captured;
                        await Navigation.PushModalAsync(new PdfReaderModalPage(full, pdfTool));
                    };
                    var row = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)], ColumnSpacing = 8 };
                    row.Add(new Label { Text = $"◫  {d.Title}", FontSize = 13, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation }, 0, 0);
                    row.Add(openBtn, 1, 0);
                    var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10, 8), Content = row };
                    card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                    card.SetDynamicResource(Border.StrokeProperty, "BorderColor");
                    list.Children.Add(card);
                }
            });
        });

        return new ScrollView { Content = list };
    }

    // ── 4. WEB PREVIEW SUB-TAB ────────────────────────────────────────────────
    private View BuildWebWorkspaceView()
    {
        var urlEntry = new Entry { Placeholder = "Enter URL or DOI (e.g. https://arxiv.org/abs/2303.08774)" };
        var webView = new WebView();
        var goBtn = new Button { Text = "Open", FontSize = 12, Padding = new Thickness(12, 6), CornerRadius = 8 };
        goBtn.Clicked += (_, _) =>
        {
            var u = urlEntry.Text?.Trim();
            if (string.IsNullOrWhiteSpace(u)) return;
            if (!u.Contains("://", StringComparison.Ordinal)) u = "https://" + u;
            if (!Uri.TryCreate(u, UriKind.Absolute, out var parsed) ||
                (!parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
                 !parsed.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)))
            {
                webView.Source = new HtmlWebViewSource { Html = "<html><body style='font-family:system-ui;padding:24px;'>Only http:// and https:// URLs are allowed.</body></html>" };
                return;
            }
            webView.Source = parsed.AbsoluteUri;
        };
        urlEntry.Completed += (_, _) => goBtn.SendClicked();

        var bar = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)], ColumnSpacing = 8 };
        bar.Add(urlEntry, 0, 0);
        bar.Add(goBtn, 1, 0);

        var grid = new Grid { RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)], RowSpacing = 8 };
        grid.Add(bar, 0, 0);
        grid.Add(webView, 0, 1);
        return grid;
    }

    // ── 5. REFERENCE MANAGERS SUB-TAB ─────────────────────────────────────────
    private View BuildReferencesWorkspaceView()
    {
        var plugin = _pluginHost.GetEnabledCapabilities<IResearchToolPlugin>().FirstOrDefault(p => p.Manifest.Id == "mra.plugin.refmanagers");
        var spinner = new ActivityIndicator { IsRunning = false, IsVisible = false, HeightRequest = 20, WidthRequest = 20 };
        var status = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center };
        status.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        var btnWrap = new FlexLayout { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row };
        if (plugin is IConfigurablePlugin cfg)
        {
            var signInBtn = new Button { Text = "Sign In / Manage Accounts", FontSize = 12, Padding = new Thickness(12, 6), CornerRadius = 8, Margin = new Thickness(0, 0, 8, 8) };
            signInBtn.Clicked += async (_, _) => await OpenPluginConfigAsync(cfg);
            btnWrap.Children.Add(signInBtn);
        }

        if (plugin is not null)
        {
            foreach (var tool in plugin.Tools)
            {
                var captured = tool;
                var b = new Button { Text = captured.FallbackTitle, FontSize = 12, Padding = new Thickness(12, 6), CornerRadius = 8, Margin = new Thickness(0, 0, 8, 8) };
                b.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                b.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
                b.Clicked += async (_, _) =>
                {
                    string? input = null;
                    if (captured.ActionId == "parse_bib_ris")
                    {
                        var picked = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Select BibTeX (.bib) or RIS (.ris) file" });
                        if (picked is null) return;
                        input = picked.FullPath;
                    }
                    else if (captured.ActionId == "zotero_web" && plugin is IConfigurablePlugin cfgZ)
                    {
                        var u = await _pluginHost.GetPluginSettingAsync(plugin.Manifest.Id, "zotero_user_id");
                        var k = await _pluginHost.GetPluginSettingAsync(plugin.Manifest.Id, "zotero_api_key");
                        if (string.IsNullOrWhiteSpace(u) || string.IsNullOrWhiteSpace(k)) { await OpenPluginConfigAsync(cfgZ); return; }
                    }

                    spinner.IsVisible = true; spinner.IsRunning = true;
                    status.Text = $"Running {captured.FallbackTitle}...";
                    try
                    {
                        var res = await _bg.EnqueueAsync(captured.FallbackTitle, "Plugin", (_, ct) => plugin.RunToolAsync(captured.ActionId, [], input, ct));
                        if (!res.Success) { status.Text = res.ErrorMessage ?? "Failed."; return; }
                        int imported = await ImportReferenceMetadataAsync(res);
                        status.Text = imported > 0 ? $"✓ Imported {imported} references into Documents." : "✓ Sync completed (0 new items).";
                    }
                    finally { spinner.IsRunning = false; spinner.IsVisible = false; }
                };
                btnWrap.Children.Add(b);
            }
        }

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label { Text = "Sync your Zotero Web, Local Zotero Desktop, Mendeley, or BibTeX/RIS libraries directly into Documents.", FontSize = 13 },
                    btnWrap,
                    new HorizontalStackLayout { Spacing = 8, Children = { spinner, status } }
                }
            }
        };
    }

    private async Task<int> ImportReferenceMetadataAsync(PluginExecutionResult res)
    {
        int imported = 0;
        if (res.Metadata is not null && res.Metadata.TryGetValue("imported_items_json", out var json))
        {
            var folderName = res.Metadata.TryGetValue("folder_name", out var fn) ? fn : "Imported References";
            await _db.SaveWatchedFolderAsync(folderName);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    var authors = el.TryGetProperty("Authors", out var a) ? a.GetString() ?? "" : "";
                    var yrStr = el.TryGetProperty("Year", out var y) ? y.GetString() ?? "" : "";
                    int? yr = int.TryParse(yrStr.Length >= 4 ? yrStr[..4] : yrStr, out var yv) ? yv : null;
                    var venue = el.TryGetProperty("Venue", out var v) ? v.GetString() ?? "" : "";
                    var doi = el.TryGetProperty("Doi", out var d) ? d.GetString() : null;
                    var abs = el.TryGetProperty("Abstract", out var ab) ? ab.GetString() ?? "" : "";
                    var source = el.TryGetProperty("Source", out var s) ? s.GetString() ?? "REF" : "REF";

                    var rd = new ResearchDocument
                    {
                        Id = $"ref_{Math.Abs((title + doi).GetHashCode()):X}",
                        Title = title,
                        Authors = authors,
                        Year = yr,
                        SourceKind = DocumentSourceKind.OnlinePaper,
                        FileType = source.ToUpperInvariant(),
                        FolderRoot = folderName,
                        Doi = string.IsNullOrWhiteSpace(doi) ? null : doi,
                        SourceUrl = string.IsNullOrWhiteSpace(doi) ? null : $"https://doi.org/{doi}",
                        Abstract = abs,
                        FullText = $"{title}\nAuthors: {authors}\nVenue: {venue} ({yrStr})\nDOI: {doi}\n\n{abs}".Trim(),
                        AddedUtc = DateTime.UtcNow
                    };
                    await _db.UpsertDocumentAsync(rd);
                    imported++;
                }
            }
        }
        return imported;
    }

    private async Task OpenPluginConfigAsync(IConfigurablePlugin cfgPlugin)
    {
        await Navigation.PushModalAsync(new PluginConfigModalPage(
            cfgPlugin,
            key => _pluginHost.GetPluginSettingAsync(cfgPlugin.Manifest.Id, key),
            (key, val) => _pluginHost.SetPluginSettingAsync(cfgPlugin.Manifest.Id, key, val),
            onSaved: () => MainThread.BeginInvokeOnMainThread(RefreshAll)));
    }

    private async Task OpenPluginAsync(IMraPlugin plugin)
    {
        if (plugin is IMultiAiPlugin) { SelectSubTab("multiai"); return; }
        if (plugin.Manifest.Id == "mra.plugin.pdfreader") { SelectSubTab("pdfreader"); return; }
        if (plugin.Manifest.Id == "mra.plugin.webviewer") { SelectSubTab("webviewer"); return; }
        if (plugin.Manifest.Id == "mra.plugin.refmanagers") { SelectSubTab("refmanagers"); return; }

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
        _installSpinner.IsVisible = true;
        _installSpinner.IsRunning = true;
        _statusLabel.Text = $"Downloading {item.Name}...";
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
        finally
        {
            _installSpinner.IsRunning = false;
            _installSpinner.IsVisible = false;
        }
    }
}
