using Dapper;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System;
using System.Data.Common;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Servy.Infrastructure.IntegrationTests.Data
{
    /// <summary>
    /// Runs the pre-migration backup of <see cref="SQLiteDbInitializer"/> (#8440) against real database files: a database
    /// that needs a migration is copied to one self-contained <c>.bak</c> file next to it before anything is migrated, no
    /// backup is made when there is nothing to migrate or no file to copy, and a failed backup stops the initialization
    /// with the database left as it was found. The backup is taken under the migration's write lock (#8442), so two
    /// starts that run together write one backup and migrate once.
    /// </summary>
    [Collection(DatabaseTestCollection.Name)]
    public class SQLiteDbInitializerBackupIntegrationTests : TempDirectoryTestBase
    {
        /// <summary>The time every backup of these tests is named after.</summary>
        private static readonly DateTime BackupTimestampUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        /// <summary>
        /// The time the second of two concurrent starts names its backup after, one second after
        /// <see cref="BackupTimestampUtc"/>, so a second backup cannot hide behind the first one's file name.
        /// </summary>
        private static readonly DateTime SecondBackupTimestampUtc = BackupTimestampUtc.AddSeconds(1);

        /// <summary>
        /// How long the first of two concurrent starts keeps its write lock after the second start has begun, so the
        /// second start reaches the lock while it is held.
        /// </summary>
        private static readonly TimeSpan LockHoldTime = TimeSpan.FromSeconds(2);

        /// <summary>
        /// How long, in milliseconds, a connection of these tests waits for another connection's write lock before SQLite
        /// reports the database as locked. It comfortably exceeds <see cref="LockHoldTime"/> plus the first start's
        /// migration on a loaded runner: without a busy timeout, System.Data.SQLite stops retrying after about three
        /// seconds, so the second of two concurrent starts could fail with "database is locked" before the first
        /// committed (#8459).
        /// </summary>
        private const int BusyTimeoutMilliseconds = 30000;

        /// <summary>How long a test waits for the second of two concurrent starts to return once the first has returned.</summary>
        private static readonly TimeSpan SecondStartTimeout = TimeSpan.FromSeconds(60);

        /// <summary>The database file every test of this class works on, in its own temporary directory.</summary>
        private string DatabasePath => Path.Combine(TempDirectory, "Servy.db");

        /// <summary>
        /// Opens a file-backed connection in the WAL journal mode the applications use, so the backup has to fold the
        /// <c>-wal</c> pages into its single file, with a busy timeout of <see cref="BusyTimeoutMilliseconds"/>, so a
        /// start that finds the write lock held waits for it.
        /// </summary>
        /// <param name="path">The database file.</param>
        /// <returns>The open connection.</returns>
        private static SQLiteConnection OpenWalConnection(string path)
        {
            var conn = new SQLiteConnection($"Data Source={path};Journal Mode=WAL;Pooling=False;BusyTimeout={BusyTimeoutMilliseconds};");
            conn.Open();
            return conn;
        }

        /// <summary>
        /// Initializes a new database to the latest schema, then takes it back to version 12 by dropping the two columns
        /// of the version 13 migration, and adds one service, so the next initialization runs that migration.
        /// </summary>
        /// <param name="conn">The open connection.</param>
        private static void CreateVersion12Database(DbConnection conn)
        {
            SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);
            conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} DROP COLUMN PreserveServiceState;");
            conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} DROP COLUMN PreservedStartupType;");
            conn.Execute("UPDATE SchemaInfo SET Version = 12 WHERE Id = 1;");
            conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('BackedUp', 'C:\\app.exe');");
        }

        /// <summary>Lists the backup files in the test's temporary directory.</summary>
        /// <returns>The full paths of the <c>.bak</c> files.</returns>
        private string[] GetBackupFiles() => Directory.GetFiles(TempDirectory, "*.bak");

        /// <summary>
        /// Runs two starts of <see cref="SQLiteDbInitializer"/> against <see cref="DatabasePath"/>, each on its own
        /// connection, as the host service and an application do after an upgrade. The first start, called back once it
        /// has written its backup and while it still holds the write lock, starts the second on another thread, waits
        /// until that thread is about to initialize, and keeps the lock for <see cref="LockHoldTime"/> more before it
        /// migrates and commits. The second start names its backup after <see cref="SecondBackupTimestampUtc"/>.
        /// </summary>
        /// <returns>What the second start did, and the log both starts wrote.</returns>
        private ConcurrentStartsResult RunTwoConcurrentStarts()
        {
            var result = new ConcurrentStartsResult();
            Thread second = null;
            using (var secondStarting = new ManualResetEventSlim(false))
            {
                result.Log = LogCapture.Run(() =>
                {
                    using (var first = OpenWalConnection(DatabasePath))
                    {
                        SQLiteDbInitializer.Initialize(first, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc, backupWritten: _ =>
                        {
                            second = new Thread(() =>
                            {
                                try
                                {
                                    using (var conn = OpenWalConnection(DatabasePath))
                                    {
                                        secondStarting.Set();
                                        SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, SecondBackupTimestampUtc);
                                    }
                                }
                                catch (Exception ex)
                                {
                                    result.SecondException = ex;
                                }
                                finally
                                {
                                    secondStarting.Set();
                                }
                            });
                            second.IsBackground = true;
                            second.Start();
                            secondStarting.Wait(SecondStartTimeout);
                            Thread.Sleep(LockHoldTime);
                            result.SecondReturnedWhileTheFirstHeldTheLock = !second.IsAlive;
                        });
                    }

                    result.SecondReturned = second != null && second.Join(SecondStartTimeout);
                });
            }

            return result;
        }

        /// <summary>
        /// What the second of two concurrent starts run by <see cref="RunTwoConcurrentStarts"/> did.
        /// </summary>
        private sealed class ConcurrentStartsResult
        {
            /// <summary>
            /// Gets or sets a value indicating whether the second start had already returned while the first start still
            /// held its write lock.
            /// </summary>
            public bool SecondReturnedWhileTheFirstHeldTheLock { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether the second start returned within <see cref="SecondStartTimeout"/>
            /// after the first start returned.
            /// </summary>
            public bool SecondReturned { get; set; }

            /// <summary>Gets or sets the exception the second start threw, or <see langword="null"/> when it threw none.</summary>
            public Exception SecondException { get; set; }

            /// <summary>Gets or sets the log both starts wrote, at the information level.</summary>
            public string Log { get; set; } = string.Empty;
        }

        [Fact]
        public void Initialize_FileDatabaseAtAnOlderSchemaVersion_WritesTheDatabaseAsFoundToOneSelfContainedBackupFile()
        {
            // Arrange
            var expectedBackupPath = DatabasePath + ".v12_20260102030405.bak";
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);

                // Assert: the live database was migrated
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }

            // Assert: exactly one backup, named after the old version and the time, with no sidecar file, and its header
            // says rollback journal (1, 1) rather than WAL (2, 2), so it opens without a -wal or -shm file
            Assert.Equal(new[] { expectedBackupPath }, GetBackupFiles());
            Assert.False(File.Exists(expectedBackupPath + "-wal"));
            Assert.False(File.Exists(expectedBackupPath + "-shm"));
            var header = File.ReadAllBytes(expectedBackupPath).Take(20).ToArray();
            Assert.Equal(new byte[] { 1, 1 }, new[] { header[18], header[19] });

            // Assert: the backup holds the database as it was before the migration
            using (var backup = new SQLiteConnection($"Data Source={expectedBackupPath};Pooling=False;"))
            {
                backup.Open();
                Assert.Equal(12, backup.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                Assert.Equal(1L, backup.QuerySingle<long>($"SELECT COUNT(*) FROM {SqlConstants.ServicesTableName} WHERE Name = 'BackedUp';"));
                var columns = backup.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("PreserveServiceState", columns);
            }
        }

        [Fact]
        public void Initialize_LegacyUnversionedFileDatabase_BacksItUpAsVersion0()
        {
            // Arrange: a services table without SchemaInfo, as written before schema versions existed
            var expectedBackupPath = DatabasePath + ".v0_20260102030405.bak";
            using (var conn = OpenWalConnection(DatabasePath))
            {
                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT, ExecutablePath TEXT NOT NULL);");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('LegacyV0', 'C:\\app.exe');");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);

                // Assert: the live database was migrated
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }

            // Assert: the backup holds the unversioned database
            Assert.Equal(new[] { expectedBackupPath }, GetBackupFiles());
            using (var backup = new SQLiteConnection($"Data Source={expectedBackupPath};Pooling=False;"))
            {
                backup.Open();
                Assert.Equal(0L, backup.QuerySingle<long>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';"));
                Assert.Equal(1L, backup.QuerySingle<long>($"SELECT COUNT(*) FROM {SqlConstants.ServicesTableName} WHERE Name = 'LegacyV0';"));
            }
        }

        [Fact]
        public void Initialize_NewFileDatabase_WritesNoBackup()
        {
            // Arrange
            using (var conn = OpenWalConnection(DatabasePath))
            {
                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);

                // Assert
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }

            // Assert
            Assert.Empty(GetBackupFiles());
        }

        [Fact]
        public void Initialize_FileDatabaseAtTheLatestSchemaVersion_WritesNoBackup()
        {
            // Arrange
            using (var conn = OpenWalConnection(DatabasePath))
            {
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);
            }

            // Assert
            Assert.Empty(GetBackupFiles());
        }

        [Fact]
        public void Initialize_InMemoryDatabaseAtAnOlderSchemaVersion_MigratesWithoutABackup()
        {
            // Arrange
            using (var conn = new SQLiteConnection("Data Source=:memory:;Version=3;New=True;"))
            {
                conn.Open();
                CreateVersion12Database(conn);

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc));

                // Assert: migrated, and no backup was attempted for a database that has no file
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                Assert.DoesNotContain("Backed up the database", log);
                Assert.DoesNotContain("Failed to back up the database", log);
            }
        }

        [Fact]
        public void Initialize_BackupCannotBeWritten_ThrowsAndLeavesTheDatabaseUnmigrated()
        {
            // Arrange: a folder already holds the backup's name, so SQLite cannot create the backup file
            var blockedBackupPath = DatabasePath + ".v12_20260102030405.bak";
            Directory.CreateDirectory(blockedBackupPath);
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);

                // Act
                var ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc));

                // Assert: the failure surfaced, and the database is still at version 12 without the version 13 columns
                Assert.IsType<SQLiteException>(ex);
                Assert.Equal(12, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("PreserveServiceState", columns);
            }

            // Assert: the folder that blocked the backup was left alone
            Assert.True(Directory.Exists(blockedBackupPath));
        }

        [Fact]
        public void Initialize_FileDatabaseWrittenByANewerServy_ThrowsAndWritesNoBackup()
        {
            // Arrange
            using (var conn = OpenWalConnection(DatabasePath))
            {
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc);
                conn.Execute($"UPDATE SchemaInfo SET Version = {SQLiteDbInitializer.LatestSchemaVersion + 1} WHERE Id = 1;");

                // Act
                var ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc));

                // Assert: the newer database is refused, not migrated
                Assert.IsType<InvalidOperationException>(ex);
            }

            // Assert: nothing to migrate means nothing to back up
            Assert.Empty(GetBackupFiles());
        }

        [Fact]
        public void Initialize_BackupFailsOnAFileItDidNotCreate_KeepsThatFileLogsAndLeavesTheDatabaseUnmigrated()
        {
            // Arrange: a file that is not a SQLite database at the backup's name, so the backup fails after its file exists
            var backupPath = DatabasePath + ".v12_20260102030405.bak";
            var foreignContent = Enumerable.Repeat((byte)0x5A, 4096).ToArray();
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);
                File.WriteAllBytes(backupPath, foreignContent);

                // Act
                Exception ex = null;
                var log = LogCapture.Run(() =>
                {
                    ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc));
                });

                // Assert: the failure surfaced and was logged, and the database is still at version 12
                Assert.IsType<SQLiteException>(ex);
                Assert.Contains("CRITICAL: Failed to back up the database", log);
                Assert.Equal(12, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }

            // Assert: the file at the backup's name was there before this start, so it is kept, unchanged (#8442)
            Assert.True(File.Exists(backupPath));
            Assert.Equal(foreignContent, File.ReadAllBytes(backupPath));
        }

        [Fact]
        public void Initialize_SecondStartWhileTheFirstHoldsTheWriteLock_WaitsUntilTheFirstCommits()
        {
            // Arrange
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);
            }

            // Act
            var result = RunTwoConcurrentStarts();

            // Assert: the second start was still waiting while the first held the lock, and returned without an error
            // once the first had committed
            Assert.False(result.SecondReturnedWhileTheFirstHeldTheLock);
            Assert.True(result.SecondReturned);
            Assert.Null(result.SecondException);
            using (var conn = OpenWalConnection(DatabasePath))
            {
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }
        }

        [Fact]
        public void Initialize_TwoConcurrentStartsOnAnOutdatedDatabase_WriteExactlyOneBackupOfTheOldVersion()
        {
            // Arrange
            var expectedBackupPath = DatabasePath + ".v12_20260102030405.bak";
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);
            }

            // Act
            var result = RunTwoConcurrentStarts();

            // Assert: both starts returned, and only the first one wrote a backup, which holds version 12
            Assert.True(result.SecondReturned);
            Assert.Null(result.SecondException);
            Assert.Equal(new[] { expectedBackupPath }, GetBackupFiles());
            using (var backup = new SQLiteConnection($"Data Source={expectedBackupPath};Pooling=False;"))
            {
                backup.Open();
                Assert.Equal(12, backup.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
            }
        }

        [Fact]
        public void Initialize_StartThatGetsTheLockAfterAnotherStartCommitted_SkipsTheBackupAndTheMigration()
        {
            // Arrange
            var secondBackupPath = DatabasePath + ".v12_20260102030406.bak";
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);
            }

            // Act
            var result = RunTwoConcurrentStarts();

            // Assert: the second start wrote no backup of its own, and the version 13 migration ran once, in the first
            // start: a second run of it would log that the column is already present
            Assert.True(result.SecondReturned);
            Assert.Null(result.SecondException);
            Assert.False(File.Exists(secondBackupPath));
            Assert.Single(Regex.Matches(result.Log, Regex.Escape("Backed up the database")).Cast<Match>());
            Assert.Single(Regex.Matches(result.Log, Regex.Escape("Migrating database to Version 13: Adding 'PreserveServiceState' column.")).Cast<Match>());
            Assert.DoesNotContain("Schema already at Version 13", result.Log);
        }

        [Fact]
        public void Initialize_BackupFailsAfterItWroteTheFile_DeletesItAndRollsALegacyDatabaseBackToHowItWasFound()
        {
            // Arrange: a services table without SchemaInfo, and a callback that fails the backup once its file is written
            var backupPath = DatabasePath + ".v0_20260102030405.bak";
            var forced = new IOException("forced backup failure");
            bool backupFileWritten = false;
            using (var conn = OpenWalConnection(DatabasePath))
            {
                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT, ExecutablePath TEXT NOT NULL);");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('LegacyV0', 'C:\\app.exe');");

                // Act
                Exception ex = null;
                var log = LogCapture.Run(() =>
                {
                    ex = Record.Exception(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null, secureData: null, BackupTimestampUtc, backupWritten: path =>
                    {
                        backupFileWritten = File.Exists(path);
                        throw forced;
                    }));
                });

                // Assert: the failure surfaced unchanged and was logged, and the transaction was rolled back: no SchemaInfo
                // table, the legacy row untouched
                Assert.True(backupFileWritten);
                Assert.Same(forced, ex);
                Assert.Contains("CRITICAL: Failed to back up the database", log);
                Assert.Equal(0L, conn.QuerySingle<long>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';"));
                Assert.Equal(1L, conn.QuerySingle<long>($"SELECT COUNT(*) FROM {SqlConstants.ServicesTableName} WHERE Name = 'LegacyV0';"));
            }

            // Assert: the backup file this start wrote was deleted
            Assert.False(File.Exists(backupPath));
            Assert.Empty(GetBackupFiles());
        }
    }
}
