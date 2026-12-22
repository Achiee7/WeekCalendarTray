using WeekCalendarTray.Core;

namespace WeekCalendarTray;

internal sealed class CalendarEventCache
{
    public DateTimeOffset? LastIcalSyncUtc { get; set; }

    public List<CalendarEvent> Events { get; set; } = [];

    public static async Task<CalendarEventCache> LoadAsync()
    {
        var cache = await AtomicJsonFile.LoadAsync(AppPaths.EventCachePath, () => new CalendarEventCache(),
            ex => AppDiagnostics.Log("Restore calendar cache backup", ex));
        cache.Events ??= [];
        cache.Events.RemoveAll(item => item is null || string.IsNullOrWhiteSpace(item.SourceId)
            || string.IsNullOrWhiteSpace(item.Id));
        return cache;
    }

    public async Task SaveAsync()
    {
        await AtomicJsonFile.SaveAsync(AppPaths.EventCachePath, this);
    }
}
