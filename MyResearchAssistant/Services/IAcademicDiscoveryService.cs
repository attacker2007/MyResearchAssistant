using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class DiscoverySearchOptions
    {
        public string SourceFilter { get; set; } = "All"; // "All", "Semantic Scholar", "arXiv", "CrossRef", "OpenAlex", "PubMed"
        public int? FromYear { get; set; }
        public int? ToYear { get; set; }
        public bool OpenAccessOnly { get; set; }
        public string SortBy { get; set; } = "Relevance"; // "Relevance", "Citations", "Newest", "Oldest"
        public int Limit { get; set; } = 25;
    }

    public interface IAcademicDiscoveryService
    {
        Task<List<DiscoverySearchResult>> SearchAsync(string query, DiscoverySearchOptions? options = null, CancellationToken ct = default);
        Task<string?> DownloadPdfAsync(DiscoverySearchResult item, IProgress<double>? progress = null, CancellationToken ct = default);
        Task<PaperModel> ImportSearchResultToLibraryAsync(DiscoverySearchResult item, IProgress<ImportProgressReport>? progress = null);
        Task<bool> ExportToBibTexFileAsync(IEnumerable<DiscoverySearchResult> items, string filePath);
        Task<bool> ExportToRisFileAsync(IEnumerable<DiscoverySearchResult> items, string filePath);
    }
}
