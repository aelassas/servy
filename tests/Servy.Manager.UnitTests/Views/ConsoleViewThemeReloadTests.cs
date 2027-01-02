using Moq;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Manager.ViewModels;
using Servy.Manager.Views;
using Servy.Manager.Views.Controls;
using Servy.Testing;
using Servy.UI.Services;
using Servy.UI.Theming;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the console log list keeps its scroll position and paused state when a live theme change rebuilds its
    /// template and so replaces its inner <see cref="ScrollViewer"/> (issue #8599), and which scroll events pause the console
    /// (issue #8601), that a click outside the console filter box takes its logical focus away for good (issue #8613),
    /// that a click outside the PID badge does the same for its Copy PID button (issue #8625) and a click outside the search
    /// button of the service list for that button (issue #8926), that no blank space is left below the last log line
    /// (issue #8615), that a pause ends with a switch to another service (issue #8628),
    /// and that a return to the paused service restores its scroll position, selected lines and Resume button (issue #8633),
    /// also after repeated switches between several paused services (issue #8637), unless its state was evicted or its log
    /// was cleared (issue #8634). Also tests that the scrollbar of the log list is visible without the mouse over it in the
    /// light, dark and high-contrast themes, and that its thumb and buttons still scroll the list (issue #8640), and that its
    /// arrow buttons have localized automation names (issue #8643).
    /// The view is laid out without a window, on the thread of the shared test <see cref="Application"/>, and a new
    /// template instance stands in for the theme change.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class ConsoleViewThemeReloadTests
    {
        /// <summary>
        /// The number of log lines added to the view, enough to scroll at <see cref="ViewSize"/>.
        /// </summary>
        private const int LineCount = 300;

        /// <summary>
        /// The number of services whose paused state is kept, besides the one on screen.
        /// </summary>
        private const int MaxPausedServices = 2;

        /// <summary>
        /// An offset well away from both the top and the bottom of the log list.
        /// </summary>
        private const double MiddleOffset = 100;

        /// <summary>
        /// The size the view is laid out at.
        /// </summary>
        private static readonly Size ViewSize = new Size(1000, 600);

        /// <summary>
        /// Builds a laid-out <see cref="ConsoleView"/> filled with log lines on the thread of the shared test application
        /// and runs <paramref name="test"/> on it there. The keyed styles the view takes from the Servy Manager
        /// <c>App.xaml</c> and from <c>SharedStyles.xaml</c>, and the idle and hovered border brushes the console filter
        /// box takes from the palette, are replaced by placeholders for the duration of the call. With a theme, the brushes and
        /// the control styles are the real ones: the Fluent dictionary, the Servy palette and the shared styles of that theme.
        /// </summary>
        /// <param name="test">The test body.</param>
        /// <param name="repository">The repository of the view model, or <see langword="null"/> for one without services.</param>
        /// <param name="theme">The theme, <c>Light</c>, <c>Dark</c> or <c>HC</c>, or <see langword="null"/> for the placeholder brushes. The
        /// high-contrast dictionaries use the system colors of the machine that runs the test.</param>
        private static void OnConsoleView(
            Action<ConsoleView, ConsoleViewModel> test, Mock<IServiceRepository>? repository = null, string? theme = null)
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
            {
                var resources = new ResourceDictionary
                {
                    { "ToolbarPillButtonStyle", new Style(typeof(Button)) },
                    { "DataGridSelectionColorsStyle", new Style(typeof(DataGrid)) },
                    { "ToolbarFocusVisualStyle", new Style(typeof(Control)) },
                };
                app.Resources.MergedDictionaries.Add(resources);
                try
                {
                    if (theme == null)
                    {
                        resources.Add("ConsoleInputBorderBrush", Brushes.Gray);
                        resources.Add("ConsoleInputHoverBorderBrush", Brushes.LightGray);
                    }
                    else
                    {
                        // Not merged into the application directly: WPF would change Application.ThemeMode then.
                        resources.MergedDictionaries.Add(LoadDictionary("PresentationFramework.Fluent;component/Themes/Fluent." + theme + ".xaml"));
                        resources.MergedDictionaries.Add(theme == "HC"
                            ? (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!
                            : LoadDictionary("Servy.UI;component/Theming/Theme" + theme + ".xaml"));
                        resources.MergedDictionaries.Add(LoadDictionary("Servy.UI;component/Theming/SharedStyles.xaml"));
                    }

                    var appConfig = new Mock<IAppConfiguration>();
                    appConfig.Setup(c => c.ConsoleMaxLines).Returns(LineCount);
                    appConfig.Setup(c => c.ConsoleMaxPausedServices).Returns(MaxPausedServices);
                    appConfig.Setup(c => c.ConsoleRefreshIntervalMs).Returns(100);

                    using (var vm = new ConsoleViewModel(
                        (repository ?? new Mock<IServiceRepository>()).Object,
                        new Mock<IServiceCommands>().Object,
                        new Mock<IMessageBoxService>().Object,
                        appConfig.Object,
                        new Mock<ICursorService>().Object,
                        new Mock<IUiDispatcher>().Object))
                    {
                        vm.RawLines.AddRange(Enumerable.Range(1, LineCount).Select(i => new LogLine("line " + i, LogType.StdOut)));

                        var view = new ConsoleView { DataContext = vm };
                        view.Measure(ViewSize);
                        view.Arrange(new Rect(ViewSize));
                        Settle(view);

                        test(view, vm);
                    }
                }
                finally
                {
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
        }

        /// <summary>
        /// Completes the pending layout of the view and the dispatcher work it queued, including the resulting layout.
        /// </summary>
        /// <param name="view">The view.</param>
        private static void Settle(ConsoleView view)
        {
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            view.UpdateLayout();
        }

        /// <summary>
        /// Gets the current inner <see cref="ScrollViewer"/> of the log list.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The scroll viewer.</returns>
        private static ScrollViewer GetLogScrollViewer(ConsoleView view)
        {
            var scrollViewer = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(view.LogList);
            Assert.NotNull(scrollViewer);
            return scrollViewer;
        }

        /// <summary>
        /// Gives the log list a new template, as a live theme change does, and checks that its
        /// <see cref="ScrollViewer"/> really was replaced.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The replacement scroll viewer.</returns>
        private static ScrollViewer ReplaceLogListTemplate(ConsoleView view)
        {
            var previous = GetLogScrollViewer(view);

            view.LogList.Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate TargetType=\"ListBox\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                + "<ScrollViewer Focusable=\"False\"><ItemsPresenter /></ScrollViewer></ControlTemplate>");
            Settle(view);

            var replacement = GetLogScrollViewer(view);
            Assert.NotSame(previous, replacement);
            return replacement;
        }

        /// <summary>
        /// Verifies that the first <see cref="ScrollViewer"/> of the log list is not taken for a replacement: the pending
        /// first-load scroll stays pending and the list stays where it is.
        /// </summary>
        [Fact]
        public void FirstScrollViewer_IsOnlyRecorded()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scrollViewer = GetLogScrollViewer(view);

                // Act
                var recorded = TestReflection.GetField<ScrollViewer>(view, "_logScrollViewer");
                var isFirstLoad = TestReflection.GetField<bool>(view, "_isFirstLoad");

                // Assert
                Assert.Same(scrollViewer, recorded);
                Assert.True(isFirstLoad);
                Assert.Equal(0, scrollViewer.VerticalOffset);
                Assert.False(vm.IsPaused);
            });
        }

        /// <summary>
        /// Verifies that a log list that follows the log is scrolled back to the bottom and stays unpaused.
        /// </summary>
        [Fact]
        public void TemplateReplaced_WhenNotPaused_StaysAtTheBottom()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                GetLogScrollViewer(view).ScrollToEnd();
                Settle(view);
                Assert.False(vm.IsPaused);

                // Act
                var replacement = ReplaceLogListTemplate(view);

                // Assert
                Assert.True(replacement.ScrollableHeight > MiddleOffset);
                Assert.Equal(replacement.ScrollableHeight, replacement.VerticalOffset, 3);
                Assert.False(vm.IsPaused);
            });
        }

        /// <summary>
        /// Verifies that a log list the user scrolled up keeps its offset and stays paused.
        /// </summary>
        [Fact]
        public void TemplateReplaced_WhenPaused_KeepsTheOffsetAndStaysPaused()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                GetLogScrollViewer(view).ScrollToEnd();
                Settle(view);
                GetLogScrollViewer(view).ScrollToVerticalOffset(MiddleOffset);
                Settle(view);
                Assert.True(vm.IsPaused);

                // Act
                var replacement = ReplaceLogListTemplate(view);

                // Assert
                Assert.Equal(MiddleOffset, replacement.VerticalOffset, 3);
                Assert.True(vm.IsPaused);
            });
        }

        /// <summary>
        /// Verifies that restoring the offset does not resume a console that is paused at the bottom with nothing selected,
        /// where a scroll by the user would resume it.
        /// </summary>
        [Fact]
        public void TemplateReplaced_WhenPausedAtTheBottom_DoesNotResume()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                GetLogScrollViewer(view).ScrollToEnd();
                Settle(view);
                vm.SetPaused(true);

                // Act
                var replacement = ReplaceLogListTemplate(view);

                // Assert
                Assert.True(replacement.ScrollableHeight > MiddleOffset);
                Assert.Equal(replacement.ScrollableHeight, replacement.VerticalOffset, 3);
                Assert.True(vm.IsPaused);
            });
        }

        /// <summary>
        /// Verifies that scrolling up a single line from the bottom pauses the console (issue #8601).
        /// </summary>
        [Fact]
        public void LineUp_FromTheBottom_PausesTheConsole()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange: the list scrolls by line, not by pixel
                var scrollViewer = GetLogScrollViewer(view);
                Assert.Equal(LineCount, scrollViewer.ExtentHeight, 3);
                scrollViewer.ScrollToEnd();
                Settle(view);
                Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 3);
                Assert.False(vm.IsPaused);

                // Act
                scrollViewer.LineUp();
                Settle(view);

                // Assert
                Assert.Equal(scrollViewer.ScrollableHeight - 1, scrollViewer.VerticalOffset, 3);
                Assert.True(vm.IsPaused);
            });
        }

        /// <summary>
        /// Verifies that the console does not pause itself when wrapped lines arrive back to back and the scroll to the end
        /// stops short of the new bottom, in an event that also reports the new number of lines (issue #8601).
        /// </summary>
        [Fact]
        public void WrappedLinesArriveBackToBack_ScrollStopsShortOfTheBottom_DoesNotPauseTheConsole()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const int batchSize = 5;
                var scrollViewer = GetLogScrollViewer(view);
                scrollViewer.ScrollToEnd();
                Settle(view);
                Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 3);
                Assert.False(vm.IsPaused);
                var visibleShortLines = scrollViewer.ViewportHeight;

                var events = new List<ScrollChangedEventArgs>();
                scrollViewer.ScrollChanged += (_, e) => events.Add(e);

                // The lines differ in length, from one that fits to one that wraps several times.
                Action<int> appendBatch = first => vm.RawLines.AddRange(Enumerable.Range(first, batchSize).Select(i => CreateLine(i, true)));

                // Act: the second batch arrives before the scroll of the first one is laid out
                appendBatch(0);
                scrollViewer.ScrollToEnd();
                appendBatch(batchSize);
                view.UpdateLayout();

                // Assert: one event moved the list and reported the new lines, short of the bottom because the lines wrap
                var scrolled = Assert.Single(events);
                Assert.Equal(2 * batchSize, scrolled.ExtentHeightChange, 3);
                Assert.True(scrolled.VerticalChange > 0);
                Assert.True(scrolled.ViewportHeight < visibleShortLines);
                Assert.True(scrolled.ExtentHeight - scrolled.ViewportHeight - scrolled.VerticalOffset >= 1);
                Assert.False(vm.IsPaused);
            });
        }

        /// <summary>
        /// Creates a numbered log line.
        /// </summary>
        /// <param name="number">The number of the line.</param>
        /// <param name="wrapped"><see langword="true"/> for a length that varies with the number, from a line that fits to one that wraps several times.</param>
        /// <returns>The log line.</returns>
        private static LogLine CreateLine(int number, bool wrapped)
        {
            return new LogLine("new " + number + CreateFiller(number, wrapped), LogType.StdOut);
        }

        /// <summary>
        /// Creates the text that makes a numbered log line wrap.
        /// </summary>
        /// <param name="number">The number of the line.</param>
        /// <param name="wrapped"><see langword="true"/> for a length that varies with the number, <see langword="false"/> for no text.</param>
        /// <returns>The text to append to the line.</returns>
        private static string CreateFiller(int number, bool wrapped)
        {
            return wrapped ? new string('x', number * 7 % 23 * 40) : string.Empty;
        }

        /// <summary>
        /// Requests a scroll of the log list the way the view model does.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="scrollToEnd"><see langword="true"/> for the request that follows the initial load, <see langword="false"/> for new lines.</param>
        private static void RequestScroll(ConsoleView view, bool scrollToEnd)
        {
            TestReflection.InvokeNonPublic(view, "OnRequestScroll", scrollToEnd);
        }

        /// <summary>
        /// Gets the container of a log line, which must be realized.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="index">The index of the line.</param>
        /// <returns>The container.</returns>
        private static ListBoxItem GetLineContainer(ConsoleView view, int index)
        {
            var container = view.LogList.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
            Assert.NotNull(container);
            return container;
        }

        /// <summary>
        /// Measures the space between the last log line and the bottom of the visible part of the log list, as rendered.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The space in device-independent pixels; negative when the last line is cut off.</returns>
        private static double GetBottomGap(ConsoleView view)
        {
            var lastLine = GetLineContainer(view, view.LogList.Items.Count - 1);
            var viewport = UI.Helpers.Helper.GetVisualChild<ScrollContentPresenter>(view.LogList);
            Assert.NotNull(viewport);
            return viewport.ActualHeight - lastLine.TranslatePoint(new Point(0, lastLine.ActualHeight), viewport).Y;
        }

        /// <summary>
        /// Measures where a log line starts in the visible part of the log list, as rendered.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="index">The index of the line.</param>
        /// <returns>The distance from the top in device-independent pixels.</returns>
        private static double GetLineTop(ConsoleView view, int index)
        {
            var viewport = UI.Helpers.Helper.GetVisualChild<ScrollContentPresenter>(view.LogList);
            Assert.NotNull(viewport);
            return GetLineContainer(view, index).TranslatePoint(new Point(0, 0), viewport).Y;
        }

        /// <summary>
        /// Verifies that new lines, single or in back-to-back batches, keep the list at the bottom with the same spacing below
        /// the last line as after the initial load, which is none, and do not pause the console (issue #8615).
        /// </summary>
        /// <param name="wrapped">Whether the lines wrap.</param>
        /// <param name="batches">The number of batches that arrive before the list is laid out.</param>
        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 3)]
        [InlineData(true, 1)]
        [InlineData(true, 3)]
        public void NewLinesWhileTailing_AtTheMaximum_LeaveNoGapBelowTheLastLine(bool wrapped, int batches)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange: the initial load
                const int batchSize = 5;
                const int rounds = 12;
                var scrollViewer = GetLogScrollViewer(view);
                var next = 0;
                vm.RawLines.Clear();
                vm.RawLines.AddRange(Enumerable.Range(next, LineCount).Select(i => CreateLine(i, wrapped)));
                next += LineCount;
                RequestScroll(view, true);
                Settle(view);
                Assert.Equal(0, GetBottomGap(view), 1);

                for (var round = 0; round < rounds; round++)
                {
                    // Act
                    for (var batch = 0; batch < batches; batch++)
                    {
                        vm.RawLines.AddRange(Enumerable.Range(next, batchSize).Select(i => CreateLine(i, wrapped)));
                        next += batchSize;
                        vm.RawLines.TrimToSize(LineCount);
                        RequestScroll(view, false);
                    }
                    Settle(view);

                    // Assert
                    Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 3);
                    Assert.Equal(0, GetBottomGap(view), 1);
                    Assert.False(vm.IsPaused);
                }
            });
        }

        /// <summary>
        /// Verifies that the list reaches the bottom when a growing log adds wrapped lines and a single scroll to the end
        /// would stop short of it (issue #8615).
        /// </summary>
        [Fact]
        public void WrappedLinesWhileTailing_InAGrowingLog_ReachTheBottom()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const int batchSize = 9;
                const int rounds = 12;
                var scrollViewer = GetLogScrollViewer(view);
                var next = 0;
                vm.RawLines.Clear();
                vm.RawLines.AddRange(Enumerable.Range(next, LineCount).Select(i => CreateLine(i, true)));
                next += LineCount;
                RequestScroll(view, true);
                Settle(view);

                for (var round = 0; round < rounds; round++)
                {
                    // Act
                    vm.RawLines.AddRange(Enumerable.Range(next, batchSize).Select(i => CreateLine(i, true)));
                    next += batchSize;
                    RequestScroll(view, false);
                    Settle(view);

                    // Assert
                    Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 3);
                    Assert.Equal(0, GetBottomGap(view), 1);
                    Assert.False(vm.IsPaused);
                }
            });
        }

        /// <summary>
        /// Verifies that a list scrolled up from the bottom shows its first visible line flush with the top again (issue #8615).
        /// </summary>
        [Fact]
        public void ScrolledUpFromTheBottom_FirstVisibleLineIsFlushWithTheTop()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange: at the bottom the lines are moved down
                var scrollViewer = GetLogScrollViewer(view);
                RequestScroll(view, true);
                Settle(view);
                Assert.Equal(0, GetBottomGap(view), 1);
                Assert.True(GetLineTop(view, (int)scrollViewer.VerticalOffset) > 1);

                // Act
                scrollViewer.LineUp();
                Settle(view);

                // Assert
                Assert.True(vm.IsPaused);
                Assert.Equal(0, GetLineTop(view, (int)scrollViewer.VerticalOffset), 1);
            });
        }

        /// <summary>
        /// Verifies that a log that fits in the list stays at the top instead of being moved to the bottom (issue #8615).
        /// </summary>
        [Fact]
        public void LogThatFitsInTheList_StaysAtTheTop()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const int fittingLines = 5;
                vm.RawLines.Clear();
                vm.RawLines.AddRange(Enumerable.Range(0, fittingLines).Select(i => CreateLine(i, false)));

                // Act
                RequestScroll(view, true);
                Settle(view);

                // Assert
                Assert.Equal(0, GetLogScrollViewer(view).ScrollableHeight, 3);
                Assert.Equal(0, GetLineTop(view, 0), 1);
            });
        }

        /// <summary>
        /// Verifies that no gap appears below the last line when a theme change replaces the template of a list that follows
        /// the log (issue #8615).
        /// </summary>
        [Fact]
        public void TemplateReplaced_WhenNotPaused_LeavesNoGapBelowTheLastLine()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                RequestScroll(view, true);
                Settle(view);

                // Act
                var replacement = ReplaceLogListTemplate(view);

                // Assert
                Assert.Equal(replacement.ScrollableHeight, replacement.VerticalOffset, 3);
                Assert.True(GetLineTop(view, (int)replacement.VerticalOffset) > 1);
                Assert.Equal(0, GetBottomGap(view), 1);
                Assert.False(vm.IsPaused);
            });
        }

        /// <summary>
        /// Makes the console filter box the focused element of its focus scope, as a click into it does. Keyboard focus
        /// needs a window, so only the logical focus can be observed here.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The focus scope that holds the filter box.</returns>
        private static DependencyObject FocusFilterBox(ConsoleView view)
        {
            var scope = FocusManager.GetFocusScope(view.ConsoleFilterTextBox);
            FocusManager.SetFocusedElement(scope, view.ConsoleFilterTextBox);
            Assert.True(view.ConsoleFilterTextBox.IsFocused);
            return scope;
        }

        /// <summary>
        /// Raises the tunneling mouse-down event of a left click on an element of the view.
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
        /// Verifies that a click outside the filter box clears its logical focus, and that a new template, as a live theme
        /// change gives it, does not bring that focus back (issue #8613).
        /// </summary>
        [Fact]
        public void ClickOutsideFilterBox_ClearsItsLogicalFocus_AndThemeReloadDoesNotRestoreIt()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scope = FocusFilterBox(view);
                var toolbar = (UIElement)LogicalTreeHelper.GetParent(view.ConsoleFilterTextBox);

                // Act
                RaisePreviewMouseDown(toolbar);
                var focusedAfterClick = FocusManager.GetFocusedElement(scope);
                view.ConsoleFilterTextBox.Template = (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate TargetType=\"TextBox\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\""
                    + " xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><ScrollViewer x:Name=\"PART_ContentHost\" /></ControlTemplate>");
                Settle(view);

                // Assert
                Assert.Null(focusedAfterClick);
                Assert.Null(FocusManager.GetFocusedElement(scope));
                Assert.False(view.ConsoleFilterTextBox.IsFocused);
            });
        }

        /// <summary>
        /// Verifies that a click inside the filter box, on a part of its template, keeps its logical focus (issue #8613).
        /// </summary>
        [Fact]
        public void ClickInsideFilterBox_KeepsItsLogicalFocus()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scope = FocusFilterBox(view);
                var contentHost = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(view.ConsoleFilterTextBox);
                Assert.NotNull(contentHost);

                // Act
                RaisePreviewMouseDown(contentHost);

                // Assert
                Assert.Same(view.ConsoleFilterTextBox, FocusManager.GetFocusedElement(scope));
            });
        }

        /// <summary>
        /// Verifies that a click on an interactive control outside the filter box is not swallowed and leaves the focus
        /// scope free, so the control the click then focuses becomes the focused element (issue #8613).
        /// </summary>
        [Fact]
        public void ClickOutsideFilterBox_LetsTheClickedControlTakeTheFocus()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var serviceList = UI.Helpers.Helper.GetVisualChild<ServiceListControl>(view);
                Assert.NotNull(serviceList);
                var targets = new Control[]
                {
                    UI.Helpers.Helper.GetVisualChild<Button>(serviceList)!,
                    UI.Helpers.Helper.GetVisualChild<TextBox>(serviceList)!,
                    UI.Helpers.Helper.GetVisualChild<DataGrid>(serviceList)!,
                    view.LogList,
                };

                foreach (var target in targets)
                {
                    var scope = FocusFilterBox(view);

                    // Act: the control takes the focus itself, in the mouse-down event that follows the tunneling one
                    var args = RaisePreviewMouseDown(target);
                    target.Focus();

                    // Assert
                    Assert.False(args.Handled);
                    Assert.Same(target, FocusManager.GetFocusedElement(scope));
                }
            });
        }

        /// <summary>
        /// Makes the Copy PID button of the PID badge the focused element of its focus scope, as Tab does. Keyboard focus
        /// needs a window, so only the logical focus can be observed here.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The Copy PID button.</returns>
        private static Button FocusCopyPidButton(ConsoleView view)
        {
            var button = UI.Helpers.Helper.GetVisualChild<Button>(view.PidBadge);
            Assert.NotNull(button);
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(button), button);
            Assert.True(button.IsFocused);
            return button;
        }

        /// <summary>
        /// Verifies that a click outside the PID badge, on an empty area, on the instructions text or in the console filter
        /// box, clears the logical focus of the Copy PID button and is not swallowed (issue #8625).
        /// </summary>
        [Fact]
        public void ClickOutsidePidBadge_ClearsLogicalFocusOfCopyPidButton()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var header = (Grid)LogicalTreeHelper.GetParent(view.PidBadge);
                var targets = new UIElement[]
                {
                    header,
                    header.Children.OfType<TextBlock>().Single(),
                    view.ConsoleFilterTextBox,
                };

                foreach (var target in targets)
                {
                    var button = FocusCopyPidButton(view);

                    // Act
                    var args = RaisePreviewMouseDown(target);

                    // Assert
                    Assert.False(args.Handled);
                    Assert.False(button.IsFocused);
                    Assert.Null(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(button)));
                }
            });
        }

        /// <summary>
        /// Verifies that a click on the Copy PID button, or on the icon in it, keeps its logical focus and is not
        /// swallowed, so the button handles the click itself (issue #8625).
        /// </summary>
        [Fact]
        public void ClickOnCopyPidButton_KeepsItsLogicalFocus()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var button = FocusCopyPidButton(view);

                foreach (var target in new[] { button, (UIElement)button.Content })
                {
                    // Act
                    var args = RaisePreviewMouseDown(target);

                    // Assert
                    Assert.False(args.Handled);
                    Assert.Same(button, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(button)));
                }
            });
        }

        /// <summary>
        /// Verifies that a click outside the search button of the service list clears its logical focus and is not
        /// swallowed, and that a click on the button itself keeps the focus (issue #8926).
        /// </summary>
        /// <param name="clickButton">Whether the click lands on the search button, instead of on the header of the tab.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ClickOutsideServiceListSearchButton_ClearsItsLogicalFocus(bool clickButton)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var button = view.ServiceList.SearchButton;
                var scope = FocusManager.GetFocusScope(button);
                FocusManager.SetFocusedElement(scope, button);
                Assert.True(button.IsFocused);
                var target = clickButton ? button : (UIElement)LogicalTreeHelper.GetParent(view.PidBadge);

                // Act
                var args = RaisePreviewMouseDown(target);

                // Assert
                Assert.False(args.Handled);
                Assert.Equal(clickButton, button.IsFocused);
                Assert.Equal(clickButton ? button : null, FocusManager.GetFocusedElement(scope));
            });
        }

        /// <summary>
        /// Creates the content of a log file with as many lines as the view shows at most, so that a service switch
        /// replaces the lines without changing their number.
        /// </summary>
        /// <param name="service">The name of the service, which starts every line.</param>
        /// <param name="wrapped"><see langword="true"/> for lines of different lengths, from one that fits to one that wraps several times.</param>
        /// <returns>The content.</returns>
        private static string CreateLog(string service, bool wrapped = false)
        {
            return string.Concat(Enumerable.Range(1, LineCount).Select(
                i => service + " line " + i + CreateFiller(i, wrapped) + Environment.NewLine));
        }

        /// <summary>
        /// Creates a repository that reports the running state of the given services to the monitoring tick.
        /// </summary>
        /// <param name="services">The name, process ID and log path of each service; a stopped service has neither of the last two.</param>
        /// <returns>The repository.</returns>
        private static Mock<IServiceRepository> CreateRepository(params (string Name, int? Pid, string? Log)[] services)
        {
            var repository = new Mock<IServiceRepository>();
            foreach (var service in services)
            {
                repository.Setup(r => r.GetServiceConsoleStateAsync(service.Name, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = service.Pid, ActiveStdoutPath = service.Log });
            }
            return repository;
        }

        /// <summary>
        /// Pumps the dispatcher of the view until a condition holds, and fails after a time limit.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="condition">The condition.</param>
        private static void WaitUntil(ConsoleView view, Func<bool> condition)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                Settle(view);
                if (condition())
                {
                    Settle(view);
                    return;
                }
                Thread.Sleep(10);
            }
            while (elapsed.Elapsed < TestTimeouts.CiGenerous);

            Assert.True(condition(), "The console did not reach the expected state in time.");
        }

        /// <summary>
        /// Selects a service in the service list, as a click on it does.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service.</param>
        private static void SelectInList(ConsoleView view, ConsoleViewModel vm, ConsoleService service)
        {
            var list = UI.Helpers.Helper.GetVisualChild<DataGrid>(UI.Helpers.Helper.GetVisualChild<ServiceListControl>(view)!);
            Assert.NotNull(list);
            list.SelectedItem = service;
            Assert.Same(service, vm.SelectedService);
        }

        /// <summary>
        /// Selects a running service in the service list and waits until its log is loaded.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service.</param>
        private static void SelectAndLoad(ConsoleView view, ConsoleViewModel vm, ConsoleService service)
        {
            SelectInList(view, vm, service);
            WaitUntil(view, () => ShowsLogOf(vm, service));
        }

        /// <summary>
        /// Checks whether the console holds the log of a service.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service.</param>
        /// <returns><see langword="true"/> when all lines of the service are loaded.</returns>
        private static bool ShowsLogOf(ConsoleViewModel vm, ConsoleService service)
        {
            return vm.RawLines.Count == LineCount && vm.RawLines[0].Text.StartsWith(service.Name + " ", StringComparison.Ordinal);
        }

        /// <summary>
        /// Scrolls the log list up from the bottom, as the user does, and checks that this pauses the console and shows
        /// the Resume button.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        private static void PauseByScrollingUp(ConsoleView view, ConsoleViewModel vm)
        {
            GetLogScrollViewer(view).ScrollToVerticalOffset(MiddleOffset);
            Settle(view);
            Assert.True(vm.IsPaused);
            Assert.Equal(Visibility.Visible, GetResumeButton(view).Visibility);
        }

        /// <summary>
        /// Checks that the console follows the log at the bottom and hides the Resume button.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        private static void AssertLiveTailing(ConsoleView view, ConsoleViewModel vm)
        {
            var scrollViewer = GetLogScrollViewer(view);
            Assert.False(vm.IsPaused);
            Assert.Equal(Visibility.Collapsed, GetResumeButton(view).Visibility);
            Assert.True(scrollViewer.ScrollableHeight > MiddleOffset);
            Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 3);
        }

        /// <summary>
        /// Gets the Resume button of the console toolbar.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The button.</returns>
        private static Button GetResumeButton(ConsoleView view)
        {
            return ((Grid)LogicalTreeHelper.GetParent(view.PidBadge)).Children.OfType<Button>().Single();
        }

        /// <summary>
        /// Verifies that switching from a paused running service to a stopped one hides the Resume button, with and
        /// without selected log lines (issue #8628).
        /// </summary>
        /// <param name="withSelection">Whether a log line is selected at the switch.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SwitchFromPausedToStoppedService_HidesTheResumeButton(bool withSelection)
        {
            using (var log = new TempFile(".log").Write(CreateLog("Running")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var running = new ConsoleService { Name = "Running", Pid = 1 };
                    var stopped = new ConsoleService { Name = "Stopped" };
                    vm.Services.AddRange(new[] { running, stopped });
                    SelectAndLoad(view, vm, running);
                    PauseByScrollingUp(view, vm);
                    if (withSelection)
                    {
                        view.LogList.SelectedItems.Add(view.LogList.Items[(int)MiddleOffset]);
                        Settle(view);
                    }

                    // Act
                    SelectInList(view, vm, stopped);
                    Settle(view);

                    // Assert
                    Assert.Empty(vm.RawLines);
                    Assert.False(vm.IsPaused);
                    Assert.Equal(Visibility.Collapsed, GetResumeButton(view).Visibility);
                }, CreateRepository(("Running", 1, log.Path), ("Stopped", null, null)));
            }
        }

        /// <summary>
        /// Verifies that pausing one running service leaves another one live-tailing at the bottom with the Resume button
        /// hidden, also with a filter that stays set, and that scrolling up still pauses after the switch (issue #8628).
        /// </summary>
        /// <param name="filter">The console filter text, or <see langword="null"/>.</param>
        [Theory]
        [InlineData(null)]
        [InlineData("line")]
        public void SwitchFromPausedToRunningService_TailsLive(string? filter)
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    vm.ConsoleSearchText = filter;
                    SelectAndLoad(view, vm, first);
                    AssertLiveTailing(view, vm);
                    SelectAndLoad(view, vm, second);
                    PauseByScrollingUp(view, vm);

                    // Act
                    SelectAndLoad(view, vm, first);

                    // Assert
                    AssertLiveTailing(view, vm);
                    PauseByScrollingUp(view, vm);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a scroll of the previous log that is only laid out after the switch, while the log of the new
        /// service is still loading, does not pause the new service (issue #8628).
        /// </summary>
        [Fact]
        public void ScrollOfThePreviousLog_WhileTheNewServiceLoads_DoesNotPauseIt()
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                // Arrange: a device path makes the load of the second service wait for the lookup of its configured path
                var secondPath = @"\\?\" + secondLog.Path;
                var lookup = new TaskCompletionSource<ServiceDto?>();
                var repository = CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondPath));
                repository.Setup(r => r.GetByNameAsync("Second", false, It.IsAny<CancellationToken>())).Returns(lookup.Task);

                OnConsoleView((view, vm) =>
                {
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2, StdoutPath = secondPath };
                    vm.Services.AddRange(new[] { first, second });
                    SelectAndLoad(view, vm, first);
                    AssertLiveTailing(view, vm);

                    // Act: the scroll is still pending when the selection changes
                    GetLogScrollViewer(view).ScrollToVerticalOffset(MiddleOffset);
                    SelectInList(view, vm, second);
                    view.UpdateLayout();

                    // Assert
                    Assert.True(ShowsLogOf(vm, first));
                    Assert.Equal(MiddleOffset, GetLogScrollViewer(view).VerticalOffset, 3);
                    Assert.False(vm.IsPaused);

                    lookup.SetResult(new ServiceDto { Name = "Second", StdoutPath = secondPath });
                    WaitUntil(view, () => ShowsLogOf(vm, second));
                    AssertLiveTailing(view, vm);
                }, repository);
            }
        }

        /// <summary>
        /// Selects log lines by their index in the log list, which pauses the console.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="indexes">The indexes of the lines.</param>
        private static void SelectLines(ConsoleView view, params int[] indexes)
        {
            foreach (var index in indexes)
            {
                view.LogList.SelectedItems.Add(view.LogList.Items[index]);
            }
            Settle(view);
        }

        /// <summary>
        /// Selects a service in the service list and waits until its paused state is back.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service, which was paused when it was left.</param>
        private static void ReturnToPaused(ConsoleView view, ConsoleViewModel vm, ConsoleService service)
        {
            SelectInList(view, vm, service);
            // The switch ends the pause of the previous service. The log and the paused state of this one may already be back.
            Assert.True(!vm.IsPaused || ShowsLogOf(vm, service));
            WaitUntil(view, () => vm.IsPaused && ShowsLogOf(vm, service));
        }

        /// <summary>
        /// Checks that the console is paused at an offset with the given lines selected, and that Resume is visible.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="vm">The view model.</param>
        /// <param name="offset">The expected index of the first line in view.</param>
        /// <param name="selected">The expected text of the selected lines, in order.</param>
        private static void AssertPausedAt(ConsoleView view, ConsoleViewModel vm, double offset, params string[] selected)
        {
            Assert.True(vm.IsPaused);
            Assert.Equal(Visibility.Visible, GetResumeButton(view).Visibility);
            Assert.Equal(offset, GetLogScrollViewer(view).VerticalOffset, 3);
            Assert.Equal(selected, view.LogList.SelectedItems.OfType<LogLine>().Select(l => l.Text));
        }

        /// <summary>
        /// Verifies that a paused running service is shown as it was left after another running service was tailed live,
        /// also when it wrote more lines in the meantime (issue #8633).
        /// </summary>
        /// <param name="withSelection">Whether log lines are selected.</param>
        /// <param name="filter">The console filter, or <see langword="null"/> for none.</param>
        [Theory]
        [InlineData(false, null)]
        [InlineData(true, null)]
        [InlineData(true, "line")]
        public void ReturnToPausedService_FromRunningService_RestoresItsState(bool withSelection, string? filter)
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    vm.ConsoleSearchText = filter;
                    SelectAndLoad(view, vm, first);
                    PauseByScrollingUp(view, vm);
                    if (withSelection) SelectLines(view, 105, 102);
                    SelectAndLoad(view, vm, second);
                    AssertLiveTailing(view, vm);
                    Assert.Empty(view.LogList.SelectedItems);
                    File.AppendAllText(firstLog.Path, "First new line" + Environment.NewLine);

                    // Act
                    ReturnToPaused(view, vm, first);

                    // Assert
                    AssertPausedAt(view, vm, MiddleOffset, withSelection ? new[] { "First line 106", "First line 103" } : new string[0]);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a paused running service is shown as it was left after a stopped service, which itself has no
        /// Resume button (issue #8633).
        /// </summary>
        [Fact]
        public void ReturnToPausedService_FromStoppedService_RestoresItsState()
        {
            using (var log = new TempFile(".log").Write(CreateLog("Running")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var running = new ConsoleService { Name = "Running", Pid = 1 };
                    var stopped = new ConsoleService { Name = "Stopped" };
                    vm.Services.AddRange(new[] { running, stopped });
                    SelectAndLoad(view, vm, running);
                    PauseByScrollingUp(view, vm);
                    SelectLines(view, 101);
                    SelectInList(view, vm, stopped);
                    WaitUntil(view, () => vm.RawLines.Count == 0);
                    Assert.False(vm.IsPaused);
                    Assert.Equal(Visibility.Collapsed, GetResumeButton(view).Visibility);

                    // Act
                    ReturnToPaused(view, vm, running);

                    // Assert
                    AssertPausedAt(view, vm, MiddleOffset, "Running line 102");
                }, CreateRepository(("Running", 1, log.Path), ("Stopped", null, null)));
            }
        }

        /// <summary>
        /// Verifies that two paused services keep their own state, and that resuming one of them snaps it to the bottom and
        /// leaves the other one paused (issue #8633).
        /// </summary>
        [Fact]
        public void TwoPausedServices_KeepTheirOwnState_AndResumeEndsOnlyOne()
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    const double secondOffset = 40;
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    SelectAndLoad(view, vm, first);
                    PauseByScrollingUp(view, vm);
                    SelectLines(view, 101);
                    SelectAndLoad(view, vm, second);
                    GetLogScrollViewer(view).ScrollToVerticalOffset(secondOffset);
                    Settle(view);

                    // Act & Assert: each service comes back as it was left
                    ReturnToPaused(view, vm, first);
                    AssertPausedAt(view, vm, MiddleOffset, "First line 102");
                    ReturnToPaused(view, vm, second);
                    AssertPausedAt(view, vm, secondOffset);

                    // Act: resume the first service only
                    ReturnToPaused(view, vm, first);
                    vm.ClearSelectionCommand.Execute(null);
                    WaitUntil(view, () => ShowsLogOf(vm, first));

                    // Assert
                    AssertLiveTailing(view, vm);
                    Assert.Empty(view.LogList.SelectedItems);
                    ReturnToPaused(view, vm, second);
                    AssertPausedAt(view, vm, secondOffset);
                    SelectAndLoad(view, vm, first);
                    AssertLiveTailing(view, vm);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that three services, each paused in the middle of its log with selected lines, come back with their own
        /// scroll position, selection and Resume button on every visit, in changing orders (issue #8637).
        /// </summary>
        /// <param name="wrapped">Whether the log lines wrap.</param>
        /// <param name="firstOffset">The index of the first line in view of the first service.</param>
        /// <param name="secondOffset">The index of the first line in view of the second service.</param>
        /// <param name="thirdOffset">The index of the first line in view of the third service.</param>
        [Theory]
        [InlineData(false, 100, 100, 100)]
        [InlineData(true, 100, 100, 100)]
        [InlineData(false, 100, 40, 180)]
        [InlineData(true, 100, 40, 180)]
        public void ThreePausedServices_SwitchedRepeatedly_KeepTheirScrollPositionAndSelection(
            bool wrapped, int firstOffset, int secondOffset, int thirdOffset)
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First", wrapped)))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second", wrapped)))
            using (var thirdLog = new TempFile(".log").Write(CreateLog("Third", wrapped)))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var services = new[]
                    {
                        new ConsoleService { Name = "First", Pid = 1 },
                        new ConsoleService { Name = "Second", Pid = 2 },
                        new ConsoleService { Name = "Third", Pid = 3 },
                    };
                    var offsets = new[] { firstOffset, secondOffset, thirdOffset };
                    var selected = new string[services.Length][];
                    vm.Services.AddRange(services);
                    for (int i = 0; i < services.Length; i++)
                    {
                        SelectAndLoad(view, vm, services[i]);
                        GetLogScrollViewer(view).ScrollToVerticalOffset(offsets[i]);
                        Settle(view);
                        SelectLines(view, offsets[i] + 1, offsets[i] + 3);
                        selected[i] = new[] { vm.RawLines[offsets[i] + 1].Text, vm.RawLines[offsets[i] + 3].Text };
                        AssertPausedAt(view, vm, offsets[i], selected[i]);
                    }

                    foreach (var i in new[] { 0, 1, 2, 0, 2, 1, 0 })
                    {
                        // Act
                        ReturnToPaused(view, vm, services[i]);

                        // Assert
                        AssertPausedAt(view, vm, offsets[i], selected[i]);
                    }
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path), ("Third", 3, thirdLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a service paused at the top of its log with the first line selected stays at the top on every
        /// return from another service that is paused in the middle, and does not jump to the bottom (issue #8637).
        /// </summary>
        /// <param name="wrapped">Whether the log lines wrap.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PausedAtTheTop_SwitchedRepeatedlyWithAnotherPausedService_StaysAtTheTop(bool wrapped)
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First", wrapped)))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second", wrapped)))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    const int roundTrips = 4;
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    SelectAndLoad(view, vm, first);
                    PauseByScrollingUp(view, vm);
                    SelectAndLoad(view, vm, second);
                    GetLogScrollViewer(view).ScrollToTop();
                    Settle(view);
                    SelectLines(view, 0);
                    var firstLine = vm.RawLines[0].Text;
                    AssertPausedAt(view, vm, 0, firstLine);

                    for (int i = 0; i < roundTrips; i++)
                    {
                        // Act & Assert
                        ReturnToPaused(view, vm, first);
                        AssertPausedAt(view, vm, MiddleOffset);
                        ReturnToPaused(view, vm, second);
                        AssertPausedAt(view, vm, 0, firstLine);
                    }
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a scroll to the end that was queued for the previous service does not move, and so resume, a
        /// restored console (issue #8633).
        /// </summary>
        [Fact]
        public void ScrollQueuedBeforeTheRestore_DoesNotMoveOrResumeTheConsole()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange: both ways to queue a scroll to the end, not yet dispatched
                GetLogScrollViewer(view).ScrollToEnd();
                Settle(view);
                var state = new ConsolePausedState(1, null, null, vm.RawLines) { TopLine = vm.RawLines[(int)MiddleOffset] };
                vm.SetPaused(true);
                TestReflection.SetField(vm, "_isPaused", false);
                TestReflection.InvokeNonPublic(view, "OnVmPropertyChanged", vm, new PropertyChangedEventArgs(nameof(ConsoleViewModel.IsPaused)));
                RequestScroll(view, true);
                TestReflection.SetField(vm, "_isPaused", true);

                // Act
                TestReflection.InvokeNonPublic(view, "OnPausedStateRestored", state);
                Settle(view);

                // Assert
                Assert.True(vm.IsPaused);
                Assert.Equal(MiddleOffset, GetLogScrollViewer(view).VerticalOffset, 3);
            });
        }

        /// <summary>
        /// Verifies that a filter that was changed while another service was shown restores the visible part of the
        /// selection, and the next visible line at the top when the first line in view is hidden (issue #8633).
        /// </summary>
        [Fact]
        public void ReturnToPausedService_AfterAFilterChange_RestoresWhatIsVisible()
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    SelectAndLoad(view, vm, first);
                    PauseByScrollingUp(view, vm);
                    SelectLines(view, 101, 249);
                    SelectAndLoad(view, vm, second);
                    vm.ConsoleSearchText = "line 2";
                    vm.VisibleLines.Refresh();

                    // Act
                    ReturnToPaused(view, vm, first);

                    // Assert: lines 2 and 20 to 29 come before the old first line 101, so line 200 is at the top
                    AssertPausedAt(view, vm, 11, "First line 250");
                    Assert.Equal("First line 200", ((LogLine)view.LogList.Items[11]).Text);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a selection of the whole log is restored (issue #8633).
        /// </summary>
        [Fact]
        public void ReturnToPausedService_WithEveryLineSelected_SelectsEveryLineAgain()
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    vm.Services.AddRange(new[] { first, second });
                    SelectAndLoad(view, vm, first);
                    PauseByScrollingUp(view, vm);
                    view.LogList.SelectAll();
                    SelectAndLoad(view, vm, second);

                    // Act
                    ReturnToPaused(view, vm, first);

                    // Assert
                    Assert.Equal(LineCount, view.LogList.SelectedItems.Count);
                    Assert.Equal(MiddleOffset, GetLogScrollViewer(view).VerticalOffset, 3);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path)));
            }
        }

        /// <summary>
        /// Verifies that a paused service whose state was evicted opens live at the bottom, without a selection or a
        /// Resume button (issue #8634).
        /// </summary>
        [Fact]
        public void ReturnToEvictedService_TailsLiveWithoutASelection()
        {
            using (var firstLog = new TempFile(".log").Write(CreateLog("First")))
            using (var secondLog = new TempFile(".log").Write(CreateLog("Second")))
            using (var thirdLog = new TempFile(".log").Write(CreateLog("Third")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange: one more paused service than is kept
                    var first = new ConsoleService { Name = "First", Pid = 1 };
                    var second = new ConsoleService { Name = "Second", Pid = 2 };
                    var third = new ConsoleService { Name = "Third", Pid = 3 };
                    var stopped = new ConsoleService { Name = "Stopped" };
                    vm.Services.AddRange(new[] { first, second, third, stopped });
                    foreach (var service in new[] { first, second, third })
                    {
                        SelectAndLoad(view, vm, service);
                        PauseByScrollingUp(view, vm);
                        SelectLines(view, 101);
                    }
                    SelectInList(view, vm, stopped);
                    WaitUntil(view, () => vm.RawLines.Count == 0);

                    // Act
                    SelectAndLoad(view, vm, first);

                    // Assert
                    AssertLiveTailing(view, vm);
                    Assert.Empty(view.LogList.SelectedItems);
                }, CreateRepository(("First", 1, firstLog.Path), ("Second", 2, secondLog.Path), ("Third", 3, thirdLog.Path), ("Stopped", null, null)));
            }
        }

        /// <summary>
        /// Verifies that a paused console whose log is cleared goes back to live tailing at the bottom, without a selection
        /// or a Resume button (issue #8634).
        /// </summary>
        [Fact]
        public void LogOfThePausedServiceIsCleared_TailsLiveWithoutASelection()
        {
            using (var log = new TempFile(".log").Write(CreateLog("Running")))
            {
                OnConsoleView((view, vm) =>
                {
                    // Arrange
                    var running = new ConsoleService { Name = "Running", Pid = 1 };
                    vm.Services.AddRange(new[] { running });
                    SelectAndLoad(view, vm, running);
                    PauseByScrollingUp(view, vm);
                    SelectLines(view, 101);
                    var shorterLog = CreateLog("Running").Replace("line ", string.Empty);

                    // Act: the monitoring timer finds the shorter log
                    File.WriteAllText(log.Path, shorterLog);
                    WaitUntil(view, () => ShowsLogOf(vm, running) && vm.RawLines[0].Text == "Running 1");

                    // Assert
                    AssertLiveTailing(view, vm);
                    Assert.Empty(view.LogList.SelectedItems);
                }, CreateRepository(("Running", 1, log.Path)));
            }
        }

        /// <summary>
        /// Loads a compiled resource dictionary.
        /// </summary>
        /// <param name="component">The assembly and the path of the dictionary, in pack URI component form.</param>
        /// <returns>The dictionary.</returns>
        private static ResourceDictionary LoadDictionary(string component)
        {
            return new ResourceDictionary { Source = new Uri("pack://application:,,,/" + component, UriKind.Absolute) };
        }

        /// <summary>
        /// Gets the elements of a type below an element in the visual tree.
        /// </summary>
        /// <typeparam name="T">The type of the elements.</typeparam>
        /// <param name="parent">The element to search below.</param>
        /// <returns>The elements, in tree order.</returns>
        private static IEnumerable<T> GetDescendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                {
                    yield return match;
                }

                foreach (var descendant in GetDescendants<T>(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary>
        /// Gets the vertical scrollbar of the log list. The search starts at the list, because the text boxes and the service
        /// list of the view have scrollbars too.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The scrollbar.</returns>
        private static ScrollBar GetLogScrollBar(ConsoleView view)
        {
            return GetDescendants<ScrollBar>(view.LogList).Single(bar => bar.Orientation == Orientation.Vertical);
        }

        /// <summary>
        /// Gets the track of the scrollbar of the log list.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The track.</returns>
        private static Track GetLogTrack(ConsoleView view)
        {
            return GetDescendants<Track>(GetLogScrollBar(view)).Single();
        }

        /// <summary>
        /// Renders the view and reads the colors of the scrollbar of the log list: the left edge of the track, the track beside
        /// the thumb, and the middle of the thumb.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The three colors, as rendered.</returns>
        private static (Color Edge, Color Track, Color Thumb) GetScrollBarColors(ConsoleView view)
        {
            view.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(view);
            var bitmap = DpiRendering.Render(view, ViewSize);

            var scrollBar = GetLogScrollBar(view);
            var thumb = GetLogTrack(view).Thumb;
            var left = scrollBar.TranslatePoint(new Point(0, 0), view).X;
            var middle = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2), view);

            Color Read(int column)
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(column, DpiRendering.ToPixel(middle.Y, dpi.DpiScaleY), 1, 1), pixel, 4, 0);
                return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
            }

            // The first device pixel that starts inside the scrollbar: above 100% the left of the scrollbar can be inside a
            // device pixel, which the border does not cover (issue #8935)
            var edge = (int)Math.Ceiling(left * dpi.DpiScaleX - 0.001);

            // The first device pixel that is wholly past the edge of one device-independent pixel
            var besideEdge = edge + (int)Math.Ceiling(dpi.DpiScaleX);

            return (Read(edge), Read(besideEdge), Read(DpiRendering.ToPixel(middle.X, dpi.DpiScaleX)));
        }

        /// <summary>
        /// Gets the colors the scrollbar of the log list must have: the console brushes of the palette, or in high contrast the
        /// system colors.
        /// </summary>
        /// <param name="view">The view that looks the brushes up.</param>
        /// <param name="theme">The theme: <c>Light</c>, <c>Dark</c> or <c>HC</c>.</param>
        /// <returns>The color of the track and of its edge, and of the thumb at rest, under the mouse and while dragged.</returns>
        private static (Color Track, Color Edge, Color Idle, Color Hover, Color Drag) GetExpectedColors(ConsoleView view, string theme)
        {
            if (theme == "HC")
            {
                return (SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.GrayTextColor, SystemColors.HotTrackColor, SystemColors.WindowTextColor);
            }

            Color Read(string key) => ((SolidColorBrush)view.FindResource(key)).Color;
            return (Read("ConsoleBackgroundBrush"), Read("ConsoleInputFocusBorderBrush"), Read("ConsoleInputBorderBrush"),
                Read("ConsoleScrollBarHoverBrush"), Read("ConsoleTextBrush"));
        }

        /// <summary>
        /// Returns the WCAG 2.x contrast ratio of two colors.
        /// </summary>
        /// <param name="first">The first opaque color.</param>
        /// <param name="second">The second opaque color.</param>
        /// <returns>The ratio, from 1 for equal luminance to 21 for black on white.</returns>
        private static double ContrastRatio(Color first, Color second)
        {
            double Linear(byte channel)
            {
                var value = channel / 255.0;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

            var luminances = new[] { Luminance(first), Luminance(second) };
            return (luminances.Max() + 0.05) / (luminances.Min() + 0.05);
        }

        /// <summary>
        /// Moves the mouse of the test thread over an element, the way WPF does after a hit test, so <c>IsMouseOver</c> changes on
        /// the element and its ancestors.
        /// </summary>
        /// <param name="element">The element, or <see langword="null"/> to move the mouse away.</param>
        private static void MoveMouseOver(IInputElement? element)
        {
            TestReflection.InvokeNonPublic(Mouse.PrimaryDevice, "ChangeMouseOver", element, Environment.TickCount);
        }

        /// <summary>
        /// Verifies that a log that overflows shows the track, the thumb and the arrows of its scrollbar without the mouse over it, in
        /// the console colors of the theme, and that the thumb is easy to tell from the track (issue #8640).
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void LogScrollBar_AtRest_ShowsTheThumbAndTheTrack(string theme)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const double minimumContrast = 3;
                var expected = GetExpectedColors(view, theme);
                var scrollBar = GetLogScrollBar(view);
                Assert.True(GetLogScrollViewer(view).ScrollableHeight > 0);
                Assert.False(scrollBar.IsMouseOver);

                // Act
                var actual = GetScrollBarColors(view);
                var arrows = GetDescendants<System.Windows.Shapes.Path>(scrollBar).ToArray();

                // Assert
                Assert.Equal(Visibility.Visible, scrollBar.Visibility);
                Assert.Equal((expected.Edge, expected.Track, expected.Idle), actual);
                Assert.True(ContrastRatio(actual.Thumb, actual.Track) >= minimumContrast);
                Assert.Equal(2, arrows.Length);
                Assert.All(arrows, arrow => Assert.True(arrow.ActualWidth > 0 && arrow.ActualHeight > 0));
                Assert.All(arrows, arrow => Assert.Equal(expected.Idle, ((SolidColorBrush)arrow.Fill).Color));
            }, theme: theme);
        }

        /// <summary>
        /// Verifies that a log that fits in the list shows no scrollbar (issue #8640).
        /// </summary>
        [Fact]
        public void LogScrollBar_LogThatFitsInTheList_IsNotShown()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scrollBar = GetLogScrollBar(view);
                Assert.Equal(Visibility.Visible, scrollBar.Visibility);

                // Act
                vm.RawLines.Clear();
                vm.RawLines.AddRange(Enumerable.Range(0, 5).Select(i => CreateLine(i, false)));
                Settle(view);

                // Assert
                Assert.Equal(Visibility.Collapsed, scrollBar.Visibility);
            }, theme: "Light");
        }

        /// <summary>
        /// Verifies that the thumb gets brighter under the mouse, or takes another system color in high contrast, and goes back
        /// to its color at rest when the mouse leaves (issue #8640).
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void LogScrollBar_ThumbUnderTheMouse_ChangesColor(string theme)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const double minimumStep = 1.5;
                var expected = GetExpectedColors(view, theme);
                var thumb = GetLogTrack(view).Thumb;

                try
                {
                    // Act
                    MoveMouseOver(thumb);
                    var isMouseOver = thumb.IsMouseOver;
                    var underTheMouse = GetScrollBarColors(view).Thumb;
                    MoveMouseOver(null);
                    var afterLeaving = GetScrollBarColors(view).Thumb;

                    // Assert
                    Assert.True(isMouseOver);
                    Assert.Equal(expected.Hover, underTheMouse);
                    Assert.Equal(expected.Idle, afterLeaving);
                    Assert.NotEqual(afterLeaving, underTheMouse);
                    if (theme != "HC")
                    {
                        Assert.True(ContrastRatio(underTheMouse, expected.Track) >= minimumStep * ContrastRatio(afterLeaving, expected.Track));
                    }
                }
                finally
                {
                    MoveMouseOver(null);
                }
            }, theme: theme);
        }

        /// <summary>
        /// Verifies that the thumb gets brighter still while it is dragged with the mouse over it, or takes another system color in
        /// high contrast (issue #8640).
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void LogScrollBar_DraggedThumb_ChangesColor(string theme)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const double minimumStep = 1.5;
                var expected = GetExpectedColors(view, theme);
                var thumb = GetLogTrack(view).Thumb;

                try
                {
                    // Act
                    MoveMouseOver(thumb);
                    TestReflection.InvokeNonPublic(thumb, "set_IsDragging", true);
                    var dragged = GetScrollBarColors(view).Thumb;

                    // Assert
                    Assert.True(thumb.IsMouseOver);
                    Assert.Equal(expected.Drag, dragged);
                    Assert.NotEqual(expected.Hover, dragged);
                    if (theme != "HC")
                    {
                        Assert.True(ContrastRatio(dragged, expected.Track) >= minimumStep * ContrastRatio(expected.Hover, expected.Track));
                    }
                }
                finally
                {
                    TestReflection.InvokeNonPublic(thumb, "set_IsDragging", false);
                    MoveMouseOver(null);
                }
            }, theme: theme);
        }

        /// <summary>
        /// Verifies that the arrows of the scrollbar take the hover color under the mouse and the drag color while pressed, and go
        /// back to their color at rest when they are released and the mouse leaves (issue #8640).
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void LogScrollBar_ArrowUnderTheMouseOrPressed_ChangesColor(string theme)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var expected = GetExpectedColors(view, theme);
                var buttons = GetDescendants<RepeatButton>(GetLogScrollBar(view))
                    .Where(button => button.Name.StartsWith("PART_ButtonScroll", StringComparison.Ordinal))
                    .ToArray();
                Color GetArrowColor(RepeatButton button) =>
                    ((SolidColorBrush)GetDescendants<System.Windows.Shapes.Path>(button).Single().Fill).Color;
                Assert.Equal(2, buttons.Length);

                foreach (var button in buttons)
                {
                    try
                    {
                        // Act
                        MoveMouseOver(button);
                        var isMouseOver = button.IsMouseOver;
                        var underTheMouse = GetArrowColor(button);
                        TestReflection.InvokeNonPublic(button, "set_IsPressed", true);
                        var pressed = GetArrowColor(button);
                        TestReflection.InvokeNonPublic(button, "set_IsPressed", false);
                        MoveMouseOver(null);
                        var afterLeaving = GetArrowColor(button);

                        // Assert
                        Assert.True(isMouseOver);
                        Assert.Equal(expected.Hover, underTheMouse);
                        Assert.Equal(expected.Drag, pressed);
                        Assert.Equal(expected.Idle, afterLeaving);
                        Assert.NotEqual(afterLeaving, underTheMouse);
                        Assert.NotEqual(underTheMouse, pressed);
                    }
                    finally
                    {
                        TestReflection.InvokeNonPublic(button, "set_IsPressed", false);
                        MoveMouseOver(null);
                    }
                }
            }, theme: theme);
        }

        /// <summary>
        /// Verifies that dragging the thumb up scrolls the log list and pauses the console, and that the list still only creates
        /// the lines in view (issue #8640).
        /// </summary>
        [Fact]
        public void LogScrollBar_ThumbDraggedUp_ScrollsAndPausesTheConsole()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scrollViewer = GetLogScrollViewer(view);
                RequestScroll(view, true);
                Settle(view);
                var bottom = scrollViewer.VerticalOffset;
                Assert.Equal(scrollViewer.ScrollableHeight, bottom, 3);
                Assert.False(vm.IsPaused);
                var track = GetLogTrack(view);
                var distance = track.ActualHeight / 4;
                var expected = bottom + track.ValueFromDistance(0, -distance);

                // Act
                track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(0, -distance));
                track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, -distance, false));
                Settle(view);

                // Assert
                Assert.InRange(expected, 1, bottom - 1);
                Assert.InRange(scrollViewer.VerticalOffset, expected - 1, expected + 1);
                Assert.True(vm.IsPaused);
                Assert.InRange(GetDescendants<ListBoxItem>(view.LogList).Count(), 1, LineCount / 2);
            }, theme: "Light");
        }

        /// <summary>
        /// Verifies that the arrow buttons scroll the log list by one line, and a click on the track above or below the thumb by
        /// about a page (issue #8640).
        /// </summary>
        /// <param name="page"><see langword="true"/> for a click on the track, <see langword="false"/> for an arrow button.</param>
        /// <param name="up"><see langword="true"/> for the upper button of the two.</param>
        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void LogScrollBar_ButtonClicked_ScrollsByALineOrAPage(bool page, bool up)
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var scrollViewer = GetLogScrollViewer(view);
                PauseByScrollingUp(view, vm);
                var track = GetLogTrack(view);
                var arrowName = up ? "PART_ButtonScrollUp" : "PART_ButtonScrollDown";
                var button = page
                    ? (up ? track.DecreaseRepeatButton : track.IncreaseRepeatButton)
                    : GetDescendants<RepeatButton>(GetLogScrollBar(view)).Single(candidate => candidate.Name == arrowName);

                // Act
                TestReflection.InvokeNonPublic(button, "OnClick");
                Settle(view);
                var lines = (scrollViewer.VerticalOffset - MiddleOffset) * (up ? -1 : 1);

                // Assert
                if (page)
                {
                    Assert.InRange(lines, scrollViewer.ViewportHeight / 2, scrollViewer.ViewportHeight + 1);
                }
                else
                {
                    Assert.Equal(1, lines, 3);
                }
            }, theme: "Light");
        }

        /// <summary>
        /// Verifies that the arrow buttons of the scrollbar, as the view creates them, have the automation name of the display
        /// language, here German, and not the English one (issue #8643).
        /// </summary>
        /// <param name="arrowName">The name of the arrow button in the scrollbar template.</param>
        /// <param name="nameKey">The <see cref="Strings"/> key of the button's automation name.</param>
        [Theory]
        [InlineData("PART_ButtonScrollUp", "Automation_ScrollUpButton_Name")]
        [InlineData("PART_ButtonScrollDown", "Automation_ScrollDownButton_Name")]
        public void LogScrollBar_ArrowButton_HasTheNameOfTheDisplayLanguage(string arrowName, string nameKey)
        {
            // Arrange
            var english = Strings.ResourceManager.GetString(nameKey, CultureInfo.InvariantCulture);
            var german = Strings.ResourceManager.GetString(nameKey, CultureInfo.GetCultureInfo("de"));
            string? name = null;

            // Act: the language is switched on the thread of the application, because WPF does not take it over from the caller
            Helper.EnsureApplication().Dispatcher.Invoke(() =>
            {
                using (new UiCultureScope("de"))
                {
                    OnConsoleView((view, vm) =>
                    {
                        var button = GetDescendants<RepeatButton>(GetLogScrollBar(view)).Single(candidate => candidate.Name == arrowName);
                        name = AutomationProperties.GetName(button);
                    }, theme: "Light");
                }
            });

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(german));
            Assert.NotEqual(english, german);
            Assert.Equal(german, name);
        }

        /// <summary>
        /// Verifies that the thumb keeps a height that is easy to see in a log so long that its share of the track would be
        /// a few pixels (issue #8640).
        /// </summary>
        [Fact]
        public void LogScrollBar_LongLog_KeepsTheThumbHighEnough()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                const int longLog = 20000;
                const double minimumHeight = 24;
                vm.RawLines.AddRange(Enumerable.Range(LineCount, longLog).Select(i => CreateLine(i, false)));

                // Act
                Settle(view);
                var scrollViewer = GetLogScrollViewer(view);
                var track = GetLogTrack(view);
                var share = track.ActualHeight * scrollViewer.ViewportHeight / scrollViewer.ExtentHeight;

                // Assert
                Assert.True(share < minimumHeight / 2);
                Assert.Equal(minimumHeight, track.Thumb.ActualHeight, 3);
            }, theme: "Light");
        }

        /// <summary>
        /// Verifies that only the log list has the console scrollbar, not the rest of the view (issue #8640).
        /// </summary>
        [Fact]
        public void LogScrollBar_Style_IsLimitedToTheLogList()
        {
            OnConsoleView((view, vm) =>
            {
                // Arrange
                var applicationStyle = Application.Current.FindResource(typeof(ScrollBar));

                // Act
                var viewStyle = view.FindResource(typeof(ScrollBar));
                var logListStyle = view.LogList.FindResource(typeof(ScrollBar));

                // Assert
                Assert.Same(applicationStyle, viewStyle);
                Assert.NotSame(applicationStyle, logListStyle);
            }, theme: "Light");
        }
    }
}
