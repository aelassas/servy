using Servy.Manager.Views;
using Servy.Manager.Views.Controls;
using Servy.Testing;
using System;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that <see cref="LogsView"/> and <see cref="ServiceListControl"/> clear the focus of their search controls
    /// through <see cref="ServiceSearchUserControl.ClearFocusOnClickOutside"/> after a click outside them, so they also
    /// clear the logical focus of a control that no longer has the keyboard focus, which WPF would otherwise give back
    /// when the window is activated again (issues #8613, #8625 and #8923). Keyboard focus needs a window, so only the
    /// logical focus is set and observed.
    /// </summary>
    public class SharedClickOutsideFocusTests
    {
        /// <summary>
        /// Creates <typeparamref name="T"/> without running its constructor, which needs the resources of the application,
        /// and runs only the constructor of <see cref="UserControl"/> on it.
        /// </summary>
        /// <typeparam name="T">The view to create.</typeparam>
        /// <returns>The created view.</returns>
        private static T CreateView<T>()
            where T : UserControl
        {
            var view = (T)FormatterServices.GetUninitializedObject(typeof(T));
            var constructor = typeof(UserControl).GetConstructor(Type.EmptyTypes);
            Assert.NotNull(constructor);
            constructor.Invoke(view, null);
            return view;
        }

        /// <summary>
        /// Places <paramref name="button"/> and a second button in a focus scope and makes <paramref name="button"/> the
        /// focused element of that scope, without giving it the keyboard focus.
        /// </summary>
        /// <param name="button">The search button whose logical focus is observed.</param>
        /// <returns>The focus scope and the button outside <paramref name="button"/> that the click lands on.</returns>
        private static (StackPanel Scope, Button Outside) FocusLogically(Button button)
        {
            var outside = new Button();
            var scope = new StackPanel();
            FocusManager.SetIsFocusScope(scope, true);
            scope.Children.Add(button);
            scope.Children.Add(outside);

            FocusManager.SetFocusedElement(scope, button);
            Assert.Same(button, FocusManager.GetFocusedElement(scope));
            Assert.False(button.IsKeyboardFocusWithin);
            return (scope, outside);
        }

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
        /// Verifies that a click outside the Logs search button clears its logical focus even though the button has no
        /// keyboard focus, as <see cref="ServiceSearchUserControl.ClearFocusOnClickOutside"/> does.
        /// </summary>
        [Fact]
        public void LogsViewRootGridPreviewMouseDown_ClickOutside_ClearsLogicalFocusWithoutKeyboardFocus()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var button = new Button();
                var view = CreateView<LogsView>();
                TestReflection.SetField(view, "LevelComboBox", new ComboBox());
                TestReflection.SetField(view, "FromDatePicker", new DatePicker());
                TestReflection.SetField(view, "ToDatePicker", new DatePicker());
                TestReflection.SetField(view, "LogsSearchButton", button);
                TestReflection.SetField(view, "LogsSearchRow", new StackPanel());
                var (scope, outside) = FocusLogically(button);

                // Act
                TestReflection.InvokeNonPublic(view, "RootGrid_PreviewMouseDown", view, PreviewMouseDown(outside));

                // Assert
                Assert.Null(FocusManager.GetFocusedElement(scope));
            });
        }

        /// <summary>
        /// Verifies that <see cref="ServiceListControl.ClearSearchButtonFocusOnClickOutside"/> clears the logical focus of
        /// the search button after a click outside it even though the button has no keyboard focus, as
        /// <see cref="ServiceSearchUserControl.ClearFocusOnClickOutside"/> does.
        /// </summary>
        [Fact]
        public void ServiceListControlClearSearchButtonFocusOnClickOutside_ClickOutside_ClearsLogicalFocusWithoutKeyboardFocus()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var button = new Button();
                var control = CreateView<ServiceListControl>();
                TestReflection.SetField(control, "SearchButton", button);
                TestReflection.SetField(control, "SearchRow", new DockPanel());
                var (scope, outside) = FocusLogically(button);

                // Act
                control.ClearSearchButtonFocusOnClickOutside(outside);

                // Assert
                Assert.Null(FocusManager.GetFocusedElement(scope));
            });
        }
    }
}
