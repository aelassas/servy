using System;
using System.Globalization;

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
        /// The delay in milliseconds between the last height change caused by the user and the save of the new height,
        /// so dragging a window border writes the settings once instead of on every pixel change.
        /// </summary>
        public const int ResizeSaveDebounceMilliseconds = 400;

        /// <summary>
        /// The format applied to a persisted window height: at most two decimals, no trailing zeros.
        /// </summary>
        private const string PersistedHeightFormat = "0.##";

        /// <summary>
        /// Returns the height the window would like to have on a monitor, before it is fitted to the work area.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the monitor in DIPs.</param>
        /// <param name="currentHeight">The height to keep on a smaller monitor in DIPs: the height the window is declared with.</param>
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

        /// <summary>
        /// Parses the window height persisted by a previous session.
        /// </summary>
        /// <param name="value">
        /// The persisted height in DIPs, written with the invariant culture, or <see langword="null"/> or empty when nothing is persisted.
        /// </param>
        /// <param name="height">The parsed height when the method returns <see langword="true"/>; otherwise 0.</param>
        /// <returns>
        /// <see langword="true"/> when <paramref name="value"/> is a finite number of at least <see cref="MinimumFallbackWindowHeight"/>;
        /// <see langword="false"/> when it is missing, not a number, not finite, or smaller, for example in a corrupted settings file.
        /// </returns>
        public static bool TryParseSavedHeight(string value, out double height)
        {
            height = 0;

            double parsed;
            if (string.IsNullOrWhiteSpace(value)
                || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || double.IsNaN(parsed)
                || double.IsInfinity(parsed)
                || parsed < MinimumFallbackWindowHeight)
            {
                return false;
            }

            height = parsed;
            return true;
        }

        /// <summary>
        /// Returns the height the window would like to have when it opens, before it is fitted to the work area.
        /// </summary>
        /// <param name="savedHeight">The height persisted by a previous session, see <see cref="TryParseSavedHeight(string, out double)"/>.</param>
        /// <param name="monitorHeight">The total vertical height of the monitor in DIPs.</param>
        /// <param name="currentHeight">The height the window is declared with, in DIPs, not the height an earlier startup pass gave it.</param>
        /// <returns>
        /// The persisted height when it is valid; otherwise the default from <see cref="GetPreferredHeight(double, double)"/>.
        /// </returns>
        public static double GetStartupPreferredHeight(string savedHeight, double monitorHeight, double currentHeight)
        {
            double height;
            return TryParseSavedHeight(savedHeight, out height)
                ? height
                : GetPreferredHeight(monitorHeight, currentHeight);
        }

        /// <summary>
        /// Returns the window height to persist after a resize or when the window closes, in its persisted form.
        /// </summary>
        /// <param name="height">The current height of the window in DIPs.</param>
        /// <param name="restoreBoundsHeight">The height of the window's restore bounds in DIPs, its height in the normal state.</param>
        /// <param name="isNormalState">
        /// <see langword="true"/> when the window is neither minimized nor maximized, so <paramref name="height"/> is its normal height.
        /// </param>
        /// <returns>
        /// <paramref name="height"/> in the normal state, otherwise <paramref name="restoreBoundsHeight"/>, written with the invariant
        /// culture and at most two decimals; <see langword="null"/> when that value is not a finite positive number, in which case
        /// nothing is persisted.
        /// </returns>
        public static string FormatHeightToSave(double height, double restoreBoundsHeight, bool isNormalState)
        {
            var value = isNormalState ? height : restoreBoundsHeight;
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
            {
                return null;
            }

            return value.ToString(PersistedHeightFormat, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Tells whether the window still has the height the "Reset window layout" menu item gave it, so neither closing it nor
        /// the debounced save may persist that height.
        /// </summary>
        /// <param name="height">The current height of the window in DIPs.</param>
        /// <param name="restoreBoundsHeight">The height of the window's restore bounds in DIPs, its height in the normal state.</param>
        /// <param name="isNormalState">
        /// <see langword="true"/> when the window is neither minimized nor maximized, so <paramref name="height"/> is its normal height.
        /// </param>
        /// <param name="resetHeight">
        /// The height the "Reset window layout" menu item last gave the window, or <see langword="null"/> when it was not used or the
        /// user has resized the window since.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when <paramref name="resetHeight"/> is set and equals the normal height of the window, which is
        /// <paramref name="height"/> in the normal state and <paramref name="restoreBoundsHeight"/> when the window is minimized or
        /// maximized (the value <see cref="FormatHeightToSave(double, double, bool)"/> would persist); otherwise <see langword="false"/>.
        /// </returns>
        public static bool IsResetHeight(double height, double restoreBoundsHeight, bool isNormalState, double? resetHeight)
        {
            var normalHeight = isNormalState ? height : restoreBoundsHeight;
            return resetHeight.HasValue && resetHeight.Value.Equals(normalHeight);
        }

        /// <summary>
        /// Tells whether a height change of the window must schedule the debounced save of its height, so a height the user
        /// gives the window survives an abrupt end of the process.
        /// </summary>
        /// <param name="height">The new height of the window in DIPs.</param>
        /// <param name="isNormalState">
        /// <see langword="true"/> when the window is neither minimized nor maximized, so <paramref name="height"/> is its normal height.
        /// </param>
        /// <param name="programmaticHeight">
        /// The height the window code itself last gave the window (at startup, after a DPI change, or from the "Reset window layout"
        /// menu item), or <see langword="null"/> when the user has resized the window since.
        /// </param>
        /// <param name="resetHeight">
        /// The height the "Reset window layout" menu item last gave the window, or <see langword="null"/> when it was not used or the
        /// user has resized the window since.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the window is in the normal state, <paramref name="height"/> differs from
        /// <paramref name="programmaticHeight"/>, <see cref="IsResetHeight(double, double, bool, double?)"/> is <see langword="false"/>
        /// for it, and <see cref="FormatHeightToSave(double, double, bool)"/> would persist it; otherwise <see langword="false"/>.
        /// </returns>
        public static bool ShouldScheduleSave(double height, bool isNormalState, double? programmaticHeight, double? resetHeight)
        {
            return isNormalState
                && !(programmaticHeight.HasValue && programmaticHeight.Value.Equals(height))
                && !IsResetHeight(height, height, isNormalState, resetHeight)
                && FormatHeightToSave(height, height, isNormalState) != null;
        }

        /// <summary>
        /// Decides what a height change of the window does: whether it schedules the debounced save of the height, and which
        /// height markers the window keeps afterwards.
        /// </summary>
        /// <param name="height">The new height of the window in DIPs.</param>
        /// <param name="isNormalState">
        /// <see langword="true"/> when the window is neither minimized nor maximized, so <paramref name="height"/> is its normal height.
        /// </param>
        /// <param name="programmaticHeight">
        /// The height the window code itself last gave the window, or <see langword="null"/> when the user has resized the window since.
        /// </param>
        /// <param name="resetHeight">
        /// The height the "Reset window layout" menu item last gave the window, or <see langword="null"/> when it was not used or the
        /// user has resized the window since.
        /// </param>
        /// <returns>
        /// When <see cref="ShouldScheduleSave(double, bool, double?, double?)"/> accepts the change as one the user made, a save to
        /// schedule and both markers retired (<see langword="null"/>), so a later return to the reset height is saved like any other
        /// height; otherwise no save and both markers unchanged.
        /// </returns>
        public static (bool ScheduleSave, double? ProgrammaticHeight, double? ResetHeight) ApplyHeightChange(
            double height, bool isNormalState, double? programmaticHeight, double? resetHeight)
        {
            return ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight)
                ? (true, (double?)null, (double?)null)
                : (false, programmaticHeight, resetHeight);
        }

        /// <summary>
        /// Computes the default layout the "Reset window layout" menu item restores on a monitor.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the monitor in DIPs.</param>
        /// <param name="defaultHeight">The height the window is declared with, in DIPs.</param>
        /// <param name="workAreaTop">The top coordinate of the usable work area in DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area in DIPs.</param>
        /// <returns>
        /// The default preferred height fitted to the work area (see <see cref="FitHeight(double, double)"/>), the minimum height for it
        /// (see <see cref="FitMinHeight(double)"/>), and the top coordinate that centers the window vertically in the work area, moved by
        /// <see cref="FitTop(double, double, double, double)"/> so the window stays inside it, or pinned to <paramref name="workAreaTop"/>
        /// when the window is taller than the work area.
        /// </returns>
        public static (double Height, double MinHeight, double Top) GetResetLayout(
            double monitorHeight, double defaultHeight, double workAreaTop, double workAreaHeight)
        {
            var height = FitHeight(GetPreferredHeight(monitorHeight, defaultHeight), workAreaHeight);
            var centeredTop = workAreaTop + ((workAreaHeight - height) / 2);

            return (height, FitMinHeight(height), FitTop(centeredTop, height, workAreaTop, workAreaHeight));
        }
    }
}
