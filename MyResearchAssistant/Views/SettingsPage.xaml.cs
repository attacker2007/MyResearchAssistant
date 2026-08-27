using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;

namespace MyResearchAssistant.Views
{
    public sealed partial class SettingsPage : Page
    {
        private readonly AiProviderManager _providerManager;
        private readonly IZoteroApiService _zoteroApiService;
        private readonly HttpClient _httpClient = new();
        private bool _isInitializing = true;

        public SettingsPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

            var services = (Application.Current as App)!.Host.Services;
            _providerManager = services.GetRequiredService<AiProviderManager>();
            _zoteroApiService = services.GetRequiredService<IZoteroApiService>();

            LoadCurrentSettings();
            _isInitializing = false;
        }

        private void LoadCurrentSettings()
        {
            // Local AI
            LocalBaseUrlBox.Text = _providerManager.OllamaLlm.BaseUrl;
            LocalLightPrimaryBox.Text = _providerManager.LocalLightPrimary;
            LocalLightFallbackBox.Text = _providerManager.LocalLightFallback;
            LocalDeepPrimaryBox.Text = _providerManager.LocalDeepPrimary;
            LocalDeepFallbackBox.Text = _providerManager.LocalDeepFallback;
            LocalEmbeddingBox.Text = _providerManager.OllamaEmbedding.ModelName;

            // Primary Cloud AI
            OnlineBaseUrlBox.Text = _providerManager.OnlineLlm.BaseUrl;
            OnlineApiKeyBox.Password = _providerManager.OnlineLlm.ApiKey;
            CloudLightPrimaryBox.Text = _providerManager.CloudLightPrimary;
            CloudLightFallbackBox.Text = _providerManager.CloudLightFallback;
            CloudDeepPrimaryBox.Text = _providerManager.CloudDeepPrimary;
            CloudDeepFallbackBox.Text = _providerManager.CloudDeepFallback;

            // Backup Cloud AI
            BackupOnlineBaseUrlBox.Text = _providerManager.BackupOnlineBaseUrl;
            BackupOnlineApiKeyBox.Password = _providerManager.BackupOnlineApiKey;
            BackupCloudLightPrimaryBox.Text = _providerManager.BackupCloudLightPrimary;
            BackupCloudLightFallbackBox.Text = _providerManager.BackupCloudLightFallback;
            BackupCloudDeepPrimaryBox.Text = _providerManager.BackupCloudDeepPrimary;
            BackupCloudDeepFallbackBox.Text = _providerManager.BackupCloudDeepFallback;

            // Execution Mode
            ExecutionModeComboBox.SelectedIndex = _providerManager.ActiveProvider == ActiveAiProvider.LocalFirst ? 1 : 0;
            UpdateExecutionModeVisuals();

            // Zotero API settings
            var zCfg = _zoteroApiService.Config;
            ZoteroUserIdBox.Text = zCfg.UserId;
            ZoteroApiKeyBox.Password = zCfg.ApiKey;
            ZoteroLibraryTypeComboBox.SelectedIndex = zCfg.LibraryType.Equals("group", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            ZoteroSyncSourceComboBox.SelectedIndex = zCfg.SyncSource switch
            {
                "WebOnly" => 1,
                "LocalApiOnly" => 2,
                "DbOnly" => 3,
                _ => 0
            };

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var zoteroPath = !string.IsNullOrWhiteSpace(zCfg.DbPath) ? zCfg.DbPath : Path.Combine(userProfile, "Zotero", "zotero.sqlite");
            ZoteroPathBox.Text = zoteroPath;

            // About & Diagnostics
            AboutVersionText.Text = AppVersionService.FullTitle;
            AboutRuntimeText.Text = $"{AppVersionService.DotNetVersion} • Windows App SDK 2.3.1";
            AboutArchText.Text = $"{AppVersionService.Architecture} ({AppVersionService.OsDescription})";
            AboutStorageText.Text = AppVersionService.AppDataDirectory;
        }

        private void ExecutionModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            UpdateExecutionModeVisuals();
        }

