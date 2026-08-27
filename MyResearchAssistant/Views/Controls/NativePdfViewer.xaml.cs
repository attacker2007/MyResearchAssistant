using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using MyResearchAssistant.Models;
using UglyToad.PdfPig;

namespace MyResearchAssistant.Views.Controls
{
    public sealed partial class NativePdfViewer : UserControl
    {
        private Windows.Data.Pdf.PdfDocument? _pdfDocument;
        private string? _filePath;
        private PaperModel? _paper;
        private double _currentZoom = 1.0;
        private int _rotationDegrees = 0;
        private bool _isDarkMode = false;
        private uint _currentPageIndex = 0; // 0-based
        private uint _totalPages = 0;
        private readonly List<Border> _pageContainers = new();
        private readonly Dictionary<uint, BitmapImage> _renderedPagesCache = new();
        private readonly SemaphoreSlim _renderLock = new(1, 1);
        private readonly DispatcherTimer _scrollDebounceTimer;
        private bool _isGeneratingThumbnails;
        private CancellationTokenSource? _searchCts;
        private readonly List<int> _searchResultsPageNumbers = new();
        private int _currentSearchResultIndex = -1;

        public ObservableCollection<PdfThumbnailItem> Thumbnails { get; } = new();
        public ObservableCollection<ChatMessageModel> MiniChatMessages { get; } = new();

        public event EventHandler<PaperModel>? ChatRequested;

        public NativePdfViewer()
        {
            this.InitializeComponent();
            ThumbnailListView.ItemsSource = Thumbnails;
            MiniChatListView.ItemsSource = MiniChatMessages;

            _scrollDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _scrollDebounceTimer.Tick += (s, e) =>
            {
                _scrollDebounceTimer.Stop();
                ProcessScrollViewport();
            };
        }

        /// <summary>
        /// Loads and renders the PDF document from the specified file path.
        /// </summary>
        public async Task LoadPdfAsync(string filePath, PaperModel? paper = null)
        {
            _filePath = filePath;
            _paper = paper;

            if (paper != null)
            {
                BibTexButton.Visibility = !string.IsNullOrWhiteSpace(paper.BibTex) ? Visibility.Visible : Visibility.Collapsed;
            }

            // Load isolated mini-chat for this specific paper
            await LoadMiniChatAsync();

            if (!File.Exists(filePath))
            {
                ShowError("File Not Found", $"The PDF document could not be located at '{filePath}'.");
                return;
            }

            LoadingIndicator.Visibility = Visibility.Visible;
            ErrorInfoBar.IsOpen = false;
            PagesStackPanel.Children.Clear();
            _pageContainers.Clear();
            _renderedPagesCache.Clear();
            Thumbnails.Clear();

            try
            {
                var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(filePath));
                _pdfDocument = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
                _totalPages = _pdfDocument.PageCount;

                TotalPagesText.Text = _totalPages.ToString();
                CurrentPageBox.Text = "1";
                DocInfoText.Text = $"{Path.GetFileName(filePath)} — {_totalPages} Pages";

                // Sample page 0 for default page dimensions
                Windows.Foundation.Size defaultPageSize = new Windows.Foundation.Size(612, 792);
                if (_totalPages > 0)
                {
                    using var firstPage = _pdfDocument.GetPage(0);
                    defaultPageSize = firstPage.Size;
                }

                // Initialize page placeholders for all pages without blocking GetPage calls
                for (uint i = 0; i < _totalPages; i++)
                {
                    var pageBorder = new Border
                    {
                        Tag = i,
                        Background = new SolidColorBrush(Microsoft.UI.Colors.White),
                        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(2),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 12),
                        Width = defaultPageSize.Width * _currentZoom,
                        Height = defaultPageSize.Height * _currentZoom
                    };

                    _pageContainers.Add(pageBorder);
                    PagesStackPanel.Children.Add(pageBorder);
                }

