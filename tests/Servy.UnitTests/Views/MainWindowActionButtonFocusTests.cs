using Servy.Core.Config;
using Servy.Testing;
using Servy.Views;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Xml.Linq;
using Xunit;

namespace Servy.UnitTests.Views
{
    /// <summary>
    /// Tests that Esc and a click outside the action buttons of the main window take the keyboard focus from them.
    /// </summary>
    public class MainWindowActionButtonFocusTests
    {
        /// <summary>
        /// Focuses one of two buttons, one inside and one outside the action button panel, and runs a handler of the window.
        /// The window is created without running its constructor, which needs the resources of the application: only the
        /// <see cref="Window"/> constructor runs on it, and its <c>ActionButtonsPanel</c> field is assigned to the panel of the test.
        /// </summary>
        /// <param name="focusActionButton">Whether the button inside the panel gets the focus, instead of the one outside it.</param>
        /// <param name="act">Runs the handler on the window, the presentation source, the button inside and the button outside.</param>
        /// <returns>Whether the focused button still has the keyboard focus afterwards.</returns>
        private static bool KeepsFocus(bool focusActionButton, Action<MainWindow, PresentationSource, Button, Button> act)
        {
            var inside = new Button();
            var outside = new Button();
            var panel = new UniformGrid();
            panel.Children.Add(inside);
            var root = new StackPanel();
            root.Children.Add(panel);
            root.Children.Add(outside);

            using (var source = new HwndSource(new HwndSourceParameters("ActionButtonFocusTestHost") { Width = 100, Height = 100 }))
            {
                source.RootVisual = root;
                root.UpdateLayout();

                var window = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                // Only the Window constructor runs: without it WPF refuses to set the focused element of the window
                var constructor = typeof(Window).GetConstructor(Type.EmptyTypes);
                Assert.NotNull(constructor);
                constructor.Invoke(window, null);
                TestReflection.SetField(window, "ActionButtonsPanel", panel);

                var focused = focusActionButton ? inside : outside;
                Keyboard.Focus(focused);
                Assert.True(focused.IsKeyboardFocused);

                act(window, source, inside, outside);
                return focused.IsKeyboardFocused;
            }
        }

        /// <summary>
        /// Verifies that only Esc clears the focus, only from an action button, and that it is handled only then.
        /// </summary>
        /// <param name="key">The pressed key.</param>
        /// <param name="focusActionButton">Whether an action button has the focus.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared and the key handled.</param>
        [Theory]
        [InlineData(Key.Escape, true, true)]
        [InlineData(Key.Escape, false, false)]
        [InlineData(Key.Enter, true, false)]
        public void WindowPreviewKeyDown_OnlyEscapeClearsTheActionButtonFocus(Key key, bool focusActionButton, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var handled = false;

                // Act
                var keepsFocus = KeepsFocus(focusActionButton, (window, source, inside, outside) =>
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
                    TestReflection.InvokeNonPublic(window, "Window_PreviewKeyDown", window, args);
                    handled = args.Handled;
                });

                // Assert
                Assert.Equal(expectedCleared, handled);
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that a click clears the focus of an action button only when it lands outside the panel, and that it
        /// leaves the focus of another control alone.
        /// </summary>
        /// <param name="focusActionButton">Whether an action button has the focus.</param>
        /// <param name="clickInside">Whether the click lands on the action button.</param>
        /// <param name="expectedCleared">Whether the focus is expected to be cleared.</param>
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        public void RootPanelPreviewMouseDown_OnlyAClickOutsideClearsTheActionButtonFocus(bool focusActionButton, bool clickInside, bool expectedCleared)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent };

                // Act
                var keepsFocus = KeepsFocus(focusActionButton, (window, source, inside, outside) =>
                {
                    // The first source assigned to the event is also its original source
                    args.Source = clickInside ? inside : outside;
                    TestReflection.InvokeNonPublic(window, "RootPanel_PreviewMouseDown", window, args);
                });

                // Assert
                Assert.Equal(expectedCleared, !keepsFocus);
            });
        }

        /// <summary>
        /// Verifies that <c>MainWindow.xaml</c> attaches both handlers and that the panel they check holds the five action buttons.
        /// </summary>
        [Fact]
        public void MainWindow_AttachesBothHandlersAndNamesTheActionButtonPanel()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy", "Views", "MainWindow.xaml");
            var window = XElement.Load(path);
            var presentation = window.GetDefaultNamespace();
            var name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";

            // Act
            var rootPanel = window.Elements(presentation + "DockPanel").Single();
            var buttons = window.Descendants(presentation + "UniformGrid")
                .Single(element => element.Attribute(name)?.Value == "ActionButtonsPanel")
                .Elements(presentation + "Button")
                .Select(button => button.Attribute("Command")?.Value)
                .ToArray();

            // Assert
            Assert.Equal("Window_PreviewKeyDown", window.Attribute("PreviewKeyDown")?.Value);
            Assert.Equal("RootPanel_PreviewMouseDown", rootPanel.Attribute("PreviewMouseDown")?.Value);
            Assert.Equal(
                new[] { "{Binding InstallCommand}", "{Binding UninstallCommand}", "{Binding StartCommand}", "{Binding StopCommand}", "{Binding RestartCommand}" },
                buttons);
        }
    }
}
