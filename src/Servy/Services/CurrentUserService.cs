using System;
using System.Security.Principal;

namespace Servy.Services
{
    /// <summary>
    /// Compares a service log on account with the Windows user running Servy
    /// (<see cref="WindowsIdentity.GetCurrent()"/>).
    /// </summary>
    /// <remarks>
    /// The account name is first normalized: a leading <c>.\</c> becomes <c>MACHINE\</c> and a bare <c>User</c>
    /// becomes <c>MACHINE\User</c>. The normalized name is translated to a security identifier and compared with the
    /// current user's SID; when either SID is unavailable, the normalized name is compared with the current user's
    /// <c>DOMAIN\User</c> name, ignoring case. The Windows lookups are protected virtual members so tests can supply
    /// accounts that do not exist on the test machine.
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
            var account = Normalize(userAccount.Trim(), machineName);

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

            return string.Equals(account, Normalize(currentUserName.Trim(), machineName), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the name of the local machine, used to expand <c>.\User</c> and <c>User</c>.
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
        /// <see cref="NTAccount.Translate(Type)"/>.
        /// </summary>
        /// <param name="accountName">The normalized account name.</param>
        /// <returns>The account's SID in its string form, or <c>null</c> when the name cannot be translated.</returns>
        protected virtual string TranslateToSid(string accountName)
        {
            try
            {
                return ((SecurityIdentifier)new NTAccount(accountName).Translate(typeof(SecurityIdentifier))).Value;
            }
            catch (SystemException)
            {
                // IdentityNotMappedException (the name does not map) and any other lookup failure
                // (for example an unreachable domain controller) both mean "not translated".
                return null;
            }
        }

        /// <summary>
        /// Expands the local-machine forms of an account name: <c>.\User</c> and <c>User</c> become
        /// <c>MACHINE\User</c>; <c>DOMAIN\User</c> and <c>user@domain</c> are returned unchanged.
        /// </summary>
        /// <param name="account">The trimmed account name.</param>
        /// <param name="machineName">The local machine name.</param>
        /// <returns>The normalized account name.</returns>
        private static string Normalize(string account, string machineName)
        {
            if (account.StartsWith(@".\", StringComparison.Ordinal))
            {
                return machineName + account.Substring(1);
            }

            if (account.IndexOf('\\') < 0 && account.IndexOf('@') < 0)
            {
                return machineName + @"\" + account;
            }

            return account;
        }
    }
}
