using System.Collections.ObjectModel;
using System.Text;
using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.AI;
using MRA.Core.Analysis;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

public sealed class ChatPage : ContentPage
{
    private readonly MraDatabase _db;
    private readonly IAiClient _ai;
    private readonly DocumentContextBuilder _contextBuilder;
    private readonly BasicAnalysisService _analysis;
    private readonly IBackgroundActivityManager _bg;
    private readonly PluginHost _plugins;
    private readonly ThemeService _theme;
    private readonly AppStateService _state;
    private readonly LocalizationService _loc;

    private readonly ObservableCollection<ChatMessage> _messages = [];
    private readonly Picker _modelPicker = new();
    private readonly FlexLayout _attachmentsBar = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
    private readonly Label _noDocsLabel = new() { FontSize = 12 };
    private readonly Label _emptyStateLabel = new() { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(24) };
    private readonly Entry _promptEntry = new();
    private readonly Button _sendBtn = new();
    private readonly Button _newChatBtn = new() { FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly HorizontalStackLayout _analysisBar = new() { Spacing = 6 };
    private readonly CollectionView _messageList;

    private List<AiProviderProfile> _profiles = [];
    private bool _isBusy;

    public ChatPage(
        MraDatabase db,
        IAiClient ai,
        DocumentContextBuilder contextBuilder,
        BasicAnalysisService analysis,
        IBackgroundActivityManager bg,
        PluginHost plugins,
        ThemeService theme,
        AppStateService state,
        LocalizationService loc)
    {
        _db = db;
        _ai = ai;
        _contextBuilder = contextBuilder;
        _analysis = analysis;
        _bg = bg;
        _plugins = plugins;
        _theme = theme;
        _state = state;
        _loc = loc;

        _noDocsLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _emptyStateLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        _modelPicker.SelectedIndexChanged += (_, _) =>
        {
            if (_modelPicker.SelectedIndex >= 0 && _modelPicker.SelectedIndex < _profiles.Count)
                _state.ActiveProfile = _profiles[_modelPicker.SelectedIndex];
        };

        _newChatBtn.Clicked += async (_, _) =>
        {
            await _state.StartNewSessionAsync();
            await LoadSessionMessagesAsync();
        };

        _sendBtn.Clicked += async (_, _) => await SendMessageAsync();
        _promptEntry.Completed += async (_, _) => await SendMessageAsync();

        _messageList = new CollectionView
        {
            ItemsSource = _messages,
            EmptyView = _emptyStateLabel,
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border
                {
                    StrokeShape = new RoundRectangle { CornerRadius = 12 },
                    StrokeThickness = 1,
                    Padding = new Thickness(12, 10),
                    Margin = new Thickness(0, 4)
                };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var roleLabel = new Label { FontSize = 11, FontAttributes = FontAttributes.Bold };
                roleLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
                roleLabel.SetBinding(Label.TextProperty, nameof(ChatMessage.Role));

                var contentLabel = new Label { FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
                contentLabel.SetBinding(Label.TextProperty, nameof(ChatMessage.Content));

                card.Content = new VerticalStackLayout
                {
                    Spacing = 4,
                    Children = { roleLabel, contentLabel }
                };
                return card;
            })
        };

        // Top Bar (Model selector + New Chat)
        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topBar.Add(_modelPicker, 0, 0);
        topBar.Add(_newChatBtn, 1, 0);

        // Basic Analysis quick strip
        var analysisScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _analysisBar
        };

        // Composer
        var composer = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        composer.Add(_promptEntry, 0, 0);
        composer.Add(_sendBtn, 1, 0);

