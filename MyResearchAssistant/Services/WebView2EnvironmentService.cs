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
        /// The caller should already have added the tab/container to the UI before calling this.
        /// </summary>
        public static async Task SafeInitializeAndNavigateAsync(
            WebView2 webView,
            string targetUri,
            ProgressRing? progressRing = null,
            InfoBar? errorInfoBar = null)
        {
            try
            {
                // Wait for the WebView2 to be attached to the visual tree.
                // Without this it cannot be initialized and CoreWebView2 stays null.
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

                    // Give the layout system up to 3 seconds to attach the element.
                    // (Previously 800 ms — too short for heavy tab layouts.)
                    var timeoutTask = Task.Delay(3000);
                    var completed = await Task.WhenAny(tcs.Task, timeoutTask);

                    if (completed == timeoutTask && !webView.IsLoaded)
                    {
                        // Detach handler so it doesn't fire later
                        webView.Loaded -= onLoaded;
                        throw new InvalidOperationException(
                            "WebView2 did not attach to the visual tree in time. " +
                            "Make sure the tab is selected before calling this method.");
                    }
                }

                await InitializeWebViewAsync(webView);

                if (webView.CoreWebView2 == null)
                {
                    throw new InvalidOperationException(
                        "CoreWebView2 could not be initialized. " +
                        "Please verify that the Microsoft Edge WebView2 Runtime is installed.");
                }

                string uriToNavigate = ResolveUri(webView, targetUri);
                webView.CoreWebView2.Navigate(uriToNavigate);

                // Safety timeout: hide progress ring after 30 s even if no NavigationCompleted fires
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
                if (progressRing != null)
                {
                    progressRing.IsActive = false;
                    progressRing.Visibility = Visibility.Collapsed;
                }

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
        /// For local PDFs, maps a virtual host so Chromium's PDF viewer works correctly.
        /// </summary>
        private static string ResolveUri(WebView2 webView, string targetUri)
        {
            // Detect local file paths
            string? localFilePath = null;

            if (targetUri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var uri = new Uri(targetUri);
                    if (File.Exists(uri.LocalPath))
                        localFilePath = Path.GetFullPath(uri.LocalPath);
                }
                catch { }
            }
            else if (File.Exists(targetUri))
            {
                localFilePath = Path.GetFullPath(targetUri);
            }

            if (!string.IsNullOrEmpty(localFilePath))
            {
                var folder = Path.GetDirectoryName(localFilePath);
                var fileName = Path.GetFileName(localFilePath);

                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(fileName))
                {
                    try
                    {
                        webView.CoreWebView2!.SetVirtualHostNameToFolderMapping(
                            "app.localpdf",
                            folder,
                            CoreWebView2HostResourceAccessKind.Allow);

                        return $"https://app.localpdf/{Uri.EscapeDataString(fileName)}";
                    }
                    catch
                    {
                        return new Uri(localFilePath).AbsoluteUri;
                    }
                }
            }

            return targetUri;
        }
    }
}
