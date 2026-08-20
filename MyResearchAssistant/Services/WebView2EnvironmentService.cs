using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace MyResearchAssistant.Services
{
    public static class WebView2EnvironmentService
    {
        private static CoreWebView2Environment? _environment;
        private static readonly object _lockObj = new();
        private static Task<CoreWebView2Environment>? _initTask;

        public static async Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            if (_environment != null) return _environment;

            lock (_lockObj)
            {
                if (_initTask == null)
                {
                    _initTask = Task.Run(async () =>
                    {
                        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        var webViewFolder = Path.Combine(localAppData, "MyResearchAssistant", "WebView2Data");
                        Directory.CreateDirectory(webViewFolder);
                        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", webViewFolder);

                        var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, webViewFolder, null);
                        _environment = env;
                        return env;
                    });
                }
            }

            return await _initTask;
        }

        public static async Task InitializeWebViewAsync(WebView2 webView)
        {
            try
            {
                var env = await GetEnvironmentAsync();
                await webView.EnsureCoreWebView2Async(env);
            }
            catch
            {
                // Fallback to default ensure if custom environment throws
                await webView.EnsureCoreWebView2Async();
            }

            if (webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.Settings.IsWebMessageEnabled = true;
                webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                webView.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = true;
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            }
        }

        public static async Task SafeInitializeAndNavigateAsync(WebView2 webView, string targetUri, ProgressRing? progressRing = null, InfoBar? errorInfoBar = null)
        {
            try
            {
                // If the webview is not loaded into the visual tree yet, wait for Loaded event
                if (!webView.IsLoaded)
                {
                    var tcs = new TaskCompletionSource<bool>();
                    RoutedEventHandler onLoaded = null!;
                    onLoaded = (s, e) =>
                    {
                        webView.Loaded -= onLoaded;
                        tcs.TrySetResult(true);
                    };
                    webView.Loaded += onLoaded;

                    // Fallback timeout in case Loaded already completed
                    var timeoutTask = Task.Delay(800);
                    await Task.WhenAny(tcs.Task, timeoutTask);
                }

                await InitializeWebViewAsync(webView);

                if (webView.CoreWebView2 != null)
                {
                    string uriToNavigate = targetUri;

                    // Check if target is a local file (e.g. PDF)
                    string? localFilePath = null;
                    if (File.Exists(targetUri))
                    {
                        localFilePath = Path.GetFullPath(targetUri);
                    }
                    else if (targetUri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var uri = new Uri(targetUri);
                            if (File.Exists(uri.LocalPath))
                            {
                                localFilePath = uri.LocalPath;
                            }
                        }
                        catch { }
                    }

                    // For local files, map directory to a virtual host domain so WebView2 loads PDF securely via Chromium PDF viewer
                    if (!string.IsNullOrEmpty(localFilePath) && File.Exists(localFilePath))
                    {
                        var folder = Path.GetDirectoryName(localFilePath);
                        var fileName = Path.GetFileName(localFilePath);

                        if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(fileName))
                        {
                            try
                            {
                                webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                                    "app.localpdf",
                                    folder,
                                    CoreWebView2HostResourceAccessKind.Allow);

                                uriToNavigate = $"https://app.localpdf/{Uri.EscapeDataString(fileName)}";
                            }
                            catch
                            {
                                uriToNavigate = new Uri(localFilePath).AbsoluteUri;
                            }
                        }
                    }

                    webView.CoreWebView2.Navigate(uriToNavigate);
                    
                    // Fallback timeout to hide progress ring if page hangs indefinitely
                    if (progressRing != null)
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(20000); // 20 second timeout
                            webView.DispatcherQueue.TryEnqueue(() =>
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
                else
                {
                    throw new InvalidOperationException("CoreWebView2 runtime could not be initialized on this system.");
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
                    errorInfoBar.Message = $"Could not render document in WebView2: {ex.Message}";
                }
            }
        }
    }
}
