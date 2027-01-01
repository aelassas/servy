using Servy.Core.Config;
using Servy.Manager.Views;
using Servy.Manager.Views.Controls;
using Servy.Testing;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that Esc and a click outside the search row clear the keyboard focus from the search row container of the
    /// Services tab, the Logs tab and <see cref="ServiceListControl"/>. The containers stay focusable and take the focus
    /// when their search button is disabled during a search (issue #8922).
    /// </summary>
    public class SearchRowFocusTests
    {
        /// <summary>
        /// Hosts <paramref name="row"/>, with a label inside it and a button outside it, gives the row the keyboard focus and
        /// runs a handler.
        /// </summary>
        /// <param name="row">The search row container, which already holds the search button.</param>
        /// <param name="act">Runs the handler on the presentation source, the label inside the row and the button outside it.</param>
        /// <returns>Whether the row still has the keyboard focus afterwards.</returns>
        private static bool KeepsRowFocus(Panel row, Action<PresentationSource, UIElement, UIElement> act)
        {
            var label = new TextBlock { Text = "Label" };
            row.Children.Add(label);
            row.Focusable = true;
            var outside = new Button();
            var root = new StackPanel();
            root.Children.Add(row);
            root.Children.Add(outside);

            using (var source = new HwndSource(new HwndSourceParameters("SearchRowFocusTestHost") { Width = 200, Height = 200 }))
            {
                source.RootVisual = root;
                root.UpdateLayout();

                Keyboard.Focus(row);
                Assert.True(row.IsKeyboardFocused);

                act(source, label, outside);
                return row.IsKeyboardFocused;
            }
        }

        /// <summary>
        /// Creates <typeparamref name="T"/> without running its constructor, which needs the resources of the application,
        /// and runs only the constructor of <paramref name="baseType"/> on it, without which WPF refuses to change the
        /// focus state of the element.
        /// </summary>
        /// <typeparam name="T">The view to create.</typeparam>
        /// <param name="baseType">The WPF base class whose parameterless constructor runs on the instance.</param>
        /// <returns>The created view.</returns>
        private static T CreateView<T>(Type baseType)
        {
            var view = (T)FormatterServices.GetUninitializedObject(typeof(T));
            var constructor = baseType.GetConstructor(Type.EmptyTypes);
            Assert.NotNull(constructor);
            constructor.Invoke(view, null);
            return view;
        }

        /// <summary>
        /// Creates a key event for <paramref name="key"/> routed as <see cref="UIElement.PreviewKeyDownEvent"/>.
        /// </summary>
        /// <param name="source">The presentation source the event comes from.</param>
        /// <param name="key">The pressed key.</param>
        /// <returns>The event data.</returns>
        private static KeyEventArgs PreviewKey(PresentationSource source, Key key)
            => new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };

        /// <summary>
        /// Creates a left button event routed as <see cref="UIElement.PreviewMouseDownEvent"/> whose original source is
        /// <paramref name="target"/>.
        /// </summary>
        /// <param name="target">The clicked element.</param>
        /// <returns>The event data.</returns>
        private static MouseButtonEventArgs PreviewMouseDown(UIElement target)
        {
            // The first source assigned to the event is also its original source
            return new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseDownEvent,
                Source = target,
            };
        }

        /// <summary>
        /// Creates a <see cref="MainWindow"/> whose Services tab is selected and whose search row is <paramref name="row"/>.
        /// </summary>
        /// <param name="row">The search row container.</param>
        /// <returns>The window.</returns>
        private static MainWindow CreateMainWindow(Grid row)
        {
            var button = new Button();
            row.Children.Add(button);
            var window = CreateView<MainWindow>(typeof(Window));
            TestReflection.SetField(window, "MainTab", new TabItem { IsSelected = true });
            TestReflection.SetField(window, "ServicesSearchButton", button);
            TestReflection.SetField(window, "ServicesSearchRow", row);
            return window;
        }

        /// <summary>
        /// Creates a <see cref="LogsView"/> whose filter row is <paramref name="row"/>, with closed filter controls.
        /// </summary>
        /// <param name="row">The filter row container.</param>
        /// <returns>The view.</returns>
        private static LogsView CreateLogsView(StackPanel row)
        {
            var button = new Button();
            row.Children.Add(button);
            var view = CreateView<LogsView>(typeof(UserControl));
            TestReflection.SetField(view, "LevelComboBox", new ComboBox());
            TestReflection.SetField(view, "FromDatePicker", new DatePicker());
            TestReflection.SetField(view, "ToDatePicker", new DatePicker());
            TestReflection.SetField(view, "LogsSearchButton", button);
            TestReflection.SetField(view, "LogsSearchRow", row);
            return view;
        }

        /// <summary>
        /// Creates a <see cref="ServiceListControl"/> whose search row is <paramref name="row"/>.
        /// </summary>
        /// <param name="row">The search row container.</param>
        /// <returns>The control.</returns>
        private static ServiceListControl CreateServiceList(DockPanel row)
        {
            var button = new Button();
            row.Children.Add(button);
            var control = CreateView<ServiceListControl>(typeof(UserControl));
            TestReflection.SetField(control, "SearchButton", button);
            TestReflection.SetField(control, "SearchRow", row);
            return control;
        }

        /// <summary>
        /// Verifies that Esc clears the focus from the focused Services search row and is handled, and that another key keeps it.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(Key.Escape, true)]
        [InlineData(Key.Enter, false)]
        public void MainWindowPreviewKeyDown_EscapeClearsTheSearchRowFocus(Key key, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new Grid();
                var window = CreateMainWindow(row);
                var handled = false;

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) =>
                {
                    var args = PreviewKey(source, key);
                    TestReflection.InvokeNonPublic(window, "Window_PreviewKeyDown", window, args);
                    handled = args.Handled;
                });

                // Assert
                Assert.Equal(expectedCleared, handled);
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that a click clears the focus from the focused Services search row only when it lands outside the row.
        /// </summary>
        /// <param name="clickInside">Whether the click lands on a label inside the row.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void MainWindowPreviewMouseDown_OnlyAClickOutsideClearsTheSearchRowFocus(bool clickInside, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new Grid();
                var window = CreateMainWindow(row);

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) =>
                    TestReflection.InvokeNonPublic(window, "MainWindow_PreviewMouseDown", window, PreviewMouseDown(clickInside ? inside : outside)));

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that Esc clears the focus from the focused Logs filter row and is handled, and that another key keeps it.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(Key.Escape, true)]
        [InlineData(Key.Enter, false)]
        public void LogsViewPreviewKeyDown_EscapeClearsTheSearchRowFocus(Key key, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new StackPanel();
                var view = CreateLogsView(row);
                var handled = false;

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) =>
                {
                    var args = PreviewKey(source, key);
                    TestReflection.InvokeNonPublic(view, "LogsView_PreviewKeyDown", view, args);
                    handled = args.Handled;
                });

                // Assert
                Assert.Equal(expectedCleared, handled);
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that a click clears the focus from the focused Logs filter row only when it lands outside the row.
        /// </summary>
        /// <param name="clickInside">Whether the click lands on a label inside the row.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void LogsViewRootGridPreviewMouseDown_OnlyAClickOutsideClearsTheSearchRowFocus(bool clickInside, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new StackPanel();
                var view = CreateLogsView(row);

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) =>
                    TestReflection.InvokeNonPublic(view, "RootGrid_PreviewMouseDown", view, PreviewMouseDown(clickInside ? inside : outside)));

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that <see cref="ServiceListControl.ClearSearchButtonFocusOnEscape"/> clears the focus from the focused
        /// search row and reports it.
        /// </summary>
        [Fact]
        public void ServiceListControlClearSearchButtonFocusOnEscape_ClearsTheSearchRowFocus()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new DockPanel();
                var control = CreateServiceList(row);
                var cleared = false;

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) => cleared = control.ClearSearchButtonFocusOnEscape());

                // Assert
                Assert.True(cleared);
                Assert.False(keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that <see cref="ServiceListControl.ClearSearchButtonFocusOnClickOutside"/> clears the focus from the
        /// focused search row only when the click lands outside the row.
        /// </summary>
        /// <param name="clickInside">Whether the click lands on a label inside the row.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ServiceListControlClearSearchButtonFocusOnClickOutside_OnlyAClickOutsideClearsTheSearchRowFocus(bool clickInside, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var row = new DockPanel();
                var control = CreateServiceList(row);

                // Act
                var keepsFocus = KeepsRowFocus(row, (source, inside, outside) =>
                    control.ClearSearchButtonFocusOnClickOutside(clickInside ? inside : outside));

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that each search row container is named, so the handlers can check it, and stays focusable with its
        /// focus visual style.
        /// </summary>
        /// <param name="relativePath">The XAML file under <c>src/Servy.Manager/Views</c>.</param>
        /// <param name="rowName">The expected name of the search row container.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "ServicesSearchRow")]
        [InlineData("LogsView.xaml", "LogsSearchRow")]
        [InlineData("Controls/ServiceListControl.xaml", "SearchRow")]
        public void SearchRow_IsNamedAndFocusable(string relativePath, string rowName)
        {
            // Arrange
            var path = Path.Combine(new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views" }
                .Concat(relativePath.Split('/')).ToArray());
            var view = XDocument.Load(path).Root;
            var name = view.GetNamespaceOfPrefix("x") + "Name";

            // Act
            var row = view.Descendants().Single(element => (string)element.Attribute(name) == rowName);

            // Assert
            Assert.Equal("True", (string)row.Attribute("Focusable"));
            Assert.Equal("{StaticResource ToolbarFocusVisualStyle}", (string)row.Attribute("FocusVisualStyle"));
        }
    }
}
