using Servy.Core.Config;
using Servy.Manager.Views;
using Servy.Testing;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that Esc and a click elsewhere take the keyboard focus from the search button of the Services tab, from the
    /// filter controls of the Logs tab and, for Esc, from a button inside the services grid. A click elsewhere also clears
    /// the logical focus of the Services search button when it no longer has the keyboard focus.
    /// </summary>
    public class SearchControlsFocusTests
    {
        /// <summary>
        /// The controls a view under test reads, hosted together in one panel.
        /// </summary>
        private sealed class Controls
        {
            /// <summary>
            /// The search button of the Services tab or of the Logs tab.
            /// </summary>
            public Button SearchButton { get; } = new Button();

            /// <summary>
            /// The level filter of the Logs tab.
            /// </summary>
            public ComboBox Level { get; } = new ComboBox();

            /// <summary>
            /// The start date filter of the Logs tab.
            /// </summary>
            public DatePicker From { get; } = new DatePicker();

            /// <summary>
            /// The end date filter of the Logs tab.
            /// </summary>
            public DatePicker To { get; } = new DatePicker();

            /// <summary>
            /// A control that the handlers under test do not check.
            /// </summary>
            public TextBox Other { get; } = new TextBox();

            /// <summary>
            /// The services grid, with two rows.
            /// </summary>
            public DataGrid Grid { get; } = new DataGrid { ItemsSource = new[] { "A", "B" } };

            /// <summary>
            /// The Services tab, selected by default.
            /// </summary>
            public TabItem Tab { get; } = new TabItem { IsSelected = true };

            /// <summary>
            /// The search row of the Services tab, which its handlers also check. It never has the focus in these tests
            /// (see <see cref="SearchRowFocusTests"/>).
            /// </summary>
            public Grid ServicesRow { get; } = new Grid();

            /// <summary>
            /// The filter row of the Logs tab, which its handlers also check. It never has the focus in these tests
            /// (see <see cref="SearchRowFocusTests"/>).
            /// </summary>
            public StackPanel LogsRow { get; } = new StackPanel();
        }

        /// <summary>
        /// Runs a test on a new STA thread and shuts down the dispatcher of that thread afterwards. Without the shutdown,
        /// these tests leave a foreground thread behind and the test host exits with an error although every test passes.
        /// </summary>
        /// <param name="test">The test body.</param>
        private static void RunOnUiThread(Action test)
        {
            Helper.RunOnSTA(() =>
            {
                try
                {
                    test();
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        /// <summary>
        /// Creates a view without running its own constructor, which needs the resources of the application. Only the
        /// constructor of its WPF base class runs: without it WPF refuses to set the focused element.
        /// </summary>
        /// <typeparam name="TView">The type of the view.</typeparam>
        /// <typeparam name="TBase">The WPF base class of the view.</typeparam>
        /// <returns>The view, with its named elements still unassigned.</returns>
        private static TView Create<TView, TBase>()
            where TView : TBase
        {
            var view = (TView)FormatterServices.GetUninitializedObject(typeof(TView));
            var constructor = typeof(TBase).GetConstructor(Type.EmptyTypes);
            Assert.NotNull(constructor);
            constructor.Invoke(view, null);
            return view;
        }

        /// <summary>
        /// Creates the main window with the fields its focus handlers read.
        /// </summary>
        /// <param name="controls">The controls of the test.</param>
        /// <returns>The window.</returns>
        private static MainWindow CreateMainWindow(Controls controls)
        {
            var window = Create<MainWindow, Window>();
            TestReflection.SetField(window, "MainTab", controls.Tab);
            TestReflection.SetField(window, "ServicesSearchButton", controls.SearchButton);
            TestReflection.SetField(window, "ServicesDataGrid", controls.Grid);
            TestReflection.SetField(window, "ServicesSearchRow", controls.ServicesRow);
            return window;
        }

        /// <summary>
        /// Creates the Logs view with the fields its focus handlers read.
        /// </summary>
        /// <param name="controls">The controls of the test.</param>
        /// <returns>The view.</returns>
        private static LogsView CreateLogsView(Controls controls)
        {
            var view = Create<LogsView, UserControl>();
            TestReflection.SetField(view, "LogsSearchButton", controls.SearchButton);
            TestReflection.SetField(view, "LevelComboBox", controls.Level);
            TestReflection.SetField(view, "FromDatePicker", controls.From);
            TestReflection.SetField(view, "ToDatePicker", controls.To);
            TestReflection.SetField(view, "LogsSearchRow", controls.LogsRow);
            return view;
        }

        /// <summary>
        /// Hosts the controls, focuses one of them and runs a handler.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="focused">The control that gets the focus.</param>
        /// <param name="act">Runs the handler, given the presentation source.</param>
        /// <returns>Whether the keyboard focus is still within <paramref name="focused"/> afterwards.</returns>
        private static bool KeepsFocus(Controls controls, UIElement focused, Action<PresentationSource> act)
        {
            var root = new StackPanel();
            foreach (var control in new UIElement[] { controls.SearchButton, controls.Level, controls.From, controls.To, controls.Other, controls.Grid })
            {
                root.Children.Add(control);
            }

            using (var source = new HwndSource(new HwndSourceParameters("SearchControlsFocusTestHost") { Width = 400, Height = 400 }))
            {
                source.RootVisual = root;
                root.UpdateLayout();
                Keyboard.Focus(focused);
                Assert.True(focused.IsKeyboardFocusWithin);

                act(source);
                return focused.IsKeyboardFocusWithin;
            }
        }

        /// <summary>
        /// Calls the preview key handler of a view.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="method">The name of the handler.</param>
        /// <param name="source">The presentation source.</param>
        /// <param name="key">The pressed key.</param>
        /// <returns>Whether the handler marked the event as handled.</returns>
        private static bool PressKey(object view, string method, PresentationSource source, Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            TestReflection.InvokeNonPublic(view, method, view, args);
            return args.Handled;
        }

        /// <summary>
        /// Calls the preview mouse handler of a view.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="method">The name of the handler.</param>
        /// <param name="target">The clicked element.</param>
        private static void Click(object view, string method, UIElement target)
        {
            // The first source assigned to the event is also its original source
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseDownEvent,
                Source = target,
            };
            TestReflection.InvokeNonPublic(view, method, view, args);
        }

        /// <summary>
        /// Returns a control of the test by name.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The control.</returns>
        private static UIElement Get(Controls controls, string name)
        {
            return (UIElement)typeof(Controls).GetProperty(name).GetValue(controls);
        }

        /// <summary>
        /// Verifies that only Esc clears the focus of the Services search button, and only while the Services tab is active.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="focused">The control that has the focus.</param>
        /// <param name="tabSelected">Whether the Services tab is active.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(Key.Escape, "SearchButton", true, true)]
        [InlineData(Key.Escape, "SearchButton", false, false)]
        [InlineData(Key.Escape, "Other", true, false)]
        [InlineData(Key.Enter, "SearchButton", true, false)]
        public void MainWindowPreviewKeyDown_OnlyEscapeClearsTheSearchButtonFocus(Key key, string focused, bool tabSelected, bool expectedCleared)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                controls.Tab.IsSelected = tabSelected;
                var window = CreateMainWindow(controls);
                var handled = false;

                // Act
                var keepsFocus = KeepsFocus(controls, Get(controls, focused), source => handled = PressKey(window, "Window_PreviewKeyDown", source, key));

                // Assert
                Assert.Equal(expectedCleared, handled);
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that Esc on a focused button inside the services grid unselects every row and clears the focus.
        /// </summary>
        [Fact]
        public void MainWindowPreviewKeyDown_EscapeOnAButtonInTheGrid_UnselectsTheRowsAndClearsTheFocus()
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var cell = new FrameworkElementFactory(typeof(Button));
                controls.Grid.Columns.Add(new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = cell } });
                controls.Grid.SelectAll();
                var root = new StackPanel();
                root.Children.Add(controls.Grid);
                var window = CreateMainWindow(controls);

                using (var source = new HwndSource(new HwndSourceParameters("GridButtonFocusTestHost") { Width = 400, Height = 400 }))
                {
                    source.RootVisual = root;
                    root.UpdateLayout();
                    var row = (DataGridRow)controls.Grid.ItemContainerGenerator.ContainerFromIndex(0);
                    var button = UI.Helpers.Helper.GetVisualChild<Button>(row);
                    Assert.NotNull(button);
                    Keyboard.Focus(button);
                    Assert.True(button.IsKeyboardFocused);
                    Assert.Equal(2, controls.Grid.SelectedItems.Count);

                    // Act
                    var handled = PressKey(window, "Window_PreviewKeyDown", source, Key.Escape);

                    // Assert
                    Assert.True(handled);
                    Assert.Empty(controls.Grid.SelectedItems);
                    Assert.False(button.IsKeyboardFocused);
                }
            });
        }

        /// <summary>
        /// Verifies that a click clears the focus of the Services search button only when it lands elsewhere.
        /// </summary>
        /// <param name="focused">The control that has the focus.</param>
        /// <param name="clicked">The clicked control.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData("SearchButton", "Grid", true)]
        [InlineData("SearchButton", "SearchButton", false)]
        [InlineData("Other", "Grid", false)]
        public void MainWindowPreviewMouseDown_OnlyAClickOutsideClearsTheSearchButtonFocus(string focused, string clicked, bool expectedCleared)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var window = CreateMainWindow(controls);

                // Act
                var keepsFocus = KeepsFocus(controls, Get(controls, focused), _ => Click(window, "MainWindow_PreviewMouseDown", Get(controls, clicked)));

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that a click outside the Services search button also clears its logical focus when the button no longer
        /// has the keyboard focus, and that a click on the button keeps it (issue #8927).
        /// </summary>
        /// <param name="clicked">The clicked control.</param>
        /// <param name="expectedCleared">Whether the logical focus is expected to be cleared.</param>
        [Theory]
        [InlineData("Grid", true)]
        [InlineData("SearchButton", false)]
        public void MainWindowPreviewMouseDown_WithoutKeyboardFocus_OnlyAClickOutsideClearsTheLogicalFocusOfTheSearchButton(string clicked, bool expectedCleared)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var window = CreateMainWindow(controls);
                var scope = new StackPanel();
                FocusManager.SetIsFocusScope(scope, true);
                scope.Children.Add(controls.SearchButton);
                scope.Children.Add(controls.Grid);
                FocusManager.SetFocusedElement(scope, controls.SearchButton);
                Assert.Same(controls.SearchButton, FocusManager.GetFocusedElement(scope));
                Assert.False(controls.SearchButton.IsKeyboardFocusWithin);

                // Act
                Click(window, "MainWindow_PreviewMouseDown", Get(controls, clicked));

                // Assert
                Assert.Same(expectedCleared ? null : controls.SearchButton, FocusManager.GetFocusedElement(scope));
            });
        }

        /// <summary>
        /// Verifies that only Esc clears the focus of the Logs filter controls, and leaves the focus of another control alone.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="focused">The control that has the focus.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(Key.Escape, "SearchButton", true)]
        [InlineData(Key.Escape, "Level", true)]
        [InlineData(Key.Escape, "From", true)]
        [InlineData(Key.Escape, "To", true)]
        [InlineData(Key.Escape, "Other", false)]
        [InlineData(Key.Enter, "SearchButton", false)]
        public void LogsViewPreviewKeyDown_OnlyEscapeClearsTheFilterFocus(Key key, string focused, bool expectedCleared)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var view = CreateLogsView(controls);
                var handled = false;

                // Act
                var keepsFocus = KeepsFocus(controls, Get(controls, focused), source => handled = PressKey(view, "LogsView_PreviewKeyDown", source, key));

                // Assert
                Assert.Equal(expectedCleared, handled);
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that Esc and a click leave the focus alone while the level list is open, so the first Esc only closes it.
        /// </summary>
        [Fact]
        public void LogsView_OpenDropDown_KeepsTheFilterFocus()
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var view = CreateLogsView(controls);
                var handled = true;

                // Act
                var keepsFocus = KeepsFocus(controls, controls.SearchButton, source =>
                {
                    // A ComboBox refuses to open before it is loaded, which WPF reports through the dispatcher queue
                    controls.Level.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    controls.Level.IsDropDownOpen = true;
                    Assert.True(controls.Level.IsDropDownOpen);
                    handled = PressKey(view, "LogsView_PreviewKeyDown", source, Key.Escape);
                    Click(view, "RootGrid_PreviewMouseDown", controls.Other);
                });

                // Assert
                Assert.False(handled);
                Assert.True(keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that Esc and a click leave the focus alone while the calendar of a date filter is open, so the first Esc
        /// only closes it.
        /// </summary>
        /// <param name="field">The field of the date picker whose calendar is open.</param>
        [Theory]
        [InlineData("FromDatePicker")]
        [InlineData("ToDatePicker")]
        public void LogsView_OpenCalendar_KeepsTheFilterFocus(string field)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                // The open date picker is not hosted: it has no template, so no popup opens and takes the focus
                var controls = new Controls();
                var view = CreateLogsView(controls);
                var open = new DatePicker { IsDropDownOpen = true };
                Assert.True(open.IsDropDownOpen);
                TestReflection.SetField(view, field, open);
                var handled = true;

                // Act
                var keepsFocus = KeepsFocus(controls, controls.SearchButton, source =>
                {
                    handled = PressKey(view, "LogsView_PreviewKeyDown", source, Key.Escape);
                    Click(view, "RootGrid_PreviewMouseDown", controls.Other);
                });

                // Assert
                Assert.False(handled);
                Assert.True(keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that a click clears the focus of a Logs filter control only when it lands outside that control.
        /// </summary>
        /// <param name="focused">The control that has the focus.</param>
        /// <param name="clicked">The clicked control.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData("SearchButton", "Other", true)]
        [InlineData("Level", "Other", true)]
        [InlineData("From", "Other", true)]
        [InlineData("To", "Other", true)]
        [InlineData("SearchButton", "SearchButton", false)]
        [InlineData("From", "From", false)]
        public void LogsViewPreviewMouseDown_OnlyAClickOutsideClearsTheFilterFocus(string focused, string clicked, bool expectedCleared)
        {
            RunOnUiThread(() =>
            {
                // Arrange
                var controls = new Controls();
                var view = CreateLogsView(controls);

                // Act
                var keepsFocus = KeepsFocus(controls, Get(controls, focused), _ => Click(view, "RootGrid_PreviewMouseDown", Get(controls, clicked)));

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that the XAML of both views attaches the handlers and names the controls they check.
        /// </summary>
        /// <param name="file">The view file.</param>
        /// <param name="keyHandler">The preview key handler of the root element.</param>
        /// <param name="mouseHandler">The preview mouse handler.</param>
        /// <param name="names">The names of the checked controls.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "Window_PreviewKeyDown", "MainWindow_PreviewMouseDown", "ServicesSearchButton")]
        [InlineData("LogsView.xaml", "LogsView_PreviewKeyDown", "RootGrid_PreviewMouseDown", "LogsSearchButton", "LevelComboBox", "FromDatePicker", "ToDatePicker")]
        public void View_AttachesTheFocusHandlers(string file, string keyHandler, string mouseHandler, params string[] names)
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", file);
            var view = XDocument.Load(path).Root;
            var name = view.GetNamespaceOfPrefix("x") + "Name";

            // Act
            var mouseHandlers = view.DescendantsAndSelf().Select(element => element.Attribute("PreviewMouseDown")?.Value).Where(value => value != null);
            var declared = view.Descendants().Select(element => element.Attribute(name)?.Value).ToArray();

            // Assert
            Assert.Equal(keyHandler, view.Attribute("PreviewKeyDown")?.Value);
            Assert.Equal(mouseHandler, Assert.Single(mouseHandlers));
            Assert.All(names, expected => Assert.Contains(expected, declared));
        }
    }
}
