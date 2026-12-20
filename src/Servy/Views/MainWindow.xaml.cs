using Servy.Config;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Helpers;
using Servy.UI.Helpers;
using Servy.ViewModels;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Servy.Views
{
    /// <summary>
    /// Interaction logic for <see cref="MainWindow"/>.
    /// Represents the main window of the Servy application.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class MainWindow : Window
    {
        /// <summary>
        /// Flag passed to <see cref="MonitorFromWindow"/> to select the monitor nearest to the window.
        /// </summary>
        private const uint MonitorDefaultToNearest = 2;

        /// <summary>
        /// The Win32 <c>WM_GETMINMAXINFO</c> message, sent to the window when its maximized size and position or its
        /// tracking size limits are about to change.
        /// </summary>
        private const int WmGetMinMaxInfo = 0x0024;

        /// <summary>
        /// The primary view model acting as the <see cref="FrameworkElement.DataContext"/> for this window.
        /// </summary>
        private readonly MainViewModel _mainViewModel;

        /// <summary>
        /// The service responsible for terminating child processes when the window closes.
        /// </summary>
        private readonly IProcessKiller _processKiller;

        /// <summary>
        /// The application configuration that holds the persisted window height.
        /// </summary>
        private readonly IAppConfiguration _appConfig;

        /// <summary>
        /// The height the window is declared with, restored by the "Reset window layout" menu item.
        /// </summary>
        private readonly double _defaultHeight;

        /// <summary>
        /// The height the "Reset window layout" menu item last gave the window, or <see langword="null"/> when it was not used.
        /// While the window keeps that height, closing it does not persist it, so the default height applies at the next start.
        /// </summary>
        private double? _resetHeight;

        /// <summary>
        /// The height the window code itself last gave the window, at startup, after a DPI change, or from the "Reset window layout"
        /// menu item, or <see langword="null"/> once the user has resized the window. The size change that height causes does not
        /// schedule a save.
        /// </summary>
        private double? _programmaticHeight;

        /// <summary>
        /// The window source that <see cref="WindowProc(IntPtr, int, IntPtr, IntPtr, ref bool)"/> is attached to, or
        /// <see langword="null"/> before <see cref="OnSourceInitialized(EventArgs)"/> and after <see cref="OnClosed(EventArgs)"/>.
        /// </summary>
        private HwndSource _hwndSource;

        /// <summary>
        /// The debounce timer that persists the window height <see cref="WindowHeightFitter.ResizeSaveDebounceMilliseconds"/> after
        /// the last height change caused by the user, so the height survives an abrupt end of the process.
        /// </summary>
        private readonly DispatcherTimer _saveHeightTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(WindowHeightFitter.ResizeSaveDebounceMilliseconds),
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="MainWindow"/> class using constructor injection.
        /// </summary>
        /// <param name="mainViewModel">The primary <see cref="FrameworkElement.DataContext"/> for the application.</param>
        /// <param name="processKiller">The service responsible for terminating child processes.</param>
        /// <param name="appConfig">The application configuration that holds the persisted window height.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="mainViewModel"/>, <paramref name="processKiller"/> or <paramref name="appConfig"/> is <see langword="null"/>.
        /// </exception>
        public MainWindow(MainViewModel mainViewModel, IProcessKiller processKiller, IAppConfiguration appConfig)
        {
            InitializeComponent();

            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _defaultHeight = Height;

            // Start with the height of the previous session when one is persisted
            AdjustWindowDimensionsForMonitor(
                GetStartupPreferredHeight(SystemParameters.PrimaryScreenHeight),
                SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Height,
                clampTop: true);
            _programmaticHeight = Height;
            _saveHeightTimer.Tick += SaveHeightTimer_Tick;

            _mainViewModel = mainViewModel ?? throw new ArgumentNullException(nameof(mainViewModel));
            _processKiller = processKiller ?? throw new ArgumentNullException(nameof(processKiller));
            DataContext = _mainViewModel;
        }

        /// <summary>
        /// Raises the <see cref="Window.SourceInitialized"/> event, adjusts window height constraints
        /// to fit the usable work area of the monitor hosting the window, and attaches <see cref="WindowProc(IntPtr, int, IntPtr, IntPtr, ref bool)"/>
        /// so the maximized window also fits that work area.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> object that contains the event data.</param>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var (monitorHeight, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            AdjustWindowDimensionsForMonitor(
                GetStartupPreferredHeight(monitorHeight),
                workAreaTop,
                workAreaHeight,
                clampTop: true);

            // Fit the maximized window to the work area of its monitor, so the bottom action buttons stay above the taskbar
            _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
            _hwndSource?.AddHook(WindowProc);
        }

        /// <summary>
        /// Handles the window messages of the window and, for <see cref="WmGetMinMaxInfo"/>, sets the maximized size and
        /// position to the work area of the monitor hosting the window, capped at <see cref="FrameworkElement.MaxWidth"/>.
        /// </summary>
        /// <param name="hwnd">The handle of the window.</param>
        /// <param name="msg">The window message.</param>
        /// <param name="wParam">The first message parameter.</param>
        /// <param name="lParam">The second message parameter; a pointer to a <see cref="MINMAXINFO"/> structure for <see cref="WmGetMinMaxInfo"/>.</param>
        /// <param name="handled">
        /// Set to <see langword="true"/> when <see cref="ApplyMaximizedBounds(IntPtr, IntPtr)"/> wrote the structure, so WPF does not
        /// overwrite it; that method then applies <see cref="FrameworkElement.MinWidth"/>, <see cref="FrameworkElement.MinHeight"/>
        /// and <see cref="FrameworkElement.MaxWidth"/> to the tracking size itself. Left unchanged otherwise, so WPF applies its own
        /// size limits.
        /// </param>
        /// <returns><see cref="IntPtr.Zero"/>.</returns>
        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmGetMinMaxInfo && lParam != IntPtr.Zero)
            {
                if (ApplyMaximizedBounds(hwnd, lParam))
                {
                    handled = true;
                }
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Writes the maximized size and position computed by
        /// <see cref="MaximizedWindowFitter.GetMaximizedBounds(int, int, int, int, int, int, double, double)"/> for the monitor
        /// hosting the window into the <see cref="MINMAXINFO"/> structure of a <see cref="WmGetMinMaxInfo"/> message, together with
        /// the minimum tracking size from <see cref="FrameworkElement.MinWidth"/> and <see cref="FrameworkElement.MinHeight"/> and,
        /// when <see cref="FrameworkElement.MaxWidth"/> is set, a maximum tracking width equal to the maximized width.
        /// </summary>
        /// <param name="hwnd">The handle of the window.</param>
        /// <param name="lParam">A pointer to the <see cref="MINMAXINFO"/> structure of the message.</param>
        /// <remarks>
        /// The structure is left as Windows filled it when the monitor cannot be queried. Failures are logged and never
        /// thrown, because an exception must not escape a window procedure.
        /// </remarks>
        /// <returns><see langword="true"/> if the maximized bounds were applied; otherwise <see langword="false"/>.</returns>
        private bool ApplyMaximizedBounds(IntPtr hwnd, IntPtr lParam)
        {
            try
            {
                var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
                if (monitor == IntPtr.Zero)
                {
                    return false;
                }

                var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(monitor, ref monitorInfo))
                {
                    return false;
                }

                var dpiScaleX = _hwndSource?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                var bounds = MaximizedWindowFitter.GetMaximizedBounds(
                    monitorInfo.rcMonitor.Left,
                    monitorInfo.rcMonitor.Top,
                    monitorInfo.rcWork.Left,
                    monitorInfo.rcWork.Top,
                    monitorInfo.rcWork.Right,
                    monitorInfo.rcWork.Bottom,
                    MaxWidth,
                    dpiScaleX);
                if (bounds == null)
                {
                    return false;
                }

                var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                minMaxInfo.ptMaxPosition.X = bounds.Value.X;
                minMaxInfo.ptMaxPosition.Y = bounds.Value.Y;
                minMaxInfo.ptMaxSize.X = bounds.Value.Width;
                minMaxInfo.ptMaxSize.Y = bounds.Value.Height;

                if (!double.IsNaN(MinWidth) && !double.IsInfinity(MinWidth) && MinWidth > 0)
                {
                    minMaxInfo.ptMinTrackSize.X = (int)Math.Ceiling(MinWidth * dpiScaleX);
                }

                if (!double.IsNaN(MinHeight) && !double.IsInfinity(MinHeight) && MinHeight > 0)
                {
                    var dpiScaleY = _hwndSource?.CompositionTarget?.TransformToDevice.M22 ?? dpiScaleX;
                    minMaxInfo.ptMinTrackSize.Y = (int)Math.Ceiling(MinHeight * dpiScaleY);
                }

                if (!double.IsNaN(MaxWidth) && !double.IsInfinity(MaxWidth) && MaxWidth > 0)
                {
                    minMaxInfo.ptMaxTrackSize.X = bounds.Value.Width;
                }

                Marshal.StructureToPtr(minMaxInfo, lParam, false);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to fit the maximized window to the work area: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Returns the height the window would like to have when it opens on a monitor.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the monitor in WPF DIPs.</param>
        /// <returns>
        /// The persisted <see cref="IAppConfiguration.MainWindowHeight"/> when it is valid; otherwise the default from
        /// <see cref="WindowHeightFitter.GetPreferredHeight(double, double)"/>.
        /// </returns>
        private double GetStartupPreferredHeight(double monitorHeight)
            => WindowHeightFitter.GetStartupPreferredHeight(_appConfig.MainWindowHeight, monitorHeight, Height);

        /// <summary>
        /// Handles the <see cref="System.Windows.Controls.MenuItem.Click"/> event of the "Reset window layout" menu item.
        /// Forgets the persisted height, restores the normal window state, gives the window the default height for the
        /// monitor now hosting it, and centers it vertically inside that monitor's work area.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event arguments containing event data.</param>
        private void ResetWindowLayout_Click(object sender, RoutedEventArgs e)
        {
            // A save queued by an earlier resize must not overwrite the cleared height
            _saveHeightTimer.Stop();

            if (Application.Current is App app)
            {
                app.SaveMainWindowHeight(string.Empty);
            }

            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            var (monitorHeight, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            if (workAreaHeight <= 0)
            {
                return;
            }

            var layout = WindowHeightFitter.GetResetLayout(monitorHeight, _defaultHeight, workAreaTop, workAreaHeight);

            MinHeight = layout.MinHeight;
            Height = layout.Height;
            Top = layout.Top;

            _resetHeight = Height;
            _programmaticHeight = Height;
        }

        /// <summary>
        /// Raises the <see cref="FrameworkElement.SizeChanged"/> event and, when the user changed the height of the window,
        /// restarts the debounce timer that persists it.
        /// </summary>
        /// <param name="sizeInfo">Details of the old and new size.</param>
        /// <remarks>
        /// The decision is <see cref="WindowHeightFitter.ShouldScheduleSave(double, bool, double?, double?)"/>: nothing is scheduled
        /// for a minimized or maximized window, for the height the window code itself gave the window, or for the height the
        /// "Reset window layout" menu item gave it.
        /// </remarks>
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);

            if (!sizeInfo.HeightChanged
                || !WindowHeightFitter.ShouldScheduleSave(Height, WindowState == WindowState.Normal, _programmaticHeight, _resetHeight))
            {
                return;
            }

            _programmaticHeight = null;
            _saveHeightTimer.Stop();
            _saveHeightTimer.Start();
        }

        /// <summary>
        /// Handles the <see cref="DispatcherTimer.Tick"/> event of the debounce timer and persists the window height once
        /// the user has stopped resizing the window.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event arguments containing event data.</param>
        private void SaveHeightTimer_Tick(object sender, EventArgs e)
        {
            _saveHeightTimer.Stop();
            SaveWindowHeight();
        }

        /// <summary>
        /// Persists the height of the window, its normal height when it is minimized or maximized, as
        /// <see cref="IAppConfiguration.MainWindowHeight"/>.
        /// </summary>
        /// <remarks>
        /// Nothing is persisted when the height is not a finite positive number, or when the window still has the height
        /// the "Reset window layout" menu item gave it. Failures are logged and never thrown, so they cannot prevent the
        /// window from closing.
        /// </remarks>
        private void SaveWindowHeight()
        {
            try
            {
                var isNormalState = WindowState == WindowState.Normal;
                if (WindowHeightFitter.IsResetHeight(Height, RestoreBounds.Height, isNormalState, _resetHeight))
                {
                    return;
                }

                var height = WindowHeightFitter.FormatHeightToSave(Height, RestoreBounds.Height, isNormalState);
                if (height != null && Application.Current is App app)
                {
                    app.SaveMainWindowHeight(height);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save the window height: {ex.Message}");
            }
        }

        /// <summary>
        /// Called when the DPI of the monitor hosting the window changes, for example when the window is dragged
        /// to a monitor with a different display scaling, and schedules a re-fit of the window height.
        /// </summary>
        /// <remarks>
        /// Under per-monitor DPI awareness WPF keeps the window size in DIPs across a DPI change, so a window that fit
        /// the previous monitor can extend past the work area of a monitor with a higher scaling and hide the bottom
        /// action buttons. The re-fit runs after WPF has applied the new window bounds, and it only shrinks the window:
        /// a height the user chose is kept whenever it still fits.
        /// </remarks>
        /// <param name="oldDpi">The DPI scale before the change.</param>
        /// <param name="newDpi">The DPI scale after the change.</param>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefitToCurrentMonitor));
        }

        /// <summary>
        /// Shrinks <see cref="FrameworkElement.Height"/> and adjusts <see cref="FrameworkElement.MinHeight"/> so the window
        /// fits the usable work area of the monitor now hosting it, without moving the window.
        /// </summary>
        /// <remarks>
        /// <see cref="Window.Top"/> is left alone because a DPI change usually happens while the user is dragging the window.
        /// Nothing is changed unless the window is in the <see cref="WindowState.Normal"/> state.
        /// </remarks>
        private void RefitToCurrentMonitor()
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }

            var (_, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            AdjustWindowDimensionsForMonitor(Height, workAreaTop, workAreaHeight, clampTop: false);
        }

        /// <summary>
        /// Adjusts <see cref="FrameworkElement.MinHeight"/>, <see cref="FrameworkElement.Height"/>, and optionally
        /// <see cref="Window.Top"/> so the window keeps its preferred height while never exceeding the monitor's usable work area.
        /// </summary>
        /// <param name="preferredHeight">
        /// The height the window would like to have in WPF DIPs, usually from <see cref="WindowHeightFitter.GetPreferredHeight(double, double)"/>.
        /// </param>
        /// <param name="workAreaTop">The top coordinate of the usable work area in WPF DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area (excluding taskbars) in WPF DIPs.</param>
        /// <param name="clampTop">
        /// <see langword="true"/> to also move <see cref="Window.Top"/> so the window lies inside the work area vertically.
        /// </param>
        private void AdjustWindowDimensionsForMonitor(double preferredHeight, double workAreaTop, double workAreaHeight, bool clampTop)
        {
            if (workAreaHeight <= 0)
            {
                return;
            }

            var targetHeight = WindowHeightFitter.FitHeight(preferredHeight, workAreaHeight);

            MinHeight = WindowHeightFitter.FitMinHeight(targetHeight);
            Height = targetHeight;
            _programmaticHeight = Height;

            if (clampTop && !double.IsNaN(Top))
            {
                Top = WindowHeightFitter.FitTop(Top, Height, workAreaTop, workAreaHeight);
            }
        }

        /// <summary>
        /// Retrieves the total monitor height, work-area top offset, and usable work-area height (in WPF DIPs)
        /// for the display monitor currently hosting this window.
        /// </summary>
        /// <returns>
        /// A tuple containing <c>MonitorHeight</c>, <c>WorkAreaTop</c>, and <c>WorkAreaHeight</c> in WPF DIPs.
        /// Falls back to <see cref="SystemParameters"/> primary display metrics if the window handle is unavailable.
        /// </returns>
        private (double MonitorHeight, double WorkAreaTop, double WorkAreaHeight) GetCurrentMonitorMetrics()
        {
            var fallback = (
                SystemParameters.PrimaryScreenHeight,
                SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Height);

            var source = PresentationSource.FromVisual(this) as HwndSource;
            if (source?.Handle == null || source.Handle == IntPtr.Zero)
            {
                return fallback;
            }

            var monitor = MonitorFromWindow(source.Handle, MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
            {
                return fallback;
            }

            var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(monitor, ref monitorInfo))
            {
                return fallback;
            }

            var dpiScaleY = source.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            if (dpiScaleY <= 0)
            {
                dpiScaleY = 1.0;
            }

            var monitorHeight = (monitorInfo.rcMonitor.Bottom - monitorInfo.rcMonitor.Top) / dpiScaleY;
            var workAreaTop = monitorInfo.rcWork.Top / dpiScaleY;
            var workAreaHeight = (monitorInfo.rcWork.Bottom - monitorInfo.rcWork.Top) / dpiScaleY;

            return (monitorHeight, workAreaTop, workAreaHeight);
        }

        /// <summary>
        /// Retrieves a handle to the display monitor that has the largest area of intersection with the specified window.
        /// </summary>
        /// <param name="hwnd">A handle to the window of interest.</param>
        /// <param name="dwFlags">Determines the function's return value if the window does not intersect any display monitor.</param>
        /// <returns>A handle to the display monitor, or <see cref="IntPtr.Zero"/> on failure.</returns>
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        /// <summary>
        /// Retrieves information about a display monitor.
        /// </summary>
        /// <param name="hMonitor">A handle to the display monitor of interest.</param>
        /// <param name="lpmi">A <see cref="MONITORINFO"/> structure that receives information about the specified display monitor.</param>
        /// <returns><see langword="true"/> if the function succeeds; otherwise, <see langword="false"/>.</returns>
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        /// <summary>
        /// Defines a rectangle by the coordinates of its upper-left and lower-right corners.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            /// <summary>
            /// The x-coordinate of the upper-left corner of the rectangle.
            /// </summary>
            public int Left;

            /// <summary>
            /// The y-coordinate of the upper-left corner of the rectangle.
            /// </summary>
            public int Top;

            /// <summary>
            /// The x-coordinate of the lower-right corner of the rectangle.
            /// </summary>
            public int Right;

            /// <summary>
            /// The y-coordinate of the lower-right corner of the rectangle.
            /// </summary>
            public int Bottom;
        }

        /// <summary>
        /// Contains information about a display monitor.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            /// <summary>
            /// The size of the structure, in bytes.
            /// </summary>
            public int cbSize;

            /// <summary>
            /// A <see cref="RECT"/> structure that specifies the display monitor rectangle in virtual-screen coordinates.
            /// </summary>
            public RECT rcMonitor;

            /// <summary>
            /// A <see cref="RECT"/> structure that specifies the work area rectangle of the display monitor in virtual-screen coordinates.
            /// </summary>
            public RECT rcWork;

            /// <summary>
            /// A set of flags that represent attributes of the display monitor.
            /// </summary>
            public uint dwFlags;
        }

        /// <summary>
        /// Defines the x- and y-coordinates of a point.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            /// <summary>
            /// The x-coordinate of the point.
            /// </summary>
            public int X;

            /// <summary>
            /// The y-coordinate of the point.
            /// </summary>
            public int Y;
        }

        /// <summary>
        /// Contains information about the maximized size and position and the minimum and maximum tracking size of a window,
        /// in physical pixels.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            /// <summary>
            /// Reserved; do not use.
            /// </summary>
            public POINT ptReserved;

            /// <summary>
            /// The maximized width (<see cref="POINT.X"/>) and height (<see cref="POINT.Y"/>) of the window.
            /// </summary>
            public POINT ptMaxSize;

            /// <summary>
            /// The position of the left side (<see cref="POINT.X"/>) and the top (<see cref="POINT.Y"/>) of the maximized window,
            /// relative to the top-left corner of the monitor.
            /// </summary>
            public POINT ptMaxPosition;

            /// <summary>
            /// The minimum tracking width (<see cref="POINT.X"/>) and height (<see cref="POINT.Y"/>) of the window.
            /// </summary>
            public POINT ptMinTrackSize;

            /// <summary>
            /// The maximum tracking width (<see cref="POINT.X"/>) and height (<see cref="POINT.Y"/>) of the window.
            /// </summary>
            public POINT ptMaxTrackSize;
        }

        /// <summary>
        /// Loads the current service configuration based on the Windows service name.
        /// </summary>
        /// <param name="serviceName">The Windows service name.</param>
        /// <returns>A task representing the asynchronous load operation.</returns>
        public Task LoadServiceConfigurationAsync(string serviceName)
            => _mainViewModel.LoadServiceConfigurationAsync(serviceName);

        /// <summary>
        /// Handles the <see cref="Window.Closed"/> event.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> object that contains the event data.</param>
        /// <remarks>
        /// This override ensures that when the main window is closed, all child processes
        /// spawned by the current process are terminated. This prevents orphaned processes
        /// from remaining in the system after the application exits.
        ///
        /// The method retrieves the current process ID and passes it to
        /// <see cref="IProcessKiller.KillChildren(int)"/> to terminate all descendants.
        /// Any exceptions thrown during this cleanup are caught and logged for debugging.
        /// </remarks>
        protected override void OnClosed(EventArgs e)
        {
            _hwndSource?.RemoveHook(WindowProc);
            _hwndSource = null;

            try
            {
                int currentPID;
                using (var current = Process.GetCurrentProcess())
                {
                    currentPID = current.Id;
                }
                _processKiller.KillChildren(currentPID);
            }
            catch (Exception ex)
            {
                Logger.Error("Error killing child processes.", ex);
            }

            _mainViewModel.Dispose();
            base.OnClosed(e);
        }

        /// <summary>
        /// Ensures the entire application process is terminated when the main window is closed.
        /// </summary>
        /// <param name="e">
        /// Provides data for the closing event.
        /// </param>
        /// <remarks>
        /// This explicitly calls <see cref="Application.Shutdown()"/> to guarantee
        /// that no background threads, timers, or hidden windows keep the process alive.
        /// </remarks>
        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);

            // No handler currently sets e.Cancel, so the guard is a placeholder for a future "confirm before closing" feature rather than an active check today.
            if (!e.Cancel)
            {
                // Saving now also flushes a resize whose debounced save is still pending
                _saveHeightTimer.Stop();
                SaveWindowHeight();
                Application.Current.Shutdown();
            }
        }
    }
}
