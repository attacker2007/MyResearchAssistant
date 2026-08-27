using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MyResearchAssistant.Views
{
    public sealed partial class ResearchSearchPage : Page
    {
        private readonly IAcademicDiscoveryService _discoveryService;
        private readonly IProjectService _projectService;
        private readonly ICustomPaperService _customPaperService;
        private readonly IZoteroSyncService _syncService;

        private CancellationTokenSource? _searchCts;
        private bool _isInitialized;

        public ObservableCollection<DiscoverySearchResult> Results { get; } = new();

        public ResearchSearchPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;

            var services = (Application.Current as App)!.Host.Services;
            _discoveryService = services.GetRequiredService<IAcademicDiscoveryService>();
            _projectService = services.GetRequiredService<IProjectService>();
            _customPaperService = services.GetRequiredService<ICustomPaperService>();
            _syncService = services.GetRequiredService<IZoteroSyncService>();

            ResultsListView.ItemsSource = Results;
            _isInitialized = true;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is string initialQuery && !string.IsNullOrWhiteSpace(initialQuery))
            {
                SearchQueryBox.Text = initialQuery;
                PerformSearch();
            }
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            PerformSearch();
        }

        private void SearchQueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                PerformSearch();
            }
        }

        private void TopicChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Content is string topicText)
            {
                // Remove leading emoji icon if present
                var cleanTopic = topicText;
                var spaceIdx = topicText.IndexOf(' ');
                if (spaceIdx > 0 && spaceIdx < 4)
                {
                    cleanTopic = topicText.Substring(spaceIdx + 1).Trim();
                }

                SearchQueryBox.Text = cleanTopic;
                PerformSearch();
            }
        }

        private void FilterOrSortChanged(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            if (Results.Count > 0 && !string.IsNullOrWhiteSpace(SearchQueryBox.Text))
            {
                PerformSearch();
            }
        }

        private void FilterOrSortChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized) return;
            if (Results.Count > 0 && !string.IsNullOrWhiteSpace(SearchQueryBox.Text))
            {
                PerformSearch();
            }
        }

        private void YearBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitialized) return;
        }

        private async void PerformSearch()
        {
            var query = SearchQueryBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(query)) return;

            _searchCts?.Cancel();
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;

            // Update UI State: Loading
            WelcomePanel.Visibility = Visibility.Collapsed;
            NoResultsPanel.Visibility = Visibility.Collapsed;
            ResultsContainer.Visibility = Visibility.Collapsed;
            LoadingPanel.Visibility = Visibility.Visible;
            SearchExecuteButton.IsEnabled = false;

            var sourceSelection = (SourceFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All Sources";
            var sourceKey = sourceSelection switch
            {
                var s when s.Contains("Semantic") => "Semantic Scholar",
                var s when s.Contains("arXiv") => "arXiv",
                var s when s.Contains("CrossRef") => "CrossRef",
                var s when s.Contains("OpenAlex") => "OpenAlex",
                var s when s.Contains("PubMed") => "PubMed",
                _ => "All"
            };

            var sortSelection = (SortByCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Relevance";
            var sortKey = sortSelection switch
            {
                "Most Cited" => "citations",
                "Newest" => "newest",
                "Oldest" => "oldest",
                _ => "relevance"
            };

            int.TryParse(FromYearBox.Text?.Trim(), out int fromYear);
            int.TryParse(ToYearBox.Text?.Trim(), out int toYear);
            var oaOnly = OpenAccessOnlyCheck.IsChecked == true;

            var options = new DiscoverySearchOptions
            {
                SourceFilter = sourceKey,
                SortBy = sortKey,
                FromYear = fromYear > 0 ? fromYear : null,
                ToYear = toYear > 0 ? toYear : null,
                OpenAccessOnly = oaOnly,
                Limit = 35
            };

            var sw = Stopwatch.StartNew();

            try
            {
                var searchResults = await _discoveryService.SearchAsync(query, options, ct);
                sw.Stop();

                Results.Clear();
                foreach (var item in searchResults)
                {
                    Results.Add(item);
                }

                LoadingPanel.Visibility = Visibility.Collapsed;
                SearchExecuteButton.IsEnabled = true;

                if (Results.Count == 0)
                {
                    NoResultsPanel.Visibility = Visibility.Visible;
                }
                else
                {
                    ResultsContainer.Visibility = Visibility.Visible;
                    var oaCount = Results.Count(r => r.IsOpenAccess || r.HasPdfUrl);
                    ResultsSummaryText.Text = $"Found {Results.Count} results in {sw.Elapsed.TotalSeconds:F2}s ({oaCount} Open Access / PDF available)";
                }
            }
            catch (OperationCanceledException)
            {
                // Search cancelled by newer request
            }
            catch (Exception ex)
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
                SearchExecuteButton.IsEnabled = true;
                NoResultsPanel.Visibility = Visibility.Visible;
                ResultsSummaryText.Text = $"Search failed: {ex.Message}";
            }
        }

        #region Card Actions

        private async void DownloadPdf_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscoverySearchResult item)
            {
                // If already downloaded, open it in default viewer / library tab
                if (item.IsDownloaded && !string.IsNullOrWhiteSpace(item.LocalDownloadedPath) && File.Exists(item.LocalDownloadedPath))
                {
                    try
                    {
                        var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(item.LocalDownloadedPath);
                        await Launcher.LaunchFileAsync(storageFile);
                    }
                    catch
                    {
                        Process.Start(new ProcessStartInfo(item.LocalDownloadedPath) { UseShellExecute = true });
                    }
                    return;
                }

                btn.IsEnabled = false;
                try
                {
                    var downloadedPath = await _discoveryService.DownloadPdfAsync(item);
                    if (!string.IsNullOrWhiteSpace(downloadedPath) && File.Exists(downloadedPath))
                    {
                        item.LocalDownloadedPath = downloadedPath;
                    }
                    else
                    {
                        var failDialog = new ContentDialog
                        {
                            Title = "PDF Download Unavailable",
                            Content = "Direct open access PDF is not freely hosted at this publisher endpoint. You can open the official paper web page using the Web link button.",
                            CloseButtonText = "OK",
                            XamlRoot = this.XamlRoot
                        };
                        await failDialog.ShowAsync();
                    }
                }
                catch (Exception ex)
                {
                    var errDialog = new ContentDialog
                    {
                        Title = "Download Error",
                        Content = $"Could not download PDF: {ex.Message}",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await errDialog.ShowAsync();
                }
                finally
                {
                    btn.IsEnabled = true;
                }
            }
        }

        private void CopyBibTex_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscoverySearchResult item)
            {
                var package = new DataPackage();
                package.SetText(item.BibTex);
                Clipboard.SetContent(package);

                var originalContent = btn.Content;
                btn.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Children =
                    {
                        new FontIcon { Glyph = "\uE73E", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LimeGreen) },
                        new TextBlock { Text = "Copied!", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LimeGreen) }
                    }
                };

                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
                timer.Tick += (s, ev) =>
                {
                    btn.Content = originalContent;
                    timer.Stop();
                };
                timer.Start();
            }
        }

        private async void ViewCitations_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button && ((FrameworkElement)sender).Tag is DiscoverySearchResult item)
            {
                var dialogGrid = new Grid { Width = 520, MaxHeight = 440, Margin = new Thickness(0, 8, 0, 0) };
                dialogGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                dialogGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                var tabView = new TabView
                {
                    IsAddTabButtonVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch
                };

                // Tab 1: BibTeX (for Zotero & LaTeX)
                var bibBox = new TextBox
                {
                    Text = item.BibTex,
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas, Courier New"),
                    FontSize = 12,
                    Height = 220,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
                var bibStack = new StackPanel { Spacing = 8, Padding = new Thickness(10) };
                bibStack.Children.Add(new TextBlock { Text = "BibTeX Reference (Standard format for Zotero, Mendeley & Overleaf):", FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"] });
                bibStack.Children.Add(bibBox);
                var copyBibBtn = new Button { Content = "Copy BibTeX", HorizontalAlignment = HorizontalAlignment.Right };
                copyBibBtn.Click += (s, ev) =>
                {
                    var dp = new DataPackage();
                    dp.SetText(item.BibTex);
                    Clipboard.SetContent(dp);
                    copyBibBtn.Content = "Copied to Clipboard!";
                };
                bibStack.Children.Add(copyBibBtn);

                tabView.TabItems.Add(new TabViewItem { Header = "BibTeX", Content = bibStack, IsClosable = false });

                // Tab 2: RIS (for Zotero Native Import)
                var risBox = new TextBox
                {
                    Text = item.RisFormat,
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas, Courier New"),
                    FontSize = 12,
                    Height = 220,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
                var risStack = new StackPanel { Spacing = 8, Padding = new Thickness(10) };
                risStack.Children.Add(new TextBlock { Text = "RIS Reference (Native Zotero, EndNote & RefMan format):", FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"] });
                risStack.Children.Add(risBox);
                var copyRisBtn = new Button { Content = "Copy RIS", HorizontalAlignment = HorizontalAlignment.Right };
                copyRisBtn.Click += (s, ev) =>
                {
                    var dp = new DataPackage();
                    dp.SetText(item.RisFormat);
                    Clipboard.SetContent(dp);
                    copyRisBtn.Content = "Copied to Clipboard!";
                };
                risStack.Children.Add(copyRisBtn);

                tabView.TabItems.Add(new TabViewItem { Header = "RIS (Zotero)", Content = risStack, IsClosable = false });

                // Tab 3: Standard Citations (APA, IEEE, MLA)
                var styleStack = new StackPanel { Spacing = 14, Padding = new Thickness(10) };

                // APA
                var apaBlock = new StackPanel { Spacing = 4 };
                apaBlock.Children.Add(new TextBlock { Text = "APA 7th Edition:", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 12 });
                var apaBox = new TextBox { Text = item.ApaCitation, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
                apaBlock.Children.Add(apaBox);
                styleStack.Children.Add(apaBlock);

                // IEEE
                var ieeeBlock = new StackPanel { Spacing = 4 };
                ieeeBlock.Children.Add(new TextBlock { Text = "IEEE Style:", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 12 });
                var ieeeBox = new TextBox { Text = item.IeeeCitation, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
                ieeeBlock.Children.Add(ieeeBox);
                styleStack.Children.Add(ieeeBlock);

                // MLA
                var mlaBlock = new StackPanel { Spacing = 4 };
                mlaBlock.Children.Add(new TextBlock { Text = "MLA 9th Edition:", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 12 });
                var mlaBox = new TextBox { Text = item.MlaCitation, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
                mlaBlock.Children.Add(mlaBox);
                styleStack.Children.Add(mlaBlock);

                tabView.TabItems.Add(new TabViewItem { Header = "APA / IEEE / MLA", Content = new ScrollViewer { Content = styleStack }, IsClosable = false });

                Grid.SetRow(tabView, 0);
                dialogGrid.Children.Add(tabView);

                var citationDialog = new ContentDialog
                {
                    Title = "Citation & Reference Formats",
                    Content = dialogGrid,
                    CloseButtonText = "Close",
                    XamlRoot = this.XamlRoot
                };

                await citationDialog.ShowAsync();
            }
        }

        private async void ImportToLibrary_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscoverySearchResult item)
            {
                btn.IsEnabled = false;
                var origContent = btn.Content;
                btn.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Children =
                    {
                        new ProgressRing { IsActive = true, Width = 12, Height = 12 },
                        new TextBlock { Text = "Importing...", FontSize = 11 }
                    }
                };

                try
                {
                    var paper = await _discoveryService.ImportSearchResultToLibraryAsync(item);

                    btn.Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 4,
                        Children =
                        {
                            new FontIcon { Glyph = "\uE73E", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LimeGreen) },
                            new TextBlock { Text = "Imported!", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LimeGreen) }
                        }
                    };

                    // Offer to view paper in Library tab or open chat
                    var tipDialog = new ContentDialog
                    {
                        Title = "Paper Successfully Imported",
                        Content = $"'{item.Title}' has been imported and indexed into your Research Library and LanceDB vector store for AI Chat & Synthesis.\n\nWould you like to open it in your Library now?",
                        PrimaryButtonText = "Open in Library",
                        CloseButtonText = "Continue Searching",
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = this.XamlRoot
                    };

                    var tipRes = await tipDialog.ShowAsync();
                    if (tipRes == ContentDialogResult.Primary)
                    {
                        MainWindow.Current?.Navigate(typeof(LibraryPage), paper);
                    }
                }
                catch (Exception ex)
                {
                    btn.Content = origContent;
                    var errDialog = new ContentDialog
                    {
                        Title = "Import Failed",
                        Content = $"Could not import paper to library: {ex.Message}",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await errDialog.ShowAsync();
                }
                finally
                {
                    btn.IsEnabled = true;
                }
            }
        }

        private async void AddToProject_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscoverySearchResult item)
            {
                var projects = await _projectService.GetProjectsAsync();
                if (projects.Count == 0)
                {
                    var noProjDialog = new ContentDialog
                    {
                        Title = "No Active Projects",
                        Content = "You do not have any research projects created yet. Would you like to create a new project?",
                        PrimaryButtonText = "Go to Projects",
                        CloseButtonText = "Cancel",
                        XamlRoot = this.XamlRoot
                    };
                    var res = await noProjDialog.ShowAsync();
                    if (res == ContentDialogResult.Primary)
                    {
                        MainWindow.Current?.Navigate(typeof(ProjectsPage));
                    }
                    return;
                }

                // Project Selector Flyout Menu
                var menu = new MenuFlyout();
                foreach (var proj in projects)
                {
                    var mi = new MenuFlyoutItem
                    {
                        Text = proj.Name,
                        Icon = new FontIcon { Glyph = "\uE8B7" }
                    };

                    mi.Click += async (s, ev) =>
                    {
                        try
                        {
                            var paper = await _discoveryService.ImportSearchResultToLibraryAsync(item);
                            await _projectService.AddResourceToProjectAsync(proj.Id, paper.ItemId);

                            var okDialog = new ContentDialog
                            {
                                Title = "Added to Project",
                                Content = $"'{item.Title}' was added to project '{proj.Name}'.",
                                CloseButtonText = "OK",
                                XamlRoot = this.XamlRoot
                            };
                            await okDialog.ShowAsync();
                        }
                        catch (Exception ex)
                        {
                            var errDialog = new ContentDialog
                            {
                                Title = "Error Adding to Project",
                                Content = ex.Message,
                                CloseButtonText = "OK",
                                XamlRoot = this.XamlRoot
                            };
                            await errDialog.ShowAsync();
                        }
                    };

                    menu.Items.Add(mi);
                }

                menu.ShowAt(btn);
            }
        }

        private async void OpenWebPage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscoverySearchResult item)
            {
                var targetUrl = !string.IsNullOrWhiteSpace(item.DoiUrl) ? item.DoiUrl : item.Url;
                if (!string.IsNullOrWhiteSpace(targetUrl))
                {
                    if (Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
                    {
                        await Launcher.LaunchUriAsync(uri);
                    }
                }
            }
        }

        private async void OpenDownloadsFolder_Click(object sender, RoutedEventArgs e)
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folderPath = Path.Combine(appData, "MyResearchAssistant", "Downloads");
            Directory.CreateDirectory(folderPath);

            try
            {
                var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(folderPath);
                await Launcher.LaunchFolderAsync(folder);
            }
            catch
            {
                Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true });
            }
        }

        #endregion

        #region Batch Operations

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            var allSelected = Results.All(r => r.IsSelected);
            var targetState = !allSelected;
            foreach (var r in Results)
            {
                r.IsSelected = targetState;
            }
            SelectAllButton.Content = targetState ? "Deselect All" : "Select All";
        }

        private async void ExportSelectedBib_Click(object sender, RoutedEventArgs e)
        {
            var selected = Results.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0) selected = Results.ToList();

            if (selected.Count == 0)
            {
                var noItemsDialog = new ContentDialog
                {
                    Title = "No Items to Export",
                    Content = "Please perform a search and select items to export.",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await noItemsDialog.ShowAsync();
                return;
            }

            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("BibTeX File (for Zotero / LaTeX)", new List<string> { ".bib" });
                picker.SuggestedFileName = "exported_references.bib";

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    var success = await _discoveryService.ExportToBibTexFileAsync(selected, file.Path);
                    if (success)
                    {
                        var okDialog = new ContentDialog
                        {
                            Title = "BibTeX Export Complete",
                            Content = $"Successfully exported {selected.Count} references to '{file.Name}'. You can now import this file directly into Zotero via File -> Import.",
                            CloseButtonText = "OK",
                            XamlRoot = this.XamlRoot
                        };
                        await okDialog.ShowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                var errDialog = new ContentDialog
                {
                    Title = "Export Failed",
                    Content = ex.Message,
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await errDialog.ShowAsync();
            }
        }

        private async void ExportSelectedRis_Click(object sender, RoutedEventArgs e)
        {
            var selected = Results.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0) selected = Results.ToList();

            if (selected.Count == 0) return;

            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("RIS File (Zotero / EndNote)", new List<string> { ".ris" });
                picker.SuggestedFileName = "exported_references.ris";

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    var success = await _discoveryService.ExportToRisFileAsync(selected, file.Path);
                    if (success)
                    {
                        var okDialog = new ContentDialog
                        {
                            Title = "RIS Export Complete",
                            Content = $"Successfully exported {selected.Count} references to '{file.Name}' in RIS format.",
                            CloseButtonText = "OK",
                            XamlRoot = this.XamlRoot
                        };
                        await okDialog.ShowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                var errDialog = new ContentDialog
                {
                    Title = "Export Failed",
                    Content = ex.Message,
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await errDialog.ShowAsync();
            }
        }

        private async void DownloadSelectedPdfs_Click(object sender, RoutedEventArgs e)
        {
            var selected = Results.Where(r => r.IsSelected && r.HasPdfUrl).ToList();
            if (selected.Count == 0) selected = Results.Where(r => r.HasPdfUrl).ToList();

            if (selected.Count == 0)
            {
                var noPdfDialog = new ContentDialog
                {
                    Title = "No Open Access PDFs",
                    Content = "None of the selected items have direct Open Access PDF links available.",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await noPdfDialog.ShowAsync();
                return;
            }

            DownloadAllPdfsButton.IsEnabled = false;

            int downloadedCount = 0;
            using var semaphore = new SemaphoreSlim(3, 3);
            var tasks = new List<Task>();

            foreach (var item in selected)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        var path = await _discoveryService.DownloadPdfAsync(item);
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            Interlocked.Increment(ref downloadedCount);
                        }
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }));
            }

            await Task.WhenAll(tasks);
            DownloadAllPdfsButton.IsEnabled = true;

            var doneDialog = new ContentDialog
            {
                Title = "Batch Download Complete",
                Content = $"Downloaded {downloadedCount} of {selected.Count} PDFs into your local Downloads folder.",
                PrimaryButtonText = "Open Downloads Folder",
                CloseButtonText = "Done",
                XamlRoot = this.XamlRoot
            };

            var res = await doneDialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
            {
                OpenDownloadsFolder_Click(this, new RoutedEventArgs());
            }
        }

        #endregion
    }
}
