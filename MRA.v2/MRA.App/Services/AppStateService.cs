using MRA.Core.Models;
using MRA.Core.Storage;

namespace MRA.App.Services;

public sealed class AppStateService
{
    private readonly MraDatabase _db;

    public ChatSession ActiveSession { get; private set; } = new();
    public AiProviderProfile? ActiveProfile { get; set; }
    public event Action? StateChanged;

    public AppStateService(MraDatabase db) => _db = db;

    public async Task InitializeAsync()
    {
        var profiles = await _db.GetProviderProfilesAsync();
        if (profiles.Count == 0)
        {
            var ollama = AiProviderProfile.CreatePreset(AiProviderKind.Ollama);
            ollama.IsDefault = true;
            await _db.UpsertProviderProfileAsync(ollama);
            profiles.Add(ollama);
        }
        ActiveProfile = profiles.FirstOrDefault(p => p.IsDefault) ?? profiles.First();

        var sessions = await _db.GetChatSessionsAsync();
        if (sessions.Count == 0)
        {
            ActiveSession = new ChatSession { Title = "New Chat" };
            await _db.UpsertChatSessionAsync(ActiveSession);
        }
        else
        {
            ActiveSession = sessions[0];
        }
        Notify();
    }

    public Task<List<ChatSession>> GetAllSessionsAsync() => _db.GetChatSessionsAsync();

    public async Task SelectSessionAsync(string sessionId)
    {
        var sessions = await _db.GetChatSessionsAsync();
        var match = sessions.FirstOrDefault(s => s.Id == sessionId);
        if (match is null) return;
        ActiveSession = match;
        Notify();
    }

    public async Task StartNewSessionAsync(string? title = null)
    {
        ActiveSession = new ChatSession { Title = string.IsNullOrWhiteSpace(title) ? $"Chat {DateTime.Now:MMM d HH:mm}" : title.Trim() };
        await _db.UpsertChatSessionAsync(ActiveSession);
        Notify();
    }

    public async Task RenameActiveSessionAsync(string newTitle)
    {
        if (string.IsNullOrWhiteSpace(newTitle)) return;
        ActiveSession.Title = newTitle.Trim();
        await _db.RenameChatSessionAsync(ActiveSession.Id, ActiveSession.Title);
        Notify();
    }

    public async Task DeleteActiveSessionAsync()
    {
        await _db.DeleteChatSessionAsync(ActiveSession.Id);
        var remaining = await _db.GetChatSessionsAsync();
        if (remaining.Count == 0)
        {
            ActiveSession = new ChatSession { Title = "New Chat" };
            await _db.UpsertChatSessionAsync(ActiveSession);
        }
        else
        {
            ActiveSession = remaining[0];
        }
        Notify();
    }

    public async Task AttachDocumentsAsync(IEnumerable<string> docIds)
    {
        var ids = docIds.Distinct().ToList();
        if (ids.Count == 0) return;
        await _db.AttachDocumentsToChatAsync(ActiveSession.Id, ids);
        ActiveSession.AttachedDocumentIds = await _db.GetChatAttachmentsAsync(ActiveSession.Id);
        Notify();
    }

    public async Task DetachDocumentAsync(string docId)
    {
        await _db.DetachDocumentFromChatAsync(ActiveSession.Id, docId);
        ActiveSession.AttachedDocumentIds = await _db.GetChatAttachmentsAsync(ActiveSession.Id);
        Notify();
    }

    public void Notify() => StateChanged?.Invoke();
}
