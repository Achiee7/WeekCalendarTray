using System.Windows;

namespace WeekCalendarTray;

public partial class App : System.Windows.Application
{
    private TrayApplicationController? _trayController;
    private Mutex? _instanceMutex;
    private bool _ownsMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _instanceMutex = new Mutex(true, @"Local\WeekCalendarTray", out _ownsMutex);
        if (!_ownsMutex)
        {
#if STORE
            System.Windows.MessageBox.Show("Week Calendar Tray is already running. Open it from the tray, " +
                "or exit the other copy from its tray menu before starting this edition.", "Week Calendar Tray");
#endif
            Shutdown();
            return;
        }
#if STORE
        try { _ = AppPaths.AppData; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Windows.MessageBox.Show("Open the installed Microsoft Store app from Start. " +
                "Windows could not open this package’s private data folder.", "Week Calendar Tray");
            Shutdown();
            return;
        }
#endif
        DispatcherUnhandledException += (_, args) => AppDiagnostics.Log("Unhandled UI exception", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                AppDiagnostics.Log("Unhandled process exception", exception);
        };
        // This runs on the finalizer thread. Never load assemblies or do file I/O here.
        TaskScheduler.UnobservedTaskException += static (_, args) => args.SetObserved();
        ThemeManager.Initialize();
        await ThemeManager.Initialization;
        if (Dispatcher.HasShutdownStarted) return;
#if !STORE
        AppPaths.RemoveLegacyTokenDirectory();
#endif
        _trayController = new TrayApplicationController();
        _trayController.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayController?.Dispose();
        ThemeManager.Shutdown();
        if (_ownsMutex) _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
