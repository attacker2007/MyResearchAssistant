using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface ILanceDbService
    {
        Task InitializeAsync();
        Task InsertChunksAsync(List<TextChunk> chunks);
        Task<List<TextChunk>> SearchAsync(float[] queryEmbedding, int limit = 10, HashSet<string>? allowedDocIds = null);
        Task<List<TextChunk>> SearchByKeywordAsync(string queryText, int limit = 10, HashSet<string>? allowedDocIds = null);
        Task<List<TextChunk>> SearchHybridAsync(float[]? queryEmbedding, string queryText, int limit = 10, HashSet<string>? allowedDocIds = null);
        HashSet<string> GetIndexedDocumentIds();
        Task DeleteDocumentChunksAsync(string documentId);
        int ChunkCount { get; }
    }
}
