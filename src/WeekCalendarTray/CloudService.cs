using System.Net.Http;

namespace WeekCalendarTray;

internal sealed class CloudService : IDisposable
{
    private readonly CloudVault _vault;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<ConnectedAccount, CancellationToken, Task<(ConnectedAccount, string)>> _access;
    private volatile CloudState _state = new();
    private bool _ready;
    private int _scheduled;
    private long _next;
    internal CloudState State => _state;
    internal event Action? Changed;
    internal event Action? Refreshed;

    internal CloudService(CloudVault? vault = null, HttpMessageHandler? handler = null,
        Func<ConnectedAccount, CancellationToken, Task<(ConnectedAccount, string)>>? access = null)
    {
        _vault = vault ?? new(CloudVault.DefaultPath);
        _access = access ?? CloudIdentity.AccessAsync;
        _http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
    }

    private readonly SemaphoreSlim _network = new(1, 1);

    // One network worker, but settings and durable local edits remain available
    // while a request is in flight. Merge responses into the current snapshot.
    private async Task Network(Func<Task> action)
    {
        await _network.WaitAsync(_stop.Token);
        try { await Run(action); }
        finally { _network.Release(); }
    }

    private async Task<T> OutsideGate<T>(Func<Task<T>> request)
    {
        _gate.Release();
        try { return await request(); }
        finally { await _gate.WaitAsync(); }
    }

    private async Task Run(Func<Task> action)
    {
        await _gate.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            if (!_ready)
            {
                _state = await _vault.LoadAsync().ConfigureAwait(false);
                _ready = true;
                if (_state.Accounts.Length != 0) Changed?.Invoke();
            }
            await action().ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    internal Task Load() => Task.Run(() => Run(() => Task.CompletedTask));

    private async Task Commit(CloudState state, bool redraw = true)
    {
        if (state.DefaultCalendar != null && !state.Sources.Any(x => x.Calendar.Key == state.DefaultCalendar &&
            x.Calendar is { Selected: true, Writable: true, Available: true })) state = state with { DefaultCalendar = null };
        await _vault.SaveAsync(state);
        _state = state;
        if (redraw) Changed?.Invoke();
        Refreshed?.Invoke();
    }

    private ConnectedAccount Account(string key) => _state.Accounts.Single(x => x.Key == key);
    private RemoteCalendar Calendar(string key) => _state.Sources.Single(x => x.Calendar.Key == key).Calendar;

    internal async Task Connect(Service service, string? reconnect, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        var fresh = await CloudIdentity.ConnectAsync(service, limit.Token);
        await Task.Run(() => Network(async () =>
        {
            limit.Token.ThrowIfCancellationRequested();
            var existing = _state.Accounts.SingleOrDefault(a => a.Provider == service && a.Subject == fresh.Subject);
            if (reconnect != null && existing?.Key != reconnect) throw new ReconnectRequired();
            await Commit(existing == null ? _state with { Accounts = [.. _state.Accounts, fresh] } :
                _state.Replace(existing with { Credential = fresh.Credential, Label = fresh.Label,
                    Reconnect = false, LastDiscovery = null, Failures = 0,
                    RetryAfter = existing.Throttled ? existing.RetryAfter : null }));
        }));
        await Sync(true);
    }

    internal Task Disconnect(string key) => Task.Run(() => Run(() =>
    {
        var account = Account(key);
        if (account.Calendars.Any(c => c.Changes.Length != 0)) throw new InvalidOperationException();
        return Commit(_state with
        {
            Accounts = _state.Accounts.Where(a => a.Key != key).ToArray(),
            DefaultCalendar = account.Calendars.Any(c => c.Key == _state.DefaultCalendar) ? null : _state.DefaultCalendar
        });
    }));

    internal Task Select(string key, bool visible, string? color) => Task.Run(() => Run(() =>
    {
        var c = Calendar(key);
        if (!visible && c.Changes.Length != 0) throw new InvalidOperationException();
        var changed = c with { Selected = visible, Color = color };
        if (!visible) changed = changed with { Events = [], LastSync = null, Cursor = null };
        return Commit(_state.Replace(changed) with
        { DefaultCalendar = !visible && _state.DefaultCalendar == key ? null : _state.DefaultCalendar });
    }));

    internal Task Default(string? key) => Task.Run(() => Run(() =>
    {
        if (key != null && Calendar(key) is not { Selected: true, Writable: true, Available: true })
            throw new InvalidOperationException();
        return Commit(_state with { DefaultCalendar = key }, false);
    }));

    internal Task Queue(string key, Change change) => Task.Run(() => Run(() =>
    {
        var c = Calendar(key);
        var item = change.Item;
        var before = change.Original;
        bool reply = change.Kind is ChangeKind.Accept or ChangeKind.Tentative or ChangeKind.Decline;
        if (!c.Writable || !c.Selected || !c.Available || item.ReadOnly || before?.ReadOnly == true ||
            (reply ? before?.Own != false : !item.Own || before?.Own == false) ||
            (before == null) != (change.Kind == ChangeKind.Create) ||
            (before != null && (string.IsNullOrEmpty(before.Revision) || before.Id != item.Id)) ||
            ((item.HasPeople || before?.HasPeople == true || reply) && !change.Confirmed) ||
            (item.Online && before?.Online != true && !c.Meetings) ||
            c.Pending(item.Id, item.Series))
            throw new InvalidOperationException();
        if (change.Kind is ChangeKind.Create or ChangeKind.Update)
            _ = CalendarWire.Write(change, _state.Sources.Single(x => x.Calendar.Key == key).Account.Provider == Service.Google);
        return Commit(_state.Replace(c with { Changes = [.. c.Changes, change] }));
    }));

    internal Task Discard(string key, string changeKey) => Task.Run(() => Run(() =>
    {
        var c = Calendar(key);
        if (c.Changes.Any(x => x.Key == changeKey && x.Status == Delivery.Sending)) throw new InvalidOperationException();
        return Commit(_state.Replace(c with { Changes = c.Changes.Where(x => x.Key != changeKey).ToArray() }));
    }));

    internal async Task<Appointment> Series(string key, string series)
    {
        Appointment? master = null;
        await Task.Run(() => Network(async () =>
        {
            var (a, c) = _state.Sources.Single(x => x.Calendar.Key == key);
            if (!c.Available || !c.Selected || a.Reconnect || a.Throttled && a.RetryAfter > DateTimeOffset.UtcNow)
                throw new InvalidOperationException();
            var api = await Authorize(a, _stop.Token);
            master = await OutsideGate(() => api.Find(c, series, _stop.Token));
            if (!Calendar(key).Selected) throw new InvalidOperationException();
        }));
        return master!;
    }

    private async Task<CloudApi> Authorize(ConnectedAccount a, CancellationToken ct)
    {
        var (updated, token) = await OutsideGate(() => _access(a, ct));
        var current = Account(a.Key);
        if (!current.Credential.SequenceEqual(updated.Credential))
            await Commit(_state.Replace(current with { Credential = updated.Credential }), false);
        return new(_http, a.Provider, token);
    }

    private int _again;

    internal void Refresh(bool force = false)
    {
        if (!force && Environment.TickCount64 < Interlocked.Read(ref _next)) return;
        if (force) Interlocked.Exchange(ref _again, 1);
        if (Interlocked.Exchange(ref _scheduled, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await Sync(force: Interlocked.Exchange(ref _again, 0) != 0); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* A manual sync reports storage failures. */ }
            finally
            {
                Interlocked.Exchange(ref _scheduled, 0);
                if (Interlocked.Exchange(ref _again, 0) != 0 && !_stop.IsCancellationRequested) Refresh(true);
            }
        });
    }

