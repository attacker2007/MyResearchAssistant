using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    public sealed partial class LibraryPage : Page
    {
        private readonly IZoteroSyncService _syncService;
        private readonly ICustomPaperService _customPaperService;
        private readonly IProjectService _projectService;
        private List<PaperModel> _allPapers = new();
        private PaperModel? _selectedPaper;
        private bool _isInitializingFilters = true;

        public ObservableCollection<PaperModel> Papers { get; } = new ObservableCollection<PaperModel>();

        public LibraryPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
            var services = (Application.Current as App)!.Host.Services;
            _syncService = services.GetRequiredService<IZoteroSyncService>();
            _customPaperService = services.GetRequiredService<ICustomPaperService>();
            _projectService = services.GetRequiredService<IProjectService>();

            this.Loaded += LibraryPage_Loaded;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is PaperModel paper)
            {
                await OpenPaperInNewTabAsync(paper);
            }
        }

        private async void LibraryPage_Loaded(object sender, RoutedEventArgs e)
        {
            var existingPapers = await _syncService.GetPapersAsync();
            if (existingPapers.Count > 0)
            {
                DisplayPapers(existingPapers);
            }
            else
            {
                await PerformSyncAsync();
            }
        }

        private async void ImportPdfButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
                picker.FileTypeFilter.Add(".pdf");
                picker.FileTypeFilter.Add(".docx");
                picker.FileTypeFilter.Add(".txt");
                picker.FileTypeFilter.Add(".md");
                picker.FileTypeFilter.Add(".html");
                picker.FileTypeFilter.Add(".htm");
                picker.FileTypeFilter.Add("*");

                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    ImportDocButton.IsEnabled = false;
                    SyncBanner.Visibility = Visibility.Visible;
                    SyncProgressBar.IsIndeterminate = true;
                    SyncStatusTitle.Text = "Importing & Indexing Document...";
                    SyncStatusDetail.Text = $"Processing '{file.Name}'...";

                    var importedPaper = await _customPaperService.ImportDocumentAsync(file.Path);

                    var allUpdated = await _syncService.GetPapersAsync();
                    DisplayPapers(allUpdated);

                    SyncBanner.Visibility = Visibility.Collapsed;
                    ImportDocButton.IsEnabled = true;

                    // Automatically open newly imported document in a new tab
                    await OpenPaperInNewTabAsync(importedPaper);
                }
            }
            catch (Exception ex)
            {
                SyncBanner.Visibility = Visibility.Collapsed;
                ImportDocButton.IsEnabled = true;
                SyncStatusDetail.Text = $"Failed to import document: {ex.Message}";
            }
        }

        private async void SyncButton_Click(object sender, RoutedEventArgs e)
        {
            await PerformSyncAsync();
        }

        private async Task PerformSyncAsync()
        {
            SyncBanner.Visibility = Visibility.Visible;
            SyncProgressBar.IsIndeterminate = false;
            SyncProgressBar.Value = 0;
            SyncProgressRing.IsActive = true;
            SyncTimerText.Text = "0.0s";

            var stopwatch = Stopwatch.StartNew();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (s, ev) =>
            {
                SyncTimerText.Text = $"{stopwatch.Elapsed.TotalSeconds:F1}s";
            };
            timer.Start();

            var progress = new Progress<(int current, int total, string message)>(report =>
            {
                SyncProgressBar.Value = report.total > 0 ? (double)report.current / report.total * 100 : 0;
                SyncStatusTitle.Text = report.message;
                SyncStatusDetail.Text = $"Processed {report.current} of {report.total} items...";
            });

            try
            {
                var papers = await _syncService.SyncAsync(progress);
                DisplayPapers(papers);
            }
            catch (Exception ex)
            {
                SyncStatusTitle.Text = "Sync failed";
                SyncStatusDetail.Text = ex.Message;
            }
            finally
            {
                timer.Stop();
                stopwatch.Stop();
                SyncProgressRing.IsActive = false;
                await Task.Delay(1200);
                SyncBanner.Visibility = Visibility.Collapsed;
            }
        }

        private void DisplayPapers(List<PaperModel> papers)
        {
            _allPapers = papers;
            PopulateCategories();
            ApplyFilters();
        }

        private void PopulateCategories()
        {
            _isInitializingFilters = true;
            var categories = _allPapers
                .Select(p => p.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .OrderBy(c => c)
                .ToList();

            CategoryFilterComboBox.Items.Clear();
            CategoryFilterComboBox.Items.Add("All Categories");
            foreach (var c in categories)
            {
                CategoryFilterComboBox.Items.Add(c);
            }
            CategoryFilterComboBox.SelectedIndex = 0;
            _isInitializingFilters = false;
        }

        private void FilterControls_Changed(object sender, RoutedEventArgs e) => ApplyFilters();
        private void FilterControls_Changed(object sender, TextChangedEventArgs e) => ApplyFilters();
        private void FilterControls_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilters();

        private void ApplyFilters()
        {
            if (_isInitializingFilters) return;

            var query = SearchBox.Text?.Trim().ToLowerInvariant() ?? "";
            var selectedCategory = CategoryFilterComboBox.SelectedItem?.ToString() ?? "All Categories";
            
            int.TryParse(FromYearBox.Text?.Trim(), out int fromYear);
            int.TryParse(ToYearBox.Text?.Trim(), out int toYear);

            bool hideDuplicates = HideDuplicatesCheckBox.IsChecked == true;
            bool hideUnknown = HideUnknownCheckBox.IsChecked == true;
            bool pdfOnly = PdfOnlyCheckBox.IsChecked == true;

            var filtered = _allPapers.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(query))
            {
                filtered = filtered.Where(p =>
                    p.Title.ToLowerInvariant().Contains(query) ||
                    p.Author.ToLowerInvariant().Contains(query) ||
                    p.Category.ToLowerInvariant().Contains(query) ||
                    p.Abstract.ToLowerInvariant().Contains(query));
            }

            if (selectedCategory != "All Categories" && !string.IsNullOrWhiteSpace(selectedCategory))
            {
                filtered = filtered.Where(p => p.Category.Equals(selectedCategory, StringComparison.OrdinalIgnoreCase) || p.Category.StartsWith(selectedCategory + " >", StringComparison.OrdinalIgnoreCase));
            }

            if (fromYear > 0)
            {
                filtered = filtered.Where(p => int.TryParse(p.Year, out int y) && y >= fromYear);
            }

            if (toYear > 0)
            {
                filtered = filtered.Where(p => int.TryParse(p.Year, out int y) && y <= toYear);
            }

            if (pdfOnly)
            {
                filtered = filtered.Where(p => p.HasPdf);
            }

            if (hideUnknown)
            {
                filtered = filtered.Where(p => 
                    !p.Author.Equals("Unknown Author", StringComparison.OrdinalIgnoreCase) &&
                    !p.Year.Equals("Unknown", StringComparison.OrdinalIgnoreCase));
            }

            if (hideDuplicates)
            {
                filtered = filtered
                    .GroupBy(p => p.Title.Trim().ToLowerInvariant())
                    .Select(g => g.First());
            }

            var resultList = filtered.ToList();
            Papers.Clear();
            foreach (var p in resultList)
            {
                Papers.Add(p);
            }

            PaperCountText.Text = $"Showing {Papers.Count} of {_allPapers.Count} papers";
        }

        private void ChatWithCollection_Click(object sender, RoutedEventArgs e)
        {
            var selectedCategory = CategoryFilterComboBox.SelectedItem?.ToString() ?? "All Categories";
            
            if (selectedCategory == "All Categories" || string.IsNullOrWhiteSpace(selectedCategory))
            {
                var allArgs = new ChatScopeNavigationArgs
                {
                    ScopeType = ChatScopeType.AllLibrary,
                    ScopeName = "Entire Library",
                    ResourceDocIds = null
                };
                MainWindow.Current?.Navigate(typeof(ChatPage), allArgs);
                return;
            }

            var matchingPapers = _allPapers
                .Where(p => p.Category.Equals(selectedCategory, StringComparison.OrdinalIgnoreCase) || p.Category.StartsWith(selectedCategory + " >", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var scopeArgs = new ChatScopeNavigationArgs
            {
                ScopeType = ChatScopeType.Collection,
                ScopeId = selectedCategory,
                ScopeName = selectedCategory,
                ResourceDocIds = new HashSet<string>(matchingPapers.Select(p => p.ItemId))
            };

            MainWindow.Current?.Navigate(typeof(ChatPage), scopeArgs);
        }

        private async void AddToProject_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                var projects = await _projectService.GetProjectsAsync();
                if (projects.Count == 0)
                {
                    var noProjDialog = new ContentDialog
                    {
                        Title = "No Projects Found",
                        Content = "Please create a project first on the Projects page.",
                        PrimaryButtonText = "Go to Projects",
                        CloseButtonText = "Cancel",
                        XamlRoot = this.XamlRoot
                    };
                    var r = await noProjDialog.ShowAsync();
                    if (r == ContentDialogResult.Primary)
                    {
                        MainWindow.Current?.Navigate(typeof(ProjectsPage));
                    }
                    return;
                }

                var panel = new StackPanel { Spacing = 8, Width = 380 };
                panel.Children.Add(new TextBlock { Text = $"Add '{paper.Title}' to project:", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });

                var checkBoxes = new Dictionary<string, CheckBox>();
                foreach (var proj in projects)
                {
                    var isAttached = proj.ResourceItemIds != null && proj.ResourceItemIds.Contains(paper.ItemId);
                    var cb = new CheckBox
                    {
                        Content = $"{proj.Name} ({proj.ResourceCount} resources)",
                        IsChecked = isAttached,
                        Tag = proj.Id,
                        Margin = new Thickness(0, 2, 0, 2)
                    };
                    checkBoxes[proj.Id] = cb;
                    panel.Children.Add(cb);
                }

                var dialog = new ContentDialog
                {
                    Title = "Add Paper to Research Project",
                    Content = new ScrollViewer { Content = panel, MaxHeight = 350 },
                    PrimaryButtonText = "Save",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = this.XamlRoot
                };

                var res = await dialog.ShowAsync();
                if (res == ContentDialogResult.Primary)
                {
                    foreach (var kvp in checkBoxes)
                    {
                        var projId = kvp.Key;
                        var proj = projects.FirstOrDefault(p => p.Id == projId);
                        var isChecked = kvp.Value.IsChecked == true;
                        var currentlyAttached = proj?.ResourceItemIds != null && proj.ResourceItemIds.Contains(paper.ItemId);

                        if (isChecked && !currentlyAttached)
                        {
                            await _projectService.AddResourceToProjectAsync(projId, paper.ItemId);
                        }
                        else if (!isChecked && currentlyAttached)
                        {
                            await _projectService.RemoveResourceFromProjectAsync(projId, paper.ItemId);
                        }
                    }
                }
            }
        }

        private void LibraryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LibraryList.SelectedItem is PaperModel paper)
            {
                _selectedPaper = paper;
            }
        }

        private async void LibraryList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (_selectedPaper != null)
            {
                await OpenPaperInNewTabAsync(_selectedPaper);
            }
        }

        private async void OpenPaperInTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                await OpenPaperInNewTabAsync(paper);
            }
        }

        private void CopyBibTex_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(paper.BibTex);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                btn.Content = "✅ Copied";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { btn.Content = "📋 BibTeX"; timer.Stop(); };
                timer.Start();
            }
        }

        private async void EditPaper_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                await OpenMetadataEditorTabAsync(paper);
            }
        }

        private async void LibraryTabView_AddTabButtonClick(TabView sender, object args)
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
                    var paper = new PaperModel
                    {
                        ItemId = Guid.NewGuid().ToString(),
                        Title = file.Name,
                        Author = "Local Document",
                        PdfPath = file.Path,
                        Year = DateTime.Now.Year.ToString()
                    };
                    await OpenPaperInNewTabAsync(paper);
                }
            }
            catch { }
        }

        private void LibraryTabView_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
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

        private async void OpenWebUrlDialog_Click(object sender, RoutedEventArgs e)
        {
            var urlBox = new TextBox { PlaceholderText = "https://arxiv.org/ or enter web URL...", Width = 380 };
            var dialog = new ContentDialog
            {
                Title = "Open Web Page in Library Tab",
                Content = urlBox,
                PrimaryButtonText = "Open Web Tab",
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
                await OpenWebPageInTabAsync(url, url);
            }
        }

        public async Task OpenPaperInNewTabAsync(PaperModel paper)
        {
            // If it is a webpage or website link, open as a Web Tab
            if (paper.IsWebPage && !paper.HasPdf)
            {
                await OpenWebPageInTabAsync(paper.Title, paper.Url);
                return;
            }

            // Check if already open
            foreach (var item in LibraryTabView.TabItems)
            {
                if (item is TabViewItem existingTab && (string)existingTab.Tag == paper.ItemId)
                {
                    LibraryTabView.SelectedItem = existingTab;
                    return;
                }
            }

            var tab = new TabViewItem
            {
                Header = $"📄 {paper.Title}",
                Tag = paper.ItemId,
                IsClosable = true,
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
                HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
            };

            // Document Canvas (Native PDF Viewer or Missing File Fallback)
            if (!string.IsNullOrWhiteSpace(paper.PdfPath) && File.Exists(paper.PdfPath))
            {
                var pdfViewer = new NativePdfViewer
                {
                    HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                    VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
                };
                pdfViewer.ChatRequested += (s, p) =>
                {
                    var scopeArgs = new ChatScopeNavigationArgs
                    {
                        ScopeType = ChatScopeType.Document,
                        ScopeId = p.ItemId,
                        ScopeName = p.Title,
                        ResourceDocIds = new HashSet<string> { p.ItemId }
                    };
                    MainWindow.Current?.Navigate(typeof(ChatPage), scopeArgs);
                };

                tab.Content = pdfViewer;
                LibraryTabView.TabItems.Add(tab);
                LibraryTabView.SelectedItem = tab;

                await pdfViewer.LoadPdfAsync(paper.PdfPath, paper);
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

                var noPdfState = new StackPanel
                {
                    VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
                    HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
                    Spacing = 12,
                    Padding = new Thickness(24),
                    MaxWidth = 600
                };
                noPdfState.Children.Add(new FontIcon { Glyph = "\uE7BA", FontSize = 44, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"], HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center });
                noPdfState.Children.Add(new TextBlock { Text = !string.IsNullOrWhiteSpace(paper.PdfPath) ? "Local PDF file was moved or not found at path." : "No local PDF file attached to this paper entry.", FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 15, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center });
                
                if (!string.IsNullOrWhiteSpace(paper.Abstract))
                {
                    noPdfState.Children.Add(new TextBlock { Text = paper.Abstract, TextWrapping = TextWrapping.Wrap, MaxHeight = 150, TextAlignment = TextAlignment.Center, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"] });
                }

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
                
                // Locate File button
                var locateBtn = new Button { Content = "📁 Locate Local PDF", FontSize = 11, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
                locateBtn.Click += async (s, e) =>
                {
                    var picker = new Windows.Storage.Pickers.FileOpenPicker();
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                    picker.FileTypeFilter.Add(".pdf");
                    var picked = await picker.PickSingleFileAsync();
                    if (picked != null)
                    {
                        paper.PdfPath = picked.Path;
                        await _syncService.UpdatePaperAsync(paper);
                        LibraryTabView.TabItems.Remove(tab);
                        await OpenPaperInNewTabAsync(paper);
                    }
                };

                // Online search buttons
                var scholarBtn = new Button { Content = "🌐 Google Scholar", FontSize = 11 };
                scholarBtn.Click += async (s, e) =>
                {
                    var searchUrl = $"https://scholar.google.com/scholar?q={Uri.EscapeDataString(paper.Title)}";
                    await OpenWebPageInTabAsync($"Scholar: {paper.Title}", searchUrl);
                };

                var arxivBtn = new Button { Content = "🌐 arXiv", FontSize = 11 };
                arxivBtn.Click += async (s, e) =>
                {
                    var arxivUrl = $"https://arxiv.org/search/?query={Uri.EscapeDataString(paper.Title)}&searchtype=all";
                    await OpenWebPageInTabAsync($"arXiv: {paper.Title}", arxivUrl);
                };

                btnRow.Children.Add(locateBtn);
                btnRow.Children.Add(scholarBtn);
                btnRow.Children.Add(arxivBtn);
                noPdfState.Children.Add(btnRow);

                Grid.SetRow(noPdfState, 1);
                container.Children.Add(noPdfState);
                tab.Content = container;

                LibraryTabView.TabItems.Add(tab);
                LibraryTabView.SelectedItem = tab;
            }
        }

        public async Task OpenWebPageInTabAsync(string title, string url)
        {
            var cleanUrl = url.Trim();
            if (!cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                cleanUrl = "https://" + cleanUrl;
            }

            // Check if already open
            foreach (var item in LibraryTabView.TabItems)
            {
                if (item is TabViewItem existingTab && (string)existingTab.Tag == cleanUrl)
                {
                    LibraryTabView.SelectedItem = existingTab;
                    return;
                }
            }

            var tab = new TabViewItem
            {
                Header = $"🌐 {title}",
                Tag = cleanUrl,
                IsClosable = true,
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
                HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
            };

            var browser = new InAppWebBrowser
            {
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
            };
            tab.Content = browser;

            LibraryTabView.TabItems.Add(tab);
            LibraryTabView.SelectedItem = tab;

            await browser.NavigateToUrlAsync(cleanUrl);
        }

        public Task OpenMetadataEditorTabAsync(PaperModel paper)
        {
            var tab = new TabViewItem
            {
                Header = $"📝 Edit: {paper.Title}",
                Tag = $"edit_{paper.ItemId}",
                IsClosable = true
            };

            var scroll = new ScrollViewer { Padding = new Thickness(24) };
            var form = new StackPanel { Spacing = 12, MaxWidth = 650, HorizontalAlignment = HorizontalAlignment.Left };

            form.Children.Add(new TextBlock { Text = "✏️ Edit Document Metadata (Non-Destructive)", FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 15 });
            form.Children.Add(new TextBlock { Text = "Saved locally to your research assistant. Your original Zotero database is never modified.", FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"] });

            var titleBox = new TextBox { Header = "Title", Text = paper.Title };
            var authorBox = new TextBox { Header = "Authors", Text = paper.Author };
            var yearBox = new TextBox { Header = "Year", Text = paper.Year };
            var catBox = new TextBox { Header = "Category", Text = paper.Category };
            var pubBox = new TextBox { Header = "Publication / Journal", Text = paper.Publication };
            var doiBox = new TextBox { Header = "DOI", Text = paper.Doi };
            var abstractBox = new TextBox { Header = "Abstract", Text = paper.Abstract, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 100 };

            var saveBtn = new Button { Content = "💾 Save Changes", Style = (Style)Application.Current.Resources["AccentButtonStyle"], Padding = new Thickness(14, 6, 14, 6) };
            var statusText = new TextBlock { FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"], Visibility = Visibility.Collapsed };

            saveBtn.Click += async (s, e) =>
            {
                paper.Title = titleBox.Text.Trim();
                paper.Author = authorBox.Text.Trim();
                paper.Year = yearBox.Text.Trim();
                paper.Category = catBox.Text.Trim();
                paper.Publication = pubBox.Text.Trim();
                paper.Doi = doiBox.Text.Trim();
                paper.Abstract = abstractBox.Text.Trim();

                await _syncService.UpdatePaperAsync(paper);
                tab.Header = $"📝 Edit: {paper.Title}";
                statusText.Text = "✅ Changes saved successfully!";
                statusText.Visibility = Visibility.Visible;
                ApplyFilters();
            };

            form.Children.Add(titleBox);
            form.Children.Add(authorBox);
            form.Children.Add(yearBox);
            form.Children.Add(catBox);
            form.Children.Add(pubBox);
            form.Children.Add(doiBox);
            form.Children.Add(abstractBox);
            form.Children.Add(saveBtn);
            form.Children.Add(statusText);

            scroll.Content = form;
            tab.Content = scroll;

            LibraryTabView.TabItems.Add(tab);
            LibraryTabView.SelectedItem = tab;

            return Task.CompletedTask;
        }
    }
}