        private void UpdateExecutionModeVisuals()
        {
            var isLocalFirst = ExecutionModeComboBox.SelectedIndex == 1;
            if (isLocalFirst)
            {
                LocalModeBadgeText.Text = "PRIMARY ENGINE";
                CloudModeBadgeText.Text = "OPTIONAL BACKUP";
                ModeExplanationText.Text = "When Local-First is active, Ollama runs 100% offline as your primary engine and Cloud AI is completely optional.";
            }
            else
            {
                LocalModeBadgeText.Text = "OPTIONAL BACKUP";
                CloudModeBadgeText.Text = "PRIMARY ENGINE";
                ModeExplanationText.Text = "When Cloud-First is active, Cloud AI is your primary engine and Local Ollama is completely optional.";
            }
        }

        private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _providerManager.OnlineLlm.ApiKey = OnlineApiKeyBox.Password.Trim();
        }

        private void BackupApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _providerManager.BackupOnlineApiKey = BackupOnlineApiKeyBox.Password.Trim();
        }

        private async void TestLocalServer_Click(object sender, RoutedEventArgs e)
        {
            LocalStatusText.Text = "Testing connection and verifying local Ollama models...";
            try
            {
                var baseUrl = LocalBaseUrlBox.Text.Trim().TrimEnd('/');
                var targetUrl = baseUrl.Replace("localhost", "127.0.0.1");

                using var request = new HttpRequestMessage(HttpMethod.Get, $"{targetUrl}/api/tags");
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
                var resp = await _httpClient.SendAsync(request, cts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    var content = await resp.Content.ReadAsStringAsync();
                    var installedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    using var doc = JsonDocument.Parse(content);
                    if (doc.RootElement.TryGetProperty("models", out var modelsArr))
                    {
                        foreach (var el in modelsArr.EnumerateArray())
                        {
                            if (el.TryGetProperty("name", out var nameProp))
                            {
                                var name = nameProp.GetString() ?? "";
                                installedModels.Add(name);
                                if (name.Contains(":"))
                                {
                                    installedModels.Add(name.Split(':')[0]);
                                }
                            }
                        }
                    }

                    var lightPrimary = LocalLightPrimaryBox.Text.Trim();
                    var lightFallback = LocalLightFallbackBox.Text.Trim();
                    var deepPrimary = LocalDeepPrimaryBox.Text.Trim();
                    var deepFallback = LocalDeepFallbackBox.Text.Trim();
                    var embedding = LocalEmbeddingBox.Text.Trim();

                    var sb = new StringBuilder();
                    sb.AppendLine($"[Connected] Ollama server at {targetUrl}");

                    // Light
                    if (!string.IsNullOrWhiteSpace(lightPrimary))
                    {
                        sb.AppendLine(installedModels.Contains(lightPrimary)
                            ? $"[OK] Light Primary '{lightPrimary}' is installed."
                            : $"[Warning] Light Primary '{lightPrimary}' is NOT found. (Run: 'ollama pull {lightPrimary}')");
                    }
                    if (!string.IsNullOrWhiteSpace(lightFallback))
                    {
                        sb.AppendLine(installedModels.Contains(lightFallback)
                            ? $"[OK] Light Fallback '{lightFallback}' is installed."
                            : $"[Warning] Light Fallback '{lightFallback}' is NOT found. (Run: 'ollama pull {lightFallback}')");
                    }

                    // Deep
                    if (!string.IsNullOrWhiteSpace(deepPrimary))
                    {
                        sb.AppendLine(installedModels.Contains(deepPrimary)
                            ? $"[OK] Deep Primary '{deepPrimary}' is installed."
                            : $"[Warning] Deep Primary '{deepPrimary}' is NOT found. (Run: 'ollama pull {deepPrimary}')");
                    }
                    if (!string.IsNullOrWhiteSpace(deepFallback))
                    {
                        sb.AppendLine(installedModels.Contains(deepFallback)
                            ? $"[OK] Deep Fallback '{deepFallback}' is installed."
                            : $"[Warning] Deep Fallback '{deepFallback}' is NOT found. (Run: 'ollama pull {deepFallback}')");
                    }

                    bool isEmbedDisabled = string.IsNullOrWhiteSpace(embedding) || 
                                           embedding.Equals("none", StringComparison.OrdinalIgnoreCase) || 
                                           embedding.Contains("keyword", StringComparison.OrdinalIgnoreCase) || 
                                           embedding.Equals("disabled", StringComparison.OrdinalIgnoreCase);

                    if (isEmbedDisabled)
                    {
                        sb.AppendLine($"[Mode] Embedding Model is in Fast Keyword Mode ('none' / 0 RAM).");
                    }
                    else
                    {
                        bool embedOk = installedModels.Contains(embedding);
                        sb.AppendLine(embedOk
                            ? $"[OK] Embedding Model '{embedding}' is installed."
                            : $"[Warning] Embedding Model '{embedding}' is NOT installed. (Run: 'ollama pull {embedding}')");
                    }

                    sb.AppendLine($"\nAvailable local models: {string.Join(", ", installedModels)}");
                    LocalStatusText.Text = sb.ToString();
                }
                else
                {
                    LocalStatusText.Text = $"[Warning] Ollama server returned HTTP {(int)resp.StatusCode}: {resp.ReasonPhrase}";
                }
            }
            catch (Exception ex)
            {
                LocalStatusText.Text = $"[Error] Failed to reach Ollama: {ex.Message}. Make sure Ollama is running ('ollama serve').";
            }
        }

        private async void TestOnlineServer_Click(object sender, RoutedEventArgs e)
        {
            PrimaryCloudStatusText.Text = "Testing connection to Primary Cloud Service...";
            var apiKey = OnlineApiKeyBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                PrimaryCloudStatusText.Text = "[Warning] Please enter a Primary API Key above before testing.";
                return;
            }

            var baseUrl = OnlineBaseUrlBox.Text.Trim().TrimEnd('/');
            var lightPrimary = CloudLightPrimaryBox.Text.Trim();
            var lightFallback = CloudLightFallbackBox.Text.Trim();
            var deepPrimary = CloudDeepPrimaryBox.Text.Trim();
            var deepFallback = CloudDeepFallbackBox.Text.Trim();

            var sb = new StringBuilder();
            sb.AppendLine("--- Primary Cloud Service Test ---");
            int testedCount = 0;

            // 1. Light Primary
            if (!string.IsNullOrWhiteSpace(lightPrimary))
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, lightPrimary);
                sb.AppendLine(success ? $"[OK] Light Primary [{lightPrimary}]: Connected successfully!" : $"[Warning] Light Primary [{lightPrimary}]: {msg}");
                testedCount++;
            }

            // 2. Light Fallback
            if (!string.IsNullOrWhiteSpace(lightFallback))
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, lightFallback);
                sb.AppendLine(success ? $"[OK] Light Fallback [{lightFallback}]: Connected successfully!" : $"[Warning] Light Fallback [{lightFallback}]: {msg}");
                testedCount++;
            }

            // 3. Deep Primary
            if (!string.IsNullOrWhiteSpace(deepPrimary) && deepPrimary != lightPrimary)
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, deepPrimary);
                sb.AppendLine(success ? $"[OK] Deep Primary [{deepPrimary}]: Connected successfully!" : $"[Warning] Deep Primary [{deepPrimary}]: {msg}");
                testedCount++;
            }

            // 4. Deep Fallback
            if (!string.IsNullOrWhiteSpace(deepFallback) && deepFallback != lightFallback)
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, deepFallback);
                sb.AppendLine(success ? $"[OK] Deep Fallback [{deepFallback}]: Connected successfully!" : $"[Warning] Deep Fallback [{deepFallback}]: {msg}");
                testedCount++;
            }

            if (testedCount == 0)
            {
                sb.AppendLine("[Info] No model names specified to test. Enter at least one model name above.");
            }

            PrimaryCloudStatusText.Text = sb.ToString();
        }

        private async void TestBackupOnlineServer_Click(object sender, RoutedEventArgs e)
        {
            BackupCloudStatusText.Text = "Testing connection to Backup Cloud Service...";
            var apiKey = BackupOnlineApiKeyBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                BackupCloudStatusText.Text = "[Warning] Please enter a Backup API Key above before testing.";
                return;
            }

            var baseUrl = BackupOnlineBaseUrlBox.Text.Trim().TrimEnd('/');
            var lightPrimary = BackupCloudLightPrimaryBox.Text.Trim();
            var lightFallback = BackupCloudLightFallbackBox.Text.Trim();
            var deepPrimary = BackupCloudDeepPrimaryBox.Text.Trim();
            var deepFallback = BackupCloudDeepFallbackBox.Text.Trim();

            var sb = new StringBuilder();
            sb.AppendLine("--- Backup Cloud Service Test ---");
            int testedCount = 0;

            // 1. Backup Light Primary
            if (!string.IsNullOrWhiteSpace(lightPrimary))
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, lightPrimary);
                sb.AppendLine(success ? $"[OK] Backup Light Primary [{lightPrimary}]: Connected successfully!" : $"[Warning] Backup Light Primary [{lightPrimary}]: {msg}");
                testedCount++;
            }

            // 2. Backup Light Fallback
            if (!string.IsNullOrWhiteSpace(lightFallback))
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, lightFallback);
                sb.AppendLine(success ? $"[OK] Backup Light Fallback [{lightFallback}]: Connected successfully!" : $"[Warning] Backup Light Fallback [{lightFallback}]: {msg}");
                testedCount++;
            }

            // 3. Backup Deep Primary
            if (!string.IsNullOrWhiteSpace(deepPrimary) && deepPrimary != lightPrimary)
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, deepPrimary);
                sb.AppendLine(success ? $"[OK] Backup Deep Primary [{deepPrimary}]: Connected successfully!" : $"[Warning] Backup Deep Primary [{deepPrimary}]: {msg}");
                testedCount++;
            }

            // 4. Backup Deep Fallback
            if (!string.IsNullOrWhiteSpace(deepFallback) && deepFallback != lightFallback)
            {
                var (success, msg) = await TestCloudModelEndpointAsync(baseUrl, apiKey, deepFallback);
                sb.AppendLine(success ? $"[OK] Backup Deep Fallback [{deepFallback}]: Connected successfully!" : $"[Warning] Backup Deep Fallback [{deepFallback}]: {msg}");
                testedCount++;
            }

            if (testedCount == 0)
            {
                sb.AppendLine("[Info] No backup model names specified to test. Enter at least one backup model name above.");
            }

            BackupCloudStatusText.Text = sb.ToString();
        }

        private async Task<(bool success, string message)> TestCloudModelEndpointAsync(string baseUrl, string apiKey, string model)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

                var payload = new
                {
                    model = model,
                    messages = new[]
                    {
                        new { role = "user", content = "ping" }
                    },
                    max_tokens = 5
                };

                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
                var resp = await _httpClient.SendAsync(request, cts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    return (true, "OK");
                }
                else
                {
                    var errBody = await resp.Content.ReadAsStringAsync();
                    return (false, $"HTTP {(int)resp.StatusCode}: {resp.ReasonPhrase} ({errBody.Take(120)})");
                }
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private async void TestZoteroConnection_Click(object sender, RoutedEventArgs e)
        {
            ZoteroStatusText.Text = "Testing Zotero Web API, local client, and SQLite database...";
            var userId = ZoteroUserIdBox.Text.Trim();
            var apiKey = ZoteroApiKeyBox.Password.Trim();
            var libType = ZoteroLibraryTypeComboBox.SelectedIndex == 1 ? "group" : "user";

            var sb = new StringBuilder();

            // 1. Test Web API
            if (!string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(apiKey))
            {
                var webRes = await _zoteroApiService.TestWebApiAsync(userId, apiKey, libType);
                sb.AppendLine(webRes.success ? $"[OK] Web API: {webRes.message}" : $"[Warning] Web API: {webRes.message}");
            }
            else
            {
                sb.AppendLine("[Info] Web API: User ID or API Key empty. (Enter them above to enable cloud sync)");
            }

            // 2. Test Local API
            var localRes = await _zoteroApiService.TestLocalApiAsync();
            sb.AppendLine(localRes.success ? $"[OK] Local API (127.0.0.1:23119): {localRes.message}" : $"[Warning] Local API: {localRes.message}");

            // 3. Test Local SQLite file
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var zoteroDb = Path.Combine(userProfile, "Zotero", "zotero.sqlite");
            sb.AppendLine(File.Exists(zoteroDb)
                ? $"[OK] Local SQLite DB: Found at {zoteroDb} (Offline Fallback Ready)"
                : $"[Warning] Local SQLite DB: File not found at {zoteroDb}");

            ZoteroStatusText.Text = sb.ToString();
        }

        private async void BrowseZoteroPath_Click(object sender, RoutedEventArgs e)
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add(".sqlite");
            
            var picked = await picker.PickSingleFileAsync();
            if (picked != null)
            {
                ZoteroPathBox.Text = picked.Path;
            }
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            // Local
            _providerManager.OllamaLlm.BaseUrl = LocalBaseUrlBox.Text.Trim();
            _providerManager.OllamaEmbedding.BaseUrl = LocalBaseUrlBox.Text.Trim();
            _providerManager.LocalLightPrimary = LocalLightPrimaryBox.Text.Trim();
            _providerManager.LocalLightFallback = LocalLightFallbackBox.Text.Trim();
            _providerManager.LocalDeepPrimary = LocalDeepPrimaryBox.Text.Trim();
            _providerManager.LocalDeepFallback = LocalDeepFallbackBox.Text.Trim();
            _providerManager.OllamaEmbedding.ModelName = LocalEmbeddingBox.Text.Trim();

            // Primary Cloud
            _providerManager.OnlineLlm.BaseUrl = OnlineBaseUrlBox.Text.Trim();
            _providerManager.OnlineLlm.ApiKey = OnlineApiKeyBox.Password.Trim();
            _providerManager.CloudLightPrimary = CloudLightPrimaryBox.Text.Trim();
            _providerManager.CloudLightFallback = CloudLightFallbackBox.Text.Trim();
            _providerManager.CloudDeepPrimary = CloudDeepPrimaryBox.Text.Trim();
            _providerManager.CloudDeepFallback = CloudDeepFallbackBox.Text.Trim();
            _providerManager.OnlineLlm.ModelName = _providerManager.CloudDeepPrimary;

            // Backup Cloud
            _providerManager.BackupOnlineBaseUrl = BackupOnlineBaseUrlBox.Text.Trim();
            _providerManager.BackupOnlineApiKey = BackupOnlineApiKeyBox.Password.Trim();
            _providerManager.BackupCloudLightPrimary = BackupCloudLightPrimaryBox.Text.Trim();
            _providerManager.BackupCloudLightFallback = BackupCloudLightFallbackBox.Text.Trim();
            _providerManager.BackupCloudDeepPrimary = BackupCloudDeepPrimaryBox.Text.Trim();
            _providerManager.BackupCloudDeepFallback = BackupCloudDeepFallbackBox.Text.Trim();

            _providerManager.ActiveProvider = ExecutionModeComboBox.SelectedIndex == 1 ? ActiveAiProvider.LocalFirst : ActiveAiProvider.CloudFirst;

            _providerManager.SaveSettingsToDisk();

            // Save Zotero Config
            var zCfg = new ZoteroConfig
            {
                UserId = ZoteroUserIdBox.Text.Trim(),
                ApiKey = ZoteroApiKeyBox.Password.Trim(),
                LibraryType = ZoteroLibraryTypeComboBox.SelectedIndex == 1 ? "group" : "user",
                DbPath = ZoteroPathBox.Text.Trim(),
                SyncSource = ZoteroSyncSourceComboBox.SelectedIndex switch
                {
                    1 => "WebOnly",
                    2 => "LocalApiOnly",
                    3 => "DbOnly",
                    _ => "Auto"
                }
            };
            _zoteroApiService.SaveConfig(zCfg);

            SaveStatusText.Text = "All settings, AI models, and Zotero configurations saved successfully to disk!";
            SaveStatusText.Visibility = Visibility.Visible;
        }

        // Local Light Presets
        private void Preset_LocalLightLlama_Click(object sender, RoutedEventArgs e) => LocalLightPrimaryBox.Text = "llama3.2";
        private void Preset_LocalLightQwen_Click(object sender, RoutedEventArgs e) => LocalLightPrimaryBox.Text = "qwen2.5:3b";
        private void Preset_LocalLightLlama1b_Click(object sender, RoutedEventArgs e) => LocalLightFallbackBox.Text = "llama3.2:1b";
        private void Preset_LocalLightClear_Click(object sender, RoutedEventArgs e) => LocalLightFallbackBox.Text = string.Empty;

        // Local Deep Presets
        private void Preset_LocalDeepR1_Click(object sender, RoutedEventArgs e) => LocalDeepPrimaryBox.Text = "deepseek-r1:14b";
        private void Preset_LocalDeepQwen_Click(object sender, RoutedEventArgs e) => LocalDeepPrimaryBox.Text = "qwen2.5:14b";
        private void Preset_LocalDeepR1_7b_Click(object sender, RoutedEventArgs e) => LocalDeepFallbackBox.Text = "deepseek-r1:7b";
        private void Preset_LocalDeepClear_Click(object sender, RoutedEventArgs e)
        {
            LocalDeepPrimaryBox.Text = string.Empty;
            LocalDeepFallbackBox.Text = string.Empty;
        }

        // Primary Cloud Light Presets
        private void Preset_CloudLightGemini_Click(object sender, RoutedEventArgs e) => CloudLightPrimaryBox.Text = "google/gemini-2.0-flash-lite-preview-02-05:free";
        private void Preset_CloudLightLlama_Click(object sender, RoutedEventArgs e) => CloudLightPrimaryBox.Text = "meta-llama/llama-3.2-3b-instruct:free";
        private void Preset_CloudLightQwen_Click(object sender, RoutedEventArgs e) => CloudLightPrimaryBox.Text = "qwen/qwen-2.5-7b-instruct:free";
        private void Preset_CloudLightClear_Click(object sender, RoutedEventArgs e) => CloudLightFallbackBox.Text = string.Empty;

        // Primary Cloud Deep Presets
        private void Preset_CloudDeepR1_Click(object sender, RoutedEventArgs e) => CloudDeepPrimaryBox.Text = "deepseek/deepseek-r1:free";
        private void Preset_CloudDeepLlama_Click(object sender, RoutedEventArgs e) => CloudDeepPrimaryBox.Text = "meta-llama/llama-3.3-70b-instruct:free";
        private void Preset_CloudDeepQwen_Click(object sender, RoutedEventArgs e) => CloudDeepPrimaryBox.Text = "qwen/qwen-2.5-72b-instruct:free";
        private void Preset_CloudDeepClear_Click(object sender, RoutedEventArgs e)
        {
            CloudDeepPrimaryBox.Text = string.Empty;
            CloudDeepFallbackBox.Text = string.Empty;
        }

        // Backup Cloud Light Presets
        private void Preset_BackupLightGemini_Click(object sender, RoutedEventArgs e) => BackupCloudLightPrimaryBox.Text = "google/gemini-2.0-flash-lite-preview-02-05:free";
        private void Preset_BackupLightLlama_Click(object sender, RoutedEventArgs e) => BackupCloudLightPrimaryBox.Text = "meta-llama/llama-3.2-3b-instruct:free";
        private void Preset_BackupLightClear_Click(object sender, RoutedEventArgs e)
        {
            BackupCloudLightPrimaryBox.Text = string.Empty;
            BackupCloudLightFallbackBox.Text = string.Empty;
        }

        // Backup Cloud Deep Presets
        private void Preset_BackupDeepLlama_Click(object sender, RoutedEventArgs e) => BackupCloudDeepPrimaryBox.Text = "meta-llama/llama-3.3-70b-instruct:free";
        private void Preset_BackupDeepQwen_Click(object sender, RoutedEventArgs e) => BackupCloudDeepPrimaryBox.Text = "qwen/qwen-2.5-72b-instruct:free";
        private void Preset_BackupDeepR1_Click(object sender, RoutedEventArgs e) => BackupCloudDeepPrimaryBox.Text = "deepseek/deepseek-r1:free";
        private void Preset_BackupDeepClear_Click(object sender, RoutedEventArgs e)
        {
            BackupCloudDeepPrimaryBox.Text = string.Empty;
            BackupCloudDeepFallbackBox.Text = string.Empty;
        }

        private void Preset_EmbedNomic_Click(object sender, RoutedEventArgs e) => LocalEmbeddingBox.Text = "nomic-embed-text";
        private void Preset_EmbedNone_Click(object sender, RoutedEventArgs e) => LocalEmbeddingBox.Text = "none";
    }
}

