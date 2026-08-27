using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyResearchAssistant.Services;

namespace MyResearchAssistant.Views
{
    public sealed partial class KnowledgeGraphPage : Page
    {
        private readonly IKnowledgeGraphService _knowledgeGraphService;
        private readonly IZoteroSyncService _zoteroSyncService;
        private readonly ICustomPaperService _customPaperService;

        public KnowledgeGraphPage()
        {
            this.InitializeComponent();

            _knowledgeGraphService = ((App)Application.Current).Host.Services.GetRequiredService<IKnowledgeGraphService>();
            _zoteroSyncService = ((App)Application.Current).Host.Services.GetRequiredService<IZoteroSyncService>();
            _customPaperService = ((App)Application.Current).Host.Services.GetRequiredService<ICustomPaperService>();

            this.Loaded += KnowledgeGraphPage_Loaded;
        }

        private async void KnowledgeGraphPage_Loaded(object sender, RoutedEventArgs e)
        {
            await InitializeAndLoadGraphAsync();
        }

        private async Task InitializeAndLoadGraphAsync()
        {
            LoadingRing.Visibility = Visibility.Visible;

            try
            {
                await WebView2EnvironmentService.InitializeWebViewAsync(GraphWebView);

                // Hook web message listener from D3 interaction
                GraphWebView.WebMessageReceived -= GraphWebView_WebMessageReceived;
                GraphWebView.WebMessageReceived += GraphWebView_WebMessageReceived;

                var isDarkMode = ActualTheme == ElementTheme.Dark ||
                                (ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

                var graphData = await _knowledgeGraphService.BuildLibraryGraphAsync();
                GraphStatsBadge.Text = $"{graphData.Nodes.Count} Nodes • {graphData.Edges.Count} Relationships";

                var html = _knowledgeGraphService.GenerateInteractiveGraphHtml(graphData, isDarkMode);
                GraphWebView.NavigateToString(html);
            }
            catch (Exception)
            {
                GraphStatsBadge.Text = "Graph Error";
            }
            finally
            {
                LoadingRing.Visibility = Visibility.Collapsed;
            }
        }

        private async void GraphWebView_WebMessageReceived(WebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
        {
            try
            {
                var json = args.TryGetWebMessageAsString();
                if (string.IsNullOrWhiteSpace(json)) return;

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("action", out var act))
                {
                    var action = act.GetString();
                    if (action == "openPaper" && doc.RootElement.TryGetProperty("paperId", out var pid))
                    {
                        var paperId = pid.GetString();
                        if (!string.IsNullOrWhiteSpace(paperId))
                        {
                            var zPapers = await _zoteroSyncService.GetPapersAsync();
                            var cPapers = await _customPaperService.GetCustomPapersAsync();
                            var target = zPapers.Find(p => p.ItemId == paperId) ?? cPapers.Find(p => p.ItemId == paperId);

                            if (target != null)
                            {
                                MainWindow.Current?.Navigate(typeof(LibraryPage), target);
                            }
                        }
                    }
                    else if (action == "openProject" && doc.RootElement.TryGetProperty("projectId", out var prjId))
                    {
                        var projectId = prjId.GetString();
                        if (!string.IsNullOrWhiteSpace(projectId))
                        {
                            MainWindow.Current?.Navigate(typeof(ProjectsPage), projectId);
                        }
                    }
                    else if (action == "openChat" && doc.RootElement.TryGetProperty("sessionId", out var sid))
                    {
                        var sessionId = sid.GetString();
                        if (!string.IsNullOrWhiteSpace(sessionId))
                        {
                            MainWindow.Current?.Navigate(typeof(ChatPage), new ChatScopeNavigationArgs { SessionId = sessionId });
                        }
                    }
                }
            }
            catch { }
        }

        private async void RefreshGraph_Click(object sender, RoutedEventArgs e)
        {
            await InitializeAndLoadGraphAsync();
        }
    }
}