    internal Task Sync(bool discover = false, bool force = false) => Task.Run(() => Network(async () =>
    {
        Interlocked.Exchange(ref _next, Environment.TickCount64 + 180000);
        foreach (var a in _state.Accounts)
        {
            if (!_state.Accounts.Any(x => x.Key == a.Key) || a.Reconnect ||
                (a.Throttled || !(force || discover)) && a.RetryAfter > DateTimeOffset.UtcNow) continue;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                var api = await Authorize(a, timeout.Token);
                if (discover || a.LastDiscovery == null || a.LastDiscovery < DateTimeOffset.UtcNow.AddHours(-6))
                    await Discover(api, Account(a.Key), timeout.Token);
                foreach (var c in Account(a.Key).Calendars.Where(c => c.Selected && c.Available))
                {
                    try
                    {
                        foreach (var change in c.Changes) await Deliver(api, c.Key, change, timeout.Token);
                        var current = Calendar(c.Key);
                        if (!current.Selected) continue;
                        var page = await OutsideGate(() => api.Pull(current, timeout.Token));
                        var latest = Calendar(c.Key);
                        if (!latest.Selected) continue;
                        var result = latest with { Events = page.Events, Cursor = page.Cursor,
                            Anchor = page.Anchor, LastSync = page.LastSync };
                        var redraw = current.Events.Length != result.Events.Length ||
                            !current.Events.Zip(result.Events).All(x => x.First.Id == x.Second.Id &&
                                x.First.Revision != null && x.First.Revision == x.Second.Revision);
                        await Commit(_state.Replace(result), redraw);
                    }
                    catch (ProviderError ex) when (ex.Code is 403 or 404)
                    {
                        var old = Calendar(c.Key);
                        await Commit(_state.Replace(old with { Available = false, Events = [], Cursor = null, LastSync = null }));
                    }
                }
                var currentAccount = Account(a.Key);
                if (currentAccount.Failures != 0)
                    await Commit(_state.Replace(currentAccount with { Failures = 0, RetryAfter = null, Throttled = false }), false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !_stop.IsCancellationRequested)
            {
                if (!_state.Accounts.Any(x => x.Key == a.Key)) continue;
                var current = Account(a.Key);
                var failures = Math.Min(8, current.Failures + 1);
                var delay = TimeSpan.FromSeconds(Math.Pow(2, failures) * 15 + Random.Shared.Next(15));
                if (ex is ProviderError { Wait: { } retry } && retry > delay) delay = retry;
                await Commit(_state.Replace(current with
                {
                    Reconnect = ex is ReconnectRequired, Failures = failures,
                    Throttled = ex is ProviderError { Code: 429 } or ProviderError { Wait: not null },
                    RetryAfter = DateTimeOffset.UtcNow + delay
                }), false);
            }
        }
    }));

