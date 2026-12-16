using System.Threading.Tasks;

namespace Servy.Services
{
    /// <summary>
    /// Asks the user for the password of the account a service logs on as.
    /// </summary>
    /// <remarks>
    /// <see cref="ViewModels.MainViewModel"/> calls it when Install is clicked with a password-bearing user
    /// account, a filled Password field and an empty Confirm Password field (the state the form is in after a
    /// service was loaded for editing), so the user can enter the password without going back to the Log On tab.
    /// </remarks>
    public interface IPasswordPromptService
    {
        /// <summary>
        /// Shows a modal prompt for the password of <paramref name="userAccount"/> and waits until it is closed.
        /// </summary>
        /// <param name="userAccount">The account the service logs on as, shown in the prompt message.</param>
        /// <returns>
        /// The password the user entered and confirmed, or <c>null</c> when the prompt was canceled or closed.
        /// </returns>
        Task<string> PromptForPasswordAsync(string userAccount);
    }
}
