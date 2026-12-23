using Dapper;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System;
using System.Data.Common;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;

namespace Servy.Infrastructure.IntegrationTests.Data
{
    /// <summary>
    /// Runs the version 10 migration of <see cref="SQLiteDbInitializer"/> against a real SQLite database and a real legacy
    /// recovery folder: the restart attempts columns, the import of the per-service counter files the wrapper wrote in
    /// <c>recovery\</c>, which runs only with that migration and skips a link, a file with several hard links or an oversized file, and the deletion of that
    /// folder once the import passed.
    /// </summary>
    [Collection(DatabaseTestCollection.Name)]
    public class RestartAttemptsMigrationIntegrationTests : TempDirectoryTestBase
    {
        private readonly string _recoveryFolder;

        public RestartAttemptsMigrationIntegrationTests()
        {
            _recoveryFolder = Path.Combine(TempDirectory, "recovery");
        }

        private static DbConnection CreateConnection()
        {
            var conn = new SQLiteConnection("Data Source=:memory:;Version=3;New=True;");
            conn.Open();
            return conn;
        }

        private static void AddService(DbConnection conn, string name)
            => conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES (@name, 'C:\\app.exe');", new { name });

        private static (int? Attempts, long? Ticks) ReadCounter(DbConnection conn, string name)
            => conn.QuerySingle<(int?, long?)>(
                $"SELECT RestartAttempts, RestartAttemptsUpdatedAtTicks FROM {SqlConstants.ServicesTableName} WHERE Name = @name;", new { name });

