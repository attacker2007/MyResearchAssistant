using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using MRA.Core.Documents;
using MRA.Core.Models;
using MRA.Core.Storage;

namespace MRA.Core.Documents;

/// <summary>
/// Live folder watcher for Windows (FileSystemWatcher) + manual incremental sync on Windows & Android.
/// Automatically indexes newly dropped PDFs, Markdown/Obsidian notes, and text files in the background.
/// </summary>
public sealed class FolderWatcherService : IDisposable
{
    private readonly OfflineFolderService _folderService;
    private readonly MraDatabase _db;
    private readonly List<FileSystemWatcher> _watchers = [];
    public event Action<string>? FolderSynced;

    public FolderWatcherService(OfflineFolderService folderService, MraDatabase db)
    {
        _folderService = folderService;
        _db = db;
    }

    public async Task StartWatchingSavedFoldersAsync(CancellationToken ct = default)
    {
        StopAll();
        var folders = await _db.GetWatchedFoldersAsync(ct);
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                var fsw = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };
                fsw.Created += (_, e) => OnFileEvent(e.FullPath, folder);
                fsw.Changed += (_, e) => OnFileEvent(e.FullPath, folder);
                _watchers.Add(fsw);
            }
            catch { /* Ignore folders that cannot be watched on mobile/sandboxed paths */ }
        }
    }

    public async Task<int> SyncAllExistingFoldersAsync(IProgress<(double Progress, string Message)>? progress = null, CancellationToken ct = default)
    {
        var folders = (await _db.GetWatchedFoldersAsync(ct)).Where(Directory.Exists).ToList();
        int totalIndexed = 0;
        for (int i = 0; i < folders.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(((double)i / Math.Max(1, folders.Count), $"Syncing {Path.GetFileName(folders[i])}..."));
            try
            {
                var summary = await _folderService.ScanAndIndexFolderAsync(folders[i], true, null, ct);
                totalIndexed += summary.IndexedCount;
            }
            catch { }
        }
        progress?.Report((1.0, totalIndexed > 0 ? $"Synced {totalIndexed} new/updated file(s)." : "All folders up to date."));
        if (totalIndexed > 0) FolderSynced?.Invoke($"Synced {totalIndexed} new/updated file(s).");
        return totalIndexed;
    }

    private void OnFileEvent(string fullPath, string folderRoot)
    {
        if (!DocumentTextExtractor.IsSupported(fullPath)) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(800); // debounce file write completion
            if (!File.Exists(fullPath)) return;
            try
            {
                await _folderService.IndexSelectedFilesAsync([fullPath], folderRoot);
                FolderSynced?.Invoke($"Auto-indexed {Path.GetFileName(fullPath)}");
            }
            catch { }
        });
    }

    public void StopAll()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }

    public void Dispose() => StopAll();
}
