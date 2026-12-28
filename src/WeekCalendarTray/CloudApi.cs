using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace WeekCalendarTray;

internal sealed class ProviderError(int code, TimeSpan? wait = null) : Exception
{
    internal int Code => code;
    internal TimeSpan? Wait => wait;
}

internal sealed class CloudApi(HttpClient http, Service provider, string token)
{
    private bool Google => provider == Service.Google;
    private const string Graph = "https://graph.microsoft.com/v1.0/me/";
    private const string Calendar = "https://www.googleapis.com/calendar/v3/";
    private static string Encode(string s) => Uri.EscapeDataString(s);
    private static string Segment(string id) =>
        id is "" or "." or ".." ? throw new InvalidDataException() : Encode(id);

    private string Root(RemoteCalendar c) =>
        (Google ? Calendar : Graph) + "calendars/" + Segment(c.Id) + "/";
    private string Events(RemoteCalendar c) => Root(c) + "events";
    private string One(RemoteCalendar c, string id) => Events(c) + "/" + Segment(id);

    private async Task<JsonNode> Send(string url, CancellationToken ct, HttpMethod? method = null,
        JsonObject? data = null, string? revision = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo != "" || uri.Fragment != "" ||
            (Google ? uri.Host != "www.googleapis.com" || !uri.AbsolutePath.StartsWith("/calendar/v3/")
                : uri.Host != "graph.microsoft.com" || !uri.AbsolutePath.StartsWith("/v1.0/")))
            throw new InvalidDataException();
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!Google) request.Headers.Add("Prefer", "outlook.body-content-type=\"text\", odata.maxpagesize=250");
        if (revision != null)
        {
            if (!EntityTagHeaderValue.TryParse(revision, out var etag) || etag.Tag == "*")
                throw new ProviderError(412);
            request.Headers.IfMatch.Add(etag);
        }
        if (data != null) request.Content = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            var retry = response.Headers.RetryAfter;
            if (code == 401) throw new ReconnectRequired();
            if (Google && code == 403)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                if (error.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase) ||
                    error.Contains("quotaExceeded", StringComparison.OrdinalIgnoreCase)) code = 429;
            }
            throw new ProviderError(code, retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow));
        }
        var body = await response.Content.ReadAsByteArrayAsync(ct);
        return body.Length == 0 ? new JsonObject() : JsonNode.Parse(body) ?? throw new InvalidDataException();
    }

    private string? Next(string url, JsonNode page)
    {
        if (!Google) return page.S("@odata.nextLink");
        return page.S("nextPageToken") is { } next ? url + "&pageToken=" + Encode(next) : null;
    }

    internal async Task<RemoteCalendar[]> Discover(CancellationToken ct)
    {
        string url = Google ? Calendar + "users/me/calendarList?minAccessRole=reader&maxResults=250" :
            Graph + "calendars?$top=100";
        var calendars = new Dictionary<string, RemoteCalendar>();
        string? next = url;
        for (int i = 0; next != null; i++)
        {
            if (i >= 100) throw new InvalidDataException();
            var page = await Send(next, ct);
            foreach (var n in page.Rows(Google ? "items" : "value"))
            {
                var id = n.S("id") ?? throw new InvalidDataException();
                var name = n.S("summaryOverride") ?? n.S(Google ? "summary" : "name") ?? "Calendar";
                bool write = Google ? n.S("accessRole") is "owner" or "writer" : n.B("canEdit");
                bool primary = n.B(Google ? "primary" : "isDefaultCalendar");
                bool meetings = Google
                    ? n["conferenceProperties"].Rows("allowedConferenceSolutionTypes").Any(v => v.ToString() == "hangoutsMeet")
                    : n.Rows("allowedOnlineMeetingProviders").Any(v => v.ToString() == "teamsForBusiness");
                calendars[id] = new(id, name, write, primary, meetings) { Color = n.S(Google ? "backgroundColor" : "hexColor") is { Length: 7 } color ? color : null };
            }
            next = Next(url, page);
        }
        return calendars.Values.ToArray();
    }

    internal async Task<RemoteCalendar> Pull(RemoteCalendar c, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var anchor = new DateOnly(today.Year, today.Month, 1);
        var cursor = c.Anchor == anchor ? c.Cursor : null;
        var start = anchor.AddDays(-31).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = anchor.AddDays(220).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var from = Encode(start.ToString("O", CultureInfo.InvariantCulture));
        var to = Encode(end.ToString("O", CultureInfo.InvariantCulture));
        var dates = "?startDateTime=" + from + "&endDateTime=" + to;
        string url = Google
            ? Events(c) + "?singleEvents=true&showDeleted=true&maxResults=250" +
                (cursor == null ? "&timeMin=" + from + "&timeMax=" + to : "&syncToken=" + Encode(cursor))
            : c.Primary ? cursor ?? Graph + "calendarView/delta" + dates
                : Root(c) + "calendarView" + dates;
        var events = cursor == null ? new Dictionary<string, Appointment>() : c.Events.ToDictionary(x => x.Id);
        string? next = url;
        string? result = null;
        try
        {
            for (int i = 0; next != null; i++)
            {
                if (i >= 200 || events.Count > 50000) throw new InvalidDataException();
                var page = await Send(next, ct);
                if (!Google && page["value"] == null) throw new InvalidDataException();
                foreach (var n in page.Rows(Google ? "items" : "value"))
                {
                    var id = n.S("id") ?? throw new InvalidDataException();
                    if ((!Google && n.S("type") == "seriesMaster") || n["@removed"] != null || n.B("isCancelled") || n.S("status") == "cancelled")
                    { events.Remove(id); continue; }
                    var ev = CalendarWire.Read(n, Google);
                    if (ev.End > start && ev.Start < end) events[id] = ev;
                    else events.Remove(id);
                }
                next = Next(url, page);
                result = page.S(Google ? "nextSyncToken" : "@odata.deltaLink");
            }
        }
        catch (ProviderError ex) when (cursor != null && ex.Code == 410)
        {
            return await Pull(c with { Cursor = null }, ct);
        }
        if ((Google || c.Primary) && string.IsNullOrEmpty(result)) throw new InvalidDataException();
        return c with { Anchor = anchor, Events = events.Values.ToArray(), Cursor = result, LastSync = DateTimeOffset.UtcNow };
    }

    internal async Task<Appointment> Find(RemoteCalendar c, string id, CancellationToken ct)
        => CalendarWire.Read(await Send(One(c, id), ct), Google);

    internal async Task Apply(RemoteCalendar c, Change change, CancellationToken ct)
    {
        var item = change.Item;
        var original = change.Original;
        bool reply = change.Kind is ChangeKind.Accept or ChangeKind.Tentative or ChangeKind.Decline;
        bool notify = item.HasPeople || original?.HasPeople == true || reply;
        if (!c.Writable || !c.Available || (notify && !change.Confirmed) || item.ReadOnly ||
            (reply ? original?.Own != false : original?.Own == false)) throw new ProviderError(403);
        if (original != null && (string.IsNullOrEmpty(original.Revision) || original.Id != item.Id))
            throw new ProviderError(412);
        var url = One(c, item.Id);
        var revision = original?.Revision;
        if (reply)
        {
            if (Google)
            {
                var state = change.Kind == ChangeKind.Accept ? "accepted" :
                    change.Kind == ChangeKind.Decline ? "declined" : "tentative";
                var attendee = new JsonObject { ["email"] = original!.Self ?? throw new ProviderError(403),
                    ["responseStatus"] = state };
                await Send(url + "?sendUpdates=all", ct, HttpMethod.Patch,
                    new JsonObject { ["attendeesOmitted"] = true, ["attendees"] = new JsonArray(attendee) }, revision);
            }
            else
            {
                var action = change.Kind == ChangeKind.Accept ? "/accept" :
                    change.Kind == ChangeKind.Decline ? "/decline" : "/tentativelyAccept";
                await Send(url + action, ct, HttpMethod.Post, new JsonObject { ["sendResponse"] = true });
            }
            return;
        }
        var query = Google ? "?sendUpdates=" + (notify ? "all" : "none") : "";
        if (change.Kind == ChangeKind.Delete)
        {
            await Send(url + query, ct, HttpMethod.Delete, revision: revision);
            return;
        }
        var create = change.Kind == ChangeKind.Create;
        var payload = CalendarWire.Write(change, Google);
        if (Google) query += "&conferenceDataVersion=1";
        if (payload.Count != 0)
            await Send((create ? Events(c) : url) + query, ct, create ? HttpMethod.Post : HttpMethod.Patch, payload, revision);
    }
}