        var root = new Grid
        {
            Padding = new Thickness(12),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto), // Top bar
                new RowDefinition(GridLength.Auto), // Background banner
                new RowDefinition(GridLength.Auto), // Attached docs bar
                new RowDefinition(GridLength.Auto), // Basic analysis strip
                new RowDefinition(GridLength.Star), // Messages
                new RowDefinition(GridLength.Auto)  // Composer
            ]
        };

        root.Add(topBar, 0, 0);
        root.Add(new BackgroundActivityBanner(_bg, _loc), 0, 1);
        root.Add(new VerticalStackLayout { Spacing = 4, Children = { _noDocsLabel, _attachmentsBar } }, 0, 2);
        root.Add(analysisScroll, 0, 3);
        root.Add(_messageList, 0, 4);
        root.Add(composer, 0, 5);

        Content = root;

        _state.StateChanged += () => MainThread.BeginInvokeOnMainThread(async () => await RefreshStateAsync());
        _plugins.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshStateAsync();
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Chat"];
        _promptEntry.Placeholder = _loc["Chat_Placeholder"];
        _sendBtn.Text = _loc["Chat_Send"];
        _newChatBtn.Text = _loc["Chat_NewSession"];
        _noDocsLabel.Text = _loc["Chat_NoDocs"];
        _emptyStateLabel.Text = _loc["Chat_EmptyState"];

        _analysisBar.Children.Clear();
        AddAnalysisChip(_loc["Analysis_Summary"], BasicAnalysisKind.ExecutiveSummary);
        AddAnalysisChip(_loc["Analysis_Findings"], BasicAnalysisKind.KeyFindings);
        AddAnalysisChip(_loc["Analysis_Methodology"], BasicAnalysisKind.MethodologyOverview);
        AddAnalysisChip(_loc["Analysis_Glossary"], BasicAnalysisKind.GlossaryAndTerms);
        AddAnalysisChip(_loc["Analysis_Citations"], BasicAnalysisKind.CitationExtraction);

        // Integrated optional plugin actions (appear automatically when enabled!)
        if (_plugins.GetEnabledCapabilities<IVisualizationPlugin>().Count > 0)
            AddPluginToolbarChip("🕸️ Diagram", RunDiagramPluginAsync);
        if (_plugins.GetEnabledCapabilities<IAnalysisPlugin>().Count > 0)
            AddPluginToolbarChip("🔬 Deep Analysis", RunDeepAnalysisPluginAsync);
        if (_plugins.GetEnabledCapabilities<IMultiAiPlugin>().Count > 0)
            AddPluginToolbarChip("🤖 Multi-AI", RunMultiAiPluginAsync);
        if (_plugins.GetEnabledCapabilities<IResearchToolPlugin>().Any(p => p.Manifest.Id == "mra.plugin.researchtools"))
            AddPluginToolbarChip("🧪 Tools", RunResearchToolsPluginAsync);
    }

    private void AddPluginToolbarChip(string label, Func<Task> handler)
    {
        var btn = new Button
        {
            Text = label,
            FontSize = 12,
            Padding = new Thickness(10, 6),
            CornerRadius = 16
        };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "PrimaryColor");
        btn.SetDynamicResource(Button.TextColorProperty, "PrimaryTextColor");
        btn.Clicked += async (_, _) => await handler();
        _analysisBar.Children.Add(btn);
    }

    private void AddAnalysisChip(string label, BasicAnalysisKind kind)
    {
        var btn = new Button
        {
            Text = label,
            FontSize = 12,
            Padding = new Thickness(10, 6),
            CornerRadius = 16
        };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += async (_, _) => await RunBasicAnalysisAsync(kind, label);
        _analysisBar.Children.Add(btn);
    }

    private async Task RefreshStateAsync()
    {
        _profiles = await _db.GetProviderProfilesAsync();
        _modelPicker.ItemsSource = _profiles.Select(p => $"{p.Name} ({p.Model})").ToList();
        var activeIdx = _profiles.FindIndex(p => p.Id == _state.ActiveProfile?.Id);
        if (activeIdx >= 0) _modelPicker.SelectedIndex = activeIdx;
        else if (_profiles.Count > 0) _modelPicker.SelectedIndex = 0;

        await RefreshAttachmentsAsync();
        await LoadSessionMessagesAsync();
    }

    private async Task RefreshAttachmentsAsync()
    {
        _attachmentsBar.Children.Clear();
        var docIds = _state.ActiveSession.AttachedDocumentIds;
        var docs = await _db.GetDocumentsByIdsAsync(docIds);
        _noDocsLabel.IsVisible = docs.Count == 0;

        foreach (var doc in docs)
        {
            var chip = new Button
            {
                Text = $"📄 {Truncate(doc.Title, 24)} ✕",
                FontSize = 11,
                Padding = new Thickness(8, 4),
                Margin = new Thickness(0, 0, 6, 4),
                CornerRadius = 14
            };
            chip.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
            chip.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
            chip.Clicked += async (_, _) =>
            {
                var pdfPlugin = _plugins.GetEnabledCapabilities<IResearchToolPlugin>()
                    .FirstOrDefault(p => p.Manifest.Id == "mra.plugin.pdfreader");
                if (pdfPlugin is not null)
                {
                    var choice = await DisplayActionSheetAsync(doc.Title, _loc["Common_Close"], null, "📖 Read & Annotate", "✕ Detach from Chat");
                    if (choice == "📖 Read & Annotate")
                        await Navigation.PushModalAsync(new PdfReaderModalPage(doc, pdfPlugin));
                    else if (choice == "✕ Detach from Chat")
                        await _state.DetachDocumentAsync(doc.Id);
                }
                else
                {
                    await _state.DetachDocumentAsync(doc.Id);
                }
            };
            _attachmentsBar.Children.Add(chip);
        }
    }

    private async Task LoadSessionMessagesAsync()
    {
        var msgs = await _db.GetChatMessagesAsync(_state.ActiveSession.Id);
        _messages.Clear();
        foreach (var m in msgs) _messages.Add(m);
    }

    private async Task SendMessageAsync()
    {
        var text = _promptEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) || _isBusy) return;

        var profile = _state.ActiveProfile ?? _profiles.FirstOrDefault();
        var validationError = FriendlyErrorHelper.ValidateProfileBeforeRequest(profile);
        if (validationError is not null)
        {
            await DisplayAlertAsync(_loc["Common_Error"], validationError, _loc["Common_Close"]);
            return;
        }

        _isBusy = true;
        _sendBtn.IsEnabled = false;
        _promptEntry.Text = string.Empty;

        var userMsg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = "user", Content = text };
        _messages.Add(userMsg);
        await _db.AddChatMessageAsync(userMsg);

        try
        {
            var answer = await _bg.EnqueueAsync(
                $"Chat ({profile.Model})",
                "AI",
                async (progress, ct) =>
                {
                    progress.Report((0.2, "Preparing document context..."));
                    var context = await _contextBuilder.BuildContextAsync(_state.ActiveSession.AttachedDocumentIds, text, ct: ct);
                    var fullPrompt = string.IsNullOrWhiteSpace(context) ? text : $"{context}\n\nQuestion:\n{text}";

                    progress.Report((0.4, $"Streaming from {profile.Name}..."));
                    var sb = new StringBuilder();
                    await foreach (var token in _ai.StreamCompleteAsync(profile!, ((string, string)[])[("user", fullPrompt)],
                        "You are a concise, accurate research assistant. Cite attached documents as [1], [2].", ct))
                    {
                        sb.Append(token);
                    }
                    return UnifiedAiClient.CleanReasoningTags(sb.ToString());
                });

            var assistantMsg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = "assistant",
                ModelLabel = profile!.Model,
                Content = answer
            };
            _messages.Add(assistantMsg);
            await _db.AddChatMessageAsync(assistantMsg);
        }
        catch (Exception ex)
        {
            _messages.Add(new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = "system",
                Content = $"⚠️ {FriendlyErrorHelper.FormatAiError(ex, profile)}"
            });
        }
        finally
        {
            _isBusy = false;
            _sendBtn.IsEnabled = true;
        }
    }

    private async Task RunBasicAnalysisAsync(BasicAnalysisKind kind, string label)
    {
        if (_isBusy) return;
        var profile = _state.ActiveProfile ?? _profiles.FirstOrDefault();
        var validationError = FriendlyErrorHelper.ValidateProfileBeforeRequest(profile);
        if (validationError is not null)
        {
            await DisplayAlertAsync(_loc["Common_Error"], validationError, _loc["Common_Close"]);
            return;
        }

        if (_state.ActiveSession.AttachedDocumentIds.Count == 0)
        {
            await DisplayAlertAsync(_loc["Chat_BasicAnalysis"], _loc["Chat_NoDocs"], _loc["Common_Close"]);
            return;
        }

        _isBusy = true;
        try
        {
            var result = await _bg.EnqueueAsync(
                $"Analysis: {label}",
                "Analysis",
                async (progress, ct) =>
                {
                    progress.Report((0.3, $"Running {label}..."));
                    return await _analysis.AnalyzeAsync(profile, kind, _state.ActiveSession.AttachedDocumentIds, ct: ct);
                });

            var msg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = $"assistant · {label}",
                ModelLabel = profile.Model,
                Content = result
            };
            _messages.Add(msg);
            await _db.AddChatMessageAsync(msg);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, profile), _loc["Common_Close"]);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task<List<PluginDocumentInput>> GetAttachedPluginDocsAsync()
    {
        var docs = await Task.Run(() => _db.GetDocumentsByIdsAsync(_state.ActiveSession.AttachedDocumentIds));
        return docs.Select(d => new PluginDocumentInput(d.Id, d.Title, d.Authors, d.Year,
            string.IsNullOrWhiteSpace(d.FullText) ? d.Abstract : d.FullText, d.Doi, d.SourceUrl)).ToList();
    }

    private async Task RunDiagramPluginAsync()
    {
        var viz = _plugins.GetEnabledCapabilities<IVisualizationPlugin>().FirstOrDefault();
        if (viz is null) return;
        var choice = await DisplayActionSheetAsync("Generate Visual Diagram", _loc["Common_Close"], null,
            viz.DiagramTypes.Select(d => d.FallbackTitle).ToArray());
        var diag = viz.DiagramTypes.FirstOrDefault(d => d.FallbackTitle == choice);
        if (diag is null) return;

        var topic = await DisplayPromptAsync(diag.FallbackTitle, "Optional topic or leave blank to use attached documents:");
        var inputs = await GetAttachedPluginDocsAsync();
        try
        {
            var res = await _bg.EnqueueAsync(diag.FallbackTitle, "Plugin",
                (_, ct) => viz.GenerateDiagramAsync(diag.ActionId, inputs, topic, _state.ActiveProfile?.Id, ct));
            if (res.Success)
                await Navigation.PushModalAsync(new DiagramViewerModalPage(res.Title, res.DiagramCode, _theme.CurrentTheme.IsDark));
            else
                await DisplayAlertAsync("Diagram", res.ErrorMessage ?? "Failed to generate diagram.", _loc["Common_Close"]);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }

    private async Task RunDeepAnalysisPluginAsync()
    {
        var analysis = _plugins.GetEnabledCapabilities<IAnalysisPlugin>().FirstOrDefault();
        if (analysis is null) return;
        var choice = await DisplayActionSheetAsync("Deeper Analysis", _loc["Common_Close"], null,
            analysis.Actions.Select(a => a.FallbackTitle).ToArray());
        var action = analysis.Actions.FirstOrDefault(a => a.FallbackTitle == choice);
        if (action is null) return;

        var inputs = await GetAttachedPluginDocsAsync();
        try
        {
            var res = await _bg.EnqueueAsync(action.FallbackTitle, "Plugin",
                (_, ct) => analysis.ExecuteAnalysisAsync(action.ActionId, inputs, providerProfileId: _state.ActiveProfile?.Id, ct: ct));
            var msg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = $"assistant · {action.FallbackTitle}",
                Content = res.Success ? res.ContentMarkdown : $"⚠️ {res.ErrorMessage}"
            };
            _messages.Add(msg);
            await _db.AddChatMessageAsync(msg);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }

    private async Task RunMultiAiPluginAsync()
    {
        var multi = _plugins.GetEnabledCapabilities<IMultiAiPlugin>().FirstOrDefault();
        if (multi is null) return;
        var prompt = _promptEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
            prompt = await DisplayPromptAsync("Multi-AI Arena", "Enter prompt to query all your configured models in parallel:");
        if (string.IsNullOrWhiteSpace(prompt)) return;

        var profiles = await Task.Run(() => _db.GetProviderProfilesAsync());
        var targets = profiles.Take(3).Select(p => (p.Id, $"{p.Name} ({p.Model})")).ToList();
        try
        {
            var res = await _bg.EnqueueAsync("Multi-AI Arena", "Plugin",
                (_, ct) => multi.QueryMultipleAsync(prompt, "Be concise and cite evidence.", targets, true, ct: ct));
            var body = string.Join("\n\n---\n\n", res.Responses.Select(r => $"### {r.DisplayName} ({r.Duration.TotalSeconds:F1}s)\n{(r.Success ? r.Content : r.ErrorMessage)}"));
            if (!string.IsNullOrWhiteSpace(res.SynthesizedAnswer))
                body = $"## Consensus Synthesis\n{res.SynthesizedAnswer}\n\n---\n\n{body}";

            var msg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = "assistant · Multi-AI", Content = body };
            _messages.Add(msg);
            await _db.AddChatMessageAsync(msg);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }

    private async Task RunResearchToolsPluginAsync()
    {
        var tool = _plugins.GetEnabledCapabilities<IResearchToolPlugin>().FirstOrDefault(p => p.Manifest.Id == "mra.plugin.researchtools");
        if (tool is null) return;
        var choice = await DisplayActionSheetAsync("Research Tools", _loc["Common_Close"], null,
            tool.Tools.Select(t => t.FallbackTitle).ToArray());
        var selected = tool.Tools.FirstOrDefault(t => t.FallbackTitle == choice);
        if (selected is null) return;

        var inputs = await GetAttachedPluginDocsAsync();
        string? extra = selected.RequiresDocuments ? null : await DisplayPromptAsync(selected.FallbackTitle, selected.FallbackDescription);
        try
        {
            var res = await _bg.EnqueueAsync(selected.FallbackTitle, "Plugin",
                (_, ct) => tool.RunToolAsync(selected.ActionId, inputs, extra, ct));
            var msg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = $"assistant · {selected.FallbackTitle}",
                Content = res.Success ? res.ContentMarkdown : $"⚠️ {res.ErrorMessage}"
            };
            _messages.Add(msg);
            await _db.AddChatMessageAsync(msg);
            if (res.Success && selected.ActionId == "voice_brief")
                _ = TextToSpeech.Default.SpeakAsync(res.ContentMarkdown);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
