using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Security;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.Core.Helpers
{
    /// <summary>
    /// Provides helper methods for managing and extracting embedded resources
    /// from the assembly, such as the Servy service executable and related files.
    /// </summary>
    public class ResourceHelper
    {
        private const int BufferSize = 81920; // 80 KB buffer size for stream copying

        /// <summary>
        /// The rights that let a principal change a file's content, its timestamps or its ACL, or replace it.
        /// </summary>
        private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData
            | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        private readonly IServiceHelper _serviceHelper;
        private readonly IProcessKiller _processKiller;

        /// <summary>
        /// Gets or sets the base directory where embedded resources are extracted.
        /// Defaults to the application base directory in DEBUG and the ProgramData vault in RELEASE.
        /// </summary>
        public string BaseExtractionDirectory { get; set; } =
#if DEBUG
            AppDomain.CurrentDomain.BaseDirectory;
#else
            AppConfig.ProgramDataPath;
#endif

        /// <summary>
        /// Initializes a new instance of the ResourceHelper class using the specified service helper and process killer.
        /// </summary>
        /// <param name="serviceHelper">The service helper used to access and manage service states. Cannot be null.</param>
        /// <param name="processKiller">The process killer used to terminate processes. Cannot be null.</param>
        public ResourceHelper(
            IServiceHelper serviceHelper,
            IProcessKiller processKiller)
        {
            _serviceHelper = serviceHelper ?? throw new ArgumentNullException(nameof(serviceHelper));
            _processKiller = processKiller ?? throw new ArgumentNullException(nameof(processKiller));
        }

        /// <summary>
        /// Determines from the timestamps alone whether the resource is due for extraction: the file is missing, or the
        /// running executable is newer than it by more than <see cref="AppConfig.ResourceStalenessThresholdMinutes"/>.
        /// Unlike the overload that takes the assembly, it does not compare the content, so it also returns
        /// <see langword="true"/> for a file that <see cref="CopyEmbeddedResourceAsync"/> leaves alone because it is identical
        /// to the embedded resource (#7358).
        /// </summary>
        /// <param name="resourceNamespace">Namespace of the embedded resource.</param>
        /// <param name="fileName">The resource's file name without extension.</param>
        /// <param name="extension">The file extension (e.g., "exe" or "dll").</param>
        /// <param name="subfolder">Optional subfolder within the target directory.</param>
        /// <returns><see langword="true"/> when the timestamps call for a new extraction.</returns>
        /// <remarks>
        /// A caller that stops the Servy services once before replacing several files uses the overload that takes the
        /// assembly, so that an identical file does not stop them.
        /// </remarks>
        internal bool IsExtractionNeeded(string resourceNamespace, string fileName, string extension, string subfolder = null)
            => TryPrepareExtraction(null, resourceNamespace, fileName, extension, subfolder, out _, out _, out _);

        /// <summary>
        /// Determines whether an embedded resource has to be (re)extracted: the file is missing, or it is older than the
        /// running executable by more than <see cref="AppConfig.ResourceStalenessThresholdMinutes"/> AND its content differs
        /// from the embedded resource. A file identical to the resource is never extracted again, whatever the timestamps say.
        /// A file whose timestamps say "keep" is still compared with the embedded resource, and extracted again when it
        /// differs, if a principal other than Administrators and SYSTEM owns it or may write to it (#7530), or if it is a
        /// DLL whose file version is lower than the embedded resource's (#7942).
        /// </summary>
        /// <param name="assembly">The assembly that embeds the resource.</param>
        /// <param name="resourceNamespace">The resource namespace.</param>
        /// <param name="fileName">The file name, without extension.</param>
        /// <param name="extension">The file extension.</param>
        /// <param name="subfolder">Optional subfolder within the target directory.</param>
        /// <returns><see langword="true"/> when the file has to be written.</returns>
        /// <remarks>
        /// Not a pure query: when the existing file is found identical to the embedded resource, its last write time is
        /// set to the host executable's, so that later calls skip the byte comparison (#7367, and #7942 for a DLL whose
        /// timestamps say "keep"). Like the timestamp-only overload, it also creates the extraction directory when it is
        /// missing.
        /// </remarks>
        public bool IsExtractionNeeded(Assembly assembly, string resourceNamespace, string fileName, string extension, string subfolder = null)
            => TryPrepareExtraction(assembly, resourceNamespace, fileName, extension, subfolder, out _, out _, out _);

        /// <summary>
        /// Copies an embedded resource from the assembly to disk.
        /// </summary>
        /// <param name="assembly">The assembly containing the resource.</param>
        /// <param name="resourceNamespace">Namespace of the embedded resource.</param>
        /// <param name="fileName">The filename of the resource without extension.</param>
        /// <param name="extension">The file extension (e.g., "exe" or "dll").</param>
        /// <param name="subfolder">Optional subfolder within the target directory.</param>
        /// <param name="cancellationToken">An optional token to monitor for cancellation requests during execution.</param>
        /// <returns>True if the copy succeeded (or was not needed); otherwise, false.</returns>
        public async Task<bool> CopyEmbeddedResourceAsync(
            Assembly assembly,
            string resourceNamespace,
            string fileName,
            string extension,
            string subfolder = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = null;
            string resourceName = null;

            try
            {
                if (!TryPrepareExtraction(assembly, resourceNamespace, fileName, extension, subfolder, out targetPath, out var targetFileName, out resourceName))
                    return true;

                // ROBUSTNESS: Validate the embedded resource exists BEFORE side-effecting anything.
                // This prevents killing locking processes if the resource is missing.
                Stream resourceStream = assembly.GetManifestResourceStream(resourceName);
                if (resourceStream == null)
                {
                    Logger.Error($"Embedded resource not found: {resourceName}");
                    return false;
                }

                using (resourceStream)
                {
                    // Check cancellation boundary right before process execution checks
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!TerminateBlockingProcesses(extension, targetFileName, targetPath))
                        return false;

                    // Plumb both parameters into the atomic writer loop context cleanly
                    await Helper.WriteFileAtomicAsync(targetPath, (s, t) => resourceStream.CopyToAsync(s, BufferSize, t), cancellationToken);

                    // Rebuild the DACL from policy rather than restoring the old one, which may carry entries that were
                    // never Servy's (#7530); the service accounts get their access back from the vault hardening
                    ApplyVaultFileSecurity(targetPath);
                }

                Logger.Info($"Successfully copied embedded resource '{resourceName}' to '{targetPath}'.");
                return true;
            }
            catch (OperationCanceledException)
            {
                Logger.Info($"Embedded resource copy for '{fileName}' was cancelled by the caller.");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to copy embedded resource '{fileName}'.", ex);
                return false;
            }
        }

        /// <summary>
        /// Copies embedded resources (such as DLLs and EXEs) from the specified assembly to target paths.
        /// </summary>
        /// <param name="assembly">
        /// The <see cref="Assembly"/> that contains the embedded resources.
        /// </param>
        /// <param name="resourceNamespace">
        /// The root namespace under which the resources are embedded.
        /// </param>
        /// <param name="resourceItems">
        /// A list of ResourceItem objects describing the resources to copy, including file names,
        /// extensions, subfolders, and metadata used during copying.
        /// </param>
        /// <param name="stopServices">
        /// If <c>true</c>, running Servy services will be stopped before copying and restarted afterward.
        /// Default is <c>true</c>.
        /// </param>
        /// <param name="cancellationToken">An optional token to monitor for cancellation requests during execution.</param>
        /// <returns>
        /// <c>true</c> if all resources were copied successfully or did not need copying;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method performs the following steps:
        /// </para>
        /// <list type="number">
        ///   <item><description>Determines the target file path for each resource.</description></item>
        ///   <item><description>Checks if the target file already exists and whether it is up to date.</description></item>
        ///   <item><description>Stops running Servy services if <paramref name="stopServices"/> is <c>true</c>.</description></item>
        ///   <item><description>Kills processes using the target file if it is a DLL or EXE.</description></item>
        ///   <item><description>Copies the embedded resource stream to the target path.</description></item>
        ///   <item><description>Restarts previously stopped services.</description></item>
        /// </list>
        /// <para>
        /// If any copy operation fails, the method logs the error and continues with remaining resources,
        /// returning <c>false</c> at the end.
        /// </para>
        /// </remarks>
        public async Task<bool> CopyResources(
            Assembly assembly,
            string resourceNamespace,
            List<ResourceItem> resourceItems,
            bool stopServices = true,
            CancellationToken cancellationToken = default)
        {
            var res = true;
            try
            {
                foreach (var resourceItem in resourceItems)
                {
                    resourceItem.ShouldCopy = TryPrepareExtraction(
                        assembly,
                        resourceNamespace,
                        resourceItem.FileNameWithoutExtension,
                        resourceItem.Extension,
                        resourceItem.Subfolder,
                        out var targetPath,
                        out var targetFileName,
                        out var resourceName);

                    resourceItem.TargetPath = targetPath;
                    resourceItem.TargetFileName = targetFileName;
                    resourceItem.ResourceName = resourceName;

                    // ROBUSTNESS: Pre-flight existence check.
                    // If a resource requires updating but doesn't exist in the assembly payload,
                    // disqualify it immediately. This prevents the system from triggering a global
                    // service stop for a file replacement it cannot fulfill.
                    if (resourceItem.ShouldCopy)
                    {
                        using (var testStream = assembly.GetManifestResourceStream(resourceName))
                        {
                            if (testStream == null)
                            {
                                Logger.Error($"Embedded resource not found: {resourceName}");
                                resourceItem.ShouldCopy = false;
                                res = false; // Mark overall operation as having a failure
                            }
                        }
                    }
                }

                if (resourceItems.All(r => !r.ShouldCopy))
                    return true;

                // Get running services
                var runningServices = stopServices ? _serviceHelper.GetRunningServyServices() : new List<string>();
                if (runningServices.Count > 0)
                    Logger.Info($"Stopping running services before copying resources: {string.Join(", ", runningServices)}");

                try
                {
                    if (stopServices && runningServices.Count > 0)
                        await _serviceHelper.StopServicesAsync(runningServices, cancellationToken);

                    foreach (var resourceItem in resourceItems.Where(r => r.ShouldCopy))
                    {
                        // Enforce early cancellation breaks per file element in the collection pass
                        cancellationToken.ThrowIfCancellationRequested();

                        try
                        {
                            // ROBUSTNESS: Validate the embedded resource stream is physically accessible
                            // BEFORE executing any destructive process termination logic.
                            Stream resourceStream = assembly.GetManifestResourceStream(resourceItem.ResourceName);
                            if (resourceStream == null)
                            {
                                Logger.Error($"Embedded resource not found during copy phase: {resourceItem.ResourceName}");
                                res = false;
                                continue;
                            }

                            using (resourceStream)
                            {
                                // Safe to terminate locking processes because the payload bytes are guaranteed ready
                                if (!TerminateBlockingProcesses(resourceItem.Extension, resourceItem.TargetFileName, resourceItem.TargetPath, skipDll: true))
                                {
                                    res = false;
                                    continue;
                                }

                                await Helper.WriteFileAtomicAsync(resourceItem.TargetPath, (s, t) => resourceStream.CopyToAsync(s, BufferSize, t), cancellationToken);

                                // Rebuild the DACL from policy rather than restoring the old one (#7530)
                                ApplyVaultFileSecurity(resourceItem.TargetPath);

                                Logger.Info($"Successfully copied embedded resource '{resourceItem.ResourceName}' to '{resourceItem.TargetPath}'.");
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Error($"Failed to copy embedded resource '{resourceItem.ResourceName}' to '{resourceItem.TargetPath}'.", ex);
                            res = false;
                        }
                    }
                }
                finally
                {
                    if (stopServices && runningServices.Count > 0)
                    {
                        try
                        {
                            Logger.Info($"Starting stopped services after copying resources: {string.Join(", ", runningServices)}");
                            await _serviceHelper.StartServicesAsync(runningServices, CancellationToken.None);
                        }
                        catch (Exception startEx)
                        {
                            // Log restart failure as a distinct error
                            Logger.Error(
                                $"Target resources were processed, but {runningServices.Count} previously-running services failed to restart.",
                                startEx);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                Logger.Info($"Embedded resources copy was cancelled by the caller.");
                res = false;
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to copy embedded resources.", ex);
                res = false;
            }

            return res;
        }

        /// <summary>
        /// Retrieves the last write time of the host process executable.
        /// </summary>
        /// <returns>
        /// The <see cref="DateTime"/> (UTC) when the host process (.exe) was last modified,
        /// or <see cref="DateTime.MinValue"/> if the file cannot be accessed. The sentinel
        /// value causes <c>TryPrepareExtraction</c> to leave any existing extraction untouched
        /// when the timestamp probe fails.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method uses the main module of the current process as a proxy for the
        /// "deployment timestamp." This is an acceptable proxy in the current single-exe
        /// distribution model of Servy, as it represents the last time the application
        /// artifacts were updated on the host machine.
        /// </para>
        /// <para>
        /// Note: If resources are moved to a separate library assembly in the future,
        /// this method should be updated to query that specific assembly's file path
        /// to ensure accurate re-extraction logic.
        /// </para>
        /// </remarks>
        public DateTime GetHostProcessLastWriteTimeUtc()
        {
            // 1. Primary probe via Process.MainModule
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    var exePath = process.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    {
                        return File.GetLastWriteTimeUtc(exePath);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Info($"{nameof(GetHostProcessLastWriteTimeUtc)}: MainModule.FileName access threw, falling back to AppDomain probe.", ex);
            }

            // 2. AppDomain fallback (runs for BOTH the exception and the silent-null path)
            try
            {
                var exeName = AppDomain.CurrentDomain.FriendlyName;
                string[] candidates =
                {
                    Path.Combine(AppContext.BaseDirectory, exeName),
                    Path.Combine(AppContext.BaseDirectory, exeName + ".exe"),
                    Path.Combine(AppContext.BaseDirectory, exeName + ".dll"),
                };
                foreach (var path in candidates)
                {
                    if (File.Exists(path))
                        return File.GetLastWriteTimeUtc(path);
                }
            }
            catch (Exception innerEx)
            {
                Logger.Warn($"{nameof(GetHostProcessLastWriteTimeUtc)}: both MainModule and AppDomain probes failed.", innerEx);
            }

            return DateTime.MinValue;
        }

        #region Shared Internal Logic

        /// <summary>
        /// Gives a newly written file the vault's own security descriptor instead of the one the replaced file had:
        /// inheritance is broken, the DACL holds Full Control for <c>BUILTIN\Administrators</c> and <c>SYSTEM</c> only
        /// (and for the current user when the process is not elevated, as <see cref="SecurityHelper.ApplySecurityRules"/>
        /// does for the vault itself), and an elevated process makes <c>BUILTIN\Administrators</c> the owner (#7530).
        /// </summary>
        /// <param name="filePath">The file that was just written.</param>
        /// <remarks>
        /// The service accounts lose the Read &amp; Execute grant the replaced file carried. The caller re-applies it right
        /// after the extraction pass, for every account found in the database, through
        /// <see cref="ServyExePermissionsHardener.SecureVaultAsync"/>; in Debug builds that includes the files extracted to
        /// the build output folder (#8378).
        /// </remarks>
        private static void ApplyVaultFileSecurity(string filePath)
        {
            try
            {
                var fileInfo = new FileInfo(filePath);
                var security = fileInfo.GetAccessControl();

                SecurityIdentifier currentUserSid;
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    currentUserSid = identity.User;
                }

                SecurityHelper.ApplySecurityRules(security, currentUserSid, breakInheritance: true);

                if (SecurityHelper.IsAdministrator())
                    security.SetOwner(AdministratorsSid);

                fileInfo.SetAccessControl(security);
                Logger.Debug($"Applied the vault's security descriptor to '{filePath}'.");
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to apply the vault's security descriptor to '{filePath}'.", ex);
            }
        }

        /// <summary>
        /// Determines whether a principal other than <c>BUILTIN\Administrators</c> and <c>SYSTEM</c> owns a file or is
        /// granted a right that changes its content, its timestamps or its ACL, so that its timestamps cannot be trusted
        /// to stand for its content (#7530).
        /// </summary>
        /// <param name="filePath">The existing file.</param>
        /// <returns><see langword="true"/> when another principal owns the file or may write to it, or when its owner and
        /// ACL cannot be read.</returns>
        internal static bool IsWritableByOthers(string filePath)
        {
            try
            {
                var security = new FileInfo(filePath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);

                if (!SecurityHelper.IsAdministrativePrincipal(security.GetOwner(typeof(SecurityIdentifier))))
                    return true;

                foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (rule.AccessControlType == AccessControlType.Allow
                        && (rule.FileSystemRights & WriteRights) != 0
                        && !SecurityHelper.IsAdministrativePrincipal(rule.IdentityReference))
                        return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not read the owner and ACL of '{filePath}', so it is treated as writable by others: {ex.Message}");
                return true;
            }
        }

        /// <summary>
        /// Resolves output paths, creates necessary directories, and determines if a resource extraction is required: based on
        /// timestamps, and, when <paramref name="assembly"/> is given, never for a file identical to the embedded resource,
        /// and always for a DLL whose file version is lower than the embedded resource's, whatever the timestamps say (#7942).
        /// </summary>
        /// <param name="assembly">The assembly that embeds the resource, used to compare the existing file with it; or
        /// <see langword="null"/> to decide from the timestamps alone.</param>
        /// <param name="resourceNamespace">The namespace where the resource is located within the assembly.</param>
        /// <param name="fileName">The base name of the file to extract (without extension).</param>
        /// <param name="extension">The file extension (e.g., "exe", "dll").</param>
        /// <param name="subfolder">Optional subfolder within the target directory.</param>
        /// <param name="targetPath">Output parameter containing the full destination path on disk.</param>
        /// <param name="targetFileName">Output parameter containing the combined filename and extension.</param>
        /// <param name="resourceName">Output parameter containing the full manifest resource name used for extraction.</param>
        /// <returns>True if the resource needs to be copied; false if the existing file is up to date.</returns>
        private bool TryPrepareExtraction(
            Assembly assembly,
            string resourceNamespace,
            string fileName,
            string extension,
            string subfolder,
            out string targetPath,
            out string targetFileName,
            out string resourceName)
        {
            targetFileName = fileName + "." + extension;

            // Use the explicit extraction root instead of assembly-relative logic
            targetPath = string.IsNullOrEmpty(subfolder)
                            ? Path.Combine(BaseExtractionDirectory, targetFileName)
                            : Path.Combine(BaseExtractionDirectory, subfolder, targetFileName);

            var targetPathDir = Path.GetDirectoryName(targetPath);

            if (string.IsNullOrWhiteSpace(targetPathDir))
            {
                throw new IOException($"Could not resolve parent directory for extraction: {targetPath}");
            }

            Directory.CreateDirectory(targetPathDir);

            resourceName = string.IsNullOrEmpty(subfolder)
                ? $"{resourceNamespace}.{fileName}.{extension}"
                : $"{resourceNamespace}.{subfolder.Replace(Path.DirectorySeparatorChar, '.')}.{fileName}.{extension}";

            if (File.Exists(targetPath))
            {
                DateTime existingFileTime = File.GetLastWriteTimeUtc(targetPath);
                DateTime hostExeWriteTime = GetHostProcessLastWriteTimeUtc();

                if (hostExeWriteTime == DateTime.MinValue)
                {
                    Logger.Warn("Last write time of the host process executable is equal to DateTime.MinValue, "
                        + $"resource re-extraction will be skipped this session until the existing file '{fileName}' is removed.");
                    return false;
                }

                Logger.Debug($"Existing file '{targetPath}' last write time: {existingFileTime.ToLocalTime():G}");
                Logger.Debug($"Host executable (deployment proxy) for '{resourceName}' last write time: {hostExeWriteTime.ToLocalTime():G}");

                // Only copy if the host executable (deployment proxy) is newer by more than AppConfig.ResourceStalenessThresholdMinutes
                bool shouldCopy = hostExeWriteTime > existingFileTime.AddMinutes(AppConfig.ResourceStalenessThresholdMinutes);

                if (!shouldCopy)
                {
                    if (hostExeWriteTime > existingFileTime)
                    {
                        Logger.Debug($"Embedded resource '{resourceName}' is newer, but within the {AppConfig.ResourceStalenessThresholdMinutes}-minute delta. Skipping copy.");
                    }
                    else if (existingFileTime > hostExeWriteTime.AddMinutes(AppConfig.ResourceStalenessThresholdMinutes))
                    {
                        Logger.Warn($"Extracted resource '{targetFileName}' ({existingFileTime.ToLocalTime():G}) is newer than host executable ({hostExeWriteTime.ToLocalTime():G}). Potential version downgrade detected; existing file will be retained.");
                    }
                }

                // The timestamps say "copy", but they only stand in for "a different build". Installed and extracted
                // times can disagree for reasons unrelated to the content (an installer that stamps files in the build
                // machine's local time puts them hours in the future on a machine in another time zone), and every
                // extraction stops all Servy services. So an identical file is never written again (#7358).
                if (shouldCopy && assembly != null && IsSameAsEmbeddedResource(assembly, resourceName, targetPath))
                {
                    // Identical: record that, so the next start does not compare the whole file again
                    try { File.SetLastWriteTimeUtc(targetPath, hostExeWriteTime); }
                    catch (Exception ex) { Logger.Debug($"Could not update the write time of '{targetPath}': {ex.Message}"); }

                    Logger.Debug($"Existing file '{targetPath}' is identical to the embedded resource '{resourceName}'. Skipping copy.");
                    return false;
                }

                // A DLL's write time says nothing about its version: a copied DLL keeps the time of its source and an
                // extracted one gets the time of the extraction, so an outdated DLL put in the vault after the running
                // build was made looks up to date, or even like a downgrade to keep. Its file version decides instead: an
                // older one is replaced, a newer one is still kept. An identical DLL takes the host executable's time, so
                // the next start skips the comparison (#7942).
                if (!shouldCopy && assembly != null && extension.Equals("dll", StringComparison.OrdinalIgnoreCase) && existingFileTime != hostExeWriteTime)
                {
                    if (IsSameAsEmbeddedResource(assembly, resourceName, targetPath))
                    {
                        try { File.SetLastWriteTimeUtc(targetPath, hostExeWriteTime); }
                        catch (Exception ex) { Logger.Debug($"Could not update the write time of '{targetPath}': {ex.Message}"); }
                    }
                    else if (IsOlderVersionThanEmbeddedResource(assembly, resourceName, targetPath))
                    {
                        Logger.Warn($"Existing file '{targetPath}' has a lower file version than the embedded resource '{resourceName}'. It will be replaced.");
                        return true;
                    }
                }

                // The timestamps only stand for the content while nobody else can write the file or set its times. A
                // healthy vault file costs one owner and ACL read here and no comparison; only a file another principal
                // owns or may write to is compared with the embedded resource, and replaced when it differs (#7530).
                if (!shouldCopy && assembly != null && IsWritableByOthers(targetPath) && !IsSameAsEmbeddedResource(assembly, resourceName, targetPath))
                {
                    Logger.Warn($"Existing file '{targetPath}' is owned or writable by a principal other than Administrators and SYSTEM and differs from the embedded resource '{resourceName}'. It will be replaced.");
                    return true;
                }

                return shouldCopy;
            }

            return true;
        }

        /// <summary>
        /// Compares a file with an embedded resource, byte for byte.
        /// </summary>
        /// <param name="assembly">The assembly that embeds the resource.</param>
        /// <param name="resourceName">The full resource name.</param>
        /// <param name="filePath">The file to compare.</param>
        /// <returns><see langword="true"/> only when both exist and are identical; any failure counts as different.</returns>
        private static bool IsSameAsEmbeddedResource(Assembly assembly, string resourceName, string filePath)
        {
            try
            {
                using (var resource = assembly.GetManifestResourceStream(resourceName))
                {
                    if (resource == null)
                        return false;

                    using (var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (resource.CanSeek && file.Length != resource.Length)
                            return false;

                        var a = new byte[81920];
                        var b = new byte[81920];
                        while (true)
                        {
                            var read = ReadFull(resource, a);
                            if (ReadFull(file, b) != read)
                                return false;
                            if (read == 0)
                                return true;
                            for (var i = 0; i < read; i++)
                            {
                                if (a[i] != b[i])
                                    return false;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not compare '{filePath}' with the embedded resource '{resourceName}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Reads until the buffer is full or the stream ends.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <param name="buffer">The buffer.</param>
        /// <returns>The number of bytes read.</returns>
        private static int ReadFull(Stream stream, byte[] buffer)
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                    break;
                total += read;
            }
            return total;
        }

        /// <summary>
        /// Determines whether a file's version is lower than the version of an embedded resource, both read from their
        /// version resource (<see cref="FileVersionInfo"/>).
        /// </summary>
        /// <param name="assembly">The assembly that embeds the resource.</param>
        /// <param name="resourceName">The full resource name.</param>
        /// <param name="filePath">The existing file.</param>
        /// <returns><see langword="true"/> only when both versions can be read and the file's is the lower one; a missing
        /// resource, a file or resource without a version, or any failure counts as not older.</returns>
        /// <remarks>
        /// <see cref="FileVersionInfo"/> reads from a path only, so the resource is written to a temporary file that is
        /// deleted afterwards.
        /// </remarks>
        private static bool IsOlderVersionThanEmbeddedResource(Assembly assembly, string resourceName, string filePath)
        {
            string probePath = null;
            try
            {
                var existingVersion = GetFileVersion(filePath);
                if (existingVersion == null)
                    return false;

                using (var resource = assembly.GetManifestResourceStream(resourceName))
                {
                    if (resource == null)
                        return false;

                    probePath = Path.GetTempFileName();
                    using (var probe = new FileStream(probePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        resource.CopyTo(probe, BufferSize);
                    }
                }

                var embeddedVersion = GetFileVersion(probePath);
                return embeddedVersion != null && existingVersion < embeddedVersion;
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not compare the version of '{filePath}' with the embedded resource '{resourceName}': {ex.Message}");
                return false;
            }
            finally
            {
                if (probePath != null)
                {
                    try { File.Delete(probePath); }
                    catch (Exception ex) { Logger.Debug($"Could not delete the temporary file '{probePath}': {ex.Message}"); }
                }
            }
        }

        /// <summary>
        /// Reads the file version from a file's version resource.
        /// </summary>
        /// <param name="filePath">The file.</param>
        /// <returns>The file version, or <see langword="null"/> when the file has no version resource or its version is
        /// 0.0.0.0.</returns>
        private static Version GetFileVersion(string filePath)
        {
            var info = FileVersionInfo.GetVersionInfo(filePath);
            var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
            return version == new Version(0, 0, 0, 0) ? null : version;
        }

        /// <summary>
        /// Probes whether a file is currently locked by another process by attempting an exclusive write open.
        /// </summary>
        /// <param name="filePath">The full path of the file to test.</param>
        /// <returns>True if the file exists and is locked by another process; false otherwise.</returns>
        internal static bool IsFileLocked(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return false; // Successfully acquired exclusive handle; file is not locked
                }
            }
            catch (IOException)
            {
                return true; // File handle collision or lock detected
            }
            catch (UnauthorizedAccessException)
            {
                return true; // File locked or permission restricted
            }
            catch (Exception ex)
            {
                Logger.Debug($"Unexpected exception while testing file lock for '{filePath}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Evaluates the file extension type and attempts to safely terminate any processes holding locks on the target file.
        /// </summary>
        /// <param name="extension">The file extension used to determine the termination strategy(e.g., "exe", "dll").</param>
        /// <param name="targetFileName">The name of the file to search for in the process list.</param>
        /// <param name="targetPath">The full path to the file to check for active file handles.</param>
        /// <param name="skipDll">If true, skips termination of processes using the file if it's a DLL. This is used when multiple resources are being copied to avoid redundant process termination attempts.</param>
        /// <returns>True if all blocking processes were terminated or none were found; false if termination failed.</returns>
        internal bool TerminateBlockingProcesses(string extension, string targetFileName, string targetPath, bool skipDll = false)
        {
            var isExe = extension.Equals("exe", StringComparison.OrdinalIgnoreCase);
            var isDll = extension.Equals("dll", StringComparison.OrdinalIgnoreCase);

            if (isExe && !_processKiller.KillProcessTreeAndParents(targetFileName))
                return false;

            if ((isExe || (isDll && !skipDll)) && IsFileLocked(targetPath) && !_processKiller.KillProcessesUsingFile(targetPath))
                return false;

            return true;
        }

        /// <summary>
        /// Deletes the Sysinternals Handle executables (<see cref="AppConfig.LegacyHandleExeFileNames"/>) that earlier
        /// versions extracted to the ProgramData vault. File locks are found through the Windows Restart Manager now,
        /// so a copy left behind would only be an unused binary nobody updates any more.
        /// </summary>
        /// <param name="directory">The folder to clean. Defaults to <see cref="AppConfig.ProgramDataPath"/>, the vault.</param>
        /// <returns><see langword="true"/> when none of the files is left in the folder; a file that cannot be deleted is
        /// logged and makes the result <see langword="false"/>, without failing the extraction.</returns>
        public bool DeleteLegacyHandleExecutables(string directory = null)
        {
            var folder = string.IsNullOrWhiteSpace(directory) ? AppConfig.ProgramDataPath : directory;
            bool allGone = true;

            foreach (var fileName in AppConfig.LegacyHandleExeFileNames)
            {
                var path = Path.Combine(folder, fileName);
                try
                {
                    if (!File.Exists(path))
                        continue;

                    File.Delete(path);
                    Logger.Info($"Deleted '{path}': Servy no longer uses the Sysinternals Handle executable.");
                }
                catch (Exception ex)
                {
                    allGone = false;
                    Logger.Warn($"Failed to delete the legacy Sysinternals Handle executable '{path}'.", ex);
                }
            }

            return allGone;
        }

        #endregion
    }
}