        /// <summary>
        /// Takes a database <see cref="SQLiteDbInitializer.Initialize(DbConnection, string, Servy.Core.Security.ISecureData)"/> created back to version 9,
        /// before the restart attempts columns, so the next initialization runs the version 10 migration and its import.
        /// The version 13 columns are left in place, so that migration finds them already present.
        /// </summary>
        /// <param name="conn">The open connection.</param>
        private static void DowngradeToVersion9(DbConnection conn)
        {
            conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} DROP COLUMN RestartAttempts;");
            conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} DROP COLUMN RestartAttemptsUpdatedAtTicks;");
            conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} DROP COLUMN AllowOverriddenRuntimeVars;");
            conn.Execute("UPDATE SchemaInfo SET Version = 9 WHERE Id = 1;");
        }

        /// <summary>Creates a second hard link to an existing file.</summary>
        /// <param name="lpFileName">The new link.</param>
        /// <param name="lpExistingFileName">The existing file.</param>
        /// <param name="lpSecurityAttributes">Reserved; <see cref="IntPtr.Zero"/>.</param>
        /// <returns><see langword="true"/> when the link was created.</returns>
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        /// <summary>Creates a symbolic link; .NET Framework has no <c>File.CreateSymbolicLink</c>.</summary>
        /// <param name="lpSymlinkFileName">The new link.</param>
        /// <param name="lpTargetFileName">The file it points to.</param>
        /// <param name="dwFlags">0 for a file link.</param>
        /// <returns><see langword="true"/> when the link was created.</returns>
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool CreateSymbolicLink(string lpSymlinkFileName, string lpTargetFileName, int dwFlags);

        private string WriteCounterFile(string serviceName, string content, DateTime lastWriteUtc)
        {
            Directory.CreateDirectory(_recoveryFolder);
            var path = Path.Combine(_recoveryFolder, LegacyRecoveryImporter.GetCounterFileName(serviceName));
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, lastWriteUtc);
            return path;
        }

        [Fact]
        public void Initialize_FreshDatabase_HasTheRestartAttemptsColumnsAtTheLatestVersion()
        {
            using (var conn = CreateConnection())
            {
                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").ToDictionary(r => (string)r.name, r => (string)r.type);
                Assert.Equal("INTEGER", columns["RestartAttempts"]);
                Assert.Equal("INTEGER", columns["RestartAttemptsUpdatedAtTicks"]);
            }
        }

        [Fact]
        public void Initialize_Version9Database_AddsTheColumnsAndKeepsTheRows()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a database at version 9, without the version 10 and 11 columns
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "existing");
                DowngradeToVersion9(conn);

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                Assert.Equal((null, null), ReadCounter(conn, "existing"));
            }
        }

        [Fact]
        public void Initialize_LegacyRecoveryFolder_ImportsEachCounterWithItsTimeAndDeletesTheFolder()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Alpha");
                AddService(conn, "Beta service.");
                AddService(conn, "Gamma");
                DowngradeToVersion9(conn);
                var alphaTime = new DateTime(2026, 9, 30, 8, 0, 0, DateTimeKind.Utc);
                var betaTime = new DateTime(2026, 10, 1, 9, 30, 0, DateTimeKind.Utc);
                WriteCounterFile("Alpha", "3", alphaTime);
                WriteCounterFile("Beta service.", " 12\r\n", betaTime);

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert
                Assert.Equal((3, alphaTime.Ticks), ReadCounter(conn, "Alpha"));
                Assert.Equal((12, betaTime.Ticks), ReadCounter(conn, "Beta service."));
                Assert.Equal((null, null), ReadCounter(conn, "Gamma")); // no file, nothing imported
                Assert.False(Directory.Exists(_recoveryFolder), "the recovery folder is deleted once the import passed");
            }
        }

        [Theory]
        [InlineData("not-a-number")]
        [InlineData("-4")]
        [InlineData("")]
        public void Initialize_CorruptCounterFile_ImportsZeroAsTheWrapperReadIt(string content)
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Corrupt");
                DowngradeToVersion9(conn);
                var time = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
                WriteCounterFile("Corrupt", content, time);

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert
                Assert.Equal((0, time.Ticks), ReadCounter(conn, "Corrupt"));
                Assert.False(Directory.Exists(_recoveryFolder));
            }
        }

        [Fact]
        public void Initialize_CounterFileOfAnUninstalledService_IsIgnoredAndTheFolderStillDeleted()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                DowngradeToVersion9(conn);
                WriteCounterFile("RemovedLongAgo", "7", DateTime.UtcNow);

                // Act
                var ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Null(ex);
                Assert.False(Directory.Exists(_recoveryFolder));
            }
        }

        [Fact]
        public void Initialize_CounterFileOfAnUninstalledService_IsReportedAsBelongingToNoInstalledService()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Installed");
                DowngradeToVersion9(conn);
                var installedPath = WriteCounterFile("Installed", "2", DateTime.UtcNow);
                var orphanPath = WriteCounterFile("RemovedLongAgo", "7", DateTime.UtcNow);

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Contains($"Legacy restart attempts file '{orphanPath}' belongs to no installed service and was not imported.", log);
                Assert.DoesNotContain($"'{installedPath}' belongs to no installed service", log);
            }
        }

        [Fact]
        public void Import_CounterAlreadyWrittenThroughTheHost_IsNotOverwrittenByAStaleFile()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: the host already wrote the counter
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Current");
                conn.Execute($"UPDATE {SqlConstants.ServicesTableName} SET RestartAttempts = 1, RestartAttemptsUpdatedAtTicks = 42 WHERE Name = 'Current';");
                WriteCounterFile("Current", "9", DateTime.UtcNow);

                // Act
                var (result, log) = LogCapture.Run(() =>
                {
                    using (var transaction = conn.BeginTransaction())
                    {
                        var handled = LegacyRecoveryImporter.Import(conn, transaction, _recoveryFolder);
                        transaction.Commit();
                        return handled;
                    }
                });

                // Assert: the stale file is handled without being read, so the folder may go
                Assert.True(result);
                Assert.Equal((1, 42L), ReadCounter(conn, "Current"));
                // ...and it belongs to an installed service, so the orphan report must not name it
                Assert.DoesNotContain("belongs to no installed service", log);
            }
        }

        [Fact]
        public void Initialize_CounterFileLocked_KeepsTheFolderAndDoesNotImportItAtALaterStart()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Locked");
                DowngradeToVersion9(conn);
                var time = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc);
                var path = WriteCounterFile("Locked", "5", time);

                // Act: the file cannot be read while it is held exclusively
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    SQLiteDbInitializer.Initialize(conn, _recoveryFolder);
                }

                // Assert: nothing imported, nothing deleted, and the migration itself did not fail
                Assert.Equal((null, null), ReadCounter(conn, "Locked"));
                Assert.True(File.Exists(path));
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));

                // Act: the next start, with the file readable
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: the import ran once, with the migration, so the folder is not scanned again
                Assert.Equal((null, null), ReadCounter(conn, "Locked"));
                Assert.True(File.Exists(path));
            }
        }

        [Fact]
        public void Initialize_DatabaseAlreadyMigrated_DoesNotScanTheLegacyRecoveryFolder()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a database already at the latest version, and a valid counter file whose row was never written
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Migrated");
                var path = WriteCounterFile("Migrated", "4", new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc));

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: the scan is bypassed, so nothing is imported and nothing is deleted
                Assert.Equal((null, null), ReadCounter(conn, "Migrated"));
                Assert.True(File.Exists(path));
            }
        }

        [Fact]
        public void Initialize_CounterFileOwnedByAnotherAccount_IsImportedAndTheFolderDeleted()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a counter file owned by the current user's own SID, neither BUILTIN\Administrators nor
                //          NT AUTHORITY\SYSTEM, as the wrapper left it when it ran under a service account (#7532)
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "ServiceAccount");
                DowngradeToVersion9(conn);
                var time = new DateTime(2026, 9, 25, 0, 0, 0, DateTimeKind.Utc);
                var path = WriteCounterFile("ServiceAccount", "8", time);
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var acl = new FileInfo(path).GetAccessControl();
                    acl.SetOwner(identity.User);
                    new FileInfo(path).SetAccessControl(acl);
                    Assert.Equal(identity.User, new FileInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
                }

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: imported whatever its owner, and the folder deleted
                Assert.Equal((8, time.Ticks), ReadCounter(conn, "ServiceAccount"));
                Assert.False(Directory.Exists(_recoveryFolder), "the recovery folder is deleted once the import passed");
            }
        }

        [Fact]
        public void Initialize_CounterFileWithASecondHardLink_IsSkippedAndKept()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: the counter file is also reachable under a second name outside the folder
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Linked");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("Linked", "6", new DateTime(2026, 9, 26, 0, 0, 0, DateTimeKind.Utc));
                var secondName = Path.Combine(TempDirectory, "elsewhere.dat");
                Assert.True(CreateHardLink(secondName, path, IntPtr.Zero), $"CreateHardLink failed: {Marshal.GetLastWin32Error()}");

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: neither imported nor deleted, under either name
                Assert.Equal((null, null), ReadCounter(conn, "Linked"));
                Assert.True(File.Exists(path));
                Assert.Equal("6", File.ReadAllText(secondName));
            }
        }

        [Fact]
        public void Initialize_OversizedCounterFile_IsSkippedAndKept()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a 1 MiB counter file, far larger than any counter the wrapper wrote
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Huge");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("Huge", new string('9', 1024 * 1024), new DateTime(2026, 9, 27, 0, 0, 0, DateTimeKind.Utc));

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: not read, not imported, not deleted, and the migration still committed
                Assert.Equal((null, null), ReadCounter(conn, "Huge"));
                Assert.True(File.Exists(path));
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }
        }

        [Theory]
        [InlineData(0, true)]   // exactly the 1024 byte cap: still imported
        [InlineData(1, false)]  // one byte more: skipped and kept
        public void Initialize_CounterFileAtAndJustOverTheSizeCap_ImportsTheFirstAndSkipsTheSecond(int bytesOverCap, bool imported)
        {
            using (var conn = CreateConnection())
            {
                // Arrange: leading spaces are trimmed by the parse, so a file padded to the cap still reads as 7
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Boundary");
                DowngradeToVersion9(conn);
                var time = new DateTime(2026, 9, 28, 0, 0, 0, DateTimeKind.Utc);
                // 1024 is the documented cap, pinned here as a literal so raising or lowering the constant is caught
                var size = 1024 + bytesOverCap;
                var path = WriteCounterFile("Boundary", new string(' ', size - 1) + "7", time);
                Assert.Equal(size, new FileInfo(path).Length);

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert
                var expected = imported ? ((int?)7, (long?)time.Ticks) : ((int?)null, (long?)null);
                Assert.Equal(expected, ReadCounter(conn, "Boundary"));
                Assert.Equal(!imported, File.Exists(path));
            }
        }

        [Fact]
        public void Initialize_CounterFileIsASymbolicLink_IsSkippedAndTheTargetKept()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: the counter file's name is a link to a file outside the folder
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Symlinked");
                DowngradeToVersion9(conn);
                Directory.CreateDirectory(_recoveryFolder);
                var target = Path.Combine(TempDirectory, "target.dat");
                File.WriteAllText(target, "9");
                var link = Path.Combine(_recoveryFolder, LegacyRecoveryImporter.GetCounterFileName("Symlinked"));

                // When the runner cannot create a symbolic link there is nothing to assert
                if (!CreateSymbolicLink(link, target, 0))
                    return;

                // Act
                SQLiteDbInitializer.Initialize(conn, _recoveryFolder);

                // Assert: not imported through the link, and neither the link nor its target is deleted
                Assert.Equal((null, null), ReadCounter(conn, "Symlinked"));
                Assert.True(File.Exists(link));
                Assert.Equal("9", File.ReadAllText(target));
            }
        }

        [Fact]
        public void Initialize_CounterFileWithASecondHardLink_LogsTheSecurityWarningWithTheLinkCount()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "LinkedLog");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("LinkedLog", "6", new DateTime(2026, 9, 26, 0, 0, 0, DateTimeKind.Utc));
                Assert.True(CreateHardLink(Path.Combine(TempDirectory, "elsewhere-log.dat"), path, IntPtr.Zero), $"CreateHardLink failed: {Marshal.GetLastWin32Error()}");

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Contains($"Security: the legacy restart attempts file '{path}' was not imported because it has 2 hard links. It is not deleted, and the recovery folder is kept.", log);
            }
        }

        [Fact]
        public void Initialize_CounterFileOneByteOverTheSizeCap_LogsTheSecurityWarningWithTheSize()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "HugeLog");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("HugeLog", new string(' ', 1024) + "7", new DateTime(2026, 9, 27, 0, 0, 0, DateTimeKind.Utc));

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Contains($"Security: the legacy restart attempts file '{path}' was not imported because it is 1025 bytes, far more than a restart attempts counter.", log);
            }
        }

        [Fact]
        public void Initialize_CounterFileIsASymbolicLink_LogsTheSecurityWarningNamingTheReparsePoint()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "SymlinkedLog");
                DowngradeToVersion9(conn);
                Directory.CreateDirectory(_recoveryFolder);
                var target = Path.Combine(TempDirectory, "target-log.dat");
                File.WriteAllText(target, "9");
                var link = Path.Combine(_recoveryFolder, LegacyRecoveryImporter.GetCounterFileName("SymlinkedLog"));

                // When the runner cannot create a symbolic link there is nothing to assert
                if (!CreateSymbolicLink(link, target, 0))
                    return;

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Contains($"Security: the legacy restart attempts file '{link}' was not imported because it is a reparse point (a symbolic link or junction).", log);
            }
        }

        [Fact]
        public void Initialize_CounterFileLocked_LogsThatTheFileWasNotImportedAndTheFolderIsKept()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "LockedLog");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("LockedLog", "5", new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc));

                // Act: the file cannot be read while it is held exclusively
                string log;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));
                }

                // Assert
                Assert.Contains($"Could not import the legacy restart attempts file '{path}' of service 'LockedLog'; the recovery folder is kept.", log);
                Assert.DoesNotContain("Imported ", log);
                Assert.DoesNotContain($"'{path}' belongs to no installed service", log);
            }
        }

        [Fact]
        public void Initialize_LegacyRecoveryFolder_LogsHowManyCountersWereImported()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: three services, two of them with a counter file
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "AlphaLog");
                AddService(conn, "BetaLog");
                AddService(conn, "GammaLog");
                DowngradeToVersion9(conn);
                WriteCounterFile("AlphaLog", "3", new DateTime(2026, 9, 30, 8, 0, 0, DateTimeKind.Utc));
                WriteCounterFile("BetaLog", "12", new DateTime(2026, 10, 1, 9, 30, 0, DateTimeKind.Utc));

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Contains($"Imported 2 restart attempts counter(s) from the legacy recovery folder '{_recoveryFolder}' into the database.", log);
            }
        }

        [Fact]
        public void Initialize_NoRecoveryFolder_ImportsNothing()
        {
            using (var conn = CreateConnection())
            {
                // Arrange
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "NoFolder");
                DowngradeToVersion9(conn);

                // Act
                var ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                // Assert
                Assert.Null(ex);
                Assert.Equal((null, null), ReadCounter(conn, "NoFolder"));
                Assert.False(Directory.Exists(_recoveryFolder));
            }
        }

        [Fact]
        public void DeleteFolder_MissingFolder_ReturnsTrue()
        {
            // Arrange, Act & Assert
            Assert.True(LegacyRecoveryImporter.DeleteFolder(Path.Combine(TempDirectory, "absent")));
        }

        [Fact]
        public void DeleteFolder_FolderIsALink_DeletesTheLinkAndLeavesTheTargetContent()
        {
            // Arrange
            var target = Path.Combine(TempDirectory, "target");
            var link = Path.Combine(TempDirectory, "link");
            Directory.CreateDirectory(target);
            var keep = Path.Combine(target, "keep.dat");
            File.WriteAllText(keep, "7");

            // .NET Framework has no Directory.CreateSymbolicLink; a directory junction is the same reparse point
            // and needs no privilege. When the runner cannot create one there is nothing to assert.
            try
            {
                using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = TestProcessStarter.CmdPath,
                    Arguments = "/c mklink /J \"" + link + "\" \"" + target + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    mklink.WaitForExit();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is System.ComponentModel.Win32Exception)
            {
                return;
            }

            if (!Directory.Exists(link))
                return;

            // Act
            var result = LegacyRecoveryImporter.DeleteFolder(link);

            // Assert
            Assert.True(result);
            Assert.False(Directory.Exists(link));
            Assert.True(File.Exists(keep), "the link target's content must survive");
        }

        [Fact]
        public void DeleteFolder_FileInsideIsHeldOpen_ReturnsFalseAndKeepsTheFolder()
        {
            // Arrange
            var folder = Path.Combine(TempDirectory, "recovery-locked");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "held.dat");
            File.WriteAllText(file, "1");

            // Act
            bool result;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                result = LegacyRecoveryImporter.DeleteFolder(folder);
            }

            // Assert
            Assert.False(result);
            Assert.True(File.Exists(file));
        }

        [Fact]
        public void Initialize_CounterFileThatDeniesRead_IsNotImportedAndTheMigrationStillCompletes()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a counter file whose DACL denies the current user FILE_READ_DATA, so opening it for
                // reading throws UnauthorizedAccessException rather than IOException
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Denied");
                DowngradeToVersion9(conn);
                var path = WriteCounterFile("Denied", "5", new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc));
                var file = new FileInfo(path);

                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var deny = new FileSystemAccessRule(identity.User, FileSystemRights.ReadData, AccessControlType.Deny);
                    var acl = file.GetAccessControl();
                    acl.AddAccessRule(deny);
                    file.SetAccessControl(acl);

                    try
                    {
                        // The arrangement holds on this runner: a plain read is refused with the exception under test
                        Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(path));

                        // Act
                        var ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                        // Assert: nothing imported, nothing deleted, and the migration itself did not fail
                        Assert.Null(ex);
                        Assert.Equal((null, null), ReadCounter(conn, "Denied"));
                        Assert.True(File.Exists(path));
                        Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                    }
                    finally
                    {
                        // Give the read right back so the temporary directory can be cleaned up
                        acl.RemoveAccessRule(deny);
                        file.SetAccessControl(acl);
                    }
                }
            }
        }

        [Fact]
        public void Initialize_RecoveryFolderCannotBeListed_StillImportsTheCounterAndCompletesTheMigration()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a counter file to import, in a folder whose DACL denies the current user List Folder, so
                // the orphan report's Directory.EnumerateFiles throws after the import itself has passed
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                AddService(conn, "Unlistable");
                DowngradeToVersion9(conn);
                var time = new DateTime(2026, 9, 28, 0, 0, 0, DateTimeKind.Utc);
                WriteCounterFile("Unlistable", "4", time);
                var folder = new DirectoryInfo(_recoveryFolder);

                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var deny = new FileSystemAccessRule(identity.User, FileSystemRights.ListDirectory, AccessControlType.Deny);
                    var acl = folder.GetAccessControl();
                    acl.AddAccessRule(deny);
                    folder.SetAccessControl(acl);

                    try
                    {
                        // The arrangement holds on this runner: listing is refused with the exception under test
                        Assert.Throws<UnauthorizedAccessException>(() => Directory.EnumerateFiles(_recoveryFolder).ToList());

                        // Act
                        var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, _recoveryFolder));

                        // Assert: the counter was imported, the migration completed, and the listing failure was only logged
                        Assert.Equal((4, time.Ticks), ReadCounter(conn, "Unlistable"));
                        Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                        Assert.Contains($"Could not list the legacy recovery folder '{_recoveryFolder}' to report files that belong to no installed service.", log);
                    }
                    finally
                    {
                        // Give the right back so the temporary directory can be cleaned up
                        acl.RemoveAccessRule(deny);
                        folder.SetAccessControl(acl);
                    }
                }
            }
        }

        [Fact]
        public void DeleteFolder_FileInsideIsReadOnly_ReturnsFalseAndKeepsTheFolder()
        {
            // Arrange: deleting a read-only file is refused with UnauthorizedAccessException, not IOException
            var folder = Path.Combine(TempDirectory, "recovery-readonly");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "readonly.dat");
            File.WriteAllText(file, "1");
            File.SetAttributes(file, FileAttributes.ReadOnly);

            try
            {
                // Act
                var result = LegacyRecoveryImporter.DeleteFolder(folder);

                // Assert
                Assert.False(result);
                Assert.True(File.Exists(file));
            }
            finally
            {
                // Clear the attribute so the temporary directory can be cleaned up
                File.SetAttributes(file, FileAttributes.Normal);
            }
        }
    }
}
