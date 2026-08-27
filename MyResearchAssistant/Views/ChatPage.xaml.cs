using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;
using MyResearchAssistant.Views.Controls;

namespace MyResearchAssistant.Views
{
    public sealed partial class ChatPage : Page
    {
        private readonly ILLMProvider _llmProvider;
        private readonly IRagPipelineService _ragService;
        private readonly IChatHistoryService _chatHistoryService;
        private readonly IZoteroSyncService _zoteroSyncService;
        private readonly ICustomPaperService _customPaperService;
        private readonly IProjectService _projectService;
        private readonly IZoteroApiService _zoteroApiService;
        private readonly ITextToSpeechService _ttsService;

        private ChatSession? _activeSession;
        private bool _isInspectorVisible = false;
        private bool _isInitializingScope = false;

        private ChatScopeType _currentScopeType = ChatScopeType.AllLibrary;
        private string? _currentScopeId;
        private string? _currentScopeName;
        private HashSet<string>? _currentScopeDocIds;
        private string _selectedModelFlavor = "Deep";

        public ObservableCollection<ChatSession> Sessions { get; } = new ObservableCollection<ChatSession>();
        public ObservableCollection<ChatMessageModel> Messages { get; } = new ObservableCollection<ChatMessageModel>();
        public ObservableCollection<PaperModel> CitedSources { get; } = new ObservableCollection<PaperModel>();

        public ChatPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

            var services = (Application.Current as App)!.Host.Services;
            _llmProvider = services.GetRequiredService<ILLMProvider>();
            _ragService = services.GetRequiredService<IRagPipelineService>();
            _chatHistoryService = services.GetRequiredService<IChatHistoryService>();
            _zoteroSyncService = services.GetRequiredService<IZoteroSyncService>();
            _customPaperService = services.GetRequiredService<ICustomPaperService>();
            _projectService = services.GetRequiredService<IProjectService>();
            _zoteroApiService = services.GetRequiredService<IZoteroApiService>();
            _ttsService = services.GetRequiredService<ITextToSpeechService>();

            CitedSourcesListView.ItemsSource = CitedSources;

            // Wire citation click handler from MarkdownHelper
            MarkdownHelper.CitationClicked += async (citation) =>
            {
                await LoadDocumentForCitationAsync(citation);
            };

            // Start with inspector collapsed for clean view
            PdfViewerColumn.Width = new GridLength(0);
            ToggleInspectorText.Text = "Show Inspector";
            _isInspectorVisible = false;

