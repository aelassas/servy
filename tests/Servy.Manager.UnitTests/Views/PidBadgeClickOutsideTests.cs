using Servy.Manager.Views;
using Servy.Manager.Views.Controls;
using Servy.Testing;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that a click outside the PID badge takes the focus of its Copy PID button away on the Performance and
    /// Dependencies tabs, as on the Console tab (issue #8631). The views are laid out without a window, on the thread of
    /// the shared test <see cref="Application"/>. Keyboard focus needs a window, so only the logical focus is observed.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class PidBadgeClickOutsideTests
    {
        /// <summary>
        /// The size the views are laid out at.
        /// </summary>
        private static readonly Size ViewSize = new Size(1000, 600);

        /// <summary>
        /// A point in the margin between the service list and the content of a view, where the view has no other element
        /// than its root panel.
        /// </summary>
        private static readonly Point EmptyArea = new Point(305, 300);

        /// <summary>
        /// Builds a laid-out view on the thread of the shared test application and runs <paramref name="test"/> on it there.
        /// The keyed resources the view takes from the Servy Manager <c>App.xaml</c> and its shared dictionaries are
        /// replaced by placeholders for the duration of the call.
        /// </summary>
        /// <typeparam name="TView">The type of the view.</typeparam>
        /// <param name="create">Creates the view.</param>
        /// <param name="test">The test body.</param>
        private static void OnView<TView>(Func<TView> create, Action<TView> test)
            where TView : ServiceSearchUserControl
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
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
                    var view = create();
                    view.Measure(ViewSize);
                    view.Arrange(new Rect(ViewSize));
                    view.UpdateLayout();

                    test(view);
                }
                finally
                {
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
        }

        /// <summary>
        /// Makes the Copy PID button of a PID badge the focused element of its focus scope, as Tab does.
        /// </summary>
        /// <param name="badge">The PID badge.</param>
        /// <returns>The Copy PID button.</returns>
        private static Button FocusCopyPidButton(PidBadgeControl badge)
        {
            var button = UI.Helpers.Helper.GetVisualChild<Button>(badge);
            Assert.NotNull(button);
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(button), button);
            Assert.True(button.IsFocused);
            return button;
        }

        /// <summary>
        /// Raises the tunneling mouse-down event of a left click on an element.
        /// </summary>
        /// <param name="target">The clicked element.</param>
        /// <returns>The event data after the event was routed.</returns>
        private static MouseButtonEventArgs RaisePreviewMouseDown(UIElement target)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent,
            };
            target.RaiseEvent(args);
            return args;
        }

        /// <summary>
        /// Clicks an empty area of a view and then an element outside its PID badge, and checks that each click clears the
        /// logical focus of the Copy PID button and is not swallowed.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="badge">The PID badge of the view.</param>
        /// <param name="outside">An element of the view outside the badge that cannot take the focus.</param>
        private static void AssertClickOutsideClearsFocus(ServiceSearchUserControl view, PidBadgeControl badge, UIElement outside)
        {
            // An element without a background is not hit, and a click on it raises no mouse event in the view.
            var hit = VisualTreeHelper.HitTest(view, EmptyArea);
            Assert.NotNull(hit);
            Assert.Same(view.Content, hit.VisualHit);

            foreach (var target in new[] { (UIElement)hit.VisualHit, outside })
            {
                var button = FocusCopyPidButton(badge);

                var args = RaisePreviewMouseDown(target);

                Assert.False(args.Handled);
                Assert.False(button.IsFocused);
                Assert.Null(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(button)));
            }
        }

        /// <summary>
        /// Clicks the Copy PID button and the icon in it, and checks that the button keeps its logical focus and that the
        /// click is not swallowed.
        /// </summary>
        /// <param name="badge">The PID badge.</param>
        private static void AssertClickOnButtonKeepsFocus(PidBadgeControl badge)
        {
            var button = FocusCopyPidButton(badge);

            foreach (var target in new[] { button, (UIElement)button.Content })
            {
                var args = RaisePreviewMouseDown(target);

                Assert.False(args.Handled);
                Assert.Same(button, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(button)));
            }
        }

        /// <summary>
        /// Verifies that a click outside the PID badge of the Performance tab, on an empty area or on a graph, clears the
        /// logical focus of the Copy PID button (issue #8631).
        /// </summary>
        [Fact]
        public void PerformanceView_ClickOutsidePidBadge_ClearsLogicalFocusOfCopyPidButton()
        {
            OnView(() => new PerformanceView(), view =>
            {
                // Arrange
                var outside = ((Grid)LogicalTreeHelper.GetParent(view.PidBadge)).Children.OfType<Border>().First();

                // Act & Assert
                AssertClickOutsideClearsFocus(view, view.PidBadge, outside);
            });
        }

        /// <summary>
        /// Verifies that a click on the Copy PID button of the Performance tab, or on the icon in it, keeps its logical
        /// focus, so the button handles the click itself (issue #8631).
        /// </summary>
        [Fact]
        public void PerformanceView_ClickOnCopyPidButton_KeepsItsLogicalFocus()
        {
            OnView(() => new PerformanceView(), view =>
            {
                // Arrange
                var badge = view.PidBadge;

                // Act & Assert
                AssertClickOnButtonKeepsFocus(badge);
            });
        }

        /// <summary>
        /// Verifies that a click outside the PID badge of the Dependencies tab, on an empty area or on the legend text, clears the
        /// logical focus of the Copy PID button (issue #8631).
        /// </summary>
        [Fact]
        public void DependenciesView_ClickOutsidePidBadge_ClearsLogicalFocusOfCopyPidButton()
        {
            OnView(() => new DependenciesView(), view =>
            {
                // Arrange
                var outside = ((Grid)LogicalTreeHelper.GetParent(view.PidBadge)).Children.OfType<TextBlock>().Single();

                // Act & Assert
                AssertClickOutsideClearsFocus(view, view.PidBadge, outside);
            });
        }

        /// <summary>
        /// Verifies that a click on the Copy PID button of the Dependencies tab, or on the icon in it, keeps its logical
        /// focus, so the button handles the click itself (issue #8631).
        /// </summary>
        [Fact]
        public void DependenciesView_ClickOnCopyPidButton_KeepsItsLogicalFocus()
        {
            OnView(() => new DependenciesView(), view =>
            {
                // Arrange
                var badge = view.PidBadge;

                // Act & Assert
                AssertClickOnButtonKeepsFocus(badge);
            });
        }
    }
}
