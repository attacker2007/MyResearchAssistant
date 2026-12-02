using System.Collections.ObjectModel;
using System.Text;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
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
    private readonly NaturalTtsService _tts;
    private readonly TtsPlayerBar _ttsBar;

    private readonly List<FormattedChatMessageRow> _messages = [];
    private readonly Picker _sessionPicker = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Button _newChatBtn = new() { Text = "+ New", FontSize = 11.5, Padding = new Thickness(10, 5), CornerRadius = 6 };
    private readonly Button _moreChatBtn = new() { Text = "⋯", FontSize = 13, Padding = new Thickness(10, 4), CornerRadius = 6 };
    private readonly Picker _modelPicker = new() { VerticalOptions = LayoutOptions.Center };

    private readonly HorizontalStackLayout _attachmentsBar = new() { Spacing = 6, VerticalOptions = LayoutOptions.Center };
    private readonly Button _attachDocsBtn = new() { Text = "+ Attach Docs / Folder", FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 12 };
    private readonly Button _clearDocsBtn = new() { Text = "Clear All", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 12, IsVisible = false };
    private readonly Label _emptyStateLabel = new() { FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(24) };
    private readonly Entry _promptEntry = new();
    private readonly Button _sendBtn = new() { CornerRadius = 8, Padding = new Thickness(14, 8) };
    private readonly FlexLayout _analysisBar = new() { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row, AlignItems = FlexAlignItems.Center };
    private readonly VerticalStackLayout _messagesStack = new() { Spacing = 8, BackgroundColor = Colors.Transparent };
    private readonly ScrollView _messagesScroll;
    private readonly HorizontalStackLayout _chatLoadingBar = new() { Spacing = 8, IsVisible = false, Padding = new Thickness(4, 2) };
    private readonly ActivityIndicator _chatSpinner = new() { IsRunning = false, HeightRequest = 18, WidthRequest = 18 };
    private readonly Label _chatLoadingLabel = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };
    private readonly Border _firstRunBanner = new() { IsVisible = false, StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12, 8) };
    private readonly Label _firstRunLabel = new() { FontSize = 12.5, VerticalOptions = LayoutOptions.Center };
    private readonly Button _firstRunSettingsBtn = new() { FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 6 };
    private readonly Button _loadOlderBtn = new() { IsVisible = false, FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = 12, HorizontalOptions = LayoutOptions.Center };
    private List<ChatMessage> _hiddenOlderMessages = [];
    private const int InitialMessagePageSize = 40;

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
        LocalizationService loc,
        NaturalTtsService tts)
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
        _tts = tts;
        _ttsBar = new TtsPlayerBar(_tts, PickTtsVoiceAsync);

        _emptyStateLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _attachDocsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _attachDocsBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        _clearDocsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _clearDocsBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        _attachDocsBtn.Clicked += async (_, _) => await OpenAttachDocsModalAsync();
        _clearDocsBtn.Clicked += async (_, _) => await ClearAllAttachmentsAsync();
        _newChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _newChatBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        SemanticProperties.SetDescription(_newChatBtn, "Start a new chat session");
        _moreChatBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _moreChatBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        SemanticProperties.SetDescription(_moreChatBtn, "More chat options: rename, export, or delete");

        _firstRunBanner.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
        _firstRunBanner.SetDynamicResource(Border.StrokeProperty, "AccentColor");
        _firstRunSettingsBtn.Clicked += async (_, _) => { if (Shell.Current is not null) await Shell.Current.GoToAsync("//settings"); };
        var frGrid = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)], ColumnSpacing = 10 };
        frGrid.Add(_firstRunLabel, 0, 0);
        frGrid.Add(_firstRunSettingsBtn, 1, 0);
        _firstRunBanner.Content = frGrid;

        _loadOlderBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _loadOlderBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        _loadOlderBtn.Clicked += (_, _) => LoadOlderMessagesBatch();

        _sessionPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressSessionChange) return;
            if (_sessionPicker.SelectedIndex >= 0 && _sessionPicker.SelectedIndex < _sessions.Count)
                await _state.SelectSessionAsync(_sessions[_sessionPicker.SelectedIndex].Id);
        };

        _newChatBtn.Clicked += async (_, _) => await _state.StartNewSessionAsync();
        _moreChatBtn.Clicked += async (_, _) =>
        {
            var choice = await DisplayActionSheetAsync(_state.ActiveSession.Title, _loc["Common_Close"], null,
                "Rename Chat", "Export to Markdown (.md)", "Delete Chat");
            if (choice == "Rename Chat")
            {
                var title = await DisplayPromptAsync("Rename Chat", "Enter a new chat title:", initialValue: _state.ActiveSession.Title);
                if (!string.IsNullOrWhiteSpace(title)) await _state.RenameActiveSessionAsync(title);
            }
            else if (choice == "Export to Markdown (.md)")
            {
                await ExportChatToObsidianMarkdownAsync();
            }
            else if (choice == "Delete Chat")
            {
                var confirm = await DisplayAlertAsync("Delete Chat", $"Delete '{_state.ActiveSession.Title}' and its messages?", "Delete", "Cancel");
                if (confirm) await _state.DeleteActiveSessionAsync();
            }
        };

        _modelPicker.SelectedIndexChanged += (_, _) =>
        {
            if (_modelPicker.SelectedIndex >= 0 && _modelPicker.SelectedIndex < _profiles.Count)
                _state.ActiveProfile = _profiles[_modelPicker.SelectedIndex];
        };

        _sendBtn.Clicked += async (_, _) => await SendMessageAsync();
        _promptEntry.Completed += async (_, _) => await SendMessageAsync();

        // Native ScrollView with Windows mouse-wheel & hit-test fix so scrolling works smoothly over every pixel
        _messagesScroll = new ScrollView
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Always,
            Padding = new Thickness(0, 4, 14, 12),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                BackgroundColor = Colors.Transparent,
                Children = { _firstRunBanner, _loadOlderBtn, _emptyStateLabel, _messagesStack }
            }
        };
