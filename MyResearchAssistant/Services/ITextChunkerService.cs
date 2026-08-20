using System.Collections.Generic;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface ITextChunkerService
    {
        List<TextChunk> ChunkText(List<TextChunk> pages, int maxTokens = 512, int overlap = 64);
        List<TextChunk> ChunkDocument(ExtractedDocument doc, int maxTokens = 512, int overlap = 64);
    }
}
