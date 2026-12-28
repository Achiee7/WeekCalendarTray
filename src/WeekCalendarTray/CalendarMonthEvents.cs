using WeekCalendarTray.Core;

namespace WeekCalendarTray;

// Keep only the six visible weeks in memory. Clip multi-day events to the grid
// before indexing, so a long event never expands into years of unused entries.
internal sealed class CalendarMonthEvents
{
    private readonly List<CalendarEvent>?[] _days = new List<CalendarEvent>?[42];
    private readonly DateOnly _firstDay;
    public bool ShowIndicators { get; }
    public bool ShowPreviews { get; }

    internal CalendarMonthEvents(DateOnly firstDay, SyncSettings settings, CalendarEventCache cache,
        LocalCalendarEventStore local, CloudState? cloud = null)
    {
        _firstDay = firstDay;
        ShowIndicators = settings.ShowEventIndicators;
        ShowPreviews = settings.ShowEventPreviewOnHover;
        var sources = settings.Subscriptions.Where(source => source.IsEnabled && !string.IsNullOrWhiteSpace(source.Url))
            .ToDictionary(source => source.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var item in cache.Events)
        {
            if (sources.TryGetValue(item.SourceId, out var source))
                Add(item, source.Name);
        }
        foreach (var item in local.Events) Add(item.ToCalendarEvent(), null);

        if (cloud != null) foreach (var item in cloud.Project()) Add(item, null);
        foreach (var day in _days) day?.Sort(Compare);
    }

    public static async Task<CalendarMonthEvents> LoadAsync(DateOnly firstDay, SyncSettingsStore store, CloudState? cloud = null)
    {
        var settings = store.LoadAsync();
        var local = LocalCalendarEventStore.LoadAsync();
        var cache = CalendarEventCache.LoadAsync();
        await Task.WhenAll(settings, local, cache).ConfigureAwait(false);
        return new CalendarMonthEvents(firstDay, await settings, await cache, await local, cloud);
    }

    private void Add(CalendarEvent item, string? name)
    {
        var first = Math.Max(0, item.FirstDay.DayNumber - _firstDay.DayNumber);
        if (first >= _days.Length) return;
        var last = Math.Min(_days.Length - 1, item.LastDay.DayNumber - _firstDay.DayNumber);
        if (last < first) return;

        if (!string.IsNullOrWhiteSpace(name) && name != item.SourceName)
            item = item with { SourceName = name };
        for (var index = first; index <= last; index++) (_days[index] ??= []).Add(item);
    }

    private static int Compare(CalendarEvent a, CalendarEvent b)
    {
        var order = b.IsAllDay.CompareTo(a.IsAllDay);
        if (order == 0) order = a.Start.CompareTo(b.Start);
        return order != 0 ? order : StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title);
    }

    public IReadOnlyList<CalendarEvent> ForDay(DateOnly date)
    {
        var index = date.DayNumber - _firstDay.DayNumber;
        return (uint)index < _days.Length && _days[index] is { } events ? events : [];
    }

    public IReadOnlyList<CalendarEventViewModel> ForWeek(DateOnly monday) =>
        Enumerable.Range(0, 7)
            .SelectMany(offset => ForDay(monday.AddDays(offset)))
            .DistinctBy(item => (item.SourceId, item.Id, item.Start, item.End))
            .Select(item => new CalendarEventViewModel(item))
            .ToArray();
}
