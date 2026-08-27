using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using MyResearchAssistant.Services;

namespace MyResearchAssistant.Views.Controls
{
    public sealed partial class InAppWebBrowser : UserControl
    {
        private string _currentUrl = string.Empty;
        private bool _isWebViewInitialized = false;

        public InAppWebBrowser()
        {
            this.InitializeComponent();
            this.Loaded += InAppWebBrowser_Loaded;
        }

        private async void InAppWebBrowser_Loaded(object sender, RoutedEventArgs e)
        {
            if (BrowserContainerGrid.ActualWidth > 0 && BrowserContainerGrid.ActualHeight > 0)
            {
                InternalWebView.Width = BrowserContainerGrid.ActualWidth;
                InternalWebView.Height = BrowserContainerGrid.ActualHeight;
            }

            if (!_isWebViewInitialized)
            {
                await EnsureBrowserReadyAsync();
            }
        }

        private void BrowserContainerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
            {
                InternalWebView.Width = e.NewSize.Width;
                InternalWebView.Height = e.NewSize.Height;
            }
        }

        public async Task NavigateToUrlAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;

            var cleanUrl = url.Trim();
            if (!cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                !cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                cleanUrl = "https://" + cleanUrl;
            }

            _currentUrl = cleanUrl;
            UrlTextBox.Text = cleanUrl;

            await EnsureBrowserReadyAsync();

