using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.ViewModels;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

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
        /// The minimum vertical monitor resolution threshold in DIPs to trigger expanded window height.
        /// </summary>
        private const double FullHdScreenHeightThreshold = 1080;

        /// <summary>
        /// The preferred window height in DIPs for displays meeting or exceeding Full HD vertical resolution.
        /// </summary>
        private const double FullHdPreferredWindowHeight = 810;

        /// <summary>
        /// The default minimum window height in DIPs on smaller or high-DPI viewports.
        /// </summary>
        private const double DefaultMinWindowHeight = 480;

        /// <summary>
        /// The absolute floor for minimum window height in DIPs on extremely constrained viewports.
        /// </summary>
        private const double MinimumFallbackWindowHeight = 320;

        /// <summary>
        /// The safety margin in DIPs to keep window borders clear of the taskbar and work-area edges.
        /// </summary>
        private const double WorkAreaVerticalMargin = 16;

        /// <summary>
        /// Flag passed to <see cref="MonitorFromWindow"/> to select the monitor nearest to the window.
        /// </summary>
        private const uint MonitorDefaultToNearest = 2;

        /// <summary>
        /// The primary view model acting as the <see cref="FrameworkElement.DataContext"/> for this window.
        /// </summary>
        private readonly MainViewModel _mainViewModel;

        /// <summary>
        /// The service responsible for terminating child processes when the window closes.
        /// </summary>
        private readonly IProcessKiller _processKiller;

        /// <summary>
        /// Initializes a new instance of the <see cref="MainWindow"/> class using constructor injection.
        /// </summary>
        /// <param name="mainViewModel">The primary <see cref="FrameworkElement.DataContext"/> for the application.</param>
        /// <param name="processKiller">The service responsible for terminating child processes.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="mainViewModel"/> or <paramref name="processKiller"/> is <see langword="null"/>.
        /// </exception>
        public MainWindow(MainViewModel mainViewModel, IProcessKiller processKiller)
        {
            InitializeComponent();

            AdjustWindowDimensionsForMonitor(
                SystemParameters.PrimaryScreenHeight,
                SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Height);

            _mainViewModel = mainViewModel ?? throw new ArgumentNullException(nameof(mainViewModel));
            _processKiller = processKiller ?? throw new ArgumentNullException(nameof(processKiller));
            DataContext = _mainViewModel;
        }

        /// <summary>
        /// Raises the <see cref="Window.SourceInitialized"/> event and adjusts window height constraints
        /// to fit the usable work area of the monitor hosting the window.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> object that contains the event data.</param>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var (monitorHeight, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            AdjustWindowDimensionsForMonitor(monitorHeight, workAreaTop, workAreaHeight);
        }

        /// <summary>
        /// Adjusts <see cref="FrameworkElement.MinHeight"/>, <see cref="FrameworkElement.Height"/>, and <see cref="Window.Top"/>
        /// so the window uses the expanded height on Full HD+ displays while never exceeding the monitor's usable work area.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the target monitor in WPF DIPs.</param>
        /// <param name="workAreaTop">The top coordinate of the usable work area in WPF DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area (excluding taskbars) in WPF DIPs.</param>
        private void AdjustWindowDimensionsForMonitor(double monitorHeight, double workAreaTop, double workAreaHeight)
        {
            if (workAreaHeight <= 0)
            {
                return;
            }

            var maxAllowedHeight = Math.Max(MinimumFallbackWindowHeight, workAreaHeight - WorkAreaVerticalMargin);
            var preferredHeight = monitorHeight >= FullHdScreenHeightThreshold
                ? FullHdPreferredWindowHeight
                : Height;

            var targetHeight = Math.Min(preferredHeight, maxAllowedHeight);
            var targetMinHeight = Math.Min(DefaultMinWindowHeight, targetHeight);

            MinHeight = targetMinHeight;
            Height = targetHeight;

            var workAreaBottom = workAreaTop + workAreaHeight;
            if (!double.IsNaN(Top) && Top + Height > workAreaBottom)
            {
                Top = Math.Max(workAreaTop, workAreaBottom - Height);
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
                Application.Current.Shutdown();
            }
        }
    }
}
