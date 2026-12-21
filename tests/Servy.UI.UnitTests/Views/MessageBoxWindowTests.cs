using Servy.Testing;
using Servy.UI.Views;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Servy.UI.UnitTests.Views
{
    /// <summary>
    /// Tests for <see cref="MessageBoxWindow"/>, the theme-aware replacement of the native message box (#8517).
    /// The window is built, never shown, on the thread of the shared test <see cref="Application"/>.
    /// </summary>
    public class MessageBoxWindowTests
    {
        private static readonly Uri SharedStylesUri = new("pack://application:,,,/Servy.UI;component/Theming/SharedStyles.xaml");

        /// <summary>
        /// Ensures <c>SharedStyles.xaml</c> is merged into the shared test application's resources so
        /// <c>StaticResource</c> lookups such as <c>ServyWindowStyle</c> resolve when the window is constructed.
        /// </summary>
        /// <param name="app">The shared test application.</param>
        private static void EnsureSharedStyles(Application app)
        {
            if (!app.Resources.MergedDictionaries.Any(d => d.Source == SharedStylesUri))
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = SharedStylesUri });
            }
        }

        /// <summary>
        /// Builds an unowned <see cref="MessageBoxWindow"/> on the thread of the shared test application, runs
        /// <paramref name="inspect"/> on it there, and closes it afterwards unless it already closed.
        /// </summary>
        /// <typeparam name="T">The type of the inspected value.</typeparam>
        /// <param name="buttons">The button set.</param>
        /// <param name="image">The icon type.</param>
        /// <param name="inspect">Reads the values the test asserts; the second argument tells whether the window closed.</param>
        /// <param name="message">The body text.</param>
        /// <param name="caption">The title.</param>
        /// <returns>The value <paramref name="inspect"/> returned.</returns>
        private static T OnWindow<T>(
            MessageBoxButton buttons,
            MessageBoxImage image,
            Func<MessageBoxWindow, Func<bool>, T> inspect,
            string? message = "The service was installed.",
            string? caption = "Servy")
        {
            var app = Helper.EnsureApplication();
            return app.Dispatcher.Invoke(() =>
            {
                EnsureSharedStyles(app);

                var window = new MessageBoxWindow(message, caption, buttons, image, null);
                var closed = false;
                window.Closed += (_, _) => closed = true;
                try
                {
                    return inspect(window, () => closed);
                }
                finally
                {
                    if (!closed)
                    {
                        window.Close();
                    }
                }
            });
        }

        /// <summary>
        /// Describes a button as (visible, is default, is cancel, text).
        /// </summary>
        /// <param name="button">The button.</param>
        /// <returns>The described state.</returns>
        private static (bool Visible, bool IsDefault, bool IsCancel, string? Text) Describe(Button button)
        {
            return (button.Visibility == Visibility.Visible, button.IsDefault, button.IsCancel, button.Content as string);
        }

        /// <summary>
        /// Verifies that a YesNo dialog shows Yes as the default button and No as the cancel button, hides OK,
        /// and answers No until a button is clicked.
        /// </summary>
        [Fact]
        public void Constructor_YesNo_ShowsYesAsDefaultAndNoAsCancel()
        {
            // Arrange
            var buttons = MessageBoxButton.YesNo;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Question, (w, _) => (
                Yes: Describe(w.YesButton),
                No: Describe(w.NoButton),
                Ok: Describe(w.OkButton),
                YesText: MessageBoxLayout.GetButtonText(MessageBoxResult.Yes),
                NoText: MessageBoxLayout.GetButtonText(MessageBoxResult.No),
                w.Result));

            // Assert
            Assert.Equal((true, true, false, state.YesText), state.Yes);
            Assert.Equal((true, false, true, state.NoText), state.No);
            Assert.False(state.Ok.Visible);
            Assert.Equal(MessageBoxResult.No, state.Result);
        }

        /// <summary>
        /// Verifies that an OK dialog shows only OK, which answers both <c>Enter</c> and <c>Esc</c>.
        /// </summary>
        [Fact]
        public void Constructor_Ok_ShowsOnlyOkAsDefaultAndCancel()
        {
            // Arrange
            var buttons = MessageBoxButton.OK;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Information, (w, _) => (
                Ok: Describe(w.OkButton),
                YesVisible: w.YesButton.Visibility == Visibility.Visible,
                NoVisible: w.NoButton.Visibility == Visibility.Visible,
                OkText: MessageBoxLayout.GetButtonText(MessageBoxResult.OK),
                w.Result));

            // Assert
            Assert.Equal((true, true, true, state.OkText), state.Ok);
            Assert.False(state.YesVisible);
            Assert.False(state.NoVisible);
            Assert.Equal(MessageBoxResult.OK, state.Result);
        }

        /// <summary>
        /// Verifies that the caption is the title and the message is shown in the read-only <see cref="TextBlock"/>.
        /// </summary>
        [Fact]
        public void Constructor_CaptionAndMessage_SetTitleAndMessageText()
        {
            // Arrange
            const string message = "Failed to start the service.";
            const string caption = "Servy Manager";

            // Act
            var state = OnWindow(MessageBoxButton.OK, MessageBoxImage.Error, (w, _) => (
                w.Title,
                w.MessageText.Text), message, caption);

            // Assert
            Assert.Equal(caption, state.Title);
            Assert.Equal(message, state.Text);
        }

        /// <summary>
        /// Verifies that a dialog without an owner is centered on the screen, since there is no owner to center on.
        /// </summary>
        [Fact]
        public void Constructor_NoOwner_CentersOnTheScreen()
        {
            // Arrange
            var buttons = MessageBoxButton.OK;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Information, (w, _) => (w.Owner, w.WindowStartupLocation));

            // Assert
            Assert.Null(state.Owner);
            Assert.Equal(WindowStartupLocation.CenterScreen, state.WindowStartupLocation);
        }

        /// <summary>
        /// Verifies that an icon type shows its icon and <see cref="MessageBoxImage.None"/> hides the icon.
        /// </summary>
        [Fact]
        public void Constructor_IconType_ShowsTheIconOnlyWhenThereIsOne()
        {
            // Arrange
            var withIcon = MessageBoxImage.Warning;
            var withoutIcon = MessageBoxImage.None;

            // Act
            var warning = OnWindow(MessageBoxButton.OK, withIcon, (w, _) => (HasSource: w.IconImage.Source != null, w.IconImage.Visibility));
            var none = OnWindow(MessageBoxButton.OK, withoutIcon, (w, _) => (HasSource: w.IconImage.Source != null, w.IconImage.Visibility));

            // Assert
            Assert.Equal((true, Visibility.Visible), warning);
            Assert.Equal((false, Visibility.Collapsed), none);
        }

        /// <summary>
        /// Verifies that clicking Yes records Yes as the result and closes the dialog.
        /// </summary>
        [Fact]
        public void YesButtonClick_RecordsYesAndCloses()
        {
            // Arrange
            var buttons = MessageBoxButton.YesNo;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Question, (w, closed) =>
            {
                w.YesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return (w.Result, Closed: closed());
            });

            // Assert
            Assert.Equal(MessageBoxResult.Yes, state.Result);
            Assert.True(state.Closed);
        }

        /// <summary>
        /// Verifies that clicking the cancel button (No in a YesNo dialog) records No and does not close the dialog
        /// from the handler, leaving that to WPF's <see cref="Button.IsCancel"/> handling as the remarks of
        /// <c>OnButtonClick</c> say.
        /// </summary>
        [Fact]
        public void NoButtonClick_RecordsNoAndLeavesClosingToWpf()
        {
            // Arrange
            var buttons = MessageBoxButton.YesNo;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Question, (w, closed) =>
            {
                w.NoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return (w.Result, Closed: closed());
            });

            // Assert
            Assert.Equal(MessageBoxResult.No, state.Result);
            Assert.False(state.Closed);
        }

        /// <summary>
        /// Verifies that clicking OK in an OK dialog, where OK is both the default and the cancel button, records
        /// OK and does not close the dialog from the handler.
        /// </summary>
        [Fact]
        public void OkButtonClick_RecordsOkAndLeavesClosingToWpf()
        {
            // Arrange
            var buttons = MessageBoxButton.OK;

            // Act
            var state = OnWindow(buttons, MessageBoxImage.Information, (w, closed) =>
            {
                w.OkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return (w.Result, Closed: closed());
            });

            // Assert
            Assert.Equal(MessageBoxResult.OK, state.Result);
            Assert.False(state.Closed);
        }
    }
}
