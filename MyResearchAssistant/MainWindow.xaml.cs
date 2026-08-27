using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;
using Windows.System;

namespace MyResearchAssistant
{
    public class CommandPaletteItem
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string Category { get; set; } = "Command";
        public string Glyph { get; set; } = "\uE71E";
        public SolidColorBrush CategoryBrush { get; set; } = new SolidColorBrush(Microsoft.UI.Colors.RoyalBlue);
        public Action? ExecuteAction { get; set; }
        public object? NavigationPayload { get; set; }
        public Type? TargetPageType { get; set; }
    }

    public sealed partial class MainWindow : Window
    {
        public new static MainWindow? Current { get; private set; }

        private readonly ObservableCollection<CommandPaletteItem> _paletteResults = new();
        private readonly List<CommandPaletteItem> _allCommandsIndex = new();

        public MainWindow()
        {
            Current = this;
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            AppWindow.SetIcon("Assets/AppIcon.ico");

            // Open window maximized right from the beginning
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter overlappedPresenter)
            {
                overlappedPresenter.Maximize();
            }

            CommandPaletteResultsList.ItemsSource = _paletteResults;

            // Navigate the root frame to the Home page on startup.
            NavView.SelectedItem = NavView.MenuItems[0];
            RootFrame.Navigate(typeof(Views.HomePage));
        }

        public void Navigate(Type pageType, object? parameter = null)
        {
            RootFrame.Navigate(pageType, parameter);
            
            if (pageType == typeof(Views.HomePage))
                NavView.SelectedItem = NavView.MenuItems[0];
            else if (pageType == typeof(Views.ResearchSearchPage))
                NavView.SelectedItem = NavView.MenuItems[1];
            else if (pageType == typeof(Views.LibraryPage))
                NavView.SelectedItem = NavView.MenuItems[2];
            else if (pageType == typeof(Views.ProjectsPage))
                NavView.SelectedItem = NavView.MenuItems[3];
            else if (pageType == typeof(Views.ChatPage))
                NavView.SelectedItem = NavView.MenuItems[4];
            else if (pageType == typeof(Views.KnowledgeGraphPage))
                NavView.SelectedItem = NavView.MenuItems[5];
            else if (pageType == typeof(Views.SettingsPage))
                NavView.SelectedItem = NavView.SettingsItem;
        }

        public void SetNavPaneVisible(bool visible)
        {
            NavView.IsPaneVisible = visible;
        }

        private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            if (args.IsSettingsInvoked)
            {
                RootFrame.Navigate(typeof(Views.SettingsPage));
            }
            else if (args.InvokedItemContainer != null)
            {
                var navItemTag = args.InvokedItemContainer.Tag?.ToString();
                switch (navItemTag)
                {
                    case "HomePage":
                        RootFrame.Navigate(typeof(Views.HomePage));
                        break;
                    case "ResearchSearchPage":
                        RootFrame.Navigate(typeof(Views.ResearchSearchPage));
                        break;
                    case "LibraryPage":
                        RootFrame.Navigate(typeof(Views.LibraryPage));
                        break;
                    case "ProjectsPage":
                        RootFrame.Navigate(typeof(Views.ProjectsPage));
                        break;
                    case "ChatPage":
                        RootFrame.Navigate(typeof(Views.ChatPage));
                        break;
                    case "KnowledgeGraphPage":
                        RootFrame.Navigate(typeof(Views.KnowledgeGraphPage));
                        break;
                    case "SettingsPage":
                        RootFrame.Navigate(typeof(Views.SettingsPage));
                        break;
                }
            }
        }

        #region Universal Command Palette (Ctrl+K / Ctrl+P)

        private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var isCtrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (isCtrl && (e.Key == VirtualKey.K || e.Key == VirtualKey.P))
            {
                e.Handled = true;
                ToggleCommandPalette();
            }
            else if (e.Key == VirtualKey.Escape && CommandPaletteOverlay.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                HideCommandPalette();
            }
        }

        public async void ToggleCommandPalette()
        {
            if (CommandPaletteOverlay.Visibility == Visibility.Visible)
            {
                HideCommandPalette();
            }
            else
            {
                await ShowCommandPaletteAsync();
            }
        }

        private async Task ShowCommandPaletteAsync()
        {
            CommandPaletteOverlay.Visibility = Visibility.Visible;
            CommandPaletteSearchBox.Text = string.Empty;
            CommandPaletteSearchBox.Focus(FocusState.Programmatic);

            await RebuildPaletteIndexAsync();
            FilterPaletteResults(string.Empty);
        }

        private void HideCommandPalette()
        {
            CommandPaletteOverlay.Visibility = Visibility.Collapsed;
        }

        private void CloseCommandPalette_Click(object sender, RoutedEventArgs e)
        {
            HideCommandPalette();
        }

        private void CommandPaletteBackdrop_Tapped(object sender, TappedRoutedEventArgs e)
        {
            HideCommandPalette();
        }

        private void CommandPaletteCard_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true; // Prevent backdrop dismiss
        }

        private async Task RebuildPaletteIndexAsync()
        {
            _allCommandsIndex.Clear();

            // 1. System Quick Actions
            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "Explore Literature & Search Papers",
                Subtitle = "Search arXiv, Semantic Scholar, CrossRef, OpenAlex, PubMed, and get BibTeX & PDFs",
                Category = "Action",
                Glyph = "\uE721",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 120, 212)),
                TargetPageType = typeof(Views.ResearchSearchPage)
            });

            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "New Research Chat",
                Subtitle = "Start a fresh reasoning or light AI chat session",
                Category = "Action",
                Glyph = "\uE8BD",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 120, 212)),
                TargetPageType = typeof(Views.ChatPage),
                NavigationPayload = "NEW_SESSION"
            });

            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "Import Document / PDF",
                Subtitle = "Extract and index local research papers into vector store",
                Category = "Action",
                Glyph = "\uE898",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 16, 137, 62)),
                TargetPageType = typeof(Views.LibraryPage),
                NavigationPayload = "IMPORT_DOC"
            });

            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "Open Knowledge Graph",
                Subtitle = "View interactive network of papers, authors, and projects",
                Category = "Navigation",
                Glyph = "\uE968",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 107, 41, 122)),
                TargetPageType = typeof(Views.KnowledgeGraphPage)
            });

            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "Create New Project Binder",
                Subtitle = "Create a thematic research workspace",
                Category = "Action",
                Glyph = "\uE8B7",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 142, 68, 173)),
                TargetPageType = typeof(Views.ProjectsPage),
                NavigationPayload = "NEW_PROJECT"
            });

            _allCommandsIndex.Add(new CommandPaletteItem
            {
                Title = "Open Settings & AI Configuration",
                Subtitle = "Configure Ollama, LM Studio, OpenAI, Anthropic, or DeepSeek",
                Category = "Navigation",
                Glyph = "\uE713",
                CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 100, 100)),
                TargetPageType = typeof(Views.SettingsPage)
            });

            // 2. Fetch Projects
            try
            {
                var projectService = ((App)Application.Current).Host.Services.GetRequiredService<IProjectService>();
                var projects = await projectService.GetProjectsAsync();
                foreach (var proj in projects)
                {
                    _allCommandsIndex.Add(new CommandPaletteItem
                    {
                        Title = proj.Name,
                        Subtitle = $"{proj.ResourceCount} resources • {proj.Notes.Count} notes",
                        Category = "Project",
                        Glyph = "\uE8B7",
                        CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 142, 68, 173)),
                        TargetPageType = typeof(Views.ProjectsPage),
                        NavigationPayload = proj
                    });
                }
            }
            catch { }

            // 3. Fetch Papers
            try
            {
                var zoteroService = ((App)Application.Current).Host.Services.GetRequiredService<IZoteroSyncService>();
                var customService = ((App)Application.Current).Host.Services.GetRequiredService<ICustomPaperService>();
                var zPapers = await zoteroService.GetPapersAsync();
                var cPapers = await customService.GetCustomPapersAsync();
                var allPapers = zPapers.Concat(cPapers).ToList();

                foreach (var paper in allPapers.Take(50))
                {
                    _allCommandsIndex.Add(new CommandPaletteItem
                    {
                        Title = paper.Title,
                        Subtitle = $"{paper.Author} ({paper.Year})",
                        Category = "Paper",
                        Glyph = "\uE8A5",
                        CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 120, 212)),
                        TargetPageType = typeof(Views.LibraryPage),
                        NavigationPayload = paper
                    });
                }
            }
            catch { }

            // 4. Fetch Chat Sessions
            try
            {
                var chatService = ((App)Application.Current).Host.Services.GetRequiredService<IChatHistoryService>();
                var sessions = await chatService.GetSessionsAsync();
                foreach (var s in sessions.Take(15))
                {
                    _allCommandsIndex.Add(new CommandPaletteItem
                    {
                        Title = s.Title,
                        Subtitle = $"Chat session • Updated {s.UpdatedAt:MMM d, h:mm tt}",
                        Category = "Chat",
                        Glyph = "\uE8BD",
                        CategoryBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 230, 126, 34)),
                        TargetPageType = typeof(Views.ChatPage),
                        NavigationPayload = s
                    });
                }
            }
            catch { }
        }

        private void CommandPaletteSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterPaletteResults(CommandPaletteSearchBox.Text.Trim());
        }

        private void FilterPaletteResults(string query)
        {
            _paletteResults.Clear();
            if (string.IsNullOrWhiteSpace(query))
            {
                foreach (var item in _allCommandsIndex.Take(12))
                {
                    _paletteResults.Add(item);
                }
            }
            else
            {
                var matches = _allCommandsIndex
                    .Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                i.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                i.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Take(15);

                foreach (var match in matches)
                {
                    _paletteResults.Add(match);
                }
            }

            if (_paletteResults.Count > 0)
            {
                CommandPaletteResultsList.SelectedIndex = 0;
            }
        }

        private void CommandPaletteSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Down)
            {
                if (CommandPaletteResultsList.SelectedIndex < _paletteResults.Count - 1)
                {
                    CommandPaletteResultsList.SelectedIndex++;
                }
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Up)
            {
                if (CommandPaletteResultsList.SelectedIndex > 0)
                {
                    CommandPaletteResultsList.SelectedIndex--;
                }
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Enter)
            {
                ExecuteSelectedPaletteItem();
                e.Handled = true;
            }
        }

        private void CommandPaletteResultsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is CommandPaletteItem item)
            {
                ExecutePaletteItem(item);
            }
        }

        private void ExecuteSelectedPaletteItem()
        {
            if (CommandPaletteResultsList.SelectedItem is CommandPaletteItem item)
            {
                ExecutePaletteItem(item);
            }
        }

        private void ExecutePaletteItem(CommandPaletteItem item)
        {
            HideCommandPalette();

            if (item.ExecuteAction != null)
            {
                item.ExecuteAction.Invoke();
                return;
            }

            if (item.TargetPageType != null)
            {
                if (item.TargetPageType == typeof(Views.ChatPage) && item.NavigationPayload is ChatSession session)
                {
                    Navigate(item.TargetPageType, new Views.ChatScopeNavigationArgs { SessionId = session.Id });
                }
                else
                {
                    Navigate(item.TargetPageType, item.NavigationPayload);
                }
            }
        }

        #endregion
    }
}
