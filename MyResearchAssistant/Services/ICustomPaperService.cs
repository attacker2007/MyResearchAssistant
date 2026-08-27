using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface ICustomPaperService
    {
        Task<List<PaperModel>> GetCustomPapersAsync();
        Task<PaperModel> ImportDocumentAsync(string filePath, string? title = null, string? author = null, string? category = null, IProgress<ImportProgressReport>? progress = null);
        Task<PaperModel> ImportPdfAsync(string filePath, string? title = null, string? author = null, string? category = null, IProgress<ImportProgressReport>? progress = null);
        Task SaveCustomPaperAsync(PaperModel paper);
        Task DeleteCustomPaperAsync(string itemId);
    }
}
