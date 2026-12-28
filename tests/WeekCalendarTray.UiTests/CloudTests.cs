using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace WeekCalendarTray.UiTests;

internal static class CloudTests
{
    private static void Check(bool success, string reason)
    {
        if (!success) throw new InvalidOperationException(reason);
    }

    private sealed class Script(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Check(request.Headers.Authorization?.Scheme == "Bearer", "Missing token");
            return respond(request).WaitAsync(ct);
        }
    }

    private static HttpResponseMessage Reply(string json, int code = 200) =>
        new((HttpStatusCode)code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static Appointment Sample() => new()
    {
        Id = Guid.NewGuid().ToString("N"), Title = "synthetic-only-sentinel",
        Start = new DateTimeOffset(DateTime.Today.AddHours(11)), End = new DateTimeOffset(DateTime.Today.AddHours(12))
    };

    private static ConnectedAccount Account(Service provider, params RemoteCalendar[] calendars) =>
        new(provider, Guid.NewGuid().ToString(), "Test", [1, 2, 3])
        { LastDiscovery = DateTimeOffset.UtcNow, Calendars = calendars };

    private static RemoteCalendar Calendar(string key = "test") =>
        new(key, "Synthetic", true, true, true) { Selected = true };

    internal static void Editor()
    {
        var calendar = Calendar();
        var state = new CloudState { Accounts = [Account(Service.Google, calendar), Account(Service.Microsoft, Calendar())],
            DefaultCalendar = calendar.Key };
        var editor = new AddEventWindow(DateOnly.FromDateTime(DateTime.Today), state);
        Check(editor.Target == calendar.Key && ((ComboBox)editor.FindName("Destination")).Items.Count == 3,
            "Default and multiple calendar selection");
        Check(((FrameworkElement)editor.FindName("RemoteFields")).Visibility == Visibility.Visible, "Hidden options");
        editor.Show();
        editor.UpdateLayout();
        Check(editor.Destination.Template != null && editor.Frequency.Template != null, "Missing editor templates");
        editor.TitleTextBox.Text = "Synthetic";
        editor.EndDateTextBox.Text = DateTime.Today.AddDays(-1).ToString("d");
        editor.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(editor.Mutation == null && editor.StatusText.Text.Length != 0, "Invalid date accepted");
        editor.Close();
        var invite = new AddEventWindow(DateOnly.FromDateTime(DateTime.Today), state, calendar.Key,
            Sample() with { Own = false, Self = "test@example.invalid" });
        Check(!invite.Fields.IsEnabled && invite.Responses.Visibility == Visibility.Visible, "Invitation access");
        invite.Close();
    }

    internal static async Task Run()
    {
        var time = Stopwatch.StartNew();
        var item = Sample();
        var create = new Change(ChangeKind.Create, item with
        { Online = true, Repeats = Repeat.Weekly, Count = 5, Guests = ["guest@example.invalid"], Reminder = 15 }, null, true);
        var google = CalendarWire.Write(create, true);
        var graph = CalendarWire.Write(create, false);
        Check(google.S("id") == item.Id && google["recurrence"]![0]!.ToString() == "RRULE:FREQ=WEEKLY;COUNT=5" &&
            google["conferenceData"] != null && graph.S("transactionId") == item.Id &&
            graph["recurrence"]!["pattern"].S("type") == "weekly" && graph.B("isOnlineMeeting"), "Recurring payloads");
        var dst = CalendarWire.Read(JsonNode.Parse("""
            {"id":"dst","start":{"dateTime":"2026-03-29T01:30:00+01:00"},"end":{"dateTime":"2026-03-29T03:30:00+02:00"}}
            """)!, true);
        Check(dst.End - dst.Start == TimeSpan.FromHours(1), "DST offsets");
        var all = CalendarWire.Read(JsonNode.Parse("""
            {"id":"floating","isAllDay":true,"start":{"dateTime":"2026-10-24T00:00:00","timeZone":"UTC"},
             "end":{"dateTime":"2026-10-27T00:00:00","timeZone":"UTC"}}
            """)!, false);
        Check(all.AllDay && all.Start.Day == 24 && all.End.Day == 27, "Floating dates");
        var cal = Calendar();
        var first = CalendarWire.Write(new(ChangeKind.Create, item, null, false), true);
        first["etag"] = "\"r1\"";
        var script = new Script(req =>
        {
            var url = req.RequestUri!.Query;
            if (url.Contains("syncToken=expired")) return Task.FromResult(Reply("{}", 410));
            if (url.Contains("syncToken=initial"))
            {
                Check(!url.Contains("timeMin"), "Bounds repeated with sync token");
                return Task.FromResult(Reply($$"""{"items":[{"id":"{{item.Id}}","status":"cancelled"}],"nextSyncToken":"changed"}"""));
            }
            if (url.Contains("pageToken=more")) return Task.FromResult(Reply("""{"nextSyncToken":"initial"}"""));
            Check(url.Contains("timeMin"), "No initial bounds");
            return Task.FromResult(Reply($$"""{"items":[{{first}}],"nextPageToken":"more"}"""));
        });
        using var http = new HttpClient(script);
        var api = new CloudApi(http, Service.Google, "synthetic");
        var initial = await api.Pull(cal, default);
        Check(initial.Events.Length == 1 && initial.Cursor == "initial", "Google pagination");
        Check((await api.Pull(initial, default)).Events.Length == 0, "Google tombstone");
        Check((await api.Pull(initial with { Cursor = "expired" }, default)).Events.Length == 1 &&
            script.Calls == 6, "Expired cursor");
        var graphScript = new Script(req =>
        {
            if (req.RequestUri!.Query.Contains("changed"))
                return Task.FromResult(Reply("""{"value":[{"id":"old","@removed":{}}],"@odata.deltaLink":"https://graph.microsoft.com/v1.0/me/calendarView/delta?new"}"""));
            Check(req.RequestUri!.AbsolutePath.EndsWith("/calendarView/delta"), "Graph routing");
            return Task.FromResult(Reply("""{"value":[{"type":"seriesMaster","id":"master"}],"@odata.deltaLink":"https://graph.microsoft.com/v1.0/me/calendarView/delta?changed"}"""));
        });
        using var graphHttp = new HttpClient(graphScript);
        var outlook = new CloudApi(graphHttp, Service.Microsoft, "synthetic");
        var primary = await outlook.Pull(cal, default);
        Check(primary.Events.Length == 0 && primary.Cursor != null, "Master duplication");
        var delta = await outlook.Pull(primary with { Events = [item with { Id = "old" }] }, default);
        Check(delta.Events.Length == 0 && delta.Cursor != primary.Cursor, "Graph removed");
        try { await outlook.Pull(primary with { Cursor = "https://example.invalid/stolen" }, default); throw new Exception(); }
        catch (InvalidDataException) { Check(graphScript.Calls == 2, "Untrusted continuation"); }

        var path = Path.Combine(AppPaths.TestDataDirectory!, "synthetic.dpapi");
        var vault = new CloudVault(path);
        await vault.SaveAsync(new() { Accounts = [Account(Service.Google, initial), Account(Service.Microsoft)] });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int posts = 0;
        var slow = new Script(async request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                posts++;
                throw new HttpRequestException("lost acknowledgement");
            }
            started.TrySetResult();
            await resume.Task;
            return Reply("""{"nextSyncToken":"later"}""");
        });
        static Task<(ConnectedAccount, string)> Access(ConnectedAccount a, CancellationToken ct) =>
            Task.FromResult((a, "synthetic"));
        using (var service = new CloudService(vault, slow, Access))
        {
            var sync = service.Sync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                await service.Queue(cal.Key, create with { Confirmed = false });
                throw new Exception("Unconfirmed invitations queued");
            }
            catch (InvalidOperationException) { }
            var queued = new Change(ChangeKind.Create, Sample(), null, false);
            await service.Queue(cal.Key, queued).WaitAsync(TimeSpan.FromSeconds(2));
            try { await service.Queue(cal.Key, queued); throw new Exception("Duplicate queued"); }
            catch (InvalidOperationException) { }
            resume.SetResult();
            await sync;
            Check(service.State.Project().Count() == 2 && service.State.Accounts.Length == 2, "Offline merge");
            Check(!Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)).Contains(item.Title), "Plaintext cache");
            await service.Sync();
            await service.Sync();
            Check(posts == 1, "Ambiguous delivery replayed");
        }
        var state = await vault.LoadAsync();
        Check(state.Sources.Single().Calendar.Changes.Single().Status == Delivery.Uncertain, "Lost outbox");
        var original = initial.Events.Single();
        var change = new Change(ChangeKind.Update, original with { Title = "edited" }, original, false);
        await vault.SaveAsync(new() { Accounts = [Account(Service.Google, initial with { Changes = [change] })] });
        var conflict = new Script(request =>
        {
            Check(request.Method == HttpMethod.Get, "Silent overwrite");
            first["etag"] = "\"r2\"";
            return Task.FromResult(Reply(request.RequestUri!.Query.Contains("syncToken") ?
                """{"nextSyncToken":"again"}""" : first.ToJsonString()));
        });
        using (var service = new CloudService(vault, conflict, Access))
        {
            await service.Sync();
            Check(service.State.Sources.Single().Calendar.Changes.Single().Status == Delivery.Conflict, "Conflict lost");
        }
        using (var service = new CloudService(vault, new Script(_ => Task.FromResult(Reply("{}", 401))), Access))
        {
            await service.Sync();
            Check(service.State.Accounts.Single().Reconnect && service.State.Project().Any(), "Revocation lost data");
        }
        var permission = new Script(request => Task.FromResult(Reply(
            request.RequestUri!.Query.Contains("syncToken") ? """{"nextSyncToken":"fresh"}""" : "{}",
            request.RequestUri.Query.Contains("syncToken") ? 200 : 403)));
        var pending = new CloudState { Accounts = [Account(Service.Google, initial with { Changes = [change] })] };
        await vault.SaveAsync(pending);
        using (var service = new CloudService(vault, permission, Access))
        {
            await service.Sync();
            var after = service.State.Sources.Single().Calendar;
            Check(after.Available && after.Events.Length == 1 && after.Changes.Single().Status == Delivery.Failed,
                "Event denial hid calendar");
        }
        var slowDown = new Script(_ =>
        {
            var response = Reply("{}", 429);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
            return Task.FromResult(response);
        });
        await vault.SaveAsync(pending);
        using (var service = new CloudService(vault, slowDown, Access))
        {
            await service.Sync();
            await service.Sync(force: true);
            Check(slowDown.Calls == 1 && service.State.Accounts.Single().RetryAfter > DateTimeOffset.UtcNow.AddMinutes(9),
                "Retry-After ignored");
        }
        await vault.SaveAsync(new() { Accounts = [Account(Service.Google, initial) with
            { RetryAfter = DateTimeOffset.UtcNow.AddMinutes(30), Failures = 5 }] });
        var restored = new Script(_ => Task.FromResult(Reply("""{"nextSyncToken":"connected"}""")));
        using (var service = new CloudService(vault, restored, Access))
        {
            await service.Sync(force: true);
            Check(restored.Calls == 1 && service.State.Accounts.Single().Failures == 0, "Restored network remained blocked");
        }
        var writes = new List<string>();
        var recorder = new Script(async request =>
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            writes.Add(request.Method.Method + " " + request.RequestUri!.PathAndQuery + " " +
                request.Headers.IfMatch.ToString() + " " + body);
            return Reply("{}");
        });
        using var recording = new HttpClient(recorder);
        var ms = new CloudApi(recording, Service.Microsoft, "synthetic");
        var g = new CloudApi(recording, Service.Google, "synthetic");
        foreach (var adapter in new[] { g, ms })
        {
            await adapter.Apply(cal, create, default);
            await adapter.Apply(cal, change, default);
            await adapter.Apply(cal, new(ChangeKind.Delete, original, original, false), default);
            var invitation = original with { Own = false, Self = "test@example.invalid" };
            await adapter.Apply(cal, new(ChangeKind.Tentative, invitation, invitation, true), default);
        }
        Check(writes.Count == 8 && writes[0].Contains("sendUpdates=all") && writes[1].StartsWith("PATCH") &&
            writes[1].Contains("r1") && writes[2].StartsWith("DELETE") && writes[3].Contains("attendeesOmitted") &&
            writes[4].Contains("transactionId") && writes[5].Contains("edited") &&
            writes[6].Contains("r1") && writes[7].Contains("/tentativelyAccept"), "Write request contract");
        var interrupted = initial with { Changes = [change with { Status = Delivery.Sending }] };
        await vault.SaveAsync(new() { Accounts = [Account(Service.Google, interrupted)] });
        using (var service = new CloudService(vault,
            new Script(_ => Task.FromResult(Reply("""{"nextSyncToken":"resumed"}"""))), Access))
        {
            await service.Sync();
            Check(service.State.Sources.Single().Calendar.Changes.Single().Status == Delivery.Uncertain, "Crash replay");
        }
        Console.WriteLine($"Synthetic Google and Graph paging, deltas, expiry, offline writes, conflicts and vault passed in {time.ElapsedMilliseconds} ms.");
    }
}
