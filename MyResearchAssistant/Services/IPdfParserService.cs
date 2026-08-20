using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IPdfParserService
    {
        Task<List<TextChunk>> ParsePdfAsync(string filePath, string documentId, string title, string author, int year);
    }
}
