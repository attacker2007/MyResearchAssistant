using System;
using System.IO;
using System.Text.Json;

namespace MyResearchAssistant.Services
{
    public class AppSettingsData
    {
        public string ExecutionMode { get; set; } = "CloudFirst"; // "CloudFirst" or "LocalFirst"
        public string DefaultModelFlavor { get; set; } = "Deep"; // "Deep" or "Light"

        // Local Ollama Models (Light & Deep)
        public string LocalLightPrimary { get; set; } = "llama3.2";
        public string LocalLightFallback { get; set; } = string.Empty;
        public string LocalDeepPrimary { get; set; } = string.Empty;
        public string LocalDeepFallback { get; set; } = string.Empty;
        public string LocalBaseUrl { get; set; } = "http://localhost:11434";
        public string EmbeddingModel { get; set; } = "none";

        // Primary Cloud Service (Light & Deep)
        public string OnlineBaseUrl { get; set; } = "https://openrouter.ai/api/v1";
        public string OnlineApiKey { get; set; } = string.Empty;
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
        public string OnlineModelName
        {
            get => CloudDeepPrimary;
            set { if (!string.IsNullOrWhiteSpace(value)) CloudDeepPrimary = value; }
        }
        public string BackupLocalModel
        {
            get => LocalLightFallback;
            set { if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(LocalLightFallback)) LocalLightFallback = value; }
        }
        public string FallbackMode
        {
            get => ExecutionMode == "LocalFirst" ? "LocalPrimary" : "AlwaysOnline";
            set
            {
                if (value == "LocalPrimary" || value == "LocalFirst")
                    ExecutionMode = "LocalFirst";
                else if (value == "AlwaysOnline" || value == "CloudFirst")
                    ExecutionMode = "CloudFirst";
            }
        }
    }

    public static class AppSettingsService
    {
        private static readonly string SettingsFilePath;

        static AppSettingsService()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            SettingsFilePath = Path.Combine(folder, "app_settings.json");
        }

        public static AppSettingsData LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var json = File.ReadAllText(SettingsFilePath);
                    var data = JsonSerializer.Deserialize<AppSettingsData>(json);
                    if (data != null) return data;
                }
            }
            catch { }

            return new AppSettingsData();
        }

        public static void SaveSettings(AppSettingsData data)
        {
            try
            {
                var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsFilePath, json);
            }
            catch { }
        }
    }
}
