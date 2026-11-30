using System.Collections.Concurrent;
using MRA.Core.Models;

namespace MRA.Core.Background;

public interface IBackgroundActivityManager
{
    event Action? ActivitiesChanged;
    IReadOnlyList<BackgroundActivityItem> GetActivities();
    int ActiveCount { get; }

    /// <summary>
    /// Schedules a concurrent background activity with live progress and cancellation support.
    /// Multiple activities run concurrently (throttled for mobile/desktop responsiveness).
    /// </summary>
    Task<T> EnqueueAsync<T>(
        string title,
        string category,
        Func<IProgress<(double Progress, string Message)>, CancellationToken, Task<T>> work,
        CancellationToken externalCt = default);

    bool Cancel(string activityId);
    void ClearFinished();
}

public sealed class BackgroundActivityManager : IBackgroundActivityManager, IDisposable
{
    private readonly ConcurrentDictionary<string, BackgroundActivityItem> _items = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new();
    private readonly SemaphoreSlim _concurrencyGate;

    public event Action? ActivitiesChanged;

    public BackgroundActivityManager(int maxConcurrency = 4)
    {
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
    }

    public int ActiveCount => _items.Values.Count(a => a.IsActive);

    public IReadOnlyList<BackgroundActivityItem> GetActivities() =>
        _items.Values.OrderByDescending(a => a.CreatedUtc).ToList();

    public Task<T> EnqueueAsync<T>(
        string title,
        string category,
        Func<IProgress<(double Progress, string Message)>, CancellationToken, Task<T>> work,
        CancellationToken externalCt = default)
    {
        var item = new BackgroundActivityItem
        {
            Title = title,
            Category = category,
            Status = BackgroundActivityStatus.Queued,
            Progress = -1,
            StatusMessage = "Queued"
        };

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _items[item.Id] = item;
        _tokens[item.Id] = linkedCts;
        Notify();

        return Task.Run(async () =>
        {
            var acquired = false;
            try
            {
                await _concurrencyGate.WaitAsync(linkedCts.Token);
                acquired = true;

                item.Status = BackgroundActivityStatus.Running;
                item.StatusMessage = "Running...";
                Notify();

                var progress = new Progress<(double Progress, string Message)>(update =>
                {
                    item.Progress = update.Progress;
                    if (!string.IsNullOrWhiteSpace(update.Message))
                        item.StatusMessage = update.Message;
                    Notify();
                });

                var result = await work(progress, linkedCts.Token);

                item.Status = BackgroundActivityStatus.Completed;
                item.Progress = 1.0;
                item.StatusMessage = "Completed";
                item.CompletedUtc = DateTime.UtcNow;
                Notify();
                return result;
            }
            catch (OperationCanceledException)
            {
                item.Status = BackgroundActivityStatus.Cancelled;
                item.StatusMessage = "Cancelled";
                item.CompletedUtc = DateTime.UtcNow;
                Notify();
                throw;
            }
            catch (Exception ex)
            {
                item.Status = BackgroundActivityStatus.Failed;
                item.ErrorMessage = ex.Message;
                item.StatusMessage = $"Failed: {ex.Message}";
                item.CompletedUtc = DateTime.UtcNow;
                Notify();
                throw;
            }
            finally
            {
                if (acquired) _concurrencyGate.Release();
                if (_tokens.TryRemove(item.Id, out var cts))
                    cts.Dispose();
            }
        }, CancellationToken.None);
    }

    public bool Cancel(string activityId)
    {
        if (_tokens.TryGetValue(activityId, out var cts))
        {
            try { cts.Cancel(); return true; }
            catch { return false; }
        }
        return false;
    }

    public void ClearFinished()
    {
        foreach (var kv in _items.Where(kv => !kv.Value.IsActive).ToList())
            _items.TryRemove(kv.Key, out _);
        Notify();
    }

    private void Notify() => ActivitiesChanged?.Invoke();

    public void Dispose()
    {
        foreach (var cts in _tokens.Values) cts.Dispose();
        _concurrencyGate.Dispose();
    }
}
