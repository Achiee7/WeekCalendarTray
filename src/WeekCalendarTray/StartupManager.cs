using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace WeekCalendarTray;

internal sealed class StartupConflictException : InvalidOperationException
{
    public StartupConflictException() : base("The Windows startup entry belongs to a different command.") { }
}

#if !STORE
internal static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WeekCalendarTray";
    private static bool _testEnabled;

    public static bool IsEnabled()
    {
        if (AppPaths.TestDataDirectory is not null) return _testEnabled;
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        // Only show this copy as enabled. Saving other preferences from a
        // portable build must never redirect startup away from an installation.
        return string.Equals(key?.GetValue(ValueName) as string, Quote(GetExecutablePath()),
            StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsCalendarCommand(object? value)
    {
        if (value is not string command || command.Length < 3 || command[0] != '"' || command[^1] != '"')
            return false;
        var path = command[1..^1];
        return !path.Contains('"') && Path.IsPathFullyQualified(path)
            && string.Equals(Path.GetFileName(path), "WeekCalendarTray.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static void SetEnabled(bool enabled)
    {
        // Isolated UI tests must never register their executable in the user's Run key.
        if (AppPaths.TestDataDirectory is not null)
        {
            _testEnabled = enabled;
            return;
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        var command = key.GetValue(ValueName);
        if (command is not null && !IsCalendarCommand(command))
            throw new StartupConflictException();

        if (enabled)
        {
            key.SetValue(ValueName, Quote(GetExecutablePath()), RegistryValueKind.String);
            return;
        }

        key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static string GetExecutablePath()
    {
        return Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? Path.Combine(AppContext.BaseDirectory, "WeekCalendarTray.exe");
    }

    private static string Quote(string path)
    {
        return path.StartsWith('"') ? path : $"\"{path}\"";
    }
}
#endif
