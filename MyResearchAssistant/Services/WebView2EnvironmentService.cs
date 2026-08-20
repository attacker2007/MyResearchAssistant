using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace MyResearchAssistant.Services
{
    public static class WebView2EnvironmentService
    {
        private static CoreWebView2Environment? _environment;
        private static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Returns a shared CoreWebView2Environment, creating it on first call.
        /// MUST be called from the UI thread.
        /// </summary>
        public static async Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            if (_environment != null) return _environment;

            await _semaphore.WaitAsync();
            try
            {
                if (_environment != null) return _environment;

                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var webViewFolder = Path.Combine(localAppData, "MyResearchAssistant", "WebView2Data");
                Directory.CreateDirectory(webViewFolder);

                // Must stay on the UI thread — CreateWithOptionsAsync is COM-based
                _environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, webViewFolder, null);
                return _environment;
            }
            finally
            {
                _semaphore.Release();
            }
        }

        /// <summary>
        /// Ensures a WebView2 control is initialized with our shared environment.
        /// Must be called from the UI thread after the control is in the visual tree.
        /// </summary>
        public static async Task InitializeWebViewAsync(WebView2 webView)
        {
            try
            {
                var env = await GetEnvironmentAsync();
                await webView.EnsureCoreWebView2Async(env);
            }
            catch
            {
                try
                {
                    // Fallback: initialize with default environment
                    await webView.EnsureCoreWebView2Async();
                }
                catch { /* WebView2 runtime may not be installed */ }
            }

            if (webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.Settings.IsWebMessageEnabled = true;
                webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                webView.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = true;
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            }
        }

        /// <summary>
        /// Waits for a WebView2 to be loaded in the visual tree, then initializes and navigates it.
        /// The caller should already have selected the tab/container before calling this.
        /// Automatically re-navigates when the WebView2 re-enters the visual tree (tab re-selection).
        /// </summary>
        public static async Task SafeInitializeAndNavigateAsync(
            WebView2 webView,
            string targetUri,
            ProgressRing? progressRing = null,
            InfoBar? errorInfoBar = null)
        {
            try
            {
                // Wait for the WebView2 to be in the visual tree.
                if (!webView.IsLoaded)
                {
                    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    RoutedEventHandler? onLoaded = null;
                    onLoaded = (s, e) =>
                    {
                        webView.Loaded -= onLoaded;
                        tcs.TrySetResult(true);
                    };
                    webView.Loaded += onLoaded;

                    // Wait up to 5 seconds; proceed anyway if IsLoaded is true even without the event
                    await Task.WhenAny(tcs.Task, Task.Delay(5000));
                    webView.Loaded -= onLoaded; // harmless no-op if already removed
                }

                // Even after timeout, try if the element is now loaded
                if (!webView.IsLoaded)
                {
                    throw new InvalidOperationException(
                        "WebView2 did not attach to the visual tree. " +
                        "Ensure the tab containing the viewer is selected before navigating.");
                }

                await InitializeWebViewAsync(webView);

                if (webView.CoreWebView2 == null)
                {
                    throw new InvalidOperationException(
                        "WebView2 Runtime is not available. " +
                        "Please install the Microsoft Edge WebView2 Runtime from microsoft.com/edge.");
                }

                // --- Resolve the URI to navigate to ---
                string resolvedUri = ResolveUri(targetUri);

                // --- Hook: re-navigate when tab re-enters visual tree after being deselected ---
                // In WinUI3 TabView, switching tabs fires Unloaded (hides HWND) then Loaded
                // (shows HWND) but does NOT re-navigate, leaving the viewer blank.
                bool isFirstLoad = true;
                webView.Loaded += async (s, e) =>
                {
                    if (isFirstLoad) { isFirstLoad = false; return; } // skip the initial load we just handled
                    try
                    {
                        if (webView.CoreWebView2 != null)
                        {
                            // Re-initialize in case HWND was re-created
                            await webView.EnsureCoreWebView2Async();
                            webView.CoreWebView2.Navigate(resolvedUri);
                        }
                    }
                    catch { }
                };

                // --- Hook: handle renderer process crashes ---
                webView.CoreWebView2.ProcessFailed += (s, args) =>
                {
                    webView.DispatcherQueue?.TryEnqueue(() =>
                    {
                        if (progressRing != null) { progressRing.IsActive = false; progressRing.Visibility = Visibility.Collapsed; }
                        if (errorInfoBar != null)
                        {
                            errorInfoBar.IsOpen = true;
                            errorInfoBar.Severity = InfoBarSeverity.Error;
                            errorInfoBar.Title = "Viewer Process Crashed";
                            errorInfoBar.Message = $"The document viewer process crashed ({args.ProcessFailedKind}). Close and reopen the tab to try again.";
                        }
                    });
                };

                // --- Navigate ---
                webView.CoreWebView2.Navigate(resolvedUri);

                // Safety timeout: hide progress ring after 30 s if NavigationCompleted never fires
                if (progressRing != null)
                {
                    _ = Task.Delay(30_000).ContinueWith(_ =>
                    {
                        webView.DispatcherQueue?.TryEnqueue(() =>
                        {
                            if (progressRing.IsActive)
                            {
                                progressRing.IsActive = false;
                                progressRing.Visibility = Visibility.Collapsed;
                            }
                        });
                    });
                }
            }
            catch (Exception ex)
            {
                if (progressRing != null) { progressRing.IsActive = false; progressRing.Visibility = Visibility.Collapsed; }
                if (errorInfoBar != null)
                {
                    errorInfoBar.IsOpen = true;
                    errorInfoBar.Severity = InfoBarSeverity.Error;
                    errorInfoBar.Title = "Document Viewer Error";
                    errorInfoBar.Message = $"Could not render document: {ex.Message}";
                }
            }
        }

        /// <summary>
        /// Resolves a file path or URL to the URI that should be navigated to.
        /// For local files (PDFs), returns a proper file:// URI.
        /// WebView2 (Chromium) renders PDFs from file:// URIs natively.
        /// </summary>
        private static string ResolveUri(string targetUri)
        {
            // Already a file:// URI — ensure the file exists and return as-is
            if (targetUri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var uri = new Uri(targetUri);
                    if (File.Exists(uri.LocalPath))
                        return new Uri(Path.GetFullPath(uri.LocalPath)).AbsoluteUri;
                }
                catch { }
                return targetUri;
            }

            // Local file path (absolute or relative)
            if (File.Exists(targetUri))
            {
                return new Uri(Path.GetFullPath(targetUri)).AbsoluteUri;
            }

            // HTTP/HTTPS or other scheme — return as-is
            return targetUri;
        }
    }
}
