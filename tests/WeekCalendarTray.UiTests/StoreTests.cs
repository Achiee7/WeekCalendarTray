#if STORE
using System.IO;
using Windows.ApplicationModel;

namespace WeekCalendarTray.UiTests;

internal static class StoreTests
{
    internal static void Run()
    {
        foreach (var (state, enabled, editable) in new[]
        {
            (StartupTaskState.Enabled, true, true),
            (StartupTaskState.Disabled, false, true),
            (StartupTaskState.DisabledByPolicy, false, false),
            (StartupTaskState.EnabledByPolicy, true, false),
            (StartupTaskState.DisabledByUser, false, false)
        })
        {
            var option = SettingsWindow.DescribeStartup(state);
            Program.Assert(option.Enabled == enabled && option.CanChange == editable, $"Incorrect state for {state}");
        }

        Program.Assert(SettingsWindow.StoreUpdates == "ms-windows-store://downloadsandupdates", "Unexpected update URI");
        Program.Assert(AppPaths.AppData == AppPaths.TestDataDirectory &&
            Path.GetDirectoryName(CloudVault.DefaultPath) == AppPaths.TestDataDirectory, "Store paths were not isolated");
        Program.Assert(typeof(SettingsWindow).Assembly.GetType("WeekCalendarTray.StartupManager") == null,
            "Registry startup manager shipped in Store build");
    }
}
#endif
