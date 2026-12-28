#if STORE
using System.Windows;
using Windows.ApplicationModel;

namespace WeekCalendarTray;

public partial class SettingsWindow
{
    internal const string StartupId = "WeekCalendarTrayStartup";
    internal const string StoreUpdates = "ms-windows-store://downloadsandupdates";
    internal sealed record StartupOption(bool Enabled, bool CanChange, string Label);
    private StartupOption? _startup;
    internal bool TestStartupEnabled { get; private set; }

    internal static StartupOption DescribeStartup(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => new(true, true, "Start with Windows"),
        StartupTaskState.Disabled => new(false, true, "Start with Windows"),
        StartupTaskState.DisabledByUser => new(false, false, "Enable in Windows Settings → Apps → Startup"),
        StartupTaskState.EnabledByPolicy => new(true, false, "Start with Windows (managed)"),
        StartupTaskState.DisabledByPolicy => new(false, false, "Startup disabled by Windows policy"),
        _ => new(false, false, "Startup unavailable")
    };

    private async Task ReadStartupAsync(bool? request = null)
    {
        try
        {
            if (AppPaths.TestDataDirectory != null)
            {
                TestStartupEnabled = request ?? TestStartupEnabled;
                _startup = DescribeStartup(TestStartupEnabled ? StartupTaskState.Enabled : StartupTaskState.Disabled);
            }
            else
            {
                var task = await StartupTask.GetAsync(StartupId);
                if (_isClosed) return;
                var state = task.State;
                if (request == true && state == StartupTaskState.Disabled)
                    state = await task.RequestEnableAsync();
                else if (request == false && state == StartupTaskState.Enabled)
                {
                    task.Disable();
                    state = task.State;
                }
                _startup = DescribeStartup(state);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppDiagnostics.Log("Microsoft Store startup task", ex);
            _startup = null;
        }
        if (_isClosed) return;
        StartWithWindowsCheckBox.IsChecked = _startup?.Enabled ?? false;
        StartWithWindowsCheckBox.Content = _startup?.Label ?? "Check Startup Apps in Windows Settings";
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBeginOperation()) return;
        try
        {
            SetStatus(await global::Windows.System.Launcher.LaunchUriAsync(new Uri(StoreUpdates))
                ? "Check for updates in Microsoft Store."
                : "Open Microsoft Store to check for updates.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppDiagnostics.Log("Launch Microsoft Store", ex);
            SetStatus("Open Microsoft Store to check for updates.");
        }
        finally { SetBusy(false); }
    }
}
#endif
