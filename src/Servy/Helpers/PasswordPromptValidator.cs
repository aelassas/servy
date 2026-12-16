using Servy.Resources;
using System;

namespace Servy.Helpers
{
    /// <summary>
    /// Checks the two fields of the Log On password prompt before it is accepted.
    /// </summary>
    public static class PasswordPromptValidator
    {
        /// <summary>
        /// Validates the password and its confirmation entered in the Log On password prompt.
        /// </summary>
        /// <param name="password">The text of the Password field.</param>
        /// <param name="confirmPassword">The text of the Confirm Password field.</param>
        /// <returns>
        /// <c>null</c> when both fields are filled and equal; otherwise the localized message to show in the prompt:
        /// <see cref="Strings.Msg_PasswordPromptEmpty"/> when a field is empty, or
        /// <see cref="Core.Resources.Strings.Msg_PasswordsDontMatch"/> when the fields differ.
        /// </returns>
        public static string Validate(string password, string confirmPassword)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(confirmPassword))
            {
                return Strings.Msg_PasswordPromptEmpty;
            }

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            {
                return Core.Resources.Strings.Msg_PasswordsDontMatch;
            }

            return null;
        }
    }
}
