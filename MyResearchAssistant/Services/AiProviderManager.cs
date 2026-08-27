using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public enum ActiveAiProvider
    {
        CloudFirst = 0,
        LocalFirst = 1,
        OnlineModel = 0,
        LocalOllama = 1
    }

    public class AiProviderManager : ILLMProvider, IEmbeddingService
    {
        public LocalEmbeddingService OllamaEmbedding { get; }
        public OllamaLlmProvider OllamaLlm { get; }
        public LmStudioEmbeddingService LmStudioEmbedding { get; }
        public LmStudioLlmProvider LmStudioLlm { get; }
        public OnlineLlmProvider OnlineLlm { get; }

        // Local Ollama Models (Light & Deep)
        public string LocalLightPrimary { get; set; } = "llama3.2";
        public string LocalLightFallback { get; set; } = string.Empty;
        public string LocalDeepPrimary { get; set; } = string.Empty;
        public string LocalDeepFallback { get; set; } = string.Empty;

        // Primary Cloud Service (Light & Deep)
        public string CloudLightPrimary { get; set; } = "google/gemini-2.0-flash-lite-preview-02-05:free";
        public string CloudLightFallback { get; set; } = string.Empty;
        public string CloudDeepPrimary { get; set; } = "deepseek/deepseek-r1:free";
        public string CloudDeepFallback { get; set; } = string.Empty;

        // Backup Cloud Service (Light & Deep)
        public string BackupOnlineBaseUrl { get; set; } = "https://openrouter.ai/api/v1";
        public string BackupOnlineApiKey { get; set; } = string.Empty;
        public string BackupCloudLightPrimary { get; set; } = string.Empty;
        public string BackupCloudLightFallback { get; set; } = string.Empty;
        public string BackupCloudDeepPrimary { get; set; } = string.Empty;
        public string BackupCloudDeepFallback { get; set; } = string.Empty;

        // Default Flavor
        public string DefaultModelFlavor { get; set; } = "Deep";

        public ActiveAiProvider ActiveProvider { get; set; } = ActiveAiProvider.CloudFirst;

        // Legacy compatibility properties
        public string PrimaryLocalModel
        {
            get => LocalLightPrimary;
            set { if (!string.IsNullOrWhiteSpace(value)) LocalLightPrimary = value; }
        }
        public string FallbackLocalModel
        {
            get => LocalLightFallback;
            set => LocalLightFallback = value ?? string.Empty;
        }
        public string PrimaryCloudModel
        {
            get => CloudDeepPrimary;
            set { if (!string.IsNullOrWhiteSpace(value)) CloudDeepPrimary = value; }
        }
        public string FallbackCloudModel
        {
            get => CloudDeepFallback;
            set => CloudDeepFallback = value ?? string.Empty;
        }
        public string BackupPrimaryCloudModel
        {
            get => BackupCloudDeepPrimary;
            set => BackupCloudDeepPrimary = value ?? string.Empty;
        }
        public string BackupFallbackCloudModel
        {
            get => BackupCloudDeepFallback;
            set => BackupCloudDeepFallback = value ?? string.Empty;
        }

        public AiProviderManager(
            LocalEmbeddingService ollamaEmbedding,
            OllamaLlmProvider ollamaLlm,
            LmStudioEmbeddingService lmStudioEmbedding,
            LmStudioLlmProvider lmStudioLlm,
            OnlineLlmProvider onlineLlm)
        {
            OllamaEmbedding = ollamaEmbedding;
            OllamaLlm = ollamaLlm;
            LmStudioEmbedding = lmStudioEmbedding;
            LmStudioLlm = lmStudioLlm;
            OnlineLlm = onlineLlm;

            LoadSettingsFromDisk();
        }

        public void LoadSettingsFromDisk()
        {
            var data = AppSettingsService.LoadSettings();

            DefaultModelFlavor = !string.IsNullOrWhiteSpace(data.DefaultModelFlavor) ? data.DefaultModelFlavor : "Deep";

            // Local Ollama
            LocalLightPrimary = !string.IsNullOrWhiteSpace(data.LocalLightPrimary) ? data.LocalLightPrimary : "llama3.2";
            LocalLightFallback = data.LocalLightFallback ?? string.Empty;
            LocalDeepPrimary = data.LocalDeepPrimary ?? string.Empty;
            LocalDeepFallback = data.LocalDeepFallback ?? string.Empty;

            OllamaLlm.BaseUrl = data.LocalBaseUrl;
            OllamaEmbedding.BaseUrl = data.LocalBaseUrl;
            OllamaEmbedding.ModelName = data.EmbeddingModel;

            // Primary Cloud
            OnlineLlm.BaseUrl = !string.IsNullOrWhiteSpace(data.OnlineBaseUrl) ? data.OnlineBaseUrl : "https://openrouter.ai/api/v1";
            OnlineLlm.ApiKey = data.OnlineApiKey;
            CloudLightPrimary = !string.IsNullOrWhiteSpace(data.CloudLightPrimary) ? data.CloudLightPrimary : "google/gemini-2.0-flash-lite-preview-02-05:free";
            CloudLightFallback = data.CloudLightFallback ?? string.Empty;
            CloudDeepPrimary = !string.IsNullOrWhiteSpace(data.CloudDeepPrimary) ? data.CloudDeepPrimary : "deepseek/deepseek-r1:free";
            CloudDeepFallback = data.CloudDeepFallback ?? string.Empty;
            OnlineLlm.ModelName = CloudDeepPrimary;

            // Backup Cloud
            BackupOnlineBaseUrl = !string.IsNullOrWhiteSpace(data.BackupOnlineBaseUrl) ? data.BackupOnlineBaseUrl : "https://openrouter.ai/api/v1";
            BackupOnlineApiKey = data.BackupOnlineApiKey ?? string.Empty;
            BackupCloudLightPrimary = data.BackupCloudLightPrimary ?? string.Empty;
            BackupCloudLightFallback = data.BackupCloudLightFallback ?? string.Empty;
            BackupCloudDeepPrimary = data.BackupCloudDeepPrimary ?? string.Empty;
            BackupCloudDeepFallback = data.BackupCloudDeepFallback ?? string.Empty;

            ActiveProvider = (data.ExecutionMode == "LocalFirst" || data.FallbackMode == "LocalPrimary")
                ? ActiveAiProvider.LocalFirst
                : ActiveAiProvider.CloudFirst;
        }

        public void SaveSettingsToDisk()
        {
            var data = new AppSettingsData
            {
                ExecutionMode = ActiveProvider == ActiveAiProvider.LocalFirst ? "LocalFirst" : "CloudFirst",
                DefaultModelFlavor = DefaultModelFlavor,

                LocalLightPrimary = LocalLightPrimary,
                LocalLightFallback = LocalLightFallback,
                LocalDeepPrimary = LocalDeepPrimary,
                LocalDeepFallback = LocalDeepFallback,
                LocalBaseUrl = OllamaLlm.BaseUrl,
                EmbeddingModel = OllamaEmbedding.ModelName,

                OnlineBaseUrl = OnlineLlm.BaseUrl,
                OnlineApiKey = OnlineLlm.ApiKey,
                CloudLightPrimary = CloudLightPrimary,
                CloudLightFallback = CloudLightFallback,
                CloudDeepPrimary = CloudDeepPrimary,
                CloudDeepFallback = CloudDeepFallback,

                BackupOnlineBaseUrl = BackupOnlineBaseUrl,
                BackupOnlineApiKey = BackupOnlineApiKey,
                BackupCloudLightPrimary = BackupCloudLightPrimary,
                BackupCloudLightFallback = BackupCloudLightFallback,
                BackupCloudDeepPrimary = BackupCloudDeepPrimary,
                BackupCloudDeepFallback = BackupCloudDeepFallback
            };
            AppSettingsService.SaveSettings(data);
        }

        public string GetActiveModelSummary(string modelFlavor)
        {
            var isDeep = modelFlavor.Equals("Deep", StringComparison.OrdinalIgnoreCase);
            var isCloud = ActiveProvider == ActiveAiProvider.CloudFirst;

            if (isCloud)
            {
                var primary = isDeep
                    ? (!string.IsNullOrWhiteSpace(CloudDeepPrimary) ? CloudDeepPrimary : CloudLightPrimary)
                    : (!string.IsNullOrWhiteSpace(CloudLightPrimary) ? CloudLightPrimary : CloudDeepPrimary);
                return $"Cloud: {primary}";
            }
            else
            {
                var primary = isDeep
                    ? (!string.IsNullOrWhiteSpace(LocalDeepPrimary) ? LocalDeepPrimary : LocalLightPrimary)
                    : (!string.IsNullOrWhiteSpace(LocalLightPrimary) ? LocalLightPrimary : LocalDeepPrimary);
                return $"Local: {primary}";
            }
        }

        public Task<string> GenerateTextAsync(string prompt, string systemPrompt = "", Action<string>? progressCallback = null)
        {
            return GenerateTextAsync(prompt, systemPrompt, progressCallback, DefaultModelFlavor);
        }

        public async Task<string> GenerateTextAsync(string prompt, string systemPrompt, Action<string>? progressCallback, string modelFlavor)
        {
            var isDeep = modelFlavor.Equals("Deep", StringComparison.OrdinalIgnoreCase);
            var tierLabel = isDeep ? "🧠 Deep Reasoning" : "⚡ Light / Fast";
            var errors = new List<string>();

            // 1. Resolve Primary Cloud Candidates
            string pCloudPrimary = isDeep
                ? (!string.IsNullOrWhiteSpace(CloudDeepPrimary) ? CloudDeepPrimary : CloudLightPrimary)
                : (!string.IsNullOrWhiteSpace(CloudLightPrimary) ? CloudLightPrimary : CloudDeepPrimary);

            string pCloudFallback = isDeep
                ? (!string.IsNullOrWhiteSpace(CloudDeepFallback) ? CloudDeepFallback : (!string.IsNullOrWhiteSpace(CloudDeepPrimary) ? CloudLightFallback : string.Empty))
                : (!string.IsNullOrWhiteSpace(CloudLightFallback) ? CloudLightFallback : (!string.IsNullOrWhiteSpace(CloudLightPrimary) ? CloudDeepFallback : string.Empty));

            // 2. Resolve Backup Cloud Candidates
            string bCloudPrimary = isDeep
                ? (!string.IsNullOrWhiteSpace(BackupCloudDeepPrimary) ? BackupCloudDeepPrimary : BackupCloudLightPrimary)
                : (!string.IsNullOrWhiteSpace(BackupCloudLightPrimary) ? BackupCloudLightPrimary : BackupCloudDeepPrimary);

            string bCloudFallback = isDeep
                ? (!string.IsNullOrWhiteSpace(BackupCloudDeepFallback) ? BackupCloudDeepFallback : (!string.IsNullOrWhiteSpace(BackupCloudDeepPrimary) ? BackupCloudLightFallback : string.Empty))
                : (!string.IsNullOrWhiteSpace(BackupCloudLightFallback) ? BackupCloudLightFallback : (!string.IsNullOrWhiteSpace(BackupCloudLightPrimary) ? BackupCloudDeepFallback : string.Empty));

            // 3. Resolve Local Candidates
            string localPrimary = isDeep
                ? (!string.IsNullOrWhiteSpace(LocalDeepPrimary) ? LocalDeepPrimary : LocalLightPrimary)
                : (!string.IsNullOrWhiteSpace(LocalLightPrimary) ? LocalLightPrimary : LocalDeepPrimary);

            string localFallback = isDeep
                ? (!string.IsNullOrWhiteSpace(LocalDeepFallback) ? LocalDeepFallback : (!string.IsNullOrWhiteSpace(LocalDeepPrimary) ? LocalLightFallback : string.Empty))
                : (!string.IsNullOrWhiteSpace(LocalLightFallback) ? LocalLightFallback : (!string.IsNullOrWhiteSpace(LocalLightPrimary) ? LocalDeepFallback : string.Empty));

            if (ActiveProvider == ActiveAiProvider.CloudFirst)
            {
                // Step 1: Primary Cloud Service - Primary Model
                if (!string.IsNullOrWhiteSpace(OnlineLlm.ApiKey) && !string.IsNullOrWhiteSpace(pCloudPrimary))
                {
                    progressCallback?.Invoke($"Connecting to Primary Cloud Service ({tierLabel} [{pCloudPrimary}])...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, OnlineLlm.BaseUrl, OnlineLlm.ApiKey, pCloudPrimary, progressCallback);
                    if (IsSuccessResult(result)) return result;
                    errors.Add($"Primary Cloud ({pCloudPrimary}): {result}");
                }
                else if (string.IsNullOrWhiteSpace(OnlineLlm.ApiKey) && string.IsNullOrWhiteSpace(BackupOnlineApiKey) && string.IsNullOrWhiteSpace(localPrimary))
                {
                    return "⚠️ **Cloud AI API Key Required**\n\nPlease enter your API key in **⚙️ Settings > Online Cloud AI Models** (e.g. OpenRouter, DeepSeek, Google Gemini, or OpenAI API key).";
                }

                // Step 2: Primary Cloud Service - Fallback Model (Optional)
                if (!string.IsNullOrWhiteSpace(OnlineLlm.ApiKey) && !string.IsNullOrWhiteSpace(pCloudFallback) && pCloudFallback != pCloudPrimary)
                {
                    progressCallback?.Invoke($"Primary Cloud Model failed. Attempting Primary Cloud Fallback ({pCloudFallback})...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, OnlineLlm.BaseUrl, OnlineLlm.ApiKey, pCloudFallback, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Primary Cloud Fallback [{pCloudFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Primary Cloud Fallback ({pCloudFallback}): {result}");
                }

                // Step 3: Backup Cloud Service - Primary Model (Optional)
                if (!string.IsNullOrWhiteSpace(BackupOnlineApiKey) && !string.IsNullOrWhiteSpace(bCloudPrimary))
                {
                    progressCallback?.Invoke($"Primary Cloud Service failed. Switching to Backup Cloud Service ({tierLabel} [{bCloudPrimary}])...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, BackupOnlineBaseUrl, BackupOnlineApiKey, bCloudPrimary, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Backup Cloud Service [{bCloudPrimary}]");
                        return warning + result;
                    }
                    errors.Add($"Backup Cloud Primary ({bCloudPrimary}): {result}");
                }

                // Step 4: Backup Cloud Service - Fallback Model (Optional)
                if (!string.IsNullOrWhiteSpace(BackupOnlineApiKey) && !string.IsNullOrWhiteSpace(bCloudFallback) && bCloudFallback != bCloudPrimary)
                {
                    progressCallback?.Invoke($"Attempting Backup Cloud Fallback ({bCloudFallback})...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, BackupOnlineBaseUrl, BackupOnlineApiKey, bCloudFallback, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Backup Cloud Fallback [{bCloudFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Backup Cloud Fallback ({bCloudFallback}): {result}");
                }

                // Step 5: Local Ollama - Primary Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(localPrimary))
                {
                    progressCallback?.Invoke($"Cloud services failed/unavailable. Attempting Local Ollama ({tierLabel} [{localPrimary}])...");
                    OllamaLlm.ModelName = localPrimary;
                    var result = await OllamaLlm.GenerateTextAsync(prompt, systemPrompt, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Local Ollama [{localPrimary}]");
                        return warning + result;
                    }
                    errors.Add($"Local Primary ({localPrimary}): {result}");
                }

                // Step 6: Local Ollama - Fallback Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(localFallback) && localFallback != localPrimary)
                {
                    progressCallback?.Invoke($"Attempting Local Ollama Fallback ({localFallback})...");
                    OllamaLlm.ModelName = localFallback;
                    var result = await OllamaLlm.GenerateTextAsync(prompt, systemPrompt, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Local Ollama Fallback [{localFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Local Fallback ({localFallback}): {result}");
                }
            }
            else // LocalFirst Mode
            {
                // Step 1: Local Ollama - Primary Model
                if (!string.IsNullOrWhiteSpace(localPrimary))
                {
                    OllamaLlm.ModelName = localPrimary;
                    progressCallback?.Invoke($"Generating response with Local Ollama ({tierLabel} [{localPrimary}])...");
                    var result = await OllamaLlm.GenerateTextAsync(prompt, systemPrompt, progressCallback);
                    if (IsSuccessResult(result)) return result;
                    errors.Add($"Local Primary ({localPrimary}): {result}");
                }

                // Step 2: Local Ollama - Fallback Model (Optional)
                if (!string.IsNullOrWhiteSpace(localFallback) && localFallback != localPrimary)
                {
                    progressCallback?.Invoke($"Local Primary failed. Attempting Fallback Local Model ({localFallback})...");
                    OllamaLlm.ModelName = localFallback;
                    var result = await OllamaLlm.GenerateTextAsync(prompt, systemPrompt, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Fallback Local Model [{localFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Local Fallback ({localFallback}): {result}");
                }

                // Step 3: Primary Cloud Service - Primary Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(OnlineLlm.ApiKey) && !string.IsNullOrWhiteSpace(pCloudPrimary))
                {
                    progressCallback?.Invoke($"Local models failed/unavailable. Attempting Primary Cloud Service ({tierLabel} [{pCloudPrimary}])...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, OnlineLlm.BaseUrl, OnlineLlm.ApiKey, pCloudPrimary, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Primary Cloud Service [{pCloudPrimary}]");
                        return warning + result;
                    }
                    errors.Add($"Primary Cloud ({pCloudPrimary}): {result}");
                }

                // Step 4: Primary Cloud Service - Fallback Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(OnlineLlm.ApiKey) && !string.IsNullOrWhiteSpace(pCloudFallback) && pCloudFallback != pCloudPrimary)
                {
                    progressCallback?.Invoke($"Attempting Primary Cloud Fallback ({pCloudFallback})...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, OnlineLlm.BaseUrl, OnlineLlm.ApiKey, pCloudFallback, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Primary Cloud Fallback [{pCloudFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Primary Cloud Fallback ({pCloudFallback}): {result}");
                }

                // Step 5: Backup Cloud Service - Primary Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(BackupOnlineApiKey) && !string.IsNullOrWhiteSpace(bCloudPrimary))
                {
                    progressCallback?.Invoke($"Attempting Backup Cloud Service ({tierLabel} [{bCloudPrimary}])...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, BackupOnlineBaseUrl, BackupOnlineApiKey, bCloudPrimary, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Backup Cloud Service [{bCloudPrimary}]");
                        return warning + result;
                    }
                    errors.Add($"Backup Cloud Primary ({bCloudPrimary}): {result}");
                }

                // Step 6: Backup Cloud Service - Fallback Model (Optional cross-category fallback)
                if (!string.IsNullOrWhiteSpace(BackupOnlineApiKey) && !string.IsNullOrWhiteSpace(bCloudFallback) && bCloudFallback != bCloudPrimary)
                {
                    progressCallback?.Invoke($"Attempting Backup Cloud Fallback ({bCloudFallback})...");
                    var result = await OnlineLlm.GenerateTextWithConfigAsync(prompt, systemPrompt, BackupOnlineBaseUrl, BackupOnlineApiKey, bCloudFallback, progressCallback);
                    if (IsSuccessResult(result))
                    {
                        var warning = BuildFailoverBanner(errors, $"Backup Cloud Fallback [{bCloudFallback}]");
                        return warning + result;
                    }
                    errors.Add($"Backup Cloud Fallback ({bCloudFallback}): {result}");
                }
            }

            if (errors.Count > 0)
            {
                return $"❌ **All Configured AI Models Failed to Generate a Response**\n\n" +
                       string.Join("\n\n", errors) +
                       "\n\n*Please verify your AI configuration in ⚙️ Settings.*";
            }

            return "⚠️ **No AI Models Configured**\n\nPlease configure either a Cloud AI API Key or a Local Ollama model in ⚙️ Settings.";
        }

        private static string BuildFailoverBanner(List<string> failedErrors, string successfulProvider)
        {
            if (failedErrors == null || failedErrors.Count == 0) return string.Empty;

            var failedNames = new List<string>();
            foreach (var err in failedErrors)
            {
                var match = System.Text.RegularExpressions.Regex.Match(err, @"\(([^)]+)\)");
                if (match.Success)
                {
                    var name = match.Groups[1].Value;
                    if (name.Contains("/")) name = name.Substring(name.LastIndexOf('/') + 1);
                    failedNames.Add($"*{name}*");
                }
                else
                {
                    var prefix = err.Split(':')[0].Trim();
                    failedNames.Add(prefix);
                }
            }

            var failedListStr = string.Join(", ", failedNames.Distinct());
            return $"> ⚠️ **Failover Notice**: {failedListStr} failed or timed out. Answered via **{successfulProvider}**.\n\n";
        }

        public static string CleanAiResponse(string? rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;

            var cleaned = rawText;

            // 1. Remove standard <think>...</think> blocks
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"<think>[\s\S]*?</think>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 2. Remove leading thought block that ends with </think>
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"^\s*[\s\S]*?</think>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 3. Remove [THOUGHT]...[/THOUGHT] or [THINKING]...[/THINKING] tags
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\[(?:thought|thinking)\][\s\S]*?\[\/(?:thought|thinking)\]", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 4. Remove fenced thought code blocks (```thought ... ``` or ```thinking ... ```)
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"```(?:thought|thinking)[\s\S]*?```", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 5. Remove leading "Thinking Process: ..." block ONLY at the very start of text
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\A\s*(?:(?:\*\*|\*|#+\s*)?Thinking Process(?:\*\*|\*|:)?[\s\S]*?\n\n)", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 6. Clean any remaining stray XML-style thought tags
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"</?(?:think|thought|thinking)>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\[/?(?:thought|thinking)\]", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // Fallback: If cleaning somehow stripped everything, return original text with tags stripped
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                cleaned = System.Text.RegularExpressions.Regex.Replace(rawText, @"</?(?:think|thought|thinking)>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }

            return cleaned.Trim();
        }

        private static bool IsSuccessResult(string? result)
        {
            if (string.IsNullOrWhiteSpace(result)) return false;
            if (result.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) return false;
            if (result.StartsWith("❌")) return false;
            if (result.StartsWith("⚠️")) return false;
            if (result.StartsWith("⏱️")) return false;
            return true;
        }

        public Task<float[]> GenerateEmbeddingAsync(string text)
        {
            return OllamaEmbedding.GenerateEmbeddingAsync(text);
        }

        public Task<List<float[]>> GenerateEmbeddingsAsync(List<string> texts)
        {
            return OllamaEmbedding.GenerateEmbeddingsAsync(texts);
        }
    }
}

