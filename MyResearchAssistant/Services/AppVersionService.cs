using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MyResearchAssistant.Services
{
    public record ChangelogEntry(string Version, string ReleaseDate, string Title, List<string> Highlights);

    public class AppVersionService
    {
        public static string Version => "1.3.0";
        public static string VersionDisplay => $"v{Version} Preview";
        public static string AppName => "My Research Assistant";
        public static string FullTitle => $"{AppName} {VersionDisplay}";
        public static string ReleaseDate => "February 2026";
        public static string BuildChannel => "Preview";

        public static string DotNetVersion => $".NET {Environment.Version.Major}.{Environment.Version.Minor}.{Environment.Version.Build}";
        public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString();
        public static string OsDescription => RuntimeInformation.OSDescription;

        public static string AppDataDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MyResearchAssistant"
        );

        public static List<ChangelogEntry> Changelog => new()
        {
            new ChangelogEntry(
                "v1.3.0",
                "February 2026",
                "Discovery Engine, PowerToys/VS Code Dashboard & Document Ingestion",
                new List<string>
                {
                    "• Academic Discovery Engine: Multi-repository search across arXiv, Semantic Scholar, CrossRef, OpenAlex & PubMed with 1-click BibTeX/RIS & Open Access PDF download.",
                    "• Welcome Dashboard: Quick Start actions and recent research project activity overview.",
                    "• High-performance asynchronous document ingestion with smart batching (prevents heating & UI freezing).",
                    "• Custom Source Deletion with cascade vector index cleanup and project reference synchronization.",
                    "• MathJax/KaTeX LaTeX rendering card with formula copy button and smooth inline equations.",
                    "• Deep Reasoning (<think>) retention and non-destructive thought parsing."
                }
            ),
            new ChangelogEntry(
                "v1.2.0",
                "February 2026",
                "Deep Reasoning Models & Multi-Provider AI Architecture",
                new List<string>
                {
                    "• Deep Reasoning Model Flavor (DeepSeek-R1, Qwen 2.5 Max) with expandable Thinking Process timeline.",
                    "• Bi-directional Zotero collection sync and local PDF indexing.",
                    "• Native multi-tab document viewer with PDF, Markdown, and Web inspection.",
                    "• Project-scoped notes, document quotes, and synthesis annotations."
                }
            ),
            new ChangelogEntry(
                "v1.1.0",
                "January 2026",
                "LanceDB Vector RAG Engine & Research Workspaces",
                new List<string>
                {
                    "• Hybrid semantic search and BM25/TF-IDF keyword retrieval.",
                    "• Research projects with dedicated resource binders and note editors.",
                    "• Automatic document categorization and metadata extraction."
                }
            ),
            new ChangelogEntry(
                "v1.0.0",
                "January 2026",
                "Initial Release",
                new List<string>
                {
                    "• AI Research Chat with PDF question-answering.",
                    "• Local research paper library and PDF reader."
                }
            )
        };
    }
}