            this.Loaded += ChatPage_Loaded;
            this.Unloaded += (s, e) => MainWindow.Current?.SetNavPaneVisible(true);
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is ChatScopeNavigationArgs scopeArgs)
            {
                await PopulateScopeComboBoxAsync();

                if (!string.IsNullOrWhiteSpace(scopeArgs.SessionId))
                {
                    await LoadSessionsAsync();
                    var matchSession = Sessions.FirstOrDefault(s => s.Id == scopeArgs.SessionId);
                    if (matchSession != null)
                    {
                        SessionsListView.SelectedItem = matchSession;
                    }
                }

                ApplyNavigationScope(scopeArgs);
            }
            else if (e.Parameter is string action)
            {
                if (action == "NEW_SESSION")
                {
                    await LoadSessionsAsync();
                    await CreateNewSessionAsync();
                    QueryBox?.Focus(FocusState.Programmatic);
                }
                else if (!string.IsNullOrWhiteSpace(action))
                {
                    await LoadSessionsAsync();
                    var matchSession = Sessions.FirstOrDefault(s => s.Id == action);
                    if (matchSession != null)
                    {
                        SessionsListView.SelectedItem = matchSession;
                    }
                }
            }
            else if (e.Parameter is ChatSession session)
            {
                await LoadSessionsAsync();
                var matchSession = Sessions.FirstOrDefault(s => s.Id == session.Id);
                if (matchSession != null)
                {
                    SessionsListView.SelectedItem = matchSession;
                }
            }
        }

        private async void ChatPage_Loaded(object sender, RoutedEventArgs e)
        {
            var settings = AppSettingsService.LoadSettings();
            _selectedModelFlavor = !string.IsNullOrWhiteSpace(settings.DefaultModelFlavor) ? settings.DefaultModelFlavor : "Deep";
            UpdateModelFlavorUI();

            if (Sessions.Count == 0)
            {
                await LoadSessionsAsync();
            }
            await PopulateScopeComboBoxAsync();
        }

        private void DeepFlavorButton_Click(object sender, RoutedEventArgs e)
        {
            _selectedModelFlavor = "Deep";
            UpdateModelFlavorUI();
        }

        private void LightFlavorButton_Click(object sender, RoutedEventArgs e)
        {
            _selectedModelFlavor = "Light";
            UpdateModelFlavorUI();
        }

        private void UpdateModelFlavorUI()
        {
            var isDeep = _selectedModelFlavor.Equals("Deep", StringComparison.OrdinalIgnoreCase);

            DeepFlavorButton.Style = isDeep
                ? (Style)Application.Current.Resources["AccentButtonStyle"]
                : (Style)Application.Current.Resources["DefaultButtonStyle"];

            LightFlavorButton.Style = !isDeep
                ? (Style)Application.Current.Resources["AccentButtonStyle"]
                : (Style)Application.Current.Resources["DefaultButtonStyle"];

            if (_llmProvider is AiProviderManager aiManager)
            {
                var summary = aiManager.GetActiveModelSummary(_selectedModelFlavor);
                ActiveModelBadgeText.Text = $"Active ({_selectedModelFlavor}): {summary}";
            }
            else
            {
                ActiveModelBadgeText.Text = $"Active Tier: {_selectedModelFlavor}";
            }
        }

        private async Task LoadSessionsAsync()
        {
            var currentSelectedId = _activeSession?.Id;
            var sessions = await _chatHistoryService.GetSessionsAsync();
            Sessions.Clear();
            foreach (var s in sessions)
            {
                Sessions.Add(s);
            }

            if (Sessions.Count > 0)
            {
                var toSelect = !string.IsNullOrWhiteSpace(currentSelectedId)
                    ? Sessions.FirstOrDefault(s => s.Id == currentSelectedId) ?? Sessions[0]
                    : Sessions[0];
                SessionsListView.SelectedItem = toSelect;
            }
            else
            {
                await CreateNewSessionAsync();
            }
        }

        private async Task CreateNewSessionAsync()
        {
            var title = _currentScopeType switch
            {
                ChatScopeType.Collection => $"Chat: {_currentScopeName}",
                ChatScopeType.Project => $"Chat: {_currentScopeName}",
                ChatScopeType.Document => $"Chat: {_currentScopeName}",
                _ => "New Research Chat"
            };

            var newSession = await _chatHistoryService.CreateSessionAsync(title);
            Sessions.Insert(0, newSession);
            SessionsListView.SelectedIndex = 0;

            if (_currentScopeType == ChatScopeType.Project && !string.IsNullOrWhiteSpace(_currentScopeId))
            {
                await _projectService.AddChatSessionToProjectAsync(_currentScopeId, newSession.Id);
            }
        }

        private async void NewChatButton_Click(object sender, RoutedEventArgs e)
        {
            await CreateNewSessionAsync();
        }

        private async void SessionsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SessionsListView.SelectedItem is ChatSession session)
            {
                _activeSession = session;
                ActiveSessionTitle.Text = session.Title;
                await LoadMessagesForActiveSessionAsync();
            }
        }

        private async Task LoadMessagesForActiveSessionAsync()
        {
            if (_activeSession == null) return;
            var msgs = await _chatHistoryService.GetMessagesAsync(_activeSession.Id);
            Messages.Clear();
            foreach (var m in msgs)
            {
                Messages.Add(m);
            }
            ScrollChatToBottom();
        }

        private void ScrollChatToBottom()
        {
            this.DispatcherQueue?.TryEnqueue(() =>
            {
                if (Messages.Count > 0)
                {
                    ChatHistory.ScrollIntoView(Messages[Messages.Count - 1]);
                }
            });
        }

        private async void RenameSession_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string sessionId)
            {
                var session = Sessions.FirstOrDefault(s => s.Id == sessionId);
                if (session == null) return;

                var textBox = new TextBox { Text = session.Title, Width = 300 };
                var dialog = new ContentDialog
                {
                    Title = "Rename Chat Session",
                    Content = textBox,
                    PrimaryButtonText = "Save",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = this.XamlRoot
                };

                var res = await dialog.ShowAsync();
                if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(textBox.Text))
                {
                    var newTitle = textBox.Text.Trim();
                    session.Title = newTitle;
                    await _chatHistoryService.UpdateSessionTitleAsync(sessionId, newTitle);
                    if (_activeSession?.Id == sessionId)
                    {
                        ActiveSessionTitle.Text = newTitle;
                    }
                }
            }
        }

        private async void DeleteSession_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string sessionId)
            {
                var dialog = new ContentDialog
                {
                    Title = "Delete Chat Session?",
                    Content = "This will permanently remove the conversation history.",
                    PrimaryButtonText = "Delete",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.XamlRoot
                };

                var res = await dialog.ShowAsync();
                if (res == ContentDialogResult.Primary)
                {
                    await _chatHistoryService.DeleteSessionAsync(sessionId);
                    var session = Sessions.FirstOrDefault(s => s.Id == sessionId);
                    if (session != null)
                    {
                        Sessions.Remove(session);
                    }

                    if (Sessions.Count > 0)
                    {
                        SessionsListView.SelectedIndex = 0;
                    }
                    else
                    {
                        await CreateNewSessionAsync();
                    }
                }
            }
        }

        #region Scope Selection (Collection / Project / Library)

        private async Task PopulateScopeComboBoxAsync()
        {
            _isInitializingScope = true;
            ScopeComboBox.Items.Clear();

            // 1. All Library Option
            var allItem = new ComboBoxItem
            {
                Content = "Entire Library (All Papers)",
                Tag = "ALL"
            };
            ScopeComboBox.Items.Add(allItem);

            // 2. Zotero Collections & Subcollections
            var allPapers = await _zoteroSyncService.GetPapersAsync();
            var categories = allPapers
                .Select(p => p.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c) && c != "General" && c != "RAG Citation")
                .Distinct()
                .OrderBy(c => c)
                .ToList();

            if (categories.Count > 0)
            {
                ScopeComboBox.Items.Add(new ComboBoxItem { Content = "── Zotero Collections ──", IsEnabled = false });
                foreach (var cat in categories)
                {
                    var count = allPapers.Count(p => p.Category.Equals(cat, StringComparison.OrdinalIgnoreCase) || p.Category.StartsWith(cat + " >", StringComparison.OrdinalIgnoreCase));
                    ScopeComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = $"{cat} ({count} papers)",
                        Tag = $"COLL:{cat}"
                    });
                }
            }

            // 3. Projects
            var projects = await _projectService.GetProjectsAsync();
            if (projects.Count > 0)
            {
                ScopeComboBox.Items.Add(new ComboBoxItem { Content = "── Research Projects ──", IsEnabled = false });
                foreach (var proj in projects)
                {
                    ScopeComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = $"{proj.Name} ({proj.ResourceCount} resources)",
                        Tag = $"PROJ:{proj.Id}"
                    });
                }
            }

            if (ScopeComboBox.SelectedIndex < 0)
            {
                ScopeComboBox.SelectedIndex = 0;
            }

            _isInitializingScope = false;

            if (_currentScopeType == ChatScopeType.AllLibrary)
            {
                _currentScopeDocIds = null;
                _currentScopeName = "Entire Library";
                ScopeBadgeText.Text = $"Scope: Entire Library ({allPapers.Count} papers)";
                ResetScopeButton.Visibility = Visibility.Collapsed;
            }
        }

        private async void ScopeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializingScope) return;
            if (ScopeComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                if (tag == "ALL")
                {
                    _currentScopeType = ChatScopeType.AllLibrary;
                    _currentScopeId = null;
                    _currentScopeName = "Entire Library";
                    _currentScopeDocIds = null;

                    var allPapers = await _zoteroSyncService.GetPapersAsync();
                    ScopeBadgeText.Text = $"Scope: Entire Library ({allPapers.Count} papers)";
                    ResetScopeButton.Visibility = Visibility.Collapsed;
                }
                else if (tag.StartsWith("COLL:"))
                {
                    var cat = tag.Substring("COLL:".Length);
                    _currentScopeType = ChatScopeType.Collection;
                    _currentScopeId = cat;
                    _currentScopeName = cat;

                    var allPapers = await _zoteroSyncService.GetPapersAsync();
                    var matching = allPapers
                        .Where(p => p.Category.Equals(cat, StringComparison.OrdinalIgnoreCase) || p.Category.StartsWith(cat + " >", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    _currentScopeDocIds = new HashSet<string>(matching.Select(p => p.ItemId));
                    ScopeBadgeText.Text = $"Scope: {cat} ({_currentScopeDocIds.Count} papers)";
                    ResetScopeButton.Visibility = Visibility.Visible;
                }
                else if (tag.StartsWith("PROJ:"))
                {
                    var projId = tag.Substring("PROJ:".Length);
                    var proj = await _projectService.GetProjectByIdAsync(projId);
                    _currentScopeType = ChatScopeType.Project;
                    _currentScopeId = projId;
                    _currentScopeName = proj?.Name ?? "Project";

                    var resources = proj != null ? await _projectService.GetProjectResourcesAsync(projId) : new List<PaperModel>();
                    _currentScopeDocIds = new HashSet<string>(resources.Select(p => p.ItemId));
                    ScopeBadgeText.Text = $"Scope: {_currentScopeName} ({_currentScopeDocIds.Count} resources)";
                    ResetScopeButton.Visibility = Visibility.Visible;
                }
            }
        }

        private void ApplyNavigationScope(ChatScopeNavigationArgs args)
        {
            _currentScopeType = args.ScopeType;
            _currentScopeId = args.ScopeId;
            _currentScopeName = args.ScopeName;
            _currentScopeDocIds = args.ResourceDocIds;

            string targetTag = args.ScopeType switch
            {
                ChatScopeType.Collection => $"COLL:{args.ScopeId}",
                ChatScopeType.Project => $"PROJ:{args.ScopeId}",
                _ => "ALL"
            };

            for (int i = 0; i < ScopeComboBox.Items.Count; i++)
            {
                if (ScopeComboBox.Items[i] is ComboBoxItem cbi && cbi.Tag?.ToString() == targetTag)
                {
                    ScopeComboBox.SelectedIndex = i;
                    break;
                }
            }

            if (args.ScopeType == ChatScopeType.Collection)
            {
                ScopeBadgeText.Text = $"Scope: {args.ScopeName} ({_currentScopeDocIds?.Count ?? 0} papers)";
                ResetScopeButton.Visibility = Visibility.Visible;
            }
            else if (args.ScopeType == ChatScopeType.Project)
            {
                ScopeBadgeText.Text = $"Scope: {args.ScopeName} ({_currentScopeDocIds?.Count ?? 0} resources)";
                ResetScopeButton.Visibility = Visibility.Visible;
            }
            else if (args.ScopeType == ChatScopeType.Document)
            {
                ScopeBadgeText.Text = $"Scope: {args.ScopeName}";
                ResetScopeButton.Visibility = Visibility.Visible;
            }
            else
            {
                ScopeBadgeText.Text = "Scope: Entire Library (All Papers)";
                ResetScopeButton.Visibility = Visibility.Collapsed;
            }
        }

        private void ResetScopeButton_Click(object sender, RoutedEventArgs e)
        {
            ScopeComboBox.SelectedIndex = 0;
        }

        #endregion

        #region Messaging & RAG

        private async void QueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                await SendMessageAsync();
            }
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            await SendMessageAsync();
        }

        private async Task SendMessageAsync()
        {
            var query = QueryBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(query) || _activeSession == null) return;

            QueryBox.Text = string.Empty;

            var selectedModeTag = (ChatModeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "RAG";
            var modeDisplay = selectedModeTag == "General" ? "General AI" : "Paper RAG";
            var flavorDisplay = _selectedModelFlavor.Equals("Deep", StringComparison.OrdinalIgnoreCase) ? "Deep" : "Light";

            var userMsg = new ChatMessageModel
            {
                SessionId = _activeSession.Id,
                Role = "You",
                Content = query,
                Timestamp = DateTime.Now,
                Mode = $"{modeDisplay} • {flavorDisplay}"
            };
            Messages.Add(userMsg);
            ScrollChatToBottom();
            await _chatHistoryService.AddMessageAsync(userMsg);

            // Update session title if first message
            if (_activeSession.Title == "New Research Chat" || _activeSession.Title.StartsWith("Default Research Chat"))
            {
                var newTitle = query.Length > 30 ? query.Substring(0, 30) + "..." : query;
                _activeSession.Title = newTitle;
                ActiveSessionTitle.Text = newTitle;
                await _chatHistoryService.UpdateSessionTitleAsync(_activeSession.Id, newTitle);
            }

            var thinkingMsg = new ChatMessageModel
            {
                SessionId = _activeSession.Id,
                Role = "Assistant",
                IsThinking = true,
                ThinkingStep = "Initializing query pipeline...",
                Timestamp = DateTime.Now,
                Mode = $"{modeDisplay} • {flavorDisplay}"
            };
            Messages.Add(thinkingMsg);
            ScrollChatToBottom();

            var stopwatch = Stopwatch.StartNew();
            var liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            liveTimer.Tick += (s, ev) =>
            {
                thinkingMsg.ElapsedSeconds = stopwatch.Elapsed.TotalSeconds;
            };
            liveTimer.Start();

            try
            {
                string answer;
                var citations = new List<string>();

                Action<string> updateProgress = (statusMsg) =>
                {
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        thinkingMsg.ThinkingStep = statusMsg;
                    });
                };

                var personaTag = (PersonaComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "General";
                var personaInstruction = personaTag switch
                {
                    "PeerReviewer" => "\n[Role Instruction: You are a rigorous, highly critical academic peer reviewer. Scrutinize methodology, identify edge cases, demand empirical evidence, and highlight assumptions and potential threats to validity.]",
                    "Tutor" => "\n[Role Instruction: You are an engaging, supportive undergraduate professor. Explain complex concepts using intuitive analogies, step-by-step breakdowns, and clear examples without compromising accuracy.]",
                    "GrantWriter" => "\n[Role Instruction: You are an expert grant proposal and research funding strategist. Frame insights in terms of broader impact, strategic significance, novel contributions, and measurable deliverables.]",
                    "CodeExtractor" => "\n[Role Instruction: You are an expert software engineer and algorithm analyst. Focus on extracting actionable algorithms, mathematical formalisms, pseudocode, and technical implementation steps.]",
                    _ => ""
                };

                var effectiveQuery = string.IsNullOrWhiteSpace(personaInstruction) ? query : $"{query}\n{personaInstruction}";

                if (selectedModeTag == "General")
                {
                    thinkingMsg.ThinkingStep = $"Connecting to AI model ({flavorDisplay})...";
                    if (_llmProvider is AiProviderManager aiMgr)
                    {
                        answer = await aiMgr.GenerateTextAsync(effectiveQuery, "You are a helpful general-purpose AI assistant." + personaInstruction, updateProgress, _selectedModelFlavor);
                    }
                    else
                    {
                        answer = await _llmProvider.GenerateTextAsync(effectiveQuery, "You are a helpful general-purpose AI assistant." + personaInstruction, updateProgress);
                    }
                }
                else
                {
                    thinkingMsg.ThinkingStep = _currentScopeType switch
                    {
                        ChatScopeType.Collection => $"Searching scoped collection '{_currentScopeName}'...",
                        ChatScopeType.Project => $"Searching project '{_currentScopeName}' resources...",
                        ChatScopeType.Document => $"Searching active document '{_currentScopeName}'...",
                        _ => "Searching document database & evaluating sources..."
                    };

                    var ragResult = await _ragService.QueryWithSourcesAsync(effectiveQuery, updateProgress, allowedDocIds: _currentScopeDocIds, modelFlavor: _selectedModelFlavor);
                    answer = ragResult.Answer;
                    citations = ragResult.Citations;

                    // Automatically load the top referenced document in the Inspector
                    if (!string.IsNullOrWhiteSpace(ragResult.TopDocumentPath) && File.Exists(ragResult.TopDocumentPath))
                    {
                        await LoadDocumentForCitationAsync(ragResult.TopDocumentPath);
                    }
                    else if (citations.Count > 0)
                    {
                        await LoadDocumentForCitationAsync(citations[0]);
                    }

                    // Populate Cited Sources collection for the inspector tab
                    CitedSources.Clear();
                    var zoteroPapers = await _zoteroSyncService.GetPapersAsync();
                    var customPapers = await _customPaperService.GetCustomPapersAsync();
                    var allLibraryPapers = zoteroPapers.Concat(customPapers).ToList();

                    foreach (var chunk in ragResult.RetrievedChunks)
                    {
                        var matching = allLibraryPapers.FirstOrDefault(p =>
                            (!string.IsNullOrWhiteSpace(chunk.FilePath) && p.PdfPath == chunk.FilePath) ||
                            (!string.IsNullOrWhiteSpace(chunk.FileName) && p.Title.Contains(chunk.FileName, StringComparison.OrdinalIgnoreCase)) ||
                            (!string.IsNullOrWhiteSpace(chunk.Title) && p.Title.Equals(chunk.Title, StringComparison.OrdinalIgnoreCase)));

                        if (matching != null)
                        {
                            if (!CitedSources.Any(cs => cs.Title == matching.Title))
                            {
                                CitedSources.Add(matching);
                            }
                        }
                        else
                        {
                            if (!CitedSources.Any(cs => cs.Title == chunk.Title))
                            {
                                CitedSources.Add(new PaperModel
                                {
                                    Title = !string.IsNullOrWhiteSpace(chunk.Title) ? chunk.Title : (!string.IsNullOrWhiteSpace(chunk.FileName) ? chunk.FileName : "Referenced Document"),
                                    Author = !string.IsNullOrWhiteSpace(chunk.Author) ? chunk.Author : "Cited Author",
                                    Year = chunk.Year > 0 ? chunk.Year.ToString() : "Unknown",
                                    Category = "RAG Citation",
                                    PdfPath = chunk.FilePath ?? string.Empty
                                });
                            }
                        }
                    }
                }

                liveTimer.Stop();
                stopwatch.Stop();

                thinkingMsg.IsThinking = false;
                thinkingMsg.Content = answer;
                thinkingMsg.DurationSeconds = stopwatch.Elapsed.TotalSeconds;
                thinkingMsg.Citations = citations;

                await _chatHistoryService.AddMessageAsync(thinkingMsg);
                ScrollChatToBottom();
            }
            catch (Exception ex)
            {
                liveTimer.Stop();
                stopwatch.Stop();
                thinkingMsg.IsThinking = false;
                thinkingMsg.Content = $"An error occurred while generating the answer: {ex.Message}";
                await _chatHistoryService.AddMessageAsync(thinkingMsg);
                ScrollChatToBottom();
            }
        }

        #endregion

        #region Inspector & Robust Tab Document Viewer

        private void ToggleInspectorButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInspectorVisible)
            {
                CloseInspectorButton_Click(sender, e);
            }
            else
            {
                SetInspectorStandard_Click(sender, e);
            }
        }

        private void SetInspectorStandard_Click(object sender, RoutedEventArgs e)
        {
            // Standard: 25% of screen width, restore sidebars
            SessionsColumn.Width = new GridLength(230);
            MainWindow.Current?.SetNavPaneVisible(true);

            var targetWidth = this.ActualWidth > 600 ? Math.Max(260.0, this.ActualWidth * 0.25) : 300.0;
            PdfViewerColumn.Width = new GridLength(targetWidth);
            ToggleInspectorText.Text = "Hide Inspector";
            _isInspectorVisible = true;
        }

        private void SetInspectorWide_Click(object sender, RoutedEventArgs e)
        {
            // Wide: 45% of screen width, restore sidebars
            SessionsColumn.Width = new GridLength(230);
            MainWindow.Current?.SetNavPaneVisible(true);

            var targetWidth = this.ActualWidth > 600 ? Math.Max(380.0, this.ActualWidth * 0.45) : 420.0;
            PdfViewerColumn.Width = new GridLength(targetWidth);
            ToggleInspectorText.Text = "Hide Inspector";
            _isInspectorVisible = true;
        }

        private void SetInspectorMaximize_Click(object sender, RoutedEventArgs e)
        {
            // Maximize: 60% of screen width, hides left navbar & sessions sidebar for focused reading
            SessionsColumn.Width = new GridLength(0);
            MainWindow.Current?.SetNavPaneVisible(false);

            var targetWidth = this.ActualWidth > 600 ? Math.Max(460.0, this.ActualWidth * 0.60) : 550.0;
            PdfViewerColumn.Width = new GridLength(targetWidth);
            ToggleInspectorText.Text = "Hide Inspector";
            _isInspectorVisible = true;
        }

        private void CloseInspectorButton_Click(object sender, RoutedEventArgs e)
        {
            PdfViewerColumn.Width = new GridLength(0);
            SessionsColumn.Width = new GridLength(230);
            MainWindow.Current?.SetNavPaneVisible(true);
            ToggleInspectorText.Text = "Show Inspector";
            _isInspectorVisible = false;
        }

        private void EnsureInspectorVisible()
        {
            if (!_isInspectorVisible)
            {
                SetInspectorStandard_Click(this, new RoutedEventArgs());
            }
        }

        private void CopyMessageText_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ChatMessageModel msg && !string.IsNullOrWhiteSpace(msg.Content))
            {
                DocumentExportService.CopyToClipboard(msg.Content);
            }
        }

        private async void ExportMessageTxt_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ChatMessageModel msg && !string.IsNullOrWhiteSpace(msg.Content))
            {
                var role = msg.IsUser ? "Prompt" : "Response";
                var defaultName = $"{role}_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                await DocumentExportService.ExportToTxtAsync(msg.Content, defaultName);
            }
        }

        private async void ExportMessageDocx_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ChatMessageModel msg && !string.IsNullOrWhiteSpace(msg.Content))
            {
                var role = msg.IsUser ? "User Prompt" : "Research Assistant Response";
                var defaultName = $"{msg.Role}_{DateTime.Now:yyyyMMdd_HHmmss}.docx";
                await DocumentExportService.ExportToWordDocxAsync(role, msg.Content, defaultName);
            }
        }

        private async void ExportChatToWord_Click(object sender, RoutedEventArgs e)
        {
            if (Messages == null || Messages.Count == 0) return;

            var sb = new StringBuilder();
            foreach (var m in Messages)
            {
                var speaker = m.IsUser ? "User Prompt" : "Research Assistant";
                sb.AppendLine($"### {speaker} ({m.FormattedTime})");
                sb.AppendLine(m.Content);
                if (m.Citations != null && m.Citations.Count > 0)
                {
                    sb.AppendLine("\n**Cited Sources:**");
                    foreach (var c in m.Citations)
                    {
                        sb.AppendLine($"- {c}");
                    }
                }
                sb.AppendLine("\n---\n");
            }

            var title = string.IsNullOrWhiteSpace(_activeSession?.Title) ? "Research Conversation" : _activeSession.Title;
            var defaultName = $"Research_Chat_{DateTime.Now:yyyyMMdd_HHmmss}.docx";
            await DocumentExportService.ExportToWordDocxAsync(title, sb.ToString(), defaultName);
        }

        private async void ExportChatToTxt_Click(object sender, RoutedEventArgs e)
        {
            if (Messages == null || Messages.Count == 0) return;

            var sb = new StringBuilder();
            var title = string.IsNullOrWhiteSpace(_activeSession?.Title) ? "Research Conversation" : _activeSession.Title;
            sb.AppendLine($"=== {title.ToUpperInvariant()} ===");
            sb.AppendLine($"Exported on {DateTime.Now:F}\n");

            foreach (var m in Messages)
            {
                var speaker = m.IsUser ? "[USER PROMPT]" : "[RESEARCH ASSISTANT]";
                sb.AppendLine($"{speaker} - {m.FormattedTime}");
                sb.AppendLine(new string('-', 40));
                sb.AppendLine(m.Content);
                if (m.Citations != null && m.Citations.Count > 0)
                {
                    sb.AppendLine("\nCited Sources:");
                    foreach (var c in m.Citations)
                    {
                        sb.AppendLine($"  * {c}");
                    }
                }
                sb.AppendLine("\n");
            }

            var defaultName = $"Research_Chat_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
            await DocumentExportService.ExportToTxtAsync(sb.ToString(), defaultName);
        }

        private void CopyEntireChat_Click(object sender, RoutedEventArgs e)
        {
            if (Messages == null || Messages.Count == 0) return;

            var sb = new StringBuilder();
            foreach (var m in Messages)
            {
                var speaker = m.IsUser ? "User" : "Assistant";
                sb.AppendLine($"[{speaker}]:");
                sb.AppendLine(m.Content);
                sb.AppendLine();
            }

            DocumentExportService.CopyToClipboard(sb.ToString().Trim());
        }

        private async void SpeakMessage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ChatMessageModel msg)
            {
                if (_ttsService.IsPlaying)
                {
                    _ttsService.Stop();
                }
                else
                {
                    await _ttsService.SpeakTextAsync(msg.Content);
                }
            }
        }

        private async void ExportChatToObsidian_Click(object sender, RoutedEventArgs e)
        {
            var content = BuildFullConversationMarkdown();
            var title = _activeSession?.Title ?? "Research Chat";
            await DocumentExportService.ExportToObsidianMarkdownAsync(title, content, $"{title}_Obsidian.md", new List<string> { "ai-chat", "research" });
        }

        private async void ExportChatToLatex_Click(object sender, RoutedEventArgs e)
        {
            var content = BuildFullConversationMarkdown();
            var title = _activeSession?.Title ?? "Research Chat";
            var bibs = CitedSources.Where(s => !string.IsNullOrWhiteSpace(s.BibTex)).Select(s => s.BibTex).ToList();
            await DocumentExportService.ExportToLatexPaperBundleAsync(title, content, $"{title}_LaTeX.zip", bibs);
        }

        private string BuildFullConversationMarkdown()
        {
            var sb = new StringBuilder();
            foreach (var m in Messages)
            {
                if (m.IsThinking) continue;
                sb.AppendLine($"### {m.Role} ({m.FormattedTime})");
                sb.AppendLine();
                sb.AppendLine(m.Content);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private async void DocTabView_AddTabButtonClick(TabView sender, object args)
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

                picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
                picker.FileTypeFilter.Add(".pdf");
                picker.FileTypeFilter.Add(".html");
                picker.FileTypeFilter.Add(".htm");
                picker.FileTypeFilter.Add(".txt");
                picker.FileTypeFilter.Add(".md");

                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    await OpenDocumentInTabAsync(file.Name, file.Path, null);
                }
            }
            catch { }
        }

        private void DocTabView_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
        {
            var tab = args.Item as TabViewItem ?? args.Tab;
            if (tab != null)
            {
                if (tab.Content is Panel panel)
                {
                    var webView = panel.Children.OfType<Microsoft.UI.Xaml.Controls.WebView2>().FirstOrDefault() ?? 
                                  panel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Microsoft.UI.Xaml.Controls.WebView2>()).FirstOrDefault();
                    webView?.Close();
                }
                sender.TabItems.Remove(tab);
            }
        }

        private async void OpenNewWebTab_Click(object sender, RoutedEventArgs e)
        {
            var urlBox = new TextBox { PlaceholderText = "https://arxiv.org/ or enter any URL...", Width = 350 };
            var dialog = new ContentDialog
            {
                Title = "Open Web Page in Workspace",
                Content = urlBox,
                PrimaryButtonText = "Open Page",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(urlBox.Text))
            {
                var url = urlBox.Text.Trim();
                if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    url = "https://" + url;
                }
                await OpenDocumentInTabAsync(url, url, null, isWeb: true);
            }
        }

        private async void OpenCitationInTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                await OpenDocumentInTabAsync(paper.Title, paper.PdfPath, paper);
            }
        }

        private async Task LoadDocumentForCitationAsync(string citationOrPath)
        {
            if (string.IsNullOrWhiteSpace(citationOrPath)) return;

            var papers = await _zoteroSyncService.GetPapersAsync();
            var customPapers = await _customPaperService.GetCustomPapersAsync();
            var all = papers.Concat(customPapers).ToList();

            var cleanCitation = citationOrPath.Trim();
            if (cleanCitation.StartsWith("[") && cleanCitation.EndsWith("]"))
            {
                cleanCitation = cleanCitation.Trim('[', ']').Trim();
            }

            PaperModel? paper = null;

            // 1. Try to match by "Source N" index from CitedSources
            var sourceIndexMatch = Regex.Match(cleanCitation, @"^(?:Source|Doc|Paper)\s*(\d+)", RegexOptions.IgnoreCase);
            if (sourceIndexMatch.Success && int.TryParse(sourceIndexMatch.Groups[1].Value, out int sIdx))
            {
                if (sIdx >= 1 && sIdx <= CitedSources.Count)
                {
                    paper = CitedSources[sIdx - 1];
                }
            }

            // 2. Extract title if format is "Source X: Title"
            string targetTitle = cleanCitation;
            if (cleanCitation.Contains(":"))
            {
                targetTitle = cleanCitation.Substring(cleanCitation.IndexOf(":") + 1).Trim();
            }

            // 3. Match from CitedSources or all library papers
            if (paper == null)
            {
                paper = CitedSources.FirstOrDefault(p =>
                    (!string.IsNullOrWhiteSpace(p.PdfPath) && p.PdfPath.Equals(citationOrPath, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(p.Title) && p.Title.Equals(targetTitle, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(p.Title) && targetTitle.Contains(p.Title, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(p.FileName) && targetTitle.Contains(p.FileName, StringComparison.OrdinalIgnoreCase)));
            }

            if (paper == null)
            {
                paper = all.FirstOrDefault(p =>
                    (!string.IsNullOrWhiteSpace(p.PdfPath) && p.PdfPath.Equals(citationOrPath, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(p.Title) && p.Title.Equals(targetTitle, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(p.Title) && (targetTitle.Contains(p.Title, StringComparison.OrdinalIgnoreCase) || p.Title.Contains(targetTitle, StringComparison.OrdinalIgnoreCase))) ||
                    (!string.IsNullOrWhiteSpace(p.FileName) && (targetTitle.Contains(p.FileName, StringComparison.OrdinalIgnoreCase) || p.FileName.Contains(targetTitle, StringComparison.OrdinalIgnoreCase))));
            }

            if (paper != null && paper.HasPdf && File.Exists(paper.PdfPath))
            {
                await OpenDocumentInTabAsync(paper.Title, paper.PdfPath, paper);
            }
            else if (paper != null && !string.IsNullOrWhiteSpace(paper.PdfPath))
            {
                await OpenDocumentInTabAsync(paper.Title, paper.PdfPath, paper);
            }
            else if (paper != null && !string.IsNullOrWhiteSpace(paper.Url))
            {
                await OpenDocumentInTabAsync(paper.Title, paper.Url, paper, isWeb: true);
            }
            else if (File.Exists(citationOrPath))
            {
                await OpenDocumentInTabAsync(Path.GetFileName(citationOrPath), citationOrPath, null);
            }
            else if (citationOrPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || citationOrPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                await OpenDocumentInTabAsync(citationOrPath, citationOrPath, null, isWeb: true);
            }
        }

        public async Task OpenDocumentInTabAsync(string title, string filePathOrUrl, PaperModel? paper = null, bool isWeb = false)
        {
            EnsureInspectorVisible();

            // Check if already open
            foreach (var item in DocTabView.TabItems)
            {
                if (item is TabViewItem existingTab && (string)existingTab.Tag == filePathOrUrl)
                {
                    DocTabView.SelectedItem = existingTab;
                    return;
                }
            }

            var isPdf = !isWeb && (filePathOrUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || (paper != null && paper.HasPdf));

            var tab = new TabViewItem
            {
                Header = title,
                Tag = filePathOrUrl,
                IsClosable = true,
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
                HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
            };

            if (isPdf)
            {
                tab.IconSource = new FontIconSource { Glyph = "\uE8A5" };

                var resolvedPdfPath = !string.IsNullOrWhiteSpace(filePathOrUrl) && File.Exists(filePathOrUrl) 
                    ? filePathOrUrl 
                    : (paper != null && !string.IsNullOrWhiteSpace(paper.PdfPath) ? paper.PdfPath : filePathOrUrl);

                if (File.Exists(resolvedPdfPath))
                {
                    var pdfViewer = new NativePdfViewer
                    {
                        HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                        VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
                    };
                    tab.Content = pdfViewer;

                    DocTabView.TabItems.Add(tab);
                    DocTabView.SelectedItem = tab;

                    await pdfViewer.LoadPdfAsync(resolvedPdfPath, paper);
                }
                else
                {
                    var container = new Grid
                    {
                        HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                        VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
                    };
                    container.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                    var errorInfoBar = new InfoBar
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Warning,
                        Title = "PDF File Not Found",
                        Message = $"The local PDF was not found at '{resolvedPdfPath}'.",
                        Margin = new Thickness(12, 12, 12, 12)
                    };

                    var locateBtn = new Button { Content = "Locate PDF File...", FontSize = 11, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
                    locateBtn.Click += async (s, e) =>
                    {
                        var picker = new Windows.Storage.Pickers.FileOpenPicker();
                        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                        picker.FileTypeFilter.Add(".pdf");
                        var picked = await picker.PickSingleFileAsync();
                        if (picked != null)
                        {
                            if (paper != null)
                            {
                                paper.PdfPath = picked.Path;
                                await _zoteroSyncService.UpdatePaperAsync(paper);
                            }
                            DocTabView.TabItems.Remove(tab);
                            await OpenDocumentInTabAsync(title, picked.Path, paper);
                        }
                    };
                    errorInfoBar.ActionButton = locateBtn;

                    Grid.SetRow(errorInfoBar, 0);
                    container.Children.Add(errorInfoBar);
                    tab.Content = container;

                    DocTabView.TabItems.Add(tab);
                    DocTabView.SelectedItem = tab;
                }
            }
            else
            {
                tab.IconSource = new FontIconSource { Glyph = "\uE774" };

                var cleanUrl = filePathOrUrl.Trim();
                if (!cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    cleanUrl = "https://" + cleanUrl;
                }

                var browser = new InAppWebBrowser
                {
                    HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                    VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
                };
                tab.Content = browser;

                DocTabView.TabItems.Add(tab);
                DocTabView.SelectedItem = tab;

                await browser.NavigateToUrlAsync(cleanUrl);
            }
        }

        private void CopyBibTex_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(paper.BibTex);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                btn.Content = "Copied!";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { btn.Content = "Copy BibTeX"; timer.Stop(); };
                timer.Start();
            }
        }

        private void CopyApa_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(paper.ApaCitation);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                btn.Content = "Copied!";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { btn.Content = "Copy APA"; timer.Stop(); };
                timer.Start();
            }
        }

        private async void CitationButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string cite)
            {
                await LoadDocumentForCitationAsync(cite);
            }
        }

        private async void AddToZotero_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                btn.IsEnabled = false;
                btn.Content = "Adding...";
                try
                {
                    var res = await _zoteroApiService.AddPaperToZoteroAsync(paper);
                    btn.Content = res.success ? "Added to Zotero!" : "Error Adding";
                }
                catch
                {
                    btn.Content = "Failed";
                }
                finally
                {
                    btn.IsEnabled = true;
                }
            }
        }

        #endregion
    }
}
