namespace MRA.Core.Models;

public enum DocumentSourceKind
{
    OfflineFile,
    OnlinePaper
}

public sealed class ResearchDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Authors { get; set; } = string.Empty;
    public int? Year { get; set; }
    public DocumentSourceKind SourceKind { get; set; } = DocumentSourceKind.OfflineFile;
    public string FileType { get; set; } = "TXT";
    public string? FilePath { get; set; }
    public string? FolderRoot { get; set; }
    public string? Doi { get; set; }
    public string? ExternalId { get; set; }
    public string? SourceUrl { get; set; }
    public string? PdfUrl { get; set; }
    public string Abstract { get; set; } = string.Empty;
    public string FullText { get; set; } = string.Empty;
    public int CitationCount { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class OnlinePaperResult
{
    public string Id { get; set; } = string.Empty;
    public string Source { get; set; } = "OpenAlex";
    public string Title { get; set; } = string.Empty;
    public List<string> Authors { get; set; } = [];
    public int? Year { get; set; }
    public string Venue { get; set; } = string.Empty;
    public string Abstract { get; set; } = string.Empty;
    public string? Doi { get; set; }
    public string? Url { get; set; }
    public string? OpenAccessPdfUrl { get; set; }
    public int CitationCount { get; set; }
    public List<string> ReferencedWorkIds { get; set; } = [];
    public List<string> RelatedWorkIds { get; set; } = [];

    public string AuthorsDisplay => Authors.Count == 0
        ? "Unknown"
        : Authors.Count <= 3
            ? string.Join(", ", Authors)
            : $"{string.Join(", ", Authors.Take(3))} et al.";

    public string ToBibTeX()
    {
        var firstAuthor = Authors.FirstOrDefault()?.Split(' ').LastOrDefault() ?? "Unknown";
        var key = $"{new string(firstAuthor.Where(char.IsLetter).ToArray())}{Year ?? 0}";
        return $"@article{{{key},\n  title={{{Title}}},\n  author={{{string.Join(" and ", Authors)}}},\n  year={{{Year}}},\n  journal={{{Venue}}},\n  doi={{{Doi ?? ""}}}\n}}";
    }

    public string ToApaCitation()
    {
        var yearText = Year.HasValue ? $"({Year})." : "(n.d.).";
        var doiPart = string.IsNullOrWhiteSpace(Doi) ? "" : $" https://doi.org/{Doi}";
        return $"{AuthorsDisplay} {yearText} {Title}. {Venue}.{doiPart}".Trim();
    }
}

public sealed class ChatSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Research Chat";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<string> AttachedDocumentIds { get; set; } = [];
}

public sealed class ChatMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string Role { get; set; } = "user"; // user, assistant, system
    public string Content { get; set; } = string.Empty;
    public string? ModelLabel { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public enum BackgroundActivityStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

public sealed class BackgroundActivityItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public BackgroundActivityStatus Status { get; set; } = BackgroundActivityStatus.Queued;
    public double Progress { get; set; } // 0.0 to 1.0, or -1 for indeterminate
    public string StatusMessage { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedUtc { get; set; }
    public bool IsActive => Status is BackgroundActivityStatus.Queued or BackgroundActivityStatus.Running;
}
