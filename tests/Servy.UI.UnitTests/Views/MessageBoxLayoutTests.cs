using Servy.UI.Resources;
using Servy.UI.Views;
using System.Windows;

namespace Servy.UI.UnitTests.Views
{
    /// <summary>
    /// Tests for <see cref="MessageBoxLayout"/>, which decides the buttons, button texts, default and cancel
    /// buttons and icon of the theme-aware <see cref="MessageBoxWindow"/> (#8517).
    /// </summary>
    public class MessageBoxLayoutTests
    {
        /// <summary>
        /// Verifies that each supported button set lists its buttons in the order the native message box shows them.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <param name="expected">The expected results, left to right.</param>
        [Theory]
        [InlineData(MessageBoxButton.OK, new[] { MessageBoxResult.OK })]
        [InlineData(MessageBoxButton.YesNo, new[] { MessageBoxResult.Yes, MessageBoxResult.No })]
        public void GetButtons_SupportedSet_ReturnsTheButtonsInOrder(MessageBoxButton buttons, MessageBoxResult[] expected)
        {
            // Arrange
            // (the button set and the expected buttons come from the inline data)

            // Act
            var actual = MessageBoxLayout.GetButtons(buttons);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that a button set the message box service never uses is refused instead of showing no button.
        /// </summary>
        /// <param name="buttons">The unsupported button set.</param>
        [Theory]
        [InlineData(MessageBoxButton.OKCancel)]
        [InlineData(MessageBoxButton.YesNoCancel)]
        public void GetButtons_UnsupportedSet_Throws(MessageBoxButton buttons)
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => MessageBoxLayout.GetButtons(buttons));
        }

        /// <summary>
        /// Verifies that <c>Enter</c> clicks OK in an OK dialog and Yes in a YesNo dialog.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <param name="expected">The expected default result.</param>
        [Theory]
        [InlineData(MessageBoxButton.OK, MessageBoxResult.OK)]
        [InlineData(MessageBoxButton.YesNo, MessageBoxResult.Yes)]
        public void GetDefaultResult_SupportedSet_ReturnsTheFirstButton(MessageBoxButton buttons, MessageBoxResult expected)
        {
            // Arrange
            // (the button set and the expected result come from the inline data)

            // Act
            var actual = MessageBoxLayout.GetDefaultResult(buttons);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that <c>Esc</c> (and closing from the title bar) answers OK in an OK dialog and No in a YesNo dialog,
        /// so a dismissed confirmation is never taken as a yes.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <param name="expected">The expected cancel result.</param>
        [Theory]
        [InlineData(MessageBoxButton.OK, MessageBoxResult.OK)]
        [InlineData(MessageBoxButton.YesNo, MessageBoxResult.No)]
        public void GetCancelResult_SupportedSet_ReturnsTheDismissingButton(MessageBoxButton buttons, MessageBoxResult expected)
        {
            // Arrange
            // (the button set and the expected result come from the inline data)

            // Act
            var actual = MessageBoxLayout.GetCancelResult(buttons);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that every button reads its own localized text from the Servy.UI resources.
        /// </summary>
        [Fact]
        public void GetButtonText_EachButton_ReturnsItsLocalizedText()
        {
            // Arrange
            var expected = new[] { Strings.Button_OK, Strings.Button_Yes, Strings.Button_No };

            // Act
            var actual = new[]
            {
                MessageBoxLayout.GetButtonText(MessageBoxResult.OK),
                MessageBoxLayout.GetButtonText(MessageBoxResult.Yes),
                MessageBoxLayout.GetButtonText(MessageBoxResult.No),
            };

            // Assert
            Assert.Equal(expected, actual);
            Assert.Equal(3, actual.Distinct(StringComparer.Ordinal).Count());
        }

        /// <summary>
        /// Verifies that each icon type maps to the Windows system icon the native message box shows for it.
        /// </summary>
        [Fact]
        public void GetSystemIcon_EachIconType_ReturnsTheMatchingSystemIcon()
        {
            // Arrange
            var expected = new[]
            {
                System.Drawing.SystemIcons.Information,
                System.Drawing.SystemIcons.Warning,
                System.Drawing.SystemIcons.Error,
                System.Drawing.SystemIcons.Question,
            };

            // Act
            var actual = new[]
            {
                MessageBoxLayout.GetSystemIcon(MessageBoxImage.Information),
                MessageBoxLayout.GetSystemIcon(MessageBoxImage.Warning),
                MessageBoxLayout.GetSystemIcon(MessageBoxImage.Error),
                MessageBoxLayout.GetSystemIcon(MessageBoxImage.Question),
            };

            // Assert
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.Same(expected[i], actual[i]);
            }
        }

        /// <summary>
        /// Verifies that <see cref="MessageBoxImage.None"/> shows no icon.
        /// </summary>
        [Fact]
        public void GetSystemIcon_None_ReturnsNull()
        {
            // Arrange
            var image = MessageBoxImage.None;

            // Act
            var icon = MessageBoxLayout.GetSystemIcon(image);

            // Assert
            Assert.Null(icon);
        }

        /// <summary>
        /// Verifies that the default-button lookup refuses a button set the dialog never shows.
        /// </summary>
        [Fact]
        public void GetDefaultResult_UnsupportedSet_Throws()
        {
            // Arrange
            var buttons = MessageBoxButton.OKCancel;

            // Act & Assert
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => MessageBoxLayout.GetDefaultResult(buttons));
            Assert.Equal("buttons", ex.ParamName);
        }

        /// <summary>
        /// Verifies that the cancel-button lookup refuses a button set the dialog never shows.
        /// </summary>
        [Fact]
        public void GetCancelResult_UnsupportedSet_Throws()
        {
            // Arrange
            var buttons = MessageBoxButton.YesNoCancel;

            // Act & Assert
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => MessageBoxLayout.GetCancelResult(buttons));
            Assert.Equal("buttons", ex.ParamName);
        }

        /// <summary>
        /// Verifies that the button-text lookup refuses a result the dialog has no button for.
        /// </summary>
        [Fact]
        public void GetButtonText_UnsupportedResult_Throws()
        {
            // Arrange
            var result = MessageBoxResult.Cancel;

            // Act & Assert
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => MessageBoxLayout.GetButtonText(result));
            Assert.Equal("result", ex.ParamName);
        }
    }
}
