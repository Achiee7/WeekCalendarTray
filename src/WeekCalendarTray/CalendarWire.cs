using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace WeekCalendarTray;

internal static class CalendarWire
{
    internal static string? S(this JsonNode? n, string key) => n?[key]?.GetValue<string>();
    internal static bool B(this JsonNode? n, string key) => n?[key]?.GetValue<bool>() == true;
    internal static IEnumerable<JsonNode> Rows(this JsonNode? n, string key) =>
        (n?[key]?.AsArray() ?? []).OfType<JsonNode>();

    internal static Appointment Read(JsonNode n, bool google)
    {
        bool day = google ? n["start"].S("date") != null : n.B("isAllDay");
        bool unknownZone = false;
        DateTimeOffset Stamp(JsonNode value)
        {
            var raw = value.S("date") ?? value.S("dateTime") ?? throw new InvalidDataException();
            if (day) return new DateTimeOffset(DateTime.ParseExact(raw[..10], "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None), TimeSpan.Zero);
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var clock)
                && clock.Kind == DateTimeKind.Unspecified && value.S("timeZone") is { } zone)
            {
                if (TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var tz) && !tz.IsInvalidTime(clock))
                    return TimeZoneInfo.ConvertTimeToUtc(clock, tz);
                // Keep an unreadable provider clock visible, but prohibit edits to inferred instants.
                unknownZone = true;
                return new DateTimeOffset(clock, TimeSpan.Zero);
            }
            return DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        }

