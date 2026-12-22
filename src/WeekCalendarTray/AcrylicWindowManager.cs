using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace WeekCalendarTray;

internal static class AcrylicWindowManager
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmSystemBackdropNone = 1;
    private const int DwmSystemBackdropTransientWindow = 3;
    private const int WmSetFocus = 0x0007;
    private const int WmMouseActivate = 0x0021;
    private const int WmActivateApp = 0x001C;
    private const int WmDisplayChange = 0x007E;
    private const int WmNcActivate = 0x0086;
    private const int WmThemeChanged = 0x031A;
    private const int WmDwmCompositionChanged = 0x031E;
    private static readonly Dictionary<Window, AcrylicWindowRegistration> Registrations = [];

    public static void Apply(
        Window window,
        bool enabled,
        bool useDarkMode,
        Media.Color accentColor,
        int opacityPercent)
    {
        if (!Registrations.ContainsKey(window)) ApplyWindowFrame(window);
        if (!enabled
            || window.AllowsTransparency
            || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            Remove(window);
            return;
        }

        if (!Registrations.TryGetValue(window, out var registration))
        {
            registration = new AcrylicWindowRegistration(window, Remove);
            Registrations.Add(window, registration);
            // Apply tint immediately during live preview, then let DWM rebuild
            // once after WPF presents the changed surface on a visible window.
            if (window.IsVisible) registration.InvalidateBackdrop();
        }

        registration.Apply(useDarkMode, accentColor, opacityPercent);
    }

    private static void ApplyWindowFrame(Window window)
    {
        if (window.AllowsTransparency || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        // Round the native surface, not just the WPF border drawn inside it.
        var roundCorners = 2;
        var noBorderColor = unchecked((int)0xFFFFFFFE);
        try
        {
            _ = DwmSetWindowAttribute(handle, 33, ref roundCorners, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 34, ref noBorderColor, sizeof(int));
        }
        catch (Exception ex) when (IsCompositionFailure(ex))
        {
            AppDiagnostics.Log("Set window frame", ex);
        }
    }

    private static bool IsCompositionFailure(Exception ex) =>
        ex is DllNotFoundException or EntryPointNotFoundException or ExternalException or InvalidOperationException;

    public static void RefreshVisibleBackdrops()
    {
        foreach (var registration in Registrations.Values)
            registration.InvalidateBackdrop();
    }

    public static void Shutdown()
    {
        foreach (var registration in Registrations.Values.ToList())
        {
            registration.Dispose();
        }

        Registrations.Clear();
    }

    private static void Remove(Window window)
    {
        if (!Registrations.Remove(window, out var registration))
        {
            return;
        }

        registration.Dispose();
    }

    private sealed class AcrylicWindowRegistration : IDisposable
    {
        private readonly Window _window;
        private readonly Action<Window> _remove;
        private bool _backdropApplied;
        private bool _waitingForForeground;
        private bool _disposed;
        private bool _hasOriginalTargetBackground;
        private bool _hadWindowPanelBrush;
        private bool _windowPanelBrushCaptured;
        private bool _windowTintApplied;
        private object? _originalWindowPanelBrush;
        private Media.Color _originalTargetBackground;
        private Media.Color _accentColor;
        private int _opacityPercent;
        private bool _postRenderApplyQueued;
        private bool _backdropRefreshQueued;

        private bool _useDarkMode;
        private HwndSource? _windowSource;

        public AcrylicWindowRegistration(Window window, Action<Window> remove)
        {
            _window = window;
            _remove = remove;
            _window.Closed += Window_Closed;
            _window.DpiChanged += Window_DpiChanged;
            _window.PreviewMouseDown += Window_PreviewMouseDown;
            _window.StateChanged += Window_StateChanged;
            _window.IsVisibleChanged += Window_IsVisibleChanged;
            _window.SourceInitialized += Window_SourceInitialized;
            _window.Activated += Window_ActivationChanged;
            _window.Deactivated += Window_ActivationChanged;
        }

        public void Apply(bool useDarkMode, Media.Color accentColor, int opacityPercent)
        {
            if (_disposed) return;
            var themeChanged = _useDarkMode != useDarkMode;
            _useDarkMode = useDarkMode;
            _accentColor = accentColor;
            _opacityPercent = Math.Clamp(opacityPercent,
                ThemeManager.MinAcrylicOpacityPercent, ThemeManager.MaxAcrylicOpacityPercent);

            if (_backdropApplied && !themeChanged)
            {
                // A slider change affects only the tint layer, never the native surface.
                ApplyWindowTint();
                return;
            }

            ApplyBackdrop(reset: themeChanged && _backdropApplied);
        }

        private void ApplyBackdrop(bool reset)
        {
            if (_disposed || _window.Dispatcher.HasShutdownStarted) return;
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle == IntPtr.Zero) return;

            try
            {
                if (HwndSource.FromHwnd(handle) is not { IsDisposed: false, CompositionTarget: { } target } source)
                {
                    RestoreWindowTint();
                    _backdropApplied = false;
                    return;
                }

                // Listen for composition recovery even if the first DWM call fails.
                AttachPresentationHook(source);
                if (!_hasOriginalTargetBackground)
                {
                    _originalTargetBackground = target.BackgroundColor;
                    _hasOriginalTargetBackground = true;
                }

                // Reasserting the same type does not always recreate a stale DWM surface.
                if (reset && _backdropApplied) SetBackdrop(handle, DwmSystemBackdropNone);
                target.BackgroundColor = Media.Colors.Transparent;
                var margins = Margins.ExtendThroughClientArea;
                var darkMode = _useDarkMode ? 1 : 0;
                _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int));
                if (DwmExtendFrameIntoClientArea(handle, ref margins) < 0
                    || SetBackdrop(handle, DwmSystemBackdropTransientWindow) < 0)
                {
                    RestoreSolidSurface();
                    return;
                }

                _backdropApplied = true;
                ApplyWindowTint();
                if (_window.WindowStyle == WindowStyle.None && _window.IsVisible
                    && _window.WindowState != WindowState.Minimized)
                {
                    // IsActive may be true while another process still has the desktop
                    // foreground. Recover once Windows delivers real activation.
                    _waitingForForeground = !IsSameWindowGroup(handle, GetForegroundWindow());
                    var presentActive = _window.IsActive || !_waitingForForeground;
                    _ = DefWindowProc(handle, WmNcActivate, presentActive ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
                }
                if (reset) _window.InvalidateVisual();
            }
            catch (Exception ex) when (IsCompositionFailure(ex))
            {
                RestoreSolidSurface();
                AppDiagnostics.Log("Apply acrylic backdrop", ex);
            }
        }

        private static int SetBackdrop(IntPtr handle, int type) =>
            DwmSetWindowAttribute(handle, DwmwaSystemBackdropType, ref type, sizeof(int));

        private void RestoreSolidSurface()
        {
            var wasApplied = _backdropApplied;
            _waitingForForeground = false;
            _backdropApplied = false;
            RestoreWindowTint();
            try
            {
                var handle = new WindowInteropHelper(_window).Handle;
                if (handle == IntPtr.Zero || HwndSource.FromHwnd(handle) is not { IsDisposed: false } source)
                    return;
                if (source.CompositionTarget is { } target && _hasOriginalTargetBackground)
                    target.BackgroundColor = _originalTargetBackground;
                if (wasApplied) SetBackdrop(handle, DwmSystemBackdropNone);
                var margins = default(Margins);
                _ = DwmExtendFrameIntoClientArea(handle, ref margins);
                if (wasApplied && _window.IsVisible)
                {
                    _ = DefWindowProc(handle, WmNcActivate, _window.IsActive ? new IntPtr(1) : IntPtr.Zero,
                        _window.IsActive ? new IntPtr(-1) : IntPtr.Zero);
                }
            }
            catch (Exception ex) when (IsCompositionFailure(ex))
            {
                AppDiagnostics.Log("Remove acrylic backdrop", ex);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _window.Closed -= Window_Closed;
            _window.DpiChanged -= Window_DpiChanged;
            _window.PreviewMouseDown -= Window_PreviewMouseDown;
            _window.StateChanged -= Window_StateChanged;
            _window.IsVisibleChanged -= Window_IsVisibleChanged;
            _window.SourceInitialized -= Window_SourceInitialized;
            _window.Activated -= Window_ActivationChanged;
            _window.Deactivated -= Window_ActivationChanged;
            if (_windowSource is { IsDisposed: false }) _windowSource.RemoveHook(WindowProc);
            _windowSource = null;
            RestoreSolidSurface();
        }

        private void AttachPresentationHook(HwndSource? source)
        {
            if (source is null || ReferenceEquals(source, _windowSource))
            {
                return;
            }

            if (_windowSource is { IsDisposed: false }) _windowSource.RemoveHook(WindowProc);
            _windowSource = source;
            _windowSource.AddHook(WindowProc);
        }

        private IntPtr WindowProc(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            var gainingFocus = message is WmMouseActivate or WmSetFocus
                || ((message is WmActivateApp or WmNcActivate) && wParam != IntPtr.Zero);
            if (!_disposed && (message is WmDwmCompositionChanged or WmThemeChanged or WmDisplayChange
                || (_waitingForForeground && gainingFocus)))
            {
                InvalidateBackdrop();
                return IntPtr.Zero;
            }
            if (!_disposed && _backdropApplied && message == WmNcActivate
                && wParam == IntPtr.Zero && _window.IsVisible
                && _window.WindowStyle == WindowStyle.None
                && _window.WindowState != WindowState.Minimized
                && IsSameWindowGroup(handle, lParam))
            {
                // On deactivation lParam identifies the incoming window.
                // https://learn.microsoft.com/windows/win32/winmsg/wm-ncactivate
                _ = DefWindowProc(handle, message, new IntPtr(1), new IntPtr(-1));
                handled = true;
                return new IntPtr(1); // Allow the real activation change to complete.
            }

            return IntPtr.Zero;
        }

        private static bool IsSameWindowGroup(IntPtr handle, IntPtr target)
        {
            if (target == IntPtr.Zero || target == new IntPtr(-1))
            {
                return false;
            }

            var owner = FindRegisteredRootOwner(handle);
            return owner is not null && ReferenceEquals(owner, FindRegisteredRootOwner(target));
        }

        private static Window? FindRegisteredRootOwner(IntPtr handle)
        {
            // Use WPF ownership: hidden taskbar-owner HWNDs are not application window groups.
            var window = Registrations.Keys.FirstOrDefault(candidate =>
                new WindowInteropHelper(candidate).Handle == handle);
            while (window?.Owner is { } owner)
            {
                window = owner;
            }

            return window;
        }

        private void ApplyWindowTint()
        {
            if (!_windowPanelBrushCaptured)
            {
                _hadWindowPanelBrush = _window.Resources.Contains("WindowSurfaceBrush");
                if (_hadWindowPanelBrush)
                {
                    _originalWindowPanelBrush = _window.Resources["WindowSurfaceBrush"];
                }

                _windowPanelBrushCaptured = true;
            }

            var baseColor = _useDarkMode
                ? Media.Color.FromRgb(0x20, 0x21, 0x24)
                : Media.Colors.White;
            var accentWeight = _useDarkMode ? 0.04d : 0.02d;
            var color = Media.Color.FromArgb(
                (byte)Math.Round(_opacityPercent * 2.55d),
                BlendChannel(baseColor.R, _accentColor.R, accentWeight),
                BlendChannel(baseColor.G, _accentColor.G, accentWeight),
                BlendChannel(baseColor.B, _accentColor.B, accentWeight));
            if (_windowTintApplied && _window.Resources["WindowSurfaceBrush"] is Media.SolidColorBrush current
                && current.Color == color) return;
            var brush = new Media.SolidColorBrush(color);
            brush.Freeze();
            _window.Resources["WindowSurfaceBrush"] = brush;
            _windowTintApplied = true;
        }

        private void RestoreWindowTint()
        {
            if (!_windowTintApplied)
            {
                return;
            }

            if (_hadWindowPanelBrush)
            {
                _window.Resources["WindowSurfaceBrush"] = _originalWindowPanelBrush;
            }
            else
            {
                _window.Resources.Remove("WindowSurfaceBrush");
            }

            _windowTintApplied = false;
        }

        private static byte BlendChannel(byte baseChannel, byte accentChannel, double accentWeight)
        {
            return (byte)Math.Round(
                (baseChannel * (1d - accentWeight)) + (accentChannel * accentWeight));
        }

        private void Window_ActivationChanged(object? sender, EventArgs e)
        {
            var handle = new WindowInteropHelper(_window).Handle;
            foreach (var registration in Registrations.Values)
            {
                var target = new WindowInteropHelper(registration._window).Handle;
                if (IsSameWindowGroup(handle, target))
                {
                    registration.QueuePostRenderApply();
                }
            }
        }

        private void Window_SourceInitialized(object? sender, EventArgs e)
        {
            ApplyWindowFrame(_window);
            Apply(_useDarkMode, _accentColor, _opacityPercent);
        }

        private void Window_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // The thread's active window can remain unchanged as the process
            // regains foreground, so WPF need not raise another Activated event.
            if (_waitingForForeground) InvalidateBackdrop();
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            if (_window.WindowState != WindowState.Minimized) InvalidateBackdrop();
        }

        private void Window_DpiChanged(object sender, System.Windows.DpiChangedEventArgs e) => InvalidateBackdrop();

        private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true) InvalidateBackdrop();
        }

        public void InvalidateBackdrop()
        {
            if (_disposed || !_window.IsVisible || _window.Dispatcher.HasShutdownStarted) return;

            if (_backdropRefreshQueued) return;
            _backdropRefreshQueued = true;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, (Action)(() =>
            {
                _backdropRefreshQueued = false;
                if (_disposed || !_window.IsVisible) return;
                ApplyBackdrop(reset: true);

            }));
        }

        private void QueuePostRenderApply()
        {
            if (_disposed || _postRenderApplyQueued || _backdropRefreshQueued
                || !_window.IsVisible || _window.Dispatcher.HasShutdownStarted) return;

            _postRenderApplyQueued = true;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action)(() =>
            {
                _postRenderApplyQueued = false;
                if (!_disposed && _window.IsVisible && !_backdropRefreshQueued)
                    ApplyBackdrop(reset: false);
            }));
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            _remove(_window);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;

        public static Margins ExtendThroughClientArea => new()
        {
            Left = -1,
            Right = -1,
            Top = -1,
            Bottom = -1
        };
    }

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr windowHandle, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(
        IntPtr windowHandle,
        ref Margins margins);
}
