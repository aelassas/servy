using Servy.UI.Resources;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Servy.UI.Helpers
{
    /// <summary>
    /// Provides utility methods for WPF visual-tree traversal and for formatting durations, numbers, and row information.
    /// </summary>
    public static class Helper
    {
        /// <summary>
        /// Recursively searches the WPF visual tree below <paramref name="parent"/> for the first
        /// descendant of type <typeparamref name="T"/>, depth-first in child order.
        /// Typical use: locating the <see cref="ScrollViewer"/> inside a templated list control.
        /// </summary>
        /// <typeparam name="T">The type of the visual child to find.</typeparam>
        /// <param name="parent">The parent object to start the search from.</param>
        /// <returns>The found child of type T, or null if not found.</returns>
        public static T GetVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var res = GetVisualChild<T>(child);
                if (res != null) return res;
            }
            return null;
        }

        /// <summary>
        /// Determines whether <paramref name="source"/> is <paramref name="ancestor"/> itself or lies inside its tree.
        /// </summary>
        /// <param name="source">The element to start from, for example the original source of a mouse event.</param>
        /// <param name="ancestor">The element to look for.</param>
        /// <returns>
        /// <see langword="true"/> if the walk up from <paramref name="source"/> reaches <paramref name="ancestor"/>;
        /// otherwise, <see langword="false"/>, also when <paramref name="source"/> is <see langword="null"/>.
        /// </returns>
        /// <remarks>
        /// A content element such as a <see cref="System.Windows.Documents.Run"/> is not a visual, and
        /// <see cref="VisualTreeHelper.GetParent"/> throws for it, so its parent comes from the logical tree.
        /// </remarks>
        public static bool IsSelfOrDescendantOf(DependencyObject source, DependencyObject ancestor)
        {
            while (source != null)
            {
                if (ReferenceEquals(source, ancestor))
                    return true;

                source = (source is Visual || source is Visual3D)
                    ? VisualTreeHelper.GetParent(source)
                    : LogicalTreeHelper.GetParent(source);
            }

            return false;
        }

        /// <summary>
        /// Formats a <see cref="TimeSpan"/> into a human-readable string, omitting zero-value components.
        /// Prepends a negative sign <c>-</c> for negative durations.
        /// </summary>
        /// <param name="duration">The duration to format.</param>
        /// <returns>
        /// A formatted string such as <c>1h 5s</c>, <c>15s</c>, <c>-3m 10s</c>, or <c>0ms</c> when the
        /// duration is zero or shorter than one millisecond in either direction.
        /// </returns>
        /// <remarks>
        /// Each component is written with its short unit format from the UI language
        /// (<see cref="Strings.Unit_HoursShort"/>, <see cref="Strings.Unit_MinutesShort"/>,
        /// <see cref="Strings.Unit_SecondsShort"/> and <see cref="Strings.Unit_MillisecondsShort"/>),
        /// so the examples above are the English output and another UI language writes its own units.
        /// </remarks>
        public static string FormatDuration(TimeSpan duration)
        {
            bool isNegative = duration < TimeSpan.Zero;
            TimeSpan absDuration = duration.Duration(); // Gets absolute value

            var parts = new List<string>();

            // 1. Capture total hours (handling durations > 24h)
            if ((int)absDuration.TotalHours > 0)
            {
                parts.Add(FormatUnit(Strings.Unit_HoursShort, (int)absDuration.TotalHours));
            }

            // 2. Capture minutes (0-59)
            if (absDuration.Minutes > 0)
            {
                parts.Add(FormatUnit(Strings.Unit_MinutesShort, absDuration.Minutes));
            }

            // 3. Capture seconds (0-59)
            if (absDuration.Seconds > 0)
            {
                parts.Add(FormatUnit(Strings.Unit_SecondsShort, absDuration.Seconds));
            }

            // 4. Capture milliseconds (0-999)
            if (absDuration.Milliseconds > 0)
            {
                parts.Add(FormatUnit(Strings.Unit_MillisecondsShort, absDuration.Milliseconds));
            }

            if (parts.Count == 0)
            {
                return FormatUnit(Strings.Unit_MillisecondsShort, 0);
            }

            string formatted = string.Join(" ", parts);
            return isNegative ? $"-{formatted}" : formatted;
        }

        /// <summary>
        /// Writes <paramref name="value"/> into the localized short unit format <paramref name="unitFormat"/>,
        /// for example <c>{0}h</c> in English.
        /// </summary>
        /// <param name="unitFormat">The unit format resource, with <c>{0}</c> standing for the number.</param>
        /// <param name="value">The non-negative number of units.</param>
        /// <returns>The number followed or preceded by its unit, as the UI language writes it.</returns>
        private static string FormatUnit(string unitFormat, int value)
        {
            return string.Format(CultureInfo.CurrentUICulture, unitFormat, value);
        }

        /// <summary>
        /// Formats an integer with the thousands separator of the UI language
        /// (<see cref="CultureInfo.CurrentUICulture"/>).
        /// </summary>
        /// <param name="number">The number to format.</param>
        /// <returns>
        /// A string containing the formatted number.
        /// For example: <c>1,234</c> or <c>1,000,000</c> in English, <c>1.234</c> in German.
        /// </returns>
        public static string FormatNumber(int number)
        {
            return number.ToString("N0", CultureInfo.CurrentUICulture);
        }

        /// <summary>
        /// Generates a message describing how many rows were processed within a given duration.
        /// </summary>
        /// <param name="count">The number of items processed.</param>
        /// <param name="duration">The time taken for the operation.</param>
        /// <param name="noneFormat">Template for zero items (e.g. "No services loaded in {1}").</param>
        /// <param name="oneFormat">Template for one item (e.g. "Loaded 1 service in {1}").</param>
        /// <param name="manyFormat">Template for multiple items (e.g. "Loaded {0} services in {1}").</param>
        /// <returns>
        /// The matching template filled with the formatted count and duration; with the Manager's
        /// English footer templates, a string such as:
        /// <c>No services loaded in 500ms</c>,
        /// <c>Loaded 1 service in 2s</c>,
        /// <c>Found 1,234 logs in 1m 20s</c>.
        /// </returns>
        public static string GetRowsInfo(
            int count,
            TimeSpan duration,
            string noneFormat,
            string oneFormat,
            string manyFormat)
        {
            var durationText = FormatDuration(duration);
            var countText = FormatNumber(count);

            if (count == 0)
            {
                return string.Format(noneFormat, countText, durationText);
            }

            if (count == 1)
            {
                return string.Format(oneFormat, countText, durationText);
            }

            // Pass the formatted count and the duration to the plural template
            return string.Format(manyFormat, countText, durationText);
        }

        /// <summary>
        /// Determines whether <paramref name="source"/> is <paramref name="ancestor"/> or a visual descendant of it.
        /// </summary>
        /// <param name="source">The element to test.</param>
        /// <param name="ancestor">The potential ancestor element.</param>
        /// <returns>
        /// <see langword="true"/> if <paramref name="source"/> is <paramref name="ancestor"/> or a descendant of it;
        /// otherwise <see langword="false"/>.
        /// </returns>
        public static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
        {
            if (source == null || ancestor == null)
            {
                return false;
            }

            for (DependencyObject current = source; current != null;)
            {
                if (ReferenceEquals(current, ancestor))
                {
                    return true;
                }

                current = (current is Visual || current is Visual3D)
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }

            return false;
        }
    }
}
