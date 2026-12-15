using Dapper;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System;
using System.Data.Common;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;

namespace Servy.Infrastructure.IntegrationTests.Data
{
    /// <summary>
    /// Runs the pre-migration backup of <see cref="SQLiteDbInitializer"/> (#8440) against real database files: a database
    /// that needs a migration is copied to one self-contained <c>.bak</c> file next to it before anything is written, no
    /// backup is made when there is nothing to migrate or no file to copy, and a failed backup stops the initialization
    /// with the database left as it was found.
    /// </summary>
    [Collection(DatabaseTestCollection.Name)]
    public class SQLiteDbInitializerBackupIntegrationTests : TempDirectoryTestBase
    {
        /// <summary>The time every backup of these tests is named after.</summary>
        private static readonly DateTime BackupTimestampUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        /// <summary>The database file every test of this class works on, in its own temporary directory.</summary>
        private string DatabasePath => Path.Combine(TempDirectory, "Servy.db");

        /// <summary>
        /// Opens a file-backed connection in the WAL journal mode the applications use, so the backup has to fold the
        /// <c>-wal</c> pages into its single file.
        /// </summary>
        /// <param name="path">The database file.</param>
        /// <returns>The open connection.</returns>
        private static SQLiteConnection OpenWalConnection(string path)
        {
            var conn = new SQLiteConnection($"Data Source={path};Journal Mode=WAL;Pooling=False;");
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
        public void Initialize_BackupFailsAfterItsFileExists_DeletesThePartialFileLogsAndLeavesTheDatabaseUnmigrated()
        {
            // Arrange: a file that is not a SQLite database at the backup's name, so the backup fails after its file exists
            var backupPath = DatabasePath + ".v12_20260102030405.bak";
            using (var conn = OpenWalConnection(DatabasePath))
            {
                CreateVersion12Database(conn);
                File.WriteAllBytes(backupPath, Enumerable.Repeat((byte)0x5A, 4096).ToArray());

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

            // Assert: the file at the backup's name was removed. The test wrote it before the backup ran, so this pins
            // the catch deleting a file this start did not create (#8442); change this assertion with that fix
            Assert.False(File.Exists(backupPath));
        }
    }
}
