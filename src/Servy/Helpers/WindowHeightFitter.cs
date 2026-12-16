using System;

namespace Servy.Helpers
{
    /// <summary>
    /// Computes the height constraints and vertical position that keep the Service Editor window
    /// inside the usable work area of the monitor that hosts it.
    /// </summary>
    /// <remarks>
    /// Every value is in WPF device-independent pixels (DIPs). The methods are pure arithmetic, so the
    /// window code converts the Win32 monitor metrics to DIPs before it calls them.
    /// </remarks>
    public static class WindowHeightFitter
    {
        /// <summary>
        /// The minimum vertical monitor height in DIPs at which the expanded window height is preferred.
        /// </summary>
        public const double FullHdScreenHeightThreshold = 1080;

        /// <summary>
        /// The preferred window height in DIPs on monitors at least <see cref="FullHdScreenHeightThreshold"/> DIPs tall.
        /// </summary>
        public const double FullHdPreferredWindowHeight = 810;

        /// <summary>
        /// The default minimum window height in DIPs on smaller or high-DPI viewports.
        /// </summary>
        public const double DefaultMinWindowHeight = 480;

        /// <summary>
        /// The absolute floor for the window height in DIPs on extremely constrained viewports.
        /// </summary>
        public const double MinimumFallbackWindowHeight = 320;

        /// <summary>
        /// The safety margin in DIPs that keeps the window borders clear of the taskbar and work-area edges.
        /// </summary>
        public const double WorkAreaVerticalMargin = 16;

        /// <summary>
        /// Returns the height the window would like to have on a monitor, before it is fitted to the work area.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the monitor in DIPs.</param>
        /// <param name="currentHeight">The current height of the window in DIPs.</param>
        /// <returns>
        /// <see cref="FullHdPreferredWindowHeight"/> when <paramref name="monitorHeight"/> is at least
        /// <see cref="FullHdScreenHeightThreshold"/>; otherwise <paramref name="currentHeight"/>.
        /// </returns>
        public static double GetPreferredHeight(double monitorHeight, double currentHeight)
        {
            return monitorHeight >= FullHdScreenHeightThreshold
                ? FullHdPreferredWindowHeight
                : currentHeight;
        }

        /// <summary>
        /// Fits a preferred window height to the usable height of a monitor's work area.
        /// </summary>
        /// <param name="preferredHeight">The height the window would like to have, in DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area (excluding taskbars) in DIPs.</param>
        /// <returns>
        /// <paramref name="preferredHeight"/>, capped at <paramref name="workAreaHeight"/> minus
        /// <see cref="WorkAreaVerticalMargin"/>, and never capped below <see cref="MinimumFallbackWindowHeight"/>.
        /// </returns>
        public static double FitHeight(double preferredHeight, double workAreaHeight)
        {
            var maxAllowedHeight = Math.Max(MinimumFallbackWindowHeight, workAreaHeight - WorkAreaVerticalMargin);
            return Math.Min(preferredHeight, maxAllowedHeight);
        }

        /// <summary>
        /// Returns the minimum window height to enforce for a window of the given fitted height.
        /// </summary>
        /// <param name="fittedHeight">The window height returned by <see cref="FitHeight(double, double)"/>, in DIPs.</param>
        /// <returns>
        /// <see cref="DefaultMinWindowHeight"/>, lowered to <paramref name="fittedHeight"/> when the fitted height is smaller,
        /// so the minimum never forces the window past the work area.
        /// </returns>
        public static double FitMinHeight(double fittedHeight)
        {
            return Math.Min(DefaultMinWindowHeight, fittedHeight);
        }

        /// <summary>
        /// Moves the top edge of the window so the whole window lies inside the work area vertically.
        /// </summary>
        /// <param name="top">The current top coordinate of the window in DIPs (virtual-screen coordinates, which can be negative).</param>
        /// <param name="height">The height of the window in DIPs.</param>
        /// <param name="workAreaTop">The top coordinate of the usable work area in DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area in DIPs.</param>
        /// <returns>
        /// <paramref name="top"/> when the window already fits; otherwise the nearest top coordinate that keeps the window
        /// inside the work area. When the window is taller than the work area, its top edge is placed at
        /// <paramref name="workAreaTop"/> so the title bar stays reachable.
        /// </returns>
        public static double FitTop(double top, double height, double workAreaTop, double workAreaHeight)
        {
            var lowestTop = workAreaTop + workAreaHeight - height;
            return Math.Max(workAreaTop, Math.Min(top, lowestTop));
        }
    }
}
