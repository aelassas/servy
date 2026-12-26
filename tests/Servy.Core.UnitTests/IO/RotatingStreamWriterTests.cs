using Microsoft.Win32.SafeHandles;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.IO;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Core.UnitTests.IO
{
    public class RotatingStreamWriterTests : TempDirectoryTestBase
    {
        private readonly string _logFilePath;

        public RotatingStreamWriterTests()
        {
            _logFilePath = Path.Combine(TempDirectory, "test.log");
        }

        // Helper to construct per the constructor signature
        private RotatingStreamWriter CreateWriter(
            string path,
            bool enableSizeRotation = true,
            long rotationSizeInBytes = 1024,
            bool enableDateRotation = false,
            DateRotationType dateRotationType = DateRotationType.Daily,
            int maxRotations = 0,
            bool useLocalTimeForRotation = false,
            Func<DateTime> timeProvider = null)
        {
            return new RotatingStreamWriter(
                path,
                enableSizeRotation,
                rotationSizeInBytes,
                enableDateRotation,
                dateRotationType,
                maxRotations,
                useLocalTimeForRotation,
                timeProvider);
        }

        [Fact]
        public void Constructor_InvalidPath_ThrowsArgumentException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentException>(() => CreateWriter(null, true, 100));
            Assert.Throws<ArgumentException>(() => CreateWriter("", true, 100));
            Assert.Throws<ArgumentException>(() => CreateWriter("    ", true, 100));
        }

        [Fact]
        public void Constructor_CreatesDirectoryIfNotExists()
        {
            // Arrange
            var newDir = Path.Combine(TempDirectory, "newfolder");
            var newFile = Path.Combine(newDir, "file.log");

            Assert.False(Directory.Exists(newDir));

            // Act
            using (var writer = CreateWriter(newFile, true, 100))
            {
                // Just ensure no exception and directory created
            }

            // Assert
            Assert.True(Directory.Exists(newDir));
        }

        [Fact]
        public void Constructor_NoParentDirectory_DoesNotThrow()
        {
            // Arrange
            var newFile = "file.log";

            // Act
            var exception = Record.Exception(() =>
            {
                using (var writer = CreateWriter(newFile, true, 100)) { }
            });

            // Assert
            Assert.Null(exception); // passes if no exception was thrown
        }

        // --- Lazy Initialization Tests ---

        [Fact]
        public void LazyInitialization_Write_DoesNotCreateFileUntilCalled()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "lazy_write.txt");

            // Act & Assert
            using (var writer = CreateWriter(filePath, true, 10))
            {
                // File shouldn't exist right after instantiation
                Assert.False(File.Exists(filePath), "File should not exist yet");

                writer.Write("123");

                // File should exist after the first interaction
                Assert.True(File.Exists(filePath), "File should exist after write");
            }
        }

        [Fact]
        public void LazyInitialization_WriteLine_DoesNotCreateFileUntilCalled()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "lazy_writeline.txt");

            // Act & Assert
            using (var writer = CreateWriter(filePath, true, 10))
            {
                Assert.False(File.Exists(filePath), "File should not exist yet");

                writer.WriteLine("123");

                Assert.True(File.Exists(filePath), "File should exist after write");
            }
        }

        [Fact]
        public void LazyInitialization_RecreatesWriterAfterRotation()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "lazy_rotate.txt");

            // Act
            using (var writer = CreateWriter(filePath, true, 5, false, DateRotationType.Daily, 0))
            {
                writer.Write("123456"); // Triggers rotation, file is moved

                // The first write crossed the 5-byte limit, so the rotation closed the writer and renamed the file
                Assert.False(File.Exists(filePath), "Original file should have been moved");

                writer.Write("789"); // Triggers lazy init; a NEW file handle is opened here
            } // <--- The handle is officially closed here

            // Assert
            Assert.True(File.Exists(filePath), "Original file should have been recreated by lazy init");
            Assert.Contains("789", File.ReadAllText(filePath));
        }

        // --- End Lazy Init Tests ---

        [Fact]
        public void GenerateUniqueFileName_ThrowsArgumentException_WhenPathHasNoDirectory()
        {
            // Arrange
            string fileName = $"test_file_{Guid.NewGuid()}.txt";

            // We must actually create the file so File.Exists(basePath) returns true
            File.WriteAllText(fileName, "dummy content");

            try
            {
                // Act & Assert
                // Path.GetDirectoryName("filename.txt") returns null or string.Empty
                // depending on the .NET runtime version, triggering the check.
                Assert.Throws<ArgumentException>(() => InvokeGenerateUniqueFileName(fileName));
            }
            finally
            {
                // Cleanup: Always delete physical files created during tests
                if (File.Exists(fileName))
                {
                    File.Delete(fileName);
                }
            }
        }

        [Fact]
        public void GenerateUniqueFileName_FileDoesNotExist_ReturnsOriginalPath()
        {
            // Arrange
            var path = Path.Combine(TempDirectory, "log.txt");

            // Act
            var result = InvokeGenerateUniqueFileName(path);

            // Assert
            Assert.Equal(path, result);
        }

        [Fact]
        public void GenerateUniqueFileName_FileExists_AppendsNumber()
        {
            // Arrange
            var path = Path.Combine(TempDirectory, "log.txt");
            File.WriteAllText(path, "dummy"); // create first file

            var first = InvokeGenerateUniqueFileName(path);
            File.WriteAllText(first, "dummy"); // create second file

            // Act
            var second = InvokeGenerateUniqueFileName(path);

            // Assert
            Assert.Equal(Path.Combine(TempDirectory, "log.(2).txt"), second);
        }

        [Fact]
        [Trait("Category", "Stress")]
        public void GenerateUniqueFileName_ShouldThrowIOException_WhenMaxRetryLimitExceeded()
        {
            // Arrange
            string fileName = "testlog.txt";
            string basePath = Path.Combine(TempDirectory, fileName);
            string namePart = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);

            // Create the base file
            File.WriteAllText(basePath, "initial content");

            // Create 10,000 colliding files: testlog.(1).txt to testlog.(10000).txt
            // Note: On modern SSDs, creating 10k empty files takes ~1-2 seconds.
            int max = AppConfig.RotatingStreamWriterMaxUniqueFilenameRetries;
            for (int i = 1; i <= max; i++)
            {
                string collisionPath = Path.Combine(TempDirectory, $"{namePart}.({i}){extension}");
                File.WriteAllText(collisionPath, string.Empty);
            }

            // Act & Assert
            // Custom utility unwraps TargetInvocationException automatically via ExceptionDispatchInfo,
            // so we assert directly on IOException.
            var exception = Assert.Throws<IOException>(() =>
                TestReflection.InvokeNonPublicStatic(typeof(RotatingStreamWriter), "GenerateUniqueFileName", new object[] { basePath }));

            Assert.Contains($"after {max} attempts", exception.Message);
        }

        [Theory]
        [InlineData("App.20260325_001611.log", "App.20260325_001611.(1).log")] // Sandwich case
        [InlineData("App.20260325_001611", "App.20260325_001611.(1)")]         // Suffix case
        [InlineData("data.txt", "data.(1).txt")]                               // Standard file
        [InlineData("archive.123", "archive.(1).123")]                         // Short numeric ext (not timestamp)
        public void HandlesCollisions_BasedOnExtensionType(string fileName, string expectedName)
        {
            // Arrange
            var basePath = Path.Combine(TempDirectory, fileName);
            var expectedPath = Path.Combine(TempDirectory, expectedName);
            File.WriteAllText(basePath, "dummy"); // Create the collision

            // Act
            var result = InvokeGenerateUniqueFileName(basePath);

            // Assert
            Assert.Equal(expectedPath, result);
        }

        [Fact]
        public void IncrementsCounter_WhenMultipleCollisionsExist()
        {
            // Arrange
            var fileName = "App.20260325_001611.log";
            var basePath = Path.Combine(TempDirectory, fileName);

            File.WriteAllText(basePath, "orig");
            File.WriteAllText(Path.Combine(TempDirectory, "App.20260325_001611.(1).log"), "coll1");

            var expectedPath = Path.Combine(TempDirectory, "App.20260325_001611.(2).log");

            // Act
            var result = InvokeGenerateUniqueFileName(basePath);

            // Assert
            Assert.Equal(expectedPath, result);
        }

        [Fact]
        public void Rotate_CreatesRotatedFileAndNewWriter()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "rotate.txt");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, true, 5, false, DateRotationType.Daily, 0, false, () => fixedTime))
            {
                writer.WriteLine("123"); // 3 characters plus CRLF reach the 5-byte limit: this write rotates
                writer.Write("456");    // recreates the base file through lazy initialization

                // Assert
                Assert.True(File.Exists(filePath)); // new file recreated

                var rotatedFiles = Directory.GetFiles(TempDirectory, "rotate.*.txt").Where(f => !f.EndsWith("rotate.txt")).ToList();
                Assert.NotEmpty(rotatedFiles);

                // Assert precisely against the frozen time
                Assert.Contains(fixedTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture), rotatedFiles[0]);
            }

            var latestRotatedFile = Directory.GetFiles(TempDirectory, "rotate.*.txt")
                    .Select(f => new FileInfo(f))
                    .Where(f => !f.Name.Equals("rotate.txt"))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();

            Assert.NotNull(latestRotatedFile);
            var content = File.ReadAllText(latestRotatedFile.FullName);
            Assert.Contains("123", content);
        }

        [Fact]
        public void Flush_WhenWriterIsNotNull_CallsUnderlyingFlush()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "test.txt");

            // Act & Assert
            using (var writer = CreateWriter(filePath, true, 10))
            {
                writer.WriteLine("hello"); // initializes lazy writer
                writer.Flush();

                // LOCK-SAFE FLUSH VERIFICATION: Open the file handle explicitly using FileShare.ReadWrite
                // to respect the writer's active Win32 lock configuration. This enables reading the content
                // snapshot while the stream is open, proving Flush() pushed the bytes down to the file.
                string content;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    content = sr.ReadToEnd();
                }

                // The writer ends the line with Environment.NewLine, so the expected text does too
                Assert.Equal("hello" + Environment.NewLine, content);
            }
        }

        [Fact]
        public void Flush_WhenWriterIsNull_DoesNothing()
        {
            // Arrange
            var path = Path.Combine(TempDirectory, "test.txt");
            using (var writer = CreateWriter(path, true, 10))
            {
                // Act
                // Calling Flush should not throw
                var exception = Record.Exception(() => writer.Flush());

                // Assert
                Assert.Null(exception);
                Assert.False(File.Exists(path), "Flush must not lazily initialize the writer, so the file stays uncreated.");
            }
        }

        private string InvokeGenerateUniqueFileName(string path)
        {
            // Arrange & Act
            return (string)TestReflection.InvokeNonPublicStatic(typeof(RotatingStreamWriter), "GenerateUniqueFileName", new object[] { path });
        }

        [Fact]
        public void Write_ThaiBuddhistCulture_RotatedFileNameHasTheGregorianYear()
        {
            // Arrange
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);
            var previous = CultureInfo.CurrentCulture;

            // Act
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("th-TH");
                Assert.Equal("2569", fixedTime.ToString("yyyy", CultureInfo.CurrentCulture)); // guards the premise
                using (var writer = new RotatingStreamWriter(_logFilePath, true, 5, false, DateRotationType.Daily, 0, false, () => fixedTime))
                {
                    writer.Write("123456");
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }

            // Assert
            Assert.True(File.Exists(Path.Combine(TempDirectory, "test.20260419_120000.log")));
        }

        [Fact]
        public void WriteLine_DisposedWhileTheWriteWaitsForARotation_DoesNotReopenTheFile()
        {
            // Arrange
            var writer = new RotatingStreamWriter(_logFilePath, true, 1024, false, DateRotationType.Daily, 0, false);
            writer.RotationWaitTimeoutMs = 2 * TestTimeouts.CiGenerousMs; // only the pulse below may end the wait
            var gate = TestReflection.GetField<object>(writer, "_lock");
            TestReflection.SetField(writer, "_rotationInProgress", true);
            var caller = new Thread(() => writer.WriteLine("line after the dispose")) { IsBackground = true };
            caller.Start();
            Assert.True(SpinWait.SpinUntil(() => (caller.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.CiGenerous), "The write never waited for the rotation.");

            // Act
            // The lock is held throughout, so Dispose finishes before the waiting write wakes up
            lock (gate)
            {
                TestReflection.SetField(writer, "_rotationInProgress", false);
                writer.Dispose();
                Monitor.PulseAll(gate);
            }

            // Assert
            Assert.True(caller.Join(TestTimeouts.CiGenerous), "The end of the rotation did not release the write.");
            Assert.False(File.Exists(_logFilePath), "A disposed writer must not reopen the log file.");
        }

        [Fact]
        public void RotationWaitTimeoutMs_NotSet_IsTheConfiguredWait()
        {
            // Arrange: a writer as production builds it, with the wait left at its default
            using (var writer = new RotatingStreamWriter(_logFilePath, false, 0, false, DateRotationType.Daily, 0, false))
            {
                // Act: read the wait a write uses when it meets a rotation
                var wait = writer.RotationWaitTimeoutMs;

                // Assert: a write waits this long for the rotation before the line is skipped
                Assert.Equal(AppConfig.LogRotationWaitTimeoutMs, wait);
            }
        }

        [Fact]
        public void Dispose_IsIdempotent_AndDoesNotCrashOnSubsequentCalls()
        {
            // Arrange
            var writer = new RotatingStreamWriter(_logFilePath, true, 1000, false, DateRotationType.Daily, 0, false);
            writer.WriteLine("Initial log entry");

            // Act
            writer.Dispose();

            var ex1 = Record.Exception(() => writer.WriteLine("Line after disposal"));
            Assert.Null(ex1);

            // Dispose again
            var ex2 = Record.Exception(writer.Dispose);

            // Assert
            Assert.Null(ex2);
            Assert.DoesNotContain("Line after disposal", File.ReadAllText(_logFilePath));
        }

        [Fact]
        public void GenerateUniqueFileName_ReturnsNonExistingFileName()
        {
            // Arrange
            using (var writer = CreateWriter(_logFilePath, true, 1000))
            {
                var basePath = Path.Combine(TempDirectory, "file.log");
                File.WriteAllText(basePath, "test");
                File.WriteAllText(Path.Combine(TempDirectory, "file.(1).log"), "test");
                File.WriteAllText(Path.Combine(TempDirectory, "file.(2).log"), "test");

                // Act
                var uniqueName = (string)TestReflection.InvokeNonPublicStatic(typeof(RotatingStreamWriter), "GenerateUniqueFileName", new object[] { basePath });

                // Assert
                Assert.Equal(Path.Combine(TempDirectory, "file.(3).log"), uniqueName);
            }
        }

        [Fact]
        public void WriteLine_DoesNotRotate_WhenRotationSizeZero()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "zero.txt");

            // Act
            using (var writer = CreateWriter(filePath, true, 0))
            {
                writer.WriteLine("Hello");
            }

            // Assert
            Assert.True(File.Exists(filePath));
            var rotatedFiles = Directory.GetFiles(TempDirectory, "zero.*.txt").Where(f => !f.EndsWith("zero.txt"));
            Assert.Empty(rotatedFiles);
        }

        [Fact]
        public void WriteLine_DoesNotRotate_WhenFileSmallerThanRotationSize()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "small.txt");

            // Act
            using (var writer = CreateWriter(filePath, true, 1024))
            {
                writer.WriteLine("small");
            }

            // Assert
            Assert.True(File.Exists(filePath));
            var rotatedFiles = Directory.GetFiles(TempDirectory, "small.*.txt").Where(f => !f.EndsWith("small.txt"));
            Assert.Empty(rotatedFiles);
        }

        [Fact]
        public void WriteLine_Rotates_WhenFileExceedsRotationSize()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "rotate2.txt");

            // Act
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 5))
            {
                writer.WriteLine("12345"); // 5 characters plus the line terminator: over the 5-byte limit, so this write rotates
                writer.Flush();
                writer.WriteLine("12");    // write to newly initialized stream file
                writer.Flush();
            }

            // Assert
            // 1. Ensure the active tracking file base structure was cleanly recreated
            Assert.True(File.Exists(filePath));

            // 2. Firm Validation: Target the middle-timestamp layout and explicitly filter out
            // the base tracking path to verify a genuine archival stream rotation took place.
            var rotatedFiles = Directory.GetFiles(TempDirectory, "rotate2.*.txt")
                                        .Where(f => !f.EndsWith("rotate2.txt", StringComparison.OrdinalIgnoreCase))
                                        .ToList();

            Assert.NotEmpty(rotatedFiles);

            // Optional: Confirm that the archived file contains our pre-rotated block
            var historicalContent = File.ReadAllText(rotatedFiles.First());
            Assert.Contains("12345", historicalContent);
        }

        [Fact]
        public void Write_WhenWriterIsNull_DoesNothingAfterDisposal()
        {
            // Arrange
            var path = Path.Combine(TempDirectory, "test.txt");
            var writer = CreateWriter(path, true, 10);
            writer.Dispose();

            // Act
            var exception = Record.Exception(() => writer.Write("12345"));

            // Assert
            Assert.Null(exception);
            Assert.False(File.Exists(path), "A disposed writer must not lazily create the file.");
        }

        /// <summary>
        /// Another process can empty the log while the writer holds it open. The next line must start at the new
        /// end of the file, not at the old offset behind a run of NUL bytes.
        /// </summary>
        [Fact]
        public void WriteLine_FileEmptiedByAnotherProcess_WritesAtTheNewEndOfFile()
        {
            // Arrange
            using (var writer = CreateWriter(_logFilePath))
            {
                writer.WriteLine("line before the file is emptied");
                using (new FileStream(_logFilePath, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { }

                // Act
                writer.WriteLine("next line");
            }

            // Assert
            Assert.Equal("next line" + Environment.NewLine, File.ReadAllText(_logFilePath));
        }

        [Fact]
        public void EnforceMaxRotations_CoversAllBranches()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            File.WriteAllText(baseLog, "base");

            using (var writer = CreateWriter(baseLog, true, 1000))
            {
                writer.Write(""); // force file creation

                // ---- BRANCH 2: Glob noise ----
                // Neither noise file matches the "service.*.log" search pattern, so Directory.GetFiles
                // never returns them and the filter lambda is not what keeps them alive. The lambda's own
                // timestamp check is pinned by EnforceMaxRotations_GlobMatchWithoutRotationStamp_IsNeverDeleted.
                string f1 = Path.Combine(TempDirectory, "service.20260325_000001.log");
                string noise1 = Path.Combine(TempDirectory, "service_backup.log");
                string noise2 = Path.Combine(TempDirectory, "service.20260325.txt");

                File.WriteAllText(f1, "valid");
                File.WriteAllText(noise1, "noise");
                File.WriteAllText(noise2, "noise");

                // ---- BRANCH 1: _maxRotations <= 0 means unlimited, so nothing is ever deleted ----
                // Exercised with rotated files already on disk: without the early return the
                // "count <= maxRotations" check is false and every rotated file gets deleted.
                string f0 = Path.Combine(TempDirectory, "service.20260325_000000.log");
                File.WriteAllText(f0, "oldest");
                File.SetLastWriteTimeUtc(f0, DateTime.UtcNow.AddHours(-1));

                TestReflection.SetField(writer, "_maxRotations", 0);
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                Assert.True(File.Exists(f0), "maxRotations 0 means unlimited; no rotated file may be deleted.");
                Assert.True(File.Exists(f1));

                // Remove the extra rotated file again so the branch 3 and 4 counts are unchanged
                File.Delete(f0);

                // ---- BRANCH 3: rotatedFiles.Count <= _maxRotations ----
                TestReflection.SetField(writer, "_maxRotations", 5);
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                Assert.True(File.Exists(f1));
                Assert.True(File.Exists(noise1));
                Assert.True(File.Exists(noise2));

                // ---- BRANCH 4: Deletion happens (rotatedFiles.Count > _maxRotations) ----
                string f2 = Path.Combine(TempDirectory, "service.20260325_000002.log");
                File.WriteAllText(f2, "valid2");
                File.SetLastWriteTimeUtc(f1, DateTime.UtcNow.AddMinutes(-10));
                File.SetLastWriteTimeUtc(f2, DateTime.UtcNow);

                TestReflection.SetField(writer, "_maxRotations", 1);
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                Assert.True(File.Exists(f2));     // Kept (newest)
                Assert.False(File.Exists(f1));    // Deleted
                Assert.True(File.Exists(noise1));
                Assert.True(File.Exists(noise2));

                // ---- BRANCH 5: Deletion Failure (IOException) ----
                File.WriteAllText(f1, "recreate");
                File.SetLastWriteTimeUtc(f1, DateTime.UtcNow.AddMinutes(-10));

                // Act & Assert
                using (var locked = new FileStream(f1, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var ex = Record.Exception(() => TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations"));
                    Assert.Null(ex); // Resilient against locks
                }
            }
        }

        /// <summary>
        /// A file that matches the <c>service.*.log</c> search pattern but carries no rotation timestamp must
        /// never be deleted by retention. Only the lambda's final
        /// <c>_rotatedTimestampRegex.IsMatch(middle)</c> check - the #603 fix - keeps it out of the retention
        /// list, and without this case that line can be replaced with <c>return true;</c> with every test green.
        /// </summary>
        [Fact]
        public void EnforceMaxRotations_GlobMatchWithoutRotationStamp_IsNeverDeleted()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            File.WriteAllText(baseLog, "base");

            // Matches the "service.*.log" search pattern but carries no rotation timestamp.
            string unrelated = Path.Combine(TempDirectory, "service.backup.log");
            string older = Path.Combine(TempDirectory, "service.20260325_000001.log");
            string newer = Path.Combine(TempDirectory, "service.20260325_000002.log");
            File.WriteAllText(unrelated, "keep me");
            File.WriteAllText(older, "old");
            File.WriteAllText(newer, "new");

            // The unrelated file is the oldest, so it would be the first deletion if the filter let it through.
            File.SetLastWriteTimeUtc(unrelated, DateTime.UtcNow.AddHours(-1));
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(newer, DateTime.UtcNow);

            using (var writer = CreateWriter(baseLog, true, 1000, false, DateRotationType.Daily, 1))
            {
                writer.Write(""); // force file creation

                // Act
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");
            }

            // Assert
            Assert.True(File.Exists(unrelated), "A file without a rotation timestamp must never be deleted by retention.");
            Assert.True(File.Exists(newer), "The newest rotated file is within the retention limit.");
            Assert.False(File.Exists(older), "The pass must still run and delete the expired rotated file.");
        }

        /// <summary>
        /// Two logs can share a folder and the start of their name. Retention of one must not count or delete the
        /// rotated files of the other (#603).
        /// </summary>
        /// <param name="otherFile">A file that matches the search pattern but is not a rotated file of this log.</param>
        [Theory]
        [InlineData("service.err.20200101_000000.log")] // a rotated file of service.err.log
        [InlineData("service.20200101_000000.bak.log")] // a copy someone made of a rotated file
        public void EnforceMaxRotations_StampIsOnlyPartOfTheMiddle_FileIsNeverDeleted(string otherFile)
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            string other = Path.Combine(TempDirectory, otherFile);
            string newest = Path.Combine(TempDirectory, "service.20260325_000002.log");
            File.WriteAllText(other, "not a rotated file of service.log");
            File.WriteAllText(newest, "new");
            File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-1));
            File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);

            using (var writer = CreateWriter(baseLog, maxRotations: 1))
            {
                // Act
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");
            }

            // Assert
            Assert.True(File.Exists(other), "Retention may only delete the rotated files of its own log.");
            Assert.True(File.Exists(newest), "The newest rotated file is within the retention limit.");
        }

        [Fact]
        public void EnforceMaxRotations_UsesLocalTimeOrderingClock_WhenConfigured()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "local-time.log");
            File.WriteAllText(baseLog, "base");

            using (var writer = CreateWriter(baseLog, true, 1000, false, DateRotationType.Daily, 0, true))
            {
                writer.Write(""); // force file creation

                string older = Path.Combine(TempDirectory, "local-time.20260325_000001.log");
                string newer = Path.Combine(TempDirectory, "local-time.20260325_000002.log");

                File.WriteAllText(older, "old");
                File.WriteAllText(newer, "new");
                File.SetLastWriteTime(older, DateTime.Now.AddMinutes(-10));
                File.SetLastWriteTime(newer, DateTime.Now);

                // Act: the writer was built with useLocalTimeForRotation, so the ordering clock
                // is File.GetLastWriteTime rather than File.GetLastWriteTimeUtc.
                TestReflection.SetField(writer, "_maxRotations", 1);
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                // Assert
                Assert.True(File.Exists(newer), "Newest rotated file should be kept.");
                Assert.False(File.Exists(older), "Oldest rotated file should be deleted.");
            }
        }

        [Fact]
        public void EnforceMaxRotations_PartialDeletionFailure_IncrementsPassCounter()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "partial.log");
            File.WriteAllText(baseLog, "base");

            using (var writer = CreateWriter(baseLog, true, 1000, false, DateRotationType.Daily, 1))
            {
                writer.Write(""); // Trigger lazy init

                string oldRotated1 = Path.Combine(TempDirectory, "partial.20260325_000001.log");
                string oldRotated2 = Path.Combine(TempDirectory, "partial.20260325_000002.log");
                string newestRotated = Path.Combine(TempDirectory, "partial.20260325_000003.log");

                File.WriteAllText(oldRotated1, "old1");
                File.WriteAllText(oldRotated2, "old2");
                File.WriteAllText(newestRotated, "newest");

                File.SetLastWriteTimeUtc(oldRotated1, DateTime.UtcNow.AddMinutes(-20));
                File.SetLastWriteTimeUtc(oldRotated2, DateTime.UtcNow.AddMinutes(-10));
                File.SetLastWriteTimeUtc(newestRotated, DateTime.UtcNow);

                // Lock oldRotated2 so its deletion fails, while oldRotated1 can be deleted
                using (var lockStream = new FileStream(oldRotated2, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    // Act: Run EnforceMaxRotations where maxRotations=1
                    TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                    // Assert: Counter should be 1 because oldRotated2 could not be deleted
                    int consecutiveFailures = TestReflection.GetField<int>(writer, "_consecutiveDeletionFailures");
                    Assert.Equal(1, consecutiveFailures);
                    Assert.False(File.Exists(oldRotated1)); // Deleted successfully
                    Assert.True(File.Exists(oldRotated2));  // Failed to delete
                }

                // Subsequent successful pass where all expired files are removed
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");
                int consecutiveFailuresAfterSuccess = TestReflection.GetField<int>(writer, "_consecutiveDeletionFailures");
                Assert.Equal(0, consecutiveFailuresAfterSuccess);
                Assert.False(File.Exists(oldRotated2));
            }
        }

        [Theory]
        [InlineData("20260325_000001.(1)")]
        [InlineData("20260325_000001.(1).(2)")]
        public void EnforceMaxRotations_ExpiredFileHasCollisionSuffix_IsDeleted(string middle)
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            string expired = Path.Combine(TempDirectory, $"service.{middle}.log");
            string newest = Path.Combine(TempDirectory, "service.20260325_000002.log");
            File.WriteAllText(expired, "old");
            File.WriteAllText(newest, "new");
            File.SetLastWriteTimeUtc(expired, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);

            using (var writer = CreateWriter(baseLog, maxRotations: 1))
            {
                // Act
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");
            }

            // Assert
            Assert.False(File.Exists(expired), "A rotated file with a collision suffix counts as a rotated file.");
            Assert.True(File.Exists(newest), "The newest rotated file is within the retention limit.");
        }

        /// <summary>
        /// Two rotations in the same second give the later file a collision suffix, which sorts before the plain name.
        /// Retention must go by the time of the last write, not by the name.
        /// </summary>
        [Fact]
        public void EnforceMaxRotations_NameOrderDiffersFromTimeOrder_KeepsTheFileWrittenLast()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            string older = Path.Combine(TempDirectory, "service.20260325_000001.log");
            string newer = Path.Combine(TempDirectory, "service.20260325_000001.(1).log");
            File.WriteAllText(older, "old");
            File.WriteAllText(newer, "new");
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(newer, DateTime.UtcNow);

            using (var writer = CreateWriter(baseLog, maxRotations: 1))
            {
                // Act
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");
            }

            // Assert
            Assert.True(File.Exists(newer), "The file written last must be kept.");
            Assert.False(File.Exists(older), "The file written first is the expired one.");
        }

        [Fact]
        public void EnforceMaxRotations_WithinTheLimitAgain_ResetsTheFailureCounter()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "service.log");
            string kept = Path.Combine(TempDirectory, "service.20260325_000001.log");
            File.WriteAllText(kept, "kept");

            using (var writer = CreateWriter(baseLog, maxRotations: 1))
            {
                TestReflection.SetField(writer, "_consecutiveDeletionFailures", AppConfig.LogRotationDeletionFailureEscalationThreshold - 1);

                // Act
                // One rotated file and a limit of one, so there is nothing to delete
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                // Assert
                Assert.Equal(0, TestReflection.GetField<int>(writer, "_consecutiveDeletionFailures"));
                Assert.True(File.Exists(kept));
            }
        }

        [Fact]
        public void EnforceMaxRotations_NoExtension_CoversIsNullOrEmpty()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "plainfile");
            File.WriteAllText(baseLog, "base");

            using (var writer = CreateWriter(baseLog, true, 1000))
            {
                writer.Write(""); // Trigger lazy init

                string f1 = Path.Combine(TempDirectory, "plainfile.20260325_000001");
                File.WriteAllText(f1, "rotated");
                File.SetLastWriteTimeUtc(f1, DateTime.UtcNow.AddMinutes(-10));

                TestReflection.SetField(writer, "_maxRotations", 1);

                string f2 = Path.Combine(TempDirectory, "plainfile.20260325_000002");
                File.WriteAllText(f2, "rotated2");
                File.SetLastWriteTimeUtc(f2, DateTime.UtcNow);

                // Act
                TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations");

                // Assert
                Assert.True(File.Exists(f2));
                Assert.False(File.Exists(f1));
            }
        }

        [Fact]
        public void EnforceMaxRotations_DeletionFails_DoesNotThrow()
        {
            // Arrange
            var logPath = Path.Combine(TempDirectory, "service.log");
            File.WriteAllText(logPath, "current");

            var rotated1 = Path.Combine(TempDirectory, "service.20260325_000001.log");
            File.WriteAllText(rotated1, "new");

            var rotated2 = Path.Combine(TempDirectory, "service.20260325_000002.log");
            File.WriteAllText(rotated2, "old");

            File.SetLastWriteTime(rotated1, DateTime.Now.AddMinutes(0));
            File.SetLastWriteTime(rotated2, DateTime.Now.AddMinutes(-1));

            // Set the size rotation limit threshold high (e.g., 100 * 1024 * 1024 bytes)
            // to prevent the writer from triggering an automatic internal rotation loop
            // during the writer.Write("") initialization pass.
            long safeSizeLimit = 100 * 1024 * 1024;

            using (var writer = CreateWriter(logPath, true, safeSizeLimit, false, DateRotationType.Daily, 1))
            {
                writer.Write(""); // create lazy file inner handle context without triggering auto-rotation

                // Mark the file read-only so File.Delete throws UnauthorizedAccessException
                // (the locked-file sibling in EnforceMaxRotations_CoversAllBranches covers IOException)
                File.SetAttributes(rotated2, FileAttributes.ReadOnly);

                // Act
                var ex = Record.Exception(() =>
                {
                    TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations", Array.Empty<object>());
                });

                // Assert
                Assert.Null(ex); // The untyped catch in EnforceMaxRotations swallows it and logs a warning

                // Reset attributes back to normal so the cleanup engine can purge the directory safely
                File.SetAttributes(rotated2, FileAttributes.Normal);
            }
        }

        [Fact]
        public void DateRotation_Daily_Rotates_WhenDateBoundaryCrossed()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "daily.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Daily, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", fixedTime.AddDays(-1));

                writer.WriteLine("rotate on daily boundary");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "daily.*.log").Where(f => !f.EndsWith("daily.log")).ToArray();
            Assert.NotEmpty(rotated);
            Assert.Contains(fixedTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture), rotated[0]);
        }

        [Fact]
        public void DateRotation_Weekly_Rotates_WhenYearBoundaryCrossed()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "weekly_year.log");

            // Frozen time provider to ensure deterministic execution across both calendar and
            // ISO week boundaries regardless of execution date.
            var frozenNow = new DateTime(2026, 1, 8); // Well past the first ISO week boundary of the new year
            Func<DateTime> timeProvider = () => frozenNow;

            // Act
            // Constructing the writer passing our deterministic time provider seam helper
            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Weekly, 0, timeProvider: timeProvider))
            {
                // Force an old date that crosses both the calendar year boundary and the 7-day interval check
                var dec30 = new DateTime(2025, 12, 30);

                TestReflection.SetField(writer, "_lastRotationDate", dec30);

                writer.WriteLine("rotate on year change");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "weekly_year.*.log").Where(f => !f.EndsWith("weekly_year.log")).ToArray();
            Assert.NotEmpty(rotated);
        }

        [Fact]
        public void DateRotation_Weekly_DoesNotRotate_OnSameWeek()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "weekly_same.log");

            // To prevent flakiness near the Monday 00:00 UTC ISO-week boundary,
            // calculate the previous hour relative to the current live clock day.
            // If today is Monday, subtracting 1 hour might fall into the previous week.
            // By adding 2 days if it's Monday, we push the test execution window safely into mid-week.
            var now = DateTime.UtcNow;
            if (now.DayOfWeek == DayOfWeek.Monday)
            {
                // If we are close to the boundary on Monday, we use an engineered safe anchor within the same week
                now = now.AddDays(2);
            }

            var recently = now.AddHours(-1);

            // Act
            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Weekly, 0))
            {
                // Explicitly align the last rotation date field to our safe mid-week anchor
                TestReflection.SetField(writer, "_lastRotationDate", recently);

                // _lastRotationDate was seeded above; the write below evaluates ShouldRotateByDate against it.
                writer.WriteLine("should not rotate");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "weekly_same.*.log").Where(f => !f.EndsWith("weekly_same.log"));
            Assert.Empty(rotated);
        }

        [Fact]
        public void DateRotation_Monthly_Rotates_WhenMonthBoundaryCrossed()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "monthly.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Monthly, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", fixedTime.AddMonths(-1));

                writer.WriteLine("rotate on monthly boundary");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "monthly.*.log").Where(f => !f.EndsWith("monthly.log")).ToArray();
            Assert.NotEmpty(rotated);
            Assert.Contains(fixedTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture), rotated[0]);
        }

        [Fact]
        public void DateRotation_Monthly_Rotates_WhenYearBoundaryCrossed()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "monthly.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Monthly, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", fixedTime.AddYears(-1));

                writer.WriteLine("rotate on monthly boundary");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "monthly.*.log").Where(f => !f.EndsWith("monthly.log")).ToArray();
            Assert.NotEmpty(rotated);
            Assert.Contains(fixedTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture), rotated[0]);
        }

        [Theory]
        // Weekly: clock set back from Monday 00:15 (ISO week 16) to Sunday 23:30 (ISO week 15) - the #3211 DST case.
        [InlineData(DateRotationType.Weekly, "2026-04-13T00:15:00", "2026-04-12T23:30:00")]
        // Monthly: clock set back from June 1st 00:05 to May 31st 23:50.
        [InlineData(DateRotationType.Monthly, "2026-06-01T00:05:00", "2026-05-31T23:50:00")]
        // Weekly: forward two days, same ISO week (Monday -> Wednesday, both week 16) and under 7 days.
        [InlineData(DateRotationType.Weekly, "2026-04-13T10:00:00", "2026-04-15T10:00:00")]
        // Monthly: forward two weeks inside the same month.
        [InlineData(DateRotationType.Monthly, "2026-06-01T00:05:00", "2026-06-15T10:00:00")]
        public void ShouldRotateByDate_WeeklyAndMonthly_DoNotRotate_OnBackwardClockOrSameWeek(DateRotationType type, string last, string now)
        {
            // Arrange
            // Explicit values rather than the live clock, so the Weekly arm's week comparison is
            // reached on every day of the week (see the closed #3605 flakiness on the live clock).
            var lastRotationDate = DateTime.SpecifyKind(DateTime.Parse(last, CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var nowUtc = DateTime.SpecifyKind(DateTime.Parse(now, CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var filePath = Path.Combine(TempDirectory, "no_rotate_" + type + ".log");

            using (var writer = CreateWriter(filePath, false, 0, true, type, 0))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationDate);

                // Act
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", new object[] { nowUtc });

                // Assert
                // Rows 1 and 2 pin the forward-only guards #3211 added; row 3 pins the negative side
                // of the week comparison, which no other test reaches deterministically.
                Assert.False(shouldRotate, $"{type} must not rotate from {last} to {now}.");
            }
        }

        [Fact]
        public void SizeAndDateRotation_SizePrecedence_WhenBothEnabled()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "sizeDate.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);
            var staleDate = fixedTime.AddDays(-1);

            // Both triggers are armed: writing 6 bytes exceeds the 5-byte limit AND _lastRotationDate is backdated a day.
            using (var writer = CreateWriter(filePath, true, 5, true, DateRotationType.Daily, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", staleDate);

                // Act
                writer.Write("123456");
                writer.Flush();

                // Assert size rotation took precedence: PrepareRotation was called via the size branch,
                // so ShouldRotateByDate was bypassed and _lastRotationDate was committed to fixedTime.
                var updatedRotationDate = TestReflection.GetField<DateTime>(writer, "_lastRotationDate");
                Assert.Equal(fixedTime, updatedRotationDate);
            }

            // Both triggers were armed, but the documented contract mandates exactly one rotation per write.
            var rotated = Directory.GetFiles(TempDirectory, "sizeDate.*.log")
                                   .Where(f => !f.EndsWith("sizeDate.log"))
                                   .ToArray();
            Assert.Single(rotated);
            Assert.Contains("123456", File.ReadAllText(rotated[0]));
        }

        [Fact]
        public void SizeAndDateRotation_DateWhenSizeNotExceeded()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "dateOnlyWhenSizeNotExceeded.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, true, 1024, true, DateRotationType.Daily, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", fixedTime.AddDays(-1));

                writer.WriteLine("date rotation hit");
                writer.Flush();
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "dateOnlyWhenSizeNotExceeded.*.log")
                                   .Where(f => !f.EndsWith("dateOnlyWhenSizeNotExceeded.log"))
                                   .ToArray();
            Assert.Single(rotated);
        }

        [Fact]
        public void ShouldRotateByDate_DefaultCase_ReturnsFalse()
        {
            // Arrange
            using (var writer = new RotatingStreamWriter("dummy.log", false, 1000, true, DateRotationType.Daily, 1, false))
            {
                // 1. Force an invalid enum value into the private field
                TestReflection.SetField(writer, "_dateRotationType", (DateRotationType)999);

                // 2. Act: Provide the required DateTime parameter (even for the default/invalid case)
                var args = new object[] { DateTime.UtcNow };
                var result = (bool)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // 3. Assert: An unrecognized rotation type should safely return false
                Assert.False(result);
            }
        }

        [Fact]
        public void Rotate_WhenFileIsLocked_SilentlyContinuesWithoutCrashing()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "locked_rotate.txt");

            using (var writer = new RotatingStreamWriter(filePath, true, 5, false, DateRotationType.Daily, 0, false))
            {
                writer.Write("init");
                writer.Flush();

                // Act
                using (var blocker = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var exception = Record.Exception(() =>
                    {
                        writer.Write("trigger_rotation");
                        writer.Flush();
                    });

                    // Assert
                    Assert.Null(exception);
                }

                var rotatedFiles = Directory.GetFiles(TempDirectory, "locked_rotate.*.txt")
                                           .Where(f => !f.EndsWith("locked_rotate.txt"))
                                           .ToList();
                Assert.Empty(rotatedFiles);
                Assert.True(File.Exists(filePath));
            }
        }

        [Fact]
        public void Rotate_WhenFileMissingOrEmpty_ReturnsEarly()
        {
            // Arrange: Set a small limit (5 bytes).
            var filePath = Path.Combine(TempDirectory, "missing_rotate.txt");

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 5))
            {
                // 1. Act: Case - File doesn't exist yet (Lazy Init)
                // Write("") opens the file through InitializeWriter before CheckRotation runs, so
                // CheckRotation sees an existing 0-byte file below the 5-byte limit and does not rotate.
                writer.Write("");
                writer.Flush();

                // Assert
                // At this point, the file exists but is 0 bytes.
                Assert.True(File.Exists(filePath));
                Assert.Equal(0, new FileInfo(filePath).Length);

                // 2. Act: Case - File exists but is empty
                // We call Write("") again. Internally, CheckRotation() is called.
                // It sees Length (0) < limit (5) and returns early.
                writer.Write("");
                writer.Flush();

                // Assert: Ensure no rotated file was generated
                var rotatedFiles = Directory.GetFiles(TempDirectory, "missing_rotate.*.txt");
                Assert.Empty(rotatedFiles);

                // Assert: The original file should still be 0 bytes
                Assert.Equal(0, new FileInfo(filePath).Length);
            }
        }

        // --- UseLocalTimeForRotation & Daily Rotation Branch Coverage ---

        [Fact]
        public void Constructor_InitializesLastRotationDate_CorrectlyForTimeZones()
        {
            // Arrange
            // Ensure file exists to test the "File.Exists" branch initialization pathways
            File.WriteAllText(_logFilePath, "content");
            var localWriteTime = File.GetLastWriteTime(_logFilePath);
            var utcWriteTime = File.GetLastWriteTimeUtc(_logFilePath);

            // Act & Assert: Test Local Time Branch Initialization Flow
            using (var localWriter = CreateWriter(_logFilePath, useLocalTimeForRotation: true))
            {
                var lastRot = TestReflection.GetField<DateTime>(localWriter, "_lastRotationDate");

                Assert.Equal(localWriteTime, lastRot);
                Assert.Equal(DateTimeKind.Local, lastRot.Kind);
            }

            // Act & Assert: Test UTC Time Branch Initialization Flow
            using (var utcWriter = CreateWriter(_logFilePath, useLocalTimeForRotation: false))
            {
                var lastRot = TestReflection.GetField<DateTime>(utcWriter, "_lastRotationDate");

                Assert.Equal(utcWriteTime, lastRot);
                Assert.Equal(DateTimeKind.Utc, lastRot.Kind);
            }
        }

        [Fact]
        public void DailyRotation_Local_RotatesWhenCalendarDayChanges()
        {
            // Arrange: Simulate a 1-hour gap crossing midnight in local time (23:00 to 00:00 next day)
            var lastRotation = new DateTime(2026, 4, 10, 23, 0, 0, DateTimeKind.Local);
            var nextDay = new DateTime(2026, 4, 11, 0, 0, 0, DateTimeKind.Local);

            using (var writer = CreateWriter(_logFilePath, enableDateRotation: true, useLocalTimeForRotation: true))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotation);

                // Act
                var args = new object[] { nextDay };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "Daily rotation in local time should trigger when crossing into a new calendar day.");
            }
        }

        [Fact]
        public void DailyRotation_Local_DST_FallBack_DoesNotTriggerDuplicateRotationOnSameDate()
        {
            // Arrange: Simulate the repeated hour of a DST fall-back. The local clock is set back,
            // so the second reading of the ambiguous 01:xx hour is EARLIER on the wall clock than
            // the first, while both readings are the same local calendar date. The two values have
            // to differ, or the assertion below only proves that a value is not later than itself.
            var initialRotationTime = new DateTime(2026, 10, 25, 1, 50, 0, DateTimeKind.Unspecified);
            var repeatedTimeAfterFallBack = new DateTime(2026, 10, 25, 1, 10, 0, DateTimeKind.Unspecified);

            using (var writer = CreateWriter(_logFilePath, enableDateRotation: true, useLocalTimeForRotation: true))
            {
                TestReflection.SetField(writer, "_lastRotationDate", initialRotationTime);

                // Act
                var args = new object[] { repeatedTimeAfterFallBack };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.False(shouldRotate, "DST fall-back within the same calendar date must not trigger a duplicate daily rotation.");
            }
        }

        [Fact]
        public void DailyRotation_Local_RotatesWhenNextCalendarDayIsReached()
        {
            // Arrange
            // The Daily arm compares only the calendar dates of the two values it is given; it
            // applies no minimum elapsed time and does no time-zone conversion.
            // April 10th, 10:00 AM
            var lastRotationUtc = new DateTime(2026, 4, 10, 10, 0, 0, DateTimeKind.Utc);

            // April 11th, 11:00 AM - a later calendar date, which is all the arm asks for.
            var nowUtc = lastRotationUtc.AddHours(25);

            using (var writer = CreateWriter(_logFilePath, enableDateRotation: true, useLocalTimeForRotation: true))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationUtc);

                // Act
                var args = new object[] { nowUtc };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "Rotation should trigger when crossing into a new calendar day.");
            }
        }

        [Fact]
        public void DailyRotation_RotatesAsSoonAsTheCalendarDayFlips()
        {
            // Arrange
            // Two seconds apart, across midnight: the Daily arm needs no minimum gap, only a
            // later calendar date.
            var lastRotationUtc = new DateTime(2026, 4, 10, 23, 59, 59, DateTimeKind.Utc);
            var nowUtc = new DateTime(2026, 4, 11, 0, 0, 1, DateTimeKind.Utc);

            using (var writer = CreateWriter(_logFilePath, enableDateRotation: true, useLocalTimeForRotation: false))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationUtc);

                // Act
                var args = new object[] { nowUtc };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "Daily rotation should trigger as soon as the calendar day flips.");
            }
        }

        [Fact]
        public void CheckRotation_UpdatesLastRotationDate_WithCorrectTimeZone()
        {
            // Arrange & Act & Assert: 1. Test Local Update
            // Set rotationSizeInBytes to 1 so the first write triggers CheckRotation() natively
            using (var localWriter = CreateWriter(_logFilePath, enableSizeRotation: true, rotationSizeInBytes: 1, useLocalTimeForRotation: true))
            {
                localWriter.Write("init"); // Exceeds 1 byte, triggering native rotation and updating the date

                var lastRot = TestReflection.GetField<DateTime>(localWriter, "_lastRotationDate");
                Assert.Equal(DateTimeKind.Local, lastRot.Kind);
            }

            // Arrange & Act & Assert: 2. Test UTC Update
            using (var utcWriter = CreateWriter(_logFilePath, enableSizeRotation: true, rotationSizeInBytes: 1, useLocalTimeForRotation: false))
            {
                utcWriter.Write("init"); // Exceeds 1 byte, triggering native rotation and updating the date

                var lastRot = TestReflection.GetField<DateTime>(utcWriter, "_lastRotationDate");
                Assert.Equal(DateTimeKind.Utc, lastRot.Kind);
            }
        }

        [Fact]
        public void ShouldRotateByDate_Daily_SameDay_ReturnsFalse()
        {
            // Arrange: Pick a fixed UTC point in time
            var nowUtc = new DateTime(2026, 4, 11, 10, 0, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(_logFilePath, enableDateRotation: true, dateRotationType: DateRotationType.Daily))
            {
                // Set last rotation to the same day
                TestReflection.SetField(writer, "_lastRotationDate", nowUtc.AddHours(-2));

                // Act: Pass nowUtc as the argument to the private method
                var args = new object[] { nowUtc };
                var result = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert: 10:00 AM is same day as 08:00 AM, should not rotate
                Assert.False(result, "Should not rotate if the calendar day has not changed.");
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CheckRotation_SizeRotation_TernaryCoverage(bool useLocal)
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, $"size_ternary_{useLocal}.log");

            // Act: Set size to 1 byte so any write triggers rotateBySize = true
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 1, useLocalTimeForRotation: useLocal))
            {
                writer.Write("trigger"); // This hits CheckRotation -> rotateBySize is true

                // Assert
                var lastRot = TestReflection.GetField<DateTime>(writer, "_lastRotationDate");
                Assert.Equal(useLocal ? DateTimeKind.Local : DateTimeKind.Utc, lastRot.Kind);
            }
        }

        /// <summary>
        /// A log file that does not exist yet takes its date rotation baseline from the writer's clock. An
        /// older baseline would rotate every new log right after its first line (#8688).
        /// </summary>
        [Fact]
        public void WriteLine_NewLogFileWithDateRotation_DoesNotRotateOnTheFirstWrite()
        {
            // Arrange
            // A clock far from the system clock, so only the writer's own time provider gives the expected value
            var now = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(_logFilePath, false, 0, true, DateRotationType.Daily, 0, false, () => now))
            {
                // Act
                writer.WriteLine("first line");

                // Assert
                Assert.Equal(now, TestReflection.GetField<DateTime>(writer, "_lastRotationDate"));
            }

            Assert.True(File.Exists(_logFilePath), "The first line of a new log must stay in the current file.");
            Assert.Empty(Directory.GetFiles(TempDirectory, "test.2*.log"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CheckRotation_DateRotation_TernaryCoverage(bool useLocal)
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, $"date_ternary_{useLocal}.log");

            // Act & Assert
            using (var writer = CreateWriter(filePath, enableDateRotation: true, dateRotationType: DateRotationType.Daily, useLocalTimeForRotation: useLocal))
            {
                writer.Write("init"); // Ensure file and writer exist

                // _lastRotationDate must be seeded from the same clock the writer's time provider uses,
                // otherwise the machine's UTC offset shifts the backdated value.
                DateTime fakePast = useLocal ? DateTime.Now.AddDays(-2) : DateTime.UtcNow.AddDays(-2);
                TestReflection.SetField(writer, "_lastRotationDate", fakePast);

                // Trigger write -> CheckRotation -> rotateByDate is true
                writer.Write("trigger rotation");

                // Assert
                var lastRot = TestReflection.GetField<DateTime>(writer, "_lastRotationDate");
                Assert.Equal(useLocal ? DateTimeKind.Local : DateTimeKind.Utc, lastRot.Kind);
            }
        }

        [Fact]
        public void WaitForRotationToSettle_WhenTimeoutExceeded_PreventsHandleAttachment()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "timeout_protection.log");
            File.WriteAllText(filePath, "initial log data");

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 5))
            {
                // Nothing here ever clears _rotationInProgress or pulses _lock, so every wait on the
                // gate runs to its full timeout - once in WriteLine below and once more in Dispose,
                // which also waits since #5526. Shorten the seam so the arm costs milliseconds
                // instead of the 15 s production default, twice over.
                writer.RotationWaitTimeoutMs = 50;

                // Trigger an initial write to initialize the stream
                writer.WriteLine("hello");

                // Simulate a closed writer state resulting from PrepareRotation()
                TestReflection.SetField(writer, "_writer", null);

                // Manually gate an in-flight rotation on disk
                TestReflection.SetField(writer, "_rotationInProgress", true);

                // Act: Attempt writing while rotation is marked in progress
                // WaitForRotationToSettle will time out after RotationWaitTimeoutMs and return false.
                writer.WriteLine("write_during_rotation_attempt");

                // Assert: The writer property must remain null because InitializeWriter was skipped during the timeout
                var currentWriter = TestReflection.GetField<StreamWriter>(writer, "_writer");
                Assert.Null(currentWriter);
            }
        }

        [Fact]
        public void WaitForRotationToSettle_WhenRotationCompletes_WakesBlockedWriterAndWritesLine()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "settle_wakeup.log");

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 1024 * 1024))
            {
                // Long enough that only a PulseAll, never the timeout, can release the blocked writer.
                // The timeout arm is what WaitForRotationToSettle_WhenTimeoutExceeded_PreventsHandleAttachment
                // above covers; this case is the other outcome of the same gate.
                writer.RotationWaitTimeoutMs = 10_000;
                writer.WriteLine("before_rotation");

                var gate = TestReflection.GetField<object>(writer, "_lock");
                TestReflection.SetField(writer, "_rotationInProgress", true);

                // Mimic WriteInternal's finally block: clear the gate flag and pulse under the lock.
                // The sleep only makes it likely that the writer is already inside Monitor.Wait when the
                // pulse arrives; if the releaser wins the race the writer never waits and the assertions
                // still hold, so the case cannot flake red.
                var releaser = new Thread(() =>
                {
                    Thread.Sleep(200);
                    lock (gate)
                    {
                        TestReflection.SetField(writer, "_rotationInProgress", false);
                        Monitor.PulseAll(gate);
                    }
                })
                {
                    IsBackground = true
                };
                releaser.Start();

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                // Act
                writer.WriteLine("after_rotation");
                stopwatch.Stop();
                releaser.Join();

                // Assert
                Assert.True(stopwatch.ElapsedMilliseconds < 5_000,
                    $"Writer was released by the timeout, not by the pulse ({stopwatch.ElapsedMilliseconds} ms).");
            }

            // The line is on disk only if WaitForRotationToSettle returned true after being woken;
            // the timeout arm returns false and WriteInternal drops the write.
            var content = File.ReadAllText(filePath);
            Assert.Contains("before_rotation", content);
            Assert.Contains("after_rotation", content);
        }

        /// <summary>
        /// Dispose and Flush must wait for a rotation that is moving the file, like a write does (#5526).
        /// </summary>
        /// <param name="dispose">Whether Dispose is called; otherwise Flush.</param>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DisposeAndFlush_RotationInProgress_WaitUntilItEnds(bool dispose)
        {
            // Arrange
            using (var writer = CreateWriter(_logFilePath))
            {
                writer.RotationWaitTimeoutMs = 2 * TestTimeouts.CiGenerousMs; // only the pulse below may end the wait
                var gate = TestReflection.GetField<object>(writer, "_lock");
                TestReflection.SetField(writer, "_rotationInProgress", true);
                var caller = new Thread(() =>
                {
                    if (dispose)
                    {
                        writer.Dispose();
                    }
                    else
                    {
                        writer.Flush();
                    }
                })
                {
                    IsBackground = true
                };

                // Act
                caller.Start();
                SpinWait.SpinUntil(() => !caller.IsAlive || (caller.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.CiGenerous);
                bool waitedForTheRotation = caller.IsAlive;
                lock (gate)
                {
                    TestReflection.SetField(writer, "_rotationInProgress", false);
                    Monitor.PulseAll(gate);
                }

                // Assert
                Assert.True(caller.Join(TestTimeouts.CiGenerous), "The end of the rotation did not release the call.");
                Assert.True(waitedForTheRotation, "The call returned while the rotation was still in progress.");
            }
        }

        /// <summary>
        /// A write that is woken while a rotation is still in progress must wait again, or it opens the file that is
        /// about to be archived (#1357).
        /// </summary>
        [Fact]
        public void WriteLine_WokenWhileARotationIsStillInProgress_WaitsAgain()
        {
            // Arrange
            using (var writer = CreateWriter(_logFilePath))
            {
                writer.RotationWaitTimeoutMs = 2 * TestTimeouts.CiGenerousMs; // only the pulse below may end the first wait
                var gate = TestReflection.GetField<object>(writer, "_lock");
                TestReflection.SetField(writer, "_rotationInProgress", true);
                var caller = new Thread(() => writer.WriteLine("line during a rotation")) { IsBackground = true };
                caller.Start();
                Assert.True(SpinWait.SpinUntil(() => (caller.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.CiGenerous), "The write never waited for the rotation.");

                // Act: wake the write without ending the rotation; its second wait is short and times out
                lock (gate)
                {
                    writer.RotationWaitTimeoutMs = 50;
                    Monitor.PulseAll(gate);
                }
                bool returned = caller.Join(TestTimeouts.CiGenerous);
                TestReflection.SetField(writer, "_rotationInProgress", false); // let Dispose pass the gate

                // Assert
                Assert.True(returned, "The second wait never timed out.");
                Assert.False(File.Exists(_logFilePath), "A write must not open the log while a rotation is in progress.");
            }
        }

        /// <summary>
        /// Drives a REAL rotation and lets WriteInternal's own finally block release the parked
        /// writer. <see cref="WaitForRotationToSettle_WhenRotationCompletes_WakesBlockedWriterAndWritesLine"/>
        /// pulses the gate from the test thread instead, so the production
        /// <c>Monitor.PulseAll</c> never runs there.
        /// </summary>
        [Fact]
        public async Task WriteInternal_WhenRotationEnds_ProductionPulseWakesWriterParkedOnGate()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "gate_pulse.log");
            File.WriteAllText(filePath, "initial_data");
            var testTime = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);

            // Signals that a writer has reached CheckRotation.
            using (var rotationChecked = new ManualResetEventSlim(false))
            using (var writer = new RotatingStreamWriter(
                filePath,
                enableSizeRotation: true,
                rotationSizeInBytes: 5,
                enableDateRotation: false,
                dateRotationType: DateRotationType.Daily,
                maxRotations: 0,
                useLocalTimeForRotation: false,
                timeProvider: () => { rotationChecked.Set(); return testTime; }))
            {
                // The constructor calls timeProvider once, so drop that Set: the next one comes from
                // CheckRotation, which runs under _lock and therefore publishes _rotationInProgress
                // before this thread can enter WriteInternal.
                rotationChecked.Reset();

                // Only the production PulseAll, never this timeout, can release the parked writer in time.
                writer.RotationWaitTimeoutMs = 10_000;

                long parkedWriterMs;

                // A reader without FileShare.Delete makes File.Move fail, so PerformPhysicalRotation
                // burns its LogRotationMaxSyncRetries attempts and the gate stays shut meanwhile.
                using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var rotator = Task.Run(() => writer.WriteLine("trigger_rotation"), CancellationToken.None);
                    Assert.True(rotationChecked.Wait(TestTimeouts.CiGenerous, CancellationToken.None), "The rotator never reached CheckRotation.");

                    var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                    // Act
                    writer.WriteLine("during_rotation");
                    parkedWriterMs = stopwatch.ElapsedMilliseconds;
                    await rotator;
                }

                // Assert
                Assert.True(parkedWriterMs < 5_000,
                    $"The parked writer was released by the timeout, not by WriteInternal's PulseAll ({parkedWriterMs} ms).");
                writer.Flush();
            }

            // A writer released by the timeout drops its line, so the line on disk is a second witness.
            Assert.Contains("during_rotation", File.ReadAllText(filePath));
        }

        #region Circuit Breaker & Permanent Failure Tests

        [Fact]
        public void CheckRotation_EarlyReturn_WhenDisabled()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "gatekeeper.log");
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 1000))
            {
                writer.Write("initial_data");
                writer.Flush();

                // 1. Trip breaker manually
                TestReflection.SetField(writer, "_rotationDisabled", true);

                // Set the cooldown to the future so the self-healing logic
                // doesn't immediately reset the breaker to false.
                TestReflection.SetField(writer, "_disabledCooldownUntil", DateTime.UtcNow.AddMinutes(10));

                // 2. Act: This would normally rotate, but is now blocked by the breaker
                writer.Write(new string('X', 1100));
                writer.Flush();

                // 3. Assert: Filter out the base file to check ONLY for rotated ones
                var rotatedFiles = Directory.GetFiles(TempDirectory, "gatekeeper.*.log")
                                            .Where(f => !f.EndsWith("gatekeeper.log"));
                Assert.Empty(rotatedFiles);
            }
        }

        [Fact]
        public async Task Rotate_TransientIOException_SucceedsOnRetry()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "transient.log");
            File.WriteAllText(filePath, "initial_data");

            // Provide a frozen baseline clock so live timestamps don't introduce drifts
            var testTime = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            using (var writeReachedRotationCheckSignal = new ManualResetEventSlim(false))
            {
                // Signals each clock read: the constructor makes one, and CheckRotation makes one during the write.
                Func<DateTime> timeProvider = () =>
                {
                    writeReachedRotationCheckSignal.Set();
                    return testTime;
                };

                using (var writer = new RotatingStreamWriter(
                    filePath,
                    enableSizeRotation: true,
                    rotationSizeInBytes: 5,
                    enableDateRotation: false,
                    dateRotationType: DateRotationType.Daily,
                    maxRotations: 0,
                    useLocalTimeForRotation: false,
                    timeProvider: timeProvider))
                {
                    // The constructor calls timeProvider once, so drop that Set: the next one comes from CheckRotation.
                    writeReachedRotationCheckSignal.Reset();

                    var locker = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    Thread rotationThread = null;

                    // Act
                    try
                    {
                        var rotateTask = Task.Run(() =>
                        {
                            rotationThread = Thread.CurrentThread;
                            writer.Write("trigger_rotation");
                            writer.Flush();
                        }, CancellationToken.None);

                        Assert.True(writeReachedRotationCheckSignal.Wait(TestTimeouts.CiGenerous, CancellationToken.None),
                            "The write never reached CheckRotation.");

                        // The only sleep on that thread is the delay after a failed move, so the first attempt has hit the lock
                        Assert.True(SpinWait.SpinUntil(() => (rotationThread.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.CiGenerous),
                            "The first move attempt never failed on the locked file.");

                        // Release the file lock before PerformPhysicalRotation exhausts all sync retry attempts
                        locker.Dispose();

                        await rotateTask;
                    }
                    finally
                    {
                        locker.Dispose();
                    }

                    // Assert: Await state settlement loop pass
                    // rotateTask has completed, and PerformPhysicalRotation ran on its thread and reset
                    // this state under _lock before Write returned, so the poll passes on its first
                    // check; the 1-second bound is a safety margin, not a wait for another thread.
                    bool isDisabled = true;
                    DateTime cooldown = DateTime.MaxValue;

                    SpinWait.SpinUntil(() =>
                    {
                        isDisabled = TestReflection.GetField<bool>(writer, "_rotationDisabled");
                        cooldown = TestReflection.GetField<DateTime>(writer, "_rotationCooldownUntil");
                        return cooldown == DateTime.MinValue;
                    }, TimeSpan.FromSeconds(1));

                    Assert.False(isDisabled, "Breaker should not trip on IOException.");
                    Assert.Equal(DateTime.MinValue, cooldown);
                    Assert.False(File.Exists(filePath));
                }
            }
        }

        [Fact]
        public void Rotate_PersistentIOException_ReachedLimit_SetsCooldown()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "persistent.log");
            // Create the file first: the locker below opens it with FileMode.Open, and the writer creates it only on its first write
            File.WriteAllText(filePath, "initial content");

            // Set a small limit (5 bytes) to ensure the next write triggers rotation
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 5))
            {
                // 1. Lock the file and KEEP it locked to force an IOException during the Move operation
                var beforeWrite = DateTime.MinValue;
                using (var locker = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // 2. Act: This write triggers the flow: CheckRotation -> PrepareRotation -> PerformPhysicalRotation
                    beforeWrite = DateTime.UtcNow;
                    writer.Write("trigger_rotation");
                    writer.Flush();
                }

                // 3. Assert: Await state settlement loop pass
                // PrepareRotation set _rotationCooldownUntil under _lock before the move was attempted, and
                // PerformPhysicalRotation ran on this thread before Write returned, so the poll passes on its
                // first check; the 1-second bound is a safety margin, not a wait for another thread.
                bool isDisabled = true;
                DateTime cooldown = DateTime.MinValue;

                SpinWait.SpinUntil(() =>
                {
                    isDisabled = TestReflection.GetField<bool>(writer, "_rotationDisabled");
                    cooldown = TestReflection.GetField<DateTime>(writer, "_rotationCooldownUntil");
                    return cooldown > DateTime.MinValue;
                }, TimeSpan.FromSeconds(1));

                // IOException is treated as a transient contention issue, so the breaker should remain CLOSED
                Assert.False(isDisabled, "IOException should NOT trip the circuit breaker.");

                // Check that the cooldown was applied (PrepareRotation sets it to the trigger time plus 1000ms by default).
                // Compare against the time captured before the write, not the current time: the retry loop can outlast
                // the cooldown window on a slow runner, so an absolute comparison against 'now' races the clock.
                Assert.True(cooldown > beforeWrite, "Rotation should be on cooldown after exhausting retries.");

                // Verify the original file still exists because the external lock blocked the File.Move
                Assert.True(File.Exists(filePath), "The original log file should still exist because rotation was deferred.");
            }
        }

        [Fact]
        public void Write_SizeRotationDisabled_DoesNotRotatePastTheThreshold()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "size_off.log");

            // Act
            using (var writer = CreateWriter(filePath, enableSizeRotation: false, rotationSizeInBytes: 5))
            {
                writer.Write("123456"); // 6 bytes, over the 5-byte threshold
                writer.Write("789");
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "size_off.*.log").Where(f => !f.EndsWith("size_off.log"));
            Assert.Empty(rotated);
            Assert.Equal("123456789", File.ReadAllText(filePath));
        }

        [Fact]
        public void WriteLine_DateRotationDisabled_DoesNotRotateAfterTheDayChanged()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "date_off.log");
            var fixedTime = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);

            // Act
            using (var writer = CreateWriter(filePath, false, 0, false, DateRotationType.Daily, 0, false, () => fixedTime))
            {
                TestReflection.SetField(writer, "_lastRotationDate", fixedTime.AddDays(-1));
                writer.WriteLine("no date rotation");
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "date_off.*.log").Where(f => !f.EndsWith("date_off.log"));
            Assert.Empty(rotated);
            Assert.True(File.Exists(filePath));
        }

        [Fact]
        public void Write_AfterADeferredRotation_DoesNotRetryUntilTheCooldownExpires()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "cooldown.log");
            File.WriteAllText(filePath, "initial content");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 5, timeProvider: () => now))
            {
                // A reader without FileShare.Delete makes File.Move fail, so the first rotation is deferred
                using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    writer.Write("first");

                    // Act: still over the threshold and still the same instant, so inside LogRotationCooldownMs
                    writer.Write("second");

                    // Assert: no second attempt was prepared - PrepareRotation would have closed the writer again
                    Assert.NotNull(TestReflection.GetField<StreamWriter>(writer, "_writer"));
                }

                // Act: the lock is released and the cooldown has run out
                now = now.AddMilliseconds(AppConfig.LogRotationCooldownMs);
                writer.Write("third");
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "cooldown.*.log").Where(f => !f.EndsWith("cooldown.log")).ToArray();
            Assert.Single(rotated);
            Assert.Contains("second", File.ReadAllText(rotated[0]));
        }

        /// <summary>
        /// The short cooldown set before a rename must last <c>LogRotationCooldownMs</c>, or nearly every write
        /// retries the rename while another process holds the log.
        /// </summary>
        [Fact]
        public void PrepareRotation_BlocksTheNextAttemptForTheConfiguredCooldown()
        {
            // Arrange
            var now = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(_logFilePath, timeProvider: () => now))
            {
                // Act
                TestReflection.InvokeNonPublic(writer, "PrepareRotation", new object[] { now });

                // Assert
                Assert.Equal(
                    now.AddMilliseconds(AppConfig.LogRotationCooldownMs),
                    TestReflection.GetField<DateTime>(writer, "_rotationCooldownUntil"));
            }
        }

        [Fact]
        public void DateRotation_RenameDeferred_KeepsLastRotationDateAndRetriesAfterTheCooldown()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "date_deferred.log");
            File.WriteAllText(filePath, "initial content");
            var now = new DateTime(2026, 4, 19, 12, 0, 0, DateTimeKind.Utc);
            var staleDate = now.AddDays(-1);

            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Daily, 0, false, () => now))
            {
                TestReflection.SetField(writer, "_lastRotationDate", staleDate);

                // A reader without FileShare.Delete makes File.Move fail, so the date rotation is deferred
                using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Act
                    writer.WriteLine("deferred");
                }

                // Assert: the date is committed only by a successful move (#1463)
                Assert.Equal(staleDate, TestReflection.GetField<DateTime>(writer, "_lastRotationDate"));

                // Act: same day, cooldown over, lock released
                now = now.AddMilliseconds(AppConfig.LogRotationCooldownMs);
                writer.WriteLine("retried");
            }

            // Assert
            var rotated = Directory.GetFiles(TempDirectory, "date_deferred.*.log").Where(f => !f.EndsWith("date_deferred.log")).ToArray();
            Assert.Single(rotated);
        }

        [Fact]
        [Trait("Category", "Stress")]
        public void Rotate_PermanentFailure_TripsBreaker()
        {
            // Arrange
            var subDir = Path.Combine(TempDirectory, "BreakerTest");
            Directory.CreateDirectory(subDir);
            var filePath = Path.Combine(subDir, "breaker_test.log");

            // 1. Fix the time so we know exactly what the rotated filename will be
            var fixedTime = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            Func<DateTime> mockTimeProvider = () => fixedTime;

            // Use a small rotation size (10 bytes) so the next write triggers rotation.
            // We instantiate RotatingStreamWriter directly to inject our specific mock time provider.
            using (var writer = new RotatingStreamWriter(
                path: filePath,
                enableSizeRotation: true,
                rotationSizeInBytes: 10,
                enableDateRotation: false,
                dateRotationType: DateRotationType.None,
                maxRotations: 0,
                useLocalTimeForRotation: false,
                timeProvider: mockTimeProvider))
            {
                writer.Write("init");
                writer.Flush();

                // 2. EXHAUSTION SETUP: Create the exact rotated file and ALL possible collision suffixes.
                // This forces GenerateUniqueFileName to throw an IOException. That call sits before the
                // IO/Unauthorized retry loop, in its own try/catch, which trips the circuit breaker, so
                // the exception is treated as a permanent critical failure instead of being retried.
                var timestamp = fixedTime.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                var baseRotatedPath = Path.Combine(subDir, $"breaker_test.{timestamp}.log");

                File.WriteAllText(baseRotatedPath, "collision");
                for (int i = 1; i <= AppConfig.RotatingStreamWriterMaxUniqueFilenameRetries; i++)
                {
                    var collisionPath = Path.Combine(subDir, $"breaker_test.{timestamp}.({i}).log");
                    File.WriteAllText(collisionPath, "collision");
                }

                // 3. Act: This write pushes the file over the 10-byte limit.
                // GenerateUniqueFileName will exhaust all retries and throw, permanently tripping the breaker.
                writer.Write("trigger_rotation_failure");
                writer.Flush();

                // 4. Assert: Verify the circuit breaker tripped due to the Exception.
                bool isDisabled = TestReflection.GetField<bool>(writer, "_rotationDisabled");
                Assert.True(isDisabled, "Circuit breaker should trip on permanent failure (Unique filename exhaustion).");
            }
        }

        [Fact]
        public void Dispose_WhenTheWriterFlushThrows_DoesNotThrowAndStillReleasesTheFileHandle()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "flush_fails.log");
            var writer = CreateWriter(filePath, true, 1024);
            writer.WriteLine("before the failure"); // opens _baseStream on the real file

            // Swap the StreamWriter for one whose stream fails on Flush; _baseStream keeps the real handle.
            TestReflection.SetField(writer, "_writer", new StreamWriter(new FlushFailingStream()));

            // Act
            var ex = Record.Exception(writer.Dispose);

            // Assert
            Assert.Null(ex);
            Assert.Null(TestReflection.GetField<StreamWriter>(writer, "_writer"));
            Assert.Null(TestReflection.GetField<FileStream>(writer, "_baseStream"));

            // The handle is really gone: an exclusive open succeeds.
            using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None)) { }
        }

        /// <summary>
        /// A stream whose <see cref="Flush"/> always throws, used to make the writer's flush fail.
        /// </summary>
        private sealed class FlushFailingStream : MemoryStream
        {
            /// <inheritdoc />
            public override void Flush() => throw new IOException("Simulated flush failure");
        }

        #endregion

        #region New Logic Coverage (Self-Healing, Weekly Boundary, Hard Failures)

        [Fact]
        public void CheckRotation_CircuitBreaker_HealsAfterCooldownExpires()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "healing.log");
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 10))
            {
                writer.Write("initial");
                writer.Flush();

                // 1. Manually trip the breaker and set the cooldown to the PAST
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", DateTime.UtcNow.AddMinutes(-1));

                // 2. Act: This should trigger the healing logic, reset the breaker, and rotate
                writer.Write("this_forces_rotation");
                writer.Flush();

                // 3. Assert
                bool isDisabled = TestReflection.GetField<bool>(writer, "_rotationDisabled");
                Assert.False(isDisabled, "Breaker should reset automatically after the cooldown expires.");

                var rotated = Directory.GetFiles(TempDirectory, "healing.*.log").Where(f => !f.EndsWith("healing.log"));
                Assert.NotEmpty(rotated); // Proves the rotation actually resumed
            }
        }

        [Fact]
        public void CheckRotation_WhenDisabledAndFileIsHuge_DoesNotRotateAndDoesNotThrow()
        {
            // Arrange: Set limit to 10 bytes
            var filePath = Path.Combine(TempDirectory, "huge.log");

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 10))
            {
                // 1. Trip the breaker FIRST with a FUTURE cooldown.
                // This ensures the upcoming writes bypass the rotation logic entirely.
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", DateTime.UtcNow.AddMinutes(10));

                // 2. Write 30 bytes (3x the limit).
                // Because the breaker is tripped, the writer will append the data but skip rotation.
                writer.Write(new string('X', 30));
                writer.Flush();

                // 3. Act: This subsequent write hits the "file size > 2x limit while disabled" warning branch.
                var exception = Record.Exception(() => writer.Write("more"));

                // 4. Assert
                Assert.Null(exception); // Handled gracefully without throwing

                // Verify the file was allowed to grow without generating any rotated files
                var rotated = Directory.GetFiles(TempDirectory, "huge.*.log").Where(f => !f.EndsWith("huge.log"));
                Assert.Empty(rotated);

                // Optional: Verify the base file is indeed huge
                Assert.True(new FileInfo(filePath).Length >= 30, "The base log file should have grown past its limit.");
            }
        }

        [Fact]
        public void DateRotation_Weekly_Rotates_WhenSameCalendarYearButOver7Days()
        {
            // Arrange
            // Calendar.GetWeekOfYear is not ISO 8601: it never assigns a late-December date to
            // week 1 of the following year, so the two dates below report different week numbers.
            // They are 362 days apart as well, so the elapsed-days term allows the rotation too and
            // this test pins neither term on its own; the week-number term is pinned on its own by
            // DateRotation_Weekly_Rotates_WhenMondayStartsANewWeekLessThan7DaysLater below.
            var filePath = Path.Combine(TempDirectory, "weekly_iso_bug.log");

            // Wed, Jan 1, 2025 - week 1
            var lastRotationDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            // Mon, Dec 29, 2025 - week 53 under FirstFourDayWeek/Monday, not week 1 of 2026
            var nowUtc = new DateTime(2025, 12, 29, 0, 0, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Weekly, 0))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationDate);

                // Act
                var args = new object[] { nowUtc };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "Should rotate because the two dates report different week numbers (1 and 53).");
            }
        }

        [Fact]
        public void DateRotation_Weekly_Rotates_WhenBothDatesShareWeekNumberAYearApart()
        {
            // Arrange
            // Covers #1116: GetWeekOfYear(FirstFourDayWeek, Monday) returns 1 for both dates, so
            // the week-number comparison alone would not rotate; only the elapsed-days term can.
            var filePath = Path.Combine(TempDirectory, "weekly_same_week_number.log");
            var lastRotationDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var nowUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Weekly, 0))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationDate);

                // Guard the premise: if a runtime ever changed GetWeekOfYear, this fails here and
                // says why, rather than letting the test go vacuous again.
                var calendar = CultureInfo.InvariantCulture.Calendar;
                Assert.Equal(
                    calendar.GetWeekOfYear(lastRotationDate, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday),
                    calendar.GetWeekOfYear(nowUtc, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday));

                // Act
                var args = new object[] { nowUtc };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "Should rotate because a full year has passed, although both dates are week 1.");
            }
        }

        [Fact]
        public void DateRotation_Weekly_Rotates_WhenMondayStartsANewWeekLessThan7DaysLater()
        {
            // Arrange
            // One day apart, so the elapsed-days term of the Weekly arm is false and only the
            // week-number term can allow the rotation.
            var filePath = Path.Combine(TempDirectory, "weekly_new_week.log");
            var lastRotationDate = new DateTime(2026, 4, 12, 12, 0, 0, DateTimeKind.Utc); // Sunday, week 15
            var nowUtc = new DateTime(2026, 4, 13, 0, 0, 1, DateTimeKind.Utc);            // Monday, week 16

            using (var writer = CreateWriter(filePath, false, 0, true, DateRotationType.Weekly, 0))
            {
                TestReflection.SetField(writer, "_lastRotationDate", lastRotationDate);

                // Guard the premise: the two dates must be under 7 days apart and in different weeks,
                // so a runtime that changed GetWeekOfYear fails here and says why.
                var calendar = CultureInfo.InvariantCulture.Calendar;
                Assert.True((nowUtc.Date - lastRotationDate.Date).TotalDays < 7);
                Assert.NotEqual(
                    calendar.GetWeekOfYear(lastRotationDate, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday),
                    calendar.GetWeekOfYear(nowUtc, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday));

                // Act
                var args = new object[] { nowUtc };
                var shouldRotate = (bool?)TestReflection.InvokeNonPublic(writer, "ShouldRotateByDate", args);

                // Assert
                Assert.True(shouldRotate, "A Weekly log should roll over when a new calendar week starts, even less than 7 days after the last rotation.");
            }
        }

        [Fact]
        public void PerformPhysicalRotation_NonIOException_TripsCircuitBreaker()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "non_io.log");
            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 10))
            {
                writer.Write("init");
                writer.Flush();

                // Create a dummy file in the current working directory to guarantee File.Exists() evaluates to true
                // inside GenerateUniqueFileName, which then attempts Path.GetDirectoryName("just_a_name.log") == string.Empty.
                var badRotatedPath = "just_a_name.log";
                File.WriteAllText(badRotatedPath, "dummy");

                // Act
                try
                {
                    // This will throw an ArgumentException ("Cannot determine directory from path...")
                    // which is caught by the catch around GenerateUniqueFileName, so the breaker trips
                    // before the move loop runs. The move loop's own catch-all is covered by
                    // PerformPhysicalRotation_MoveThrowsNonIOException_TripsCircuitBreaker.
                    TestReflection.InvokeNonPublic(writer, "PerformPhysicalRotation", new object[] { filePath, badRotatedPath });
                }
                finally
                {
                    if (File.Exists(badRotatedPath)) File.Delete(badRotatedPath);
                }

                // Assert
                bool isDisabled = TestReflection.GetField<bool>(writer, "_rotationDisabled");
                DateTime cooldown = TestReflection.GetField<DateTime>(writer, "_disabledCooldownUntil");

                Assert.True(isDisabled, "A non-IOException should successfully trip the circuit breaker.");
                Assert.True(cooldown > DateTime.UtcNow, "Circuit breaker cooldown should be set to the future.");
            }
        }

        /// <summary>
        /// A non-transient <c>File.Move</c> failure must reach the move loop's own catch-all and trip the
        /// circuit breaker, rather than escaping onto the writing thread or breaking out of the loop
        /// silently. This is the arm that separates a permanent failure from the
        /// IOException/UnauthorizedAccessException retry-and-defer path of #1469.
        /// </summary>
        [Fact]
        public void PerformPhysicalRotation_MoveThrowsNonIOException_TripsCircuitBreaker()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "move_arg.log");

            // Does not exist, so GenerateUniqueFileName returns it unchanged and the move loop is reached.
            var rotatedPath = Path.Combine(TempDirectory, "move_arg.20260101_120000.log");

            using (var writer = CreateWriter(filePath, enableSizeRotation: true, rotationSizeInBytes: 10))
            {
                writer.Write("init");
                writer.Flush();

                // Act: an empty source path makes File.Move throw ArgumentException, which is neither
                // IOException nor UnauthorizedAccessException, so it reaches the loop's catch-all rather
                // than the retry filter.
                TestReflection.InvokeNonPublic(writer, "PerformPhysicalRotation", new object[] { string.Empty, rotatedPath });

                // Assert
                Assert.True(TestReflection.GetField<bool>(writer, "_rotationDisabled"), "A non-IO move failure must trip the circuit breaker.");
                Assert.True(TestReflection.GetField<DateTime>(writer, "_disabledCooldownUntil") > DateTime.UtcNow, "The breaker cooldown should be set to the future.");
                Assert.False(File.Exists(rotatedPath), "No rotated file may be produced by a failed move.");
            }
        }

        [Fact]
        public void PerformPhysicalRotation_PermanentFailure_DisablesRotationForTheCriticalCooldownOnTheWritersClock()
        {
            // Arrange
            // A clock far from the system clock, so only the writer's own time provider gives the expected value
            var now = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var rotatedPath = Path.Combine(TempDirectory, "test.20200101_120000.log");

            using (var writer = CreateWriter(_logFilePath, timeProvider: () => now))
            {
                // Act
                // An empty source path makes File.Move throw ArgumentException, which trips the breaker
                TestReflection.InvokeNonPublic(writer, "PerformPhysicalRotation", new object[] { string.Empty, rotatedPath });

                // Assert
                Assert.True(TestReflection.GetField<bool>(writer, "_rotationDisabled"));
                Assert.Equal(
                    now.AddMilliseconds(AppConfig.LogRotationCriticalFailureCooldownMs),
                    TestReflection.GetField<DateTime>(writer, "_disabledCooldownUntil"));
            }
        }

        #endregion

        #region Reparse-point refusal (#7527)

        /// <summary>
        /// Creates a writer that refuses reparse points, with the ancestor check and the handle-path check supplied by the test.
        /// </summary>
        private static RotatingStreamWriter CreateRefusingWriter(
            string path,
            Func<string, bool> hasAncestorReparsePoint,
            Func<SafeFileHandle, string, bool> handleNamesPath,
            long rotationSizeInBytes = 1024,
            int maxRotations = 0,
            Func<DateTime> timeProvider = null)
        {
            return new RotatingStreamWriter(
                path,
                true,
                rotationSizeInBytes,
                false,
                DateRotationType.Daily,
                maxRotations,
                false,
                timeProvider,
                hasAncestorReparsePoint,
                handleNamesPath);
        }

        /// <summary>
        /// The public constructor must pass on a handle check that compares the handle with the intended path,
        /// or a redirected handle is accepted (#7527).
        /// </summary>
        [Fact]
        public void PublicConstructor_RefusingReparsePoints_ComparesTheHandleWithTheRealPath()
        {
            // Arrange
            string otherFile = Path.Combine(TempDirectory, "other.log");
            File.WriteAllText(otherFile, "other");

            using (var writer = new RotatingStreamWriter(_logFilePath, true, 1024, false, DateRotationType.Daily, 0, false, refuseReparsePoints: true))
            {
                var handleNamesPath = TestReflection.GetField<Func<SafeFileHandle, string, bool>>(writer, "_handleNamesPath");
                using (var stream = new FileStream(otherFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Act
                    bool ownPath = handleNamesPath(stream.SafeFileHandle, Path.GetFullPath(otherFile));
                    bool logPath = handleNamesPath(stream.SafeFileHandle, Path.GetFullPath(_logFilePath));

                    // Assert
                    Assert.True(ownPath, "A handle must be accepted for the file it was opened on.");
                    Assert.False(logPath, "A handle on another file must not pass as the log file.");
                }
            }
        }

        /// <summary>
        /// A writer that does not refuse reparse points must not run the checks of one that does.
        /// </summary>
        [Fact]
        public void WriteLine_NotRefusingReparsePoints_NeverConsultsTheHandleCheck()
        {
            // Arrange
            int handleChecks = 0;
            Func<SafeFileHandle, string, bool> handleNamesPath = (handle, path) =>
            {
                handleChecks++;
                return false;
            };

            using (var writer = new RotatingStreamWriter(_logFilePath, true, 1024, false, DateRotationType.Daily, 0, false, null, null, handleNamesPath))
            {
                // Act
                writer.WriteLine("line");
            }

            // Assert
            Assert.Equal(0, handleChecks);
            Assert.Equal("line" + Environment.NewLine, File.ReadAllText(_logFilePath));
        }

        /// <summary>
        /// The public constructor leaves the reparse-point checks off unless the caller asks for them.
        /// </summary>
        [Fact]
        public void PublicConstructor_RefuseReparsePointsNotSet_LeavesTheChecksOff()
        {
            // Arrange & Act
            using (var writer = new RotatingStreamWriter(_logFilePath, true, 1024, false, DateRotationType.Daily, 0, false))
            {
                // Assert
                Assert.Null(TestReflection.GetField<Func<string, bool>>(writer, "_hasAncestorReparsePoint"));
            }
        }

        [Fact]
        public void Constructor_RefusingReparsePoints_AncestorIsReparsePoint_ThrowsBeforeCreatingDirectory()
        {
            // Arrange
            var junctionedDir = Path.Combine(TempDirectory, "junctioned");
            var logPath = Path.Combine(junctionedDir, "service.log");

            // Act
            var ex = Record.Exception(() => CreateRefusingWriter(logPath, _ => true, (handle, path) => true));

            // Assert
            Assert.IsType<IOException>(ex);
            Assert.Contains("junction", ex.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(junctionedDir), "The directory must not be created under a refused path.");
        }

        [Fact]
        public void Constructor_RefusingReparsePoints_AncestorBecomesReparsePointAfterDirectoryIsCreated_Throws()
        {
            // Arrange
            var newDir = Path.Combine(TempDirectory, "created-then-junctioned");
            var logPath = Path.Combine(newDir, "service.log");
            int calls = 0;

            // Act
            var ex = Record.Exception(() => CreateRefusingWriter(logPath, _ => ++calls > 1, (handle, path) => true));

            // Assert
            Assert.IsType<IOException>(ex);
            Assert.Contains("junction", ex.Message, StringComparison.Ordinal);
            Assert.Equal(2, calls);
            Assert.True(Directory.Exists(newDir), "The first check passed, so the directory was created before the re-check refused.");
            Assert.False(File.Exists(logPath), "No log file may be opened on a path refused during construction.");
        }

        [Fact]
        public void WriteLine_RefusingReparsePoints_AncestorBecomesReparsePointAfterConstruction_DropsWritesForGood()
        {
            // Arrange
            bool ancestorIsReparsePoint = false;
            var writer = CreateRefusingWriter(_logFilePath, _ => ancestorIsReparsePoint, (handle, path) => true);
            ancestorIsReparsePoint = true;

            // Act
            writer.WriteLine("refused line");
            ancestorIsReparsePoint = false;
            writer.WriteLine("line after the refusal");
            writer.Dispose();

            // Assert
            Assert.False(File.Exists(_logFilePath), "No handle may be opened on a refused path, not even after the check passes again.");
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [Fact]
        public void WriteLine_RefusingReparsePoints_HandleDoesNotResolveToPath_WritesNothingAndDisablesCapture()
        {
            // Arrange
            var writer = CreateRefusingWriter(_logFilePath, _ => false, (handle, path) => false);

            // Act
            writer.WriteLine("line through a redirected handle");
            writer.Dispose();

            // Assert
            Assert.Equal(0, new FileInfo(_logFilePath).Length);
            Assert.Null(TestReflection.GetField<StreamWriter>(writer, "_writer"));
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [Fact]
        public void WriteLine_RefusingReparsePoints_HandleDoesNotResolveToPath_ReleasesTheHandle()
        {
            // Arrange
            using (var writer = CreateRefusingWriter(_logFilePath, _ => false, (handle, path) => false))
            {
                // Act
                writer.WriteLine("line through a redirected handle");

                // Assert
                Assert.Null(TestReflection.GetField<FileStream>(writer, "_baseStream"));
                using (new FileStream(_logFilePath, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            }
        }

        [Fact]
        public void Rotation_RefusingReparsePoints_AncestorBecomesReparsePointBeforeRename_KeepsFileAndDisablesCapture()
        {
            // Arrange
            bool ancestorIsReparsePoint = false;
            bool armed = false;

            // CheckRotation reads the clock after the write and before the rename, so the swap lands between the two.
            Func<DateTime> clock = () =>
            {
                if (armed) ancestorIsReparsePoint = true;
                return DateTime.UtcNow;
            };
            var writer = CreateRefusingWriter(_logFilePath, _ => ancestorIsReparsePoint, (handle, path) => true, rotationSizeInBytes: 10, timeProvider: clock);
            armed = true;

            // Act
            writer.WriteLine("a line longer than the rotation size");
            writer.Dispose();

            // Assert
            Assert.True(File.Exists(_logFilePath), "The refused rename must leave the log file in place.");
            Assert.Empty(Directory.GetFiles(TempDirectory, "test.2*.log"));
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [Fact]
        public void EnforceMaxRotations_RefusingReparsePoints_DeletesExpiredFilesThroughVerifiedHandle()
        {
            // Arrange
            var expiredOld = Path.Combine(TempDirectory, "test.20200101_000000.log");
            var expiredNewer = Path.Combine(TempDirectory, "test.20200102_000000.log");
            File.WriteAllText(expiredOld, "old");
            File.WriteAllText(expiredNewer, "newer");
            File.SetLastWriteTimeUtc(expiredOld, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(expiredNewer, new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc));

            var verifiedPaths = new List<string>();
            var writer = CreateRefusingWriter(
                _logFilePath,
                _ => false,
                (_, path) => { lock (verifiedPaths) { verifiedPaths.Add(path); } return true; },
                rotationSizeInBytes: 10,
                maxRotations: 1);

            // Act
            writer.WriteLine("a line longer than the rotation size");
            writer.Dispose();

            // Assert
            Assert.False(File.Exists(expiredOld), "The oldest expired file should have been deleted.");
            Assert.False(File.Exists(expiredNewer), "The second expired file should have been deleted.");
            Assert.Contains(Path.GetFullPath(expiredOld), verifiedPaths, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(Path.GetFullPath(expiredNewer), verifiedPaths, StringComparer.OrdinalIgnoreCase);
            Assert.Single(Directory.GetFiles(TempDirectory, "test.2*.log"));
            Assert.False(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [Fact]
        public void EnforceMaxRotations_RefusingReparsePoints_DeleteHandleDoesNotResolveToPath_KeepsFileAndDisablesCapture()
        {
            // Arrange
            var expired = Path.Combine(TempDirectory, "test.20200101_000000.log");
            File.WriteAllText(expired, "old");
            File.SetLastWriteTimeUtc(expired, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var logFullPath = Path.GetFullPath(_logFilePath);
            var writer = CreateRefusingWriter(
                _logFilePath,
                _ => false,
                (_, path) => string.Equals(path, logFullPath, StringComparison.OrdinalIgnoreCase),
                rotationSizeInBytes: 10,
                maxRotations: 1);

            // Act
            writer.WriteLine("a line longer than the rotation size");
            writer.Dispose();

            // Assert
            Assert.True(File.Exists(expired), "A delete through an unverified handle must be refused.");
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateSymbolicLinkW")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool CreateSymbolicLink(string symlinkFileName, string targetFileName, int flags);

        /// <summary>
        /// Creates a file symbolic link, allowing unprivileged creation when Developer Mode is on.
        /// </summary>
        /// <returns><c>false</c> when the runner cannot create the link.</returns>
        private static bool CreateFileSymbolicLink(string linkPath, string targetPath)
        {
            const int SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE = 0x2;
            return CreateSymbolicLink(linkPath, targetPath, SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE);
        }

        [Fact]
        public void Constructor_RefusingReparsePoints_LogFileIsSymbolicLink_ThrowsAndLeavesTargetUntouched()
        {
            // Arrange
            var target = Path.Combine(TempDirectory, "real-target.log");
            File.WriteAllText(target, "original");

            // net48 has no File.CreateSymbolicLink, and xUnit v2 has no Assert.Skip: return when the runner cannot create the link
            if (!CreateFileSymbolicLink(_logFilePath, target))
            {
                return;
            }

            // Act
            var ex = Assert.Throws<IOException>(() => CreateRefusingWriter(_logFilePath, _ => false, (handle, path) => true));

            // Assert
            Assert.Contains("the file is a junction, symbolic link, or mount point", ex.Message);
            Assert.Equal("original", File.ReadAllText(target));
        }

        [Fact]
        public void EnforceMaxRotations_RefusingReparsePoints_ExpiredFilePathIsReparsePoint_KeepsFileAndDisablesCapture()
        {
            // Arrange
            var expired = Path.Combine(TempDirectory, "test.20200101_000000.log");
            File.WriteAllText(expired, "old");
            File.SetLastWriteTimeUtc(expired, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            // Refuses only the path check made right before the delete handle is opened
            var expiredFullPath = Path.GetFullPath(expired);
            var writer = CreateRefusingWriter(
                _logFilePath,
                p => string.Equals(p, expiredFullPath, StringComparison.OrdinalIgnoreCase),
                (_, path) => true,
                rotationSizeInBytes: 10,
                maxRotations: 1);

            // Act
            writer.WriteLine("a line longer than the rotation size");
            writer.Dispose();

            // Assert
            Assert.True(File.Exists(expired), "A delete whose path check refuses must leave the file in place.");
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        [Fact]
        public void EnforceMaxRotations_RefusingReparsePoints_RefusalStopsThePass_OlderExpiredFileIsKept()
        {
            // Arrange
            var expiredOld = Path.Combine(TempDirectory, "test.20200101_000000.log");
            var expiredNewer = Path.Combine(TempDirectory, "test.20200102_000000.log");
            File.WriteAllText(expiredOld, "old");
            File.WriteAllText(expiredNewer, "newer");
            File.SetLastWriteTimeUtc(expiredOld, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(expiredNewer, new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc));

            // Refuses the handle of the newer expired file only; the log file and the older file pass.
            var refusedFullPath = Path.GetFullPath(expiredNewer);
            var writer = CreateRefusingWriter(
                _logFilePath,
                _ => false,
                (_, path) => !string.Equals(path, refusedFullPath, StringComparison.OrdinalIgnoreCase),
                rotationSizeInBytes: 10,
                maxRotations: 1);

            // Act
            writer.WriteLine("a line longer than the rotation size");
            writer.Dispose();

            // Assert
            Assert.True(File.Exists(expiredNewer), "A delete through an unverified handle must be refused.");
            Assert.True(File.Exists(expiredOld), "The pass must stop at the first refusal instead of deleting the files after it.");
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
        }

        /// <summary>
        /// A write that arrives while another thread is renaming the log must wait, or it opens the file that is
        /// about to be archived (#1357).
        /// </summary>
        [Fact]
        public void WriteLine_AnotherThreadIsRotating_WaitsUntilTheRenameIsDone()
        {
            // Arrange
            RotatingStreamWriter writer = null;
            Thread second = null;
            bool renameIsNext = false;
            bool secondWriteWaited = false;

            // CheckRotation reads the clock after the write, so the next path check is the one before the rename
            Func<DateTime> clock = () =>
            {
                renameIsNext = writer != null && second == null;
                return DateTime.UtcNow;
            };

            // Runs on the rotating thread, outside the writer's lock, while the rename is still pending
            Func<string, bool> pathCheck = _ =>
            {
                if (renameIsNext)
                {
                    renameIsNext = false;
                    second = new Thread(() => writer.WriteLine("second")) { IsBackground = true };
                    second.Start();
                    SpinWait.SpinUntil(() => !second.IsAlive || (second.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.CiGenerous);
                    secondWriteWaited = second.IsAlive;
                }

                return false;
            };

            using (writer = CreateRefusingWriter(_logFilePath, pathCheck, (handle, path) => true, rotationSizeInBytes: 10, timeProvider: clock))
            {
                writer.RotationWaitTimeoutMs = 2 * TestTimeouts.CiGenerousMs; // only the end of the rotation may end the wait

                // Act
                writer.WriteLine("a line longer than the rotation size");

                // Assert
                Assert.NotNull(second);
                Assert.True(second.Join(TestTimeouts.CiGenerous), "The end of the rotation did not release the second write.");
                Assert.True(secondWriteWaited, "The second write opened the log while its rename was still pending.");
            }

            Assert.Equal("second" + Environment.NewLine, File.ReadAllText(_logFilePath));
        }

        /// <summary>
        /// Several writes can wait for the same rotation. All of them must continue when it ends, not only one.
        /// </summary>
        [Fact]
        public void WriteLine_TwoWritesWaitForTheSameRotation_BothContinueWhenItEnds()
        {
            // Arrange
            RotatingStreamWriter writer = null;
            var waiting = new List<Thread>();
            bool renameIsNext = false;

            // CheckRotation reads the clock after the write, so the next path check is the one before the rename
            Func<DateTime> clock = () =>
            {
                renameIsNext = writer != null && waiting.Count == 0;
                return DateTime.UtcNow;
            };

            // Runs on the rotating thread, outside the writer's lock, while the rename is still pending
            Func<string, bool> pathCheck = _ =>
            {
                if (renameIsNext)
                {
                    renameIsNext = false;
                    foreach (string line in new[] { "second", "third" })
                    {
                        var thread = new Thread(() => writer.WriteLine(line)) { IsBackground = true };
                        waiting.Add(thread);
                        thread.Start();
                    }
                    SpinWait.SpinUntil(() => waiting.All(t => (t.ThreadState & ThreadState.WaitSleepJoin) != 0), TestTimeouts.CiGenerous);
                }

                return false;
            };

            using (writer = CreateRefusingWriter(_logFilePath, pathCheck, (handle, path) => true, rotationSizeInBytes: 100, timeProvider: clock))
            {
                writer.RotationWaitTimeoutMs = 2 * TestTimeouts.CiGenerousMs; // only the end of the rotation may end the waits

                // Act
                writer.WriteLine(new string('X', 100));

                // Assert
                Assert.Equal(2, waiting.Count);
                Assert.All(waiting, t => Assert.True(t.Join(TestTimeouts.CiGenerous), "The end of the rotation did not release every waiting write."));
            }

            string content = File.ReadAllText(_logFilePath);
            Assert.Contains("second", content, StringComparison.Ordinal);
            Assert.Contains("third", content, StringComparison.Ordinal);
        }

        #endregion
    }

    /// <summary>
    /// Covers the <see cref="RotatingStreamWriter"/> behaviour that is only observable through the static
    /// <c>Logger</c>: the <c>EnforceMaxRotations</c> "Persistent failure" escalations, the capture-disabled,
    /// oversize, rotation-gate, circuit-breaker, deferred-rename and failed-flush messages, and the recreation
    /// of a deleted or renamed log file. Asserting on that writer requires <see cref="LoggerCollection"/>, so
    /// these cases live in a class of their own rather than taking the whole of
    /// <see cref="RotatingStreamWriterTests"/> out of parallel execution.
    /// </summary>
    [Collection(LoggerCollection.Name)] // the cases that assert on log output read it through the static Logger
    public class RotatingStreamWriterRetentionAlarmTests : TempDirectoryTestBase
    {
        /// <summary>
        /// The incomplete retention pass that reaches
        /// <see cref="AppConfig.LogRotationDeletionFailureEscalationThreshold"/> must log the
        /// "Persistent failure" error, and the pass before it must not. Without this case the
        /// <c>Logger.Error</c> block can be deleted, or its <c>&gt;=</c> turned into <c>&gt;</c>,
        /// with every test green - which is how the defect fixed in #5944 could return unnoticed.
        /// </summary>
        /// <param name="priorFailures">Consecutive incomplete passes already recorded before this pass.</param>
        /// <param name="expectError">Whether this pass is expected to escalate to an error.</param>
        [Theory]
        [InlineData(AppConfig.LogRotationDeletionFailureEscalationThreshold - 2, false)]
        [InlineData(AppConfig.LogRotationDeletionFailureEscalationThreshold - 1, true)]
        public void EnforceMaxRotations_IncompletePassReachingThreshold_LogsPersistentFailureError(
            int priorFailures,
            bool expectError)
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "alarm.log");
            File.WriteAllText(baseLog, "base");

            string expired = Path.Combine(TempDirectory, "alarm.20260325_000001.log");
            string kept = Path.Combine(TempDirectory, "alarm.20260325_000002.log");
            File.WriteAllText(expired, "old");
            File.WriteAllText(kept, "new");
            File.SetLastWriteTimeUtc(expired, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(kept, DateTime.UtcNow);

            string log;
            int failuresAfterPass;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1000, false, DateRotationType.Daily, 1, false))
            {
                writer.Write(string.Empty); // trigger lazy init, as the sibling retention tests do

                // maxRotations is 1, so the pass targets the oldest rotated file only. Holding it
                // open with FileShare.None is what makes that single deletion fail.
                using (new FileStream(expired, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    TestReflection.SetField(writer, "_consecutiveDeletionFailures", priorFailures);

                    // Act
                    (_, log) = LogCapture.Run(() => TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations"));
                    failuresAfterPass = TestReflection.GetField<int>(writer, "_consecutiveDeletionFailures");
                }
            }

            // Assert
            Assert.Equal(priorFailures + 1, failuresAfterPass);
            Assert.True(File.Exists(expired), "The locked expired file should survive the incomplete pass.");
            Assert.True(File.Exists(kept), "The newest rotated file is within the retention limit.");

            // Pins that the capture really received this pass's output, so the no-escalation row
            // cannot pass on an empty log.
            Assert.True(
                log.IndexOf("Consecutive incomplete passes", StringComparison.Ordinal) >= 0,
                "The incomplete-pass warning should have been captured.");
            // The only line that names the file that could not be deleted (#476)
            Assert.Contains($"Failed to delete old log file '{expired}'", log, StringComparison.Ordinal);
            Assert.Equal(
                expectError,
                log.IndexOf("Persistent failure to enforce log rotation limit", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// The enumeration-failure arm of <c>EnforceMaxRotations</c> - the #1315 catch around
        /// <c>Directory.GetFiles</c> - must count towards the same consecutive-failure counter as a failed
        /// deletion, warn every time, and escalate to the "Persistent failure to enumerate" error once
        /// <see cref="AppConfig.LogRotationDeletionFailureEscalationThreshold"/> is reached. It is the twin of
        /// the deletion-failure escalation pinned above (#7092): without this case the Interlocked.Increment
        /// can be dropped, the catch deleted, or its error block removed, with every test green.
        /// </summary>
        /// <param name="priorFailures">Consecutive failures already recorded before this pass.</param>
        /// <param name="expectError">Whether this pass is expected to escalate to an error.</param>
        [Theory]
        [InlineData(AppConfig.LogRotationDeletionFailureEscalationThreshold - 2, false)]
        [InlineData(AppConfig.LogRotationDeletionFailureEscalationThreshold - 1, true)]
        public void EnforceMaxRotations_EnumerationFailureReachingThreshold_LogsPersistentFailureError(
            int priorFailures,
            bool expectError)
        {
            // Arrange
            string logDir = Path.Combine(TempDirectory, "enum-fail");
            Directory.CreateDirectory(logDir);
            string baseLog = Path.Combine(logDir, "enum.log");

            var writer = new RotatingStreamWriter(baseLog, true, 1000, false, DateRotationType.Daily, 1, false);
            writer.Write(string.Empty); // trigger lazy init, as the sibling retention tests do
            writer.Dispose();           // release the handle so the directory can be removed

            // EnforceMaxRotations resolves the directory from _file and does not check _disposed, so with
            // the directory gone Directory.GetFiles throws DirectoryNotFoundException on net10.0 and net48
            // alike - no production seam needed.
            Directory.Delete(logDir, true);

            TestReflection.SetField(writer, "_consecutiveDeletionFailures", priorFailures);

            // Act
            var (_, log) = LogCapture.Run(() => TestReflection.InvokeNonPublic(writer, "EnforceMaxRotations"));
            int failuresAfterPass = TestReflection.GetField<int>(writer, "_consecutiveDeletionFailures");

            // Assert
            Assert.Equal(priorFailures + 1, failuresAfterPass);

            // Pins that the capture really received this pass's output, so the no-escalation row
            // cannot pass on an empty log.
            Assert.True(
                log.IndexOf("Failed to enumerate rotated log files", StringComparison.Ordinal) >= 0,
                "The enumeration-failure warning should have been captured.");
            Assert.Equal(
                expectError,
                log.IndexOf("Persistent failure to enumerate rotated log files", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// A reparse-point refusal after construction goes through <c>DisableCapture</c>, whose
        /// <c>Logger.Error</c> is the only place anything outside the writer learns that output capture
        /// stopped and why. Without this case that line can be deleted, with every test green, and the
        /// writer would drop the wrapped process's output without a trace (twin of #7092 and #7114).
        /// </summary>
        [Fact]
        public void WriteLine_RefusingReparsePoints_RefusalAfterConstruction_LogsWhyCaptureWasDisabled()
        {
            // Arrange
            string logPath = Path.Combine(TempDirectory, "refused.log");
            bool ancestorIsReparsePoint = false;
            var writer = new RotatingStreamWriter(
                logPath,
                true,
                1024,
                false,
                DateRotationType.Daily,
                0,
                false,
                null,
                _ => ancestorIsReparsePoint,
                (handle, path) => true);
            ancestorIsReparsePoint = true;

            // Act
            string log = LogCapture.Run(() =>
            {
                writer.WriteLine("refused line");
            });
            writer.Dispose();

            // Assert
            Assert.True(TestReflection.GetField<bool>(writer, "_captureDisabled"));
            Assert.Contains("Refusing to open log file", log, StringComparison.Ordinal);
            Assert.Contains("refused.log", log, StringComparison.Ordinal);
            Assert.Contains("Output capture to this file is disabled", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// While the circuit breaker is tripped, an oversized log is reported once per cooldown, not on
        /// every write (#1865). Without this case the throttle, the <c>Logger.Warn</c> or the
        /// "twice the limit" threshold can be changed with every test green (#8267).
        /// </summary>
        [Fact]
        public void CheckRotation_BreakerTrippedAndFileOverTwiceTheLimit_WarnsOnceUntilTheCooldownEnds()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "oversize.log");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            const string warning = "has exceeded twice its max size";
            string logAtOneAndAHalfTimesTheLimit;
            string logOverTwiceTheLimit;

            using (var writer = new RotatingStreamWriter(baseLog, true, 10, false, DateRotationType.Daily, 0, false, () => now))
            {
                // A tripped breaker whose cooldown has not run out yet
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMinutes(10));

                // Act
                logAtOneAndAHalfTimesTheLimit = LogCapture.Run(() =>
                {
                    writer.Write(new string('X', 15)); // 15 bytes: over the 10-byte limit, not over twice
                });
                logOverTwiceTheLimit = LogCapture.Run(() =>
                {
                    writer.Write(new string('X', 15)); // 30 bytes: over twice the limit
                    writer.Write("more");
                    writer.Write("and more");
                });
            }

            // Assert
            Assert.DoesNotContain(warning, logAtOneAndAHalfTimesTheLimit, StringComparison.Ordinal);
            Assert.Equal(1, logOverTwiceTheLimit.Split(new[] { warning }, StringSplitOptions.None).Length - 1);
            Assert.Empty(Directory.GetFiles(TempDirectory, "oversize.2*.log"));
        }

        /// <summary>
        /// The oversize warning is held back for one cooldown only. When the breaker trips again later, an
        /// oversized log must be reported again (#8689).
        /// </summary>
        [Fact]
        public void CheckRotation_BreakerTripsAgainAfterTheCooldown_WarnsAgain()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "oversize-again.log");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            const string warning = "has exceeded twice its max size";
            string firstLog;
            string secondLog;

            using (var writer = new RotatingStreamWriter(baseLog, true, 10, false, DateRotationType.Daily, 0, false, () => now))
            {
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMinutes(10));
                firstLog = LogCapture.Run(() =>
                {
                    writer.Write(new string('X', 30));
                });

                // Act: a later trip with a cooldown of its own
                now = now.AddMinutes(11);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMinutes(10));
                secondLog = LogCapture.Run(() =>
                {
                    writer.Write("more");
                });
            }

            // Assert
            Assert.Contains(warning, firstLog, StringComparison.Ordinal);
            Assert.Contains(warning, secondLog, StringComparison.Ordinal);
        }

        /// <summary>
        /// With size rotation switched off the configured size is not a limit, so a tripped breaker must not
        /// report the log as oversized (#8689).
        /// </summary>
        [Fact]
        public void CheckRotation_BreakerTrippedAndSizeRotationDisabled_DoesNotWarnAboutTheSize()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "oversize-off.log");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, false, 10, true, DateRotationType.Daily, 0, false, () => now))
            {
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMinutes(10));

                // Act
                log = LogCapture.Run(() =>
                {
                    writer.Write(new string('X', 30));
                });
            }

            // Assert
            Assert.DoesNotContain("has exceeded twice its max size", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// The breaker's trip is logged as an error, so its reset must be logged too. Otherwise the log says
        /// that rotation stopped and never that it resumed (#8689).
        /// </summary>
        [Fact]
        public void CheckRotation_CooldownExpired_LogsThatTheBreakerResets()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "breaker-reset.log");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false, () => now))
            {
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMilliseconds(-1));

                // Act
                log = LogCapture.Run(() =>
                {
                    writer.WriteLine("line after the cooldown");
                });
            }

            // Assert
            Assert.Contains("Log rotation circuit breaker resetting for 'breaker-reset.log'", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// The breaker is reset once: without it the reset message is logged again for every write until the
        /// next rotation.
        /// </summary>
        [Fact]
        public void CheckRotation_WritesAfterTheCooldown_LogTheBreakerResetOnce()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "breaker-reset-once.log");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false, () => now))
            {
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", now.AddMilliseconds(-1));

                // Act: both lines stay below the size limit, so no rotation resets the breaker instead
                log = LogCapture.Run(() =>
                {
                    writer.WriteLine("first line after the cooldown");
                    writer.WriteLine("second line after the cooldown");
                });
            }

            // Assert
            Assert.Equal(1, log.Split(new[] { "circuit breaker resetting" }, StringSplitOptions.None).Length - 1);
        }

        /// <summary>
        /// A writer that times out at the rotation gate drops its line (#6873); the <c>Logger.Warn</c> is
        /// the only trace of that. Without this case it can be deleted with every test green (#8268).
        /// </summary>
        [Fact]
        public void WriteLine_RotationGateTimesOut_LogsThatTheWriteWasSkipped()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "gate-timeout.log");
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false))
            {
                writer.RotationWaitTimeoutMs = 50;
                writer.WriteLine("before the rotation");

                // Nothing clears the flag or pulses the lock, so the wait runs to its timeout
                TestReflection.SetField(writer, "_rotationInProgress", true);

                // Act
                log = LogCapture.Run(() =>
                {
                    writer.WriteLine("skipped line");
                });

                // Let Dispose pass the gate without a second timeout
                TestReflection.SetField(writer, "_rotationInProgress", false);
            }

            // Assert
            Assert.Contains("Log rotation lock timed out after 50ms for 'gate-timeout.log'", log, StringComparison.Ordinal);
            Assert.Contains("skipping write on this thread", log, StringComparison.Ordinal);
            Assert.DoesNotContain("skipped line", File.ReadAllText(baseLog), StringComparison.Ordinal);
        }

        /// <summary>
        /// The circuit breaker's <c>Logger.Error</c> is the only way anything outside the writer learns
        /// that rotation stopped and for how long. Without this case it can be deleted, or its minutes
        /// figure (#1556) changed, with every test green (#8268).
        /// </summary>
        [Fact]
        public void PerformPhysicalRotation_PermanentFailure_LogsThatRotationIsDisabledAndForHowLong()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "breaker-log.log");
            string rotatedPath = Path.Combine(TempDirectory, "breaker-log.20260101_120000.log");
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 10, false, DateRotationType.Daily, 0, false))
            {
                writer.Write("init");

                // Act: an empty source path makes File.Move throw ArgumentException, which trips the breaker
                log = LogCapture.Run(() =>
                {
                    TestReflection.InvokeNonPublic(writer, "PerformPhysicalRotation", new object[] { string.Empty, rotatedPath });
                });

                // Assert
                Assert.True(TestReflection.GetField<bool>(writer, "_rotationDisabled"));
            }

            int minutes = AppConfig.LogRotationCriticalFailureCooldownMs / AppConfig.MillisecondsPerMinute;
            Assert.Contains("Log rotation critical failure", log, StringComparison.Ordinal);
            Assert.Contains($"Rotation will be disabled for {minutes} minutes", log, StringComparison.Ordinal);
            // The type comes only from the exception that is passed along; the message has just its text
            Assert.Contains("ArgumentException", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// A permanent rename failure is not retried: it is tried once and logged once.
        /// </summary>
        [Fact]
        public void PerformPhysicalRotation_PermanentFailure_IsNotRetried()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "breaker-once.log");
            string rotatedPath = Path.Combine(TempDirectory, "breaker-once.20260101_120000.log");
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 10, false, DateRotationType.Daily, 0, false))
            {
                // Act: an empty source path makes File.Move throw ArgumentException, which trips the breaker
                log = LogCapture.Run(() =>
                {
                    TestReflection.InvokeNonPublic(writer, "PerformPhysicalRotation", new object[] { string.Empty, rotatedPath });
                });
            }

            // Assert
            Assert.Equal(1, log.Split(new[] { "Log rotation critical failure" }, StringSplitOptions.None).Length - 1);
        }

        /// <summary>
        /// The log is opened with <c>FileShare.Delete</c>, so another process can delete it while the writer
        /// holds it open. The writer must notice and recreate the file at its configured path on the next write
        /// instead of writing to a handle with no name (#8524).
        /// </summary>
        [Fact]
        public void WriteLine_FileDeletedByAnotherProcess_RecreatesTheFileOnTheNextWrite()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "deleted.log");
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false))
            {
                writer.WriteLine("first line");
                File.Delete(baseLog);

                // Act: the first write after the delete still goes to the old handle and detects the missing file
                log = LogCapture.Run(() =>
                {
                    writer.WriteLine("lost line");
                });
                writer.WriteLine("second line");
            }

            // Assert
            Assert.True(File.Exists(baseLog));
            string content = File.ReadAllText(baseLog);
            Assert.Contains("second line", content, StringComparison.Ordinal);
            Assert.DoesNotContain("first line", content, StringComparison.Ordinal);
            Assert.DoesNotContain("lost line", content, StringComparison.Ordinal);
            Assert.Contains("deleted.log' no longer exists", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// A rename by another process (an external rotation tool) is allowed by <c>FileShare.Delete</c> and the
        /// handle follows it. The writer must recreate the file at its configured path instead of writing every
        /// later line into the renamed file, where size rotation never sees it (#8524).
        /// </summary>
        [Fact]
        public void WriteLine_FileRenamedByAnotherProcess_RecreatesTheFileAtTheConfiguredPath()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "renamed.log");
            string movedLog = Path.Combine(TempDirectory, "renamed.log.1");

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false))
            {
                writer.WriteLine("first line");
                File.Move(baseLog, movedLog);

                // Act: the first write after the rename still follows the handle and detects the missing path
                writer.WriteLine("last line for the renamed file");
                writer.WriteLine("second line");
            }

            // Assert
            Assert.True(File.Exists(baseLog));
            Assert.Equal("second line" + Environment.NewLine, File.ReadAllText(baseLog));
            string moved = File.ReadAllText(movedLog);
            Assert.Contains("first line", moved, StringComparison.Ordinal);
            Assert.DoesNotContain("second line", moved, StringComparison.Ordinal);
        }

        /// <summary>
        /// While the rotation circuit breaker is tripped, <c>CheckRotation</c> returns before any rotation check for
        /// the whole cooldown. A log deleted in that window must still be recreated on the next write instead of
        /// losing every line until the breaker resets (#8528).
        /// </summary>
        [Fact]
        public void WriteLine_FileDeletedWhileCircuitBreakerIsTripped_RecreatesTheFileOnTheNextWrite()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "breaker-deleted.log");
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false))
            {
                writer.WriteLine("first line");
                TestReflection.SetField(writer, "_rotationDisabled", true);
                TestReflection.SetField(writer, "_disabledCooldownUntil", DateTime.MaxValue);
                File.Delete(baseLog);

                // Act: the first write after the delete still goes to the old handle and detects the missing file
                log = LogCapture.Run(() =>
                {
                    writer.WriteLine("lost line");
                });
                writer.WriteLine("second line");
            }

            // Assert
            Assert.True(File.Exists(baseLog));
            string content = File.ReadAllText(baseLog);
            Assert.Contains("second line", content, StringComparison.Ordinal);
            Assert.DoesNotContain("lost line", content, StringComparison.Ordinal);
            Assert.Contains("breaker-deleted.log' no longer exists", log, StringComparison.Ordinal);
        }

        /// <summary>
        /// A rename refused with access denied is transient, like a file lock: the rotation is retried, deferred
        /// with a warning and performed once the cooldown has run out. Without this case the
        /// <c>UnauthorizedAccessException</c> term of the rename filter (#1469) or the "rotation deferred"
        /// warning can be removed with every test green (#8669).
        /// </summary>
        [Fact]
        public void Write_MoveIsDenied_DefersTheRotationInsteadOfTrippingTheBreaker()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "denied.log");
            File.WriteAllText(baseLog, "initial content");
            var now = new DateTime(2026, 6, 9, 9, 5, 0, DateTimeKind.Utc);
            string log;

            using (var writer = new RotatingStreamWriter(baseLog, true, 5, false, DateRotationType.Daily, 0, false, () => now))
            {
                // Without the right to create files in the folder, the rename fails with access denied
                var folder = new DirectoryInfo(TempDirectory);
                var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                var deny = new FileSystemAccessRule(everyone, FileSystemRights.CreateFiles, AccessControlType.Deny);
                var acl = folder.GetAccessControl();
                acl.AddAccessRule(deny);
                folder.SetAccessControl(acl);
                try
                {
                    // Act
                    log = LogCapture.Run(() =>
                    {
                        writer.Write("first");
                    });
                }
                finally
                {
                    acl.RemoveAccessRuleSpecific(deny);
                    folder.SetAccessControl(acl);
                }

                // Assert
                Assert.False(TestReflection.GetField<bool>(writer, "_rotationDisabled"), "Access denied is transient and must not trip the breaker.");
                Assert.Contains("Log rotation deferred due to file lock on 'denied.log'", log, StringComparison.Ordinal);
                Assert.Empty(Directory.GetFiles(TempDirectory, "denied.2*.log"));

                // Act: the folder is writable again and the short cooldown has run out
                now = now.AddMilliseconds(AppConfig.LogRotationCooldownMs);
                writer.Write("second");
            }

            // Assert
            Assert.Single(Directory.GetFiles(TempDirectory, "denied.2*.log"));
        }

        /// <summary>
        /// A failed flush while the log is closed can lose the last output. The warning is the only trace of it.
        /// </summary>
        [Fact]
        public void Dispose_FlushFails_LogsAWarningThatNamesTheFile()
        {
            // Arrange
            string baseLog = Path.Combine(TempDirectory, "flush-fails.log");
            var closedStream = new MemoryStream();
            var brokenWriter = new StreamWriter(closedStream);
            brokenWriter.Write("buffered"); // still in the StreamWriter, so its flush has to write to the closed stream
            closedStream.Dispose();

            var writer = new RotatingStreamWriter(baseLog, true, 1024, false, DateRotationType.Daily, 0, false);
            TestReflection.SetField(writer, "_writer", brokenWriter);

            // Act
            string log = LogCapture.Run(() =>
            {
                writer.Dispose();
            });

            // Assert
            Assert.Contains("[WARN] | CloseWriter: Flush failed for 'flush-fails.log': ", log, StringComparison.Ordinal);
        }
    }
}
