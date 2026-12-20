using System;

namespace Servy.UI.Helpers
{
    /// <summary>
    /// Computes the size and position Windows gives a main window of the Servy Desktop App or Servy Manager when it is
    /// maximized, so the maximized window fits the usable work area of the monitor that hosts it and still respects the
    /// window's maximum width.
    /// </summary>
    /// <remarks>
    /// Every coordinate is in physical pixels, as reported by the Win32 <c>GetMonitorInfo</c> function, and the results
    /// are the <c>ptMaxPosition</c> and <c>ptMaxSize</c> members of the Win32 <c>MINMAXINFO</c> structure that the
    /// window fills while it handles <c>WM_GETMINMAXINFO</c>. The methods are pure arithmetic, so they can be tested
    /// without a window or a monitor.
    /// </remarks>
    public static class MaximizedWindowFitter
    {
        /// <summary>
        /// Returns the position and size of the maximized window in physical pixels.
        /// </summary>
        /// <param name="monitorLeft">The left edge of the monitor rectangle (<c>rcMonitor.Left</c>) in virtual-screen pixels.</param>
        /// <param name="monitorTop">The top edge of the monitor rectangle (<c>rcMonitor.Top</c>) in virtual-screen pixels.</param>
        /// <param name="workLeft">The left edge of the monitor's work area (<c>rcWork.Left</c>) in virtual-screen pixels.</param>
        /// <param name="workTop">The top edge of the monitor's work area (<c>rcWork.Top</c>) in virtual-screen pixels.</param>
        /// <param name="workRight">The right edge of the monitor's work area (<c>rcWork.Right</c>) in virtual-screen pixels.</param>
        /// <param name="workBottom">The bottom edge of the monitor's work area (<c>rcWork.Bottom</c>) in virtual-screen pixels.</param>
        /// <param name="maxWidth">
        /// The maximum width of the window in WPF device-independent pixels (DIPs). A value that is not a finite
        /// positive number, such as <see cref="double.PositiveInfinity"/>, means the width is not limited.
        /// </param>
        /// <param name="dpiScaleX">
        /// The horizontal DPI scale of the window, for example <c>1.25</c> at 125% display scaling. A value that is not
        /// a finite positive number is treated as <c>1.0</c>.
        /// </param>
        /// <returns>
        /// <c>X</c> and <c>Y</c>, the position of the maximized window relative to the top-left corner of the monitor
        /// (the work area's offset from the monitor, so a taskbar on the top or left edge stays visible), and
        /// <c>Width</c> and <c>Height</c>, the size of the maximized window: the work-area width, capped at
        /// <paramref name="maxWidth"/> converted to physical pixels and rounded up, and the full work-area height.
        /// <see langword="null"/> when the work area has no width or no height.
        /// </returns>
        public static (int X, int Y, int Width, int Height)? GetMaximizedBounds(
            int monitorLeft,
            int monitorTop,
            int workLeft,
            int workTop,
            int workRight,
            int workBottom,
            double maxWidth,
            double dpiScaleX)
        {
            var workWidth = workRight - workLeft;
            var workHeight = workBottom - workTop;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return null;
            }

            if (double.IsNaN(dpiScaleX) || double.IsInfinity(dpiScaleX) || dpiScaleX <= 0)
            {
                dpiScaleX = 1.0;
            }

            var width = workWidth;
            if (!double.IsNaN(maxWidth) && !double.IsInfinity(maxWidth) && maxWidth > 0)
            {
                var maxWidthPixels = Math.Ceiling(maxWidth * dpiScaleX);
                if (maxWidthPixels < workWidth)
                {
                    width = (int)maxWidthPixels;
                }
            }

            return (workLeft - monitorLeft, workTop - monitorTop, width, workHeight);
        }
    }
}
