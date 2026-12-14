using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Core.Security
{
    /// <summary>
    /// Hardens Servy's vault for a service account with the least privilege the service needs: Read &amp; Execute on
    /// Servy's binaries, those of the .NET Framework 4.8 build that shares the vault included, Read on its settings
    /// files, and Read, Write, Delete on the files in
    /// <c>logs\services\&lt;ServiceName&gt;\</c> of each of its own services, the only folders it writes. The account
    /// gets nothing on the vault root, <c>%ProgramData%\Servy</c>, itself, and nothing at all on <c>db\</c>,
    /// <c>security\</c>, <c>logs\</c> and the legacy <c>recovery\</c> or anything in them, the log folders of other
    /// services included.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the C# port of the former <c>Set-ServyExePermissions.ps1</c>, so Servy applies the hardening itself
    /// wherever its executables run. It is run when a service is installed under an account other than Local System
    /// (<see cref="Services.ServiceManager"/>), and again for every such account on each start of the desktop app, the
    /// Manager or the CLI, through <see cref="SecureVaultAsync"/>: it first purges every explicit entry for a
    /// principal other than Administrators and Local System from every file and folder in the vault and hands the items
    /// another principal owns to <c>BUILTIN\Administrators</c>, so nothing a standard user added to a vault it created
    /// before Servy did survives (#7526), then grants each account its access again. A newly extracted file, which
    /// carries no grant for the service accounts, is granted the same way.
    /// </para>
    /// <para>
    /// Each hardened file stops inheriting from the vault, is owned by Builtin Administrators, and keeps Full Control
    /// for SYSTEM and Administrators (well-known SIDs, so the result is language-agnostic). Explicit grants for
    /// Users, Authenticated Users and Everyone are purged; explicit entries for other principals are kept, so
    /// hardening one account never removes another's access. A file that is a reparse point or has more than one hard
    /// link is not touched and is reported as failed.
    /// </para>
    /// <para>
    /// The grants are taken back when a service goes away: after an uninstall, and after an install moves a service to
    /// another account, <see cref="Services.ServiceManager"/> calls <see cref="RevokeIfUnusedAsync"/>, which always
    /// removes the account's entries from that service's log folder, and removes its explicit entries from the vault
    /// root, <c>db\</c>, <c>security\</c>, <c>recovery\</c>, the whole <c>logs\</c> tree and every hardened file as well unless a
    /// remaining service still runs under it (#7161).
    /// </para>
    /// <para>
    /// The wrapper never opens <c>Servy.db</c> or the encryption key: it reads its own configuration and writes its own
    /// runtime state and restart attempts counter through the Servy host service, over a named pipe the host serves
    /// only to the process of the service a request is about (#7224, #7248). So the account gets no entry on
    /// <c>db\</c> and <c>security\</c> or on any file in them, and every entry a previous version gave it there (Read and
    /// Write on <c>Servy.db</c>, the folder grant that covered the <c>-wal</c>/<c>-shm</c> files, Read on the key) is
    /// removed when it is hardened again. The same goes for <c>logs\</c>, which holds the logs of the administrative
    /// tools and the host, and for every file and folder under it other than the account's own service log folders:
    /// the whole tree is walked, so a grant a previous version gave on <c>logs\services\</c> itself or on any other
    /// folder or file under <c>logs\</c> (such as the shared <c>Servy.Service.log</c>) is removed as well. The legacy
    /// <c>recovery\</c> folder, where earlier versions let the account write its restart attempts counters, is walked
    /// the same way until the database migration has deleted it, so its grants go and the counter files the account
    /// created there are handed to <c>BUILTIN\Administrators</c> (#7532).
    /// </para>
    /// <para>
    /// Each service writes in its own folder only, <c>logs\services\&lt;ServiceName&gt;\</c>
    /// (<see cref="ServiceLogPaths"/>), where its wrapper and its restarter log and rotate their files. The account
    /// gets List Folder and Create Files on the folder of each service it runs (creating the log, and the new file of a
    /// rotation, needs Create Files) and Read, Write and Delete on the files in it
    /// (<see cref="GetWritableFolderFileRights"/>). It never gets Delete on a folder: it can neither rename nor delete a
    /// folder, and outside its own service log folders it can write or delete nothing, so the logs of a service running
    /// under one account are out of reach of every other service account. An account that a previous version granted
    /// Modify on the vault root loses that grant when it is hardened again.
    /// </para>
    /// <para>
    /// The process must be elevated, as every Servy process that installs a service already is.
    /// </para>
    /// </remarks>
    public class ServyExePermissionsHardener : IServyExePermissionsHardener
    {
        /// <summary>The file name of the service's settings file in the vault.</summary>
        internal const string ServiceSettingsFileName = AppConfig.ServyServiceSettingsFileName;

        /// <summary>The file name of the restarter's settings file in the vault.</summary>
        internal const string RestarterSettingsFileName = AppConfig.ServyRestarterSettingsFileName;

        /// <summary>The file name of the host's settings file in the vault.</summary>
        internal const string HostSettingsFileName = AppConfig.ServyHostSettingsFileName;

        /// <summary>
        /// The wrappers and the restarter of the .NET Framework 4.8 build, which share the vault with this build: the
        /// services that build installed still run them after a switch to this build (#7941), under accounts this build
        /// hardens (#7945, #7946).
        /// </summary>
        internal static readonly string[] OtherBuildExecutableNames =
        {
            AppConfig.OtherBuildServiceUIExe, AppConfig.OtherBuildServiceCLIExe, AppConfig.OtherBuildRestarterExe
        };

        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier LocalSystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        /// <summary>
        /// Initializes a new instance of the <see cref="ServyExePermissionsHardener"/> class for the vault at
        /// <see cref="AppConfig.ProgramDataPath"/>.
        /// </summary>
        public ServyExePermissionsHardener() : this(AppConfig.ProgramDataPath)
        {
#if DEBUG
            // Debug builds register their services against the wrappers and the restarter in the build output folder
            DebugBinaryDirectory = AppDomain.CurrentDomain.BaseDirectory;
#endif
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ServyExePermissionsHardener"/> class for the vault at
        /// <paramref name="vaultDirectory"/>.
        /// </summary>
        /// <param name="vaultDirectory">The vault directory to harden; tests point it at a temporary directory.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="vaultDirectory"/> is null or blank.</exception>
        public ServyExePermissionsHardener(string vaultDirectory)
        {
            if (string.IsNullOrWhiteSpace(vaultDirectory))
                throw new ArgumentException("The vault directory is required.", nameof(vaultDirectory));

            VaultDirectory = vaultDirectory;
        }

        /// <summary>
        /// Gets the vault directory this instance hardens.
        /// </summary>
        public string VaultDirectory { get; }

#if DEBUG
        /// <summary>
        /// Gets or sets the folder a Debug build runs its wrappers and its restarter from instead of the vault: the build
        /// output folder, where Debug builds extract them and register their services against them (#8374). The hardening
        /// grants the account Read &amp; Execute on it and directly on the wrappers, the restarter and the files they load
        /// in it (#8378), and the revocation takes those grants back; <see langword="null"/>, a missing folder or the vault
        /// itself grants nothing outside the vault. Only Debug builds have it.
        /// </summary>
        /// <remarks>
        /// The parameterless constructor sets it to the application's base directory; the constructor that takes a vault
        /// directory leaves it <see langword="null"/>.
        /// </remarks>
        internal string? DebugBinaryDirectory { get; set; }
#endif

        /// <summary>
        /// Determines whether an account needs the hardening: any account other than Local System.
        /// </summary>
        /// <param name="account">The account a service runs under.</param>
        /// <returns><see langword="true"/> for a non-blank account that is not an alias of Local System.</returns>
        public static bool IsHardeningCandidate(string? account)
            => !string.IsNullOrWhiteSpace(account) && !ServiceAccounts.LocalSystemAliases.Contains(account!.Trim());

        /// <inheritdoc />
        public virtual async Task<bool> HardenAsync(string targetAccount, IReadOnlyCollection<string> serviceNames, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(targetAccount))
            {
                Logger.Warn("Executable permission hardening skipped: no target account was given.");
                return false;
            }

            var account = targetAccount.Trim();
            if (!IsHardeningCandidate(account))
            {
                Logger.Debug($"Executable permission hardening skipped for '{account}': Local System keeps Full Control.");
                return true;
            }

            ExePermissionsHardeningResult result;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                result = await Task.Run(() => Harden(account, serviceNames ?? Array.Empty<string>(), cancellationToken), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Logger.Warn($"Executable permission hardening for '{account}' was cancelled before it completed.");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"Executable permission hardening for '{account}' failed.", ex);
                return false;
            }

            return ReportResult(result);
        }

        /// <inheritdoc />
        public virtual async Task<bool> HardenServiceAsync(string serviceName, string targetAccount, IServiceRepository serviceRepository, CancellationToken cancellationToken)
        {
            if (serviceRepository == null)
                throw new ArgumentNullException(nameof(serviceRepository));

            if (string.IsNullOrWhiteSpace(targetAccount))
            {
                Logger.Warn("Executable permission hardening skipped: no target account was given.");
                return false;
            }

            var account = targetAccount.Trim();
            if (!IsHardeningCandidate(account))
            {
                Logger.Debug($"Executable permission hardening skipped for '{account}': Local System keeps Full Control.");
                return true;
            }

            List<string> serviceNames;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Hardening rewrites every log folder grant of the account, so it must know all of its services
                var services = await serviceRepository.GetAllAsync(decrypt: false, cancellationToken);
                serviceNames = await Task.Run(() => GetServiceNamesOf(account, services, serviceName), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Logger.Warn($"Executable permission hardening for '{account}' was cancelled before it completed.");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to read the services of '{account}' to apply the executable permission hardening.", ex);
                return false;
            }

            return await HardenAsync(account, serviceNames, cancellationToken);
        }

        /// <inheritdoc />
        public virtual async Task SecureVaultAsync(IServiceRepository serviceRepository, CancellationToken cancellationToken)
        {
            if (serviceRepository == null)
                throw new ArgumentNullException(nameof(serviceRepository));

            List<ServiceAccountGroup> groups;
            try
            {
                if (!IsProcessElevated())
                {
                    Logger.Debug("Securing Servy's vault skipped: the process is not elevated.");
                    return;
                }

                // The accounts are read before anything is purged: an entry purged without them could not be granted back
                var services = await serviceRepository.GetAllAsync(decrypt: false, cancellationToken);
                groups = await Task.Run(() => GetServiceAccountGroups(services), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                Logger.Warn("Securing Servy's vault was cancelled before anything was changed.");
                return;
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to read the service accounts; Servy's vault was not purged and their grants were left as they are.", ex);
                return;
            }

            // Once the purge has started, the grants are always written back, so neither step is cancelled
            try
            {
                ReportPurgeResult(await Task.Run(() => PurgeVault(groups)));
            }
            catch (Exception ex)
            {
                // The only report of this failure, with its cause: PurgeVault returned no result, so there is no
                // per-item outcome for ReportPurgeResult to list
                Logger.Error("Purging the non-administrative entries of Servy's vault failed.", ex);
            }

            foreach (var group in groups)
            {
                await HardenAsync(group.Account, group.ServiceNames, CancellationToken.None);
            }
        }

        /// <summary>
        /// Removes every explicit entry for a principal other than <c>Administrators</c> and <c>Local System</c> from every
        /// file and folder below the vault root, and hands each of them that another principal owns to
        /// <c>BUILTIN\Administrators</c> (#7526). The vault root itself is secured by
        /// <see cref="SecurityHelper.CreateSecureDirectory"/>.
        /// </summary>
        /// <param name="groups">The service accounts whose grants are written back afterwards. When one of them cannot be
        /// resolved, nothing is purged, because its grants could not be written back.</param>
        /// <returns>The outcome, with the items whose entries or owner were changed and those that could not be
        /// rewritten.</returns>
        internal ExePermissionsHardeningResult PurgeVault(IReadOnlyCollection<ServiceAccountGroup> groups)
        {
            var result = new ExePermissionsHardeningResult(VaultDirectory);

            if (!Directory.Exists(VaultDirectory))
                return result.Complete(ExePermissionsHardeningStatus.VaultNotFound, $"'{VaultDirectory}' does not exist");

            // Everything under a linked vault would be written somewhere else
            if ((new DirectoryInfo(VaultDirectory).Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                return result.Complete(ExePermissionsHardeningStatus.Skipped, "the vault directory is a reparse point (symlink/junction)");

            foreach (var group in groups ?? (IReadOnlyCollection<ServiceAccountGroup>)Array.Empty<ServiceAccountGroup>())
            {
                if (ResolveAccount(group.Account) == null)
                    return result.Complete(ExePermissionsHardeningStatus.InvalidAccount, $"the account '{group.Account}' could not be resolved, so its grants could not be written back");
            }

            PurgeTree(string.Empty, result);

            return result.Complete(result.Failed.Count > 0 ? ExePermissionsHardeningStatus.Failed : ExePermissionsHardeningStatus.Revoked);
        }

        /// <summary>
        /// Purges the non-administrative entries of every file and folder in a folder and, recursively, in its
        /// subfolders. A linked folder is refused and never walked.
        /// </summary>
        /// <param name="relativeFolder">The folder, relative to <see cref="VaultDirectory"/>; empty for the vault itself.</param>
        /// <param name="result">Receives each item that was changed, or that failed.</param>
        private void PurgeTree(string relativeFolder, ExePermissionsHardeningResult result)
        {
            var path = relativeFolder.Length == 0 ? VaultDirectory : Path.Combine(VaultDirectory, relativeFolder);

            string[] files;
            string[] folders;
            try
            {
                files = Directory.GetFiles(path);
                folders = Directory.GetDirectories(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error($"Failed to list '{(relativeFolder.Length == 0 ? VaultDirectory : relativeFolder)}' to purge the non-administrative entries of its content.", ex);
                result.AddFailed(relativeFolder.Length == 0 ? VaultDirectory : relativeFolder);
                return;
            }

            foreach (var file in files)
            {
                PurgeEntries(Path.Combine(relativeFolder, Path.GetFileName(file)), result);
            }

            foreach (var folder in folders)
            {
                var child = Path.Combine(relativeFolder, Path.GetFileName(folder));
                if (PurgeEntries(child, result))
                    PurgeTree(child, result);
            }
        }

        /// <summary>
        /// Removes every explicit entry for a principal other than <c>Administrators</c> and <c>Local System</c> from one
        /// vault item, and hands the item to <c>BUILTIN\Administrators</c> when another principal owns it, because an
        /// owner keeps an implicit right to rewrite the DACL and could grant itself access again. A link is refused,
        /// because the ACL write would land outside the vault.
        /// </summary>
        /// <param name="relativePath">The item, relative to <see cref="VaultDirectory"/>.</param>
        /// <param name="result">Receives the item as revoked when it was changed, or as failed.</param>
        /// <returns><see langword="true"/> when the item may be walked: it is not a link, its ACL could be read and,
        /// when it had to change, written back. A folder whose ACL could not be rewritten is reported as failed and not walked.</returns>
        private bool PurgeEntries(string relativePath, ExePermissionsHardeningResult result)
        {
            var path = Path.Combine(VaultDirectory, relativePath);
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    Logger.Error($"Cannot purge the non-administrative entries of '{relativePath}': it is a reparse point (symlink/junction).");
                    result.AddFailed(relativePath);
                    return false;
                }

                var isDirectory = Directory.Exists(path);
                FileSystemSecurity acl = isDirectory
                    ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
                    : (FileSystemSecurity)new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);

                var owner = acl.GetOwner(typeof(SecurityIdentifier));
                var foreignOwner = !SecurityHelper.IsAdministrativePrincipal(owner);
                var foreignRules = acl.GetAccessRules(true, false, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .Where(rule => !SecurityHelper.IsAdministrativePrincipal(rule.IdentityReference))
                    .ToList();

                if (foreignRules.Count == 0 && !foreignOwner)
                    return true;

                if (!isDirectory)
                {
                    var links = GetHardLinkCount(path);
                    if (links != 1)
                    {
                        Logger.Error(links < 1
                            ? $"Cannot purge the non-administrative entries of '{relativePath}': its hard link count could not be verified."
                            : $"Cannot purge the non-administrative entries of '{relativePath}': it has {links} NTFS hard links.");
                        result.AddFailed(relativePath);
                        return true;
                    }
                }

                foreach (var rule in foreignRules)
                {
                    acl.RemoveAccessRuleSpecific(rule);
                }

                if (foreignOwner)
                    acl.SetOwner(AdministratorsSid);

                if (isDirectory)
                    new DirectoryInfo(path).SetAccessControl((DirectorySecurity)acl);
                else
                    new FileInfo(path).SetAccessControl((FileSecurity)acl);

                Logger.Debug($"Purged the non-administrative entries of '{relativePath}'.");
                result.AddRevoked(relativePath);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to purge the non-administrative entries of '{relativePath}'.", ex);
                result.AddFailed(relativePath);
                return false;
            }
        }

        /// <summary>
        /// Logs the outcome of a vault purge at the level it calls for.
        /// </summary>
        /// <param name="result">The outcome of one purge.</param>
        internal static void ReportPurgeResult(ExePermissionsHardeningResult result)
        {
            switch (result.Status)
            {
                case ExePermissionsHardeningStatus.Revoked:
                    if (result.Revoked.Count == 0)
                        Logger.Debug("Servy's vault held no non-administrative entry; nothing to purge.");
                    else
                        Logger.Info($"Purged the non-administrative entries of Servy's vault: {string.Join(", ", result.Revoked)}.");
                    break;
                case ExePermissionsHardeningStatus.Failed:
                    Logger.Error($"Purging the non-administrative entries of Servy's vault failed on: {string.Join(", ", result.Failed)}. " +
                        "The purge is tried again on the next elevated start of the desktop app, the Manager or the CLI; " +
                        "a link (a reparse point, or a file with more than one hard link) is refused every time, so its entries and owner stay until they are changed by hand.");
                    break;
                default:
                    Logger.Warn($"Servy's vault was not purged of its non-administrative entries: {result.Reason}.");
                    break;
            }
        }

        /// <inheritdoc />
        public virtual async Task<bool> RevokeIfUnusedAsync(string targetAccount, string? serviceName, IServiceRepository serviceRepository, CancellationToken cancellationToken)
        {
            if (serviceRepository == null)
                throw new ArgumentNullException(nameof(serviceRepository));

            if (!IsHardeningCandidate(targetAccount))
            {
                Logger.Debug($"Vault access revocation skipped for '{targetAccount}': Local System was never granted anything.");
                return true;
            }

            var account = targetAccount.Trim();
            ExePermissionsHardeningResult result;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = (await serviceRepository.GetAllAsync(decrypt: false, cancellationToken)).ToList();
                result = await Task.Run(() => RevokeIfUnused(account, serviceName, remaining, cancellationToken), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Logger.Warn($"Revoking the vault access of '{account}' was cancelled before it completed.");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"Revoking the vault access of '{account}' failed.", ex);
                return false;
            }

            return ReportRevokeResult(result);
        }

        /// <summary>
        /// Removes <paramref name="account"/>'s entries from the log folder of <paramref name="serviceName"/>, and its
        /// explicit entries from the vault root, <c>db\</c>, <c>security\</c>, <c>recovery\</c>, the whole <c>logs\</c> tree and every
        /// hardened file as well unless one of
        /// <paramref name="remainingServices"/> still runs under the same account.
        /// </summary>
        /// <param name="account">The trimmed account whose access is revoked.</param>
        /// <param name="serviceName">The service that was removed or moved to another account; its log folder is
        /// revoked even when the account keeps running other services. <see langword="null"/> or blank revokes no single
        /// folder.</param>
        /// <param name="remainingServices">The services that remain.</param>
        /// <param name="cancellationToken">A token checked before each item.</param>
        /// <returns>The outcome, with the items the entries were removed from and those that could not be rewritten.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        internal ExePermissionsHardeningResult RevokeIfUnused(string account, string? serviceName, IReadOnlyCollection<ServiceDto> remainingServices, CancellationToken cancellationToken)
        {
            var result = new ExePermissionsHardeningResult(account);

            var targetSid = ResolveAccount(account);
            if (targetSid == null)
                return result.Complete(ExePermissionsHardeningStatus.InvalidAccount, "the account could not be resolved on this machine or domain");

            if (SecurityHelper.IsBroadUnprivilegedSid(targetSid))
                return result.Complete(ExePermissionsHardeningStatus.InvalidAccount, "it is a broad group (Everyone, Users or Authenticated Users)");

            if (SecurityHelper.IsAdministrativePrincipal(targetSid))
                return result.Complete(ExePermissionsHardeningStatus.Skipped, "it is a protected administrative principal that keeps Full Control");

            // The same account can be written two ways (.\user and MACHINE\user), so the SIDs decide
            string? inUseAs = null;
            var keptFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var other in remainingServices ?? (IReadOnlyCollection<ServiceDto>)Array.Empty<ServiceDto>())
            {
                if (other == null || other.RunAsLocalSystem == true || !IsHardeningCandidate(other.UserAccount))
                    continue;

                var otherAccount = other.UserAccount!.Trim();
                if (!IsSameAccount(account, targetSid, otherAccount))
                    continue;

                inUseAs = inUseAs ?? otherAccount;
                if (!string.IsNullOrWhiteSpace(other.Name))
                    keptFolders.Add(ServiceLogPaths.GetRelativeFolderPath(other.Name));
            }

            // The removed service's folder, unless a remaining service under the same account writes there
            var serviceFolder = string.IsNullOrWhiteSpace(serviceName) ? null : ServiceLogPaths.GetRelativeFolderPath(serviceName!);
            if (serviceFolder != null && keptFolders.Contains(serviceFolder))
                serviceFolder = null;

            if (inUseAs != null && serviceFolder == null)
                return result.Complete(ExePermissionsHardeningStatus.InUse, $"another service still runs under it (as '{inUseAs}')");

            if (!IsProcessElevated())
                return result.Complete(ExePermissionsHardeningStatus.NotElevated, "the process is not elevated");

            if (!Directory.Exists(VaultDirectory))
                return result.Complete(ExePermissionsHardeningStatus.VaultNotFound, $"'{VaultDirectory}' does not exist");

            if ((new DirectoryInfo(VaultDirectory).Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
            {
                result.AddFailed(VaultDirectory);
                return result.Complete(ExePermissionsHardeningStatus.Failed, "the vault directory is a reparse point (symlink/junction)");
            }

            if (inUseAs != null)
            {
                // The account keeps its other services, and loses the log folder of this one only
                RevokeTree(serviceFolder!, targetSid, keptFolders, result, cancellationToken);
                return result.Complete(result.Failed.Count > 0 ? ExePermissionsHardeningStatus.Failed : ExePermissionsHardeningStatus.InUse,
                    $"another service still runs under it (as '{inUseAs}')");
            }

            RevokeEntries(string.Empty, targetSid, result);

            // db\, security\, recovery\ and the whole logs\ tree, every service log folder included
            RevokeClosedFolders(targetSid, new HashSet<string>(StringComparer.OrdinalIgnoreCase), result, cancellationToken);

            foreach (var target in GetTargetFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                RevokeEntries(target.RelativePath, targetSid, result);
            }

#if DEBUG
            RevokeDebugBinaryDirectory(targetSid, result);
#endif

            return result.Complete(result.Failed.Count > 0 ? ExePermissionsHardeningStatus.Failed : ExePermissionsHardeningStatus.Revoked);
        }

        /// <summary>
        /// Selects the distinct accounts, other than Local System, that the given services run under.
        /// </summary>
        /// <param name="services">The installed services.</param>
        /// <returns>The trimmed accounts, compared case-insensitively, in first-seen order.</returns>
        public static List<string> GetServiceAccounts(IEnumerable<ServiceDto> services)
        {
            return (services ?? Enumerable.Empty<ServiceDto>())
                .Where(s => s != null && s.RunAsLocalSystem != true && IsHardeningCandidate(s.UserAccount))
                .Select(s => s.UserAccount!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Groups the services by the account they run under, other than Local System, with the names of the services
        /// of each account. Accounts are compared by SID, so <c>.\user</c> and <c>MACHINE\user</c> are one account, and
        /// by name when an account cannot be resolved.
        /// </summary>
        /// <param name="services">The installed services.</param>
        /// <returns>One group per account, in first-seen order, named by the first spelling seen.</returns>
        internal List<ServiceAccountGroup> GetServiceAccountGroups(IEnumerable<ServiceDto> services)
        {
            var groups = new List<ServiceAccountGroup>();
            var bySid = new Dictionary<string, ServiceAccountGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var service in services ?? Enumerable.Empty<ServiceDto>())
            {
                if (service == null || service.RunAsLocalSystem == true || !IsHardeningCandidate(service.UserAccount))
                    continue;

                var account = service.UserAccount!.Trim();
                var key = ResolveAccount(account)?.Value ?? "name:" + account;
                if (!bySid.TryGetValue(key, out var group))
                {
                    group = new ServiceAccountGroup(account);
                    bySid.Add(key, group);
                    groups.Add(group);
                }

                if (!string.IsNullOrWhiteSpace(service.Name))
                    group.Add(service.Name!);
            }

            return groups;
        }

        /// <summary>
        /// Lists the services that run under <paramref name="account"/>, compared by SID, plus
        /// <paramref name="serviceName"/>.
        /// </summary>
        /// <param name="account">The trimmed account.</param>
        /// <param name="services">The installed services.</param>
        /// <param name="serviceName">A service that runs under the account even if the services do not say so yet, such as
        /// the one being installed; <see langword="null"/> or blank adds none.</param>
        /// <returns>The distinct service names, compared case-insensitively.</returns>
        internal List<string> GetServiceNamesOf(string account, IEnumerable<ServiceDto> services, string? serviceName)
        {
            var targetSid = ResolveAccount(account);
            var names = new List<string>();
            if (!string.IsNullOrWhiteSpace(serviceName))
                names.Add(serviceName!);

            foreach (var service in services ?? Enumerable.Empty<ServiceDto>())
            {
                if (service == null || service.RunAsLocalSystem == true || !IsHardeningCandidate(service.UserAccount) || string.IsNullOrWhiteSpace(service.Name))
                    continue;

                if (IsSameAccount(account, targetSid, service.UserAccount!.Trim()) && !names.Contains(service.Name!, StringComparer.OrdinalIgnoreCase))
                    names.Add(service.Name!);
            }

            return names;
        }

        /// <summary>
        /// Determines whether <paramref name="other"/> is the same account as <paramref name="account"/>: the same name,
        /// compared case-insensitively, or the same SID.
        /// </summary>
        /// <param name="account">The trimmed account.</param>
        /// <param name="accountSid">The account's SID, or <see langword="null"/> when it could not be resolved.</param>
        /// <param name="other">The trimmed account to compare.</param>
        /// <returns><see langword="true"/> when both name the same account.</returns>
        private bool IsSameAccount(string account, SecurityIdentifier? accountSid, string other)
        {
            if (string.Equals(other, account, StringComparison.OrdinalIgnoreCase))
                return true;

            if (accountSid == null)
                return false;

            var otherSid = ResolveAccount(other);
            return otherSid != null && accountSid.Equals(otherSid);
        }

        /// <summary>
        /// Applies the hardening for <paramref name="account"/> and records what happened to each file.
        /// </summary>
        /// <param name="account">The trimmed account to harden for.</param>
        /// <param name="serviceNames">Every service that runs under the account; each gets its own writable log folder,
        /// and the account loses its access to every other log folder.</param>
        /// <param name="cancellationToken">A token checked before each file.</param>
        /// <returns>The outcome, with the files in each state.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        internal ExePermissionsHardeningResult Harden(string account, IReadOnlyCollection<string> serviceNames, CancellationToken cancellationToken)
        {
            var result = new ExePermissionsHardeningResult(account);

            if (!IsProcessElevated())
                return result.Complete(ExePermissionsHardeningStatus.NotElevated, "the process is not elevated");

            if (!Directory.Exists(VaultDirectory))
                return result.Complete(ExePermissionsHardeningStatus.VaultNotFound, $"'{VaultDirectory}' does not exist");

            var targetSid = ResolveAccount(account);
            if (targetSid == null)
                return result.Complete(ExePermissionsHardeningStatus.InvalidAccount, "the account could not be resolved on this machine or domain");

            if (SecurityHelper.IsBroadUnprivilegedSid(targetSid))
                return result.Complete(ExePermissionsHardeningStatus.InvalidAccount, "it is a broad group (Everyone, Users or Authenticated Users) that the hardening exists to remove");

            if (SecurityHelper.IsAdministrativePrincipal(targetSid))
                return result.Complete(ExePermissionsHardeningStatus.Skipped, "it is a protected administrative principal that keeps Full Control");

            var isAdministrator = IsAdministratorsMember(targetSid);
            if (isAdministrator == true)
                return result.Complete(ExePermissionsHardeningStatus.Skipped, "it is a member of Administrators, which keeps Full Control");

            if (isAdministrator == null)
            {
                Logger.Info($"Could not rule out that '{account}' is a member of Administrators through a nested group; " +
                    "if it is, its effective access stays Full Control whatever the hardening writes.");
            }

            // Everything under a linked vault would be written somewhere else
            if ((new DirectoryInfo(VaultDirectory).Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
            {
                result.AddFailed(VaultDirectory);
                return result.Complete(ExePermissionsHardeningStatus.Failed, "the vault directory is a reparse point (symlink/junction)");
            }

            RevokeVaultRootAccess(targetSid, result);

            // Take back everything granted in db\, security\, recovery\ and logs\ (a previous version's grant on logs\services\ itself, the
            // folders of services the account no longer runs) before granting the account's own service log folders
            var writableFolders = GetWritableFolders(serviceNames);
            RevokeClosedFolders(targetSid, new HashSet<string>(writableFolders, StringComparer.OrdinalIgnoreCase), result, cancellationToken);

            foreach (var folder in writableFolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GrantFolderAccess(folder, targetSid, result);
            }

            foreach (var target in GetTargetFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                HardenFile(target, targetSid, result);
            }

            // Revoke permissions from Servy.Host.exe and appsettings.host.json for custom accounts
            RevokeEntries(AppConfig.ServyHostExe, targetSid, result);
            RevokeEntries(HostSettingsFileName, targetSid, result);

#if DEBUG
            GrantDebugBinaryDirectory(targetSid, result);
#endif

            var status = result.Failed.Count > 0
                ? ExePermissionsHardeningStatus.Failed
                : result.Missing.Count > 0 ? ExePermissionsHardeningStatus.Incomplete : ExePermissionsHardeningStatus.Hardened;

            return result.Complete(status);
        }

        /// <summary>
        /// Lists the files the hardening locks down, relative to <see cref="VaultDirectory"/>, with the rights the target
        /// account keeps on each.
        /// </summary>
        /// <returns>The binaries (Read &amp; Execute), the binaries of the .NET Framework 4.8 build (Read &amp; Execute,
        /// optional) and its <c>*.exe.config</c> files (Read, optional), and the settings files (Read, optional).</returns>
        internal IReadOnlyList<ExePermissionsTarget> GetTargetFiles()
        {
            var targets = new List<ExePermissionsTarget>
            {
                new ExePermissionsTarget(AppConfig.ServyServiceUIExe, FileSystemRights.ReadAndExecute),
                new ExePermissionsTarget(AppConfig.ServyServiceCLIExe, FileSystemRights.ReadAndExecute),
                new ExePermissionsTarget(AppConfig.ServyRestarterExe, FileSystemRights.ReadAndExecute),
            };

            // The services the other build installed still run its wrappers and its restarter from the vault (#7941), so
            // their accounts need the same access to those files. They are optional: most vaults hold one build.
            foreach (var exe in OtherBuildExecutableNames)
            {
                targets.Add(new ExePermissionsTarget(exe, FileSystemRights.ReadAndExecute, optional: true));
                targets.Add(new ExePermissionsTarget(exe + ".config", FileSystemRights.Read, optional: true));
            }

            // This build is single-file, so every DLL in the vault root belongs to the .NET Framework 4.8 wrappers
            foreach (var dll in Directory.GetFiles(VaultDirectory, "*.dll", SearchOption.TopDirectoryOnly).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                targets.Add(new ExePermissionsTarget(Path.GetFileName(dll), FileSystemRights.ReadAndExecute, optional: true));

            AddCommonTargets(targets);
            return targets;
        }

        /// <summary>
        /// Adds the settings files: the wrapper's and the restarter's, all read-only.
        /// </summary>
        /// <param name="targets">The list to add to.</param>
        private static void AddCommonTargets(List<ExePermissionsTarget> targets)
        {
            targets.Add(new ExePermissionsTarget(ServiceSettingsFileName, FileSystemRights.Read, optional: true));
            targets.Add(new ExePermissionsTarget(RestarterSettingsFileName, FileSystemRights.Read, optional: true));
        }

        /// <summary>
        /// Lists the folders, relative to <see cref="VaultDirectory"/>, in which the services of an account create,
        /// rewrite and delete files: <c>logs\services\&lt;ServiceName&gt;\</c> of each service, where its wrapper and its
        /// restarter write and rotate their logs.
        /// </summary>
        /// <param name="serviceNames">The services that run under the account; blank names are ignored.</param>
        /// <returns>The writable folders, one per distinct service, in the order given.</returns>
        internal static IReadOnlyList<string> GetWritableFolders(IEnumerable<string> serviceNames)
            => (serviceNames ?? Enumerable.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(ServiceLogPaths.GetRelativeFolderPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// Lists the folders, relative to <see cref="VaultDirectory"/>, on which and in which the service account must
        /// hold no entry: the database, the encryption keys, the logs of the administrative tools and the host, and the
        /// legacy <c>recovery\</c> folder, in which versions before v10.2 let the account write its restart attempts
        /// counters and which stays until the database migration has imported and deleted it (#7532).
        /// </summary>
        /// <returns>The closed folders.</returns>
        internal static IReadOnlyList<string> GetClosedFolders()
            => new[] { AppConfig.DbFolderName, AppConfig.SecurityFolderName, AppConfig.LogsFolderName, AppConfig.RecoveryFolderName };

        /// <summary>
        /// Returns the rights the target gets on the files inside one of the <see cref="GetWritableFolders"/> folders.
        /// The rights are the same for every writable folder.
        /// </summary>
        /// <returns>Read, Write and Delete: the logger rewrites, rotates and deletes its files.</returns>
        internal static FileSystemRights GetWritableFolderFileRights()
            => FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete;

        /// <summary>
        /// Removes the target's explicit entries from each of the <see cref="GetClosedFolders"/> folders and from every
        /// file and folder under them, such as the grants on <c>db\Servy.db</c> and <c>security\aes_key.dat</c>, the
        /// folder grants of <c>db\</c>, <c>logs\</c>, <c>logs\services\</c> and <c>recovery\</c> that earlier versions
        /// wrote, the counter files the account created in <c>recovery\</c> and therefore owns, and the
        /// grants on the log folders of services the account no longer runs. The entries the files inherited from those
        /// folder grants go with them.
        /// </summary>
        /// <param name="targetSid">The account whose entries are removed.</param>
        /// <param name="keptFolders">The folders, relative to <see cref="VaultDirectory"/>, that are left as they are with
        /// everything in them: the account's own service log folders, which are granted afterwards.</param>
        /// <param name="result">Receives each item the entries were removed from, or that failed.</param>
        /// <param name="cancellationToken">A token checked before each item.</param>
        private void RevokeClosedFolders(SecurityIdentifier targetSid, ISet<string> keptFolders, ExePermissionsHardeningResult result, CancellationToken cancellationToken)
        {
            foreach (var folder in GetClosedFolders())
            {
                cancellationToken.ThrowIfCancellationRequested();
                RevokeTree(folder, targetSid, keptFolders, result, cancellationToken);
            }
        }

        /// <summary>
        /// Removes the target's explicit entries from a folder and from every file and folder under it, except the
        /// <paramref name="keptFolders"/>. A missing folder is ignored, and a linked folder is refused and never walked.
        /// </summary>
        /// <param name="relativeFolder">The folder, relative to <see cref="VaultDirectory"/>.</param>
        /// <param name="targetSid">The account whose entries are removed.</param>
        /// <param name="keptFolders">The folders, relative to <see cref="VaultDirectory"/>, that are skipped with
        /// everything in them.</param>
        /// <param name="result">Receives each item the entries were removed from, or that failed.</param>
        /// <param name="cancellationToken">A token checked before each item.</param>
        private void RevokeTree(string relativeFolder, SecurityIdentifier targetSid, ISet<string> keptFolders, ExePermissionsHardeningResult result, CancellationToken cancellationToken)
        {
            var path = Path.Combine(VaultDirectory, relativeFolder);
            if (!Directory.Exists(path))
                return;

            RevokeEntries(relativeFolder, targetSid, result);

            // A linked folder was refused above; never enumerate through it
            if ((new DirectoryInfo(path).Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                return;

            string[] files;
            string[] folders;
            try
            {
                files = Directory.GetFiles(path);
                folders = Directory.GetDirectories(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error($"Failed to list '{relativeFolder}' to revoke the access of '{result.Account}' to its content.", ex);
                result.AddFailed(relativeFolder);
                return;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RevokeEntries(Path.Combine(relativeFolder, Path.GetFileName(file)), targetSid, result);
            }

            foreach (var folder in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = Path.Combine(relativeFolder, Path.GetFileName(folder));
                if (!keptFolders.Contains(child))
                    RevokeTree(child, targetSid, keptFolders, result, cancellationToken);
            }
        }

        /// <summary>
        /// Removes every explicit entry the target holds on the vault root, such as the Modify grant and the Delete
        /// denial a previous version wrote there.
        /// </summary>
        /// <param name="targetSid">The target account.</param>
        /// <param name="result">Receives the vault as failed when its ACL cannot be rewritten.</param>
        private void RevokeVaultRootAccess(SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            try
            {
                var vault = new DirectoryInfo(VaultDirectory);
                var acl = vault.GetAccessControl(AccessControlSections.Access);
                acl.PurgeAccessRules(targetSid);
                vault.SetAccessControl(acl);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to revoke the access of '{result.Account}' to '{VaultDirectory}'.", ex);
                result.AddFailed(VaultDirectory);
            }
        }

        /// <summary>
        /// Removes every explicit entry the target holds on one vault item, and hands the item to <c>BUILTIN\Administrators</c>
        /// when the target owns it (a log it created), because an owner keeps an implicit right to rewrite the DACL and
        /// could grant itself access again (#7442). A missing item is ignored, and a link is refused the way the hardening
        /// refuses it, because the ACL write would land outside the vault.
        /// </summary>
        /// <param name="relativePath">The item, relative to <see cref="VaultDirectory"/>; empty for the vault itself.</param>
        /// <param name="targetSid">The account whose entries are removed.</param>
        /// <param name="result">Receives the item as revoked when it held an entry or was owned by the target, or as
        /// failed.</param>
        private void RevokeEntries(string relativePath, SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            var isVault = relativePath.Length == 0;
            var path = isVault ? VaultDirectory : Path.Combine(VaultDirectory, relativePath);
            var name = isVault ? VaultDirectory : relativePath;
            try
            {
                var isDirectory = Directory.Exists(path);
                if (!isDirectory && !File.Exists(path))
                    return;

                if (!isVault && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    Logger.Error($"Cannot revoke the access of '{result.Account}' to '{name}': it is a reparse point (symlink/junction).");
                    result.AddFailed(name);
                    return;
                }

                FileSystemSecurity acl = isDirectory
                    ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
                    : (FileSystemSecurity)new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);

                var ownedByTarget = targetSid.Equals(acl.GetOwner(typeof(SecurityIdentifier)));
                if (!HoldsExplicitEntry(acl, targetSid) && !ownedByTarget)
                    return;

                if (!isDirectory)
                {
                    var links = GetHardLinkCount(path);
                    if (links != 1)
                    {
                        Logger.Error(links < 1
                            ? $"Cannot revoke the access of '{result.Account}' to '{name}': its hard link count could not be verified."
                            : $"Cannot revoke the access of '{result.Account}' to '{name}': it has {links} NTFS hard links.");
                        result.AddFailed(name);
                        return;
                    }
                }

                acl.PurgeAccessRules(targetSid);
                if (ownedByTarget)
                    acl.SetOwner(AdministratorsSid);

                if (isDirectory)
                    new DirectoryInfo(path).SetAccessControl((DirectorySecurity)acl);
                else
                    new FileInfo(path).SetAccessControl((FileSecurity)acl);

                Logger.Debug($"Revoked the access of '{result.Account}' to '{name}'.");
                result.AddRevoked(name);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to revoke the access of '{result.Account}' to '{name}'.", ex);
                result.AddFailed(name);
            }
        }

        /// <summary>
        /// Determines whether an ACL carries an explicit entry for <paramref name="sid"/>.
        /// </summary>
        /// <param name="acl">The ACL to inspect.</param>
        /// <param name="sid">The account.</param>
        /// <returns><see langword="true"/> when at least one explicit allow or deny entry names the account.</returns>
        private static bool HoldsExplicitEntry(FileSystemSecurity acl, SecurityIdentifier sid)
        {
            foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, false, typeof(SecurityIdentifier)))
            {
                if (sid.Equals(rule.IdentityReference))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Lets the target create files in a writable folder and use the files created there with the rights
        /// <see cref="GetWritableFolderFileRights"/> names for that folder, creating the folder first when it does not
        /// exist yet.
        /// </summary>
        /// <param name="relativePath">The folder, relative to <see cref="VaultDirectory"/>.</param>
        /// <param name="targetSid">The target account.</param>
        /// <param name="result">Receives the folder as failed when it cannot be created or granted.</param>
        private void GrantFolderAccess(string relativePath, SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            var path = Path.Combine(VaultDirectory, relativePath);
            try
            {
                // The service account cannot create folders in the vault root, so create it now, secured the way
                // AppFoldersHelper secures the vault's subfolders
                if (!Directory.Exists(path))
                    SecurityHelper.CreateSecureDirectory(path, breakInheritance: false);

                var folder = new DirectoryInfo(path);
                if ((folder.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    Logger.Error($"Cannot grant '{result.Account}' access to '{relativePath}': it is a reparse point (symlink/junction).");
                    result.AddFailed(relativePath);
                    return;
                }

                var acl = folder.GetAccessControl(AccessControlSections.Access);
                acl.PurgeAccessRules(targetSid);

                // The folder itself: list it and create files in it, but never delete or rename it
                acl.AddAccessRule(new FileSystemAccessRule(
                    targetSid,
                    FileSystemRights.Read | FileSystemRights.CreateFiles,
                    InheritanceFlags.None,
                    PropagationFlags.None,
                    AccessControlType.Allow));

                // The files in it: read, write and delete (log rotation)
                acl.AddAccessRule(new FileSystemAccessRule(
                    targetSid,
                    GetWritableFolderFileRights(),
                    InheritanceFlags.ObjectInherit,
                    PropagationFlags.InheritOnly,
                    AccessControlType.Allow));

                folder.SetAccessControl(acl);
                result.AddGrantedFolder(relativePath);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to grant '{result.Account}' access to '{relativePath}'.", ex);
                result.AddFailed(relativePath);
            }
        }

#if DEBUG
        /// <summary>
        /// The file name endings of the files the wrappers and the restarter load next to them in the
        /// <see cref="DebugBinaryDirectory"/>: their DLLs, their <c>.exe.config</c> files and their .NET runtime files.
        /// </summary>
        private static readonly string[] DebugCompanionFileSuffixes = { ".dll", ".exe.config", ".deps.json", ".runtimeconfig.json" };

        /// <summary>
        /// Gets the <see cref="DebugBinaryDirectory"/> the hardening grants and the revocation revokes.
        /// </summary>
        /// <returns>The folder's full path, or <see langword="null"/> when it is not set, does not exist or is the vault
        /// itself.</returns>
        private string? GetActiveDebugBinaryDirectory()
        {
            if (string.IsNullOrWhiteSpace(DebugBinaryDirectory) || !Directory.Exists(DebugBinaryDirectory))
                return null;

            var folder = Path.GetFullPath(DebugBinaryDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var vault = Path.GetFullPath(VaultDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(folder, vault, StringComparison.OrdinalIgnoreCase) ? null : folder;
        }

        /// <summary>
        /// Gets the files in a Debug build output folder that the hardening grants one by one (#8378): the wrappers and
        /// the restarter of both builds, and the DLLs, <c>.exe.config</c>, <c>.deps.json</c> and
        /// <c>.runtimeconfig.json</c> files next to them. The entry on the folder never reaches a file whose inheritance is
        /// disabled, as the build output and the resource extraction can leave them.
        /// </summary>
        /// <param name="folder">The Debug build output folder.</param>
        /// <returns>The full paths of those files present directly in <paramref name="folder"/>.</returns>
        internal static IReadOnlyList<string> GetDebugBinaryFiles(string folder)
        {
            var executables = new[] { AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe }
                .Concat(OtherBuildExecutableNames);

            return Directory.GetFiles(folder)
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return executables.Contains(name, StringComparer.OrdinalIgnoreCase)
                        || DebugCompanionFileSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                })
                .ToList();
        }

        /// <summary>
        /// Creates the entry the hardening adds to the <see cref="DebugBinaryDirectory"/>: Read &amp; Execute on the folder
        /// and, by inheritance, on every file and folder in it that inherits.
        /// </summary>
        /// <param name="targetSid">The target account.</param>
        /// <returns>The entry, the same one for the grant and the revocation.</returns>
        private static FileSystemAccessRule CreateDebugBinaryDirectoryRule(SecurityIdentifier targetSid)
            => new FileSystemAccessRule(
                targetSid,
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);

        /// <summary>
        /// Creates the entry the hardening adds to each of the <see cref="GetDebugBinaryFiles"/>: Read &amp; Execute on the
        /// file itself.
        /// </summary>
        /// <param name="targetSid">The target account.</param>
        /// <returns>The entry, the same one for the grant and the revocation.</returns>
        private static FileSystemAccessRule CreateDebugBinaryFileRule(SecurityIdentifier targetSid)
            => new FileSystemAccessRule(
                targetSid,
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow);

        /// <summary>
        /// Determines whether an ACL holds exactly the explicit entry the hardening added.
        /// </summary>
        /// <param name="acl">The ACL of the folder or the file.</param>
        /// <param name="grant">The entry the hardening adds there.</param>
        /// <returns><see langword="true"/> when an explicit entry matches <paramref name="grant"/> in account, type, rights
        /// and inheritance.</returns>
        private static bool HoldsDebugBinaryGrant(FileSystemSecurity acl, FileSystemAccessRule grant)
            => acl.GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Any(rule => grant.IdentityReference.Equals(rule.IdentityReference)
                    && rule.AccessControlType == grant.AccessControlType
                    && rule.FileSystemRights == grant.FileSystemRights
                    && rule.InheritanceFlags == grant.InheritanceFlags
                    && rule.PropagationFlags == grant.PropagationFlags);

        /// <summary>
        /// Grants the target Read &amp; Execute on the <see cref="DebugBinaryDirectory"/> (#8374) and directly on each of the
        /// <see cref="GetDebugBinaryFiles"/> in it (#8378), so a Debug build can start the services it registered against
        /// the binaries there. Each entry is added to the item's ACL: the developer's own entries, the owner and the
        /// inheritance setting of the folder and of each file are left as they are.
        /// </summary>
        /// <param name="targetSid">The target account.</param>
        /// <param name="result">Receives the folder as granted, or the folder or a file as failed when its ACL cannot be
        /// rewritten.</param>
        private void GrantDebugBinaryDirectory(SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            var folder = GetActiveDebugBinaryDirectory();
            if (folder == null)
                return;

            try
            {
                var info = new DirectoryInfo(folder);
                var acl = info.GetAccessControl(AccessControlSections.Access);
                acl.AddAccessRule(CreateDebugBinaryDirectoryRule(targetSid));
                info.SetAccessControl(acl);

                Logger.Debug($"Granted '{result.Account}' Read & Execute on the Debug binaries in '{folder}'.");
                result.AddGrantedFolder(folder);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to grant '{result.Account}' Read & Execute on the Debug binaries in '{folder}'.", ex);
                result.AddFailed(folder);
            }

            foreach (var file in GetDebugBinaryFilesOrFail(folder, result))
            {
                try
                {
                    var info = new FileInfo(file);
                    var acl = info.GetAccessControl(AccessControlSections.Access);
                    acl.AddAccessRule(CreateDebugBinaryFileRule(targetSid));
                    info.SetAccessControl(acl);

                    Logger.Debug($"Granted '{result.Account}' Read & Execute on the Debug binary '{file}'.");
                }
                catch (Exception ex)
                {
                    Logger.Error($"Failed to grant '{result.Account}' Read & Execute on the Debug binary '{file}'.", ex);
                    result.AddFailed(file);
                }
            }
        }

        /// <summary>
        /// Removes the entries <see cref="GrantDebugBinaryDirectory"/> added to the <see cref="DebugBinaryDirectory"/> and to
        /// each of the <see cref="GetDebugBinaryFiles"/> in it, and only those entries: any other entry the developer gave
        /// the account there stays.
        /// </summary>
        /// <param name="targetSid">The account whose grant is removed.</param>
        /// <param name="result">Receives the folder and each file as revoked when it held the grant, or as failed when its
        /// ACL cannot be rewritten.</param>
        private void RevokeDebugBinaryDirectory(SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            var folder = GetActiveDebugBinaryDirectory();
            if (folder == null)
                return;

            try
            {
                var info = new DirectoryInfo(folder);
                var acl = info.GetAccessControl(AccessControlSections.Access);
                var grant = CreateDebugBinaryDirectoryRule(targetSid);
                if (HoldsDebugBinaryGrant(acl, grant))
                {
                    acl.RemoveAccessRuleSpecific(grant);
                    info.SetAccessControl(acl);

                    Logger.Debug($"Revoked the access of '{result.Account}' to the Debug binaries in '{folder}'.");
                    result.AddRevoked(folder);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to revoke the access of '{result.Account}' to the Debug binaries in '{folder}'.", ex);
                result.AddFailed(folder);
            }

            foreach (var file in GetDebugBinaryFilesOrFail(folder, result))
            {
                try
                {
                    var info = new FileInfo(file);
                    var acl = info.GetAccessControl(AccessControlSections.Access);
                    var grant = CreateDebugBinaryFileRule(targetSid);
                    if (!HoldsDebugBinaryGrant(acl, grant))
                        continue;

                    acl.RemoveAccessRuleSpecific(grant);
                    info.SetAccessControl(acl);

                    Logger.Debug($"Revoked the access of '{result.Account}' to the Debug binary '{file}'.");
                    result.AddRevoked(file);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Failed to revoke the access of '{result.Account}' to the Debug binary '{file}'.", ex);
                    result.AddFailed(file);
                }
            }
        }

        /// <summary>
        /// Lists the <see cref="GetDebugBinaryFiles"/> of a Debug build output folder for the grant or the revocation.
        /// </summary>
        /// <param name="folder">The Debug build output folder.</param>
        /// <param name="result">Receives the folder as failed when it cannot be listed.</param>
        /// <returns>The files, or none when the folder cannot be listed.</returns>
        private static IReadOnlyList<string> GetDebugBinaryFilesOrFail(string folder, ExePermissionsHardeningResult result)
        {
            try
            {
                return GetDebugBinaryFiles(folder);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to list the Debug binaries in '{folder}'.", ex);
                if (!result.Failed.Contains(folder))
                    result.AddFailed(folder);
                return Array.Empty<string>();
            }
        }
#endif

        /// <summary>
        /// Locks one file down for the target account.
        /// </summary>
        /// <param name="target">The file and the rights the target keeps on it.</param>
        /// <param name="targetSid">The target account.</param>
        /// <param name="result">Receives the file as hardened, missing, skipped or failed.</param>
        private void HardenFile(ExePermissionsTarget target, SecurityIdentifier targetSid, ExePermissionsHardeningResult result)
        {
            var path = Path.Combine(VaultDirectory, target.RelativePath);

            if (!File.Exists(path))
            {
                if (target.Optional)
                    result.AddSkipped(target.RelativePath);
                else
                    result.AddMissing(target.RelativePath);
                return;
            }

            try
            {
                var file = new FileInfo(path);

                // A link would make the ACL write land on a file outside the vault (#6866)
                if ((file.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    Logger.Error($"Cannot harden '{target.RelativePath}': it is a reparse point (symlink/junction).");
                    result.AddFailed(target.RelativePath);
                    return;
                }

                var links = GetHardLinkCount(path);
                if (links != 1)
                {
                    Logger.Error(links < 1
                        ? $"Cannot harden '{target.RelativePath}': its hard link count could not be verified."
                        : $"Cannot harden '{target.RelativePath}': it has {links} NTFS hard links.");
                    result.AddFailed(target.RelativePath);
                    return;
                }

                var acl = file.GetAccessControl();
                var previousOwner = acl.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                acl.SetOwner(AdministratorsSid);

                // Break inheritance and drop the inherited entries in one pass
                acl.SetAccessRuleProtection(true, false);

                // Purge the target's explicit entries and any explicit grant to a broad group; keep everyone else's
                foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, false, typeof(SecurityIdentifier)))
                {
                    var sid = (SecurityIdentifier)rule.IdentityReference;
                    if (sid.Equals(targetSid) || (rule.AccessControlType == AccessControlType.Allow && SecurityHelper.IsBroadUnprivilegedSid(sid)))
                        acl.RemoveAccessRuleSpecific(rule);
                }

                acl.SetAccessRule(new FileSystemAccessRule(AdministratorsSid, FileSystemRights.FullControl, AccessControlType.Allow));
                acl.SetAccessRule(new FileSystemAccessRule(LocalSystemSid, FileSystemRights.FullControl, AccessControlType.Allow));
                acl.SetAccessRule(new FileSystemAccessRule(targetSid, target.Rights, AccessControlType.Allow));

                file.SetAccessControl(acl);

                if (previousOwner != null && !previousOwner.Equals(AdministratorsSid))
                    Logger.Debug($"Owner of '{target.RelativePath}' replaced: '{previousOwner.Value}' -> 'BUILTIN\\Administrators'.");

                Logger.Debug($"Hardened '{target.RelativePath}' for '{result.Account}' ({target.Rights}).");
                result.AddHardened(target.RelativePath);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to harden '{target.RelativePath}' for '{result.Account}'.", ex);
                result.AddFailed(target.RelativePath);
            }
        }

        /// <summary>
        /// Logs the outcome at the level it calls for.
        /// </summary>
        /// <param name="result">The outcome of one hardening run.</param>
        /// <returns><see langword="true"/> for <see cref="ExePermissionsHardeningStatus.Hardened"/>,
        /// <see cref="ExePermissionsHardeningStatus.Incomplete"/> and <see cref="ExePermissionsHardeningStatus.Skipped"/>.</returns>
        internal static bool ReportResult(ExePermissionsHardeningResult result)
        {
            var account = result.Account;
            switch (result.Status)
            {
                case ExePermissionsHardeningStatus.Hardened:
                    Logger.Info($"Hardened Servy's vault for '{account}': {result.Hardened.Count} files locked down.");
                    return true;
                case ExePermissionsHardeningStatus.Incomplete:
                    // A binary is only extracted by the app that embeds it; each extraction re-applies the hardening.
                    Logger.Info($"Hardened Servy's vault for '{account}': {result.Hardened.Count} files locked down. " +
                        $"Not present yet, hardened once extracted: {string.Join(", ", result.Missing)}.");
                    return true;
                case ExePermissionsHardeningStatus.Skipped:
                    Logger.Info($"Executable permission hardening skipped for '{account}': {result.Reason}.");
                    return true;
                case ExePermissionsHardeningStatus.Failed:
                    Logger.Error($"Executable permission hardening for '{account}' failed on: {string.Join(", ", result.Failed)}. " +
                        "Check file locks and the vault's permissions; the hardening is re-applied the next time the service is installed " +
                        "and on the next elevated start of the desktop app, the Manager or the CLI.");
                    return false;
                default:
                    Logger.Error($"Executable permission hardening for '{account}' was not applied: {result.Reason}.");
                    return false;
            }
        }

        /// <summary>
        /// Logs the outcome of a revocation at the level it calls for.
        /// </summary>
        /// <param name="result">The outcome of one revocation.</param>
        /// <returns><see langword="true"/> for <see cref="ExePermissionsHardeningStatus.Revoked"/>,
        /// <see cref="ExePermissionsHardeningStatus.InUse"/> and <see cref="ExePermissionsHardeningStatus.Skipped"/>.</returns>
        internal static bool ReportRevokeResult(ExePermissionsHardeningResult result)
        {
            var account = result.Account;
            switch (result.Status)
            {
                case ExePermissionsHardeningStatus.Revoked:
                    Logger.Info(result.Revoked.Count == 0
                        ? $"'{account}' held no entry in Servy's vault; nothing to revoke."
                        : $"Revoked the access of '{account}' to Servy's vault: {string.Join(", ", result.Revoked)}.");
                    return true;
                case ExePermissionsHardeningStatus.InUse:
                    Logger.Info(result.Revoked.Count == 0
                        ? $"Kept the access of '{account}' to Servy's vault: {result.Reason}."
                        : $"Kept the access of '{account}' to Servy's vault: {result.Reason}. Revoked its access to: {string.Join(", ", result.Revoked)}.");
                    return true;
                case ExePermissionsHardeningStatus.Skipped:
                    Logger.Info($"Vault access revocation skipped for '{account}': {result.Reason}.");
                    return true;
                case ExePermissionsHardeningStatus.Failed:
                    Logger.Error($"Revoking the access of '{account}' to Servy's vault failed on: {string.Join(", ", result.Failed)}. " +
                        "Its entries on those items are removed on the next elevated start of the desktop app, the Manager or the CLI, " +
                        "except on a link (a reparse point, or a file with more than one hard link) and, in Debug builds, on the build output folder and the binaries in it, " +
                        "where they stay until they are removed by hand.");
                    return false;
                default:
                    Logger.Error($"The access of '{account}' to Servy's vault was not revoked: {result.Reason}.");
                    return false;
            }
        }

        /// <summary>
        /// Determines whether the current process runs elevated.
        /// </summary>
        /// <returns><see langword="true"/> when the process token is in Builtin Administrators.</returns>
        protected virtual bool IsProcessElevated() => SecurityHelper.IsAdministrator();

        /// <summary>
        /// Resolves an account name to its SID through LSA, accepting the relative <c>.\user</c> notation.
        /// </summary>
        /// <param name="account">The account name.</param>
        /// <returns>The account's SID, or <see langword="null"/> when it cannot be resolved.</returns>
        protected virtual SecurityIdentifier? ResolveAccount(string account) => AccountSidResolver.Resolve(account);

        /// <summary>
        /// Determines whether a SID is a direct member of the local Administrators group.
        /// </summary>
        /// <param name="sid">The account's SID.</param>
        /// <returns>
        /// <see langword="true"/> for a direct member; <see langword="false"/> when every member was read and none is
        /// the account or a group that could contain it; <see langword="null"/> when that cannot be decided (the group
        /// holds nested groups, or its members cannot be read).
        /// </returns>
        protected virtual bool? IsAdministratorsMember(SecurityIdentifier sid)
        {
            // The WinNT API binds the group by name, and the built-in group is often renamed as a hardening measure
            string groupName;
            try
            {
                groupName = AdministratorsSid.Translate(typeof(NTAccount)).Value;
                groupName = groupName.Substring(groupName.LastIndexOf('\\') + 1);
            }
            catch (SystemException)
            {
                groupName = "Administrators";
            }

            var buffer = IntPtr.Zero;
            try
            {
                var rc = NetLocalGroupGetMembers(null, groupName, 1, out buffer, MAX_PREFERRED_LENGTH, out var read, out var total, IntPtr.Zero);
                if (rc != 0)
                {
                    Logger.Debug($"NetLocalGroupGetMembers failed for '{groupName}' with error {rc}.");
                    return null;
                }

                var complete = read == total;
                var size = Marshal.SizeOf(typeof(LOCALGROUP_MEMBERS_INFO_1));
                for (var i = 0; i < read; i++)
                {
                    var member = (LOCALGROUP_MEMBERS_INFO_1)Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(LOCALGROUP_MEMBERS_INFO_1))!;
                    if (member.lgrmi1_sid == IntPtr.Zero)
                    {
                        complete = false;
                        continue;
                    }

                    if (new SecurityIdentifier(member.lgrmi1_sid).Equals(sid))
                        return true;

                    // A nested group could contain the account, and it is not expanded
                    if (member.lgrmi1_sidusage == SidTypeGroup || member.lgrmi1_sidusage == SidTypeAlias || member.lgrmi1_sidusage == SidTypeWellKnownGroup)
                        complete = false;
                }

                return complete ? false : (bool?)null;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                    NetApiBufferFree(buffer);
            }
        }

        /// <summary>
        /// Counts the NTFS hard links of a file.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <returns>The link count, or -1 when it cannot be read.</returns>
        protected virtual int GetHardLinkCount(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    return GetFileInformationByHandle(stream.SafeFileHandle, out var info) ? (int)info.NumberOfLinks : -1;
                }
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not read the hard link count of '{path}': {ex.Message}");
                return -1;
            }
        }
    }

    /// <summary>
    /// One file the hardening locks down.
    /// </summary>
    internal sealed class ExePermissionsTarget
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ExePermissionsTarget"/> class.
        /// </summary>
        /// <param name="relativePath">The file's path relative to the vault.</param>
        /// <param name="rights">The rights the target account keeps on the file.</param>
        /// <param name="optional">Whether a missing file is skipped rather than reported as missing.</param>
        public ExePermissionsTarget(string relativePath, FileSystemRights rights, bool optional = false)
        {
            RelativePath = relativePath;
            Rights = rights;
            Optional = optional;
        }

        /// <summary>Gets the file's path relative to the vault.</summary>
        public string RelativePath { get; }

        /// <summary>Gets the rights the target account keeps on the file.</summary>
        public FileSystemRights Rights { get; }

        /// <summary>Gets whether a missing file is skipped rather than reported as missing.</summary>
        public bool Optional { get; }
    }

    /// <summary>
    /// One service account and the services that run under it.
    /// </summary>
    internal sealed class ServiceAccountGroup
    {
        private readonly List<string> _serviceNames = new List<string>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceAccountGroup"/> class.
        /// </summary>
        /// <param name="account">The account, as the first service of the group spells it.</param>
        public ServiceAccountGroup(string account)
        {
            Account = account;
        }

        /// <summary>Gets the account, as the first service of the group spells it.</summary>
        public string Account { get; }

        /// <summary>Gets the names of the services that run under the account, in first-seen order.</summary>
        public IReadOnlyCollection<string> ServiceNames => _serviceNames;

        /// <summary>
        /// Adds a service to the group, unless a service of that name, compared case-insensitively, is already in it.
        /// </summary>
        /// <param name="serviceName">The service name.</param>
        public void Add(string serviceName)
        {
            if (!_serviceNames.Contains(serviceName, StringComparer.OrdinalIgnoreCase))
                _serviceNames.Add(serviceName);
        }
    }
}
