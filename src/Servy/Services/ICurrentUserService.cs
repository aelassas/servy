namespace Servy.Services
{
    /// <summary>
    /// Tells whether a service log on account is the Windows user running Servy.
    /// </summary>
    /// <remarks>
    /// <see cref="ViewModels.MainViewModel"/> calls it when Install is clicked for a service that was loaded for editing
    /// or just installed and whose Service Name, User Account and Password were left untouched since: when the account is
    /// the logged-in user, the stored password is kept and neither the Log On Password prompt nor the "Passwords do not
    /// match." check stops the install.
    /// </remarks>
    public interface ICurrentUserService
    {
        /// <summary>
        /// Determines whether <paramref name="userAccount"/> resolves to the Windows user running Servy.
        /// </summary>
        /// <param name="userAccount">
        /// The account the service logs on as, in any of the forms the Log On tab accepts
        /// (<c>.\User</c>, <c>MACHINE\User</c>, <c>DOMAIN\User</c> or <c>User</c>).
        /// </param>
        /// <returns><c>true</c> if the account is the current Windows user; otherwise, <c>false</c>.</returns>
        bool IsCurrentUser(string? userAccount);
    }
}