    private async Task Discover(CloudApi api, ConnectedAccount a, CancellationToken ct)
    {
        var found = (await OutsideGate(() => api.Discover(ct))).ToDictionary(x => x.Id);
        a = Account(a.Key);
        var calendars = new List<RemoteCalendar>();
        foreach (var old in a.Calendars)
        {
            if (found.Remove(old.Id, out var item))
                calendars.Add(old with { Available = true, Name = item.Name, Writable = item.Writable,
                    Meetings = item.Meetings, Primary = item.Primary, Cursor = old.Primary == item.Primary ? old.Cursor : null });
            else if (old.Changes.Length != 0)
                calendars.Add(old with { Available = false, Events = [], Cursor = null, LastSync = null });
        }
        calendars.AddRange(found.Values);
        await Commit(_state.Replace(a with { Calendars = calendars.ToArray(), LastDiscovery = DateTimeOffset.UtcNow }),
            !calendars.SequenceEqual(a.Calendars));
    }

    private async Task Deliver(CloudApi api, string key, Change change, CancellationToken ct)
    {
        var c = Calendar(key);
        if (!c.Changes.Any(x => x.Key == change.Key)) return;
        Task Mark(Delivery? delivery)
        {
            var latest = Calendar(key);
            var changes = latest.Changes.Where(x => x.Key != change.Key).ToList();
            if (delivery != null) changes.Add(change with { Status = delivery.Value });
            return Commit(_state.Replace(latest with { Changes = changes.ToArray() }), delivery != Delivery.Sending);
        }

        if (change.Status == Delivery.Sending) { await Mark(Delivery.Uncertain); return; }
        if (change.Status != Delivery.Pending) return;
        if (!c.Writable) { await Mark(Delivery.Failed); return; }
        if (change.Original is { } original)
        {
            try
            {
                var remote = await OutsideGate(() => api.Find(c, original.Id, ct));
                if (!Calendar(key).Changes.Any(x => x.Key == change.Key)) return;
                if (remote.Revision != original.Revision || remote.Own != original.Own || remote.ReadOnly)
                { await Mark(Delivery.Conflict); return; }
            }
            catch (ProviderError ex) when (ex.Code is 403 or 404 or 410)
            {
                if (Calendar(key).Changes.Any(x => x.Key == change.Key))
                    await Mark(ex.Code == 403 ? Delivery.Failed : Delivery.Conflict);
                return;
            }
        }
        // Persist before the request. A crash or timeout after dispatch must never
        // cause an automatic second invitation or replay of an uncertain mutation.
        await Mark(Delivery.Sending);
        try { await OutsideGate(async () => { await api.Apply(c, change, ct); return true; }); }
        catch (ProviderError ex) when (ex.Code == 429) { await Mark(Delivery.Pending); throw; }
        catch (ReconnectRequired) { await Mark(Delivery.Pending); throw; }
        catch (ProviderError ex) when (ex.Code is >= 400 and < 500 and not 408)
        {
            await Mark(ex.Code is 404 or 409 or 410 or 412 ? Delivery.Conflict : Delivery.Failed);
            return;
        }
        catch { await Mark(Delivery.Uncertain); throw; }
        await Mark(null);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