#if WINDOWS
        _messagesScroll.HandlerChanged += (s, _) =>
        {
            if (s is ScrollView mv && mv.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
            {
                sv.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Enabled;
                sv.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Auto;
                sv.IsVerticalScrollChainingEnabled = true;
                sv.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
                sv.AddHandler(
                    Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent,
                    new Microsoft.UI.Xaml.Input.PointerEventHandler((sender, args) =>
                    {
                        if (args.Handled) return;
                        var pt = args.GetCurrentPoint(sv);
                        var delta = pt.Properties.MouseWheelDelta;
                        if (delta != 0 && sv.ScrollableHeight > 0)
                        {
                            var next = Math.Clamp(sv.VerticalOffset - (delta * 0.65), 0, sv.ScrollableHeight);
                            sv.ChangeView(null, next, null, true);
                            args.Handled = true;
                        }
                    }),
                    handledEventsToo: false);
            }
        };
#endif

        _chatLoadingLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _chatLoadingBar.Children.Add(_chatSpinner);
        _chatLoadingBar.Children.Add(_chatLoadingLabel);

        // Compact Row 0: Chat Picker + New + More | Model Picker
        var chatRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 6
        };
        chatRow.Add(_sessionPicker, 0, 0);
        chatRow.Add(_newChatBtn, 1, 0);
        chatRow.Add(_moreChatBtn, 2, 0);
        chatRow.Add(_modelPicker, 3, 0);

        var composer = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        composer.Add(_promptEntry, 0, 0);
        composer.Add(_sendBtn, 1, 0);

        var root = new Grid
        {
            Padding = new Thickness(12, 8, 12, 10),
            RowSpacing = 6,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto), // Compact Chat + Model bar
                new RowDefinition(GridLength.Auto), // Slim activity pill
                new RowDefinition(GridLength.Auto), // Attached docs
                new RowDefinition(GridLength.Auto), // Wrapped dropdowns + active plugins (never cropped!)
                new RowDefinition(GridLength.Star), // Spacious messages viewport
                new RowDefinition(GridLength.Auto), // Live loading indicator bar
                new RowDefinition(GridLength.Auto), // Natural TTS Mini Player (auto-hides when stopped)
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
            HeightRequest = 36,
            Content = attachmentsRow
        };

        root.Add(chatRow, 0, 0);
        root.Add(new BackgroundActivityBanner(_bg, _loc), 0, 1);
        root.Add(attachmentsScroll, 0, 2);
        root.Add(_analysisBar, 0, 3);
        root.Add(_messagesScroll, 0, 4);
        root.Add(_chatLoadingBar, 0, 5);
        root.Add(_ttsBar, 0, 6);
        root.Add(composer, 0, 7);

        Content = root;

        _state.StateChanged += () => MainThread.BeginInvokeOnMainThread(async () => await RefreshStateAsync());
        _plugins.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        _theme.FontScaleChanged += _ => MainThread.BeginInvokeOnMainThread(async () => { _loadedMessageCount = -1; await LoadSessionMessagesAsync(); });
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

    private void SetChatLoading(bool active, string message = "")
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _chatLoadingBar.IsVisible = active;
            _chatSpinner.IsRunning = active;
            _chatLoadingLabel.Text = message;
        });
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Chat"];
        _promptEntry.Placeholder = _loc["Chat_Placeholder"];
        _sendBtn.Text = _loc["Chat_Send"];
        _emptyStateLabel.Text = _loc["Chat_EmptyState"];
        _firstRunLabel.Text = _loc["Chat_FirstRunPrompt"];
        _firstRunSettingsBtn.Text = _loc["Chat_OpenSettings"];

        _analysisBar.Children.Clear();

        // 1. Unified Analyze Dropdown (Built-in + any enabled Deep Analysis plugin — replaces 5+ buttons & popups!)
        var analyzeItems = new List<(string Label, Func<Task> Run)>
        {
            (_loc["Analysis_Summary"], () => RunBasicAnalysisAsync(BasicAnalysisKind.ExecutiveSummary, _loc["Analysis_Summary"])),
            (_loc["Analysis_Findings"], () => RunBasicAnalysisAsync(BasicAnalysisKind.KeyFindings, _loc["Analysis_Findings"])),
            (_loc["Analysis_Methodology"], () => RunBasicAnalysisAsync(BasicAnalysisKind.MethodologyOverview, _loc["Analysis_Methodology"])),
            (_loc["Analysis_Glossary"], () => RunBasicAnalysisAsync(BasicAnalysisKind.GlossaryAndTerms, _loc["Analysis_Glossary"])),
            (_loc["Analysis_Citations"], () => RunBasicAnalysisAsync(BasicAnalysisKind.CitationExtraction, _loc["Analysis_Citations"]))
        };
        foreach (var deepPlugin in _plugins.GetEnabledCapabilities<IAnalysisPlugin>())
        {
            var dp = deepPlugin;
            foreach (var act in dp.Actions)
            {
                var captured = act;
                analyzeItems.Add(($"◈ {captured.FallbackTitle}", () => RunDeepAnalysisActionAsync(dp, captured)));
            }
        }
        AddDropdownAction(_loc["Chat_AnalyzeDropdown"], analyzeItems);

        // 2. Diagram Dropdown (only when Mind Maps plugin is enabled — no popup!)
        var viz = _plugins.GetEnabledCapabilities<IVisualizationPlugin>().FirstOrDefault();
        if (viz is not null)
        {
            var diagItems = viz.DiagramTypes
                .Select(d => (d.FallbackTitle, (Func<Task>)(() => RunDiagramActionAsync(viz, d))))
                .ToList();
            AddDropdownAction(_loc["Chat_DiagramDropdown"], diagItems);
        }

        // 3. Chat-only Research Tool Dropdowns (strictly excludes PDF/Web/RefManager plugins which live in Plugins/Documents!)
        foreach (var toolPlugin in _plugins.GetEnabledCapabilities<IResearchToolPlugin>()
                     .Where(p => p.Manifest.PrimarySlot == PluginIntegrationSlot.ChatToolbar
                                 && p.Manifest.Id is not ("mra.plugin.pdfreader" or "mra.plugin.refmanagers" or "mra.plugin.webviewer")))
        {
            var captured = toolPlugin;
            var shortName = captured.Manifest.Id == "mra.plugin.researchtools" ? "Tools" : captured.Manifest.FallbackName;
            var toolItems = captured.Tools
                .Select(t => (t.FallbackTitle, (Func<Task>)(() => RunChatToolActionAsync(captured, t))))
                .ToList();
            AddDropdownAction($"{captured.Manifest.IconGlyph} {shortName} ▾", toolItems);
        }

        // 4. Multi-AI Arena shortcut (opens dedicated Multi-AI sub-tab in Plugins!)
        if (_plugins.GetEnabledCapabilities<IMultiAiPlugin>().Count > 0)
            AddPluginToolbarChip(_loc["Chat_MultiAiShortcut"], OpenMultiAiArenaTabAsync);
    }

    private void AddDropdownAction(string headerLabel, List<(string Label, Func<Task> Run)> actions)
    {
        var items = new List<string> { headerLabel };
        items.AddRange(actions.Select(a => a.Label));

        var picker = new Picker
        {
            ItemsSource = items,
            SelectedIndex = 0,
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 4),
            VerticalOptions = LayoutOptions.Center
        };
        bool resetting = false;
        picker.SelectedIndexChanged += async (_, _) =>
        {
            if (resetting || picker.SelectedIndex <= 0) return;
            var idx = picker.SelectedIndex - 1;
            resetting = true;
            picker.SelectedIndex = 0;
            resetting = false;
            if (idx >= 0 && idx < actions.Count)
                await actions[idx].Run();
        };
        _analysisBar.Children.Add(picker);
    }

    private void AddPluginToolbarChip(string label, Func<Task> handler)
    {
        var btn = new Button { Text = label, FontSize = 12, Padding = new Thickness(10, 4), CornerRadius = 14, BorderWidth = 1, Margin = new Thickness(0, 0, 6, 4) };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceColor");
        btn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        btn.SetDynamicResource(Button.BorderColorProperty, "AccentColor");
        btn.Clicked += async (_, _) => await handler();
        _analysisBar.Children.Add(btn);
    }

    private async Task OpenMultiAiArenaTabAsync()
    {
        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("//plugins");
            if (Shell.Current.CurrentPage is PluginsPage pp)
                pp.SelectSubTab("multiai");
        }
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
            _firstRunBanner.IsVisible = _profiles.Count == 0;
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

    private Border BuildMessageCard(FormattedChatMessageRow row)
    {
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 1,
            Padding = new Thickness(14, 10)
        };
        card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

        var roleLabel = new Label { Text = row.RoleLabel, FontSize = 11, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        roleLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        View headerView = roleLabel;
        if (row.Message.Role.StartsWith("assistant", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.Message.Content))
        {
            var msgText = row.Message.Content;
            var msgRole = row.RoleLabel;

            var copyBtn = new Button { Text = _loc["Chat_Copy"], FontSize = 10.5, Padding = new Thickness(8, 2), CornerRadius = 6 };
            copyBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
            copyBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
            SemanticProperties.SetDescription(copyBtn, "Copy assistant message to clipboard");
            copyBtn.Clicked += async (_, _) =>
            {
                await Clipboard.Default.SetTextAsync(msgText);
                copyBtn.Text = _loc["Chat_Copied"];
                await Task.Delay(1400);
                copyBtn.Text = _loc["Chat_Copy"];
            };

            var retryBtn = new Button { Text = _loc["Chat_Regenerate"], FontSize = 10.5, Padding = new Thickness(8, 2), CornerRadius = 6 };
            retryBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
            retryBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
            SemanticProperties.SetDescription(retryBtn, "Regenerate last answer");
            retryBtn.Clicked += async (_, _) => await RegenerateLastAnswerAsync();

            var listenBtn = new Button { Text = _loc["Chat_Listen"], FontSize = 10.5, Padding = new Thickness(8, 2), CornerRadius = 6 };
            listenBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
            listenBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
            SemanticProperties.SetDescription(listenBtn, "Read this message aloud");
            listenBtn.Clicked += async (_, _) => await _tts.SpeakAsync(msgText, msgRole);

            var actions = new HorizontalStackLayout { Spacing = 4, Children = { copyBtn, retryBtn, listenBtn } };

            var hdrGrid = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };
            hdrGrid.Add(roleLabel, 0, 0);
            hdrGrid.Add(actions, 1, 0);
            headerView = hdrGrid;
        }

        var primary = Color.FromArgb(_theme.CurrentTheme.Primary);
        var accent = Color.FromArgb(_theme.CurrentTheme.Accent);
        var richContent = MarkdownLatexFormatter.BuildRichContentView(row.Message.Content, primary, accent, _theme.FontScale);

        card.Content = new VerticalStackLayout { Spacing = 6, Children = { headerView, richContent } };
        return card;
    }

    private void AppendMessageCard(FormattedChatMessageRow row, bool scrollToBottom = true)
    {
        _messages.Add(row);
        _emptyStateLabel.IsVisible = false;
        _messagesStack.Children.Add(BuildMessageCard(row));
        _loadedMessageCount = _messages.Count + _hiddenOlderMessages.Count;
        if (scrollToBottom) _ = ScrollToBottomAsync();
    }

    private void LoadOlderMessagesBatch()
    {
        if (_hiddenOlderMessages.Count == 0) return;
        var take = Math.Min(InitialMessagePageSize, _hiddenOlderMessages.Count);
        var batch = _hiddenOlderMessages.Skip(_hiddenOlderMessages.Count - take).ToList();
        _hiddenOlderMessages.RemoveRange(_hiddenOlderMessages.Count - take, take);

        for (int i = batch.Count - 1; i >= 0; i--)
        {
            var row = ToRow(batch[i]);
            _messages.Insert(0, row);
            _messagesStack.Children.Insert(0, BuildMessageCard(row));
        }

        _loadOlderBtn.IsVisible = _hiddenOlderMessages.Count > 0;
        if (_loadOlderBtn.IsVisible)
            _loadOlderBtn.Text = $"{_loc["Chat_LoadOlder"]} ({_hiddenOlderMessages.Count})";
    }

    private async Task RegenerateLastAnswerAsync()
    {
        if (_isBusy) return;
        var lastUser = _messages.LastOrDefault(m => m.Message.Role == "user")?.Message.Content;
        if (string.IsNullOrWhiteSpace(lastUser)) return;
        _promptEntry.Text = lastUser;
        await SendMessageAsync();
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
        _hiddenOlderMessages.Clear();
        _emptyStateLabel.IsVisible = msgs.Count == 0;

        if (msgs.Count > InitialMessagePageSize)
        {
            _hiddenOlderMessages = msgs.Take(msgs.Count - InitialMessagePageSize).ToList();
            _loadOlderBtn.IsVisible = true;
            _loadOlderBtn.Text = $"{_loc["Chat_LoadOlder"]} ({_hiddenOlderMessages.Count})";
            msgs = msgs.Skip(msgs.Count - InitialMessagePageSize).ToList();
        }
        else
        {
            _loadOlderBtn.IsVisible = false;
        }

        foreach (var m in msgs) AppendMessageCard(ToRow(m), scrollToBottom: false);
        if (msgs.Count > 0) _ = ScrollToBottomAsync();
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
        SetChatLoading(true, $"Thinking with {profile!.Model}...");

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
                    var customPersona = (await _db.GetSettingAsync("ai.system_prompt", ct))?.Trim();
                    var baseSys = string.IsNullOrWhiteSpace(customPersona)
                        ? "You are a concise, precise research assistant. Use clean Markdown."
                        : customPersona;
                    var sysPrompt = string.IsNullOrWhiteSpace(context)
                        ? baseSys
                        : $"{baseSys}\n\nUse the sources below and cite [1], [2]:\n\n{context}";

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
            SetChatLoading(false);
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
        SetChatLoading(true, $"Running {label}...");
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
        finally
        {
            _isBusy = false;
            SetChatLoading(false);
        }
    }

    private async Task<List<PluginDocumentInput>> GetAttachedOrChatContextDocsAsync()
    {
        var docs = await Task.Run(() => _db.GetDocumentsByIdsAsync(_state.ActiveSession.AttachedDocumentIds));
        var list = docs.Select(d => new PluginDocumentInput(d.Id, d.Title, d.Authors, d.Year,
            string.IsNullOrWhiteSpace(d.FullText) ? d.Abstract : d.FullText, d.Doi, d.SourceUrl)).ToList();

        // Automatically include current chat transcript so plugins ALWAYS link directly to what you're doing!
        if (_messages.Count > 0)
        {
            var chatText = string.Join("\n\n", _messages.TakeLast(8).Select(m => $"{m.RoleLabel}: {m.Message.Content}"));
            list.Add(new PluginDocumentInput(_state.ActiveSession.Id, $"Current Chat: {_state.ActiveSession.Title}", "Chat", DateTime.Now.Year, chatText));
        }
        return list;
    }

    private async Task RunDiagramActionAsync(IVisualizationPlugin viz, PluginActionDescriptor diag)
    {
        var inputs = await GetAttachedOrChatContextDocsAsync();
        string? topic = _promptEntry.Text?.Trim();
        if (inputs.Count == 0 && string.IsNullOrWhiteSpace(topic))
        {
            topic = await DisplayPromptAsync(diag.FallbackTitle, "No docs or chat messages yet — enter a topic:");
            if (string.IsNullOrWhiteSpace(topic)) return;
        }

        SetChatLoading(true, $"Generating {diag.FallbackTitle}...");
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
        finally { SetChatLoading(false); }
    }

    private async Task RunDeepAnalysisActionAsync(IAnalysisPlugin analysis, PluginActionDescriptor action)
    {
        var inputs = await GetAttachedOrChatContextDocsAsync();
        if (inputs.Count == 0)
        {
            await DisplayAlertAsync("Deeper Analysis", "Attach a document or start a chat first.", _loc["Common_Close"]);
            return;
        }
        SetChatLoading(true, $"Running {action.FallbackTitle}...");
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
        finally { SetChatLoading(false); }
    }

    private async Task PickTtsVoiceAsync()
    {
        var voices = await _tts.GetAvailableVoicesAsync();
        if (voices.Count == 0)
        {
            await DisplayAlertAsync("TTS Voice", "No additional voices were reported by your operating system.", _loc["Common_Close"]);
            return;
        }

        var top = voices.Take(15).ToList();
        var labels = top.Select(v => $"{v.Name} ({v.Language})").ToArray();
        var choice = await DisplayActionSheetAsync("Select Natural Voice", _loc["Common_Close"], null, labels);
        var idx = Array.IndexOf(labels, choice);
        if (idx >= 0) _tts.SelectVoice(top[idx]);
    }

    private async Task RunChatToolActionAsync(IResearchToolPlugin tool, PluginActionDescriptor selected)
    {
        var inputs = await GetAttachedOrChatContextDocsAsync();
        string? extra = _promptEntry.Text?.Trim();
        if (inputs.Count == 0 && string.IsNullOrWhiteSpace(extra))
        {
            extra = await DisplayPromptAsync(selected.FallbackTitle, selected.FallbackDescription);
            if (string.IsNullOrWhiteSpace(extra)) return;
        }

        SetChatLoading(true, $"Running {selected.FallbackTitle}...");
        try
        {
            var res = await _bg.EnqueueAsync(selected.FallbackTitle, "Plugin",
                (_, ct) => tool.RunToolAsync(selected.ActionId, inputs, extra, ct));
            var msg = new ChatMessage { SessionId = _state.ActiveSession.Id, Role = $"assistant · {selected.FallbackTitle}", Content = res.Success ? res.ContentMarkdown : res.ErrorMessage ?? "Error" };
            AppendMessageCard(ToRow(msg));
            await _db.AddChatMessageAsync(msg);
            if (res.Success && (selected.ActionId is "voice_brief" or "podcast_debate"))
                await _tts.SpeakAsync(res.ContentMarkdown, selected.FallbackTitle);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatAiError(ex, _state.ActiveProfile), _loc["Common_Close"]);
        }
        finally { SetChatLoading(false); }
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
