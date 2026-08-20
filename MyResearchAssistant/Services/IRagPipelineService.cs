using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class RagAnswerResult
    {
        public string Answer { get; set; } = string.Empty;
        public List<string> Citations { get; set; } = new();
        public List<TextChunk> RetrievedChunks { get; set; } = new();
        public string? TopDocumentPath { get; set; }
        public string? TopDocumentTitle { get; set; }
    }

    public interface IRagPipelineService
    {
        Task<string> AnswerQuestionAsync(string question, Action<string>? progressCallback = null, HashSet<string>? allowedDocIds = null, string modelFlavor = "Deep");
        Task<RagAnswerResult> QueryWithSourcesAsync(string question, Action<string>? progressCallback = null, HashSet<string>? allowedDocIds = null, string modelFlavor = "Deep");
    }
}
