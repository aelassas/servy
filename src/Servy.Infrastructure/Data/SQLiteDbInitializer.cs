using Dapper;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Security;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Servy.Infrastructure.Data
{
    /// <summary>
    /// Provides helper methods to initialize the SQLite database schema for Servy.
    /// Tracks database versions and applies sequential migrations dynamically based on central constants.
    /// </summary>
    public static class SQLiteDbInitializer
    {
        /// <summary>
        /// Single Source of Truth for the absolute latest schema migration version sequence.
        /// </summary>
        public const int LatestSchemaVersion = 13;

        private static readonly char[] SplitWhitespaceChars = { ' ', '\t' };

        // Static Cache for O(1) lookups and zero reflection overhead during database migrations.
        // It guarantees the DTO is the Single Source of Truth for schema data types.
        private static readonly Dictionary<string, string> SqlTypeMap = BuildSqlTypeMap();

        /// <summary>
        /// Reflects over ServiceDto once at startup to cache the [SqlColumn] mappings.
        /// </summary>
        private static Dictionary<string, string> BuildSqlTypeMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var prop in typeof(ServiceDto).GetProperties())
            {
                var attr = prop.GetCustomAttribute<SqlColumnAttribute>();
                if (attr != null)
                {
                    // Canonicalize to Upper Case to ensure consistent DDL generation
                    map[prop.Name] = attr.SqlType.ToUpperInvariant();
                }
            }

            return map;
        }

        /// <summary>
        /// Analyzes the current database state, applies necessary migrations,
        /// and ensures all schema requirements match the current application version.
        /// </summary>
        /// <remarks>
        /// When this start migrates the database to version 10, it also imports the restart attempts counter files of
        /// <see cref="AppConfig.RecoveryFolderPath"/> and then deletes that folder, unless a counter file of an
        /// installed service was skipped by the security checks or could not be read. The folder is deleted even when
        /// it still holds a counter file that belongs to no installed service, which is not imported. So on a machine
        /// with a legacy <c>recovery\</c> folder this call can change the file system as well as the database.
        /// Before it migrates an existing file-backed database, it also writes a single-file backup of it next to the
        /// database (#8440).
        /// </remarks>
        /// <param name="connection">An open database connection to execute commands on.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the version 12 migration finds a heartbeat URL stored in clear text: it can only be encrypted with
        /// the keys, so production callers use <see cref="Initialize(DbConnection, ISecureData)"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the database is at a schema version above <see cref="LatestSchemaVersion"/>: it was written by a
        /// newer Servy, and it is left as it was found.
        /// </exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is <see langword="null"/>.</exception>
        public static void Initialize(DbConnection connection)
            => Initialize(connection, AppConfig.RecoveryFolderPath);

        /// <summary>
        /// Analyzes the current database state, applies necessary migrations, and ensures all schema requirements match
        /// the current application version, encrypting the values a migration moves under encryption at rest with
        /// <paramref name="secureData"/>.
        /// </summary>
        /// <remarks>
        /// The version 12 migration encrypts every heartbeat URL stored in clear text (#7579). <paramref name="secureData"/>
        /// is used only when there is such a value, so a lazily created instance reads the keys only when needed.
        /// Like <see cref="Initialize(DbConnection)"/>, the start that migrates the database to version 10 also imports the
        /// restart attempts counter files of <see cref="AppConfig.RecoveryFolderPath"/> and deletes that folder, unless
        /// a counter file of an installed service was skipped by the security checks or could not be read, so this call
        /// can change the file system as well as the database. Before it migrates an existing file-backed database, it
        /// also writes a single-file backup of it next to the database (#8440).
        /// </remarks>
        /// <param name="connection">An open database connection to execute commands on.</param>
        /// <param name="secureData">
        /// Encrypts the values a migration moves under encryption at rest; <see langword="null"/> makes the version 12
        /// migration throw, rolling every migration of this start back, when there is a heartbeat URL to encrypt.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the version 12 migration finds a heartbeat URL stored in clear text and <paramref name="secureData"/>
        /// is <see langword="null"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the database is at a schema version above <see cref="LatestSchemaVersion"/>: it was written by a
        /// newer Servy, and it is left as it was found.
        /// </exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is <see langword="null"/>.</exception>
        public static void Initialize(DbConnection connection, ISecureData secureData)
            => Initialize(connection, AppConfig.RecoveryFolderPath, secureData);

        /// <summary>
        /// Analyzes the current database state, applies necessary migrations, imports the restart attempts counters of the
        /// legacy recovery folder, and ensures all schema requirements match the current application version.
        /// </summary>
        /// <param name="connection">An open database connection to execute commands on.</param>
        /// <param name="legacyRecoveryFolderPath">
        /// The legacy folder whose per-service counter files are imported into <c>RestartAttempts</c>, and which is
        /// deleted afterwards unless a counter file of an installed service was skipped by the security checks or could
        /// not be read. It is deleted even when it still holds a counter file that belongs to no installed service,
        /// which is not imported. <see langword="null"/> imports nothing. It is read only by the start that migrates
        /// the database to version 10; later starts never scan it.
        /// </param>
        /// <param name="secureData">
        /// Encrypts the heartbeat URLs the version 12 migration finds in clear text; <see langword="null"/> makes that
        /// migration throw, rolling every migration of this start back, when there is one to encrypt.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the database is at a schema version above <see cref="LatestSchemaVersion"/>: it was written by a
        /// newer Servy, and it is left as it was found.
        /// </exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// Before it migrates an existing file-backed database, it writes a single-file backup of it next to the database,
        /// named after the current UTC time; see
        /// <see cref="Initialize(DbConnection, string, ISecureData, DateTime, Action{string})"/>.
        /// </remarks>
        internal static void Initialize(DbConnection connection, string legacyRecoveryFolderPath, ISecureData secureData = null)
            => Initialize(connection, legacyRecoveryFolderPath, secureData, DateTime.UtcNow, backupWritten: null);

        /// <summary>
        /// Analyzes the current database state, backs up an existing file-backed database that needs a migration, applies
        /// the necessary migrations, imports the restart attempts counters of the legacy recovery folder, and ensures all
        /// schema requirements match the current application version.
        /// </summary>
        /// <remarks>
        /// This overload is the test seam for the pre-migration backup (#8440): it takes the time the backup file is named
        /// after, so a test can predict that name, and a callback that runs once the backup is written. The other overloads
        /// forward to it unchanged with <see cref="DateTime.UtcNow"/> and no callback. The backup is written by
        /// <see cref="BackUpBeforeMigration"/> inside the migration transaction, after the write lock is taken and the
        /// schema version is read under it, so a concurrent start waits for this one to commit and then finds nothing to
        /// back up or migrate (#8442). A failure to write it rolls the transaction back, so the initialization stops with
        /// the database left as it was found.
        /// </remarks>
        /// <param name="connection">An open database connection to execute commands on.</param>
        /// <param name="legacyRecoveryFolderPath">
        /// The legacy folder whose per-service counter files are imported into <c>RestartAttempts</c> by the start that
        /// migrates the database to version 10; <see langword="null"/> imports nothing.
        /// </param>
        /// <param name="secureData">
        /// Encrypts the heartbeat URLs the version 12 migration finds in clear text; <see langword="null"/> makes that
        /// migration throw, rolling every migration of this start back, when there is one to encrypt.
        /// </param>
        /// <param name="backupTimestampUtc">The UTC time the pre-migration backup file is named after.</param>
        /// <param name="backupWritten">
        /// Called with the backup file's path once the backup is written and its connections are closed, while this start
        /// still holds the write lock; an exception it throws is handled as a failure to write the backup.
        /// <see langword="null"/> calls nothing.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the database is at a schema version above <see cref="LatestSchemaVersion"/>: it was written by a
        /// newer Servy, and it is left as it was found.
        /// </exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is <see langword="null"/>.</exception>
        internal static void Initialize(DbConnection connection, string legacyRecoveryFolderPath, ISecureData secureData, DateTime backupTimestampUtc, Action<string> backupWritten = null)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));

            bool importLegacyRecoveryFolder = false;
            bool deleteLegacyRecoveryFolder = false;

            // Register the collation sequence BEFORE any DDL or PRAGMA is sent to the SQLite engine.
            // This prevents immediate engine parsing errors if the index already exists on disk from a prior application run.
            SQLiteFunction.RegisterFunction(typeof(UnicodeNoCaseCollation));

            // --- INTENTIONAL ROBUSTNESS SAFETY CHECK ---
            // Scan and report legacy whitespace-padded rows on every initialization pass instead of dropping them.
            // Because unique indexes like 'idx_services_name_unique' permit 'foo' and ' foo ' to coexist under COLLATE UNICODE_NOCASE,
            // lookups that automatically trim keys first will hit the clean row. A non-empty result does not satisfy the fallback evaluation predicate
            // of the read path, which causes the verbatim secondary check to never fire, leaving the padded legacy variant masked and unreachable.
            try
            {
                string trimChars = " \t";
                var legacyCollisions = connection.Query($@"
                    SELECT a.Id AS ZombieId, a.Name AS ZombieName, b.Id AS TwinId, b.Name AS TwinName
                    FROM {SqlConstants.ServicesTableName} a
                    JOIN {SqlConstants.ServicesTableName} b ON TRIM(a.Name, '{trimChars}') = b.Name COLLATE UNICODE_NOCASE
                    WHERE a.Name <> TRIM(a.Name, '{trimChars}');").ToList();

                foreach (var collision in legacyCollisions)
                {
                    Logger.Warn($"CRITICAL DATA LIFECYCLE ANOMALY: Legacy whitespace-padded service record '{collision.ZombieName}' (ID {collision.ZombieId}) " +
                                $"coexists with clean twin '{collision.TwinName}' (ID {collision.TwinId}). The padded row is preserved but masked, and remains unreachable by name-based actions.");
                }
            }
            catch (Exception ex)
            {
                // Explicitly check the master schema to distinguish between a benign first-boot
                // initialization and a genuine runtime query failure.
                if (!TableExists(connection, SqlConstants.ServicesTableName, transaction: null))
                {
                    Logger.Debug($"Defensive validation padding check skipped because the base {SqlConstants.ServicesTableName} table layout has not been instantiated yet.", ex);
                }
                else
                {
                    // Escalated to Warn because the table exists, meaning an infrastructure anomaly
                    // (e.g., missing UNICODE_NOCASE collation, DB lock, corrupt file) silently disabled the detector.
                    Logger.Warn($"Legacy whitespace-padding anomaly scan failed to execute against the active {SqlConstants.ServicesTableName} table; zombie rows may go undetected this boot.", ex);
                }
            }

            // Disable foreign keys temporarily for the duration of the migration process.
            // SQLite requires this to be set OUTSIDE of an active transaction for table-rebuilds (v4) to work.
            connection.Execute("PRAGMA foreign_keys=OFF;");

            try
            {
                using (var transaction = connection.BeginTransaction(System.Data.IsolationLevel.Serializable))
                {
                    try
                    {
                        // 1. Ensure the version tracking table exists.
                        // The CHECK constraint guarantees only a single row (Id = 1) can ever exist.
                        // It is created inside the transaction, so a legacy unversioned database whose backup fails is
                        // rolled back to having no SchemaInfo table, as it was found (#8442).
                        connection.Execute(@"
                            CREATE TABLE IF NOT EXISTS SchemaInfo (
                                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                                Version INTEGER NOT NULL
                            );", transaction: transaction);

                        // 2. Force an immediate write lock (RESERVED state) to prevent multi-process races.
                        // This behaves exactly like `BEGIN IMMEDIATE` but strictly honors the ADO.NET transaction scope.
                        connection.Execute("INSERT OR IGNORE INTO SchemaInfo (Id, Version) VALUES (1, 0);", transaction: transaction);
                        connection.Execute("UPDATE SchemaInfo SET Version = Version WHERE Id = 1;", transaction: transaction);

                        // 3. Get the current database version
                        int currentVersion = GetSchemaVersion(connection, transaction);

                        // 3-bis. Back up an existing file-backed database before any migration writes to it (#8440): the
                        // committed migrations below cannot be undone, and a newer schema is refused by older Servy
                        // releases. It runs under the write lock and decides from the version read under it, so a
                        // concurrent start waits here until this one commits, then finds the latest version and skips
                        // both the backup and the migration (#8442). A failure throws, and the catch below rolls back.
                        BackUpBeforeMigration(connection, transaction, currentVersion, backupTimestampUtc, backupWritten);

                        // 4. Backward Compatibility: Handle unversioned legacy databases
                        if (currentVersion == 0 && TableExists(connection, SqlConstants.ServicesTableName, transaction))
                        {
                            UpgradeLegacyDatabaseToVersion1(connection, transaction);
                            UpdateSchemaVersion(connection, 1, transaction);
                            currentVersion = 1;
                        }

                        // 5. Sequential Migration Runner
                        if (currentVersion < 1)
                        {
                            ApplyVersion1(connection, transaction);
                            UpdateSchemaVersion(connection, 1, transaction);
                            currentVersion = 1; // Kept for future migration logic chaining
                        }

                        // Version 2 Migration to rename the ambiguous EnableRotation column
                        if (currentVersion < 2)
                        {
                            ApplyVersion2(connection, transaction);
                            UpdateSchemaVersion(connection, 2, transaction);
                            currentVersion = 2;
                        }

                        // Version 3 Migration to add EnableConsoleUI for interactive console apps support
                        if (currentVersion < 3)
                        {
                            ApplyVersion3(connection, transaction);
                            UpdateSchemaVersion(connection, 3, transaction);
                            currentVersion = 3;
                        }

                        // Version 4 Migration to drop strict NOT NULL constraints, aligning the schema with ServiceDto
                        if (currentVersion < 4)
                        {
                            ApplyVersion4(connection, transaction);
                            UpdateSchemaVersion(connection, 4, transaction);
                            currentVersion = 4;
                        }

                        // Version 5 Migration to add RecoveryOnCleanExit column to support triggering recovery on successful exits
                        if (currentVersion < 5)
                        {
                            ApplyVersion5(connection, transaction);
                            UpdateSchemaVersion(connection, 5, transaction);
                            currentVersion = 5;
                        }

                        // Version 6 Migration to upgrade the unique index to a Unicode-aware case-insensitive collation (COLLATE UNICODE_NOCASE)
                        if (currentVersion < 6)
                        {
                            ApplyVersion6(connection, transaction);
                            UpdateSchemaVersion(connection, 6, transaction);
                            currentVersion = 6;
                        }

                        // Version 7 Migration to add HeartbeatUrl, HeartbeatUrlTimeoutSeconds and EnableHeartbeatUrlFlags to support External Heartbeat Ping URL
                        if (currentVersion < 7)
                        {
                            ApplyVersion7(connection, transaction);
                            UpdateSchemaVersion(connection, 7, transaction);
                            currentVersion = 7;
                        }

                        // Version 8 Migration to add CpuAffinity to support logical CPUs the process may run on (e.g., '0-3,8' or '0xFF00')
                        if (currentVersion < 8)
                        {
                            ApplyVersion8(connection, transaction);
                            UpdateSchemaVersion(connection, 8, transaction);
                            currentVersion = 8;
                        }

                        // Version 9 Migration to normalize legacy whitespace-padded UserAccount values
                        if (currentVersion < 9)
                        {
                            ApplyVersion9(connection, transaction);
                            UpdateSchemaVersion(connection, 9, transaction);
                            currentVersion = 9;
                        }

                        // Version 10 Migration to add RestartAttempts and RestartAttemptsUpdatedAtTicks, which replace the
                        // per-service counter files of the recovery folder
                        if (currentVersion < 10)
                        {
                            ApplyVersion10(connection, transaction);
                            UpdateSchemaVersion(connection, 10, transaction);
                            currentVersion = 10;

                            // The counter files these columns replace are imported by this migration only (step 7)
                            importLegacyRecoveryFolder = true;
                        }

                        // Version 11 Migration to add AllowOverriddenRuntimeVars
                        if (currentVersion < 11)
                        {
                            ApplyVersion11(connection, transaction);
                            UpdateSchemaVersion(connection, 11, transaction);
                            currentVersion = 11;
                        }

                        // Version 12 Migration to encrypt the heartbeat URLs stored in clear text, now that HeartbeatUrl
                        // is one of ServiceRepository's sensitive fields (#7579)
                        if (currentVersion < 12)
                        {
                            ApplyVersion12(connection, transaction, secureData);
                            UpdateSchemaVersion(connection, 12, transaction);
                            currentVersion = 12;
                        }

                        // Version 13 Migration to add PreserveServiceState and PreservedStartupType (#8384)
                        if (currentVersion < 13)
                        {
                            ApplyVersion13(connection, transaction);
                            UpdateSchemaVersion(connection, 13, transaction);
                            currentVersion = 13;
                        }

                        // --- FUTURE MIGRATIONS GO HERE ---
                        // if (currentVersion < 14) { ... }

                        // Double check that the final tracked migration index completely aligns with the central declaration
                        if (currentVersion > LatestSchemaVersion)
                        {
                            // Refuse to touch a database written by a newer Servy: the reconciliation
                            // pass below would ADD COLUMN for anything the newer version renamed.
                            // The message reaches the start-up error dialog, so it is localized; the log keeps the English text.
                            var tooNew = new InvalidOperationException(string.Format(Strings.Msg_DatabaseSchemaTooNew, currentVersion, LatestSchemaVersion));
                            tooNew.Data[NativeMethodsHelpers.LogMessageDataKey] = string.Format(CultureInfo.InvariantCulture,
                                Strings.ResourceManager.GetString(nameof(Strings.Msg_DatabaseSchemaTooNew), CultureInfo.InvariantCulture), currentVersion, LatestSchemaVersion);
                            throw tooNew;
                        }
                        else if (currentVersion < LatestSchemaVersion)
                        {
                            Logger.Warn($"Migration chain sync warning: current database version is {currentVersion}, but LatestSchemaVersion is defined as " +
                                        $"{LatestSchemaVersion}. A migration block for one of versions {currentVersion + 1}-{LatestSchemaVersion} is missing from the runner in Initialize.");
                        }

                        // 6. Reconciliation safety net
                        // Ensures that any columns added to SqlConstants but missed in migrations are applied.
                        ReconcileSchema(connection, currentVersion, transaction);

                        // 7. Import the legacy recovery folder, once: only in the start that runs the version 10
                        // migration, which is committed with it. Later starts never scan the folder again, so a file
                        // that was skipped or could not be read is not retried: the folder then stays on disk, and
                        // its leftover grants are the permissions hardener's to remove (#7532).
                        if (importLegacyRecoveryFolder)
                            deleteLegacyRecoveryFolder = LegacyRecoveryImporter.Import(connection, transaction, legacyRecoveryFolderPath);

                        transaction.Commit();
                    }
                    catch (Exception ex)
                    {
                        transaction.Rollback();
                        Logger.Error("CRITICAL: Database schema initialization failed. Transaction rolled back to prevent corruption.", ex);
                        throw;
                    }
                }
            }
            finally
            {
                // Always re-enable FK enforcement, even on failure, so the pooled
                // connection is returned in a known-good state.
                try { connection.Execute("PRAGMA foreign_keys=ON;"); }
                catch (Exception ex) { Logger.Error("Failed to restore foreign_keys=ON after migration.", ex); }
            }

            // Only once the counters are committed: a failed migration keeps the folder for the next start.
            if (deleteLegacyRecoveryFolder)
                LegacyRecoveryImporter.DeleteFolder(legacyRecoveryFolderPath);
        }

        /// <summary>
        /// Final reconciliation step that ensures missing columns from the
        /// Single Source of Truth (SqlConstants) are added to the schema.
        /// Detects and logs type drift and orphan columns for manual review.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="currentVersion">The schema version detected after migrations.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        private static void ReconcileSchema(DbConnection connection, int currentVersion, DbTransaction transaction)
        {
            // Fetch full column definitions (name and type) from PRAGMA
            var tableInfo = connection.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});", transaction: transaction).ToList();

            // Reuse the PRAGMA rows fetched above instead of calling GetExistingColumnNames, saving a second round-trip.
            var existingColumns = new HashSet<string>(
                tableInfo.Select(row => (string)row.name),
                StringComparer.OrdinalIgnoreCase);

            // GetExpectedColumns returns every column in SqlConstants.InsertColumns
            // (Name + StandardColumns + PreviousStopTimeout). Only the Id primary key
            // is absent, so add it explicitly to avoid flagging it as an orphan.
            var expectedColumns = new HashSet<string>(GetExpectedColumns(), StringComparer.OrdinalIgnoreCase);
            var coreKeys = new[] { "Id" };
            foreach (var key in coreKeys)
            {
                expectedColumns.Add(key);
            }

            // 1. Detect and Add Missing Columns (Auto-add only)
            var missing = expectedColumns.Where(c => !existingColumns.Contains(c)).ToList();

            if (missing.Count > 0)
            {
                Logger.Warn($"Single-Source-of-Truth drift detected at SchemaVersion={currentVersion}. Adding missing columns: {string.Join(", ", missing)}");

                foreach (var col in missing)
                {
                    // ROBUSTNESS: Ensure column definitions satisfy SQLite ALTER TABLE structural constraints
                    string baseDefinition = EnsureAlterableDefinition(GetSqlType(col));

                    // Core keys shouldn't hit this path dynamically, but we use GetSqlType for standard columns
                    connection.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} ADD COLUMN {col} {baseDefinition};", transaction: transaction);
                    Logger.Info($"Self-healed column: {col} with schema context '{baseDefinition}'");
                }
            }

            // 2. Detect Orphaned Columns (Present in DB, but not in SqlConstants)
            var orphans = existingColumns
                .GetOrphanColumns(expectedColumns)
                .ToList();

            if (orphans.Count > 0)
            {
                Logger.Warn($"Schema drift: Orphan columns detected (present in DB, but not in SqlConstants). These consume disk space and may indicate a missed migration for a renamed column: {string.Join(", ", orphans)}");
            }

            // 3. Detect Type Mismatches
            foreach (var row in tableInfo)
            {
                string colName = (string)row.name;
                string dbBaseType = (string)row.type;

                // SQLite returns 1 for NOT NULL and 0 for nullable
                bool dbNotNull = Convert.ToInt64(row.notnull) == 1;

                // Check types for every InsertColumns-managed column (Id is excluded above)
                if (expectedColumns.Contains(colName) && !coreKeys.Contains(colName, StringComparer.OrdinalIgnoreCase))
                {
                    string expectedFullType = GetSqlType(colName); // e.g., "TEXT NOT NULL" or "INTEGER DEFAULT 0"

                    // Parse the expected base type and nullability
                    bool expectedNotNull = expectedFullType.IndexOf("NOT NULL", StringComparison.OrdinalIgnoreCase) >= 0;

                    // ROBUSTNESS: Isolate the core data type affinity token from complex metadata extensions (DEFAULT, CHECK, COLLATE, etc.)
                    // PRAGMA table_info().type only returns the bare data type descriptor (e.g. "TEXT", "INTEGER").
                    // Extracting the first whitespace-delimited word prevents false-positive warnings.
                    string expectedAffinity = expectedFullType.Split(SplitWhitespaceChars, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

                    if (!string.Equals(dbBaseType, expectedAffinity, StringComparison.OrdinalIgnoreCase) || dbNotNull != expectedNotNull)
                    {
                        // Reconstruct the actual DB state for a clear log message
                        string actualDbDesc = $"{dbBaseType}{(dbNotNull ? " NOT NULL" : "")}";
                        Logger.Warn($"Schema drift: Type mismatch for column '{colName}'. DB is '{actualDbDesc}', but SqlConstants expects '{expectedFullType}'.");
                    }
                }
            }
        }

        /// <summary>
        /// Writes a single-file backup of an existing file-backed database that this start is about to migrate, using
        /// SQLite's online backup API, next to the database as <c>&lt;database file name&gt;.v&lt;version&gt;_&lt;yyyyMMddHHmmss&gt;.bak</c>.
        /// </summary>
        /// <remarks>
        /// Nothing is written for a connection that is not a <see cref="SQLiteConnection"/>, for an in-memory or temporary
        /// database (no file name), for a new database (version 0 without a services table), or for a database that needs
        /// no migration (version <see cref="LatestSchemaVersion"/> or above). It is called inside the migration
        /// transaction, after the write lock is taken, with the version read under that lock (#8442). SQLite's online
        /// backup never progresses from the connection that holds the write transaction, so the database is read through
        /// a second, short-lived connection to the same file, opened with the same connection string. That connection sees
        /// the database as committed, which is exactly as this start found it, including the pages still in its
        /// <c>-wal</c> file, and it is closed before this method returns, so its read lock is released before the
        /// transaction commits. The backup is switched to the <c>DELETE</c> journal mode before it is closed, so it is one
        /// self-contained file with no <c>-wal</c> or <c>-shm</c> file. It is written in the database's own folder, so it
        /// inherits that folder's permissions.
        /// </remarks>
        /// <param name="connection">The open database connection, holding the migration transaction's write lock.</param>
        /// <param name="transaction">The migration transaction.</param>
        /// <param name="currentVersion">The schema version read under the write lock.</param>
        /// <param name="timestampUtc">The UTC time the backup file is named after.</param>
        /// <param name="backupWritten">
        /// Called with the backup file's path once it is written and both backup connections are closed;
        /// <see langword="null"/> calls nothing.
        /// </param>
        /// <exception cref="Exception">
        /// Any failure to write the backup, including one thrown by <paramref name="backupWritten"/>, is logged and
        /// rethrown unchanged, after the backup file is deleted if this call created it, so the caller rolls the
        /// transaction back before any migration is applied.
        /// </exception>
        private static void BackUpBeforeMigration(DbConnection connection, DbTransaction transaction, int currentVersion, DateTime timestampUtc, Action<string> backupWritten)
        {
            if (!(connection is SQLiteConnection sqliteConnection))
                return;

            // An in-memory or temporary database has no file name.
            string databasePath = sqliteConnection.FileName;
            if (string.IsNullOrEmpty(databasePath))
                return;

            bool needsMigration = currentVersion == 0
                ? TableExists(connection, SqlConstants.ServicesTableName, transaction)
                : currentVersion < LatestSchemaVersion;
            if (!needsMigration)
                return;

            string backupPath = string.Format(CultureInfo.InvariantCulture, "{0}.v{1}_{2:yyyyMMddHHmmss}.bak", databasePath, currentVersion, timestampUtc);

            // A file that is already at this name was not written by this start, so a failure must not delete it (#8442).
            bool backupFileExisted = File.Exists(backupPath);

            try
            {
                // The source connection is disposed before the migration runs, so its read lock is gone before the commit.
                using (var source = new SQLiteConnection(sqliteConnection.ConnectionString))
                using (var destination = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = backupPath }.ConnectionString))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination, "main", "main", -1, null, 0);

                    // The copied header keeps the source's WAL mode; a single self-contained file needs a rollback journal.
                    destination.Execute("PRAGMA journal_mode=DELETE;");
                }

                backupWritten?.Invoke(backupPath);
            }
            catch (Exception ex)
            {
                Logger.Error($"CRITICAL: Failed to back up the database to '{backupPath}' before migrating it from schema version {currentVersion}. No migration was applied.", ex);
                try
                {
                    if (!backupFileExisted && File.Exists(backupPath))
                        File.Delete(backupPath);
                }
                catch (Exception deleteEx)
                {
                    Logger.Warn($"Failed to delete the incomplete database backup '{backupPath}'.", deleteEx);
                }
                throw;
            }

            Logger.Info($"Backed up the database to '{backupPath}' before migrating it from schema version {currentVersion} to {LatestSchemaVersion}.");
        }

        /// <summary>
        /// Retrieves the current schema version from the tracking table.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        /// <returns>The current version integer, or 0 if the table is empty.</returns>
        private static int GetSchemaVersion(DbConnection connection, DbTransaction transaction)
        {
            return connection.QueryFirstOrDefault<int>("SELECT Version FROM SchemaInfo WHERE Id = 1;", transaction: transaction);
        }

        /// <summary>
        /// Upserts the schema version into the tracking table, ensuring only one row exists.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="version">The new schema version to record.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        private static void UpdateSchemaVersion(DbConnection connection, int version, DbTransaction transaction)
        {
            var sql = @"
                INSERT INTO SchemaInfo (Id, Version) VALUES (1, @Version)
                ON CONFLICT(Id) DO UPDATE SET Version = excluded.Version;";

            connection.Execute(sql, new { Version = version }, transaction: transaction);
        }

        /// <summary>
        /// Checks if a specific table exists within the SQLite master schema.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="tableName">The exact name of the table to look for.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        /// <returns><c>true</c> if the table exists; otherwise, <c>false</c>.</returns>
        private static bool TableExists(DbConnection connection, string tableName, DbTransaction transaction)
        {
            var result = connection.QueryFirstOrDefault<int>(
                "SELECT 1 FROM sqlite_master WHERE type='table' AND name=@TableName;",
                new { TableName = tableName },
                transaction: transaction);

            return result == 1;
        }

        /// <summary>
        /// Retrieves the expected columns dynamically from the Single Source of Truth (SqlConstants).
        /// </summary>
        /// <returns>An enumerable of trimmed column names.</returns>
        private static IEnumerable<string> GetExpectedColumns()
        {
            return SqlConstants.InsertColumns
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Trim());
        }

        /// <summary>
        /// Builds the full Services table DDL for the given table name from the Single Source of Truth (SqlConstants),
        /// so the fresh-install schema and the Version 4 rebuild schema cannot drift apart.
        /// </summary>
        /// <param name="tableName">The target table name to create.</param>
        /// <returns>A CREATE TABLE IF NOT EXISTS statement covering the primary key and every expected column.</returns>
        private static string BuildCreateTableSql(string tableName)
        {
            var columnDefinitions = new List<string>
            {
                "Id INTEGER PRIMARY KEY AUTOINCREMENT" // PK is not in InsertColumns
            };

            foreach (var col in GetExpectedColumns())
            {
                columnDefinitions.Add($"{col} {GetSqlType(col)}");
            }

            // IF NOT EXISTS to prevent concurrent racer crashes.
            return $"CREATE TABLE IF NOT EXISTS {tableName} (\n    {string.Join(",\n    ", columnDefinitions)}\n);";
        }

        /// <summary>
        /// Queries the SQLite engine schema to map and return all current structural column fields for the Services table.
        /// </summary>
        private static HashSet<string> GetExistingColumnNames(DbConnection connection, DbTransaction transaction)
        {
            return new HashSet<string>(
                connection.Query($"PRAGMA table_info({SqlConstants.ServicesTableName});", transaction: transaction)
                          .Select(row => (string)row.name),
                StringComparer.OrdinalIgnoreCase);
        }

        #region Migration Logic

        /// <summary>
        /// Creates the Version 1 schema for a brand new database.
        /// Consolidates all columns into a single CREATE statement dynamically built from SqlConstants.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        private static void ApplyVersion1(DbConnection connection, DbTransaction transaction)
        {
            var createTableSql = BuildCreateTableSql(SqlConstants.ServicesTableName);
            connection.Execute(createTableSql, transaction: transaction);

            // Create the UNIQUE functional index (IF NOT EXISTS protects against concurrent creations)
            var createIndexSql = $"CREATE UNIQUE INDEX IF NOT EXISTS idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));";
            connection.Execute(createIndexSql, transaction: transaction);
        }

        /// <summary>
        /// Safely brings an older, unversioned database up to the Version 1 standard
        /// using the legacy ALTER TABLE method, extracting required columns from SqlConstants.
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        private static void UpgradeLegacyDatabaseToVersion1(DbConnection connection, DbTransaction transaction)
        {
            // 1. Fix the legacy non-unique index issue
            var indices = connection.Query($"PRAGMA index_list('{SqlConstants.ServicesTableName}');", transaction: transaction);
            bool needsUpgrade = indices.Any(i =>
                Convert.ToString(i.name) == "idx_services_name_lower" && Convert.ToInt64(i.unique) == 0);

            if (needsUpgrade)
            {
                connection.Execute("DROP INDEX IF EXISTS idx_services_name_lower;", transaction: transaction);
                Logger.Info("Dropped legacy non-unique index 'idx_services_name_lower'.");
            }

            // --- ROBUSTNESS: Defensively resolve duplicate LOWER(Name) groups before enforcing UNIQUE constraints ---
            // This prevents migration failure crashes (SQLite Error 19: UNIQUE constraint failed) when upgrading legacy DBs.
            // Using MIN(Id) ensures deterministic selection of the oldest record, avoiding GROUP_CONCAT non-determinism.
            var duplicates = connection.Query($@"
                SELECT LOWER(Name) AS LowerName, COUNT(*) AS Count, MIN(Id) AS KeepId
                FROM {SqlConstants.ServicesTableName}
                GROUP BY LOWER(Name)
                HAVING COUNT(*) > 1;", transaction: transaction).ToList();

            if (duplicates.Count > 0)
            {
                Logger.Warn($"Database migration warning: Found {duplicates.Count} duplicate service name group(s). Resolving automatically by retaining the oldest entry.");

                foreach (var dup in duplicates)
                {
                    string lowerName = dup.LowerName;
                    long keepId = Convert.ToInt64(dup.KeepId);

                    Logger.Info($"Deduplicating name group '{lowerName}': Keeping primary ID {keepId}, removing redundant variants.");

                    // Prune the redundant records within the transaction scope using parameterized queries
                    connection.Execute(
                        $"DELETE FROM {SqlConstants.ServicesTableName} WHERE LOWER(Name) = @LowerName AND Id <> @KeepId;",
                        new { LowerName = lowerName, KeepId = keepId },
                        transaction: transaction);
                }
            }
            // --------------------------------------------------------------------------------------------------------

            connection.Execute($"CREATE UNIQUE INDEX IF NOT EXISTS idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));", transaction: transaction);

            var existingColumns = GetExistingColumnNames(connection, transaction);

            // --- Intercept ambiguous legacy column and rename before dynamic column mapping ---
            if (existingColumns.Contains("EnableRotation") && !existingColumns.Contains("EnableSizeRotation"))
            {
                Logger.Info("Migrating legacy database: Renaming 'EnableRotation' to 'EnableSizeRotation'.");
                connection.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} RENAME COLUMN EnableRotation TO EnableSizeRotation;", transaction: transaction);
                existingColumns.Remove("EnableRotation");
                existingColumns.Add("EnableSizeRotation");
            }
            // ----------------------------------------------------------------

            // 2. Apply legacy column additions dynamically
            var expectedColumns = GetExpectedColumns();
            var missingColumns = expectedColumns.Where(col => !existingColumns.Contains(col)).ToList();

            foreach (var col in missingColumns)
            {
                Logger.Info($"Migrating database: Adding column '{col}' to '{SqlConstants.ServicesTableName}' table.");

                // ROBUSTNESS: Normalize the DDL definition to ensure backward compatibility for legacy non-empty databases
                string safeType = EnsureAlterableDefinition(GetSqlType(col));
                connection.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} ADD COLUMN {col} {safeType};", transaction: transaction);
            }

            Logger.Info("Legacy database successfully migrated to Version 1.");
        }

        /// <summary>
        /// Applies the Version 2 schema migration, which primarily deals with renaming
        /// the ambiguous 'EnableRotation' column to 'EnableSizeRotation' for databases
        /// that were already cleanly tracking schema Version 1.
        /// </summary>
        private static void ApplyVersion2(DbConnection connection, DbTransaction transaction) => RenameColumnIfExists(connection, transaction, 2, "EnableRotation", "EnableSizeRotation");

        /// <summary>
        /// Applies the Version 3 schema migration, adding the 'EnableConsoleUI' column
        /// to the 'Services' table to support allocating a console for interactive apps.
        /// </summary>
        private static void ApplyVersion3(DbConnection connection, DbTransaction transaction) => AddColumnIfMissing(connection, transaction, 3, "EnableConsoleUI");

        /// <summary>
        /// Applies the Version 4 schema migration, removing strict NOT NULL constraints from 13 configuration
        /// columns to perfectly align the SQLite schema with the nullable definitions in ServiceDto.
        /// Uses the SQLite table-rebuild idiom.
        /// </summary>
        private static void ApplyVersion4(DbConnection connection, DbTransaction transaction)
        {
            Logger.Info($"Migrating database to Version 4: Rebuilding '{SqlConstants.ServicesTableName}' table to drop strict NOT NULL constraints.");

            var expectedColumns = GetExpectedColumns().ToList();

            // Clean up any stale staging table left over from a prior failed/interrupted migration attempt
            connection.Execute("DROP TABLE IF EXISTS Services_v4;", transaction: transaction);

            // Dynamically construct the v4 table schema matching the exact DTO definition
            var createTableSql = BuildCreateTableSql("Services_v4");
            connection.Execute(createTableSql, transaction: transaction);

            // --- Extract only the columns that actually exist in the old table using unified discovery helper ---
            var existingColumns = GetExistingColumnNames(connection, transaction);

            var orphansBeforeRebuild = existingColumns
                .Where(c => !expectedColumns.Contains(c, StringComparer.OrdinalIgnoreCase) && !"Id".Equals(c, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (orphansBeforeRebuild.Count > 0)
            {
                var orphanList = string.Join(", ", orphansBeforeRebuild);
                var idList = string.Join(", ", new[] { "Id" }.Concat(orphansBeforeRebuild));

                connection.Execute(
                    $"CREATE TABLE IF NOT EXISTS Services_orphans_v4 AS SELECT {idList} FROM {SqlConstants.ServicesTableName};",
                    transaction: transaction);

                Logger.Warn($"ApplyVersion4: orphan column(s) '{orphanList}' were preserved in 'Services_orphans_v4' for manual recovery. Drop that table once you have verified the data is no longer needed.");
            }

            // Snapshot dependent indexes and triggers before dropping the table.
            // (Views referencing Services survive DROP TABLE and re-bind by name after the rename,
            //  so they need no snapshot; sqlite_master tbl_name never links views to base tables.)
            var dependents = connection.Query<(string Type, string Name, string Sql)>(
                $@"SELECT type, name, sql FROM sqlite_master
                  WHERE tbl_name = '{SqlConstants.ServicesTableName}'
                    AND type IN ('index', 'trigger')
                    AND sql IS NOT NULL
                    AND name <> 'idx_services_name_lower';",
                transaction: transaction).ToList();

            var columnsToCopy = new List<string> { "Id" };
            columnsToCopy.AddRange(expectedColumns.Where(existingColumns.Contains));

            string columnList = string.Join(", ", columnsToCopy);
            // --------------------------------------------------------------------------

            string copyDataSql = $"INSERT INTO Services_v4 ({columnList}) SELECT {columnList} FROM {SqlConstants.ServicesTableName};";
            connection.Execute(copyDataSql, transaction: transaction);

            // Swap the tables
            connection.Execute($"DROP TABLE IF EXISTS {SqlConstants.ServicesTableName};", transaction: transaction);
            connection.Execute($"ALTER TABLE Services_v4 RENAME TO {SqlConstants.ServicesTableName};", transaction: transaction);

            // --------------------------------------------------------------------------
            connection.Execute($"CREATE UNIQUE INDEX IF NOT EXISTS idx_services_name_lower ON {SqlConstants.ServicesTableName}(LOWER(Name));", transaction: transaction);

            // Re-create all snapshot dependent indexes and triggers
            foreach (var dependent in dependents)
            {
                try
                {
                    connection.Execute(dependent.Sql, transaction: transaction);
                    Logger.Debug($"Successfully restored dependent {dependent.Type}: '{dependent.Name}' during table rebuild.");
                }
                catch (Exception ex)
                {
                    Logger.Error($"Failed to restore dependent {dependent.Type} '{dependent.Name}'. Statement: {dependent.Sql}", ex);
                    throw;
                }
            }

            Logger.Info("Database successfully migrated to Version 4.");
        }

        /// <summary>
        /// Applies the Version 5 schema migration, adding the 'RecoveryOnCleanExit' column
        /// to the 'Services' table to support triggering recovery actions even on successful exits (Code 0).
        /// </summary>
        private static void ApplyVersion5(DbConnection connection, DbTransaction transaction) => AddColumnIfMissing(connection, transaction, 5, "RecoveryOnCleanExit");

        /// <summary>
        /// Applies the Version 6 schema migration, dropping the legacy functional LOWER unique index
        /// and creating an explicit collation index (Name COLLATE UNICODE_NOCASE). This aligns the physical index
        /// with the query engine's case-insensitive filters to optimize lookup execution plans while safely handling global charsets.
        /// </summary>
        /// <remarks>
        /// Note: The custom registered UNICODE_NOCASE collation handles wide Unicode characters completely.
        /// </remarks>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The active atomic transaction.</param>
        private static void ApplyVersion6(DbConnection connection, DbTransaction transaction)
        {
            Logger.Info("Migrating database to Version 6: Aligning unique index standard with native case-insensitive query collation (UNICODE_NOCASE).");

            // Purge legacy functional identifiers and clean up standard unique indexes to transition cleanly to the Unicode collation format.
            connection.Execute("DROP INDEX IF EXISTS idx_services_name_lower;", transaction: transaction);
            connection.Execute("DROP INDEX IF EXISTS idx_services_name_unique;", transaction: transaction);

            // Defensively purge any conflicting full-range Unicode case duplicate records that might cause conflicts during index recreation
            var duplicates = connection.Query($@"
                SELECT Name, COUNT(*) AS Count, MIN(Id) AS KeepId
                FROM {SqlConstants.ServicesTableName}
                GROUP BY Name COLLATE UNICODE_NOCASE
                HAVING COUNT(*) > 1;", transaction: transaction).ToList();

            if (duplicates.Count > 0)
            {
                Logger.Warn($"Version 6 Remediation: Found {duplicates.Count} duplicate casing records. Resolving via oldest instance retention tracking.");

                foreach (var dup in duplicates)
                {
                    string serviceName = dup.Name;
                    long keepId = Convert.ToInt64(dup.KeepId);

                    int removed = connection.Execute(
                        $"DELETE FROM {SqlConstants.ServicesTableName} WHERE Name = @Name COLLATE UNICODE_NOCASE AND Id <> @KeepId;",
                        new { Name = serviceName, KeepId = keepId },
                        transaction: transaction);

                    // The deleted rows are whole service configurations and they are gone once the transaction
                    // commits, so this line is the only record there will ever be of what was removed. Name the
                    // service and the kept ID, exactly as the V1 legacy dedup above already does.
                    Logger.Warn($"Version 6 Remediation: kept ID {keepId} for service name '{serviceName}' and removed {removed} case-variant row(s).");
                }
            }

            // Materialize the index using custom global query collation rules under a precise, maintainable identifier.
            connection.Execute($"CREATE UNIQUE INDEX IF NOT EXISTS idx_services_name_unique ON {SqlConstants.ServicesTableName}(Name COLLATE UNICODE_NOCASE);", transaction: transaction);
            Logger.Info("Database successfully migrated to Version 6.");
        }

        /// <summary>
        /// Applies the Version 7 schema migration, adding the 'HeartbeatUrl', 'HeartbeatUrlTimeoutSeconds',
        /// and 'EnableHeartbeatUrlFlags' columns to the 'Services' table to support External Heartbeat Ping URL.
        /// </summary>
        private static void ApplyVersion7(DbConnection connection, DbTransaction transaction)
        {
            const int version = 7;
            AddColumnIfMissing(connection, transaction, version, "HeartbeatUrl");
            AddColumnIfMissing(connection, transaction, version, "HeartbeatUrlTimeoutSeconds");
            AddColumnIfMissing(connection, transaction, version, "EnableHeartbeatUrlFlags");
        }

        /// <summary>
        /// Applies the Version 8 schema migration, adding the 'CpuAffinity' column to support logical CPUs
        /// the process may run on (e.g., '0-3,8' or '0xFF00').
        /// </summary>
        private static void ApplyVersion8(DbConnection connection, DbTransaction transaction)
        {
            const int version = 8;
            AddColumnIfMissing(connection, transaction, version, "CpuAffinity");
        }

        /// <summary>
        /// Applies the Version 9 schema migration, trimming legacy whitespace-padded UserAccount values.
        /// Safely checks for the column's presence to prevent errors on partial or custom test schemas.
        /// </summary>
        private static void ApplyVersion9(DbConnection connection, DbTransaction transaction)
        {
            Logger.Info("Migrating database to Version 9: Normalizing whitespace-padded UserAccount values.");

            var existingColumns = GetExistingColumnNames(connection, transaction);
            if (!existingColumns.Contains("UserAccount"))
            {
                Logger.Info("Migration to Version 9 skipped: Column 'UserAccount' was not found in the table layout.");
                return;
            }

            string trimChars = " \t";
            int affectedRows = connection.Execute($@"
                UPDATE {SqlConstants.ServicesTableName}
                SET UserAccount = TRIM(UserAccount, '{trimChars}')
                WHERE UserAccount IS NOT NULL AND UserAccount <> TRIM(UserAccount, '{trimChars}');",
                transaction: transaction);

            if (affectedRows > 0)
            {
                Logger.Info($"Version 9 Migration: Cleaned and normalized {affectedRows} whitespace-padded UserAccount record(s).");
            }

            Logger.Info("Database successfully migrated to Version 9.");
        }

        /// <summary>
        /// Applies the Version 10 schema migration: adds the <c>RestartAttempts</c> and <c>RestartAttemptsUpdatedAtTicks</c>
        /// columns, which hold the restart attempts counter the wrapper kept in a file of the recovery folder before.
        /// </summary>
        private static void ApplyVersion10(DbConnection connection, DbTransaction transaction)
        {
            const int version = 10;
            AddColumnIfMissing(connection, transaction, version, "RestartAttempts");
            AddColumnIfMissing(connection, transaction, version, "RestartAttemptsUpdatedAtTicks");
        }

        /// <summary>
        /// Applies the Version 11 schema migration: adds the <c>AllowOverriddenRuntimeVars</c> column, which allows
        /// overridden runtime environment variables.
        /// </summary>
        private static void ApplyVersion11(DbConnection connection, DbTransaction transaction) => AddColumnIfMissing(connection, transaction, 11, "AllowOverriddenRuntimeVars");

        /// <summary>
        /// Applies the Version 12 data migration: re-saves every <c>HeartbeatUrl</c> stored in clear text in encrypted
        /// form, now that it is encrypted at rest like the other sensitive fields of <c>ServiceRepository</c> (#7579).
        /// A heartbeat URL is a capability URL: it identifies the check and may carry a token.
        /// </summary>
        /// <remarks>
        /// Blank values stay as they are, the same way the repository leaves them unencrypted, and a value that already
        /// carries the encryption marker is not encrypted twice. Only the <c>HeartbeatUrl</c> column is written.
        /// </remarks>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The migration transaction.</param>
        /// <param name="secureData">Encrypts the values; read only when there is one to encrypt.</param>
        /// <exception cref="InvalidOperationException">Thrown when a value must be encrypted and <paramref name="secureData"/> is <see langword="null"/>.</exception>
        private static void ApplyVersion12(DbConnection connection, DbTransaction transaction, ISecureData secureData)
        {
            Logger.Info("Migrating database to Version 12: Encrypting heartbeat URLs stored in clear text.");

            var existingColumns = GetExistingColumnNames(connection, transaction);
            if (!existingColumns.Contains("HeartbeatUrl"))
            {
                Logger.Info("Migration to Version 12 skipped: Column 'HeartbeatUrl' was not found in the table layout.");
                return;
            }

            var plaintextRows = connection.Query<(long Id, string HeartbeatUrl)>($@"
                SELECT Id, HeartbeatUrl
                FROM {SqlConstants.ServicesTableName}
                WHERE HeartbeatUrl IS NOT NULL;",
                transaction: transaction)
                .Where(row => !string.IsNullOrWhiteSpace(row.HeartbeatUrl) && !SecureData.HasEncryptionMarker(row.HeartbeatUrl))
                .ToList();

            if (plaintextRows.Count > 0)
            {
                if (secureData == null)
                {
                    throw new InvalidOperationException(
                        $"{plaintextRows.Count} heartbeat URL(s) are stored in clear text and must be encrypted, but no encryption service was supplied to the database initializer.");
                }

                foreach (var row in plaintextRows)
                {
                    connection.Execute($@"
                        UPDATE {SqlConstants.ServicesTableName}
                        SET HeartbeatUrl = @HeartbeatUrl
                        WHERE Id = @Id;",
                        new { HeartbeatUrl = secureData.Encrypt(row.HeartbeatUrl), row.Id },
                        transaction: transaction);
                }

                Logger.Info($"Version 12 Migration: Encrypted {plaintextRows.Count} heartbeat URL(s).");
            }

            Logger.Info("Database successfully migrated to Version 12.");
        }

        /// <summary>
        /// Applies the Version 13 schema migration (#8384): adds the <c>PreserveServiceState</c> column
        /// (<c>INTEGER NOT NULL DEFAULT 0</c>, so every existing service keeps its current behaviour) and the
        /// <c>PreservedStartupType</c> column (<c>INTEGER</c>, where <c>NULL</c> means Automatic, like <c>StartupType</c>).
        /// </summary>
        /// <param name="connection">The active database connection.</param>
        /// <param name="transaction">The migration transaction.</param>
        private static void ApplyVersion13(DbConnection connection, DbTransaction transaction)
        {
            const int version = 13;
            AddColumnIfMissing(connection, transaction, version, "PreserveServiceState");
            AddColumnIfMissing(connection, transaction, version, "PreservedStartupType");
        }

        #endregion

        #region Migration Helpers

        /// <summary>
        /// A transactional helper to safely add a new column to the Services table if it doesn't already exist.
        /// </summary>
        private static void AddColumnIfMissing(DbConnection conn, DbTransaction tx, int version, string columnName)
        {
            var existing = GetExistingColumnNames(conn, tx);

            if (!existing.Contains(columnName))
            {
                // ROBUSTNESS: Ensure type-safe defaults are applied defensively via the helper
                var sqlType = EnsureAlterableDefinition(GetSqlType(columnName));   // SSoT via [SqlColumn]
                Logger.Info($"Migrating database to Version {version}: Adding '{columnName}' column.");
                conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} ADD COLUMN {columnName} {sqlType};", transaction: tx);
                Logger.Info($"Database successfully migrated to Version {version}.");
            }
            else
            {
                Logger.Info($"Schema already at Version {version}: column '{columnName}' present, no DDL issued.");
            }
        }

        /// <summary>
        /// A transactional helper to safely rename an existing column within the Services table.
        /// </summary>
        private static void RenameColumnIfExists(DbConnection conn, DbTransaction tx, int version, string oldName, string newName)
        {
            var existing = GetExistingColumnNames(conn, tx);

            if (existing.Contains(oldName) && !existing.Contains(newName))
            {
                Logger.Info($"Migrating database to Version {version}: Renaming '{oldName}' to '{newName}'.");
                conn.Execute($"ALTER TABLE {SqlConstants.ServicesTableName} RENAME COLUMN {oldName} TO {newName};", transaction: tx);
                Logger.Info($"Database successfully migrated to Version {version}.");
            }
            else
            {
                if (existing.Contains(newName))
                {
                    Logger.Info($"Migration to Version {version} skipped: Column '{newName}' already exists (migration likely applied previously).");
                }
                else
                {
                    Logger.Info($"Migration to Version {version} skipped: Source column '{oldName}' was not found in the '{SqlConstants.ServicesTableName}' table layout.");
                }
            }
        }

        #endregion

        /// <summary>
        /// Infers the SQLite data type and constraints for a given column name by reading the cached
        /// [SqlColumn] attributes from the ServiceDto class.
        /// </summary>
        /// <param name="columnName">The name of the column.</param>
        /// <returns>The SQLite type definition string (e.g., "INTEGER" or "TEXT NOT NULL").</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a column name exists in <see cref="SqlConstants"/> but lacks an [SqlColumn] attribute on the DTO.
        /// </exception>
        private static string GetSqlType(string columnName)
        {
            if (SqlTypeMap.TryGetValue(columnName, out var sqlType))
            {
                return sqlType;
            }

            // Fail-Fast: Prevent wrong-affinity columns in production
            throw new InvalidOperationException(
                $"Column '{columnName}' is defined in SqlConstants but lacks an [SqlColumn] attribute in ServiceDto. " +
                "Add the attribute to the DTO property to prevent schema drift.");
        }

        /// <summary>
        /// Standardizes column schemas intended for execution inside an ALTER TABLE ADD COLUMN statement.
        /// Defends against SQLite restrictions prohibiting NOT NULL column creation on existing non-empty tables by inferring type-safe defaults.
        /// </summary>
        /// <param name="definition">The raw SQL configuration schema string sourced from GetSqlType.</param>
        /// <returns>A validated schema definition string containing safety-net DEFAULT constraints where required.</returns>
        private static string EnsureAlterableDefinition(string definition)
        {
            if (definition.IndexOf("NOT NULL", StringComparison.OrdinalIgnoreCase) >= 0 &&
                definition.IndexOf("DEFAULT", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string affinityToken = definition.Split(SplitWhitespaceChars, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                string inferredDefault = string.Equals(affinityToken, "TEXT", StringComparison.OrdinalIgnoreCase) ? "DEFAULT ''" : "DEFAULT 0";
                return $"{definition} {inferredDefault}";
            }

            return definition;
        }

        /// <summary>
        /// Identifies orphan column names by returning elements from the source collection
        /// that do not exist in the reference set using a case-insensitive comparison.
        /// </summary>
        private static IEnumerable<string> GetOrphanColumns(this IEnumerable<string> source, HashSet<string> references)
        {
            return source.Except(references, StringComparer.OrdinalIgnoreCase);
        }
    }
}
