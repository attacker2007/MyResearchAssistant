using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;

namespace MyResearchAssistant.Views
{
    public sealed partial class HomePage : Page
    {
        private readonly IProjectService? _projectService;
        private readonly IZoteroSyncService? _syncService;
        private readonly ICustomPaperService? _customPaperService;
        private readonly IChatHistoryService? _chatHistoryService;
        private readonly ILLMProvider? _llmProvider;
        private readonly ILanceDbService? _lanceDb;

        public HomePage()
        {
            InitializeComponent();

            if (Application.Current is App app)
            {
                _projectService = app.Host.Services.GetService<IProjectService>();
                _syncService = app.Host.Services.GetService<IZoteroSyncService>();
                _customPaperService = app.Host.Services.GetService<ICustomPaperService>();
                _chatHistoryService = app.Host.Services.GetService<IChatHistoryService>();
                _llmProvider = app.Host.Services.GetService<ILLMProvider>();
                _lanceDb = app.Host.Services.GetService<ILanceDbService>();
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // Set Header and Version metadata
            HeroVersionBadge.Text = AppVersionService.VersionDisplay;
            CurrentDateText.Text = DateTime.Now.ToString("MMMM d, yyyy");
            PlatformInfoText.Text = $"{AppVersionService.DotNetVersion} • {AppVersionService.Architecture} • WinUI 3";

            // Load Data & Telemetry
            await LoadRecentProjectsAsync();
            await LoadRecentChatsAsync();
            await LoadRecentPapersAsync();
            LoadTelemetryStatus();
            PopulateChangelog();
        }

        private async Task LoadRecentProjectsAsync()
        {
            if (_projectService == null) return;
            try
            {
                var projects = await _projectService.GetProjectsAsync();
                var recentProjects = projects
                    .OrderByDescending(p => p.UpdatedAt)
                    .Take(3)
                    .ToList();

                RecentProjectsList.ItemsSource = recentProjects;
                NoProjectsNotice.Visibility = recentProjects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                TotalProjectsCountText.Text = $"{projects.Count} Active {(projects.Count == 1 ? "Project" : "Projects")}";
            }
            catch
            {
                NoProjectsNotice.Visibility = Visibility.Visible;
            }
        }

        private async Task LoadRecentChatsAsync()
        {
            if (_chatHistoryService == null) return;
            try
            {
                var sessions = await _chatHistoryService.GetSessionsAsync();
                var recentChats = sessions.Take(3).ToList();

                RecentChatsList.ItemsSource = recentChats;
                NoChatsNotice.Visibility = recentChats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch
            {
                NoChatsNotice.Visibility = Visibility.Visible;
            }
        }

        private async Task LoadRecentPapersAsync()
        {
            if (_syncService == null) return;
            try
            {
                var papers = await _syncService.GetPapersAsync();
                var recent = papers.Take(3).ToList();
                RecentPapersList.ItemsSource = recent;
                TotalPapersCountText.Text = $"{papers.Count} {(papers.Count == 1 ? "Document" : "Documents")}";
            }
            catch { }
        }

        private void LoadTelemetryStatus()
        {
            if (_llmProvider is AiProviderManager aiManager)
            {
                var deepSummary = aiManager.GetActiveModelSummary("Deep");
                AiProviderSummaryText.Text = deepSummary;
                SystemStatusText.Text = "Local & Cloud AI Ready";
            }
            else
            {
                AiProviderSummaryText.Text = "Multi-Provider AI Orchestrator";
            }

            VectorDbSummaryText.Text = "LanceDB Hybrid Vector Store (Online)";
        }

        private void PopulateChangelog()
        {
            ChangelogStackPanel.Children.Clear();

            var latestRelease = AppVersionService.Changelog.FirstOrDefault();
            if (latestRelease != null)
            {
                WhatsNewTitleText.Text = $"What's New in {latestRelease.Version}";

                foreach (var highlight in latestRelease.Highlights)
                {
                    var textBlock = new TextBlock
                    {
                        Text = highlight,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"]
                    };
                    ChangelogStackPanel.Children.Add(textBlock);
                }
            }
        }

        #region Quick Actions & Navigation
        
        private void QuickSearchPapers_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(ResearchSearchPage));
        }

        private void QuickStartChat_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(ChatPage));
        }

        private async void QuickImportDoc_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

                picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
                picker.FileTypeFilter.Add(".pdf");
                picker.FileTypeFilter.Add(".docx");
                picker.FileTypeFilter.Add(".txt");
                picker.FileTypeFilter.Add(".md");
                picker.FileTypeFilter.Add(".html");
                picker.FileTypeFilter.Add(".htm");
                picker.FileTypeFilter.Add("*");

                var file = await picker.PickSingleFileAsync();
                if (file != null && _customPaperService != null)
                {
                    await _customPaperService.ImportDocumentAsync(file.Path);
                    MainWindow.Current?.Navigate(typeof(LibraryPage));
                }
            }
            catch { }
        }

        private void QuickNewProject_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(ProjectsPage), "new_project");
        }

        private void QuickSyncZotero_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(LibraryPage), "sync");
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(SettingsPage));
        }

        private void ViewAllProjects_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(ProjectsPage));
        }

        private void OpenChatPage_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(ChatPage));
        }

        private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Current?.Navigate(typeof(LibraryPage));
        }

        private void OpenProjectItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string projectId)
            {
                MainWindow.Current?.Navigate(typeof(ProjectsPage), projectId);
            }
        }

        private void ResumeChat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string sessionId)
            {
                MainWindow.Current?.Navigate(typeof(ChatPage), sessionId);
            }
        }

        private void OpenPaperItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                MainWindow.Current?.Navigate(typeof(LibraryPage), paper);
            }
        }

        #endregion
    }
}
