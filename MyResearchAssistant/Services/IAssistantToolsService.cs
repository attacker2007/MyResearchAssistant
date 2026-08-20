using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public interface IAssistantToolsService
    {
        Task<string> SummarizeTextAsync(string text);
        Task<string> SimplifyTextAsync(string text, string targetAudience = "high school student");
        Task<string> ExplainCodeOrMathAsync(string text);
    }
}
