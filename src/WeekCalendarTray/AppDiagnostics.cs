using System.IO;
using System.Runtime.CompilerServices;

namespace WeekCalendarTray;

internal static class AppDiagnostics
{
    private static readonly object Gate = new();

    public static void Log(string operation, Exception ex)
    {
        try { WriteMetadata(operation, ex); }
        catch (Exception)
        {
            // Diagnostics may run during exception handling or shutdown. Even failure
            // to load a dependency of the writer must not replace the original error.
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteMetadata(string operation, Exception ex)
    {
        lock (Gate)
        {
            var directory = Path.Combine(AppPaths.TestDataDirectory ??
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeekCalendarTray", "Logs");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                File.Move(path, path + ".previous", overwrite: true);
            // Never inspect stack frames or messages. They may require loading
            // additional assemblies or contain calendar data and private URLs.
            File.AppendAllText(path, $"{DateTimeOffset.UtcNow:O} | {operation} | {ex.GetType().FullName} | 0x{ex.HResult:X8}\n");
        }
    }

    public static async Task RunAsync(string operation, Func<Task> action, Action? onFailure = null)
    {
        try { await action(); }
        catch (OperationCanceledException ex) when (ex.CancellationToken.IsCancellationRequested)
        {
            // Expected when the tray or a window closes.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(operation, ex);
            onFailure?.Invoke();
        }
    }
}
