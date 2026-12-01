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

public sealed class FormattedChatMessageRow
{
    public required ChatMessage Message { get; init; }
    public string RoleLabel => string.IsNullOrWhiteSpace(Message.ModelLabel)
        ? Message.Role.ToUpperInvariant()
        : $"{Message.Role.ToUpperInvariant()} · {Message.ModelLabel}";
    public FormattedString FormattedContent { get; init; } = new();
}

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

    private readonly List<FormattedChatMessageRow> _messages = [];
    private readonly Picker _sessionPicker = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Button _newChatBtn = new() { Text = "+ New", FontSize = 11.5, Padding = new Thickness(10, 5), CornerRadius = 6 };
    private readonly Button _renameChatBtn = new() { Text = "Rename", FontSize = 11.5, Padding = new Thickness(10, 5), CornerRadius = 6 };
    private readonly Button _exportChatBtn = new() { Text = "Export .md", FontSize = 11.5, Padding = new Thickness(10, 5), CornerRadius = 6 };
    private readonly Button _deleteChatBtn = new() { Text = "Delete", FontSize = 11.5, Padding = new Thickness(10, 5), CornerRadius = 6 };
    private readonly Picker _modelPicker = new() { VerticalOptions = LayoutOptions.Center };

    private readonly HorizontalStackLayout _attachmentsBar = new() { Spacing = 6, VerticalOptions = LayoutOptions.Center };
    private readonly Button _attachDocsBtn = new() { Text = "+ Attach Docs / Folder", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 12 };
    private readonly Button _clearDocsBtn = new() { Text = "Clear All", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 12, IsVisible = false };
    private readonly Label _emptyStateLabel = new() { FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(24) };
    private readonly Entry _promptEntry = new();
    private readonly Button _sendBtn = new() { CornerRadius = 8, Padding = new Thickness(14, 8) };
    private readonly HorizontalStackLayout _analysisBar = new() { Spacing = 6 };
    private readonly VerticalStackLayout _messagesStack = new() { Spacing = 8 };
    private readonly ScrollView _messagesScroll;

    private List<AiProviderProfile> _profiles = [];
    private List<ChatSession> _sessions = [];
    private string? _loadedSessionId;
    private int _loadedMessageCount = -1;
    private bool _suppressSessionChange;
    private bool _isBusy;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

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

        _emptyStateLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _attachDocsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _attachDocsBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        _clearDocsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _clearDocsBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        _attachDocsBtn.Clicked += async (_, _) => await OpenAttachDocsModalAsync();
        _clearDocsBtn.Clicked += async (_, _) => await ClearAllAttachmentsAsync();
        _renameChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _renameChatBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _exportChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _exportChatBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _deleteChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _deleteChatBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");

        _sessionPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressSessionChange) return;
            if (_sessionPicker.SelectedIndex >= 0 && _sessionPicker.SelectedIndex < _sessions.Count)
                await _state.SelectSessionAsync(_sessions[_sessionPicker.SelectedIndex].Id);
        };

        _newChatBtn.Clicked += async (_, _) => await _state.StartNewSessionAsync();
        _renameChatBtn.Clicked += async (_, _) =>
        {
            var title = await DisplayPromptAsync("Rename Chat", "Enter a new chat title:", initialValue: _state.ActiveSession.Title);
            if (!string.IsNullOrWhiteSpace(title))
                await _state.RenameActiveSessionAsync(title);
        };
        _exportChatBtn.Clicked += async (_, _) => await ExportChatToObsidianMarkdownAsync();
        _deleteChatBtn.Clicked += async (_, _) =>
        {
            var confirm = await DisplayAlertAsync("Delete Chat", $"Delete '{_state.ActiveSession.Title}' and its messages?", "Delete", "Cancel");
            if (confirm) await _state.DeleteActiveSessionAsync();
        };

        _modelPicker.SelectedIndexChanged += (_, _) =>
        {
            if (_modelPicker.SelectedIndex >= 0 && _modelPicker.SelectedIndex < _profiles.Count)
                _state.ActiveProfile = _profiles[_modelPicker.SelectedIndex];
        };

        _sendBtn.Clicked += async (_, _) => await SendMessageAsync();
        _promptEntry.Completed += async (_, _) => await SendMessageAsync();

        // Native ScrollView + VerticalStackLayout fixes Windows mouse-wheel stutter and enables reliable auto-scroll!
        _messagesScroll = new ScrollView
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Always,
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children = { _emptyStateLabel, _messagesStack }
            }
        };

        // Row 0: Clean inline Chat picker + Model picker (no WinUI Title header clipping!)
        var chatLabel = new Label { Text = "Chat", FontSize = 12, FontAttributes = FontAttributes.Bold, WidthRequest = 46, VerticalOptions = LayoutOptions.Center };
        chatLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        var modelLabel = new Label { Text = "Model", FontSize = 12, FontAttributes = FontAttributes.Bold, WidthRequest = 46, VerticalOptions = LayoutOptions.Center };
        modelLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        var sessionRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8
        };
        sessionRow.Add(chatLabel, 0, 0);
        sessionRow.Add(_sessionPicker, 1, 0);

        var modelRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8
        };
        modelRow.Add(modelLabel, 0, 0);
        modelRow.Add(_modelPicker, 1, 0);

        var sessionActionsScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 38,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children = { _newChatBtn, _renameChatBtn, _exportChatBtn, _deleteChatBtn }
            }
        };

        // Analysis + active plugin chips strip (explicit HeightRequest prevents bottom clipping on Windows)
        var analysisScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 40,
            Content = _analysisBar
        };
        _analysisBar.VerticalOptions = LayoutOptions.Center;

        var composer = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        composer.Add(_promptEntry, 0, 0);
        composer.Add(_sendBtn, 1, 0);

        var root = new Grid
        {
            Padding = new Thickness(14),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto), // Chat picker row
                new RowDefinition(GridLength.Auto), // Chat actions bar (never overflows!)
                new RowDefinition(GridLength.Auto), // Model picker row
                new RowDefinition(GridLength.Auto), // Slim activity pill
                new RowDefinition(GridLength.Auto), // Attached docs
                new RowDefinition(GridLength.Auto), // Analysis + active plugins
                new RowDefinition(GridLength.Star), // Messages
                new RowDefinition(GridLength.Auto)  // Composer
            ]
        };

        // Keep _attachDocsBtn and _clearDocsBtn permanently mounted outside _attachmentsBar so WinUI 3 NEVER hits duplicate-parent 0xc000027b crashes!
        var attachmentsRow = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children = { _attachDocsBtn, _clearDocsBtn, _attachmentsBar }
        };

        var attachmentsScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 38,
            Content = attachmentsRow
        };

        root.Add(sessionRow, 0, 0);
        root.Add(sessionActionsScroll, 0, 1);
        root.Add(modelRow, 0, 2);
        root.Add(new BackgroundActivityBanner(_bg, _loc), 0, 3);
        root.Add(attachmentsScroll, 0, 4);
        root.Add(analysisScroll, 0, 5);
        root.Add(_messagesScroll, 0, 6);
        root.Add(composer, 0, 7);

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

    private FormattedChatMessageRow ToRow(ChatMessage m)
    {
        var primary = Color.FromArgb(_theme.CurrentTheme.Primary);
        var accent = Color.FromArgb(_theme.CurrentTheme.Accent);
        return new FormattedChatMessageRow
        {
            Message = m,
            FormattedContent = MarkdownLatexFormatter.Format(m.Content, primary, accent)
        };
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Chat"];
        _promptEntry.Placeholder = _loc["Chat_Placeholder"];
        _sendBtn.Text = _loc["Chat_Send"];
        _emptyStateLabel.Text = _loc["Chat_EmptyState"];

        _analysisBar.Children.Clear();
        AddAnalysisChip(_loc["Analysis_Summary"], BasicAnalysisKind.ExecutiveSummary);
        AddAnalysisChip(_loc["Analysis_Findings"], BasicAnalysisKind.KeyFindings);
        AddAnalysisChip(_loc["Analysis_Methodology"], BasicAnalysisKind.MethodologyOverview);
        AddAnalysisChip(_loc["Analysis_Glossary"], BasicAnalysisKind.GlossaryAndTerms);
        AddAnalysisChip(_loc["Analysis_Citations"], BasicAnalysisKind.CitationExtraction);

        // Strictly show plugin actions ONLY when installed & enabled
        if (_plugins.GetEnabledCapabilities<IVisualizationPlugin>().Count > 0)
            AddPluginToolbarChip("❖ Diagram", RunDiagramPluginAsync);
        if (_plugins.GetEnabledCapabilities<IAnalysisPlugin>().Count > 0)
            AddPluginToolbarChip("◈ Deep Analysis", RunDeepAnalysisPluginAsync);
        if (_plugins.GetEnabledCapabilities<IMultiAiPlugin>().Count > 0)
            AddPluginToolbarChip("⊞ Multi-AI", RunMultiAiPluginAsync);
        if (_plugins.GetEnabledCapabilities<IResearchToolPlugin>().Any(p => p.Manifest.Id == "mra.plugin.researchtools"))
            AddPluginToolbarChip("✦ Tools", RunResearchToolsPluginAsync);
    }

    private void AddAnalysisChip(string label, BasicAnalysisKind kind)
    {
        var btn = new Button { Text = label, FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 14 };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += async (_, _) => await RunBasicAnalysisAsync(kind, label);
        _analysisBar.Children.Add(btn);
    }

    private void AddPluginToolbarChip(string label, Func<Task> handler)
    {
        var btn = new Button { Text = label, FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 14 };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "PrimaryColor");
        btn.SetDynamicResource(Button.TextColorProperty, "PrimaryTextColor");
        btn.Clicked += async (_, _) => await handler();
        _analysisBar.Children.Add(btn);
    }

    private async Task RefreshStateAsync()
    {
        if (!await _refreshLock.WaitAsync(0)) return;
        try
        {
            _sessions = await Task.Run(() => _state.GetAllSessionsAsync());
            _suppressSessionChange = true;
            try
            {
                _sessionPicker.ItemsSource = _sessions.Select(s => s.Title).ToList();
                var sIdx = _sessions.FindIndex(s => s.Id == _state.ActiveSession.Id);
                if (sIdx >= 0) _sessionPicker.SelectedIndex = sIdx;
            }
            finally { _suppressSessionChange = false; }

            _profiles = await Task.Run(() => _db.GetProviderProfilesAsync());
            _modelPicker.ItemsSource = _profiles.Select(p => $"{p.Name} ({p.Model})").ToList();
            var activeIdx = _profiles.FindIndex(p => p.Id == _state.ActiveProfile?.Id);
            if (activeIdx >= 0) _modelPicker.SelectedIndex = activeIdx;
            else if (_profiles.Count > 0) _modelPicker.SelectedIndex = 0;

            await RefreshAttachmentsAsync();
            await LoadSessionMessagesAsync();
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task RefreshAttachmentsAsync()
    {
        // Always fetch data BEFORE mutating UI children so there is never an async yield mid-mutation
        var attachedIds = _state.ActiveSession.AttachedDocumentIds.ToHashSet();
        var allMeta = await Task.Run(() => _db.GetDocumentsMetadataAsync());
        var docs = allMeta.Where(d => attachedIds.Contains(d.Id)).ToList();

        _clearDocsBtn.IsVisible = docs.Count > 0;
        _attachmentsBar.Children.Clear();

        foreach (var doc in docs)
        {
            var chip = new Button
            {
                Text = $"◫ {Truncate(doc.Title, 22)}  ✕",
                FontSize = 11,
                Padding = new Thickness(8, 4),
                CornerRadius = 12
            };
            chip.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
            chip.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
            chip.Clicked += async (_, _) =>
            {
                var pdfPlugin = _plugins.GetEnabledCapabilities<IResearchToolPlugin>()
                    .FirstOrDefault(p => p.Manifest.Id == "mra.plugin.pdfreader");
                if (pdfPlugin is not null)
                {
                    var choice = await DisplayActionSheetAsync(doc.Title, _loc["Common_Close"], null, "Read & Annotate", "Detach from Chat");
                    if (choice == "Read & Annotate")
                    {
                        var fullDoc = await Task.Run(() => _db.GetDocumentByIdAsync(doc.Id)) ?? doc;
                        await Navigation.PushModalAsync(new PdfReaderModalPage(fullDoc, pdfPlugin));
                    }
                    else if (choice == "Detach from Chat")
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

    private async Task OpenAttachDocsModalAsync()
    {
        var allDocs = await Task.Run(() => _db.GetDocumentsMetadataAsync());
        var allFolders = await Task.Run(() => _db.GetWatchedFoldersAsync());
        var attached = _state.ActiveSession.AttachedDocumentIds.ToHashSet();
        await Navigation.PushModalAsync(new AttachDocumentsModalPage(
            allDocs,
            allFolders,
            attached,
            ids => _state.AttachDocumentsAsync(ids),
            id => _state.DetachDocumentAsync(id)));
    }

    private async Task ClearAllAttachmentsAsync()
    {
        foreach (var id in _state.ActiveSession.AttachedDocumentIds.ToList())
            await _state.DetachDocumentAsync(id);
    }

    private void AppendMessageCard(FormattedChatMessageRow row)
    {
        _messages.Add(row);
        _emptyStateLabel.IsVisible = false;

        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 1,
            Padding = new Thickness(14, 10)
        };
        card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

        var roleLabel = new Label { Text = row.RoleLabel, FontSize = 11, FontAttributes = FontAttributes.Bold };
        roleLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        var contentLabel = new Label { FormattedText = row.FormattedContent, FontSize = 13.5, LineBreakMode = LineBreakMode.WordWrap };
        card.Content = new VerticalStackLayout { Spacing = 5, Children = { roleLabel, contentLabel } };
        _messagesStack.Children.Add(card);
        _loadedMessageCount = _messages.Count;
        _ = ScrollToBottomAsync();
    }

    private async Task ScrollToBottomAsync()
    {
        await Task.Delay(60);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var target = _messagesStack.Children.LastOrDefault() as Element;
                if (target is not null)
                    await _messagesScroll.ScrollToAsync(target, ScrollToPosition.End, animated: true);
            }
            catch { }
        });
    }

    private async Task LoadSessionMessagesAsync()
    {
        var msgs = await Task.Run(() => _db.GetChatMessagesAsync(_state.ActiveSession.Id));
        if (_loadedSessionId == _state.ActiveSession.Id && _loadedMessageCount == msgs.Count)
            return;

        _loadedSessionId = _state.ActiveSession.Id;
        _loadedMessageCount = msgs.Count;
        _messages.Clear();
        _messagesStack.Children.Clear();
        _emptyStateLabel.IsVisible = msgs.Count == 0;
        foreach (var m in msgs) AppendMessageCard(ToRow(m));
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

        // Auto-title brand new chats from the first user prompt (ChatGPT-style)
        if (_messages.Count == 0 && (_state.ActiveSession.Title.StartsWith("New Chat") || _state.ActiveSession.Title.StartsWith("Chat ")))
        {
            var autoTitle = Truncate(text, 36);
            await _state.RenameActiveSessionAsync(autoTitle);
        }

        var userMsg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = "user", Content = text };
        AppendMessageCard(ToRow(userMsg));
        await _db.AddChatMessageAsync(userMsg);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        int estInputTokens = 0;
        try
        {
            var limits = await AiLimitsConfig.LoadAsync(_db);

            // Apply user-configured history window & character limits
            var recentHistory = limits.MaxHistoryTurns == 0
                ? new List<(string, string)> { ("user", text) }
                : _messages
                    .Where(m => m.Message.Role is "user" or "assistant")
                    .TakeLast(limits.MaxHistoryTurns)
                    .Select(m => (m.Message.Role, m.Message.Content.Length > limits.MaxCharsPerHistoryMessage
                        ? m.Message.Content[..limits.MaxCharsPerHistoryMessage]
                        : m.Message.Content))
                    .ToList();

            var isTrivialGreeting = limits.SkipContextOnGreetings && text.Length <= 14 && (
                text.Equals("hi", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("hello", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("thanks", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("thank you", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("ok", StringComparison.OrdinalIgnoreCase));

            var answer = await _bg.EnqueueAsync(
                $"Chat ({profile!.Model})",
                "AI",
                async (progress, ct) =>
                {
                    var context = string.Empty;
                    if (!isTrivialGreeting && _state.ActiveSession.AttachedDocumentIds.Count > 0)
                    {
                        progress.Report((0.2, "Retrieving relevant sections..."));
                        context = await _contextBuilder.BuildContextAsync(
                            _state.ActiveSession.AttachedDocumentIds,
                            text,
                            maxTotalChars: limits.MaxContextChars,
                            maxChunks: limits.MaxChunksRetrieved,
                            ct: ct);
                    }
                    var sysPrompt = string.IsNullOrWhiteSpace(context)
                        ? "You are a concise, precise research assistant. Use clean Markdown."
                        : $"Answer concisely using the sources below; cite [1], [2].\n\n{context}";

                    estInputTokens = (sysPrompt.Length + recentHistory.Sum(h => h.Item2.Length)) / 4;
                    progress.Report((0.45, $"Waiting for {profile.Model}..."));
                    var sb = new StringBuilder();
                    await foreach (var token in _ai.StreamCompleteAsync(profile, recentHistory, sysPrompt, ct))
                        sb.Append(token);
                    return UnifiedAiClient.CleanReasoningTags(sb.ToString());
                });

            sw.Stop();
            _ = _db.RecordAiUsageAsync(profile.Name, profile.Model, estInputTokens, answer.Length / 4, sw.ElapsedMilliseconds, true);

            var assistantMsg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = "assistant",
                ModelLabel = profile.Model,
                Content = answer
            };
            AppendMessageCard(ToRow(assistantMsg));
            await _db.AddChatMessageAsync(assistantMsg);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _ = _db.RecordAiUsageAsync(profile!.Name, profile.Model, estInputTokens, 0, sw.ElapsedMilliseconds, false);
            AppendMessageCard(ToRow(new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = "system",
                Content = FriendlyErrorHelper.FormatAiError(ex, profile)
            }));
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
                (_, ct) => _analysis.AnalyzeAsync(profile!, kind, _state.ActiveSession.AttachedDocumentIds, ct: ct));

            var msg = new ChatMessage
            {
                SessionId = _state.ActiveSession.Id,
                Role = $"assistant · {label}",
                ModelLabel = profile!.Model,
                Content = result
            };
            AppendMessageCard(ToRow(msg));
            await _db.AddChatMessageAsync(msg);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, profile), _loc["Common_Close"]);
        }
        finally { _isBusy = false; }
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
            var msg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = $"assistant · {action.FallbackTitle}", Content = res.Success ? res.ContentMarkdown : res.ErrorMessage ?? "Error" };
            AppendMessageCard(ToRow(msg));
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
            AppendMessageCard(ToRow(msg));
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
            var msg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = $"assistant · {selected.FallbackTitle}", Content = res.Success ? res.ContentMarkdown : res.ErrorMessage ?? "Error" };
            AppendMessageCard(ToRow(msg));
            await _db.AddChatMessageAsync(msg);
            if (res.Success && (selected.ActionId is "voice_brief" or "podcast_debate"))
                _ = TextToSpeech.Default.SpeakAsync(res.ContentMarkdown);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
    }

    private async Task ExportChatToObsidianMarkdownAsync()
    {
        if (_messages.Count == 0)
        {
            await DisplayAlertAsync("Export Markdown", "No messages in this chat to export yet.", _loc["Common_Close"]);
            return;
        }

        var docs = await Task.Run(() => _db.GetDocumentsByIdsAsync(_state.ActiveSession.AttachedDocumentIds));
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine($"title: \"{_state.ActiveSession.Title.Replace("\"", "'")}\"");
        sb.AppendLine($"exported: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"sources_count: {docs.Count}");
        sb.AppendLine("tags: [mra, research]");
        sb.AppendLine("---\n");
        sb.AppendLine($"# {_state.ActiveSession.Title}\n");

        if (docs.Count > 0)
        {
            sb.AppendLine("## Sources");
            for (int i = 0; i < docs.Count; i++)
                sb.AppendLine($"- [{i + 1}] **{docs[i].Title}** ({docs[i].Year?.ToString() ?? "n.d."})");
            sb.AppendLine();
        }

        sb.AppendLine("## Conversation\n");
        foreach (var row in _messages)
        {
            sb.AppendLine($"### {row.RoleLabel}");
            sb.AppendLine(row.Message.Content);
            sb.AppendLine();
        }

        var md = sb.ToString();
        await Clipboard.Default.SetTextAsync(md);
        var exportDir = System.IO.Path.Combine(FileSystem.AppDataDirectory, "exports");
        Directory.CreateDirectory(exportDir);
        var safeTitle = string.Concat(_state.ActiveSession.Title.Take(40).Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var outPath = System.IO.Path.Combine(exportDir, $"{safeTitle}_{DateTime.Now:yyyyMMdd_HHmm}.md");
        await File.WriteAllTextAsync(outPath, md);
        await DisplayAlertAsync("Exported to Markdown", $"Copied Obsidian Markdown to clipboard and saved to:\n{outPath}", _loc["Common_Close"]);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
