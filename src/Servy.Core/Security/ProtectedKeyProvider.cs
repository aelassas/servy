using Microsoft.Win32;
using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Servy.Core.Security
{
    /// <summary>
    /// Provides secure storage and retrieval of an AES encryption key and IV using Windows DPAPI.
    /// Each instance manages its own key and IV file paths, utilizing in-memory caching to optimize
    /// performance and minimize DPAPI/Disk I/O roundtrips.
    /// </summary>
    public class ProtectedKeyProvider : SecureDisposable, IProtectedKeyProvider
    {
        #region Security & Synchronization Settings

        /// <summary>
        /// The protection scope used for DPAPI operations.
        /// <see cref="DataProtectionScope.LocalMachine"/> is used so that every process that reads the keys can
        /// unprotect them whatever account it runs under: the Servy host service runs as Local System, the
        /// desktop apps and the CLI as an elevated administrator.
        /// </summary>
        private static readonly DataProtectionScope ProtectionScope = DataProtectionScope.LocalMachine;

        /// <summary>
        /// Caches the machine-unique entropy to optimize performance and ensure thread-safe initialization.
        /// </summary>
        /// <remarks>
        /// The factory may run more than once under concurrent first access and only the published value is
        /// shared. Caching this value avoids redundant registry I/O operations and string-to-byte conversions
        /// during subsequent calls to <see cref="GetKey"/> or <see cref="GetIV"/>.
        /// </remarks>
        private static readonly Lazy<byte[]> MachineEntropy = new Lazy<byte[]>(() => GetMachineEntropy(ReadMachineGuid), LazyThreadSafetyMode.PublicationOnly);

        /// <summary>
        /// Tracks consecutive migration failures per file path to escalate visibility on persistent issues.
        /// </summary>
        private static readonly ConcurrentDictionary<string, int> MigrationFailureCounts = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The suffix appended to a key or IV file path to name the lock file <see cref="RunUnderLock"/> holds open
        /// while it generates or migrates that file.
        /// </summary>
        private const string LockFileSuffix = ".lock";

        /// <summary>
        /// The English label of the encryption key, used in log and Event Log entries.
        /// </summary>
        private const string EncryptionKeyName = "encryption key";

        /// <summary>
        /// The English label of the encryption IV, used in log and Event Log entries.
        /// </summary>
        private const string EncryptionIvName = "encryption IV";

        /// <summary>
        /// The pause, in milliseconds, between two attempts to open a lock file that another process or thread holds.
        /// </summary>
        private const int LockRetryDelayMs = 50;

        /// <summary>
        /// The <see cref="Exception.Data"/> key under which <see cref="RunUnderLock"/> marks the exceptions it throws
        /// when the cross-process lock cannot be taken, so that <see cref="IsLockFailure"/> can tell them apart from a
        /// <see cref="System.Security.SecurityException"/> raised by any other step of key loading.
        /// </summary>
        private const string LockFailureDataKey = "Servy.KeyLockFailure";

        #endregion

        #region Private Fields

        private readonly string _keyFilePath;
        private readonly string _ivFilePath;

        // In-memory cache for unprotected materials
        private byte[] _cachedKey;
        private byte[] _cachedIv;
        private readonly object _cacheLock = new object();

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ProtectedKeyProvider"/> class.
        /// </summary>
        /// <param name="keyFilePath">The file path to store the protected AES key.</param>
        /// <param name="ivFilePath">The file path to store the protected AES IV.</param>
        /// <exception cref="ArgumentException">Thrown if paths are invalid or identical.</exception>
        public ProtectedKeyProvider(string keyFilePath, string ivFilePath)
        {
            if (string.IsNullOrWhiteSpace(keyFilePath))
                throw new ArgumentException("Key file path cannot be null or empty", nameof(keyFilePath));
            if (string.IsNullOrWhiteSpace(ivFilePath))
                throw new ArgumentException("IV file path cannot be null or empty", nameof(ivFilePath));

            _keyFilePath = Path.GetFullPath(keyFilePath);
            _ivFilePath = Path.GetFullPath(ivFilePath);

            if (string.Equals(_keyFilePath, _ivFilePath, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Key and IV must use different file paths");
        }

        #endregion

        #region IProtectedKeyProvider Implementation

        /// <inheritdoc />
        public byte[] GetKey()
        {
            ThrowIfDisposed();
            return GetCachedOrGenerate(ref _cachedKey, _keyFilePath, AppConfig.AesKeySizeBytes, EncryptionKeyName);
        }

        /// <inheritdoc />
        public byte[] GetIV()
        {
            ThrowIfDisposed();
            return GetCachedOrGenerate(ref _cachedIv, _ivFilePath, AppConfig.AesIvSizeBytes, EncryptionIvName);
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Safely retrieves the key from the cache or generates it, ensuring thread-safety
        /// and preventing callers from mutating the internal cache via array cloning.
        /// </summary>
        /// <param name="cacheField">A reference to the backing field (e.g., _cachedKey or _cachedIv).</param>
        /// <param name="path">The filesystem path to the protected file.</param>
        /// <param name="length">The expected length of the key material.</param>
        /// <param name="materialName">A label for the material.</param>
        /// <returns>A clone of the decrypted key material.</returns>
        private byte[] GetCachedOrGenerate(ref byte[] cacheField, string path, int length, string materialName)
        {
            lock (_cacheLock)
            {
                // 1. FAST-PATH: Synchronized Read
                // We must hold the lock even for the fast-path read to prevent a TOCTOU race
                // condition with InvalidateCache, which explicitly calls Array.Clear
                // on the backing array. If we read outside the lock, we risk cloning a zeroed array.
                if (cacheField != null)
                {
                    return (byte[])cacheField.Clone();
                }

                // 2. GENERATE: Materialize and cache the keys.
                // GetOrGenerate handles its own legacy-entropy migration; it never replaces an existing key file.
                byte[] decrypted = GetOrGenerate(path, length, materialName);

                // Take ownership of the buffer instead of copying it, so no un-zeroed
                // intermediate is abandoned between GetOrGenerate and the cache.
                cacheField = decrypted;

                return (byte[])cacheField.Clone();
            }
        }

        /// <summary>
        /// Explicitly invalidates only the in-memory cache slot corresponding to the specified path.
        /// </summary>
        /// <param name="path">The full filesystem path of the material that was written.</param>
        private void InvalidateCacheForPath(string path)
        {
            lock (_cacheLock)
            {
                if (string.Equals(path, _keyFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cachedKey != null)
                    {
                        Array.Clear(_cachedKey, 0, _cachedKey.Length);
                        _cachedKey = null;
                    }
                }
                else if (string.Equals(path, _ivFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cachedIv != null)
                    {
                        Array.Clear(_cachedIv, 0, _cachedIv.Length);
                        _cachedIv = null;
                    }
                }
            }
        }

        /// <summary>
        /// Explicitly invalidates all in-memory caches and zeroes out the backing arrays.
        /// </summary>
        private void InvalidateCache()
        {
            lock (_cacheLock)
            {
                InvalidateCacheForPath(_keyFilePath);
                InvalidateCacheForPath(_ivFilePath);
            }
        }

        /// <summary>
        /// Retrieves a machine-unique entropy value for use as an additional protection layer in DPAPI operations.
        /// </summary>
        /// <param name="readMachineGuid">
        /// Reads the <c>MachineGuid</c> value; <see cref="MachineEntropy"/> passes <see cref="ReadMachineGuid"/>, and a test
        /// passes a reader that returns a value or throws, so the fallback and the access-denied arm run without the registry.
        /// </param>
        /// <returns>
        /// A byte array derived from the Windows <c>MachineGuid</c>, or from the local <see cref="Environment.MachineName"/>
        /// as a fallback when the value is missing or blank.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method implements a dynamic entropy strategy to mitigate the risk of hardcoded secrets in the binary.
        /// By utilizing the <c>MachineGuid</c> located at <c>HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography</c>,
        /// the resulting entropy is unique to the specific OS installation.
        /// </para>
        /// <para>
        /// This ensures that even if an attacker gains access to the encrypted data and the application source code,
        /// they cannot decrypt the material on a different machine, effectively making the protected files non-portable.
        /// </para>
        /// <para>
        /// A value that the registry refuses to read is not treated as missing: falling back to
        /// <see cref="Environment.MachineName"/> there would bind a newly generated key to predictable entropy, which
        /// could no longer be unprotected once the registry permissions are fixed (#8493).
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <paramref name="readMachineGuid"/> throws a <see cref="System.Security.SecurityException"/> or an
        /// <see cref="UnauthorizedAccessException"/>; the message names <c>HKLM\SOFTWARE\Microsoft\Cryptography</c> and the
        /// reason, and the original exception is the <see cref="Exception.InnerException"/>.
        /// </exception>
        internal static byte[] GetMachineEntropy(Func<string> readMachineGuid)
        {
            string guid;
            try
            {
                guid = readMachineGuid();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
            {
                // Fail fast with the real cause instead of falling back to MachineName (#8493)
                var failure = NativeMethodsHelpers.WithEnglishLogMessage(
                    new InvalidOperationException(string.Format(Strings.Msg_MachineGuidUnreadable, ex.Message), ex),
                    nameof(Strings.Msg_MachineGuidUnreadable), ex.Message);
                Logger.Error(failure.Data[NativeMethodsHelpers.LogMessageDataKey] as string, ex);
                throw failure;
            }

            if (!string.IsNullOrWhiteSpace(guid))
            {
                return Encoding.UTF8.GetBytes(guid);
            }

            // Log a loud error when the fallback is triggered.
            // MachineName is highly predictable, making this a significant degradation of the entropy layer.
            Logger.Error("CRITICAL SECURITY DEGRADATION: 'MachineGuid' registry key is missing or blank. " +
                         "Falling back to predictable Environment.MachineName for DPAPI entropy. " +
                         "This reduces protection against offline attacks.");

            return Encoding.UTF8.GetBytes(Environment.MachineName);
        }

        /// <summary>
        /// Reads the <c>MachineGuid</c> value under <c>HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography</c> from the
        /// 64-bit registry view.
        /// </summary>
        /// <returns>The value as a string, or <see langword="null"/> when the key or the value is missing or not a string.</returns>
        /// <exception cref="System.Security.SecurityException">Thrown when the registry permissions deny reading the key.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the registry permissions deny reading the value.</exception>
        [ExcludeFromCodeCoverage]
        private static string ReadMachineGuid()
        {
            // ROBUSTNESS: Force the 64-bit registry view to prevent WoW64 redirection.
            // On 64-bit Windows, the Cryptography key is not present in the WoW6432Node,
            // which previously caused 32-bit callers to silently fall back to MachineName.
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
            {
                return key?.GetValue("MachineGuid") as string;
            }
        }

        /// <summary>
        /// Safely executes an action delegate while holding an exclusive lock file next to a specific filesystem path.
        /// Ensures synchronization between Session 0 System processes and Interactive user instances.
        /// </summary>
        /// <param name="path">The full filesystem path of the protected file; the lock file is <paramref name="path"/> followed by <see cref="LockFileSuffix"/>.</param>
        /// <param name="action">The work to run while the lock is held.</param>
        /// <remarks>
        /// <para>
        /// The lock is a file opened with <see cref="FileShare.None"/> in the directory that holds the key files, after that
        /// directory has been secured with <see cref="SecurityHelper.CreateSecureDirectory"/> exactly as
        /// <see cref="SaveProtected"/> secures it. A principal the key directory does not admit can neither create nor open
        /// the lock file, so, unlike a name in the <c>Global\</c> kernel object namespace, the lock cannot be taken first
        /// by a standard user (#8209). An unelevated run gets the same directory policy as its key files: the directory
        /// also admits the current user.
        /// </para>
        /// <para>
        /// The lock file is left in place when the lock is released. Windows closes the handle of a process that exits
        /// while holding it, so a crashed holder never leaves the lock taken, and an existing lock file is simply opened again.
        /// </para>
        /// </remarks>
        /// <exception cref="System.Security.SecurityException">Thrown when the key directory cannot be secured or the lock file cannot be created or opened; marked by <see cref="MarkLockFailure{TException}"/>.</exception>
        /// <exception cref="TimeoutException">Thrown when the lock is not acquired within <see cref="AppConfig.KeyProviderMutexTimeoutSeconds"/>; marked by <see cref="MarkLockFailure{TException}"/>.</exception>
        private void RunUnderLock(string path, Action action)
        {
            var directory = Path.GetDirectoryName(path);
            var lockPath = path + LockFileSuffix;
            var timeout = TimeSpan.FromSeconds(AppConfig.KeyProviderMutexTimeoutSeconds);
            var waited = Stopwatch.StartNew();

            FileStream lockFile = null;
            try
            {
                // The lock lives in the key directory, so that directory must exist and be secured before the lock is taken
                if (!string.IsNullOrEmpty(directory))
                {
                    SecurityHelper.CreateSecureDirectory(directory, breakInheritance: !IsChildOfVaultRoot(directory));
                }

                while (lockFile == null)
                {
                    try
                    {
                        lockFile = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    }
                    catch (IOException ex) when (IsSharingViolation(ex) && waited.Elapsed < timeout)
                    {
                        // Another Servy process or thread holds the lock: wait for it to close its handle.
                        Thread.Sleep(LockRetryDelayMs);
                    }
                }
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                throw MarkLockFailure(new TimeoutException($"Timed out waiting for cross-process lock on {path}", ex));
            }
            catch (Exception ex)
            {
                // Fail fast: the key file must never be written outside the cross-process lock,
                // as doing so risks two processes generating conflicting keys.
                Logger.Error($"CRITICAL: Failed to open the cross-process lock file '{lockPath}'. Cross-process execution aborted.", ex);
                throw MarkLockFailure(new System.Security.SecurityException($"Could not establish cross-session lock boundary: {ex.Message}", ex));
            }

            using (lockFile)
            {
                action();
            }
        }

        /// <summary>
        /// Determines whether an <see cref="IOException"/> reports that another handle holds the file open
        /// in a way that excludes this one.
        /// </summary>
        /// <param name="ex">The exception thrown while opening the lock file.</param>
        /// <returns>
        /// <see langword="true"/> for <c>ERROR_SHARING_VIOLATION</c> (32) and <c>ERROR_LOCK_VIOLATION</c> (33);
        /// otherwise <see langword="false"/>.
        /// </returns>
        private static bool IsSharingViolation(IOException ex)
        {
            int error = ex.HResult & 0xFFFF;
            return error == 32 || error == 33;
        }

        /// <summary>
        /// Marks an exception as a failure to take the cross-process lock, by setting <see cref="LockFailureDataKey"/>
        /// in its <see cref="Exception.Data"/>.
        /// </summary>
        /// <typeparam name="TException">The type of the exception.</typeparam>
        /// <param name="exception">The exception <see cref="RunUnderLock"/> is about to throw.</param>
        /// <returns><paramref name="exception"/>, so that the caller can throw it in the same statement.</returns>
        internal static TException MarkLockFailure<TException>(TException exception)
            where TException : Exception
        {
            exception.Data[LockFailureDataKey] = true;
            return exception;
        }

        /// <summary>
        /// Determines whether an exception reports that the cross-process lock could not be taken, as opposed to a
        /// <see cref="System.Security.SecurityException"/> or <see cref="TimeoutException"/> raised by another step of
        /// key loading, such as the work that runs while the lock is held.
        /// </summary>
        /// <param name="ex">The exception caught while the key material was loaded or generated.</param>
        /// <returns>
        /// <see langword="true"/> for a <see cref="TimeoutException"/> or <see cref="System.Security.SecurityException"/>
        /// that <see cref="MarkLockFailure{TException}"/> marked; otherwise <see langword="false"/>.
        /// </returns>
        internal static bool IsLockFailure(Exception ex)
        {
            return (ex is TimeoutException || ex is System.Security.SecurityException) && ex.Data.Contains(LockFailureDataKey);
        }

        /// <summary>
        /// Retrieves the protected bytes from the specified file path, or generates new ones if the file is missing.
        /// Supports backward compatibility by falling back to no-entropy decryption.
        /// </summary>
        /// <param name="path">The full filesystem path where the protected data is stored.</param>
        /// <param name="length">The number of random bytes to generate if the file is missing.</param>
        /// <param name="materialName">A label for the material.</param>
        /// <returns>
        /// A decrypted byte array containing the raw keying material.
        /// </returns>
        /// <remarks>
        /// This method implements a process-safe Double-Check Locking pattern using an exclusive lock file
        /// to prevent multiple concurrent Servy executables from generating conflicting cryptographic keys.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the data cannot be unprotected. This usually occurs if the file was created
        /// on a different machine or under a different security context that DPAPI cannot resolve. Also thrown when the
        /// cross-process lock cannot be taken, and, with the message of <see cref="GetMachineEntropy"/>, when the
        /// <c>MachineGuid</c> registry value cannot be read.
        /// </exception>
        private byte[] GetOrGenerate(string path, int length, string materialName)
        {
            byte[] encrypted = null;
            try
            {
                // Double-check locking pattern to ensure only one process or thread generates the file
                if (!File.Exists(path))
                {
                    byte[] generatedData = null;
                    RunUnderLock(path, () =>
                    {
                        if (!File.Exists(path))
                        {
                            generatedData = GenerateRandomBytes(length);
                            SaveProtected(path, generatedData);
                        }
                    });

                    if (generatedData != null)
                    {
                        return generatedData;
                    }
                }

                // Retry with short exponential backoff
                for (int attempt = 0; attempt < AppConfig.KeyProviderReadMaxRetries; attempt++)
                {
                    try
                    {
                        encrypted = File.ReadAllBytes(path);
                        break; // Success: exit the loop
                    }
                    catch (Exception ex) when (
                        (ex is IOException io && !(io is FileNotFoundException) && !(io is DirectoryNotFoundException))
                        || ex is UnauthorizedAccessException)
                    {
                        // If this was the last attempt, log and rethrow to the caller
                        if (attempt == AppConfig.KeyProviderReadMaxRetries - 1)
                        {
                            var verb = ex is UnauthorizedAccessException ? "Access denied" : "Failed to read file";
                            Logger.Error($"{verb} after {AppConfig.KeyProviderReadMaxRetries} attempts: {path}", ex);
                            throw;
                        }

                        // Exponential backoff
                        Thread.Sleep(AppConfig.KeyProviderReadRetryBackoffBaseMs * (1 << attempt));
                    }
                }

                // Defensive check: Even though the throw above prevents this,
                // static analysis tools (and good practice) appreciate the explicit guard.
                if (encrypted == null)
                {
                    throw new InvalidOperationException($"Failed to read {path} after {AppConfig.KeyProviderReadMaxRetries} attempts");
                }

                byte[] dynamicEntropy = MachineEntropy.Value;
                byte[] primary;

                try
                {
                    // 1. Primary Attempt (v7.9+ logic): Use machine-unique entropy.
                    // Only the decryption belongs here: a blob that decrypts but holds the wrong length is not a
                    // legacy file, so its length is checked after this try and goes straight to the CRITICAL handler.
                    primary = ProtectedData.Unprotect(encrypted, dynamicEntropy, ProtectionScope);
                }
                catch (CryptographicException primaryEx)
                {
                    // Emit structured security warning indicating modern machine-entropy unprotect failed and legacy fallback is taking effect
                    string fallbackLogMsg = $"[EventID: {EventIds.TransientMigrationWarning}] SECURITY DEGRADATION WARNING: Primary machine-entropy DPAPI decryption failed for '{path}'. Attempting legacy v7.8 null-entropy fallback. Reason: {primaryEx.Message}";
                    Logger.Warn(fallbackLogMsg);
                    TryWriteServyEventLog(fallbackLogMsg, EventLogEntryType.Warning, EventIds.TransientMigrationWarning);

                    // 2. Fallback Attempt (v7.8 compatibility): Try with NO entropy (null)
                    byte[] decryptedData = EnsureLength(ProtectedData.Unprotect(encrypted, null, ProtectionScope), length, materialName, path);
                    EnsureAdministrativeOwner(path, materialName);

                    try
                    {
                        // 3. Automatic Migration: Re-save with the new machine-unique entropy.
                        // ROBUSTNESS: Ensure the upgrade save executes under the exact same cross-process
                        // lock file as the generation loop. This prevents staging file (.tmp)
                        // naming collisions when several Servy processes attempt to migrate the same legacy file concurrently.
                        RunUnderLock(path, () =>
                        {
                            SaveProtected(path, decryptedData);
                        });

                        // Success: Clear any previous failure noise
                        MigrationFailureCounts.TryRemove(path, out _);

                        return decryptedData;
                    }
                    catch (Exception ex)
                    {
                        // 4. Escalation: Track repeated failures to prevent invisible degraded states
                        int failCount = MigrationFailureCounts.AddOrUpdate(path, 1, (_, count) => count + 1);
                        string baseMsg = $"Key migration to entropy-protected format failed for '{path}'";

                        if (failCount >= AppConfig.KeyProviderMigrationFailureEscalationThreshold)
                        {
                            string escalatedMsg = $"[EventID: {EventIds.PersistentMigrationFailure}] PERSISTENT SECURITY DEGRADATION: {baseMsg}. Failed {failCount} consecutive times. The file cannot be upgraded to modern encryption. System remains in v7.8 compatibility mode.";
                            TryWriteServyEventLog($"{escalatedMsg}\n\nError: {ex.Message}", EventLogEntryType.Error, EventIds.PersistentMigrationFailure);
                            Logger.Error(escalatedMsg, ex);
                        }
                        else
                        {
                            string warningMsg = $"[EventID: {EventIds.TransientMigrationWarning}] {baseMsg} (Attempt {failCount}/{AppConfig.KeyProviderMigrationFailureEscalationThreshold}): {ex.Message}";
                            TryWriteServyEventLog(warningMsg, EventLogEntryType.Warning, EventIds.TransientMigrationWarning);
                            Logger.Warn(warningMsg);
                        }

                        // We still return the data so the service remains operational.
                        return decryptedData;
                    }
                }

                var unprotectResult = EnsureLength(primary, length, materialName, path);
                EnsureAdministrativeOwner(path, materialName);

                // Reset failure counter on successful read with modern entropy
                MigrationFailureCounts.TryRemove(path, out _);

                return unprotectResult;
            }
            catch (CryptographicException ex)
            {
                // DPAPI is machine-specific; moving the file to another server will trigger this exception. So does a
                // corrupt or truncated file. Either way the file is left exactly as it is: Servy never replaces an existing
                // key file, because a new key cannot decrypt anything the database already holds.
                // The log file and the Event Log entry stay in English; only the thrown message, which the desktop apps
                // show in their startup error dialog, follows the display language.
                string errorMsg = string.Format(CultureInfo.InvariantCulture, English(nameof(Strings.Msg_KeyUnprotectFailed)), materialName, path);
                string workaround = English(nameof(Strings.Msg_KeyUnprotectWhatToDo));

                // Direct Event Log Surface
                TryWriteServyEventLog($"{errorMsg}\n\n{workaround}\n\nError: {ex.Message}", EventLogEntryType.Error, EventIds.KeyUnprotectFailed);

                var msg = $"{errorMsg}\n{workaround}";

                Logger.Error(msg, ex);

                var failure = new InvalidOperationException(
                    $"{string.Format(Strings.Msg_KeyUnprotectFailed, DisplayMaterialName(materialName), path)}\n{Strings.Msg_KeyUnprotectWhatToDo}", ex);
                failure.Data[NativeMethodsHelpers.LogMessageDataKey] = msg;
                throw failure;
            }
            catch (Exception ex) when (IsLockFailure(ex))
            {
                // Only a failure of RunUnderLock to take the lock is reported as a lock failure: an unreadable
                // MachineGuid or a denied step inside the locked work keeps its own message (#8493).
                var failure = NativeMethodsHelpers.WithEnglishLogMessage(
                    new InvalidOperationException(string.Format(Strings.Msg_KeyLockAcquireFailed, DisplayMaterialName(materialName), path), ex),
                    nameof(Strings.Msg_KeyLockAcquireFailed), materialName, path);
                Logger.Error(failure.Data[NativeMethodsHelpers.LogMessageDataKey] as string, ex);
                throw failure;
            }
            finally
            {
                if (encrypted != null) Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        /// <summary>
        /// Protects the given byte array using DPAPI and stores it securely on disk using an atomic write with explicit ACLs.
        /// </summary>
        /// <param name="path">The full file path to store the protected data.</param>
        /// <param name="data">The plaintext data to protect.</param>
        /// <remarks>
        /// <para>
        /// <b>Architectural Warning:</b> This method must be executed while <see cref="RunUnderLock"/> holds the
        /// cross-process lock file for <paramref name="path"/>.
        /// </para>
        /// </remarks>
        [ExcludeFromCodeCoverage]
        private void SaveProtected(string path, byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            byte[] encrypted = null;
            try
            {
                var directory = Path.GetDirectoryName(path);

                // CHECK: Is this a child of the root vault?
                // This prevents the "reset ACL" bug for subfolders like /db or /security
                bool isChildOfRoot = IsChildOfVaultRoot(directory);

                if (!string.IsNullOrEmpty(directory))
                {
                    SecurityHelper.CreateSecureDirectory(directory, breakInheritance: !isChildOfRoot);
                }

                // Encrypt data with DPAPI using the machine-specific key and additional entropy.
                // ProtectionScope is always LocalMachine, so every account on this machine shares the same DPAPI key
                byte[] dynamicEntropy = MachineEntropy.Value;
                encrypted = ProtectedData.Protect(data, dynamicEntropy, ProtectionScope);

                // Use a stable, deterministic staging file name. Because this runs under the cross-process
                // lock file (RunUnderLock), concurrent writers cannot clash, and an orphaned .tmp left by a prior
                // crash is cleanly overwritten and self-healed rather than accumulating.
                var tempPath = $"{path}.staging.tmp";

                try
                {
                    // Write to a temporary file first (will naturally overwrite any stale orphan from a prior hard crash)
                    File.WriteAllBytes(tempPath, encrypted);

                    // Apply explicit file-level ACLs to the temp file
                    var fs = new FileSecurity();
                    SecurityIdentifier currentUserSid;
                    using (var identity = WindowsIdentity.GetCurrent())
                    {
                        currentUserSid = identity.User;
                    }

                    // Thread the canonical policy parameters through the central SecurityHelper core
                    SecurityHelper.ApplySecurityRules(fs, currentUserSid, breakInheritance: !isChildOfRoot);

                    new FileInfo(tempPath).SetAccessControl(fs);

                    // Atomically replace the existing file
                    NativeMethodsHelpers.AtomicSecureMove(tempPath, path);

                    // Explicit invalidation of only the modified key material cache slot
                    InvalidateCacheForPath(path);
                }
                finally
                {
                    // If the move succeeded, tempPath no longer exists here.
                    // If an exception was thrown before the move, this cleans up the orphaned file.
                    if (File.Exists(tempPath))
                    {
                        try { File.Delete(tempPath); } catch { /* Ignore cleanup errors */ }
                    }
                }
            }
            finally
            {
                // Deterministically wipe the sensitive encrypted buffer from RAM
                if (encrypted != null)
                {
                    Array.Clear(encrypted, 0, encrypted.Length);
                }
            }
        }

        /// <summary>
        /// Determines whether a directory lies below the Servy vault root, <see cref="AppConfig.ProgramDataPath"/>, where
        /// key files inherit their DACL from the vault instead of carrying a protected one.
        /// </summary>
        /// <param name="directory">The directory that holds a key file.</param>
        /// <returns><see langword="true"/> when <paramref name="directory"/> is below the vault root.</returns>
        private static bool IsChildOfVaultRoot(string directory)
        {
            string root = AppConfig.ProgramDataPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return directory != null && directory.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// On an elevated run, hands an existing key file that a principal other than <c>Administrators</c> or
        /// <c>Local System</c> owns to <c>BUILTIN\Administrators</c> and re-hardens its DACL the way
        /// <see cref="SaveProtected"/> writes it (#7531).
        /// </summary>
        /// <param name="path">The full filesystem path of the key file, already read and unprotected.</param>
        /// <param name="materialName">A label for the material.</param>
        /// <remarks>
        /// <para>
        /// A key file created by an earlier unelevated run, such as a portable install without a vault yet, is owned by
        /// that user, who keeps an implicit right to rewrite its DACL. The file is still loaded, so the secrets it
        /// encrypts stay readable; only its owner and DACL are changed.
        /// </para>
        /// <para>
        /// An unelevated run leaves the file exactly as it is and loads it as before, so a command that reads the key
        /// today without elevation keeps working. A reparse point is left as it is, because the ACL write would land on
        /// the link's target. A failure to rewrite the owner or the DACL is logged and never stops the key from loading.
        /// </para>
        /// </remarks>
        private static void EnsureAdministrativeOwner(string path, string materialName)
        {
            if (!SecurityHelper.IsAdministrator())
                return;

            try
            {
                var file = new FileInfo(path);
                if ((file.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    Logger.Warn($"The {materialName} at '{path}' is a reparse point (symlink/junction), so its owner and ACL were left unchanged.");
                    return;
                }

                var security = file.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                var owner = security.GetOwner(typeof(SecurityIdentifier));
                var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

                if (SecurityHelper.IsAdministrativePrincipal(owner))
                    return;

                // An owner keeps an implicit right to rewrite the DACL, so the file is handed over before it is re-hardened
                security.SetOwner(adminSid);

                SecurityIdentifier currentUserSid;
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    currentUserSid = identity.User;
                }

                SecurityHelper.ApplySecurityRules(security, currentUserSid, breakInheritance: !IsChildOfVaultRoot(Path.GetDirectoryName(path)));
                file.SetAccessControl(security);

                Logger.Warn($"The {materialName} at '{path}' was owned by '{owner?.Value ?? "an unknown principal"}'. It was handed to BUILTIN\\Administrators and its ACL was re-hardened.");
            }
            catch (Exception ex)
            {
                Logger.Error($"Could not take ownership of the {materialName} at '{path}' and re-harden its ACL. It was loaded anyway.", ex);
            }
        }

        /// <summary>
        /// Checks that unprotected key material has the length Servy generates. A blob that DPAPI accepts but that holds
        /// material of another length is a corrupt or foreign file, never a key to derive from.
        /// </summary>
        /// <param name="material">The unprotected material.</param>
        /// <param name="length">The expected length.</param>
        /// <param name="materialName">A label for the material.</param>
        /// <param name="path">The file it was read from.</param>
        /// <returns><paramref name="material"/>, when its length is right.</returns>
        /// <exception cref="CryptographicException">Thrown, after the material is zeroed, when the length is wrong.</exception>
        internal static byte[] EnsureLength(byte[] material, int length, string materialName, string path)
        {
            if (material != null && material.Length == length)
                return material;

            var actual = material?.Length ?? 0;
            if (material != null) Array.Clear(material, 0, material.Length);
            throw new CryptographicException($"The {materialName} at '{path}' holds {actual} bytes instead of {length}.");
        }

        /// <summary>
        /// Returns the neutral (English) text of a Servy.Core resource, whatever the display language is.
        /// </summary>
        /// <param name="resourceName">The name of the resource.</param>
        /// <returns>The English text, used in log and Event Log entries.</returns>
        private static string English(string resourceName)
        {
            return Strings.ResourceManager.GetString(resourceName, CultureInfo.InvariantCulture) ?? resourceName;
        }

        /// <summary>
        /// Returns the label of the material in the display language, for a message shown to the user.
        /// </summary>
        /// <param name="materialName">The English label of the material.</param>
        /// <returns>The translated label of the encryption key or IV; <paramref name="materialName"/> for any other label.</returns>
        private static string DisplayMaterialName(string materialName)
        {
            if (materialName == EncryptionKeyName) return Strings.Label_EncryptionKey;
            if (materialName == EncryptionIvName) return Strings.Label_EncryptionIv;
            return materialName;
        }

        /// <summary>
        /// Generates a random byte array of the specified length.
        /// </summary>
        /// <param name="length">The length of the byte array.</param>
        /// <returns>A random byte array.</returns>
        private static byte[] GenerateRandomBytes(int length)
        {
            var buffer = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buffer);
            }
            return buffer;
        }

        /// <summary>
        /// Attempts to record a diagnostic entry in the Windows Event Log using the centralized Servy configuration.
        /// </summary>
        /// <param name="formattedMessage">The fully prepared log message text.</param>
        /// <param name="type">The Windows <see cref="EventLogEntryType"/> (e.g., Error, Warning, or Information).</param>
        /// <param name="eventId">The specific numerical identifier for the event, typically derived from the Core taxonomy.</param>
        /// <remarks>
        /// This method encapsulates the interaction with the Windows Event Log subsystem. It is designed to be
        /// "fail-silent" regarding the caller: if the Event Log service is unavailable, permissions are restricted,
        /// or the source cannot be registered, <see cref="EventLogLogger.WriteRawToWindowsEventLog"/> catches the
        /// exception itself, logs it to the primary file-based <see cref="Logger"/> at Warn level, and execution continues.
        /// </remarks>
        private static void TryWriteServyEventLog(string formattedMessage, EventLogEntryType type, int eventId)
        {
            // WriteRawToWindowsEventLog never throws: it catches every failure and logs it at Warn.
            // Delegate the write to the centralized helper so it inherits the message truncation and source-registration
            // safeguards. The helper adds no prefix: the [EventSource] prefix is built on the next line.
            string structuredMessage = $"[{AppConfig.EventSource}] {formattedMessage}";
            EventLogLogger.WriteRawToWindowsEventLog(AppConfig.EventLogName, AppConfig.EventSource, structuredMessage, type, eventId);
        }

        #endregion

        #region SecureDisposable Overrides

        /// <inheritdoc />
        protected override void ZeroSensitiveData()
        {
            InvalidateCache();
        }

        #endregion
    }
}
