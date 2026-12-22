using WeekCalendarTray.Core;

namespace WeekCalendarTray;

internal sealed class SyncSettingsStore
{
    private static readonly SemaphoreSlim Updates = new(1, 1);

    // Keep the entire read/modify/write together. Settings can be open while
    // a debounced popup resize is being persisted.
    public Task SavePopupSizeAsync(double width, double height) => UpdateAsync(current =>
    {
        current.PopupWidth = width;
        current.PopupHeight = height;
        return current;
    });

    public Task SavePreferencesAsync(SyncSettings edited) => UpdateAsync(current =>
    {
        edited.PopupWidth = current.PopupWidth;
        edited.PopupHeight = current.PopupHeight;
        return edited;
    });

    private async Task UpdateAsync(Func<SyncSettings, SyncSettings> update)
    {
        await Updates.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = await LoadAsync().ConfigureAwait(false);
            await SaveAsync(update(current)).ConfigureAwait(false);
        }
        finally { Updates.Release(); }
    }

    public async Task<SyncSettings> LoadAsync()
    {
        var settings = await AtomicJsonFile.LoadAsync(AppPaths.SyncSettingsPath, () => new SyncSettings(),
            ex => AppDiagnostics.Log("Restore settings backup", ex)).ConfigureAwait(false);
        settings.PrayerLocationName ??= string.Empty;
        settings.Subscriptions ??= [];
        settings.Subscriptions = settings.Subscriptions.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Id))
            .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
        settings.SyncPastDays = Math.Clamp(settings.SyncPastDays, 0, 3660);
        settings.SyncFutureDays = Math.Clamp(settings.SyncFutureDays, 1, 3660);
        settings.AcrylicOpacityPercent = Math.Clamp(settings.AcrylicOpacityPercent,
            ThemeManager.MinAcrylicOpacityPercent, ThemeManager.MaxAcrylicOpacityPercent);
        settings.ThemePreference = AppThemePreferences.Parse(settings.ThemePreference).ToString();
        settings.DayViewLayout = DayViewLayouts.Parse(settings.DayViewLayout);
        settings.PopupWidth = PopupSize.NormalizeWidth(settings.PopupWidth);
        settings.PopupHeight = PopupSize.NormalizeHeight(settings.PopupHeight);
        if (!double.IsFinite(settings.PrayerLatitude) || Math.Abs(settings.PrayerLatitude) > 90
            || !double.IsFinite(settings.PrayerLongitude) || Math.Abs(settings.PrayerLongitude) > 180)
            settings.PrayerTimesEnabled = false;
        return settings;
    }

    public async Task SaveAsync(SyncSettings settings)
    {
        settings.DayViewLayout = DayViewLayouts.Parse(settings.DayViewLayout);
        await AtomicJsonFile.SaveAsync(AppPaths.SyncSettingsPath, settings);
    }
}
