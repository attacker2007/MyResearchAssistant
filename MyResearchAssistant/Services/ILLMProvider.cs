using System;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public interface ILLMProvider
    {
        Task<string> GenerateTextAsync(string prompt, string systemPrompt = "", Action<string>? progressCallback = null);
    }
}
