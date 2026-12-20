using Servy.UI.Resources;
using System.Windows;
using DrawingIcon = System.Drawing.Icon;
using DrawingSystemIcons = System.Drawing.SystemIcons;

namespace Servy.UI.Views
{
    /// <summary>
    /// Decides what a <see cref="MessageBoxWindow"/> shows for a button set and an icon type: which buttons,
    /// their localized texts, which button answers <c>Enter</c> and <c>Esc</c>, and which system icon.
    /// </summary>
    /// <remarks>
    /// Kept apart from the window so the choices can be tested without a WPF window or a desktop session.
    /// Only the button sets <see cref="Servy.UI.Services.IMessageBoxService"/> uses are supported: <see cref="MessageBoxButton.OK"/>
    /// and <see cref="MessageBoxButton.YesNo"/>.
    /// </remarks>
    internal static class MessageBoxLayout
    {
        /// <summary>
        /// Returns the buttons of a button set, in the order the dialog shows them from left to right.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <returns>The result each button stands for: OK, or Yes then No.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="buttons"/> is not OK or YesNo.</exception>
        internal static IReadOnlyList<MessageBoxResult> GetButtons(MessageBoxButton buttons)
        {
            return buttons switch
            {
                MessageBoxButton.OK => new[] { MessageBoxResult.OK },
                MessageBoxButton.YesNo => new[] { MessageBoxResult.Yes, MessageBoxResult.No },
                _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, "Only the OK and YesNo button sets are supported."),
            };
        }

        /// <summary>
        /// Returns the result of the default button, the one <c>Enter</c> clicks.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <returns><see cref="MessageBoxResult.OK"/> for OK, <see cref="MessageBoxResult.Yes"/> for YesNo, as in the native message box.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="buttons"/> is not OK or YesNo.</exception>
        internal static MessageBoxResult GetDefaultResult(MessageBoxButton buttons)
        {
            return buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.Yes,
                _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, "Only the OK and YesNo button sets are supported."),
            };
        }

        /// <summary>
        /// Returns the result of the cancel button, the one <c>Esc</c> clicks. It is also the result when the user
        /// closes the dialog from its title bar.
        /// </summary>
        /// <param name="buttons">The button set.</param>
        /// <returns><see cref="MessageBoxResult.OK"/> for OK, <see cref="MessageBoxResult.No"/> for YesNo.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="buttons"/> is not OK or YesNo.</exception>
        internal static MessageBoxResult GetCancelResult(MessageBoxButton buttons)
        {
            return buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, "Only the OK and YesNo button sets are supported."),
            };
        }

        /// <summary>
        /// Returns the localized text of the button that stands for a result.
        /// </summary>
        /// <param name="result">The result of the button: OK, Yes or No.</param>
        /// <returns>The button text in the current UI culture.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="result"/> is not OK, Yes or No.</exception>
        internal static string GetButtonText(MessageBoxResult result)
        {
            return result switch
            {
                MessageBoxResult.OK => Strings.Button_OK,
                MessageBoxResult.Yes => Strings.Button_Yes,
                MessageBoxResult.No => Strings.Button_No,
                _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Only the OK, Yes and No buttons are supported."),
            };
        }

        /// <summary>
        /// Returns the Windows system icon for an icon type, the same icon the native message box shows.
        /// </summary>
        /// <param name="image">The icon type.</param>
        /// <returns>
        /// The shared system icon (do not dispose it), or <c>null</c> for <see cref="MessageBoxImage.None"/> and any
        /// other value, in which case the dialog shows no icon.
        /// </returns>
        internal static DrawingIcon? GetSystemIcon(MessageBoxImage image)
        {
            return image switch
            {
                MessageBoxImage.Information => DrawingSystemIcons.Information,
                MessageBoxImage.Warning => DrawingSystemIcons.Warning,
                MessageBoxImage.Error => DrawingSystemIcons.Error,
                MessageBoxImage.Question => DrawingSystemIcons.Question,
                _ => null,
            };
        }
    }
}
