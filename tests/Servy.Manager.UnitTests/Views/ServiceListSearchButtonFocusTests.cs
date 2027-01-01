using Servy.Manager.Views;
using Servy.Testing;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that Esc and a click outside the search button of the service list take the keyboard focus from it on the
    /// Performance and Dependencies tabs. The views are hosted in an <see cref="HwndSource"/>, because keyboard focus
    /// needs a presentation source, on the thread of the shared test <see cref="Application"/>.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class ServiceListSearchButtonFocusTests
    {
        /// <summary>
        /// Hosts a view, focuses the search button or the search box of its service list, and raises an input event.
        /// The keyed resources the view takes from the Servy Manager <c>App.xaml</c> are replaced by placeholders.
        /// </summary>
        /// <param name="viewType">The type of the view.</param>
        /// <param name="focusButton">Whether the search button gets the focus, instead of the search box.</param>
        /// <param name="raise">Raises the event, given the presentation source, the view and its search button.</param>
        /// <returns>Whether the focused control still has the keyboard focus afterwards.</returns>
        private static bool KeepsFocus(Type viewType, bool focusButton, Action<PresentationSource, ServiceSearchUserControl, Button> raise)
        {
            var app = Helper.EnsureApplication();
            return app.Dispatcher.Invoke(() =>
            {
                var resources = new ResourceDictionary
                {
                    { "ToolbarPillButtonStyle", new Style(typeof(Button)) },
                    { "DataGridSelectionColorsStyle", new Style(typeof(DataGrid)) },
                    { "TreeViewItemSelectionColorsStyle", new Style(typeof(TreeViewItem)) },
                    { "ToolbarFocusVisualStyle", new Style(typeof(Control)) },
                    { "AccentBrush", Brushes.Black },
                    { "AccentFillBrush", Brushes.Black },
                    { "AccentGridPenBrush", Brushes.Black },
                    { "AccentBackgroundBrush", Brushes.White },
                    { "ControlBorderBrush", Brushes.Gray },
                    { "RowHoverBrush", Brushes.LightGray },
                };
                app.Resources.MergedDictionaries.Add(resources);
                try
                {
                    var view = (ServiceSearchUserControl)Activator.CreateInstance(viewType);
                    using (var source = new HwndSource(new HwndSourceParameters("SearchButtonFocusTestHost") { Width = 1000, Height = 600 }))
                    {
                        source.RootVisual = view;
                        view.UpdateLayout();

                        var list = view is PerformanceView performance ? performance.ServiceList : ((DependenciesView)view).ServiceList;
                        var searchBox = UI.Helpers.Helper.GetVisualChild<TextBox>(list);
                        Assert.NotNull(searchBox);
                        var focused = focusButton ? (Control)list.SearchButton : searchBox;
                        Keyboard.Focus(focused);
                        Assert.True(focused.IsKeyboardFocused);

                        raise(source, view, list.SearchButton);
                        return focused.IsKeyboardFocused;
                    }
                }
                finally
                {
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
        }

        /// <summary>
        /// Verifies that only Esc clears the focus, only from the search button, and that the key is handled only then.
        /// </summary>
        /// <param name="viewType">The type of the view.</param>
        /// <param name="key">The pressed key.</param>
        /// <param name="focusButton">Whether the search button has the focus.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(typeof(PerformanceView), Key.Escape, true, true)]
        [InlineData(typeof(PerformanceView), Key.Escape, false, false)]
        [InlineData(typeof(PerformanceView), Key.Tab, true, false)]
        [InlineData(typeof(DependenciesView), Key.Escape, true, true)]
        public void PreviewKeyDown_OnlyEscapeClearsTheSearchButtonFocus(Type viewType, Key key, bool focusButton, bool expectedCleared)
        {
            // Arrange
            var handled = false;

            // Act
            var keepsFocus = KeepsFocus(viewType, focusButton, (source, view, button) =>
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                button.RaiseEvent(args);
                handled = args.Handled;
            });

            // Assert
            Assert.Equal(expectedCleared, handled);
            Assert.Equal(expectedCleared, !keepsFocus);
        }

        /// <summary>
        /// Verifies that a click clears the focus of the search button only when it lands outside the button, and that
        /// the search box keeps its focus.
        /// </summary>
        /// <param name="viewType">The type of the view.</param>
        /// <param name="focusButton">Whether the search button has the focus.</param>
        /// <param name="clickButton">Whether the click lands on the search button, instead of on the root panel of the view.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData(typeof(PerformanceView), true, false, true)]
        [InlineData(typeof(PerformanceView), true, true, false)]
        [InlineData(typeof(PerformanceView), false, false, false)]
        [InlineData(typeof(DependenciesView), true, false, true)]
        public void PreviewMouseDown_OnlyAClickOutsideClearsTheSearchButtonFocus(Type viewType, bool focusButton, bool clickButton, bool expectedCleared)
        {
            // Arrange
            MouseButtonEventArgs args = null;

            // Act
            var keepsFocus = KeepsFocus(viewType, focusButton, (source, view, button) =>
            {
                args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                (clickButton ? button : (UIElement)view.Content).RaiseEvent(args);
            });

            // Assert
            Assert.Equal(expectedCleared, !keepsFocus);
            Assert.False(args.Handled);
        }
    }
}
