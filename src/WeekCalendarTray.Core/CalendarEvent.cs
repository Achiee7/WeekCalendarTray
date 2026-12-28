namespace WeekCalendarTray.Core;

public sealed record CalendarEvent(
    string SourceId,
    string SourceName,
    string Id,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsAllDay,
    string? Location,
    string? Description,
    string? Organizer,
    string? SourceUrl)
{
    [System.Text.Json.Serialization.JsonIgnore] public string? Revision { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? MeetingLink { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? SyncStatus { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? Color { get; init; }

    // All-day dates are floating calendar dates. Timed entries follow the PC's
    // timezone, including both sides of a daylight-saving transition.
    [System.Text.Json.Serialization.JsonIgnore]
    public DateOnly FirstDay => DateOnly.FromDateTime(IsAllDay ? Start.Date : Start.LocalDateTime);

    [System.Text.Json.Serialization.JsonIgnore]
    public DateOnly LastDay
    {
        get
        {
            if (End <= Start) return FirstDay;
            if (IsAllDay)
                return DateOnly.FromDayNumber(Math.Max(FirstDay.DayNumber, DateOnly.FromDateTime(End.Date).DayNumber - 1));
            return DateOnly.FromDateTime(End.AddTicks(-1).LocalDateTime);
        }
    }

    public bool OccursOn(DateOnly date) => date >= FirstDay && date <= LastDay;
}
