using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public interface IEmbeddingService
    {
        Task<float[]> GenerateEmbeddingAsync(string text);
        Task<List<float[]>> GenerateEmbeddingsAsync(List<string> texts);
    }
}