            try
            {
                if (InternalWebView.CoreWebView2 != null)
                {
                    InternalWebView.CoreWebView2.Navigate(cleanUrl);
                }
                else
                {
                    InternalWebView.Source = new Uri(cleanUrl);
                }
            }
            catch (Exception ex)
            {
                ShowError("Navigation Error", $"Could not navigate to {cleanUrl}: {ex.Message}");
            }
        }

        private async Task EnsureBrowserReadyAsync()
        {
            if (_isWebViewInitialized) return;

            try
            {
                LoadingRing.Visibility = Visibility.Visible;
                LoadingRing.IsActive = true;

                await WebView2EnvironmentService.InitializeWebViewAsync(InternalWebView);
                _isWebViewInitialized = true;

                if (InternalWebView.CoreWebView2 != null)
                {
                    InternalWebView.CoreWebView2.Settings.IsWebMessageEnabled = true;
                    InternalWebView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                    InternalWebView.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = true;
                }
            }
            catch (Exception ex)
            {
                ShowError("WebView2 Initialization", $"WebView2 runtime notice: {ex.Message}. You can still use 'Reader Mode' or 'Open in Browser'.");
            }
            finally
            {
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
            }
        }

        #region Navigation Bar Handlers

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (InternalWebView.CanGoBack)
            {
                InternalWebView.GoBack();
            }
        }

        private void ForwardButton_Click(object sender, RoutedEventArgs e)
        {
            if (InternalWebView.CanGoForward)
            {
                InternalWebView.GoForward();
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                InternalWebView.Reload();
            }
            catch
            {
                _ = NavigateToUrlAsync(UrlTextBox.Text);
            }
        }

        private void UrlTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _ = NavigateToUrlAsync(UrlTextBox.Text);
            }
        }

        private void CopyLinkButton_Click(object sender, RoutedEventArgs e)
        {
            var target = !string.IsNullOrWhiteSpace(UrlTextBox.Text) ? UrlTextBox.Text : _currentUrl;
            if (!string.IsNullOrWhiteSpace(target))
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(target);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                StatusText.Text = "Link copied to clipboard";
            }
        }

        private void OpenInBrowserButton_Click(object sender, RoutedEventArgs e)
        {
            var target = !string.IsNullOrWhiteSpace(UrlTextBox.Text) ? UrlTextBox.Text : _currentUrl;
            if (!string.IsNullOrWhiteSpace(target))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    ShowError("Browser Launch Error", $"Could not launch external browser: {ex.Message}");
                }
            }
        }

        #endregion

        #region Reader Mode (Distraction-Free Article Viewer)

        private async void ReaderModeToggle_Click(object sender, RoutedEventArgs e)
        {
            if (ReaderModeToggle.IsChecked == true)
            {
                // Switch to Reader Mode
                InternalWebView.Visibility = Visibility.Collapsed;
                ReaderScrollViewer.Visibility = Visibility.Visible;
                await LoadReaderContentAsync();
            }
            else
            {
                // Switch back to Full Web View
                ReaderScrollViewer.Visibility = Visibility.Collapsed;
                InternalWebView.Visibility = Visibility.Visible;
            }
        }

        private async Task LoadReaderContentAsync()
        {
            var targetUrl = !string.IsNullOrWhiteSpace(UrlTextBox.Text) ? UrlTextBox.Text : _currentUrl;
            if (string.IsNullOrWhiteSpace(targetUrl)) return;

            LoadingRing.Visibility = Visibility.Visible;
            LoadingRing.IsActive = true;
            ReaderBodyRichText.Blocks.Clear();
            ReaderTitleText.Text = "Extracting article...";
            ReaderMetaText.Text = targetUrl;

            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                var html = await client.GetStringAsync(targetUrl);

                // Extract Title
                var titleMatch = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                var title = titleMatch.Success ? System.Net.WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim()) : "Article View";
                ReaderTitleText.Text = title;

                // Extract readable body text
                var cleanText = StripHtmlAndExtractContent(html);

                // Render into RichTextBlock paragraphs
                var paragraph = new Paragraph();
                var lines = cleanText.Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);

                foreach (var line in lines)
                {
                    var trimmed = line.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed))
                    {
                        var p = new Paragraph { Margin = new Thickness(0, 0, 0, 12) };
                        p.Inlines.Add(new Run { Text = trimmed });
                        ReaderBodyRichText.Blocks.Add(p);
                    }
                }

                StatusText.Text = "Reader Mode Active";
            }
            catch (Exception ex)
            {
                ReaderTitleText.Text = "Could not load Reader Mode";
                var p = new Paragraph();
                p.Inlines.Add(new Run { Text = $"Unable to parse article: {ex.Message}. Please use the standard browser view or open in an external browser." });
                ReaderBodyRichText.Blocks.Add(p);
            }
            finally
            {
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
            }
        }

        private static string StripHtmlAndExtractContent(string html)
        {
            // Remove script and style blocks
            var cleaned = Regex.Replace(html, @"<(script|style)[^>]*?>.*?</\1>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            
            // Remove comments
            cleaned = Regex.Replace(cleaned, @"<!--.*?-->", "", RegexOptions.Singleline);

            // Replace common block tags with double newlines
            cleaned = Regex.Replace(cleaned, @"<(p|h[1-6]|div|li|article|section)[^>]*>", "\n\n", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);

            // Remove all other HTML tags
            cleaned = Regex.Replace(cleaned, @"<[^>]+>", " ");

            // Decode HTML entities
            cleaned = System.Net.WebUtility.HtmlDecode(cleaned);

            // Normalize whitespace
            cleaned = Regex.Replace(cleaned, @"[ \t]+", " ");
            cleaned = Regex.Replace(cleaned, @"\n{3,}", "\n\n");

            return cleaned.Trim();
        }

        #endregion

        #region WebView2 Events

        private void InternalWebView_NavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
        {
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
            ErrorInfoBar.IsOpen = false;
            StatusText.Text = "Loading...";
            if (args.Uri != null)
            {
                UrlTextBox.Text = args.Uri;
                _currentUrl = args.Uri;
                SecurityBadgeText.Text = args.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "HTTPS" : "HTTP (Not Secure)";
            }
        }

        private void InternalWebView_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;

            if (args.IsSuccess)
            {
                StatusText.Text = "Page Loaded";
                if (sender.Source != null)
                {
                    UrlTextBox.Text = sender.Source.ToString();
                    _currentUrl = sender.Source.ToString();
                }
            }
            else
            {
                StatusText.Text = "Failed to load";
                ShowError("Page Load Failed", $"Could not load webpage ({args.WebErrorStatus}). Try 'Reader Mode' or click 'Browser' to open in your default browser.");
            }
        }

        private void ShowError(string title, string message)
        {
            ErrorInfoBar.Title = title;
            ErrorInfoBar.Message = message;
            ErrorInfoBar.Severity = InfoBarSeverity.Warning;
            ErrorInfoBar.IsOpen = true;
        }

        #endregion
    }
}
