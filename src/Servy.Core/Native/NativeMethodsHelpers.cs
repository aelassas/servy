using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Resources;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Core.Native
{
    /// <summary>
    /// Native Helper methods.
    /// </summary>
    public static class NativeMethodsHelpers
    {
        #region Helper Methods

        /// <summary>
        /// Key of the <see cref="Exception.Data"/> entry in which Servy.Core stores the English text of a localized
        /// message it throws, usually through <see cref="WithEnglishLogMessage{TException}"/> (for example <see cref="ValidateCredentials"/>
        /// and the install path of <see cref="Services.ServiceManager"/>).
        /// The <see cref="Exception.Message"/> follows the display language of the application; a caller that
        /// writes the failure to the log, and <see cref="Logger"/> when it formats a logged exception, read this
        /// entry instead, so the log stays in English.
        /// </summary>
        public const string LogMessageDataKey = "Servy.LogMessage";

        /// <summary>
        /// Identifies well-known Windows groups or logon contexts that are NOT
        /// valid runnable service accounts, despite being passwordless.
        /// </summary>
        private static readonly HashSet<string> ForbiddenGroupIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Everyone", "Authenticated Users", "Anonymous Logon", "IUSR",
            "NT AUTHORITY\\Everyone", "NT AUTHORITY\\Authenticated Users", "NT AUTHORITY\\Anonymous Logon", "NT AUTHORITY\\IUSR",
            "Batch", "NT AUTHORITY\\Batch",
            "Interactive", "NT AUTHORITY\\Interactive",
            "Service", "NT AUTHORITY\\Service",
            "Network", "NT AUTHORITY\\Network",

            // BUILTIN\ groups: real, resolvable SIDs that can never run a service.
            // Without these, LogonUser reports them as a bad password (the Errors.ERROR_LOGON_FAILURE case in ValidateCredentials).
            "BUILTIN\\Administrators", "BUILTIN\\Users", "BUILTIN\\Guests",
            "BUILTIN\\Power Users", "BUILTIN\\Remote Desktop Users", "BUILTIN\\Backup Operators",
            "Administrators", "Users", "Guests"
        };

        /// <summary>
        /// Stores the English text of a Servy.Core resource message under <see cref="LogMessageDataKey"/> in
        /// the exception's <see cref="Exception.Data"/>, and returns the exception so that it can be thrown.
        /// </summary>
        /// <typeparam name="TException">The type of the exception.</typeparam>
        /// <param name="exception">The exception, whose message is the same resource in the display language.</param>
        /// <param name="resourceName">The name of the Servy.Core resource the message was built from.</param>
        /// <param name="args">The values formatted into the resource, if any.</param>
        /// <returns>The same <paramref name="exception"/>.</returns>
        internal static TException WithEnglishLogMessage<TException>(TException exception, string resourceName, params object[] args)
            where TException : Exception
        {
            exception.Data[LogMessageDataKey] = EnglishLogText(resourceName, args);
            return exception;
        }

        /// <summary>
        /// Formats the English text of a Servy.Core resource for the log, whatever the display language is.
        /// A caller that returns the same resource in the display language (for example an import or export
        /// refusal shown in a dialog) writes this text to the log, so the log stays in English.
        /// </summary>
        /// <param name="resourceName">The name of the Servy.Core resource.</param>
        /// <param name="args">The values formatted into the resource, if any.</param>
        /// <returns>The English message, or <paramref name="resourceName"/> when no such resource exists.</returns>
        internal static string EnglishLogText(string resourceName, params object[] args)
        {
            var english = Strings.ResourceManager.GetString(resourceName, CultureInfo.InvariantCulture) ?? resourceName;
            return args.Length == 0 ? english : string.Format(CultureInfo.InvariantCulture, english, args);
        }

        /// <summary>
        /// Validates Windows credentials by resolving the identity and attempting a network logon.
        /// Handles domain accounts, local accounts, gMSAs, and built-in service identities.
        /// </summary>
        /// <param name="username">The account name (e.g., DOMAIN\User, .\User, or NT AUTHORITY\NetworkService).</param>
        /// <param name="password">The account password. Must be null or empty for built-in accounts; optional for gMSAs.</param>
        /// <exception cref="ArgumentException">The username is empty or whitespace, names a group or logon context in ForbiddenGroupIdentities, has an invalid format, or a password was provided for a passwordless built-in account.</exception>
        /// <exception cref="SecurityException">Identity cannot be resolved or translation failed.</exception>
        /// <exception cref="UnauthorizedAccessException">Invalid credentials or policy restriction.</exception>
        /// <exception cref="Win32Exception">Unexpected system error during logon.</exception>
        public static void ValidateCredentials(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username))
                throw WithEnglishLogMessage(new ArgumentException(Strings.Msg_CredentialUsernameEmpty), nameof(Strings.Msg_CredentialUsernameEmpty));

            // Keep trimming for safety
            username = username.Trim();

            // 0. FORBIDDEN GROUP CHECK
            // Prevent groups or session contexts from passing as valid service runners.
            if (ForbiddenGroupIdentities.Contains(username))
            {
                throw WithEnglishLogMessage(new ArgumentException(string.Format(Strings.Msg_CredentialGroupIdentity, username)), nameof(Strings.Msg_CredentialGroupIdentity), username);
            }

            // The pattern safely allows for 'NT AUTHORITY\Account', 'DOMAIN\Account', or '.\Account'
            const string pattern = @"^[\w \.\-]+\\[\w \.@!\-]+\$?$";
            var isGmsa = ServiceAccounts.IsGmsa(username, password);

            // Check if the account is an OS-managed built-in service account
            var isBuiltIn = ServiceAccounts.IsBuiltInServiceAccount(username);

            // Logon Validation Guard for Built-in Accounts
            // These accounts (NetworkService, Virtual Accounts, etc.) are managed by the OS and are
            // returned early for two reasons: Translate() fails on dot-prefixed forms like
            // '.\NetworkService' that do not exist in the local SAM, and their specialised formats
            // would be false negatives against the username regex below.
            if (isBuiltIn)
            {
                if (!string.IsNullOrEmpty(password))
                {
                    throw WithEnglishLogMessage(new ArgumentException(string.Format(Strings.Msg_CredentialPasswordForBuiltInAccount, username)), nameof(Strings.Msg_CredentialPasswordForBuiltInAccount), username);
                }
                return;
            }

            if (!Regex.IsMatch(username, pattern, RegexOptions.IgnoreCase, AppConfig.InputRegexTimeout))
            {
                throw WithEnglishLogMessage(new ArgumentException(Strings.Msg_CredentialInvalidUsernameFormat), nameof(Strings.Msg_CredentialInvalidUsernameFormat));
            }

            var parts = username.Split('\\');

            // The regex above admits exactly one backslash, so parts.Length == 2 here.
            string domain = parts[0].Trim();
            string user = parts[1].Trim();

            if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(user.TrimEnd('$')))
            {
                throw WithEnglishLogMessage(new ArgumentException(Strings.Msg_CredentialInvalidUsernameFormat), nameof(Strings.Msg_CredentialInvalidUsernameFormat));
            }

            // 1. Identity Resolution
            try
            {
                string translationName = ServiceAccounts.ExpandLocalShorthand(username);
                var ntAccount = new NTAccount(translationName);
                _ = ntAccount.Translate(typeof(SecurityIdentifier));
            }
            catch (IdentityNotMappedException)
            {
                throw WithEnglishLogMessage(new SecurityException(string.Format(Strings.Msg_CredentialAccountNotResolved, username)), nameof(Strings.Msg_CredentialAccountNotResolved), username);
            }
            catch (Exception ex)
            {
                throw WithEnglishLogMessage(new SecurityException(string.Format(Strings.Msg_CredentialAccountResolveError, username, ex.Message), ex), nameof(Strings.Msg_CredentialAccountResolveError), username, ex.Message);
            }

            // gMSAs are managed by Active Directory and bypass standard local LogonUser validation.
            if (isGmsa)
            {
                return;
            }

            // 2. Password Validation for standard accounts
            var token = IntPtr.Zero;
            try
            {
                var success = LogonUser(
                    user,
                    domain,
                    password,
                    LOGON32_LOGON_NETWORK,
                    LOGON32_PROVIDER_DEFAULT,
                    out token
                );

                if (!success)
                {
                    var error = Marshal.GetLastWin32Error();

                    switch (error)
                    {
                        case Errors.ERROR_LOGON_FAILURE:
                            throw WithEnglishLogMessage(new UnauthorizedAccessException(Strings.Msg_CredentialInvalidUsernameOrPassword), nameof(Strings.Msg_CredentialInvalidUsernameOrPassword));
                        case Errors.ERROR_ACCOUNT_RESTRICTION:
                            throw WithEnglishLogMessage(new UnauthorizedAccessException(Strings.Msg_CredentialAccountRestriction), nameof(Strings.Msg_CredentialAccountRestriction));
                        case Errors.ERROR_LOGON_TYPE_NOT_GRANTED:
                            // Network logon denied by policy - retry with SERVICE logon type,
                            // which is the logon type the SCM will actually use.
                            if (LogonUser(user, domain, password, LOGON32_LOGON_SERVICE, LOGON32_PROVIDER_DEFAULT, out token))
                            {
                                return; // valid
                            }
                            error = Marshal.GetLastWin32Error();
                            if (error == Errors.ERROR_LOGON_FAILURE) throw WithEnglishLogMessage(new UnauthorizedAccessException(Strings.Msg_CredentialInvalidUsernameOrPassword), nameof(Strings.Msg_CredentialInvalidUsernameOrPassword));
                            throw WithEnglishLogMessage(new Win32Exception(error, Strings.Msg_CredentialServiceLogonFailed), nameof(Strings.Msg_CredentialServiceLogonFailed));
                        default:
                            throw WithEnglishLogMessage(new Win32Exception(error, string.Format(Strings.Msg_CredentialLogonFailedErrorCode, error)), nameof(Strings.Msg_CredentialLogonFailedErrorCode), error);
                    }
                }
            }
            finally
            {
                if (token != IntPtr.Zero)
                {
                    CloseHandle(token);
                }
            }
        }

        /// <summary>
        /// Atomically replaces a destination file with a source file, ensuring that the source's
        /// security descriptor (ACLs) and metadata are preserved at the destination.
        /// </summary>
        /// <param name="source">The path to the source file.</param>
        /// <param name="destination">The path to the destination file to replace.</param>
        /// <remarks>
        /// <para>
        /// <b>Volume Constraint:</b> This operation is only atomic when both <paramref name="source"/>
        /// and <paramref name="destination"/> reside on the SAME volume.
        /// </para>
        /// <para>
        /// If the paths reside on different volumes, this method will throw an <see cref="IOException"/>
        /// instead of falling back to a non-atomic copy+delete operation. This prevents partial-state
        /// windows during critical operations like key rotation or service configuration updates.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="source"/> or <paramref name="destination"/> is null, empty, or whitespace.</exception>
        /// <exception cref="IOException">Thrown when source and destination are on different volumes.</exception>
        /// <exception cref="Win32Exception">Thrown when the native MoveFileEx call fails for other reasons.</exception>
        public static void AtomicSecureMove(string source, string destination)
        {
            if (string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("Source path cannot be empty or whitespace.", nameof(source));
            if (string.IsNullOrWhiteSpace(destination))
                throw new ArgumentException("Destination path cannot be empty or whitespace.", nameof(destination));

            if (!MoveFileEx(source, destination, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            {
                var error = Marshal.GetLastWin32Error();

                if (error == Errors.ERROR_NOT_SAME_DEVICE)
                {
                    // Provide a high-visibility diagnostic message for deployment troubleshooting.
                    throw new IOException(
                        $"AtomicSecureMove failed: Source and destination must be on the same volume to ensure atomicity. " +
                        $"Source: '{Path.GetPathRoot(source)}', Destination: '{Path.GetPathRoot(destination)}'.");
                }

                throw new Win32Exception(error, $"Failed to atomically replace secure file. Win32 Error: {error}");
            }
        }

        /// <summary>
        /// Probes a file to capture its unique identity using OS handles and cryptographic content digests.
        /// </summary>
        /// <param name="fs">The open file stream.</param>
        /// <returns>A populated identity structure. Check <see cref="FileIdentity.IsValidHandleInfo"/> for success state.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fs"/> is <see langword="null"/>.</exception>
        public static FileIdentity GetFileIdentity(FileStream fs)
        {
            if (fs == null) throw new ArgumentNullException(nameof(fs));

            var identity = new FileIdentity { PrefixDigest = null };

            // 1. Kernel32 Handle Probe
            try
            {
                if (GetFileInformationByHandle(fs.SafeFileHandle, out var info))
                {
                    identity.VolumeSerialNumber = info.VolumeSerialNumber;
                    identity.FileIndex = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                    identity.IsValidHandleInfo = true;
                }
            }
            catch (Exception ex)
            {
                // Surfaces P/Invoke failures or AccessViolation/ObjectDisposed exceptions
                Logger.Debug($"GetFileIdentity: Kernel32 handle probe failed for '{fs.Name}'. Exception: {ex.GetType().Name} - {ex.Message}");
            }

            // 2. Prefix-Digest Content Probe
            // Note: We use a separate block to ensure that a handle-info failure
            // does not prevent a best-effort content check.
            try
            {
                if (fs.CanSeek)
                {
                    long origPos = fs.Position;
                    try
                    {
                        fs.Seek(0, SeekOrigin.Begin);

                        // AppConfig.FileIdentityPrefixBytes (4096) clears common application log headers
                        // and prologues, so two rotated logs sharing a prologue still hash differently.
                        byte[] buffer = new byte[AppConfig.FileIdentityPrefixBytes];

                        int read = 0;
                        int n;

                        // ROBUSTNESS RETRY LOOP: Continuously drain the stream into the buffer until the requested
                        // size limit is fully met or a definitive End-of-File (0 bytes returned) is reached.
                        // This guarantees deterministic digest results across network-bound SMB or FAT32 streams.
                        while (read < buffer.Length && (n = fs.Read(buffer, read, buffer.Length - read)) > 0)
                        {
                            read += n;
                        }

                        if (read > 0)
                        {
                            using (var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                            {
                                sha256.AppendData(buffer, 0, read);

                                // Mix in the total size so two files with identical prefixes but different
                                // lengths do not produce the same digest (#2130).
                                sha256.AppendData(BitConverter.GetBytes(fs.Length));

                                byte[] hashBytes = sha256.GetHashAndReset();

                                // Lowercase hex string rather than a byte[] so FileIdentity.IsDifferentFrom
                                // can compare digests with != instead of comparing arrays by reference.
                                identity.PrefixDigest = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
                            }
                        }
                        else
                        {
                            // Empty file: an empty digest still counts as a successful probe, so two empty files compare equal rather than falling through to the "undeterminable" default.
                            identity.PrefixDigest = string.Empty;
                        }
                    }
                    finally
                    {
                        // Best-effort restore even if Read/Seek threw, so the caller's stream position is preserved.
                        try { fs.Seek(origPos, SeekOrigin.Begin); } catch { /* stream may be dead */ }
                    }
                }
            }
            catch (Exception ex)
            {
                // Surfaces Seek/Read failures (e.g. file truncated or locked by another process)
                Logger.Debug($"GetFileIdentity: Prefix-digest probe failed for '{fs.Name}'. Exception: {ex.GetType().Name} - {ex.Message}");
            }

            return identity;
        }

        #endregion
    }
}
