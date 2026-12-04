using Servy.Core.Config;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Security;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using Xunit;

namespace Servy.Core.IntegrationTests.Security
{
    /// <summary>
    /// Integration tests for the <see cref="ProtectedKeyProvider"/>.
    /// These tests require a Windows environment due to the reliance on DPAPI (ProtectedData).
    /// </summary>
    public class ProtectedKeyProviderIntegrationTests : TempDirectoryTestBase
    {
        #region Constructor Tests

        [Theory]
        [InlineData(null, "valid_iv_path")]
        [InlineData("", "valid_iv_path")]
        [InlineData("   ", "valid_iv_path")]
        [InlineData("valid_key_path", null)]
        [InlineData("valid_key_path", "")]
        [InlineData("valid_key_path", "   ")]
        public void Constructor_InvalidPaths_ThrowsArgumentException(string keyPath, string ivPath)
        {
            // Act & Assert
            Assert.Throws<ArgumentException>(() => new ProtectedKeyProvider(keyPath, ivPath));
        }

        [Fact]
        public void Constructor_IdenticalPaths_ThrowsArgumentException()
        {
            // Arrange
            var path = Path.Combine(TempDirectory, "shared.key");

            // Act & Assert
            var exception = Assert.Throws<ArgumentException>(() => new ProtectedKeyProvider(path, path));
            Assert.Contains("different file paths", exception.Message);
        }

        #endregion

        #region Generation and Retrieval Tests

        [Fact]
        public void GetKey_FileDoesNotExist_GeneratesAndSavesKey()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var key = provider.GetKey();

                // Assert
                Assert.NotNull(key);
                Assert.Equal(32, key.Length);
                Assert.True(File.Exists(keyPath));

