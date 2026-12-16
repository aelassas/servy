using Servy.Core.Config;
using Servy.Core.Security;
using System;
using System.Security.Principal;

namespace Servy.Services
{
    /// <summary>
    /// Compares a service log on account with the Windows user running Servy
    /// (<see cref="WindowsIdentity.GetCurrent()"/>).
    /// </summary>
    /// <remarks>
    /// The account name follows the same rule as the install path: a leading <c>.\</c> becomes <c>MACHINE\</c>
    /// through <see cref="ServiceAccounts.ExpandLocalShorthand(string, string)"/>, and every other form, a bare
    /// <c>User</c> included, is left for LSA to resolve. The name is translated to a security identifier through
    /// <see cref="AccountSidResolver.Resolve(string)"/> and compared with the current user's SID; when either SID is
    /// unavailable, the name is compared with the current user's <c>DOMAIN\User</c> name, ignoring case. The Windows
    /// lookups are protected virtual members so tests can supply accounts that do not exist on the test machine.
    /// </remarks>
    public class CurrentUserService : ICurrentUserService
    {
        /// <inheritdoc />
        public bool IsCurrentUser(string userAccount)
        {
            if (string.IsNullOrWhiteSpace(userAccount))
            {
                return false;
            }

            var machineName = MachineName;
            var account = ServiceAccounts.ExpandLocalShorthand(userAccount.Trim(), machineName);

            var accountSid = TranslateToSid(account);
            var currentUserSid = GetCurrentUserSid();
            if (accountSid != null && currentUserSid != null)
            {
                return string.Equals(accountSid, currentUserSid, StringComparison.OrdinalIgnoreCase);
            }

            var currentUserName = GetCurrentUserName();
            if (string.IsNullOrWhiteSpace(currentUserName))
            {
                return false;
            }

            return string.Equals(account, ServiceAccounts.ExpandLocalShorthand(currentUserName.Trim(), machineName), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the name of the local machine, used to expand <c>.\User</c>.
        /// </summary>
        protected virtual string MachineName => Environment.MachineName;

        /// <summary>
        /// Gets the <c>DOMAIN\User</c> name of the Windows user running Servy.
        /// </summary>
        /// <returns>The current user's name, or <c>null</c> when it cannot be read.</returns>
        protected virtual string GetCurrentUserName()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return identity.Name;
            }
        }

        /// <summary>
        /// Gets the security identifier of the Windows user running Servy.
        /// </summary>
        /// <returns>The current user's SID in its string form, or <c>null</c> when it cannot be read.</returns>
        protected virtual string GetCurrentUserSid()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return identity.User?.Value;
            }
        }

        /// <summary>
        /// Translates an account name to its security identifier through
        /// <see cref="AccountSidResolver.Resolve(string)"/>, the resolver the install path uses.
        /// </summary>
        /// <param name="accountName">The account name, with a leading <c>.\</c> already expanded.</param>
        /// <returns>The account's SID in its string form, or <c>null</c> when the name cannot be translated.</returns>
        protected virtual string TranslateToSid(string accountName) => AccountSidResolver.Resolve(accountName)?.Value;
    }
}
