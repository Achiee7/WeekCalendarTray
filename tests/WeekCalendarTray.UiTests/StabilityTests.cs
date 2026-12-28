using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using WeekCalendarTray.Core;

namespace WeekCalendarTray.UiTests;

internal static class StabilityTests
{
    public static async Task RunAsync()
    {
        var original = AppPaths.TestDataDirectory ?? throw new InvalidOperationException("Test data must be isolated.");
        AppPaths.TestDataDirectory = Path.Combine(original, "stability");
        try
        {
#if !STORE
            Program.Assert(StartupManager.IsCalendarCommand("\"C:\\Calendar App\\WeekCalendarTray.exe\"")
                && StartupManager.IsCalendarCommand("\"\\\\server\\share\\WeekCalendarTray.exe\"")
                && !StartupManager.IsCalendarCommand("\"C:\\Other.exe\" \"C:\\WeekCalendarTray.exe\"")
                && !StartupManager.IsCalendarCommand("\"C:\\Calendar App\\Other.exe\"")
                && !StartupManager.IsCalendarCommand(null), "startup command validation failed");
#endif

            var store = new SyncSettingsStore();
            var settings = new SyncSettings
            {
                Subscriptions = [new IcalSubscription { Id = "feed", Name = "Synthetic", Url = "https://example.invalid/test.ics" }]
            };
            await Task.WhenAll(store.SavePreferencesAsync(settings), store.SavePopupSizeAsync(620, 740));
            settings = await store.LoadAsync();
            Program.Assert(settings.PopupWidth == 620 && settings.PopupHeight == 740 && settings.Subscriptions.Count == 1,
                "concurrent resize and settings save lost data");

            await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
                LocalCalendarEventStore.UpdateAsync(local =>
                {
                    local.Add(new LocalCalendarEvent { Title = $"Local {index}" });
                    return true;
                })));
            Program.Assert((await LocalCalendarEventStore.LoadAsync()).Events.Count == 4,
                "concurrent local event updates lost entries");

            await TestSyncAsync(settings, store);
            TestMonth(settings);
            AppDiagnostics.Log("Synthetic failure", new FileNotFoundException("PRIVATE-SENTINEL"));
            var log = Path.Combine(AppPaths.TestDataDirectory, "WeekCalendarTray", "Logs", "diagnostics.log");
            var data = await File.ReadAllTextAsync(log);
            Program.Assert(data.Contains("Synthetic failure") && !data.Contains("PRIVATE-SENTINEL"),
                "exception metadata missing or private message logged");
            AppPaths.TestDataDirectory = "bad\0path";
            AppDiagnostics.Log("Unavailable path", new IOException());
            Console.WriteLine("Diagnostics, shutdown, sync failure and concurrent settings checks passed.");
        }
        finally { AppPaths.TestDataDirectory = original; }
    }

    private static async Task TestSyncAsync(SyncSettings settings, SyncSettingsStore store)
    {
        var handler = new FeedHandler();
        using var sync = new CalendarSyncCoordinator(handler);
        var notifications = 0;
        sync.EventsChanged += (_, _) => notifications++;

        var first = await sync.SyncAsync();
        Program.Assert(first.Events == 1 && notifications == 1, "initial sync did not update the cache");
        await sync.SyncAsync();
        Program.Assert(notifications == 1 && !File.Exists(AppPaths.EventCachePath + ".bak"),
            "identical sync rewrote the cache or refreshed views");
        handler.Fail = true;
        var failed = await sync.SyncAsync();
        Program.Assert(failed.HasErrors && notifications == 1 && (await CalendarEventCache.LoadAsync()).Events.Count == 1,
            "network failure erased cached appointments");
        settings.Subscriptions[0].IsEnabled = false;
        await store.SaveAsync(settings);
        sync.NotifySettingsChanged();
        Program.Assert((await sync.SyncAsync()).NoSubscriptions && notifications == 2
            && (await CalendarEventCache.LoadAsync()).Events.Count == 0, "disabled feed retained stale data");

        settings.Subscriptions[0].IsEnabled = true;
        await store.SaveAsync(settings);
        sync.NotifySettingsChanged();
        handler.Wait = true;
        using var caller = new CancellationTokenSource();
        var firstWait = sync.SyncAsync(caller.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var shared = sync.SyncAsync();
        caller.Cancel();
        try
        {
            await firstWait;
            throw new Exception("cancelled caller did not exit");
        }
        catch (OperationCanceledException) { }
        Program.Assert(!shared.IsCompleted, "a caller cancelled another caller's sync");
        handler.Wait = false;
        handler.Fail = false;
        sync.NotifySettingsChanged();
        var next = await sync.SyncAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await shared;
        Program.Assert(next.Events == 1 && notifications == 3, "new settings waited for an obsolete request");

        handler.Wait = true;
        handler.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = sync.SyncAsync();
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        sync.Dispose();
        try
        {
            await request.WaitAsync(TimeSpan.FromSeconds(5));
            throw new Exception("in-flight sync survived shutdown");
        }
        catch (OperationCanceledException) { }
        await handler.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Program.Assert(notifications == 3, "sync raised an event after disposal");
    }

    private static void TestMonth(SyncSettings settings)
    {
        var first = new DateOnly(2026, 3, 23);
        var cache = new CalendarEventCache();
        var local = new LocalCalendarEventStore();
        for (var index = 0; index < 5000; index++)
            cache.Events.Add(Program.CreateEvent("feed", $"Fixture {index}", first.AddDays(index % 210), index % 20));
        var overnight = Program.CreateEvent("feed", "Overnight", first, 23);
        cache.Events.Add(overnight with { End = overnight.Start.AddHours(2) });
        local.Add(new LocalCalendarEvent { Title = "Local", Start = overnight.Start, End = overnight.End });
        var timer = Stopwatch.StartNew();
        var expected = Enumerable.Range(0, 42).Select(offset =>
            cache.Events.Count(item => item.OccursOn(first.AddDays(offset)))).ToArray();
        var scan = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var month = new CalendarMonthEvents(first, settings, cache, local);
        var indexed = timer.Elapsed.TotalMilliseconds;
        for (var i = 0; i < expected.Length; i++)
            Program.Assert(month.ForDay(first.AddDays(i)).Count == expected[i] + (i == 0 ? 1 : 0),
                "month index disagreed with the date predicate");
        Program.Assert(month.ForWeek(first).Count(item => item.Title == "Overnight") == 1,
            "overnight event duplicated in week view");
        settings.Subscriptions[0].IsEnabled = false;
        var hidden = new CalendarMonthEvents(first, settings, cache, local);
        Program.Assert(hidden.ForDay(first).Single().Title == "Local", "disabled source leaked into the day view");
        Console.WriteLine($"5,001 synthetic events: 42 scans {scan:0.##} ms, month index {indexed:0.##} ms.");
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public bool Wait { get; set; }
        public bool Fail { get; set; }
        public TaskCompletionSource Started { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Wait)
            {
                Started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            if (Fail) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var today = DateTime.Today.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            return new HttpResponseMessage
            {
                Content = new StringContent($"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:test\r\n" +
                    $"DTSTART;VALUE=DATE:{today}\r\nSUMMARY:Fixture\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n")
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed.TrySetResult();
            base.Dispose(disposing);
        }
    }
}