                // Verify file actually contains DPAPI encrypted data (not plaintext)
                byte[] fileBytes = File.ReadAllBytes(keyPath);
                Assert.NotEqual(key, fileBytes);
            }
        }

        [Fact]
        public void GetIV_FileDoesNotExist_GeneratesAndSavesIV()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var iv = provider.GetIV();

                // Assert
                Assert.NotNull(iv);
                Assert.Equal(16, iv.Length);
                Assert.True(File.Exists(ivPath));

                // Verify the IV file is protected, not plaintext
                byte[] fileBytes = File.ReadAllBytes(ivPath);
                Assert.NotEqual(iv, fileBytes);
            }
        }

        [Fact]
        public void GetKey_SubsequentCalls_ReturnIdenticalDataButDifferentReferences()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var key1 = provider.GetKey();
                var key2 = provider.GetKey();

                // Assert - Values must be identical
                Assert.Equal(key1, key2);

                // Assert - References must be different (cloned from cache to prevent mutation)
                Assert.NotSame(key1, key2);

                // Mutating the returned array should NOT corrupt the internal cache
                key1[0] = (byte)(key1[0] ^ 0xFF);
                var key3 = provider.GetKey();
                Assert.NotEqual(key1, key3);
                Assert.Equal(key2, key3);
            }
        }

        [Fact]
        public void GetIV_SubsequentCalls_ReturnIdenticalDataButDifferentReferences()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var iv1 = provider.GetIV();
                var iv2 = provider.GetIV();

                // Assert - Verify the expected AES initialization vector length constraint
                Assert.Equal(16, iv1.Length);

                // Assert - Values must be identical
                Assert.Equal(iv1, iv2);

                // Assert - References must be different (defensive clone from internal cache field)
                Assert.NotSame(iv1, iv2);

                // Act - Mutate the returned array to test isolation resilience boundaries
                iv1[0] = (byte)(iv1[0] ^ 0xFF);
                var iv3 = provider.GetIV();

                // Assert - Mutating the localized instance should NOT corrupt the internal backing buffer
                Assert.NotEqual(iv1, iv3);
                Assert.Equal(iv2, iv3);
            }
        }

        [Fact]
        public void GetKey_ExistingValidFile_UnprotectsSuccessfully()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            byte[] originalKey;

            // Generation phase
            using (var generatorProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                originalKey = generatorProvider.GetKey();
            } // disposed

            // Act - Retrieval phase (simulating a service restart)
            using (var readerProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var retrievedKey = readerProvider.GetKey();

                // Assert
                Assert.Equal(originalKey, retrievedKey);
            }
        }

        [Fact]
        public void GetIV_ExistingValidFile_UnprotectsSuccessfully()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "existing_iv.key");
            var ivPath = Path.Combine(TempDirectory, "existing_iv.iv");
            byte[] originalIv;

            // Generation phase
            using (var generatorProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                originalIv = generatorProvider.GetIV();
            } // disposed

            // Act - Retrieval phase (simulating a service restart)
            using (var readerProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var retrievedIv = readerProvider.GetIV();

                // Assert
                Assert.Equal(originalIv, retrievedIv);
            }
        }

        #endregion

        #region Migration and Resilience Tests

        [Fact]
        public void GetKey_LegacyNoEntropyFile_MigratesToEntropyProtected()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "legacy.key");
            var ivPath = Path.Combine(TempDirectory, "legacy.iv");

            // 1. Manually create a legacy v7.8 key without machine entropy
            var rawLegacyData = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(rawLegacyData);
            }

            // Encrypted with NULL entropy
            byte[] legacyEncrypted = ProtectedData.Protect(rawLegacyData, null, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(keyPath, legacyEncrypted);

            // Capture the exact file bytes prior to migration
            byte[] bytesBeforeMigration = File.ReadAllBytes(keyPath);

            // Act
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var retrievedKey = provider.GetKey();

                // Assert 1: Must successfully decrypt the legacy data
                Assert.Equal(rawLegacyData, retrievedKey);

                // Assert 2: The file on disk was rewritten
                byte[] bytesAfterMigration = File.ReadAllBytes(keyPath);
                Assert.NotEqual(bytesBeforeMigration, bytesAfterMigration);
            }

            // Assert 3: Verify the migrated file is genuinely entropy-protected
            // Path A: A fresh provider instance can successfully read it (using machine entropy)
            using (var freshProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var roundTripKey = freshProvider.GetKey();
                Assert.Equal(rawLegacyData, roundTripKey);
            }

            // Path B: Raw decryption without entropy MUST fail
            byte[] migratedBytes = File.ReadAllBytes(keyPath);
            Assert.Throws<CryptographicException>(() =>
            {
                ProtectedData.Unprotect(migratedBytes, null, DataProtectionScope.LocalMachine);
            });
        }

        [Fact]
        public void GetIV_LegacyNoEntropyFile_MigratesToEntropyProtected()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "legacy_iv_migration.key");
            var ivPath = Path.Combine(TempDirectory, "legacy_iv_migration.iv");

            // 1. Manually create a v7.8 legacy IV (16 bytes) without machine-unique entropy
            var rawLegacyIvData = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(rawLegacyIvData);
            }

            byte[] legacyEncrypted = ProtectedData.Protect(rawLegacyIvData, null, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(ivPath, legacyEncrypted);

            // Capture the raw file bytes state prior to executing the migration routing loop
            byte[] bytesBeforeMigration = File.ReadAllBytes(ivPath);

            // Act
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var retrievedIv = provider.GetIV();

                // Assert - Must successfully fallback to null-entropy and decrypt the original data
                Assert.Equal(rawLegacyIvData, retrievedIv);

                // Assert - Verify that automatic migration occurred by asserting the file payload changed on disk
                byte[] bytesAfterMigration = File.ReadAllBytes(ivPath);
                Assert.NotEqual(bytesBeforeMigration, bytesAfterMigration);
            }

            // Assert 3: Verify the migrated file is genuinely entropy-protected.
            // The byte comparison above cannot show this on its own - DPAPI output differs on every
            // Protect call, so it would also pass if the migration rewrote the IV without entropy.
            // Path A: A fresh provider instance can successfully read it (using machine entropy)
            using (var freshProvider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var roundTripIv = freshProvider.GetIV();
                Assert.Equal(rawLegacyIvData, roundTripIv);
            }

            // Path B: Raw decryption without entropy MUST fail
            byte[] migratedBytes = File.ReadAllBytes(ivPath);
            Assert.Throws<CryptographicException>(() =>
            {
                ProtectedData.Unprotect(migratedBytes, null, DataProtectionScope.LocalMachine);
            });
        }

        [Theory]
        [InlineData("key")]
        [InlineData("iv")]
        public void GetMaterial_CorruptedFile_ThrowsInvalidOperationException(string targetType)
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "corrupt.key");
            var ivPath = Path.Combine(TempDirectory, "corrupt.iv");
            var targetPath = targetType == "key" ? keyPath : ivPath;
            var materialName = targetType == "key" ? Strings.Label_EncryptionKey : Strings.Label_EncryptionIv;

            // Write garbage bytes that DPAPI cannot unprotect
            File.WriteAllBytes(targetPath, new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 });

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act & Assert
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    targetType == "key" ? provider.GetKey() : provider.GetIV());

                // The message shown in the startup error dialog comes from the resources, with what to do
                Assert.Equal(
                    string.Format(Strings.Msg_KeyUnprotectFailed, materialName, targetPath) + "\n" + Strings.Msg_KeyUnprotectWhatToDo,
                    ex.Message);
            }
        }

        [Fact]
        public void GetKey_ProtectedBlobOfTheWrongLength_IsRejectedAndTheFileIsKept()
        {
            // Arrange: a blob DPAPI accepts (legacy, no entropy) that holds 16 bytes instead of the 32-byte key
            var keyPath = Path.Combine(TempDirectory, "short.key");
            var ivPath = Path.Combine(TempDirectory, "short.iv");
            var blob = ProtectedData.Protect(new byte[16], null, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(keyPath, blob);

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var ex = Assert.Throws<InvalidOperationException>(() => provider.GetKey());

                // Assert: never used as a key, never migrated or replaced
                Assert.StartsWith("CRITICAL:", ex.Message);
                Assert.Equal(blob, File.ReadAllBytes(keyPath));
            }
        }

        [Theory]
        [InlineData("key")]
        [InlineData("iv")]
        public void GetMaterial_FileLocked_RetriesAndEventuallyThrows(string targetType)
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, $"locked_{targetType}.key");
            var ivPath = Path.Combine(TempDirectory, $"locked_{targetType}.iv");
            var targetPath = targetType == "key" ? keyPath : ivPath;

            // Save some mock dummy payload data to force execution past the file creation stage
            // directly into the ReadAllBytes runtime sequence block.
            File.WriteAllBytes(targetPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            // Lock the target file exclusively on this thread execution boundary
            using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // Measure the exact elapsed execution time to verify the backoff retries took place
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                // Act
                var exception = Assert.ThrowsAny<Exception>(() =>
                    targetType == "key" ? provider.GetKey() : provider.GetIV());

                stopwatch.Stop();

                // Assert
                // 1. Verify the structural type of the exception bubble context matches the filesystem failure path
                var baseException = exception is InvalidOperationException && exception.InnerException != null
                    ? exception.InnerException
                    : exception;

                // The read-retry loop catches and, on the final attempt, rethrows exactly IOException
                // (other than the not-found pair) and UnauthorizedAccessException, so those are the
                // two classes a caller can observe from this path.
                Assert.True(baseException is IOException || baseException is UnauthorizedAccessException,
                    $"Expected filesystem access error, but instead caught: {baseException.GetType().Name}");

                // 2. Verify the backoff retry time logic contract.
                // Both ends of that contract live in AppConfig: every attempt but the last sleeps
                // KeyProviderReadRetryBackoffBaseMs * 2^attempt, and the last one rethrows without
                // sleeping, so the total is the sum over KeyProviderReadMaxRetries - 1 attempts.
                int expectedSleepMs = 0;
                for (int attempt = 0; attempt < AppConfig.KeyProviderReadMaxRetries - 1; attempt++)
                {
                    expectedSleepMs += AppConfig.KeyProviderReadRetryBackoffBaseMs * (1 << attempt);
                }

                // Thread.Sleep(n) never returns early, so the lower bound needs no slack.
                var elapsedMs = stopwatch.ElapsedMilliseconds;
                Assert.True(elapsedMs >= expectedSleepMs,
                    $"The key provider did not retry or back off exponentially. Expected at least {expectedSleepMs}ms of accumulated backoff, but total execution time was only {elapsedMs}ms.");

                // Bound it from above too, so a grown retry count or base cannot pass unnoticed.
                Assert.True(elapsedMs < expectedSleepMs * 3 + TestTimeouts.CiGenerousMs,
                    $"The backoff took {elapsedMs}ms, far beyond the {expectedSleepMs}ms the retry policy allows - the retry count or the backoff base may have grown.");
            }
        }

        #endregion

        #region Disposal Tests

        [Fact]
        public void Dispose_ZeroesInternalState_ThrowsOnSubsequentAccess()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "master.key");
            var ivPath = Path.Combine(TempDirectory, "master.iv");
            var provider = new ProtectedKeyProvider(keyPath, ivPath);

            // Populate the cache
            provider.GetKey();
            provider.GetIV();

            // GetKey/GetIV hand out defensive clones, so hold the internal buffers instead:
            // those are the arrays Dispose zeroes in place before nulling the fields.
            var internalKey = TestReflection.GetField<byte[]>(provider, "_cachedKey");
            var internalIv = TestReflection.GetField<byte[]>(provider, "_cachedIv");

            // Baseline, so an all-zero buffer cannot make the zeroing assertions vacuous
            Assert.Contains(internalKey, b => b != 0);
            Assert.Contains(internalIv, b => b != 0);

            // Act
            provider.Dispose();

            // Assert
            // Verify that subsequent access throws ObjectDisposedException
            Assert.Throws<ObjectDisposedException>(provider.GetKey);
            Assert.Throws<ObjectDisposedException>(provider.GetIV);

            // Verify the buffers were actually zeroed, not merely dropped
            Assert.All(internalKey, b => Assert.Equal(0, b));
            Assert.All(internalIv, b => Assert.Equal(0, b));

            // Verify the backing fields are fully cleared out to null post-disposal
            var cachedKey = TestReflection.GetField<byte[]>(provider, "_cachedKey");
            var cachedIv = TestReflection.GetField<byte[]>(provider, "_cachedIv");

            Assert.Null(cachedKey);
            Assert.Null(cachedIv);
        }

        [Fact]
        public void Dispose_CanBeCalledMultipleTimesSafely()
        {
            // Arrange
            var provider = new ProtectedKeyProvider(Path.Combine(TempDirectory, "k.key"), Path.Combine(TempDirectory, "i.iv"));

            // Populate the cache, so the zeroing branch of Dispose runs on the first call
            // and has to stay safe on the second and third
            provider.GetKey();
            provider.GetIV();

            // Act
            var exception = Record.Exception(() =>
            {
                provider.Dispose();
                provider.Dispose();
                provider.Dispose();
            });

            // Assert
            Assert.Null(exception); // Should not throw on multiple disposes
        }

        #endregion
    }

    /// <summary>
    /// Integration tests for the cross-process lock failure arms of <see cref="ProtectedKeyProvider"/>.
    /// Each test holds or blocks the provider's lock file with a real file or directory, so the arm under test is
    /// reached without any production seam; one more squats, with a named event, the <c>Global\</c> name the provider
    /// locked on before #8209, to pin that first key generation no longer depends on it. The arms report through the static logger that
    /// <see cref="LogCapture"/> redirects, which is why these tests join
    /// <see cref="CoreOsIntegrationCollection"/> instead of running in parallel with the rest of the suite.
    /// A unique temporary path per test keeps both the lock file and the provider's static
    /// migration-failure counter private to that test.
    /// </summary>
    [Collection(CoreOsIntegrationCollection.Name)]
    public class ProtectedKeyProviderLockIntegrationTests : TempDirectoryTestBase
    {
        #region Lock Failure Tests

        [Fact]
        public void GetKey_LockFileCannotBeOpened_FailsClosedWithoutWritingTheKey()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "blocked.key");
            var ivPath = Path.Combine(TempDirectory, "blocked.iv");

            // A directory at the lock file's own path cannot be opened as a file, so the open is refused outright
            // rather than reported as a sharing violation the provider would wait on.
            Directory.CreateDirectory(keyPath + ".lock");

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));

                // Assert: the message comes from the resources, while the log line stays in English
                var wrapped = Assert.IsType<InvalidOperationException>(captured.Result);
                Assert.Equal(string.Format(Strings.Msg_KeyLockAcquireFailed, Strings.Label_EncryptionKey, keyPath), wrapped.Message);
                Assert.Contains($"Could not acquire the cross-process lock needed to create the encryption key at '{keyPath}'.", captured.Log);

                var lockFailure = Assert.IsType<System.Security.SecurityException>(wrapped.InnerException);
                Assert.IsType<UnauthorizedAccessException>(lockFailure.InnerException);
                Assert.Contains("CRITICAL: Failed to open the cross-process lock file", captured.Log);

                // Fail closed: no key may be generated outside the cross-process lock
                Assert.False(File.Exists(keyPath));
            }
        }

        [Fact]
        public void GetKey_LockFileCannotBeOpenedUnderATranslatedCulture_ShowsTheTranslatedLabelAndKeepsTheLogTextEnglish()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "blocked-fr.key");
            var ivPath = Path.Combine(TempDirectory, "blocked-fr.iv");
            Directory.CreateDirectory(keyPath + ".lock");
            var english = $"Could not acquire the cross-process lock needed to create the encryption key at '{keyPath}'. Another Servy process may be holding it, or the lock file could not be opened.";

            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
            try
            {
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    // Act
                    var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));

                    // Assert: the dialog text is French and names the material in French
                    var wrapped = Assert.IsType<InvalidOperationException>(captured.Result);
                    Assert.StartsWith("Impossible d'acqu\u00e9rir le verrou inter-processus n\u00e9cessaire pour cr\u00e9er le fichier de cl\u00e9 de chiffrement \u00ab " + keyPath + " \u00bb.", wrapped.Message);

                    // Assert: the exception carries, and the log writes, the English text
                    Assert.Equal(english, Assert.IsType<string>(wrapped.Data[NativeMethodsHelpers.LogMessageDataKey]));
                    Assert.Contains(english, captured.Log);
                    Assert.DoesNotContain("Impossible d'acqu", captured.Log);
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        [Fact]
        public void GetKey_LegacyFileWhenMigrationLockFails_ReturnsLegacyDataAndEscalatesOnTheThirdFailure()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "legacy-locked.key");
            var ivPath = Path.Combine(TempDirectory, "legacy-locked.iv");

            var rawLegacyData = new byte[AppConfig.AesKeySizeBytes];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(rawLegacyData);
            }

            // A v7.8 file: protected with NO entropy, so the primary machine-entropy unprotect fails,
            // the null-entropy fallback succeeds, and the provider re-saves under the lock - which
            // the directory blocking the lock file's path below makes impossible.
            byte[] legacyEncrypted = ProtectedData.Protect(rawLegacyData, null, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(keyPath, legacyEncrypted);
            Directory.CreateDirectory(keyPath + ".lock");

            var logs = new List<string>();

            // Act - one fresh provider per attempt, so the instance cache cannot short-circuit the read
            for (int attempt = 0; attempt < AppConfig.KeyProviderMigrationFailureEscalationThreshold; attempt++)
            {
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    var captured = LogCapture.Run(() => provider.GetKey());

                    // The service stays operational: the legacy data is still returned
                    Assert.Equal(rawLegacyData, captured.Result);
                    logs.Add(captured.Log);
                }
            }

            // Assert - every attempt below the threshold is a transient warning that names its own attempt number
            for (int i = 0; i < logs.Count - 1; i++)
            {
                Assert.Contains("(Attempt " + (i + 1) + "/" + AppConfig.KeyProviderMigrationFailureEscalationThreshold, logs[i]);
                Assert.DoesNotContain("PERSISTENT SECURITY DEGRADATION", logs[i]);
            }

            // Assert - the attempt that reaches the threshold escalates and names the consecutive-failure count
            Assert.Contains("PERSISTENT SECURITY DEGRADATION", logs[logs.Count - 1]);
            Assert.Contains("Failed " + AppConfig.KeyProviderMigrationFailureEscalationThreshold + " consecutive times", logs[logs.Count - 1]);

            // The migration never reached SaveProtected, so the file on disk is untouched
            Assert.Equal(legacyEncrypted, File.ReadAllBytes(keyPath));
        }

        [Fact]
        public void GetKey_LockFileHeldPastTheTimeout_ThrowsTheLockTimeoutWithoutWritingTheKey()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "held.key");
            var ivPath = Path.Combine(TempDirectory, "held.iv");

            using (new FileStream(keyPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                // Act
                var exception = Record.Exception(() => provider.GetKey());
                stopwatch.Stop();

                // Assert
                var wrapped = Assert.IsType<InvalidOperationException>(exception);
                Assert.Equal(string.Format(Strings.Msg_KeyLockAcquireFailed, Strings.Label_EncryptionKey, keyPath), wrapped.Message);
                Assert.IsType<TimeoutException>(wrapped.InnerException);

                // The provider waited out the whole timeout before giving up, and wrote nothing outside the lock
                Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(AppConfig.KeyProviderMutexTimeoutSeconds),
                    $"GetKey gave up after {stopwatch.Elapsed}, before the {AppConfig.KeyProviderMutexTimeoutSeconds} s lock timeout.");
                Assert.False(File.Exists(keyPath));
            }
        }

        [Fact]
        public void GetKey_GlobalMutexNameSquattedByAnotherObjectType_StillGeneratesTheKey()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "squatted.key");
            var ivPath = Path.Combine(TempDirectory, "squatted.iv");

            // The Global\ name the provider used to lock on before #8209: an FNV-1a hash of the lower-cased key path.
            // Any interactive user can create a named event under it, which used to make first key generation fail.
            uint stableHash = 2166136261;
            foreach (char c in keyPath.ToLowerInvariant())
            {
                stableHash = (stableHash ^ c) * 16777619;
            }

            using (new EventWaitHandle(false, EventResetMode.ManualReset, $@"Global\Servy.ProtectedKeyProvider:{stableHash:X8}"))
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var key = provider.GetKey();

                // Assert
                Assert.Equal(AppConfig.AesKeySizeBytes, key.Length);
                Assert.True(File.Exists(keyPath));
            }
        }

        [Fact]
        public void GetKey_AnotherHolderWritesTheKeyWhileWeWaitForTheLock_ReturnsTheirKeyAndKeepsTheirFile()
        {
            // Arrange
            // A real key file for the "winning" process, produced at a side path so this test's lock is not involved
            byte[] winnerKey;
            var winnerKeyPath = Path.Combine(TempDirectory, "winner.key");
            using (var winner = new ProtectedKeyProvider(winnerKeyPath, Path.Combine(TempDirectory, "winner.iv")))
            {
                winnerKey = winner.GetKey();
            }
            byte[] winnerFile = File.ReadAllBytes(winnerKeyPath);

            var keyPath = Path.Combine(TempDirectory, "race.key");
            var ivPath = Path.Combine(TempDirectory, "race.iv");
            byte[] loserKey = null;
            Exception loserError = null;

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var holder = new FileStream(keyPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var loser = new Thread(() =>
                {
                    try { loserKey = provider.GetKey(); }
                    catch (Exception ex) { loserError = ex; }
                });
                loser.Start();

                // Wait until the provider is blocked on the lock: past the outer File.Exists, before the inner one
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while ((loser.ThreadState & ThreadState.WaitSleepJoin) == 0 && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(10);
                }

                // The winner writes its key while the provider waits, then hands the lock over
                File.Copy(winnerKeyPath, keyPath);
                holder.Dispose();

                // Act
                Assert.True(loser.Join(TimeSpan.FromSeconds(10)), "GetKey did not return after the lock was released");
            }

            // Assert
            Assert.Null(loserError);
            Assert.Equal(winnerKey, loserKey);
            Assert.Equal(winnerFile, File.ReadAllBytes(keyPath));
        }
        #endregion
    }

    /// <summary>
    /// Integration tests for the lock file the private <c>ProtectedKeyProvider.RunUnderLock</c> holds (#8209): it lives in the
    /// key directory, which is secured first exactly as the key files' own directory is - elevated runs admit only
    /// <c>Local System</c> and <c>BUILTIN\Administrators</c>, unelevated runs also the current user - and no other handle can
    /// open it while it is held. The tests swap the process-global <see cref="SecurityHelper.IsAdministratorCore"/> seam,
    /// which is why they join <see cref="CoreOsIntegrationCollection"/> instead of running in parallel with the rest of the suite.
    /// </summary>
    [Collection(CoreOsIntegrationCollection.Name)]
    public class ProtectedKeyProviderLockFileIntegrationTests : TempDirectoryTestBase
    {
        private const string NotElevatedSkipReason = "Creating the lock file in a directory that admits only Local System and Administrators requires an elevated process.";

        private static readonly SecurityIdentifier LocalSystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        #region Lock File Tests

        [Fact]
        public void RunUnderLock_WhileHeld_KeepsTheLockFileNextToTheKeyExclusive()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "exclusive.key");
            var ivPath = Path.Combine(TempDirectory, "exclusive.iv");
            var lockPath = keyPath + ".lock";
            var lockFileExisted = false;
            Exception secondOpenError = null;

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act: try to open the lock file the most permissive way while RunUnderLock holds it
                TestReflection.InvokeNonPublic(provider, "RunUnderLock", keyPath, (Action)(() =>
                {
                    lockFileExisted = File.Exists(lockPath);
                    secondOpenError = Record.Exception(() =>
                    {
                        using (new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
                    });
                }));
            }

            // Assert: the lock file sits next to the key, and the open was refused as a sharing violation (ERROR_SHARING_VIOLATION = 32)
            Assert.True(lockFileExisted);
            var sharingViolation = Assert.IsType<IOException>(secondOpenError);
            Assert.Equal(32, sharingViolation.HResult & 0xFFFF);
        }

        [Fact]
        public void RunUnderLock_ElevatedRun_SecuresTheKeyDirectoryForOnlyLocalSystemAndAdministratorsBeforeTakingTheLock()
        {
            if (!SecurityHelper.IsAdministrator()) return; // NotElevatedSkipReason

            // Arrange
            var keyDirectory = Path.Combine(TempDirectory, "vault_elevated");
            var keyPath = Path.Combine(keyDirectory, "aes_key.dat");
            var ivPath = Path.Combine(keyDirectory, "aes_iv.dat");

            var originalSeam = SecurityHelper.IsAdministratorCore;
            SecurityHelper.IsAdministratorCore = () => true;
            (bool Protected, List<string> DirectoryPrincipals, List<string> LockFilePrincipals)? captured = null;

            try
            {
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    // Act: inspect the key directory and the lock file while RunUnderLock holds the lock
                    TestReflection.InvokeNonPublic(provider, "RunUnderLock", keyPath, (Action)(() => captured = InspectLock(keyDirectory, keyPath + ".lock")));
                }
            }
            finally
            {
                SecurityHelper.IsAdministratorCore = originalSeam;
            }

            // Assert: the directory was created protected, and it and the lock file admit exactly Local System and Administrators
            Assert.True(captured.HasValue, "RunUnderLock did not run the action.");
            var inspected = captured.GetValueOrDefault();
            var expected = new[] { LocalSystemSid.Value, AdministratorsSid.Value }.OrderBy(v => v, StringComparer.Ordinal);
            Assert.True(inspected.Protected, "The key directory still inherits its parent's entries.");
            Assert.Equal(expected, inspected.DirectoryPrincipals);
            Assert.Equal(expected, inspected.LockFilePrincipals);
        }

        [Fact]
        public void RunUnderLock_UnelevatedRun_AlsoAdmitsTheCurrentUserOnTheKeyDirectoryAndTheLockFile()
        {
            // Arrange
            var keyDirectory = Path.Combine(TempDirectory, "vault_unelevated");
            var keyPath = Path.Combine(keyDirectory, "aes_key.dat");
            var ivPath = Path.Combine(keyDirectory, "aes_iv.dat");

            SecurityIdentifier currentUserSid;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                currentUserSid = identity.User;
            }

            var originalSeam = SecurityHelper.IsAdministratorCore;
            SecurityHelper.IsAdministratorCore = () => false;
            (bool Protected, List<string> DirectoryPrincipals, List<string> LockFilePrincipals)? captured = null;

            try
            {
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    // Act
                    TestReflection.InvokeNonPublic(provider, "RunUnderLock", keyPath, (Action)(() => captured = InspectLock(keyDirectory, keyPath + ".lock")));
                }
            }
            finally
            {
                SecurityHelper.IsAdministratorCore = originalSeam;
            }

            // Assert: exactly Local System, Administrators and the current user; Distinct() because a runner's own
            // account can be one of the first two, in which case the entry for the same SID is merged
            Assert.True(captured.HasValue, "RunUnderLock did not run the action.");
            var inspected = captured.GetValueOrDefault();
            var expected = new[] { LocalSystemSid.Value, AdministratorsSid.Value, currentUserSid.Value }.Distinct().OrderBy(v => v, StringComparer.Ordinal);
            Assert.True(inspected.Protected, "The key directory still inherits its parent's entries.");
            Assert.Equal(expected, inspected.DirectoryPrincipals);
            Assert.Equal(expected, inspected.LockFilePrincipals);
        }

        [Fact]
        public void RunUnderLock_SecondCallerWhileTheLockIsHeld_WaitsAndThenRuns()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "lock_join.key");
            var ivPath = Path.Combine(TempDirectory, "lock_join.iv");
            Exception joinerError = null;
            var joinerRan = false;

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // The second caller opens the lock file the first caller created and still holds, so it has to
                // wait for that handle to close and then reopen the existing file.
                var joiner = new Thread(() =>
                {
                    try { TestReflection.InvokeNonPublic(provider, "RunUnderLock", keyPath, (Action)(() => joinerRan = true)); }
                    catch (Exception ex) { joinerError = ex; }
                });

                // Act: the first caller holds the lock while the second caller arrives
                TestReflection.InvokeNonPublic(provider, "RunUnderLock", keyPath, (Action)(() =>
                {
                    joiner.Start();

                    // Wait until the second caller is blocked on the lock, or has already failed
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    while (joiner.IsAlive && (joiner.ThreadState & ThreadState.WaitSleepJoin) == 0 && DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(10);
                    }

                    // It must not have run while the first caller still holds the lock
                    Assert.False(joinerRan, "The second caller ran while the lock was held.");
                }));

                var returned = joiner.Join(TimeSpan.FromSeconds(10));

                // Assert
                Assert.True(returned, "The second caller did not return after the lock was released");
                Assert.Null(joinerError);
                Assert.True(joinerRan);
            }
        }

        #endregion

        #region Test Lifecycle

        /// <summary>
        /// Reads the DACL of the key directory and of the lock file while the lock is held.
        /// </summary>
        /// <param name="keyDirectory">The directory that holds the key files.</param>
        /// <param name="lockPath">The lock file path.</param>
        /// <returns>
        /// Whether the directory's DACL is protected from inheritance, the sorted principals of its explicit entries, and the
        /// sorted distinct principals of every entry on the lock file.
        /// </returns>
        private static (bool Protected, List<string> DirectoryPrincipals, List<string> LockFilePrincipals) InspectLock(string keyDirectory, string lockPath)
        {
            var directoryAcl = new DirectoryInfo(keyDirectory).GetAccessControl(AccessControlSections.Access);
            var directoryPrincipals = directoryAcl.GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(r => r.IdentityReference.Value)
                .Distinct()
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            var lockFilePrincipals = new FileInfo(lockPath).GetAccessControl(AccessControlSections.Access)
                .GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(r => r.IdentityReference.Value)
                .Distinct()
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();

            return (directoryAcl.AreAccessRulesProtected, directoryPrincipals, lockFilePrincipals);
        }

        #endregion
    }

    /// <summary>
    /// Integration tests for what <see cref="ProtectedKeyProvider"/> reports when it refuses a key file.
    /// The reports go through the static logger that <see cref="LogCapture"/> redirects, which is why these
    /// tests join <see cref="CoreOsIntegrationCollection"/> instead of running in parallel with the rest of the suite.
    /// </summary>
    [Collection(CoreOsIntegrationCollection.Name)]
    public class ProtectedKeyProviderRejectionLogIntegrationTests : TempDirectoryTestBase
    {
        #region Rejection Report Tests

        [Fact]
        public void GetKey_CorruptedFile_LogsACriticalErrorAndNeverReplacesTheFile()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "corrupt_kept.key");
            var ivPath = Path.Combine(TempDirectory, "corrupt_kept.iv");
            var corrupt = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
            File.WriteAllBytes(keyPath, corrupt);

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));
                var again = Assert.Throws<InvalidOperationException>(() => provider.GetKey());

                // Assert: reported with what to do, logged with the same text, and never regenerated, on any attempt
                var ex = Assert.IsType<InvalidOperationException>(captured.Result);
                Assert.StartsWith("CRITICAL:", ex.Message);
                Assert.Contains("Do NOT delete or replace aes_key.dat", ex.Message);
                Assert.Contains("CRITICAL: Failed to unprotect encryption key", captured.Log);
                Assert.Contains("Do NOT delete or replace aes_key.dat", captured.Log);
                Assert.StartsWith("CRITICAL:", again.Message);
                Assert.Equal(corrupt, File.ReadAllBytes(keyPath));
            }
        }

        [Theory]
        [InlineData("key")]
        [InlineData("iv")]
        public void GetMaterial_CorruptedFileUnderATranslatedCulture_ShowsTheTranslatedLabelAndKeepsTheLogTextEnglish(string targetType)
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "corrupt-fr.key");
            var ivPath = Path.Combine(TempDirectory, "corrupt-fr.iv");
            var targetPath = targetType == "key" ? keyPath : ivPath;
            var frenchLabel = targetType == "key" ? "cl\u00e9 de chiffrement" : "vecteur d'initialisation (IV)";
            var englishLabel = targetType == "key" ? "encryption key" : "encryption IV";
            File.WriteAllBytes(targetPath, new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 });

            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
            try
            {
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    // Act
                    var captured = LogCapture.Run(() => Record.Exception(() => targetType == "key" ? (object)provider.GetKey() : provider.GetIV()));

                    // Assert: the dialog text is French and names the material in French
                    var ex = Assert.IsType<InvalidOperationException>(captured.Result);
                    Assert.StartsWith("CRITIQUE : impossible de d\u00e9prot\u00e9ger le fichier de " + frenchLabel + " \u00ab " + targetPath + " \u00bb.", ex.Message);
                    Assert.Contains("Que faire :", ex.Message);

                    // Assert: the exception carries, and the log writes, the English text
                    var logText = Assert.IsType<string>(ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
                    var englishHead = $"CRITICAL: Failed to unprotect {englishLabel} at '{targetPath}'.";
                    Assert.StartsWith(englishHead, logText);
                    Assert.Contains("\nWhat to do:", logText);
                    Assert.Contains("1. Do NOT delete or replace aes_key.dat or aes_iv.dat", logText);
                    Assert.Contains(englishHead, captured.Log);
                    Assert.Contains("What to do:", captured.Log);
                    Assert.DoesNotContain("CRITIQUE", captured.Log);
                    Assert.DoesNotContain("Que faire", captured.Log);
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        [Fact]
        public void GetKey_EntropyProtectedBlobOfTheWrongLength_ReportsTheLengthWithoutALegacyFallbackWarning()
        {
            // Arrange: a blob protected with the provider's own machine entropy that holds 16 bytes instead of the 32-byte key
            var keyPath = Path.Combine(TempDirectory, "short_entropy.key");
            var ivPath = Path.Combine(TempDirectory, "short_entropy.iv");
            var machineEntropy = TestReflection.GetFieldStatic<Lazy<byte[]>>(typeof(ProtectedKeyProvider), "MachineEntropy").Value;
            var blob = ProtectedData.Protect(new byte[16], machineEntropy, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(keyPath, blob);

            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));

                // Assert: refused as CRITICAL for its real reason, the length, and never reported as a legacy v7.8 file
                var ex = Assert.IsType<InvalidOperationException>(captured.Result);
                Assert.StartsWith("CRITICAL:", ex.Message);
                var reason = Assert.IsType<CryptographicException>(ex.InnerException);
                Assert.Contains($"holds 16 bytes instead of {AppConfig.AesKeySizeBytes}", reason.Message);
                Assert.DoesNotContain("SECURITY DEGRADATION WARNING", captured.Log);
                Assert.Equal(blob, File.ReadAllBytes(keyPath));
            }
        }

        [Fact]
        public void GetKey_KeyFileThatDeniesRead_RetriesAndReportsAccessDeniedWithThePath()
        {
            // Arrange: a key file whose DACL denies the current user FILE_READ_DATA, so the read throws
            // UnauthorizedAccessException rather than the IOException a sharing lock gives
            var keyPath = Path.Combine(TempDirectory, "denied.key");
            var ivPath = Path.Combine(TempDirectory, "denied.iv");
            File.WriteAllBytes(keyPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });
            var file = new FileInfo(keyPath);

            int expectedSleepMs = 0;
            for (int attempt = 0; attempt < AppConfig.KeyProviderReadMaxRetries - 1; attempt++)
            {
                expectedSleepMs += AppConfig.KeyProviderReadRetryBackoffBaseMs * (1 << attempt);
            }

            using (var identity = WindowsIdentity.GetCurrent())
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                var deny = new FileSystemAccessRule(identity.User, FileSystemRights.ReadData, AccessControlType.Deny);
                var acl = file.GetAccessControl();
                acl.AddAccessRule(deny);
                file.SetAccessControl(acl);

                try
                {
                    // The arrangement holds on this runner: a plain read is refused with the exception under test
                    Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(keyPath));
                    var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                    // Act
                    var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));
                    stopwatch.Stop();

                    // Assert: rethrown as it is, after the full backoff, and reported with its own verb and the path
                    Assert.IsType<UnauthorizedAccessException>(captured.Result);
                    Assert.True(stopwatch.ElapsedMilliseconds >= expectedSleepMs,
                        $"Expected at least {expectedSleepMs}ms of backoff before the access-denied read was given up, but it took {stopwatch.ElapsedMilliseconds}ms.");
                    Assert.Contains($"Access denied after {AppConfig.KeyProviderReadMaxRetries} attempts: {keyPath}", captured.Log);
                    Assert.DoesNotContain("Failed to read file", captured.Log);
                }
                finally
                {
                    // Give the read right back so the temporary directory can be cleaned up
                    acl.RemoveAccessRule(deny);
                    file.SetAccessControl(acl);
                }
            }
        }

        [Fact]
        public void GetKey_KeyFileHeldOpenByAnotherHandle_ReportsFailedToReadWithThePath()
        {
            // Arrange: a key file another handle holds with FileShare.None, so the read fails as a sharing violation
            var keyPath = Path.Combine(TempDirectory, "held_open.key");
            var ivPath = Path.Combine(TempDirectory, "held_open.iv");
            File.WriteAllBytes(keyPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });

            using (var holder = new FileStream(keyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                // Act
                var captured = LogCapture.Run(() => Record.Exception(() => provider.GetKey()));

                // Assert: reported with the IO verb and the path, never as an access-denied read
                Assert.IsAssignableFrom<IOException>(captured.Result);
                Assert.Contains($"Failed to read file after {AppConfig.KeyProviderReadMaxRetries} attempts: {keyPath}", captured.Log);
                Assert.DoesNotContain("Access denied", captured.Log);
            }
        }

        #endregion
    }

    /// <summary>
    /// Integration tests for the owner check <see cref="ProtectedKeyProvider"/> runs on a key file it loads (#7531):
    /// an elevated run hands a key file another principal owns to <c>BUILTIN\Administrators</c> and re-hardens its DACL,
    /// an unelevated run loads it unchanged. The tests swap the process-global
    /// <see cref="SecurityHelper.IsAdministratorCore"/> seam, which is why they join
    /// <see cref="CoreOsIntegrationCollection"/> instead of running in parallel with the rest of the suite.
    /// </summary>
    [Collection(CoreOsIntegrationCollection.Name)]
    public class ProtectedKeyProviderOwnerIntegrationTests : TempDirectoryTestBase
    {
        private const string NotElevatedSkipReason = "Handing a file to BUILTIN\\Administrators requires an elevated process.";

        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier ForeignSid = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);

        #region Owner Check Tests

        [Fact]
        public void GetKey_ElevatedRunAndKeyFileOwnedByAnotherPrincipal_TakesOwnershipAndReHardensTheAcl()
        {
            if (!SecurityHelper.IsAdministrator()) return; // NotElevatedSkipReason

            // Arrange
            var keyPath = Path.Combine(TempDirectory, "foreign_owner.key");
            var ivPath = Path.Combine(TempDirectory, "foreign_owner.iv");
            var expectedKey = CreateKeyOwnedByCurrentUserWithForeignAce(keyPath, ivPath, out var currentUserSid);

            var originalSeam = SecurityHelper.IsAdministratorCore;
            SecurityHelper.IsAdministratorCore = () => true;
            byte[] key;

            try
            {
                // Act
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    key = provider.GetKey();
                }
            }
            finally
            {
                SecurityHelper.IsAdministratorCore = originalSeam;
            }

            // Assert: the key is still loaded, the file is handed over and the foreign entry is gone
            Assert.Equal(expectedKey, key);
            var acl = new FileInfo(keyPath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            Assert.Equal(AdministratorsSid, acl.GetOwner(typeof(SecurityIdentifier)));
            Assert.DoesNotContain(ExplicitRules(acl), rule => ForeignSid.Equals(rule.IdentityReference));
        }

        [Fact]
        public void GetKey_UnelevatedRunAndKeyFileOwnedByAnotherPrincipal_LoadsTheKeyAndLeavesTheFileUnchanged()
        {
            // Arrange
            var keyPath = Path.Combine(TempDirectory, "foreign_owner_unelevated.key");
            var ivPath = Path.Combine(TempDirectory, "foreign_owner_unelevated.iv");
            var expectedKey = CreateKeyOwnedByCurrentUserWithForeignAce(keyPath, ivPath, out var currentUserSid);

            var originalSeam = SecurityHelper.IsAdministratorCore;
            SecurityHelper.IsAdministratorCore = () => false;
            byte[] key;

            try
            {
                // Act
                using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
                {
                    key = provider.GetKey();
                }
            }
            finally
            {
                SecurityHelper.IsAdministratorCore = originalSeam;
            }

            // Assert: an unelevated read works as before and changes neither the owner nor the DACL
            Assert.Equal(expectedKey, key);
            var acl = new FileInfo(keyPath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            Assert.Equal(currentUserSid, acl.GetOwner(typeof(SecurityIdentifier)));
            Assert.Contains(ExplicitRules(acl), rule => ForeignSid.Equals(rule.IdentityReference));
        }

        [Fact]
        public void GetKey_ElevatedRunAndKeyFileIsASymbolicLink_LoadsTheKeyAndLeavesTheTargetUnchanged()
        {
            if (!SecurityHelper.IsAdministrator()) return; // NotElevatedSkipReason

            // Arrange: a real key file owned by the current user with a foreign ACE, and a link to it that the provider is pointed at
            var targetKeyPath = Path.Combine(TempDirectory, "link_target.key");
            var targetIvPath = Path.Combine(TempDirectory, "link_target.iv");
            var expectedKey = CreateKeyOwnedByCurrentUserWithForeignAce(targetKeyPath, targetIvPath, out var currentUserSid);

            var linkKeyPath = Path.Combine(TempDirectory, "link.key");
            var linkIvPath = Path.Combine(TempDirectory, "link.iv");
            CreateFileSymbolicLink(linkKeyPath, targetKeyPath);

            // The link gets the same owner and foreign entry as its target, so the guard is observable on either of them
            var linkInfo = new FileInfo(linkKeyPath);
            Assert.True((linkInfo.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint, "the key path is a reparse point");
            var linkArranged = linkInfo.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            linkArranged.SetOwner(currentUserSid);
            linkArranged.AddAccessRule(new FileSystemAccessRule(ForeignSid, FileSystemRights.Read, AccessControlType.Allow));
            linkInfo.SetAccessControl(linkArranged);

            var originalSeam = SecurityHelper.IsAdministratorCore;
            SecurityHelper.IsAdministratorCore = () => true;
            byte[] key;

            try
            {
                // Act
                using (var provider = new ProtectedKeyProvider(linkKeyPath, linkIvPath))
                {
                    key = provider.GetKey();
                }
            }
            finally
            {
                SecurityHelper.IsAdministratorCore = originalSeam;
            }

            // Assert: the key still loads through the link, and neither the link nor the file it points at changes owner or loses its foreign entry
            Assert.Equal(expectedKey, key);
            foreach (var path in new[] { targetKeyPath, linkKeyPath })
            {
                var acl = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                Assert.Equal(currentUserSid, acl.GetOwner(typeof(SecurityIdentifier)));
                Assert.Contains(ExplicitRules(acl), rule => ForeignSid.Equals(rule.IdentityReference));
            }
        }

        #endregion

        #region Test Lifecycle

        /// <summary>
        /// Generates a key file, then hands it to the current user's own SID, which any token may set as owner, and adds
        /// an explicit entry for a principal that is neither Administrators nor Local System.
        /// </summary>
        /// <param name="keyPath">The key file path.</param>
        /// <param name="ivPath">The IV file path.</param>
        /// <param name="currentUserSid">Receives the SID the file is handed to.</param>
        /// <returns>The key the file holds.</returns>
        private static byte[] CreateKeyOwnedByCurrentUserWithForeignAce(string keyPath, string ivPath, out SecurityIdentifier currentUserSid)
        {
            byte[] key;
            using (var provider = new ProtectedKeyProvider(keyPath, ivPath))
            {
                key = provider.GetKey();
            }

            using (var identity = WindowsIdentity.GetCurrent())
            {
                currentUserSid = identity.User;
            }

            // The arrangement means nothing when the current user is itself one of the administrative principals
            Assert.NotEqual(AdministratorsSid, currentUserSid);
            Assert.NotEqual(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), currentUserSid);

            var file = new FileInfo(keyPath);
            var acl = file.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            acl.SetOwner(currentUserSid);
            acl.AddAccessRule(new FileSystemAccessRule(ForeignSid, FileSystemRights.Read, AccessControlType.Allow));
            file.SetAccessControl(acl);

            var arranged = file.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            Assert.Equal(currentUserSid, arranged.GetOwner(typeof(SecurityIdentifier)));
            Assert.Contains(ExplicitRules(arranged), rule => ForeignSid.Equals(rule.IdentityReference));

            return key;
        }

        /// <summary>
        /// Creates a file symbolic link with the <c>mklink</c> built-in of <c>cmd.exe</c>, because .NET Framework has no
        /// equivalent of <c>File.CreateSymbolicLink</c>. Creating the link needs an elevated process.
        /// </summary>
        /// <param name="linkPath">The path of the link to create.</param>
        /// <param name="targetPath">The file the link points at.</param>
        private static void CreateFileSymbolicLink(string linkPath, string targetPath)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink \"{linkPath}\" \"{targetPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using (var process = System.Diagnostics.Process.Start(psi))
            {
                var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, $"mklink \"{linkPath}\" \"{targetPath}\" failed: {output}");
            }
        }

        /// <summary>
        /// Lists the explicit entries of a file's DACL.
        /// </summary>
        /// <param name="acl">The file's security descriptor.</param>
        /// <returns>The explicit access rules, with their principals as SIDs.</returns>
        private static List<FileSystemAccessRule> ExplicitRules(FileSecurity acl)
            => acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();

        #endregion
    }
}
