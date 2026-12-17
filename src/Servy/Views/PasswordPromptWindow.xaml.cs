using Servy.Helpers;
using Servy.Resources;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Windows;

namespace Servy.Views
{
    /// <summary>
    /// Modal prompt that asks for the password of the account a service logs on as, with a confirmation field.
    /// </summary>
    /// <remarks>
    /// OK is accepted only when <see cref="PasswordPromptValidator.Validate"/> reports no error; otherwise the
    /// message is shown inside the prompt and the prompt stays open. Cancel, Esc and the close button close it
    /// with a <c>false</c> dialog result.
    /// </remarks>
    [ExcludeFromCodeCoverage]
    public partial class PasswordPromptWindow : Window
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PasswordPromptWindow"/> class.
        /// </summary>
        /// <param name="userAccount">The account the service logs on as, shown in the prompt message.</param>
        public PasswordPromptWindow(string userAccount)
        {
            InitializeComponent();
            PromptText.Text = string.Format(CultureInfo.CurrentCulture, Strings.Msg_PasswordPrompt, userAccount);
        }

        /// <summary>
        /// Gets the password that was entered and confirmed, or <c>null</c> until OK has been accepted.
        /// </summary>
        public string EnteredPassword { get; private set; }

        /// <summary>
        /// Validates both fields; closes the prompt with a <c>true</c> dialog result when they are valid,
        /// otherwise shows the validation message, announces it to screen readers through
        /// <see cref="LiveRegionAnnouncer.Show(System.Windows.Controls.TextBlock, string)"/> and moves the focus back to the
        /// Password field.
        /// </summary>
        /// <param name="sender">The OK button.</param>
        /// <param name="e">The event data.</param>
        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            var error = PasswordPromptValidator.Validate(PasswordInput.Password, ConfirmPasswordInput.Password);
            if (error != null)
            {
                LiveRegionAnnouncer.Show(ValidationText, error);
                PasswordInput.Focus();
                return;
            }

            EnteredPassword = PasswordInput.Password;
            DialogResult = true;
        }
    }
}
