using System.Collections.Generic;

namespace Servy.Core.Security
{
    /// <summary>
    /// The overall outcome of hardening Servy's files for one account, or of revoking that account's access to them.
    /// </summary>
    public enum ExePermissionsHardeningStatus
    {
        /// <summary>Every writable folder was granted, the vault root access was revoked and every file was hardened.</summary>
        Hardened,

        /// <summary>Every file that exists was hardened; some required files are not present yet.</summary>
        Incomplete,

        /// <summary>The vault is a link or its access could not be revoked, or a writable folder or at least one present file could not be hardened, or in Debug builds the build output folder or a binary in it could not be listed or granted (#8374, #8378); for a revocation, the vault is a link or the account's entries could not be removed from at least one item; for a vault purge, at least one item below the vault root could not be listed or rewritten, or the purge threw.</summary>
        Failed,

        /// <summary>
        /// Nothing was changed: the account is Local System, the Administrators group or a member of it,
        /// all of which keep Full Control and are outside the boundary the hardening establishes. For a vault
        /// purge, the vault directory is a link.
        /// </summary>
        Skipped,

        /// <summary>Nothing was changed: the process is not elevated, so it cannot rewrite the ACLs.</summary>
        NotElevated,

        /// <summary>Nothing was changed: the vault directory does not exist.</summary>
        VaultNotFound,

        /// <summary>Nothing was changed: the account cannot be resolved, or is a broad group such as Everyone; for a vault purge, one of the service accounts cannot be resolved.</summary>
        InvalidAccount,

        /// <summary>Every explicit entry the account held in the vault was removed (revocation only); for a vault purge, every non-administrative entry below the vault root was removed.</summary>
        Revoked,

        /// <summary>
        /// Another service still runs under the account, so its access to the vault was kept (revocation only). The one change
        /// it can carry: the account's entries were removed from the removed service's log folder when no remaining service
        /// under the account writes there, and those items are listed in <see cref="ExePermissionsHardeningResult.Revoked"/>.
        /// </summary>
        InUse,
    }

    /// <summary>
    /// The outcome of hardening Servy's files for one account, or of revoking that account's access to them,
    /// with the items in each state.
    /// </summary>
    public sealed class ExePermissionsHardeningResult
    {
        private readonly List<string> _hardened = new List<string>();
        private readonly List<string> _missing = new List<string>();
        private readonly List<string> _failed = new List<string>();
        private readonly List<string> _skipped = new List<string>();
        private readonly List<string> _grantedFolders = new List<string>();
        private readonly List<string> _revoked = new List<string>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ExePermissionsHardeningResult"/> class.
        /// </summary>
        /// <param name="account">The account the hardening or revocation was run for, or the vault directory for a vault purge.</param>
        public ExePermissionsHardeningResult(string account)
        {
            Account = account;
        }

        /// <summary>Gets the account the hardening or revocation was run for, or the vault directory for a vault purge.</summary>
        public string Account { get; }

        /// <summary>Gets the overall outcome.</summary>
        public ExePermissionsHardeningStatus Status { get; private set; }

        /// <summary>Gets a human-readable reason for a status that changed nothing, or <see langword="null"/>.</summary>
        public string Reason { get; private set; }

        /// <summary>
        /// Gets the writable folders (relative to the vault) the account was granted access to, and in Debug builds the
        /// build output folder, by its full path, that it was granted Read &amp; Execute on (#8374).
        /// </summary>
        public IReadOnlyList<string> GrantedFolders => _grantedFolders;

        /// <summary>Gets the files (relative to the vault) that were hardened.</summary>
        public IReadOnlyList<string> Hardened => _hardened;

        /// <summary>Gets the required files (relative to the vault) that are not present.</summary>
        public IReadOnlyList<string> Missing => _missing;

        /// <summary>
        /// Gets the files and folders (relative to the vault), or the vault itself, that could not be hardened, or from which a
        /// revocation or a vault purge could not remove the entries. In Debug builds it also holds, by their full paths, the
        /// build output folder and the binaries in it whose grant or revocation failed (#8374, #8378).
        /// </summary>
        public IReadOnlyList<string> Failed => _failed;

        /// <summary>Gets the optional files (relative to the vault) that are not present and were skipped.</summary>
        public IReadOnlyList<string> Skipped => _skipped;

        /// <summary>
        /// Gets the files and folders, relative to the vault (the vault itself by its full path), from which a
        /// revocation removed the account's explicit entries, or on which a vault purge removed the non-administrative
        /// entries or replaced the owner. In Debug builds it also holds, by their full paths, the build output folder and the
        /// binaries in it whose grant a revocation removed (#8374, #8378).
        /// </summary>
        public IReadOnlyList<string> Revoked => _revoked;

        internal void AddHardened(string name) => _hardened.Add(name);

        internal void AddMissing(string name) => _missing.Add(name);

        internal void AddFailed(string name) => _failed.Add(name);

        internal void AddSkipped(string name) => _skipped.Add(name);

        internal void AddGrantedFolder(string name) => _grantedFolders.Add(name);

        /// <summary>Records an item a revocation removed the account's entries from, or that a vault purge rewrote.</summary>
        /// <param name="name">The item, relative to the vault, or the vault itself, or in Debug builds an item of the build
        /// output folder, by its full path.</param>
        internal void AddRevoked(string name) => _revoked.Add(name);

        /// <summary>
        /// Sets the final status and returns this instance.
        /// </summary>
        /// <param name="status">The overall outcome.</param>
        /// <param name="reason">Why nothing was changed, for the statuses that change nothing.</param>
        /// <returns>This instance.</returns>
        internal ExePermissionsHardeningResult Complete(ExePermissionsHardeningStatus status, string reason = null)
        {
            Status = status;
            Reason = reason;
            return this;
        }
    }
}
