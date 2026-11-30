using MRA.Core.Models;
using MRA.Core.Storage;

namespace MRA.App.Services;

/// <summary>
/// Shared lightweight UI state coordinating active chat session, selected AI profile, and attached documents across pages.
/// </summary>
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
            ActiveSession = new ChatSession { Title = "Research Chat" };
            await _db.UpsertChatSessionAsync(ActiveSession);
        }
        else
        {
            ActiveSession = sessions[0];
        }
        Notify();
    }

    public async Task StartNewSessionAsync()
    {
        ActiveSession = new ChatSession { Title = $"Chat {DateTime.Now:HH:mm}" };
        await _db.UpsertChatSessionAsync(ActiveSession);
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
