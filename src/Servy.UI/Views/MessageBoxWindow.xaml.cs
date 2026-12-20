using Servy.UI.Services;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Servy.UI.Views
{
    /// <summary>
    /// A modal message box drawn by WPF, so it follows the application theme (system, light, dark and Windows
    /// high contrast) through the <c>DynamicResource</c> brushes of the theme dictionaries, unlike the native
    /// Win32 message box, which always stays light.
    /// </summary>
    /// <remarks>
    /// It supports the OK and YesNo button sets and the Information, Warning, Error and Question icons;
    /// <see cref="MessageBoxLayout"/> decides what each one shows. Pressing <c>Ctrl+C</c> copies the message text
    /// to the clipboard, matching the native Win32 message box.
    /// </remarks>
    public partial class MessageBoxWindow : Window
    {
        /// <summary>
        /// Gets the result of the button the user clicked. Until a button is clicked it is the result of the cancel
        /// button, which is also what closing the dialog from its title bar returns.
        /// </summary>
        public MessageBoxResult Result { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="MessageBoxWindow"/> class. Call it on the UI thread.
        /// </summary>
        /// <param name="message">The body text to display; <c>null</c> shows an empty body.</param>
        /// <param name="caption">The title of the dialog; <c>null</c> shows an empty title.</param>
        /// <param name="buttons">The button set: <see cref="MessageBoxButton.OK"/> or <see cref="MessageBoxButton.YesNo"/>.</param>
        /// <param name="image">The icon the dialog shows; <see cref="MessageBoxImage.None"/> shows none.</param>
        /// <param name="owner">
        /// The window that owns the dialog, which is centered on it, or <c>null</c> for an unowned dialog centered on the screen.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="buttons"/> is not OK or YesNo.</exception>
        public MessageBoxWindow(string? message, string? caption, MessageBoxButton buttons, MessageBoxImage image, Window? owner)
        {
            var results = MessageBoxLayout.GetButtons(buttons);
            var defaultResult = MessageBoxLayout.GetDefaultResult(buttons);
            var cancelResult = MessageBoxLayout.GetCancelResult(buttons);

            InitializeComponent();

            Title = caption ?? string.Empty;
            MessageText.Text = message ?? string.Empty;
            Result = cancelResult;

            foreach (var result in results)
            {
                var button = GetButton(result);
                button.Content = MessageBoxLayout.GetButtonText(result);
                button.Tag = result;
                button.IsDefault = result == defaultResult;
                button.IsCancel = result == cancelResult;
                button.Visibility = Visibility.Visible;
            }

            var icon = MessageBoxLayout.GetSystemIcon(image);
            if (icon != null)
            {
                IconImage.Source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            else
            {
                IconImage.Visibility = Visibility.Collapsed;
            }

            Owner = owner;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;

            // Start with the keyboard focus on the default button, as the native message box does.
            var defaultButton = GetButton(defaultResult);
            Loaded += (_, _) => defaultButton.Focus();
        }

        /// <summary>
        /// Shows a modal <see cref="MessageBoxWindow"/> owned by the window <see cref="DialogOwner.Resolve"/> returns,
        /// or an unowned one when it returns <c>null</c>, and waits until it is closed. Call it on the UI thread.
        /// </summary>
        /// <param name="message">The body text to display.</param>
        /// <param name="caption">The title of the dialog.</param>
        /// <param name="buttons">The button set: <see cref="MessageBoxButton.OK"/> or <see cref="MessageBoxButton.YesNo"/>.</param>
        /// <param name="image">The icon the dialog shows.</param>
        /// <returns>The result of the button the user clicked, or of the cancel button when the dialog was closed otherwise.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="buttons"/> is not OK or YesNo.</exception>
        /// <remarks>Excluded from code coverage: it shows a real modal window, which needs an interactive desktop session.</remarks>
        [ExcludeFromCodeCoverage]
        internal static MessageBoxResult ShowModal(string? message, string? caption, MessageBoxButton buttons, MessageBoxImage image)
        {
            var window = new MessageBoxWindow(message, caption, buttons, image, DialogOwner.Resolve());
            window.ShowDialog();
            return window.Result;
        }

        /// <summary>
        /// Returns the button of the dialog that stands for a result.
        /// </summary>
        /// <param name="result">The result: OK, Yes or No.</param>
        /// <returns>The button.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="result"/> is not OK, Yes or No.</exception>
        private Button GetButton(MessageBoxResult result)
        {
            return result switch
            {
                MessageBoxResult.OK => OkButton,
                MessageBoxResult.Yes => YesButton,
                MessageBoxResult.No => NoButton,
                _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Only the OK, Yes and No buttons are supported."),
            };
        }

        /// <summary>
        /// Copies the message text to the clipboard when the user presses <c>Ctrl+C</c>.
        /// </summary>
        /// <param name="sender">The window.</param>
        /// <param name="e">The command event data.</param>
        private void OnCopyCommand(object sender, ExecutedRoutedEventArgs e)
        {
            Clipboard.SetText(MessageText.Text);
        }

        /// <summary>
        /// Records the result of the clicked button and closes the dialog.
        /// </summary>
        /// <param name="sender">The clicked button, whose <see cref="FrameworkElement.Tag"/> holds its result.</param>
        /// <param name="e">The event data.</param>
        /// <remarks>
        /// The cancel button is not closed here: WPF already closes a dialog shown with <see cref="Window.ShowDialog"/>
        /// when its <see cref="Button.IsCancel"/> button is clicked (it sets <see cref="Window.DialogResult"/> to
        /// <c>false</c>), so closing it here as well is not needed.
        /// </remarks>
        private void OnButtonClick(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            Result = (MessageBoxResult)button.Tag;

            if (!button.IsCancel)
            {
                Close();
            }
        }
    }
}
