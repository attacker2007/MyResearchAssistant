using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IZoteroSyncService
    {
        Task<List<PaperModel>> SyncAsync(IProgress<(int current, int total, string message)>? progress = null);
        Task<List<PaperModel>> GetPapersAsync();
        Task UpdatePaperAsync(PaperModel paper);
        Task DeletePaperAsync(string itemId);
        Task RestorePaperAsync(string itemId);
    }
}