        string? Address(JsonNode? v) => google ? v.S("email") : v?["emailAddress"].S("address");
        var guests = n.Rows("attendees").ToList();
        var self = guests.FirstOrDefault(x => x.B("self"));
        bool own = google ? n["organizer"].B("self") || n["organizer"] == null : n.B("isOrganizer");
        var organizer = Address(n["organizer"]);
        var recur = n["recurrence"];
        var series = n.S(google ? "recurringEventId" : "seriesMasterId");
        var repeat = recur == null ? Repeat.None : Repeat.Custom;
        int? count = null;
        if (recur != null && !google)
        {
            var pattern = recur["pattern"].S("type");
            repeat = pattern switch
            {
                "daily" => Repeat.Daily, "weekly" => Repeat.Weekly, "absoluteMonthly" => Repeat.Monthly,
                "absoluteYearly" => Repeat.Yearly, _ => Repeat.Custom
            };
            count = recur["range"]?["numberOfOccurrences"]?.GetValue<int>();
            if (count is null or <= 0 or > 999 || recur["pattern"]?["interval"]?.GetValue<int>() != 1
                || recur["pattern"].Rows("daysOfWeek").Count() > 1) repeat = Repeat.Custom;
        }
        if (google && recur != null && recur.AsArray().Count == 1)
        {
            var rule = recur[0]?.ToString()?.Split(';');
            if (rule?.Length == 2 && rule[0].StartsWith("RRULE:FREQ=") &&
                Enum.TryParse<Repeat>(rule[0][11..], true, out var freq) &&
                rule[1].StartsWith("COUNT=") && int.TryParse(rule[1][6..], out int total))
            { count = total; repeat = freq; }
        }
        var reminder = google
            ? n["reminders"].Rows("overrides").FirstOrDefault(x => x.S("method") == "popup")?["minutes"]?.GetValue<int>()
            : n.B("isReminderOn") ? n["reminderMinutesBeforeStart"]?.GetValue<int>() : null;
        return new()
        {
            Id = n.S("id") ?? throw new InvalidDataException(), Revision = n.S(google ? "etag" : "@odata.etag"),
            Start = Stamp(n["start"]!), End = Stamp(n["end"]!), AllDay = day,
            Title = n.S(google ? "summary" : "subject") ?? "",
            Description = google ? n.S("description") : n["body"].S("content"),
            Place = google ? n.S("location") : n["location"].S("displayName"),
            Link = n.S(google ? "htmlLink" : "webLink"),
            Join = google ? n.S("hangoutLink") ?? n["conferenceData"].Rows("entryPoints")
                .FirstOrDefault(x => x.S("entryPointType") == "video").S("uri") : n["onlineMeeting"].S("joinUrl"),
            Online = google ? n["conferenceData"] != null : n.B("isOnlineMeeting"),
            Own = own, Organizer = organizer, Self = Address(self),
            Reply = google ? self.S("responseStatus") : n["responseStatus"].S("response"),
            Guests = guests.Select(Address).OfType<string>()
                .Where(x => !string.Equals(x, organizer, StringComparison.OrdinalIgnoreCase)).ToArray(),
            HiddenGuests = n.B("attendeesOmitted") || guests.Any(x => Address(x) == null),
            Series = series, Repeats = repeat, Count = count, Reminder = reminder,
            ReadOnly = unknownZone || n.B("locked") || n.B("privateCopy") || google && n.S("eventType") is not (null or "default")
        };
    }

    private static string Zone(bool google)
    {
        string id = TimeZoneInfo.Local.Id;
        if (!google) return id;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana)) return iana;
        if (TimeZoneInfo.Local.HasIanaId) return id;
        throw new InvalidOperationException();
    }

    internal static JsonObject Write(Change change, bool google)
    {
        var item = change.Item;
        var before = change.Original;
        bool create = change.Kind == ChangeKind.Create;
        var body = new JsonObject();
        if (item.End <= item.Start || item.AllDay && item.End.Date <= item.Start.Date ||
            create && (!Guid.TryParseExact(item.Id, "N", out _) || item.Id != item.Id.ToLowerInvariant()) ||
            item.Repeats is not (Repeat.Custom or Repeat.None) && item.Count is not (>= 1 and <= 999))
            throw new InvalidOperationException();
        if (create) body[google ? "id" : "transactionId"] = item.Id;
        if (item.Title != before?.Title) body[google ? "summary" : "subject"] = item.Title;
        if (item.Place != before?.Place)
        {
            if (google) body["location"] = item.Place ?? "";
            else body["location"] = new JsonObject { ["displayName"] = item.Place ?? "" };
        }
        if (item.Description != before?.Description)
        {
            if (google) body["description"] = item.Description ?? "";
            else body["body"] = new JsonObject { ["contentType"] = "text", ["content"] = item.Description ?? "" };
        }
        var start = item.AllDay ? item.Start.Date : item.Start.LocalDateTime;
        var end = item.AllDay ? item.End.Date : item.End.LocalDateTime;
        if (create || item.Start != before?.Start || item.End != before.End || item.AllDay != before.AllDay)
        {
            JsonObject Stamp(DateTime clock)
            {
                if (google && item.AllDay)
                    return new() { ["date"] = clock.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                return new()
                {
                    ["dateTime"] = clock.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    ["timeZone"] = Zone(google)
                };
            }
            body["start"] = Stamp(start);
            body["end"] = Stamp(end);
            if (!google) body["isAllDay"] = item.AllDay;
        }
        if (item.Reminder != before?.Reminder)
        {
            if (google) body["reminders"] = new JsonObject
            {
                ["useDefault"] = false,
                ["overrides"] = item.Reminder == null ? new JsonArray() :
                    new JsonArray(new JsonObject { ["method"] = "popup", ["minutes"] = item.Reminder })
            };
            else
            {
                body["isReminderOn"] = item.Reminder.HasValue;
                if (item.Reminder != null) body["reminderMinutesBeforeStart"] = item.Reminder;
            }
        }
        if (!item.Guests.SequenceEqual(before?.Guests ?? [], StringComparer.OrdinalIgnoreCase))
        {
            if (before?.HiddenGuests == true) throw new InvalidOperationException();
            body["attendees"] = new JsonArray(item.Guests.Select(address => google
                ? new JsonObject { ["email"] = address }
                : new JsonObject { ["emailAddress"] = new JsonObject { ["address"] = address }, ["type"] = "required" }
            ).ToArray());
        }
        if (item.Online && before?.Online != true)
        {
            if (google)
                body["conferenceData"] = new JsonObject { ["createRequest"] = new JsonObject
                {
                    ["requestId"] = change.Key, ["conferenceSolutionKey"] = new JsonObject { ["type"] = "hangoutsMeet" }
                }};
            else { body["isOnlineMeeting"] = true; body["onlineMeetingProvider"] = "teamsForBusiness"; }
        }
        if (item.Repeats != (before?.Repeats ?? Repeat.None) || item.Count != before?.Count ||
            !google && item.Repeats != Repeat.None && start.Date != (before?.AllDay == true ? before.Start.Date : before?.Start.LocalDateTime.Date))
        {
            if (item.Series != null || item.Repeats == Repeat.Custom) throw new InvalidOperationException();
            if (item.Repeats == Repeat.None) body["recurrence"] = google ? new JsonArray() : null;
            else if (google) body["recurrence"] = new JsonArray(
                $"RRULE:FREQ={item.Repeats.ToString().ToUpperInvariant()};COUNT={item.Count}");
            else
            {
                var pattern = new JsonObject { ["interval"] = 1, ["type"] = item.Repeats switch
                {
                    Repeat.Daily => "daily", Repeat.Weekly => "weekly",
                    Repeat.Monthly => "absoluteMonthly", _ => "absoluteYearly"
                }};
                if (item.Repeats == Repeat.Weekly)
                {
                    pattern["daysOfWeek"] = new JsonArray(start.DayOfWeek.ToString().ToLowerInvariant());
                    pattern["firstDayOfWeek"] = "monday";
                }
                if (item.Repeats is Repeat.Monthly or Repeat.Yearly) pattern["dayOfMonth"] = start.Day;
                if (item.Repeats == Repeat.Yearly) pattern["month"] = start.Month;
                body["recurrence"] = new JsonObject { ["pattern"] = pattern, ["range"] = new JsonObject
                {
                    ["type"] = "numbered", ["startDate"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["numberOfOccurrences"] = item.Count, ["recurrenceTimeZone"] = Zone(false)
                }};
            }
        }
        return body;
    }
}