                LoadingIndicator.Visibility = Visibility.Collapsed;

                // Render initial visible pages
                await RenderVisiblePagesAsync();
            }
            catch (Exception ex)
            {
                LoadingIndicator.Visibility = Visibility.Collapsed;
                ShowError("Error Opening PDF", $"Failed to parse and render PDF document: {ex.Message}");
            }
        }

        private async Task RenderVisiblePagesAsync()
        {
            if (_pdfDocument == null || _pageContainers.Count == 0) return;

            await _renderLock.WaitAsync();
            try
            {
                // Active render window: current page - 1 to current page + 2
                uint start = _currentPageIndex > 1 ? _currentPageIndex - 1 : 0;
                uint end = Math.Min(_currentPageIndex + 3, _totalPages);

                // 1. Virtualize & unload pages far outside viewport to free memory
                for (int j = 0; j < _pageContainers.Count; j++)
                {
                    if (j < (int)start - 2 || j > (int)end + 2)
                    {
                        var container = _pageContainers[j];
                        if (container.Child is Image)
                        {
                            container.Child = null; // Free GPU bitmap texture immediately
                        }
                    }
                }

                // 2. Render visible pages
                for (uint i = start; i < end; i++)
                {
                    if (i >= _pageContainers.Count) break;
                    var container = _pageContainers[(int)i];

                    // Check if already rendered
                    if (container.Child is Image) continue;

                    using var page = _pdfDocument.GetPage(i);
                    using var stream = new InMemoryRandomAccessStream();

                    var renderScale = Math.Min(1.5, Math.Max(1.0, _currentZoom * 1.25));
                    var options = new PdfPageRenderOptions
                    {
                        DestinationWidth = (uint)(page.Size.Width * renderScale),
                        DestinationHeight = (uint)(page.Size.Height * renderScale)
                    };

                    await page.RenderToStreamAsync(stream, options);

                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream);

                    var img = new Image
                    {
                        Source = bitmap,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch
                    };

                    if (_rotationDegrees != 0)
                    {
                        img.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                        img.RenderTransform = new RotateTransform { Angle = _rotationDegrees };
                    }

                    if (_isDarkMode)
                    {
                        ApplyDarkModeToImage(img);
                    }

                    bool isRotatedSideways = _rotationDegrees == 90 || _rotationDegrees == 270;
                    container.Width = (isRotatedSideways ? page.Size.Height : page.Size.Width) * _currentZoom;
                    container.Height = (isRotatedSideways ? page.Size.Width : page.Size.Height) * _currentZoom;
                    container.Child = img;
                }
            }
            catch { }
            finally
            {
                _renderLock.Release();
            }
        }

        private async Task GenerateThumbnailsAsync()
        {
            if (_pdfDocument == null || _isGeneratingThumbnails) return;
            _isGeneratingThumbnails = true;

            try
            {
                for (uint i = 0; i < _totalPages; i++)
                {
                    if (ThumbnailColumn.Width.Value == 0) break; // Stop if thumbnail drawer was closed

                    try
                    {
                        using var page = _pdfDocument.GetPage(i);
                        using var stream = new InMemoryRandomAccessStream();

                        var options = new PdfPageRenderOptions
                        {
                            DestinationWidth = 120
                        };
                        await page.RenderToStreamAsync(stream, options);

                        var bitmap = new BitmapImage();
                        await bitmap.SetSourceAsync(stream);

                        uint pageNum = i + 1;
                        Thumbnails.Add(new PdfThumbnailItem
                        {
                            PageIndex = pageNum - 1,
                            PageNumber = pageNum,
                            PageLabel = $"Page {pageNum}",
                            ThumbnailImage = bitmap
                        });

                        await Task.Delay(30); // Yield between pages to keep UI silky smooth
                    }
                    catch { }
                }
            }
            finally
            {
                _isGeneratingThumbnails = false;
            }
        }

        private async Task ReRenderAllPagesAsync()
        {
            if (_pdfDocument == null) return;

            bool isRotatedSideways = _rotationDegrees == 90 || _rotationDegrees == 270;
            foreach (var container in _pageContainers)
            {
                var idx = (uint)container.Tag;
                using var page = _pdfDocument.GetPage(idx);
                container.Width = (isRotatedSideways ? page.Size.Height : page.Size.Width) * _currentZoom;
                container.Height = (isRotatedSideways ? page.Size.Width : page.Size.Height) * _currentZoom;
                container.Child = new ProgressRing
                {
                    IsActive = true,
                    Width = 24,
                    Height = 24,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            ZoomLevelText.Text = $"{(int)(_currentZoom * 100)}%";
            await RenderVisiblePagesAsync();
        }

        private void ScrollToPage(uint pageIndex)
        {
            if (pageIndex >= _pageContainers.Count) return;
            _currentPageIndex = pageIndex;
            CurrentPageBox.Text = (pageIndex + 1).ToString();

            var targetBorder = _pageContainers[(int)pageIndex];
            var transform = targetBorder.TransformToVisual(PagesStackPanel);
            var point = transform.TransformPoint(new Windows.Foundation.Point(0, 0));

            MainScrollViewer.ChangeView(null, point.Y, null, false);
            _ = RenderVisiblePagesAsync();
        }

        private void MainScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            _scrollDebounceTimer.Stop();
            _scrollDebounceTimer.Start();
        }

        private void ProcessScrollViewport()
        {
            if (_pageContainers.Count == 0) return;

            // Detect which page is currently in the middle of the viewport
            double currentY = MainScrollViewer.VerticalOffset;
            double accumulatedHeight = 0;

            for (int i = 0; i < _pageContainers.Count; i++)
            {
                accumulatedHeight += _pageContainers[i].ActualHeight + 16;
                if (accumulatedHeight > currentY + (MainScrollViewer.ViewportHeight / 3))
                {
                    if (_currentPageIndex != (uint)i)
                    {
                        _currentPageIndex = (uint)i;
                        CurrentPageBox.Text = (_currentPageIndex + 1).ToString();
                    }
                    break;
                }
            }

            _ = RenderVisiblePagesAsync();
        }

        #region Navigation & Zoom Handlers

        private void PrevPageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPageIndex > 0)
            {
                ScrollToPage(_currentPageIndex - 1);
            }
        }

        private void NextPageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPageIndex + 1 < _totalPages)
            {
                ScrollToPage(_currentPageIndex + 1);
            }
        }

        private void CurrentPageBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                JumpToEnteredPage();
            }
        }

        private void CurrentPageBox_LostFocus(object sender, RoutedEventArgs e)
        {
            JumpToEnteredPage();
        }

        private void JumpToEnteredPage()
        {
            if (uint.TryParse(CurrentPageBox.Text.Trim(), out var p) && p >= 1 && p <= _totalPages)
            {
                ScrollToPage(p - 1);
            }
            else
            {
                CurrentPageBox.Text = (_currentPageIndex + 1).ToString();
            }
        }

        private void ZoomInButton_Click(object sender, RoutedEventArgs e)
        {
            _currentZoom = Math.Min(3.0, _currentZoom + 0.2);
            _ = ReRenderAllPagesAsync();
        }

        private void ZoomOutButton_Click(object sender, RoutedEventArgs e)
        {
            _currentZoom = Math.Max(0.4, _currentZoom - 0.2);
            _ = ReRenderAllPagesAsync();
        }

        private void ZoomComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ZoomComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                if (tag == "FitWidth")
                {
                    if (_pdfDocument != null && MainScrollViewer.ActualWidth > 100)
                    {
                        using var page = _pdfDocument.GetPage(0);
                        _currentZoom = Math.Max(0.5, (MainScrollViewer.ActualWidth - 60) / page.Size.Width);
                    }
                }
                else if (double.TryParse(tag, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var zoomVal))
                {
                    _currentZoom = zoomVal;
                }

                _ = ReRenderAllPagesAsync();
            }
        }

        private void RotateButton_Click(object sender, RoutedEventArgs e)
        {
            _rotationDegrees = (_rotationDegrees + 90) % 360;
            _ = ReRenderAllPagesAsync();
        }

        private void DarkModeToggle_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = DarkModeToggle.IsChecked == true;
            foreach (var container in _pageContainers)
            {
                if (container.Child is Image img)
                {
                    if (_isDarkMode)
                    {
                        ApplyDarkModeToImage(img);
                        container.Background = new SolidColorBrush(Microsoft.UI.Colors.Black);
                    }
                    else
                    {
                        img.Opacity = 1.0;
                        container.Background = new SolidColorBrush(Microsoft.UI.Colors.White);
                    }
                }
            }
        }

        private void ApplyDarkModeToImage(Image img)
        {
            // Dim slightly and ensure clean reading against dark theme
            img.Opacity = 0.88;
        }

        private void ToggleThumbnailsButton_Click(object sender, RoutedEventArgs e)
        {
            var isOpening = ThumbnailColumn.Width.Value == 0;
            ThumbnailColumn.Width = isOpening ? new GridLength(140) : new GridLength(0);

            if (isOpening && Thumbnails.Count == 0 && _pdfDocument != null)
            {
                _ = GenerateThumbnailsAsync();
            }
        }

        private void ThumbnailListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ThumbnailListView.SelectedItem is PdfThumbnailItem item)
            {
                ScrollToPage(item.PageIndex);
            }
        }

        #endregion

        #region Search Functionality (Using PdfPig)

        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            SearchPanel.Visibility = SearchPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (SearchPanel.Visibility == Visibility.Visible)
            {
                SearchTextBox.Focus(FocusState.Programmatic);
            }
        }

        private void CloseSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchPanel.Visibility = Visibility.Collapsed;
            _searchResultsPageNumbers.Clear();
            SearchResultCountText.Text = "";
        }

        private void SearchTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                ExecuteSearch();
            }
        }

        private void ExecuteSearch_Click(object sender, RoutedEventArgs e)
        {
            ExecuteSearch();
        }

        private void ExecuteSearch()
        {
            var query = SearchTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath))
            {
                return;
            }

            _searchResultsPageNumbers.Clear();
            _currentSearchResultIndex = -1;
            SearchResultCountText.Text = "Searching...";

            _searchCts?.Cancel();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            Task.Run(() =>
            {
                var matches = new List<int>();
                try
                {
                    using var doc = UglyToad.PdfPig.PdfDocument.Open(_filePath);
                    for (int i = 1; i <= doc.NumberOfPages; i++)
                    {
                        if (token.IsCancellationRequested) return;
                        var text = doc.GetPage(i).Text;
                        if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add(i); // 1-based
                        }
                    }
                }
                catch { }

                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested) return;
                    _searchResultsPageNumbers.AddRange(matches);
                    if (_searchResultsPageNumbers.Count > 0)
                    {
                        _currentSearchResultIndex = 0;
                        SearchResultCountText.Text = $"Match 1 of {_searchResultsPageNumbers.Count} pages";
                        ScrollToPage((uint)(_searchResultsPageNumbers[0] - 1));
                    }
                    else
                    {
                        SearchResultCountText.Text = "No matches found";
                    }
                });
            }, token);
        }

        private void NextSearchResult_Click(object sender, RoutedEventArgs e)
        {
            if (_searchResultsPageNumbers.Count == 0) return;
            _currentSearchResultIndex = (_currentSearchResultIndex + 1) % _searchResultsPageNumbers.Count;
            SearchResultCountText.Text = $"Match {_currentSearchResultIndex + 1} of {_searchResultsPageNumbers.Count} pages";
            ScrollToPage((uint)(_searchResultsPageNumbers[_currentSearchResultIndex] - 1));
        }

        private void PrevSearchResult_Click(object sender, RoutedEventArgs e)
        {
            if (_searchResultsPageNumbers.Count == 0) return;
            _currentSearchResultIndex = (_currentSearchResultIndex - 1 + _searchResultsPageNumbers.Count) % _searchResultsPageNumbers.Count;
            SearchResultCountText.Text = $"Match {_currentSearchResultIndex + 1} of {_searchResultsPageNumbers.Count} pages";
            ScrollToPage((uint)(_searchResultsPageNumbers[_currentSearchResultIndex] - 1));
        }

        #endregion

        #region Actions (BibTeX, Mini-Chat, External)

        private async void ReadAloudDoc_Click(object sender, RoutedEventArgs e)
        {
            var tts = (Application.Current as App)?.Host.Services.GetService(typeof(Services.ITextToSpeechService)) as Services.ITextToSpeechService;
            if (tts == null) return;

            if (tts.IsPlaying)
            {
                tts.Stop();
                return;
            }

            var textToRead = !string.IsNullOrWhiteSpace(_paper?.Abstract) 
                ? _paper.Abstract 
                : await ExtractDocumentTextAsync();

            if (!string.IsNullOrWhiteSpace(textToRead))
            {
                await tts.SpeakTextAsync(textToRead);
            }
        }

        private async void EnrichDoc_Click(object sender, RoutedEventArgs e)
        {
            var enrichment = (Application.Current as App)?.Host.Services.GetService(typeof(Services.IScholarlyEnrichmentService)) as Services.IScholarlyEnrichmentService;
            if (enrichment == null) return;

            EnrichDocButton.IsEnabled = false;

            try
            {
                var queryTitle = _paper?.Title ?? Path.GetFileNameWithoutExtension(_filePath) ?? "Document";
                var meta = await enrichment.LookupByTitleAsync(queryTitle);
                if (meta != null)
                {
                    if (_paper != null)
                    {
                        if (!string.IsNullOrWhiteSpace(meta.Abstract)) _paper.Abstract = meta.Abstract;
                        if (!string.IsNullOrWhiteSpace(meta.Doi)) _paper.Doi = meta.Doi;
                        if (!string.IsNullOrWhiteSpace(meta.BibTex)) _paper.BibTex = meta.BibTex;
                        if (meta.Year > 0) _paper.Year = meta.Year.ToString();
                        BibTexButton.Visibility = Visibility.Visible;
                    }
                    var dialog = new ContentDialog
                    {
                        Title = "Paper Metadata Auto-Enriched",
                        Content = $"Successfully resolved metadata from {meta.SourceApi}!\n\n" +
                                  $"• Title: {meta.Title}\n" +
                                  $"• Authors: {string.Join(", ", meta.Authors.Take(3))}\n" +
                                  $"• Venue/Year: {meta.Venue} ({meta.Year})\n" +
                                  (!string.IsNullOrWhiteSpace(meta.Doi) ? $"• DOI: {meta.Doi}\n" : "") +
                                  $"• Citations: {meta.CitationCount}",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await dialog.ShowAsync();
                }
                else
                {
                    var dialog = new ContentDialog
                    {
                        Title = "Scholarly Lookup",
                        Content = "Could not find matching metadata for this document in CrossRef, Semantic Scholar, or arXiv.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await dialog.ShowAsync();
                }
            }
            catch (Exception ex)
            {
                ShowError("Enrichment Error", ex.Message);
            }
            finally
            {
                EnrichDocButton.IsEnabled = true;
            }
        }

        private string GetSourceIdentifier()
        {
            if (_paper != null && !string.IsNullOrWhiteSpace(_paper.ItemId))
            {
                return _paper.ItemId;
            }
            if (!string.IsNullOrWhiteSpace(_filePath))
            {
                return Path.GetFileName(_filePath);
            }
            return "unknown_source";
        }

        private async Task LoadMiniChatAsync()
        {
            MiniChatMessages.Clear();
            var sourceId = GetSourceIdentifier();
            var miniChatService = (Application.Current as App)?.Host.Services.GetService(typeof(Services.ISourceMiniChatService)) as Services.ISourceMiniChatService;
            if (miniChatService != null)
            {
                var stored = await miniChatService.GetMessagesForSourceAsync(sourceId);
                foreach (var msg in stored)
                {
                    MiniChatMessages.Add(msg);
                }
            }

            if (MiniChatMessages.Count == 0)
            {
                var docTitle = _paper?.Title ?? Path.GetFileName(_filePath) ?? "this document";
                MiniChatMessages.Add(new ChatMessageModel
                {
                    Role = "Assistant",
                    Content = $"**Source Assistant Ready**\n\nI am grounded in **{docTitle}**. Use the quick action buttons above or type any question below to inspect this document's methodology, results, or equations.",
                    Timestamp = DateTime.Now
                });
            }
        }

        private void AskPaperToggle_Click(object sender, RoutedEventArgs e)
        {
            if (AskPaperToggle.IsChecked == true)
            {
                MiniChatColumn.Width = new GridLength(380);
                MiniChatQueryBox.Focus(FocusState.Programmatic);
                if (_paper != null) ChatRequested?.Invoke(this, _paper);
            }
            else
            {
                MiniChatColumn.Width = new GridLength(0);
            }
        }

        private void CloseMiniChat_Click(object sender, RoutedEventArgs e)
        {
            AskPaperToggle.IsChecked = false;
            MiniChatColumn.Width = new GridLength(0);
        }

        private async void ClearMiniChat_Click(object sender, RoutedEventArgs e)
        {
            MiniChatMessages.Clear();
            var sourceId = GetSourceIdentifier();
            var miniChatService = (Application.Current as App)?.Host.Services.GetService(typeof(Services.ISourceMiniChatService)) as Services.ISourceMiniChatService;
            if (miniChatService != null)
            {
                await miniChatService.ClearMessagesAsync(sourceId);
            }

            var docTitle = _paper?.Title ?? Path.GetFileName(_filePath) ?? "this document";
            MiniChatMessages.Add(new ChatMessageModel
            {
                Role = "Assistant",
                Content = $"Chat history cleared for **{docTitle}**.",
                Timestamp = DateTime.Now
            });
        }

        private async void QuickChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string prompt)
            {
                MiniChatQueryBox.Text = prompt;
                await SendMiniChatMessageAsync();
            }
        }

        private async void MiniChatSendButton_Click(object sender, RoutedEventArgs e)
        {
            await SendMiniChatMessageAsync();
        }

        private async void MiniChatQueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                e.Handled = true;
                await SendMiniChatMessageAsync();
            }
        }

        private async Task SendMiniChatMessageAsync()
        {
            var query = MiniChatQueryBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(query)) return;

            MiniChatQueryBox.Text = string.Empty;
            MiniChatThinkingIndicator.Visibility = Visibility.Visible;

            var userMsg = new ChatMessageModel
            {
                Role = "You",
                Content = query,
                Timestamp = DateTime.Now
            };
            MiniChatMessages.Add(userMsg);

            var sourceId = GetSourceIdentifier();
            var miniChatService = (Application.Current as App)?.Host.Services.GetService(typeof(Services.ISourceMiniChatService)) as Services.ISourceMiniChatService;
            if (miniChatService != null)
            {
                await miniChatService.AddMessageAsync(sourceId, userMsg);
            }

            MiniChatListView.ScrollIntoView(userMsg);

            try
            {
                var docContent = await ExtractDocumentTextAsync();
                var docTitle = _paper?.Title ?? Path.GetFileName(_filePath) ?? "Document";

                var systemPrompt = $"You are a specialized scientific AI assistant embedded directly inside the document viewer for '{docTitle}'.\n" +
                                   $"Provide precise, evidence-grounded answers based strictly on the text provided below. If citing formulas or key numbers, be exact.\n\n" +
                                   $"--- DOCUMENT EXCERPT ---\n{docContent}\n--- END DOCUMENT EXCERPT ---";

                string answer = "";
                var app = Application.Current as App;
                if (app?.Host.Services.GetService(typeof(Services.AiProviderManager)) is Services.AiProviderManager aiManager)
                {
                    answer = await aiManager.GenerateTextAsync(query, systemPrompt);
                }
                else
                {
                    answer = "AI Provider Service is currently unavailable.";
                }

                answer = Services.AiProviderManager.CleanAiResponse(answer);

                var assistantMsg = new ChatMessageModel
                {
                    Role = "Assistant",
                    Content = answer,
                    Timestamp = DateTime.Now
                };

                MiniChatMessages.Add(assistantMsg);
                if (miniChatService != null)
                {
                    await miniChatService.AddMessageAsync(sourceId, assistantMsg);
                }

                MiniChatListView.ScrollIntoView(assistantMsg);
            }
            catch (Exception ex)
            {
                var errorMsg = new ChatMessageModel
                {
                    Role = "Assistant",
                    Content = $"**Error processing query**: {ex.Message}",
                    Timestamp = DateTime.Now
                };
                MiniChatMessages.Add(errorMsg);
            }
            finally
            {
                MiniChatThinkingIndicator.Visibility = Visibility.Collapsed;
            }
        }

        private async Task<string> ExtractDocumentTextAsync()
        {
            if (string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath))
            {
                return _paper?.Abstract ?? "No document text available.";
            }

            return await Task.Run(() =>
            {
                try
                {
                    var sb = new System.Text.StringBuilder();
                    if (!string.IsNullOrWhiteSpace(_paper?.Abstract))
                    {
                        sb.AppendLine($"[ABSTRACT]: {_paper.Abstract}\n");
                    }

                    using var doc = UglyToad.PdfPig.PdfDocument.Open(_filePath);
                    int pageCount = 0;
                    foreach (var page in doc.GetPages())
                    {
                        if (pageCount++ >= 15) break; // First 15 pages is ideal for focused LLM context
                        var text = page.Text;
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            sb.AppendLine($"--- Page {page.Number} ---");
                            sb.AppendLine(text);
                            if (sb.Length > 35000) break;
                        }
                    }

                    return sb.Length > 0 ? sb.ToString() : (_paper?.Abstract ?? "No readable text in PDF.");
                }
                catch
                {
                    return _paper?.Abstract ?? "Could not extract text from PDF.";
                }
            });
        }

        private void BibTexButton_Click(object sender, RoutedEventArgs e)
        {
            if (_paper != null && !string.IsNullOrWhiteSpace(_paper.BibTex))
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(_paper.BibTex);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                BibTexButton.Content = "Copied!";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { BibTexButton.Content = "BibTeX"; timer.Stop(); };
                timer.Start();
            }
        }

        private void OpenExternalButton_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_filePath) && File.Exists(_filePath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    ShowError("External App Error", $"Could not open external viewer: {ex.Message}");
                }
            }
        }

        private void ShowError(string title, string message)
        {
            ErrorInfoBar.Title = title;
            ErrorInfoBar.Message = message;
            ErrorInfoBar.Severity = InfoBarSeverity.Error;
            ErrorInfoBar.IsOpen = true;
        }

        #endregion
    }

    public class PdfThumbnailItem
    {
        public uint PageIndex { get; set; }
        public uint PageNumber { get; set; }
        public string PageLabel { get; set; } = string.Empty;
        public ImageSource? ThumbnailImage { get; set; }
    }
}
