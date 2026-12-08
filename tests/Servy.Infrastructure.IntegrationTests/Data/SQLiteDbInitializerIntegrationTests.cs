using Dapper;
using Servy.Core.Resources;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Servy.Infrastructure.IntegrationTests.Data
{
    [Collection(DatabaseTestCollection.Name)]
    public class SQLiteDbInitializerIntegrationTests
    {
        /// <summary>
        /// Helper to create a fresh, isolated in-memory database connection for each test.
        /// </summary>
        private static DbConnection CreateConnection()
        {
            var conn = new SQLiteConnection("Data Source=:memory:;Version=3;New=True;");
            conn.Open();
            return conn;
        }

        /// <summary>
        /// Shared helper to seed the SchemaInfo table utilizing the exact, production-grade
        /// constraint definitions to prevent test configuration drift.
        /// </summary>
        private static void SeedSchemaInfo(DbConnection conn, int version)
        {
            // Create table with production constraints (CHECK constraint for Id and NOT NULL on Version)
            conn.Execute("CREATE TABLE SchemaInfo (Id INTEGER PRIMARY KEY CHECK (Id = 1), Version INTEGER NOT NULL);");
            conn.Execute("INSERT INTO SchemaInfo (Id, Version) VALUES (1, @version);", new { version });
        }

        #region Standard Migrations & Core Branches

        [Fact]
        public void Initialize_FreshDatabase_AppliesAllMigrationsAndReconciles()
        {
            // Arrange
            using (var conn = CreateConnection())
            {
                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, version);

                var tables = conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table';").ToList();
                Assert.Contains(SqlConstants.ServicesTableName, tables);
                Assert.Contains("SchemaInfo", tables);

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.Contains("EnableSizeRotation", columns); // Applied by V2
                Assert.Contains("EnableConsoleUI", columns); // Applied by V3
                Assert.Contains("RecoveryOnCleanExit", columns); // Applied by V5

                // Assert Version 7 Heartbeat columns exist on a fresh installation
                Assert.Contains("HeartbeatUrl", columns);
                Assert.Contains("HeartbeatUrlTimeoutSeconds", columns);
                Assert.Contains("EnableHeartbeatUrlFlags", columns);

                // Assert Version 8 CpuAffinity column exists on a fresh installation
                Assert.Contains("CpuAffinity", columns);

                // Verify the structural index details map directly to the modern COLLATE UNICODE_NOCASE layout rules (Applied by V6)
                var indexList = conn.Query($"PRAGMA index_list('{SqlConstants.ServicesTableName}');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                var targetingIndex = indexList.FirstOrDefault(idx => string.Equals(idx["name"]?.ToString(), "idx_services_name_unique", StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(targetingIndex);
                Assert.Equal(1L, Convert.ToInt64(targetingIndex["unique"]));

                // Confirm index expression metadata properties use the raw column reference
                var indexInfo = conn.Query("PRAGMA index_info('idx_services_name_unique');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                Assert.Single(indexInfo);
                Assert.Equal("Name", indexInfo[0]["name"]?.ToString());
            }
        }

        [Fact]
        public void Initialize_OnMigrationFailure_RollsBackTransactionAndRethrows()
        {
            // Arrange: Poison the database to force a SQL exception during ApplyVersion1
            // By creating 'Services' as a VIEW, the subsequent 'CREATE UNIQUE INDEX' on it will throw a SQLiteException.
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 0);
                conn.Execute($"CREATE VIEW {SqlConstants.ServicesTableName} AS SELECT 1 AS Id;");

                // Act & Assert
                Assert.Throws<SQLiteException>(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));

                // Assert
                // The stored version is still 0, with or without the rollback: ApplyVersion1 throws before Initialize records version 1
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(0, version); // Version should NOT have incremented to 1
            }
        }

        [Fact]
        public void Initialize_NullConnection_ThrowsArgumentNullException()
        {
            // Arrange
            DbConnection connection = null;

            // Act
            var ex = Assert.Throws<ArgumentNullException>(() => SQLiteDbInitializer.Initialize(connection, legacyRecoveryFolderPath: null));

            // Assert
            Assert.Equal("connection", ex.ParamName);
        }

        [Fact]
        public void Initialize_DatabaseNewerThanLatestSchemaVersion_RefusesAndThrows()
        {
            // Arrange: a database written by a newer Servy than this build supports.
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, SQLiteDbInitializer.LatestSchemaVersion + 1);

                // Act & Assert
                // Reconciliation must be refused outright: it would ADD COLUMN for anything the
                // newer version renamed.
                var ex = Assert.Throws<InvalidOperationException>(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));
                Assert.Equal(string.Format(Strings.Msg_DatabaseSchemaTooNew, SQLiteDbInitializer.LatestSchemaVersion + 1, SQLiteDbInitializer.LatestSchemaVersion), ex.Message);

                // The refusal leaves the database exactly as it was found.
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion + 1, version);
            }
        }

        [Fact]
        public void Initialize_DatabaseNewerThanLatestSchemaVersion_LocalizesTheMessageAndLogsEnglish()
        {
            // Arrange: a database written by a newer Servy, refused while the display language is French
            var newer = SQLiteDbInitializer.LatestSchemaVersion + 1;
            var english = string.Format(CultureInfo.InvariantCulture,
                Strings.ResourceManager.GetString(nameof(Strings.Msg_DatabaseSchemaTooNew), CultureInfo.InvariantCulture),
                newer, SQLiteDbInitializer.LatestSchemaVersion);
            using (var conn = CreateConnection())
            using (new UiCultureScope("fr")) // the message is French, the log text must stay English
            {
                SeedSchemaInfo(conn, newer);

                // Act
                var (ex, log) = LogCapture.Run(() =>
                    Assert.Throws<InvalidOperationException>(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null)));

                // Assert: the start-up error dialog shows the resource in the display language, the file log the English text
                Assert.Equal(string.Format(Strings.Msg_DatabaseSchemaTooNew, newer, SQLiteDbInitializer.LatestSchemaVersion), ex.Message);
                Assert.NotEqual(english, ex.Message);
                Assert.Contains(english, log);
                Assert.DoesNotContain(ex.Message, log);
            }
        }

        #endregion

        #region Legacy Upgrades & Deduplication (Version 0)

        [Fact]
        public void Initialize_LegacyUnversionedDatabase_PerformsDeduplicationAndUpgrades()
        {
            // Arrange: Simulate an old V0 database using the reflection scaffold helper
            using (var conn = CreateConnection())
            {
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT", "EnableRotation INTEGER" };
                var seedData = new Dictionary<string, string>
                {
                    { "Name", "'TestService'" },
                    { "EnableRotation", "1" }
                };

                // Build the structural schema with strict column alignments populated
                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "EnableRotation", "EnableSizeRotation");

                // Insert two case-duplicates sequentially (Id 2..3); dedup must keep MIN(Id)=1,
                // so a last-write-wins/MAX(Id) implementation would fail the assertion below.
                var duplicateSeed1 = new Dictionary<string, string>(seedData) { ["Name"] = "'testservice'", ["EnableRotation"] = "0" };
                var duplicateSeed2 = new Dictionary<string, string>(seedData) { ["Name"] = "'TESTSERVICE'", ["EnableRotation"] = "0" };

                InsertLegacyRow(conn, context, duplicateSeed1);
                InsertLegacyRow(conn, context, duplicateSeed2);

                // Create the legacy non-unique index to trigger the index replacement branch
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");

                // Act
                // Trigger migration, executing MIN(Id) evaluation to clean up duplicates deterministically
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.True(version >= SQLiteDbInitializer.LatestSchemaVersion, $"Database should be migrated to at least the latest schema version ({SQLiteDbInitializer.LatestSchemaVersion}).");

                // Verify Deduplication (the absolute smallest historical record ID=1 must win)
                var services = conn.Query($"SELECT Id FROM {SqlConstants.ServicesTableName};").ToList();
                Assert.Single(services);
                Assert.Equal(1L, (long)services[0].Id);

                // Verify the old index was dropped and replaced with a UNIQUE index
                var indexInfo = conn.QuerySingle($"PRAGMA index_list('{SqlConstants.ServicesTableName}');");
                Assert.Equal("idx_services_name_unique", (string)indexInfo.name);
                Assert.Equal(1L, (long)indexInfo.unique);

                // Verify 'EnableRotation' was renamed to 'EnableSizeRotation'
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("EnableRotation", columns);
                Assert.Contains("EnableSizeRotation", columns);
            }
        }

        [Fact]
        public void Initialize_LegacyUnversionedDatabaseWithDuplicatesAndAnUnrelatedService_RemovesOnlyTheDuplicates()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: an unversioned database holding one case-duplicate pair (Ids 1 and 2) and one
                // service whose name collides with nothing (Id 3)
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT", "EnableRotation INTEGER" };
                var seedData = new Dictionary<string, string> { { "Name", "'TestService'" }, { "EnableRotation", "1" } };
                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "EnableRotation", "EnableSizeRotation");
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'testservice'" });
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'OtherService'" });
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: the duplicate group lost its newer row, and the service outside the group is untouched
                var names = conn.Query<string>($"SELECT Name FROM {SqlConstants.ServicesTableName} ORDER BY Id;").ToList();
                Assert.Equal(new[] { "TestService", "OtherService" }, names);
            }
        }

        [Theory]
        [InlineData(false)] // only the new column: both terms are false, so this row pins the kept value, not a term
        [InlineData(true)]  // both columns: the second term decides
        public void Initialize_LegacyUnversionedDatabaseThatAlreadyHasEnableSizeRotation_SkipsTheRenameAndKeepsTheValue(bool alsoHasOldColumn)
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a Services table and no SchemaInfo row, so Initialize takes the unversioned path
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT", "EnableSizeRotation INTEGER" };
                var seedData = new Dictionary<string, string> { { "Name", "'LegacyV0'" }, { "EnableSizeRotation", "1" } };
                if (alsoHasOldColumn)
                {
                    baseColumns.Add("EnableRotation INTEGER");
                    seedData.Add("EnableRotation", "0");
                }
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "EnableRotation", "EnableSizeRotation");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: the upgrade completed and the value in the new column is the one that was stored
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                Assert.Equal(1L, conn.QuerySingle<long>($"SELECT EnableSizeRotation FROM {SqlConstants.ServicesTableName} WHERE Name = 'LegacyV0';"));
            }
        }

        [Fact]
        public void Initialize_LegacyUnversionedDatabaseWithNeitherRotationColumn_SkipsTheRenameAndAddsTheNewColumn()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a Services table with neither rotation column and no SchemaInfo row. The row with only
                // EnableSizeRotation cannot tell the guard's first term from its second (both are false there), so
                // this layout is the one where only the first term keeps the rename from running.
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'LegacyV0'" } };
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "EnableRotation", "EnableSizeRotation");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: the upgrade completed, the missing column was added rather than renamed into, and the row survived
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("EnableRotation", columns);
                Assert.Contains("EnableSizeRotation", columns);
                Assert.Equal(1L, conn.QuerySingle<long>($"SELECT COUNT(*) FROM {SqlConstants.ServicesTableName} WHERE Name = 'LegacyV0';"));
            }
        }

        [Fact]
        public void Initialize_LegacyUnversionedDatabaseWithOnlyEnableRotation_RenamesTheColumnAndKeepsTheValue()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a Services table and no SchemaInfo row, with the setting stored under the old column name only.
                // This is the layout where both terms of the guard hold, so the rename runs.
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT", "EnableRotation INTEGER" };
                var seedData = new Dictionary<string, string> { { "Name", "'LegacyV0'" }, { "EnableRotation", "1" } };
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "EnableRotation", "EnableSizeRotation");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: the stored setting moved with the column instead of being reset
                Assert.Equal(1L, conn.QuerySingle<long?>($"SELECT EnableSizeRotation FROM {SqlConstants.ServicesTableName} WHERE Name = 'LegacyV0';"));

                // Assert: the old column was renamed, not left behind for the version 4 rebuild to park as an orphan
                var tables = conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table';").ToList();
                Assert.DoesNotContain($"{SqlConstants.ServicesTableName}_orphans_v4", tables);
            }
        }

        #endregion

        #region V4 Rebuild & Helper Skip Branches

        [Fact]
        public void Initialize_Version3Database_WithOrphanColumn_PreservesOrphanDataInBackupTable()
        {
            // Arrange: Set DB exactly to V3 state using faithful schema constraints
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 3);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT NOT NULL", "OldOrphanData TEXT" };
                var seedData = new Dictionary<string, string>
                {
                    { "Name", "'LegacyAgent'" },
                    { "OldOrphanData", "'CriticalConfigToken_XYZ'" }
                };

                // Dynamically append expected strict NOT NULL columns via scaffold helper
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Act
                // Triggers ApplyVersion4 table-rebuild execution path
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.True(version >= 4);

                // 1. Verify the active production table was rebuilt clean without the orphan column
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("OldOrphanData", columns);

                // 2. Confirms backup side-table exists and retains original structure
                var tables = conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table';").ToList();
                Assert.Contains($"{SqlConstants.ServicesTableName}_orphans_v4", tables);

                // 3. Confirm exact values and binding Id keys survived the drop sequence completely
                var orphanData = conn.QuerySingle($"SELECT Id, OldOrphanData FROM {SqlConstants.ServicesTableName}_orphans_v4;");
                Assert.Equal(1L, (long)orphanData.Id);
                Assert.Equal("CriticalConfigToken_XYZ", (string)orphanData.OldOrphanData);
            }
        }

        [Fact]
        public void Initialize_Version3Database_WithIndexOnOrphanColumn_LogsTheFailedRestoreAndRollsBack()
        {
            // Arrange: a V3 table whose user index sits on a column ApplyVersion4 treats as an orphan,
            // so the index cannot be re-created on the rebuilt table.
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 3);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT NOT NULL", "OldOrphanData TEXT" };
                var seedData = new Dictionary<string, string>
                {
                    { "Name", "'LegacyAgent'" },
                    { "OldOrphanData", "'CriticalConfigToken_XYZ'" }
                };
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");
                conn.Execute($"CREATE INDEX idx_custom_orphan ON {SqlConstants.ServicesTableName}(OldOrphanData);");

                // Act
                SQLiteException thrown = null;
                var log = LogCapture.Run(() =>
                {
                    thrown = Assert.Throws<SQLiteException>(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));
                });

                // Assert: the original SQLite error surfaces and the whole migration is rolled back
                Assert.Contains("OldOrphanData", thrown.Message);
                Assert.Equal(3, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.Contains("OldOrphanData", columns);

                var objects = conn.Query<string>("SELECT name FROM sqlite_master;").ToList();
                Assert.Contains("idx_custom_orphan", objects);
                Assert.DoesNotContain("Services_v4", objects);
                Assert.DoesNotContain($"{SqlConstants.ServicesTableName}_orphans_v4", objects);

                // Assert: the failure arm names the index it could not restore
                Assert.Contains("Failed to restore dependent index 'idx_custom_orphan'", log);
            }
        }

        [Fact]
        public void Initialize_Version3Database_WithUserIndexAndTrigger_RestoresDependentsPostRebuild()
        {
            // Arrange: Seed V3 database and attach custom index and trigger to Services table
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 3);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT NOT NULL", "DisplayName TEXT" };
                var seedData = new Dictionary<string, string>
                {
                    { "Name", "'ServiceWithDependents'" },
                    { "DisplayName", "'Display Service'" }
                };

                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "DisplayName");

                // Attach custom user index and trigger to verify snapshot and restore pipeline during ApplyVersion4
                conn.Execute($"CREATE INDEX idx_custom_displayname ON {SqlConstants.ServicesTableName}(DisplayName);");
                conn.Execute($@"
                    CREATE TRIGGER trg_custom_after_update
                    AFTER UPDATE ON {SqlConstants.ServicesTableName}
                    BEGIN
                        SELECT 1;
                    END;");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var dependents = conn.Query<(string Type, string Name)>($"SELECT type, name FROM sqlite_master WHERE tbl_name='{SqlConstants.ServicesTableName}' AND type IN ('index', 'trigger');").ToList();

                Assert.Contains(dependents, d => d.Type == "index" && d.Name == "idx_custom_displayname");
                Assert.Contains(dependents, d => d.Type == "trigger" && d.Name == "trg_custom_after_update");
            }
        }

        [Fact]
        public void MigrationHelpers_AlreadyApplied_SkipsGracefully()
        {
            // Arrange: Set DB to V1 state using faithful schema constraints
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 1);

                // Create table with 'EnableSizeRotation' already existing (triggers Rename skip existing branch)
                // Also lacks 'EnableRotation', but RenameColumnIfExists tests the target column first,
                // so this fixture does NOT reach the Rename source missing branch
                // 'RecoveryOnCleanExit' is pre-seeded, but the V4 rebuild recreates every expected column
                // before V5 runs, so V5's AddColumn skip branch is reached with or without it
                conn.Execute($@"
                    CREATE TABLE {SqlConstants.ServicesTableName} (
                        Id INTEGER PRIMARY KEY,
                        EnableSizeRotation INTEGER,
                        RecoveryOnCleanExit INTEGER
                    );
                ");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: The skips should allow the initialization to complete cleanly without throwing SQL syntax errors
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.True(version >= SQLiteDbInitializer.LatestSchemaVersion, $"Database should be migrated to at least the latest schema version ({SQLiteDbInitializer.LatestSchemaVersion}).");
            }
        }

        [Fact]
        public void ApplyVersion2_ExistingOldAndNewColumn_SkipsRename()
        {
            // Arrange: Simulate a weird state where BOTH the old and new columns exist.
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 1);
                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} (Id INTEGER PRIMARY KEY, EnableRotation INTEGER, EnableSizeRotation INTEGER);");

                // Act: Invoke ApplyVersion2 directly to bypass V4's destructive rebuild logic
                using (var tx = conn.BeginTransaction())
                {
                    TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "ApplyVersion2", conn, tx);
                    tx.Commit();

                    // Assert
                    var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                    Assert.Contains("EnableRotation", columns); // Left alone
                    Assert.Contains("EnableSizeRotation", columns); // Left alone
                }
            }
        }

        [Fact]
        public void ApplyVersion2_NeitherRotationColumnExists_SkipsRenameAndLogsMissingSource()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a Services table with neither the old nor the new column, so RenameColumnIfExists
                // reaches its "source column not found" arm. The log line is the arm's only observable output.
                SeedSchemaInfo(conn, 1);
                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} (Id INTEGER PRIMARY KEY, Name TEXT);");

                // Act: invoke the migration directly, as the sibling test does, to bypass V4's rebuild
                var log = LogCapture.Run(() =>
                {
                    using (var tx = conn.BeginTransaction())
                    {
                        TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "ApplyVersion2", conn, tx);
                        tx.Commit();
                    }
                });

                // Assert: no rename was attempted, no column appeared, and the skip names the missing source column
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("EnableRotation", columns);
                Assert.DoesNotContain("EnableSizeRotation", columns);
                Assert.Contains(
                    "Migration to Version 2 skipped: Source column 'EnableRotation' was not found in the 'Services' table layout.",
                    log);
            }
        }

        [Fact]
        public void Initialize_Version1DatabaseWithLegacyEnableRotation_RenamesColumnAndKeepsValue()
        {
            // Arrange: a database already cleanly tracking schema Version 1 that still carries the
            // pre-V2 column name, which is the only fixture that reaches ApplyVersion2's rename arm
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 1);
                // ExecutablePath is seeded because it and Name are the two NOT NULL columns the V4
                // rebuild recreates, and the row has to survive that copy for the assertions below
                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, ExecutablePath TEXT NOT NULL, EnableRotation INTEGER);");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Id, Name, ExecutablePath, EnableRotation) VALUES (1, 'LegacyV1', 'C:\\LegacyV1.exe', 1);");

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: V2 renamed the column in place, so the V1 user's setting survived the chain
                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();
                Assert.DoesNotContain("EnableRotation", columns);
                Assert.Contains("EnableSizeRotation", columns);
                Assert.Equal(1L, conn.QuerySingle<long>($"SELECT EnableSizeRotation FROM {SqlConstants.ServicesTableName} WHERE Id = 1;"));

                // Without the V2 rename, EnableRotation would be an orphan column by the time
                // ApplyVersion4 rebuilds the table, and the setting would be reset to its default
                var tables = conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table';").ToList();
                Assert.DoesNotContain("Services_orphans_v4", tables);
            }
        }

        #endregion

        #region V6 Explicit collation index (Name COLLATE UNICODE_NOCASE)

        [Fact]
        public void ApplyVersion6_AsciiCasingDuplicates_DeduplicatesAndAppliesNoCaseIndex()
        {
            // Arrange: Initialize a clean baseline up to Version 5 state using faithful schema constraints
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 5);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'Alpha-Service'" } };

                // Construct a valid pre-v6 table layout using the centralized factory
                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Setup the old functional index as NON-UNIQUE so it permits the insert of casing variations on legacy systems.
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");

                // Seed one case-duplicate after the baseline row (Ids 1 then 2); dedup must keep MIN(Id)=1,
                // so a last-write-wins/MAX(Id) implementation would fail the assertion below.
                var duplicateSeed = new Dictionary<string, string>(seedData) { ["Name"] = "'alpha-service'" };
                InsertLegacyRow(conn, context, duplicateSeed);

                // Act: Trigger initialization to catch version 5 -> 6 transition pipeline branch
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.True(version >= 6);

                // Verify table deduplication pass: only the oldest instance (Id = 1) survives the constraint cleanup
                var remainingServices = conn.Query($"SELECT Id, Name FROM {SqlConstants.ServicesTableName};").ToList();
                Assert.Single(remainingServices);
                Assert.Equal(1L, (long)remainingServices[0].Id);
                Assert.Equal("Alpha-Service", (string)remainingServices[0].Name);

                // Verify the structural index details map directly to the modern COLLATE UNICODE_NOCASE layout rules
                var indexList = conn.Query($"PRAGMA index_list('{SqlConstants.ServicesTableName}');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                var targetingIndex = indexList.FirstOrDefault(idx => string.Equals(idx["name"]?.ToString(), "idx_services_name_unique", StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(targetingIndex);
                Assert.Equal(1L, Convert.ToInt64(targetingIndex["unique"]));

                // Confirm index expression metadata properties use the raw column reference
                var indexInfo = conn.Query("PRAGMA index_info('idx_services_name_unique');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                Assert.Single(indexInfo);
                Assert.Equal("Name", indexInfo[0]["name"]?.ToString());
            }
        }

        [Fact]
        public void ApplyVersion6_CasingDuplicatesAndAnUnrelatedService_RemovesOnlyTheDuplicates()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a Version 5 database holding one case-duplicate pair (Ids 1 and 2) and one
                // service whose name collides with nothing (Id 3)
                SeedSchemaInfo(conn, 5);
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'Alpha-Service'" } };
                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'alpha-service'" });
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'Gamma-Service'" });

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: the duplicate group lost its newer row, and the service outside the group is untouched
                var names = conn.Query<string>($"SELECT Name FROM {SqlConstants.ServicesTableName} ORDER BY Id;").ToList();
                Assert.Equal(new[] { "Alpha-Service", "Gamma-Service" }, names);
            }
        }

        [Fact]
        public void ApplyVersion6_CasingDuplicates_LogsEachGroupNamingServiceKeptIdAndRemovedCount()
        {
            // Register the collation before the connection opens: Initialize is called from inside the
            // LogCapture lambda, which is compiled only when it runs, so nothing in this method body would
            // otherwise have loaded Servy.Infrastructure before a connection without UNICODE_NOCASE is opened.
            SQLiteFunction.RegisterFunction(typeof(UnicodeNoCaseCollation));

            using (var conn = CreateConnection())
            {
                // Arrange: the deleted rows are whole service configurations and the transaction commits them
                // away, so the per-group log line is the only record of what was removed. The sibling dedup
                // tests above assert the surviving row only, so they stay green with that line deleted.
                // The static logger is redirected to a private directory to read the lines back.
                SeedSchemaInfo(conn, 5);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'Beta-Service'" } };

                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Non-unique legacy index, so casing variants can be inserted the way a real pre-v6 database holds them
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");

                // Two variants of the kept row (Ids 2 and 3), so the removed count is 2 rather than 1
                // and a line that hardcodes 1, or reports the group count, fails the assertion below.
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'beta-service'" });
                InsertLegacyRow(conn, context, new Dictionary<string, string>(seedData) { ["Name"] = "'BETA-SERVICE'" });

                // Act: run the version 5 -> 6 transition, which performs the dedup pass
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));

                // Assert: the dedup really ran and kept the oldest row
                var remainingServices = conn.Query($"SELECT Id, Name FROM {SqlConstants.ServicesTableName};").ToList();
                Assert.Single(remainingServices);
                Assert.Equal(1L, (long)remainingServices[0].Id);

                // Assert: the log names the service, the kept ID and how many rows that group lost
                Assert.Contains("Version 6 Remediation: kept ID 1 for service name 'Beta-Service' and removed 2 case-variant row(s).", log);
            }
        }

        [Fact]
        public void ApplyVersion6_UnicodeCasingDuplicates_DeduplicatesAndAppliesUnicodeNoCaseIndex()
        {
            // Arrange: Initialize baseline up to Version 5 state using faithful schema constraints
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 5);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'Ä-Service'" } };

                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");
                conn.Execute($"CREATE INDEX idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));");

                // Seed duplicate rows utilizing wide non-ASCII variants out of case parity
                var duplicateSeed = new Dictionary<string, string>(seedData) { ["Name"] = "'ä-service'" };
                InsertLegacyRow(conn, context, duplicateSeed);

                // Act
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: Verify UNICODE_NOCASE successfully group-collapsed and purged the duplicate non-ASCII character entries
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.True(version >= 6);

                var remainingServices = conn.Query($"SELECT Id, Name FROM {SqlConstants.ServicesTableName};").ToList();
                Assert.Single(remainingServices);
                Assert.Equal(1L, (long)remainingServices[0].Id);
                Assert.Equal("Ä-Service", (string)remainingServices[0].Name);

                // Verify the structural unique index details map directly to the modern COLLATE UNICODE_NOCASE configuration rules
                var indexList = conn.Query($"PRAGMA index_list('{SqlConstants.ServicesTableName}');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                var targetingIndex = indexList.FirstOrDefault(idx => string.Equals(idx["name"]?.ToString(), "idx_services_name_unique", StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(targetingIndex);
                Assert.Equal(1L, Convert.ToInt64(targetingIndex["unique"]));

                // Confirm index expression metadata properties use the raw column reference
                var indexInfo = conn.Query("PRAGMA index_info('idx_services_name_unique');")
                                    .Select(x => (IDictionary<string, object>)x)
                                    .ToList();

                Assert.Single(indexInfo);
                Assert.Equal("Name", indexInfo[0]["name"]?.ToString());
            }
        }

        [Fact]
        public void UnicodeNoCaseCollation_InsertsAndQueriesNonAsciiCasing_EnforcesUniqueness()
        {
            // Arrange: Execute complete initialization runner to build schema and spin custom collations up
            using (var conn = CreateConnection())
            {
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Access internal definition engines seamlessly via centralized test reflection helper
                var expectedCols = (IEnumerable<string>)TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetExpectedColumns");

                var insertCols = new List<string> { "Name" };
                var paramMap1 = new DynamicParameters();
                var paramMap2 = new DynamicParameters();

                paramMap1.Add("Name", "ÖffnenService");
                paramMap2.Add("Name", "öffnenservice");

                // Dynamically populate all missing strict columns with safe data-type compliant mock values
                foreach (var col in expectedCols)
                {
                    if (col.Equals("Name", StringComparison.OrdinalIgnoreCase)) continue;

                    string sqlType = (string)TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetSqlType", col);

                    // If the column enforces NOT NULL and does not have a DEFAULT constraint, we must supply a value
                    if (sqlType.IndexOf("NOT NULL", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        sqlType.IndexOf("DEFAULT", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        insertCols.Add(col);
                        object mockValue = sqlType.IndexOf("TEXT", StringComparison.OrdinalIgnoreCase) >= 0 ? (object)"mock-path" : 0;

                        paramMap1.Add(col, mockValue);
                        paramMap2.Add(col, mockValue);
                    }
                }

                string sqlTemplate = $"INSERT INTO {SqlConstants.ServicesTableName} ({string.Join(", ", insertCols)}) VALUES ({string.Join(", ", insertCols.Select(c => "@" + c))});";

                // Act & Assert 1: Unique Constraint validation under custom UNICODE_NOCASE rule
                conn.Execute(sqlTemplate, paramMap1);

                // Assert that inserting a non-ASCII string with alternate casing is safely blocked by the unique index
                Assert.Throws<SQLiteException>(() => conn.Execute(sqlTemplate, paramMap2));

                // Act & Assert 2: Case-Insensitive query validation on deep wide char comparisons
                var foundId = conn.QueryFirstOrDefault<long?>(
                    $"SELECT Id FROM {SqlConstants.ServicesTableName} WHERE Name = 'ÖFFNENSERVICE' COLLATE UNICODE_NOCASE;");

                Assert.NotNull(foundId);
                Assert.True(foundId > 0);
            }
        }

        #endregion

        #region V7 External Heartbeat Migration Branches

        [Fact]
        public void ApplyVersion7_UpgradesFromVersion6_AppendsHeartbeatColumnsCleanly()
        {
            // Arrange: Establish schema explicitly at target Version 6 configuration checkpoint
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 6);

                // Build a pristine pre-v7 database using modern collation logic
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT COLLATE UNICODE_NOCASE NOT NULL" };
                var seedData = new Dictionary<string, string> { { "Name", "'HeartbeatMonitoredApp'" } };

                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Act: Run full initialization loop to trigger the V6 -> V7 ApplyVersion7 schema migration pipeline
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, version);

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();

                // Confirm the structural migration successfully appended the specific external heartbeat properties
                Assert.Contains("HeartbeatUrl", columns);
                Assert.Contains("HeartbeatUrlTimeoutSeconds", columns);
                Assert.Contains("EnableHeartbeatUrlFlags", columns);

                // Verify that default values for the fresh migration columns resolve safely to NULL for historical records
                var migratedRow = conn.QuerySingle($"SELECT HeartbeatUrl, HeartbeatUrlTimeoutSeconds, EnableHeartbeatUrlFlags FROM {SqlConstants.ServicesTableName} WHERE Id = 1;");
                Assert.Null(migratedRow.HeartbeatUrl);
                Assert.Null(migratedRow.HeartbeatUrlTimeoutSeconds);
                Assert.Null(migratedRow.EnableHeartbeatUrlFlags);
            }
        }

        #endregion

        #region V8 CPU Affinity Migration Branches

        [Fact]
        public void ApplyVersion8_UpgradesFromVersion7_AppendsCpuAffinityColumnCleanly()
        {
            // Arrange: Establish schema explicitly at target Version 7 configuration checkpoint
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 7);

                // Build a pristine pre-v8 database using modern collation logic
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT COLLATE UNICODE_NOCASE NOT NULL" };
                var seedData = new Dictionary<string, string> { { "Name", "'CpuAffinityMonitoredApp'" } };

                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Act: Run full initialization loop to trigger the V7 -> V8 ApplyVersion8 schema migration pipeline
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, version);

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();

                // Confirm the structural migration successfully appended the CpuAffinity property
                Assert.Contains("CpuAffinity", columns);

                // Verify that default values for the fresh migration column resolve safely to NULL for historical records
                var migratedRow = conn.QuerySingle($"SELECT CpuAffinity FROM {SqlConstants.ServicesTableName} WHERE Id = 1;");
                Assert.Null(migratedRow.CpuAffinity);
            }
        }

        #endregion

        #region V9 UserAccount Normalization Migration Branches

        [Fact]
        public void ApplyVersion9_UpgradesFromVersion8_TrimsPaddedUserAccountsAndLeavesCleanValuesIntact()
        {
            // Arrange: Establish schema explicitly at Version 8 configuration checkpoint
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 8);

                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT COLLATE UNICODE_NOCASE NOT NULL", "UserAccount TEXT" };
                var seedData = new Dictionary<string, string> { { "Name", "'AppWithPaddedAccount'" }, { "UserAccount", "'  domain\\svc_account  '" } };

                var context = CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "UserAccount");

                // Seed row 2 with clean UserAccount value
                InsertLegacyRow(conn, context, new Dictionary<string, string> { { "Name", "'AppWithCleanAccount'" }, { "UserAccount", "'domain\\clean_svc'" } });

                // Seed row 3 with NULL UserAccount value
                InsertLegacyRow(conn, context, new Dictionary<string, string> { { "Name", "'AppWithNullAccount'" }, { "UserAccount", "NULL" } });

                // Seed row 4 with tab-padded UserAccount value
                InsertLegacyRow(conn, context, new Dictionary<string, string> { { "Name", "'AppWithTabPaddedAccount'" }, { "UserAccount", "'\tdomain\\tab_svc\t'" } });

                // Act: Run initialization to trigger V8 -> V9 migration
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, version);

                var rows = conn.Query($"SELECT Id, Name, UserAccount FROM {SqlConstants.ServicesTableName} ORDER BY Id;").ToList();
                Assert.Equal(4, rows.Count);

                // Row 1: Space-padded UserAccount should be normalized/trimmed
                Assert.Equal("domain\\svc_account", (string)rows[0].UserAccount);

                // Row 2: Clean UserAccount remains unchanged
                Assert.Equal("domain\\clean_svc", (string)rows[1].UserAccount);

                // Row 3: NULL UserAccount remains NULL
                Assert.Null(rows[2].UserAccount);

                // Row 4: Tab-padded UserAccount should be normalized/trimmed
                Assert.Equal("domain\\tab_svc", (string)rows[3].UserAccount);
            }
        }

        #endregion

        #region V11 AllowOverriddenRuntimeVars Migration Branches

        [Fact]
        public void ApplyVersion11_UpgradesFromVersion10_AppendsAllowOverriddenRuntimeVarsColumnCleanly()
        {
            // Arrange: Establish schema explicitly at target Version 10 configuration checkpoint
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 10);

                // Build a pristine pre-v11 database using modern collation logic
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT COLLATE UNICODE_NOCASE NOT NULL" };
                var seedData = new Dictionary<string, string> { { "Name", "'OverriddenRuntimeVarsApp'" } };

                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name");

                // Act: Run full initialization loop to trigger the V10 -> V11 ApplyVersion11 schema migration pipeline
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var version = conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;");
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, version);

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();

                // Confirm the structural migration successfully appended the AllowOverriddenRuntimeVars property
                Assert.Contains("AllowOverriddenRuntimeVars", columns);

                // Verify that default values for the fresh migration column resolve safely to 0 / NULL for historical records
                var migratedRow = conn.QuerySingle($"SELECT AllowOverriddenRuntimeVars FROM {SqlConstants.ServicesTableName} WHERE Id = 1;");
                Assert.True(migratedRow.AllowOverriddenRuntimeVars == null || migratedRow.AllowOverriddenRuntimeVars == 0L);
            }
        }

        #endregion

        #region V13 PreserveServiceState Migration Branches

        [Fact]
        public void ApplyVersion13_UpgradesFromVersion12_AddsBothColumnsWithTheirDefaultsForExistingServices()
        {
            // Arrange: a version 12 database, i.e. without the two #8384 columns, holding one service
            using (var conn = CreateConnection())
            {
                SeedSchemaInfo(conn, 12);
                var baseColumns = new List<string> { "Id INTEGER PRIMARY KEY AUTOINCREMENT", "Name TEXT COLLATE UNICODE_NOCASE NOT NULL", "StartupType INTEGER" };
                var seedData = new Dictionary<string, string> { { "Name", "'PreservedApp'" }, { "StartupType", "3" } };
                CreateLegacyServicesTable(conn, baseColumns, seedData, "Name", "StartupType");

                // Act
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));

                // Assert: the version 13 migration added them, not the reconciliation safety net
                Assert.Equal(SQLiteDbInitializer.LatestSchemaVersion, conn.QuerySingle<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;"));
                Assert.Contains("Migrating database to Version 13: Adding 'PreserveServiceState' column.", log);
                Assert.Contains("Migrating database to Version 13: Adding 'PreservedStartupType' column.", log);

                var columns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").ToDictionary(r => (string)r.name, r => r);
                Assert.Equal("INTEGER", (string)columns["PreserveServiceState"].type);
                Assert.Equal(1L, (long)columns["PreserveServiceState"].notnull);
                Assert.Equal("INTEGER", (string)columns["PreservedStartupType"].type);
                Assert.Equal(0L, (long)columns["PreservedStartupType"].notnull);

                // An existing service keeps today's behaviour: the option off, no preserved type, its startup type untouched
                var row = conn.QuerySingle($"SELECT PreserveServiceState, PreservedStartupType, StartupType FROM {SqlConstants.ServicesTableName} WHERE Name = 'PreservedApp';");
                Assert.Equal(0L, (long)row.PreserveServiceState);
                Assert.Null(row.PreservedStartupType);
                Assert.Equal(3L, (long)row.StartupType);
            }
        }

        #endregion

        #region Legacy Whitespace Zombie Detection

        [Fact]
        public void Initialize_WhitespacePaddedZombieAndTwin_ExecutesDetectorWithoutDeletingData()
        {
            // Arrange: Initialize schema to latest version and seed both clean and padded rows directly
            using (var conn = CreateConnection())
            {
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Insert clean row 'zombietest' and whitespace-padded row ' zombietest ' with required NOT NULL columns
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('zombietest', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES (' zombietest ', 'C:\\path\\exe');");

                // Act: Re-run Initialize on an existing database containing padded zombie collisions
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert: Verify detector scan leaves both records intact and unharmed in the database
                var names = conn.Query<string>($"SELECT Name FROM {SqlConstants.ServicesTableName} WHERE Name LIKE '%zombietest%';").ToList();

                Assert.Equal(2, names.Count);
                Assert.Contains("zombietest", names);
                Assert.Contains(" zombietest ", names);
            }
        }

        [Fact]
        public void Initialize_WhitespacePaddedZombieAndTwin_LogsCriticalAnomalyNamingBothRows()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: the detector is read-only and its only observable output is a Logger.Warn line,
                // so the sibling test above (which asserts the rows survive) stays green with the whole
                // detector deleted. The static logger is redirected to a private directory to read that line back.
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Seed the clean row and its whitespace-padded twin; the unique index tolerates both
                // because ' zombielog ' and 'zombielog' differ outside of casing.
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('zombielog', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES (' zombielog ', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('\tzombietablog\t', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('zombietablog', 'C:\\path\\exe');");

                // Act: re-run Initialize so the detector scans a database that already holds a collision
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));

                // Assert: the detector ran and reported the collision, naming the padded row and its clean twin
                Assert.Contains("CRITICAL DATA LIFECYCLE ANOMALY", log);
                Assert.Contains("service record ' zombielog '", log);
                Assert.Contains("clean twin 'zombielog'", log);
                Assert.Contains("service record '\tzombietablog\t'", log);
                Assert.Contains("clean twin 'zombietablog'", log);
            }
        }

        [Fact]
        public void Initialize_PaddedZombieWithCaseVariantTwin_ReportsThePaddedRowAndNoCleanRow()
        {
            using (var conn = CreateConnection())
            {
                // Arrange: a padded row whose clean twin also differs in case, and a clean row with no twin.
                // The unique index tolerates the pair because the padding makes the two names differ outside of casing.
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('zombiecase', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES (' ZombieCase ', 'C:\\path\\exe');");
                conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} (Name, ExecutablePath) VALUES ('cleanonly', 'C:\\path\\exe');");

                // Act: re-run Initialize so the detector scans a database that already holds the collision
                var log = LogCapture.Run(() => SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null));

                // Assert: the twin is found across the case difference, and a clean row is never reported as a padded record
                Assert.Contains("service record ' ZombieCase '", log);
                Assert.Contains("clean twin 'zombiecase'", log);
                Assert.DoesNotContain("service record 'zombiecase'", log);
                Assert.DoesNotContain("service record 'cleanonly'", log);
            }
        }

        #endregion

        #region Reconciliation Self-Healing (Missing, Orphans, Mismatches)

        [Fact]
        public void ReconcileSchema_WithMissingOrphanAndMismatchedColumns_Heals()
        {
            // Arrange
            using (var conn = CreateConnection())
            {
                // Step 1: Perform a full baseline initialization to get the perfect expected schema.
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);
                var expectedColumns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();

                // Step 2: Sabotage the schema
                conn.Execute($"DROP TABLE {SqlConstants.ServicesTableName};");

                // Explicitly target 'Name' as the omitted column to exercise the missing-column reconciliation branch.
                const string missingColumn = "Name";
                Assert.Contains(missingColumn, expectedColumns);

                // A second omitted column that is INTEGER, so the type reaching the ADD COLUMN arm is pinned for
                // a non-TEXT affinity as well.
                const string missingIntegerColumn = "PreviousStopTimeout";
                Assert.Contains(missingIntegerColumn, expectedColumns);

                // Rebuild the table intentionally omitting 'Name' and 'PreviousStopTimeout', changing 'EnableSizeRotation' to TEXT (type mismatch),
                // and adding an 'OrphanColumn' (orphan branch).
                var corruptedTableDef = new List<string> { "Id INTEGER PRIMARY KEY", "OrphanColumn TEXT" };
                foreach (var col in expectedColumns)
                {
                    if (col == missingColumn || col == missingIntegerColumn) continue; // Force missing branch
                    if (col == "EnableSizeRotation")
                    {
                        corruptedTableDef.Add($"{col} TEXT"); // Force mismatch branch
                    }
                    else if (col != "Id")
                    {
                        // Preserve each column's declared type so 'EnableSizeRotation' stays the ONLY mismatch
                        // in this fixture. Declaring every remaining column INTEGER also turned the 33 columns
                        // the DTO declares TEXT into mismatches, none of them intended or asserted.
                        string sqlType = (string)TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetSqlType", col);
                        corruptedTableDef.Add($"{col} {sqlType}");
                    }
                }

                conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} ({string.Join(", ", corruptedTableDef)});");

                // Updated stashed schema version context to the absolute maximum single source of truth value.
                // This reliably redirects execution straight into ReconcileSchema to self-heal the sabotaged test structure completely.
                conn.Execute($"UPDATE SchemaInfo SET Version = {SQLiteDbInitializer.LatestSchemaVersion} WHERE Id = 1;");

                // Act - Run Initialize again
                SQLiteDbInitializer.Initialize(conn, legacyRecoveryFolderPath: null);

                // Assert
                var finalColumns = conn.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});").Select(r => (string)r.name).ToList();

                // The missing column should have been successfully restored
                Assert.Contains(missingColumn, finalColumns);
                // The orphan remains (we just log it, we don't drop it automatically)
                Assert.Contains("OrphanColumn", finalColumns);

                // The restored columns must come back with the declared definition, not just the name:
                // 'Name' is TEXT NOT NULL (EnsureAlterableDefinition adds the DEFAULT '') and
                // 'PreviousStopTimeout' is INTEGER. ('isNotNull' is the alias because 'notNull' parses as SQLite's NOTNULL operator.)
                Assert.Contains(missingIntegerColumn, finalColumns);
                var restoredName = conn.QuerySingle($"SELECT type, \"notnull\" AS isNotNull, dflt_value AS dflt FROM pragma_table_info('{SqlConstants.ServicesTableName}') WHERE name = @Name;", new { Name = missingColumn });
                Assert.Equal("TEXT", (string)restoredName.type);
                Assert.Equal(1L, (long)restoredName.isNotNull);
                Assert.Equal("''", (string)restoredName.dflt);

                var restoredIntegerType = conn.QuerySingle<string>($"SELECT type FROM pragma_table_info('{SqlConstants.ServicesTableName}') WHERE name = @Name;", new { Name = missingIntegerColumn });
                Assert.Equal("INTEGER", restoredIntegerType);

                // Note: Mismatches are logged, not automatically altered, because SQLite doesn't support ALTER COLUMN type.
                var typeMismatchType = conn.QuerySingle<string>($"SELECT type FROM pragma_table_info('{SqlConstants.ServicesTableName}') WHERE name = 'EnableSizeRotation';");
                Assert.Equal("TEXT", typeMismatchType); // Should still be TEXT as we sabotaged it

                // 'EnableSizeRotation' is the only sabotaged type: every other column was rebuilt with the
                // type the DTO declares, so a TEXT column must still read back as TEXT. This pins the
                // fixture to the single documented mismatch instead of the ~33 accidental ones it used to carry.
                var untouchedTextType = conn.QuerySingle<string>($"SELECT type FROM pragma_table_info('{SqlConstants.ServicesTableName}') WHERE name = 'ExecutablePath';");
                Assert.Equal("TEXT", untouchedTextType);
            }
        }

        #endregion

        #region Reflection Error Trapping & Scaffold Helpers

        [Fact]
        public void GetSqlType_MissingColumn_ThrowsInvalidOperationException()
        {
            // Arrange & Act & Assert
            // TestReflection natively handles unwrapping TargetInvocationException contexts cleanly on static hooks
            var ex = Assert.Throws<InvalidOperationException>(() =>
                TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetSqlType", "NonExistentMagicalColumn_12345"));

            // Assert
            Assert.Contains("lacks an [SqlColumn] attribute", ex.Message);
        }

        /// <summary>
        /// Encapsulates the columns and type-aware padding map generated when constructing a legacy table.
        /// </summary>
        private sealed class LegacyTableContext
        {
            public List<string> InsertCols { get; }
            public Dictionary<string, string> Padding { get; }

            public LegacyTableContext(List<string> insertCols, Dictionary<string, string> padding)
            {
                InsertCols = insertCols;
                Padding = padding;
            }
        }

        /// <summary>
        /// Creates a legacy Services table from <paramref name="colDefs"/> and inserts one seed row,
        /// padding any expected NOT NULL column that has no DEFAULT and is not in <paramref name="skipColumns"/>.
        /// Returns a <see cref="LegacyTableContext"/> containing the column list and padding map for reuse by <see cref="InsertLegacyRow"/>.
        /// </summary>
        private static LegacyTableContext CreateLegacyServicesTable(
            DbConnection conn,
            List<string> colDefs,
            Dictionary<string, string> seedData,
            params string[] skipColumns)
        {
            var expectedCols = (IEnumerable<string>)TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetExpectedColumns");
            var insertCols = seedData.Keys.ToList();
            var insertVals = seedData.Values.ToList();
            var padding = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var col in expectedCols)
            {
                if (skipColumns.Contains(col, StringComparer.OrdinalIgnoreCase))
                    continue;

                string sqlType = (string)TestReflection.InvokeNonPublicStatic(typeof(SQLiteDbInitializer), "GetSqlType", col);
                if (sqlType.IndexOf("NOT NULL", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    sqlType.IndexOf("DEFAULT", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    colDefs.Add($"{col} {sqlType}");
                    insertCols.Add(col);
                    string defaultSeedLiteral = sqlType.IndexOf("TEXT", StringComparison.OrdinalIgnoreCase) >= 0 ? "''" : "0";
                    insertVals.Add(defaultSeedLiteral);
                    padding[col] = defaultSeedLiteral;
                }
            }

            // Generate physical table layout and inject first historical baseline row context
            conn.Execute($"CREATE TABLE {SqlConstants.ServicesTableName} ({string.Join(", ", colDefs)});");
            conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} ({string.Join(", ", insertCols)}) VALUES ({string.Join(", ", insertVals)});");

            return new LegacyTableContext(insertCols, padding);
        }

        /// <summary>
        /// Inserts an additional row into the legacy Services table using the column list and padding map from
        /// <see cref="CreateLegacyServicesTable"/>, overriding values present in <paramref name="dynamicSeed"/>.
        /// </summary>
        private static void InsertLegacyRow(DbConnection conn, LegacyTableContext context, Dictionary<string, string> dynamicSeed)
        {
            var valuesRow = context.InsertCols
                .Select(col => dynamicSeed.TryGetValue(col, out var val) ? val : context.Padding.TryGetValue(col, out var padVal) ? padVal : "0")
                .ToList();

            conn.Execute($"INSERT INTO {SqlConstants.ServicesTableName} ({string.Join(", ", context.InsertCols)}) VALUES ({string.Join(", ", valuesRow)});");
        }

        #endregion
    }
}
