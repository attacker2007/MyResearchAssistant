using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyResearchAssistant.Services
{
    public class AssistantToolsService : IAssistantToolsService
    {
        private readonly ILLMProvider _llmProvider;
        private readonly ILogger<AssistantToolsService> _logger;

        public AssistantToolsService(ILLMProvider llmProvider, ILogger<AssistantToolsService> logger)
        {
            _llmProvider = llmProvider;
            _logger = logger;
        }

        public async Task<string> SummarizeTextAsync(string text)
        {
            _logger.LogInformation("Summarizing text of length {Length}", text.Length);
            var systemPrompt = "You are an expert researcher. Summarize the following academic text concisely, preserving the main arguments and conclusions.";
            return await _llmProvider.GenerateTextAsync(text, systemPrompt);
        }

        public async Task<string> SimplifyTextAsync(string text, string targetAudience = "high school student")
        {
            _logger.LogInformation("Simplifying text for {Audience}", targetAudience);
            var systemPrompt = $"Explain the following text clearly and simply, so that a {targetAudience} can understand it easily.";
            return await _llmProvider.GenerateTextAsync(text, systemPrompt);
        }

        public async Task<string> ExplainCodeOrMathAsync(string text)
        {
            _logger.LogInformation("Explaining code or math block");
            var systemPrompt = "You are a senior computer scientist and mathematician. Explain the following code snippet or mathematical formula step-by-step in plain English.";
            return await _llmProvider.GenerateTextAsync(text, systemPrompt);
        }
    }
}
