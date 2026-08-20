using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IChatHistoryService
    {
        Task<List<ChatSession>> GetSessionsAsync();
        Task<ChatSession> CreateSessionAsync(string? title = null);
        Task<List<ChatMessageModel>> GetMessagesAsync(string sessionId);
        Task AddMessageAsync(ChatMessageModel message);
        Task DeleteSessionAsync(string sessionId);
        Task UpdateSessionTitleAsync(string sessionId, string newTitle);
    }
}
