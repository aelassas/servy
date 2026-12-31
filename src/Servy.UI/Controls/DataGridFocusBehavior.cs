using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Servy.UI.Controls
{
    /// <summary>
    /// Tracks whether focus navigation inside a <see cref="DataGrid"/> is driven by keyboard navigation keys or mouse
    /// input, exposing an inheritable attached property so cell templates can display a keyboard-only focus cue.
    /// </summary>
    public static class DataGridFocusBehavior
    {
        /// <summary>
        /// Identifies the inheritable <c>ShowKeyboardFocusCue</c> attached dependency property.
        /// Set to <see langword="true"/> on keyboard navigation keys and cleared on <see cref="Key.Escape"/> and on mouse button presses.
        /// </summary>
        public static readonly DependencyProperty ShowKeyboardFocusCueProperty =
            DependencyProperty.RegisterAttached(
                "ShowKeyboardFocusCue",
                typeof(bool),
                typeof(DataGridFocusBehavior),
                new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

        /// <summary>
        /// Identifies the <c>TrackKeyboardFocus</c> attached dependency property.
        /// When set to <see langword="true"/> on a <see cref="DataGrid"/>, attaches handlers that maintain
        /// <see cref="ShowKeyboardFocusCueProperty"/> based on user input.
        /// </summary>
        public static readonly DependencyProperty TrackKeyboardFocusProperty =
            DependencyProperty.RegisterAttached(
                "TrackKeyboardFocus",
                typeof(bool),
                typeof(DataGridFocusBehavior),
                new PropertyMetadata(false, OnTrackKeyboardFocusChanged));

        /// <summary>
        /// Gets a value indicating whether the keyboard focus cue should be displayed for the specified element.
        /// </summary>
        /// <param name="obj">The dependency object to read the property value from.</param>
        /// <returns><see langword="true"/> if the keyboard focus cue should be shown; otherwise <see langword="false"/>.</returns>
        public static bool GetShowKeyboardFocusCue(DependencyObject obj) =>
            (bool)obj.GetValue(ShowKeyboardFocusCueProperty);

        /// <summary>
        /// Sets a value indicating whether the keyboard focus cue should be displayed for the specified element.
        /// </summary>
        /// <param name="obj">The dependency object to set the property value on.</param>
        /// <param name="value"><see langword="true"/> to show the keyboard focus cue; otherwise <see langword="false"/>.</param>
        public static void SetShowKeyboardFocusCue(DependencyObject obj, bool value) =>
            obj.SetValue(ShowKeyboardFocusCueProperty, value);

        /// <summary>
        /// Gets a value indicating whether keyboard-versus-mouse focus tracking is enabled on the specified element.
        /// </summary>
        /// <param name="obj">The dependency object to read the property value from.</param>
        /// <returns><see langword="true"/> if tracking is enabled; otherwise <see langword="false"/>.</returns>
        public static bool GetTrackKeyboardFocus(DependencyObject obj) =>
            (bool)obj.GetValue(TrackKeyboardFocusProperty);

        /// <summary>
        /// Enables or disables keyboard-versus-mouse focus tracking on the specified element.
        /// </summary>
        /// <param name="obj">The dependency object to set the property value on.</param>
        /// <param name="value"><see langword="true"/> to enable tracking; otherwise <see langword="false"/>.</param>
        public static void SetTrackKeyboardFocus(DependencyObject obj, bool value) =>
            obj.SetValue(TrackKeyboardFocusProperty, value);

        /// <summary>
        /// Subscribes or unsubscribes preview input handlers when <see cref="TrackKeyboardFocusProperty"/> changes on a <see cref="DataGrid"/>.
        /// </summary>
        /// <param name="d">The dependency object on which the property changed.</param>
        /// <param name="e">The event arguments containing the old and new property values.</param>
        private static void OnTrackKeyboardFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not DataGrid grid) return;

            if ((bool)e.NewValue)
            {
                grid.PreviewKeyDown += OnPreviewKeyDown;
                grid.PreviewMouseDown += OnPreviewMouseDown;
            }
            else
            {
                grid.PreviewKeyDown -= OnPreviewKeyDown;
                grid.PreviewMouseDown -= OnPreviewMouseDown;
            }
        }

        /// <summary>
        /// Updates <see cref="ShowKeyboardFocusCueProperty"/> when a key is pressed inside the <see cref="DataGrid"/>:
        /// clears it on <see cref="Key.Escape"/> and enables it on keyboard navigation keys (<see cref="Key.Tab"/>,
        /// arrow keys, <see cref="Key.Home"/>, <see cref="Key.End"/>, <see cref="Key.PageUp"/>, and <see cref="Key.PageDown"/>).
        /// Modifier keys (such as Ctrl, Shift, and Alt) are ignored so Ctrl+Click interactions do not trigger the focus cue.
        /// </summary>
        /// <param name="sender">The <see cref="DataGrid"/> that raised the event.</param>
        /// <param name="e">The key event arguments.</param>
        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Only OnTrackKeyboardFocusChanged subscribes this handler, and only on a DataGrid, so the cast cannot fail
            if (e.Key == Key.Escape)
            {
                SetShowKeyboardFocusCue((DataGrid)sender, false);
                return;
            }

            if (e.Key is Key.Tab
                or Key.Up or Key.Down or Key.Left or Key.Right
                or Key.Home or Key.End
                or Key.PageUp or Key.PageDown)
            {
                SetShowKeyboardFocusCue((DataGrid)sender, true);
            }
        }

        /// <summary>
        /// Clears <see cref="ShowKeyboardFocusCueProperty"/> when any mouse button is pressed inside the <see cref="DataGrid"/>.
        /// </summary>
        /// <param name="sender">The <see cref="DataGrid"/> that raised the event.</param>
        /// <param name="e">The mouse button event arguments.</param>
        private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            // Only OnTrackKeyboardFocusChanged subscribes this handler, and only on a DataGrid, so the cast cannot fail
            SetShowKeyboardFocusCue((DataGrid)sender, false);
        }
    }
}
