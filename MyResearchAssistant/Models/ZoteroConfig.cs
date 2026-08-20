using System;

namespace MyResearchAssistant.Models
{
    public class ZoteroConfig
    {
        public string UserId { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string LibraryType { get; set; } = "user"; // "user" or "group"
        public string SyncSource { get; set; } = "Auto"; // "Auto", "WebOnly", "LocalApiOnly", "DbOnly"
        public string DbPath { get; set; } = string.Empty;
        public string LocalApiUrl { get; set; } = "http://127.0.0.1:23119";
    }
}
