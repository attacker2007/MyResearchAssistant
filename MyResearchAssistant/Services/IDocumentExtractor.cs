using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public class ExtractedSection
    {
        public int PageNumber { get; set; } = 1;
        public string Heading { get; set; } = "Content";
        public string Text { get; set; } = string.Empty;
        public int CharacterOffset { get; set; }
    }

    public class ExtractedDocument
    {
        public string DocumentId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public int Year { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileType { get; set; } = string.Empty;
        public List<ExtractedSection> Sections { get; set; } = new();
    }

    public interface IDocumentExtractor
    {
        bool CanHandle(string fileExtension);
        Task<ExtractedDocument> ExtractAsync(string filePath);
    }

    public interface IDocumentExtractorService
    {
        Task<ExtractedDocument> ExtractDocumentAsync(string filePath, string? title = null, string? author = null, int? year = null);
        bool IsSupportedFileType(string filePath);
    }
}
