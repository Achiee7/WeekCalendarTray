using System.Net.Http;
using WeekCalendarTray.Core;

namespace WeekCalendarTray;

internal sealed class CalendarSyncCoordinator : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private Task<SyncResult>? _activeSync;
    private int _settingsVersion;
    private int _activeVersion;
    private bool _disposed;

    internal CloudService Cloud { get; } = new();

    public CalendarSyncCoordinator(HttpMessageHandler? handler = null)
    {
        Cloud.Changed += () => EventsChanged?.Invoke(this, EventArgs.Empty);
        _httpClient = new HttpClient(handler ?? new HttpClientHandler())
        {
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = 32 * 1024 * 1024
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"WeekCalendarTray/{typeof(CalendarSyncCoordinator).Assembly.GetName().Version!.ToString(3)}");
    }

    public event EventHandler? EventsChanged;

    public event EventHandler? SettingsChanged;

    public SyncSettingsStore SettingsStore { get; } = new();

    public void NotifySettingsChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _settingsVersion++;
            // An obsolete feed must not hold up an explicit sync with the new URLs.
            if (_activeSync is { IsCompleted: false }) _httpClient.CancelPendingRequests();
        }
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<SyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<SyncResult>(cancellationToken);
            var previous = _activeSync;
            var version = _settingsVersion;
            if (previous is { IsCompleted: false } && _activeVersion == version)
                return previous.WaitAsync(cancellationToken);

            // Never parse feeds, sort event lists or flush cache files on the UI thread.
            _activeVersion = version;
            _activeSync = Task.Run(async () =>
            {
                if (previous is { IsCompleted: false })
                    await ((Task)previous).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                return await RunSyncAsync(version, _lifetime.Token);
            });
            // A caller can stop waiting without cancelling the shared sync.
            return _activeSync.WaitAsync(cancellationToken);
        }
    }

    private async Task<SyncResult> RunSyncAsync(int version, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var settings = await SettingsStore.LoadAsync();
        var enabled = settings.Subscriptions
            .Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Url))
            .ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
        var cache = await CalendarEventCache.LoadAsync();
        var result = new SyncResult();
        var today = DateTime.Today;
        var start = today.AddDays(-settings.SyncPastDays);
        var end = today.AddDays(settings.SyncFutureDays + 1);
        var client = new IcalCalendarClient(_httpClient);
        var updated = new List<CalendarEvent>();

        foreach (var subscription in enabled.Values)
        {
            token.ThrowIfCancellationRequested();
            if (version != Volatile.Read(ref _settingsVersion)) return SettingsChangedResult();
            try
            {
                var events = await client.FetchEventsAsync(subscription, start, end, token);
                updated.AddRange(events);
                result.Events += events.Count;
                result.Calendars++;
                result.Messages.Add($"{subscription.Name}: {events.Count} events.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) when (version != Volatile.Read(ref _settingsVersion))
            {
                return SettingsChangedResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppDiagnostics.Log("Fetch calendar feed", ex);
                result.HasErrors = true;
                result.Messages.Add($"{subscription.Name}: sync failed, previous events kept.");
                updated.AddRange(cache.Events.Where(item =>
                    string.Equals(item.SourceId, subscription.Id, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (version != Volatile.Read(ref _settingsVersion)) return SettingsChangedResult();
        try
        {
            await Cloud.Sync(discover: true);
            var accounts = Cloud.State.Accounts;
            if (accounts.Length != 0)
            {
                var calendars = Cloud.State.Sources.Where(x => x.Calendar.Selected).ToArray();
                var pending = calendars.Sum(x => x.Calendar.Changes.Length);
                var errors = accounts.Any(x => x.Failures > 0) || calendars.Any(x => !x.Calendar.Available);
                result.HasErrors |= errors;
                result.Messages.Add(errors ? "Check account status in Settings." :
                    $"{calendars.Length} connected calendar(s) synced.");
                if (pending != 0) result.Messages.Add($"{pending} queued changes. Review in Settings.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !token.IsCancellationRequested)
        {
            result.HasErrors = true;
            result.Messages.Add("Connected calendar storage unavailable.");
        }
        if (enabled.Count == 0 && Cloud.State.Accounts.Length == 0 && !result.HasErrors)
        {
            result.NoSubscriptions = true;
            result.Messages.Add("No calendar links. Open Settings and add an iCal/ICS URL.");
        }

        token.ThrowIfCancellationRequested();
        updated = updated.OrderBy(item => item.Start)
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!cache.Events.SequenceEqual(updated))
        {
            cache.Events = updated;
            if (result.Calendars > 0) cache.LastIcalSyncUtc = DateTimeOffset.UtcNow;
            token.ThrowIfCancellationRequested();
            await cache.SaveAsync();
            token.ThrowIfCancellationRequested();
            if (version == Volatile.Read(ref _settingsVersion))
                EventsChanged?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    private static SyncResult SettingsChangedResult() => new()
    {
        Messages = { "Settings changed during sync. Use Sync now to refresh." }
    };

    public void Dispose()
    {
        Task? pending;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            pending = _activeSync;
        }
        _lifetime.Cancel();
        Cloud.Dispose();
        // WPF exit cannot block waiting for a network request or an atomic save.
        if (pending is { IsCompleted: false })
            _ = pending.ContinueWith(_ => DisposeResources(), TaskScheduler.Default);
        else DisposeResources();
    }

    private void DisposeResources()
    {
        _httpClient.Dispose();
        _lifetime.Dispose();
    }
}
