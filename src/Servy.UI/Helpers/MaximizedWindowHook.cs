using Servy.Core.Logging;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Servy.UI.Helpers
{
    /// <summary>
    /// Fits a maximized main window of the Servy Desktop App or Servy Manager to the work area of its monitor by handling
    /// the Win32 <c>WM_GETMINMAXINFO</c> message, and applies the window's minimum width and height and its maximum width to its
    /// tracking size.
    /// </summary>
    /// <remarks>
    /// The size arithmetic is in <see cref="MaximizedWindowFitter"/>. This class holds the Win32 half that both windows
    /// share: the window procedure hook, the <c>user32.dll</c> imports and the interop structures.
    /// </remarks>
    public sealed class MaximizedWindowHook : IDisposable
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
        /// The window whose maximized bounds and tracking size are fitted.
        /// </summary>
        private readonly Window _window;

        /// <summary>
        /// The window source that <see cref="WindowProc(IntPtr, int, IntPtr, IntPtr, ref bool)"/> is attached to, or
        /// <see langword="null"/> after <see cref="Dispose"/>.
        /// </summary>
        private HwndSource _hwndSource;

        /// <summary>
        /// Initializes a new instance of the <see cref="MaximizedWindowHook"/> class and attaches
        /// <see cref="WindowProc(IntPtr, int, IntPtr, IntPtr, ref bool)"/> to <paramref name="hwndSource"/>.
        /// </summary>
        /// <param name="window">The window whose maximized bounds and tracking size are fitted.</param>
        /// <param name="hwndSource">The window source of <paramref name="window"/>.</param>
        private MaximizedWindowHook(Window window, HwndSource hwndSource)
        {
            _window = window;
            _hwndSource = hwndSource;
            _hwndSource.AddHook(WindowProc);
        }

        /// <summary>
        /// Attaches the hook to the window source of <paramref name="window"/>, so the maximized window fits the work area of
        /// the monitor hosting it.
        /// </summary>
        /// <param name="window">
        /// The window whose maximized bounds and tracking size are fitted. Call this from
        /// <see cref="Window.OnSourceInitialized(EventArgs)"/> or later, once the window has a window source.
        /// </param>
        /// <returns>
        /// The attached hook, to be disposed when the window closes, or <see langword="null"/> when the window has no
        /// window source yet.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="window"/> is <see langword="null"/>.</exception>
        public static MaximizedWindowHook Attach(Window window)
        {
            if (window == null)
            {
                throw new ArgumentNullException(nameof(window));
            }

            return PresentationSource.FromVisual(window) is HwndSource hwndSource
                ? new MaximizedWindowHook(window, hwndSource)
                : null;
        }

        /// <summary>
        /// Removes the hook from the window source. Calling it more than once has no further effect.
        /// </summary>
        public void Dispose()
        {
            _hwndSource?.RemoveHook(WindowProc);
            _hwndSource = null;
        }

        /// <summary>
        /// Retrieves the monitor rectangle and the work area of the display monitor nearest to a window, in physical
        /// virtual-screen pixels.
        /// </summary>
        /// <param name="hwnd">The handle of the window.</param>
        /// <param name="monitor">When this method returns <see langword="true"/>, the monitor rectangle (<c>rcMonitor</c>).</param>
        /// <param name="workArea">
        /// When this method returns <see langword="true"/>, the work area of the monitor (<c>rcWork</c>), which excludes the
        /// taskbar and docked application bars.
        /// </param>
        /// <returns><see langword="true"/> if the monitor could be queried; otherwise <see langword="false"/>.</returns>
        public static bool TryGetMonitorRects(IntPtr hwnd, out Int32Rect monitor, out Int32Rect workArea)
        {
            monitor = Int32Rect.Empty;
            workArea = Int32Rect.Empty;

            var hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero)
            {
                return false;
            }

            var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(hMonitor, ref monitorInfo))
            {
                return false;
            }

            monitor = ToInt32Rect(monitorInfo.rcMonitor);
            workArea = ToInt32Rect(monitorInfo.rcWork);
            return true;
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
        /// Writes the maximized bounds and tracking size of the window, for the monitor hosting it, into the
        /// <see cref="MINMAXINFO"/> structure of a <see cref="WmGetMinMaxInfo"/> message.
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
                if (!TryGetMonitorRects(hwnd, out var monitor, out var workArea))
                {
                    return false;
                }

                var dpiScaleX = _hwndSource?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                var dpiScaleY = _hwndSource?.CompositionTarget?.TransformToDevice.M22 ?? dpiScaleX;
                return WriteMinMaxInfo(
                    lParam,
                    monitor,
                    workArea,
                    _window.MinWidth,
                    _window.MinHeight,
                    _window.MaxWidth,
                    dpiScaleX,
                    dpiScaleY);
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to fit the maximized window to the work area: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Writes the maximized size and position computed by
        /// <see cref="MaximizedWindowFitter.GetMaximizedBounds(int, int, int, int, int, int, double, double)"/> into a
        /// <see cref="MINMAXINFO"/> structure, together with the minimum tracking size from <paramref name="minWidth"/> and
        /// <paramref name="minHeight"/> and, when <paramref name="maxWidth"/> is set, a maximum tracking width equal to the
        /// maximized width.
        /// </summary>
        /// <param name="lParam">A pointer to the <see cref="MINMAXINFO"/> structure, as Windows filled it.</param>
        /// <param name="monitor">The monitor rectangle in physical virtual-screen pixels.</param>
        /// <param name="workArea">The work area of the monitor in physical virtual-screen pixels.</param>
        /// <param name="minWidth">The minimum width of the window in DIPs; not applied unless it is a finite positive number.</param>
        /// <param name="minHeight">The minimum height of the window in DIPs; not applied unless it is a finite positive number.</param>
        /// <param name="maxWidth">The maximum width of the window in DIPs; not applied unless it is a finite positive number.</param>
        /// <param name="dpiScaleX">The horizontal DPI scale of the window.</param>
        /// <param name="dpiScaleY">The vertical DPI scale of the window.</param>
        /// <remarks>
        /// Members of the structure that are not written keep the values Windows gave them. The structure is not changed at
        /// all when the work area has no width or no height.
        /// </remarks>
        /// <returns><see langword="true"/> if the structure was written; otherwise <see langword="false"/>.</returns>
        private static bool WriteMinMaxInfo(
            IntPtr lParam,
            Int32Rect monitor,
            Int32Rect workArea,
            double minWidth,
            double minHeight,
            double maxWidth,
            double dpiScaleX,
            double dpiScaleY)
        {
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(
                monitor.X,
                monitor.Y,
                workArea.X,
                workArea.Y,
                workArea.X + workArea.Width,
                workArea.Y + workArea.Height,
                maxWidth,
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

            if (!double.IsNaN(minWidth) && !double.IsInfinity(minWidth) && minWidth > 0)
            {
                minMaxInfo.ptMinTrackSize.X = (int)Math.Ceiling(minWidth * dpiScaleX);
            }

            if (!double.IsNaN(minHeight) && !double.IsInfinity(minHeight) && minHeight > 0)
            {
                minMaxInfo.ptMinTrackSize.Y = (int)Math.Ceiling(minHeight * dpiScaleY);
            }

            if (!double.IsNaN(maxWidth) && !double.IsInfinity(maxWidth) && maxWidth > 0)
            {
                minMaxInfo.ptMaxTrackSize.X = bounds.Value.Width;
            }

            Marshal.StructureToPtr(minMaxInfo, lParam, false);
            return true;
        }

        /// <summary>
        /// Converts a Win32 <see cref="RECT"/> into an <see cref="Int32Rect"/> with the same position and size.
        /// </summary>
        /// <param name="rect">The rectangle to convert.</param>
        /// <returns>An <see cref="Int32Rect"/> at the upper-left corner of <paramref name="rect"/>, with its width and height.</returns>
        private static Int32Rect ToInt32Rect(RECT rect)
            => new Int32Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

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
    }
}
