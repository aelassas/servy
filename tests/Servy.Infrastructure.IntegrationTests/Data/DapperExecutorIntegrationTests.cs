using Dapper;
using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System.Data;
using System.Data.Common;
using System.Data.SQLite;

namespace Servy.Infrastructure.IntegrationTests.Data
{
    [Collection(DatabaseTestCollection.Name)]
    public class DapperExecutorIntegrationTests : TempDirectoryTestBase
    {
        #region Shared Test Doubles Base Infrastructure

        /// <summary>
        /// Base test double providing an inert <see cref="DbConnection"/> implementation so the concrete
        /// doubles below only have to express their failure behavior. Tracks disposal via <see cref="WasDisposed"/>.
        /// </summary>
        private abstract class TestDbConnectionBase : DbConnection
        {
            /// <summary>
            /// Gets the number of times this connection container instance has been disposed.
            /// Counted rather than flagged so a test can pin one release per acquisition on the
            /// retry paths, where the executor re-enters the whole action once per attempt.
            /// </summary>
            public int DisposeCount { get; private set; }

            /// <summary>
            /// Gets a value indicating whether this connection container instance has been disposed.
            /// </summary>
            public bool WasDisposed => DisposeCount > 0;

            /// <inheritdoc />
            [System.Diagnostics.CodeAnalysis.AllowNull]
            public override string ConnectionString { get; set; } = "Data Source=:memory:;";

            /// <inheritdoc />
            public override string Database => "TestDb";

            /// <inheritdoc />
            public override string DataSource => "Memory";

            /// <inheritdoc />
            public override string ServerVersion => "1.0";

            /// <inheritdoc />
            public override ConnectionState State => ConnectionState.Closed;

            /// <inheritdoc />
            public override void Close() { }

            /// <inheritdoc />
            public override void ChangeDatabase(string databaseName)
            {
                /* no-op */
            }

            /// <inheritdoc />
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    DisposeCount++;
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// Concrete test spy subclassing our connection base to isolate and track synchronous open exceptions.
        /// </summary>
        private class DisposeTrackingDbConnection : TestDbConnectionBase
        {
            /// <inheritdoc />
            public override void Open() => throw new InvalidOperationException("Simulated Open Failure");

            /// <inheritdoc />
            protected override DbCommand CreateDbCommand() => throw new NotImplementedException();

            /// <inheritdoc />
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotImplementedException();
        }

        /// <summary>
        /// Concrete test double tracking asynchronous faults, open attempt loops, and state disposals safely.
        /// </summary>
        private class FaultyAsyncDbConnection : TestDbConnectionBase
        {
            private readonly SQLiteErrorCode _errorCode;
            private readonly string _message;

            /// <summary>
            /// Gets the total number of connection open operations attempted against this instance.
            /// </summary>
            public int OpenAttempts { get; private set; }

            public FaultyAsyncDbConnection(SQLiteErrorCode errorCode, string message)
            {
                _errorCode = errorCode;
                _message = message;
            }

            /// <inheritdoc />
            public override void Open()
            {
                OpenAttempts++;
                ThrowSQLiteException();
            }

            /// <inheritdoc />
            public override Task OpenAsync(CancellationToken cancellationToken)
            {
                OpenAttempts++;
                ThrowSQLiteException();
                return Task.CompletedTask;
            }

            /// <inheritdoc />
            protected override DbCommand CreateDbCommand() => throw new NotImplementedException();

            /// <inheritdoc />
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotImplementedException();

            private void ThrowSQLiteException()
            {
                // Instantiates a true native SQLiteException mapping our targeted error codes accurately
                throw new SQLiteException(_errorCode, _message);
            }
        }

        /// <summary>
        /// Concrete test double simulating transient SQLite faults for a configured number of initial attempts
        /// before delegating to a real <see cref="SQLiteConnection"/> to test retry recovery loops.
        /// </summary>
        private class TransientFailureDbConnection : TestDbConnectionBase
        {
            private readonly SQLiteErrorCode _errorCode;
            private readonly int _failuresBeforeSuccess;
            private readonly string _realConnectionString;
            private SQLiteConnection? _realConnection;

            /// <summary>
            /// Gets the total number of connection open operations attempted against this instance.
            /// </summary>
            public int OpenAttempts { get; private set; }

            public TransientFailureDbConnection(SQLiteErrorCode errorCode, int failuresBeforeSuccess, string realConnectionString)
            {
                _errorCode = errorCode;
                _failuresBeforeSuccess = failuresBeforeSuccess;
                _realConnectionString = realConnectionString;
            }

            /// <inheritdoc />
            public override void Open()
            {
                OpenAttempts++;
                if (OpenAttempts <= _failuresBeforeSuccess)
                {
                    throw new SQLiteException(_errorCode, "Transient SQLite error.");
                }

                _realConnection = new SQLiteConnection(_realConnectionString);
                _realConnection.Open();
            }

            /// <inheritdoc />
            public override async Task OpenAsync(CancellationToken cancellationToken)
            {
                OpenAttempts++;
                if (OpenAttempts <= _failuresBeforeSuccess)
                {
                    throw new SQLiteException(_errorCode, "Transient SQLite error.");
                }

                _realConnection = new SQLiteConnection(_realConnectionString);
                await _realConnection.OpenAsync(cancellationToken);
            }

            /// <inheritdoc />
            public override ConnectionState State => _realConnection?.State ?? ConnectionState.Closed;

            /// <inheritdoc />
            protected override DbCommand CreateDbCommand() =>
                _realConnection?.CreateCommand() ?? throw new InvalidOperationException("Connection is not open.");

            /// <inheritdoc />
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
                _realConnection?.BeginTransaction(isolationLevel) ?? throw new InvalidOperationException("Connection is not open.");

            /// <inheritdoc />
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _realConnection?.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// Concrete test stub configured to toggle execution flow routing behaviors for transaction pipeline evaluations.
        /// </summary>
        private class FlexibleDbConnectionStub : TestDbConnectionBase
        {
            private readonly bool _forceSyncTransactionPath;
            private readonly IsolationLevel? _transactionIsolationLevel;

            /// <summary>
            /// Gets a value indicating whether the fallback synchronous transaction initialization tracker path was traversed.
            /// </summary>
            public bool SyncTransactionWasCalled { get; private set; }

            /// <param name="forceSyncTransactionPath">Routes the async initialization track back onto the synchronous fallback when set.</param>
            /// <param name="transactionIsolationLevel">
            /// Isolation level the stub transaction reports. Left null the stub transaction is unconfigured, exactly as before;
            /// pinned to a value the SQLite provider never selects on its own, it lets a caller tell a forwarded level apart
            /// from a hard-coded one.
            /// </param>
            public FlexibleDbConnectionStub(bool forceSyncTransactionPath = false, IsolationLevel? transactionIsolationLevel = null)
            {
                _forceSyncTransactionPath = forceSyncTransactionPath;
                _transactionIsolationLevel = transactionIsolationLevel;
            }

            /// <inheritdoc />
            public override void Open() { }

            /// <inheritdoc />
            public override Task OpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            /// <inheritdoc />
            protected override DbCommand CreateDbCommand() => new Mock<DbCommand>().Object;

            /// <inheritdoc />
            protected override ValueTask<DbTransaction> BeginDbTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken)
            {
                if (_forceSyncTransactionPath)
                {
                    // Hand execution flow back to the base framework layer.
                    // The standard .NET base implementation routes directly down into
                    // the synchronous BeginDbTransaction method below automatically.
                    return base.BeginDbTransactionAsync(isolationLevel, cancellationToken);
                }

                return new ValueTask<DbTransaction>(CreateStubTransaction());
            }

            /// <summary>
            /// Fallback synchronous intersection handler called naturally by the base ADO.NET routing layer.
            /// </summary>
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
            {
                SyncTransactionWasCalled = true;
                return CreateStubTransaction();
            }

            /// <summary>
            /// Builds the stub transaction both initialization tracks hand back, applying the pinned
            /// isolation level when the test supplied one.
            /// </summary>
            private DbTransaction CreateStubTransaction()
            {
                var mockTx = new Mock<DbTransaction>();
                if (_transactionIsolationLevel.HasValue)
                {
                    mockTx.Setup(tx => tx.IsolationLevel).Returns(_transactionIsolationLevel.Value);
                }

                return mockTx.Object;
            }
        }

        /// <summary>
        /// Concrete test double that opens a real <see cref="SQLiteConnection"/> and then runs a hook with the token it was
        /// opened with, so a test can record that token and cancel it before the command runs.
        /// </summary>
        private class HookedOpenDbConnection : TestDbConnectionBase
        {
            /// <summary>
            /// The real SQLite connection that serves the state, the commands and the transactions.
            /// </summary>
            private readonly SQLiteConnection _realConnection;

            /// <summary>
            /// The hook run once the real connection is open, with the token given to <see cref="OpenAsync"/>.
            /// </summary>
            private readonly Action<CancellationToken> _onOpened;

            /// <summary>
            /// Initializes a new instance of the <see cref="HookedOpenDbConnection"/> class.
            /// </summary>
            /// <param name="realConnectionString">The connection string of the real SQLite database.</param>
            /// <param name="onOpened">The hook run once the connection is open, with the token it was opened with.</param>
            public HookedOpenDbConnection(string realConnectionString, Action<CancellationToken> onOpened)
            {
                _realConnection = new SQLiteConnection(realConnectionString);
                _onOpened = onOpened;
            }

            /// <summary>
            /// Gets the state of the real connection.
            /// </summary>
            public override ConnectionState State => _realConnection.State;

            /// <summary>
            /// Opens the real connection without running the hook.
            /// </summary>
            public override void Open() => _realConnection.Open();

            /// <summary>
            /// Opens the real connection and then runs the hook with <paramref name="cancellationToken"/>.
            /// </summary>
            /// <param name="cancellationToken">The token handed to the hook; it does not stop the open itself.</param>
            /// <returns>A completed task.</returns>
            public override Task OpenAsync(CancellationToken cancellationToken)
            {
                _realConnection.Open();
                _onOpened(cancellationToken);
                return Task.CompletedTask;
            }

            /// <summary>
            /// Creates a command on the real connection.
            /// </summary>
            /// <returns>The new command.</returns>
            protected override DbCommand CreateDbCommand() => _realConnection.CreateCommand();

            /// <summary>
            /// Begins a transaction on the real connection.
            /// </summary>
            /// <param name="isolationLevel">The isolation level of the transaction.</param>
            /// <returns>The new transaction.</returns>
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => _realConnection.BeginTransaction(isolationLevel);

            /// <summary>
            /// Disposes the real connection and then the base double.
            /// </summary>
            /// <param name="disposing">True when called from <see cref="IDisposable.Dispose"/>.</param>
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _realConnection.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        #endregion

        private readonly Mock<IAppDbContext> _mockDbContext;
        private readonly DapperExecutor _executor;
        private readonly string _tempDbPath;
        private readonly string _connectionString;

        public DapperExecutorIntegrationTests()
        {
            // 1. Create a unique temporary database file for this specific test run
            _tempDbPath = Path.Combine(TempDirectory, "dapper-tests.db");
            _connectionString = $"Data Source={_tempDbPath};Version=3;";

            _mockDbContext = new Mock<IAppDbContext>();

            // 2. Initialize a baseline schema for data query execution validation
            using (var initConn = new SQLiteConnection(_connectionString))
            {
                initConn.Open();
                initConn.Execute(@"
                    CREATE TABLE TestServices (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ServiceName TEXT NOT NULL,
                        Status INTEGER NOT NULL
                    );
                    INSERT INTO TestServices (ServiceName, Status) VALUES ('ServyEngine', 1);
                    INSERT INTO TestServices (ServiceName, Status) VALUES ('ServyWatcher', 0);
                ");
            }

            // 3. Setup the context to yield fresh, CLOSED connections targeting the temp DB.
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(() =>
            {
                return new SQLiteConnection(_connectionString);
            });

            _executor = new DapperExecutor(_mockDbContext.Object);
        }

        #region Base Integrity Checks

        [Fact]
        public void Constructor_NullDbContext_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => new DapperExecutor(null!));
        }

        [Fact]
        public void SynchronousMethods_NullSql_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => _executor.ExecuteScalar<int>(null!));
            Assert.Throws<ArgumentNullException>(() => _executor.Execute(null!));
            Assert.Throws<ArgumentNullException>(() => _executor.Query<dynamic>(null!));
            Assert.Throws<ArgumentNullException>(() => _executor.QuerySingleOrDefault<dynamic>(null!));
        }

        #endregion

        #region Synchronous Pipeline Integration Tests

        [Fact]
        public void Synchronous_ExecuteAndScalar_MutatesAndQueriesDatabaseState()
        {
            // Act: Perform a baseline modification pass
            int rowsAffected = _executor.Execute(
                "INSERT INTO TestServices (ServiceName, Status) VALUES (@Name, @Status);",
                new { Name = "ServyCLI", Status = 1 });

            long serviceCount = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Assert
            Assert.Equal(1, rowsAffected);
            Assert.Equal(3, serviceCount);
        }

        [Fact]
        public void Synchronous_QueryAndQuerySingle_RetrievesStronglyTypedCollections()
        {
            // Act
            var activeServices = _executor.Query<TestServiceDto>(
                "SELECT ServiceName, Status FROM TestServices WHERE Status = 1;").ToList();

            var specificService = _executor.QuerySingleOrDefault<TestServiceDto>(
                "SELECT ServiceName, Status FROM TestServices WHERE ServiceName = @Name;",
                new { Name = "ServyEngine" });

            // Assert
            Assert.Single(activeServices);
            Assert.Equal("ServyEngine", activeServices[0].ServiceName);
            Assert.NotNull(specificService);
            Assert.Equal(1, specificService.Status);
        }

        #endregion

        #region Asynchronous Pipeline Integration Tests

        [Fact]
        public async Task AsynchronousMethods_NullSql_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => _executor.ExecuteAsync(null!, cancellationToken: TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ArgumentNullException>(() => _executor.ExecuteScalarAsync<int>(null!, cancellationToken: TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ArgumentNullException>(() => _executor.QueryAsync<dynamic>(null!, cancellationToken: TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ArgumentNullException>(() => _executor.QueryFirstOrDefaultAsync<dynamic>(null!, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task Asynchronous_ExecuteAndScalarAsync_MutatesStateAsynchronously()
        {
            // Act
            int rowsAffected = await _executor.ExecuteAsync(
                "UPDATE TestServices SET Status = 1 WHERE ServiceName = @Name;",
                new { Name = "ServyWatcher" },
                cancellationToken: TestContext.Current.CancellationToken);

            long activeCount = await _executor.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM TestServices WHERE Status = 1;",
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(1, rowsAffected);
            Assert.Equal(2, activeCount);
        }

        [Fact]
        public async Task Asynchronous_QueryAndFirstOrDefaultAsync_RetrievesRecords()
        {
            // Act
            var records = await _executor.QueryAsync<TestServiceDto>(
                "SELECT * FROM TestServices;",
                cancellationToken: TestContext.Current.CancellationToken);

            var match = await _executor.QueryFirstOrDefaultAsync<TestServiceDto>(
                "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                new { Name = "NonExistentService" },
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(2, records.Count());
            Assert.Null(match);
        }

        [Fact]
        public async Task ExecuteAsync_WithCancelledToken_AbortsImmediately()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel(); // Pre-trigger cancellation execution branch

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(async () =>
                {
                    await _executor.ExecuteAsync("DELETE FROM TestServices;", cancellationToken: cts.Token);
                });

                // The cancelled call must not have mutated state
                long remaining = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");
                Assert.Equal(2, remaining);
            }
        }

        /// <summary>
        /// Runs one asynchronous <see cref="DapperExecutor"/> member with the given token.
        /// </summary>
        /// <param name="verb">The name of the member to run.</param>
        /// <param name="token">The token to hand to it.</param>
        /// <returns>A task that completes with the member.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="verb"/> names no known member.</exception>
        private async Task RunAsyncVerb(string verb, CancellationToken token)
        {
            const string sql = "SELECT Status FROM TestServices WHERE ServiceName = 'ServyEngine';";
            switch (verb)
            {
                case "ExecuteAsync": await _executor.ExecuteAsync("UPDATE TestServices SET Status = 7;", cancellationToken: token); break;
                case "ExecuteScalarAsync": await _executor.ExecuteScalarAsync<int>(sql, cancellationToken: token); break;
                case "QueryAsync": await _executor.QueryAsync<int>(sql, cancellationToken: token); break;
                case "QuerySingleOrDefaultAsync": await _executor.QuerySingleOrDefaultAsync<int>(sql, cancellationToken: token); break;
                case "QueryFirstOrDefaultAsync": await _executor.QueryFirstOrDefaultAsync<int>(sql, cancellationToken: token); break;
                case "BeginTransactionAsync": (await _executor.BeginTransactionAsync(token)).Dispose(); break;
                default: throw new ArgumentOutOfRangeException(nameof(verb), verb, "Unknown member.");
            }
        }

        [Theory]
        [InlineData("ExecuteAsync")]
        [InlineData("ExecuteScalarAsync")]
        [InlineData("QueryAsync")]
        [InlineData("QuerySingleOrDefaultAsync")]
        [InlineData("QueryFirstOrDefaultAsync")]
        [InlineData("BeginTransactionAsync")]
        public async Task AsyncVerb_CancelledOnceTheConnectionIsOpen_OpensWithTheCallersTokenAndRunsNoCommand(string verb)
        {
            // Arrange: the token is cancelled right after the open, so only the token given to the command can stop it
            using (var cts = new CancellationTokenSource())
            {
                var openedWith = CancellationToken.None;
                _mockDbContext.Setup(db => db.CreateConnection()).Returns(() => new HookedOpenDbConnection(_connectionString, token =>
                {
                    openedWith = token;
                    cts.Cancel();
                }));

                // Act
                var ex = await Record.ExceptionAsync(() => RunAsyncVerb(verb, cts.Token));

                // Assert
                Assert.Equal(cts.Token, openedWith);
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
            }
        }

        #endregion

        #region Transaction Lifecycle Integration Tests

        [Fact]
        public void Transaction_CommitScope_PersistsChangesDurable()
        {
            // Act
            using (var tx = _executor.BeginTransaction())
            {
                _executor.Execute(
                    "INSERT INTO TestServices (ServiceName, Status) VALUES ('TxService', 1);",
                    transaction: tx);

                tx.Commit();
            }

            long totalCount = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Assert
            Assert.Equal(3, totalCount);
        }

        [Fact]
        public void Transaction_RollbackScope_RevertsChangesSafely()
        {
            // Act
            using (var tx = _executor.BeginTransaction())
            {
                _executor.Execute("DELETE FROM TestServices;", transaction: tx);
                tx.Rollback();
            }

            long totalCount = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Assert
            Assert.Equal(2, totalCount);
        }

        [Fact]
        public async Task ExecuteAsync_WithActiveTransaction_RollbackRevertsTheWrite()
        {
            // Arrange
            long before = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Act
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                var affected = await _executor.ExecuteAsync(
                    "INSERT INTO TestServices (ServiceName, Status) VALUES ('TxAsync', 1);",
                    transaction: tx,
                    cancellationToken: TestContext.Current.CancellationToken);

                Assert.Equal(1, affected);
                tx.Rollback();
            }

            // Assert
            long after = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");
            Assert.Equal(before, after);
        }

        #endregion

        #region Targeted Requirements Coverage Tests

        [Fact]
        public void BeginTransaction_ExceptionOnOpen_DisposesConnectionAndThrows()
        {
            // Arrange
            var brokenConnectionSpy = new DisposeTrackingDbConnection();
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(brokenConnectionSpy);

            // Act & Assert
            Assert.Throws<InvalidOperationException>(() => _executor.BeginTransaction());

            // Verify disposal was called via our tracking flag instead of Moq .Verify()
            Assert.True(brokenConnectionSpy.WasDisposed, "The connection was not explicitly disposed upon an Open() exception.");
        }

        [Fact]
        public async Task BeginTransactionAsync_ExceptionOnOpenAsync_DisposesConnectionAndThrows()
        {
            // Arrange
            var brokenConnectionSpy = new FaultyAsyncDbConnection(SQLiteErrorCode.Locked, "Database file structurally locked.");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(brokenConnectionSpy);

            // Act & Assert
            await Assert.ThrowsAsync<SQLiteException>(async () =>
                await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken));

            // Assert that the resource was safely cleaned up following the asynchronous initialization crash
            Assert.True(brokenConnectionSpy.WasDisposed, "The connection was not explicitly disposed upon an OpenAsync() failure.");
        }

        [Fact]
        public async Task BeginTransactionAsync_AllBranchesCovered()
        {
            // ==========================================================================================
            // Branch 1: Sync Fallback Path
            // ------------------------------------------------------------------------------------------
            // Uses a DbConnection stub that explicitly forces the synchronous connection.BeginTransaction() fallback track.
            // ==========================================================================================
            // Arrange
            var syncFallbackStub = new FlexibleDbConnectionStub(forceSyncTransactionPath: true);
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(syncFallbackStub);

            // Act
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                // Assert
                Assert.NotNull(tx);
                Assert.True(syncFallbackStub.SyncTransactionWasCalled, "The synchronous .BeginTransaction() fallback path was not executed.");
            }

            // ==========================================================================================
            // Branch 2: Native Async Path
            // ------------------------------------------------------------------------------------------
            // Exercises the natively async-overridden pathway where the database provider handles async tasks
            // entirely in the unmanaged driver level without bouncing back onto synchronous fallback locks.
            // ==========================================================================================
            // Arrange
            var nativeAsyncStub = new FlexibleDbConnectionStub(forceSyncTransactionPath: false);
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(nativeAsyncStub);

            // Act
            using (var txNativeAsync = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                // Assert
                Assert.NotNull(txNativeAsync);
                Assert.False(nativeAsyncStub.SyncTransactionWasCalled, "The native async path incorrectly fell back into a synchronous transaction thread lock.");
            }

            // ==========================================================================================
            // Branch 3: Concrete Provider Check
            // ------------------------------------------------------------------------------------------
            // Points CreateConnection() at a real SQLiteConnection instead of a stub.
            // ==========================================================================================
            // Arrange
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(() => new SQLiteConnection(_connectionString));

            // Act
            using (var tx3 = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                // Assert
                Assert.NotNull(tx3);
                Assert.NotNull(tx3.Connection);
                Assert.Equal(ConnectionState.Open, tx3.Connection.State);
            }
        }

        [Fact]
        public void BeginTransaction_IsolationLevel_ForwardsInnerTransactionLevel()
        {
            // Arrange
            // The stub's transaction reports a level the SQLite provider never selects on its own, so the
            // assertion below can only hold if the wrapper forwards the inner transaction's value rather
            // than answering with one of its own.
            var pinnedLevelStub = new FlexibleDbConnectionStub(transactionIsolationLevel: IsolationLevel.RepeatableRead);
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(pinnedLevelStub);

            // Act
            using (var tx = _executor.BeginTransaction())
            {
                // Assert
                Assert.Equal(IsolationLevel.RepeatableRead, tx.IsolationLevel);
            }
        }

        [Fact]
        public void ExecuteWithRetry_DatabaseLockedExhausted_ThrowsSQLiteException()
        {
            // Arrange
            int executedAttempts = 0;

            // Act & Assert
            Assert.Throws<SQLiteException>(() =>
            {
                // Forcing retry execution by mocking connection state to return standard SQLITE_BUSY error codes
                var busyMockConn = new Mock<DbConnection>();
                busyMockConn.Setup(c => c.Open()).Callback(() =>
                {
                    executedAttempts++;
                    throw new SQLiteException(SQLiteErrorCode.Busy, "Database is locked by parallel test thread pool execution.");
                });
                _mockDbContext.Setup(db => db.CreateConnection()).Returns(busyMockConn.Object);
                _executor.ExecuteScalar<int>("SELECT COUNT(*) FROM TestServices;");
            });
            Assert.Equal(AppConfig.DbSyncMaxAttempts, executedAttempts);
        }

        [Fact]
        public async Task ExecuteWithRetryAsync_DatabaseBusyExhausted_ThrowsSQLiteException()
        {
            // Arrange
            var busyConnectionSpy = new FaultyAsyncDbConnection(SQLiteErrorCode.Busy, "Database engine is concurrently busy.");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(busyConnectionSpy);

            // Act & Assert
            await Assert.ThrowsAsync<SQLiteException>(async () =>
            {
                await _executor.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TestServices;", cancellationToken: TestContext.Current.CancellationToken);
            });

            // Verify the engine systematically retried across the configured loop allocation space,
            // releasing the connection its using block acquired on every one of those attempts.
            Assert.Equal(AppConfig.DbAsyncMaxAttempts, busyConnectionSpy.OpenAttempts);
            Assert.Equal(AppConfig.DbAsyncMaxAttempts, busyConnectionSpy.DisposeCount);
        }

        [Fact]
        public void ExecuteWithRetry_NonTransientSQLiteError_IsThrownOnTheFirstAttempt()
        {
            // Arrange: a failure that waiting cannot cure
            var corrupt = new FaultyAsyncDbConnection(SQLiteErrorCode.Corrupt, "database disk image is malformed");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(corrupt);

            // Act
            var ex = Assert.Throws<SQLiteException>(() => _executor.ExecuteScalar<int>("SELECT COUNT(*) FROM TestServices;"));

            // Assert: thrown as it is, after one attempt and one release
            Assert.Equal(SQLiteErrorCode.Corrupt, ex.ResultCode);
            Assert.Equal(1, corrupt.OpenAttempts);
            Assert.Equal(1, corrupt.DisposeCount);
        }

        [Fact]
        public async Task ExecuteWithRetryAsync_NonTransientSQLiteError_IsThrownOnTheFirstAttempt()
        {
            // Arrange: a failure that waiting cannot cure
            var corrupt = new FaultyAsyncDbConnection(SQLiteErrorCode.Corrupt, "database disk image is malformed");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(corrupt);

            // Act
            var ex = await Assert.ThrowsAsync<SQLiteException>(() =>
                _executor.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TestServices;", cancellationToken: TestContext.Current.CancellationToken));

            // Assert: thrown as it is, after one attempt and one release
            Assert.Equal(SQLiteErrorCode.Corrupt, ex.ResultCode);
            Assert.Equal(1, corrupt.OpenAttempts);
            Assert.Equal(1, corrupt.DisposeCount);
        }

        /// <summary>
        /// Registers a <see cref="IAppDbContext.CreateConnection"/> factory that mints a FRESH
        /// <see cref="TransientFailureDbConnection"/> per call, the way production behaves: the connection is
        /// created inside the retried lambda and released by its using block at the end of every attempt.
        /// The first <paramref name="failuresBeforeSuccess"/> connections refuse to open; the next one succeeds.
        /// </summary>
        /// <param name="errorCode">The transient SQLite error code the failing connections raise.</param>
        /// <param name="failuresBeforeSuccess">How many connections fail to open before one succeeds.</param>
        /// <returns>The live list of connections handed out, in creation order.</returns>
        private List<TransientFailureDbConnection> SetupTransientConnectionFactory(SQLiteErrorCode errorCode, int failuresBeforeSuccess)
        {
            var createdConnections = new List<TransientFailureDbConnection>();

            _mockDbContext.Setup(db => db.CreateConnection()).Returns(() =>
            {
                // Each instance is opened at most once, so it fails on its own first (and only) attempt
                // until the configured number of failing connections has been handed out.
                int failuresForThisInstance = createdConnections.Count < failuresBeforeSuccess ? 1 : 0;

                var connection = new TransientFailureDbConnection(errorCode, failuresForThisInstance, _connectionString);
                createdConnections.Add(connection);

                return connection;
            });

            return createdConnections;
        }

        [Fact]
        public void ExecuteWithRetry_TransientBusyThenSuccess_RecoversAndReturnsResult()
        {
            // Arrange
            const int failuresBeforeSuccess = 2;
            var createdConnections = SetupTransientConnectionFactory(SQLiteErrorCode.Busy, failuresBeforeSuccess);

            // Act
            long count = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Assert
            Assert.Equal(2, count);

            // A fresh connection per attempt, each opened exactly once. Hoisting CreateConnection() out of
            // the retried lambda would open one connection three times and fail these two assertions.
            Assert.Equal(failuresBeforeSuccess + 1, createdConnections.Count);
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.OpenAttempts));
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.DisposeCount));
        }

        [Fact]
        public void ExecuteWithRetry_TransientLockedThenSuccess_RecoversAndReturnsResult()
        {
            // Arrange
            const int failuresBeforeSuccess = 1;
            var createdConnections = SetupTransientConnectionFactory(SQLiteErrorCode.Locked, failuresBeforeSuccess);

            // Act
            long count = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;");

            // Assert
            Assert.Equal(2, count);
            Assert.Equal(failuresBeforeSuccess + 1, createdConnections.Count);
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.OpenAttempts));
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.DisposeCount));
        }

        [Fact]
        public async Task ExecuteWithRetryAsync_TransientBusyThenSuccess_RecoversAndReturnsResult()
        {
            // Arrange
            const int failuresBeforeSuccess = 2;
            var createdConnections = SetupTransientConnectionFactory(SQLiteErrorCode.Busy, failuresBeforeSuccess);

            // Act
            long count = await _executor.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM TestServices;",
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(2, count);
            Assert.Equal(failuresBeforeSuccess + 1, createdConnections.Count);
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.OpenAttempts));
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.DisposeCount));
        }

        [Fact]
        public async Task ExecuteWithRetryAsync_TransientLockedThenSuccess_RecoversAndReturnsResult()
        {
            // Arrange
            const int failuresBeforeSuccess = 1;
            var createdConnections = SetupTransientConnectionFactory(SQLiteErrorCode.Locked, failuresBeforeSuccess);

            // Act
            long count = await _executor.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM TestServices;",
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(2, count);
            Assert.Equal(failuresBeforeSuccess + 1, createdConnections.Count);
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.OpenAttempts));
            Assert.All(createdConnections, connection => Assert.Equal(1, connection.DisposeCount));
        }

        [Fact]
        public void ExecuteScalar_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Arrange
            using (var tx = _executor.BeginTransaction())
            {
                _executor.Execute(
                    "INSERT INTO TestServices (ServiceName, Status) VALUES ('Uncommitted', 1);",
                    transaction: tx);

                // Act
                var result = _executor.ExecuteScalar<long>("SELECT COUNT(*) FROM TestServices;", transaction: tx);

                // Assert
                // 3 = the two seeded rows plus the uncommitted one; a fresh connection would answer 2.
                Assert.Equal(3, result);
            }
        }

        [Fact]
        public void Query_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Arrange
            using (var tx = _executor.BeginTransaction())
            {
                _executor.Execute(
                    "INSERT INTO TestServices (ServiceName, Status) VALUES ('Uncommitted', 1);",
                    transaction: tx);

                // Act
                var result = _executor.Query<TestServiceDto>("SELECT * FROM TestServices;", transaction: tx);

                // Assert
                // 3 = the two seeded rows plus the uncommitted one; a fresh connection would answer 2.
                Assert.Equal(3, result.Count());
            }
        }

        [Fact]
        public void QuerySingleOrDefault_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Arrange
            using (var tx = _executor.BeginTransaction())
            {
                _executor.Execute(
                    "INSERT INTO TestServices (ServiceName, Status) VALUES ('Uncommitted', 1);",
                    transaction: tx);

                // Act
                var result = _executor.QuerySingleOrDefault<TestServiceDto>(
                    "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                    new { Name = "Uncommitted" },
                    transaction: tx);

                // Assert
                // Only the transaction's own connection sees the uncommitted row; a fresh connection would return null.
                Assert.NotNull(result);
                Assert.Equal("Uncommitted", result.ServiceName);
            }
        }

        [Fact]
        public async Task ExecuteScalarAsync_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Act
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                var result = await _executor.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM TestServices;", transaction: tx, cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.Equal(2, result);
            }
        }

        [Fact]
        public async Task QueryAsync_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Act
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                var result = await _executor.QueryAsync<TestServiceDto>("SELECT * FROM TestServices;", transaction: tx, cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.Equal(2, result.Count());
            }
        }

        [Fact]
        public async Task QueryFirstOrDefaultAsync_WithActiveTransaction_UsesActiveTxConnection()
        {
            // Act
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                var result = await _executor.QueryFirstOrDefaultAsync<TestServiceDto>(
                    "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                    new { Name = "ServyEngine" },
                    transaction: tx,
                    cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                Assert.Equal("ServyEngine", result.ServiceName);
            }
        }

        [Fact]
        public async Task QuerySingleOrDefaultAsync_AllBranchesAndVariants_Covered()
        {
            // Arrange
            // Rows are seeded by the fixture; each scenario below supplies only its own inputs.

            // Act
            // 1. Query with result variant (Single entry found match)
            var singleMatch = await _executor.QuerySingleOrDefaultAsync<TestServiceDto>(
                "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                new { Name = "ServyEngine" },
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(singleMatch);
            Assert.Equal("ServyEngine", singleMatch.ServiceName);

            // Act
            // 2. Query empty variant (Zero records found returns default / null)
            var noMatch = await _executor.QuerySingleOrDefaultAsync<TestServiceDto>(
                "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                new { Name = "NonExistent" },
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.Null(noMatch);

            // Act
            // 3. Query with active transaction branch verification path
            using (var tx = await _executor.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                var txMatch = await _executor.QuerySingleOrDefaultAsync<TestServiceDto>(
                    "SELECT * FROM TestServices WHERE ServiceName = @Name;",
                    new { Name = "ServyWatcher" },
                    transaction: tx,
                    cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(txMatch);
                Assert.Equal("ServyWatcher", txMatch.ServiceName);
            }

            // Act & Assert
            // 4. Test validation ArgumentNullException path branch on null query string parameters
            await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            {
                await _executor.QuerySingleOrDefaultAsync<TestServiceDto>(sql: null!, cancellationToken: TestContext.Current.CancellationToken);
            });
        }

        #endregion

        #region Route Core Components (Reflection Helpers)

        [Theory]
        [InlineData("SELECT * FROM MyTable\r\nWHERE Id = 1", null, "SELECT * FROM MyTable  WHERE Id = 1")]
        [InlineData("SELECT LongQueryStringThatExceedsTheStandardTruncationLimitForLogs", null, "SELECT LongQueryStringThatExceedsTheStandardTruncationLimitF...")] // Default 60-char limit
        [InlineData("SELECT VeryLongQueryStringThatNeedsCustomTruncationParametersForTesting", 25, "SELECT VeryLongQueryStrin...")] // Explicit maxLength (25 chars + ...); both production call sites use the 60-char default
        [InlineData("SELECT VeryLongQueryStringThatNeedsCustomTruncationParametersForTesting", 50, "SELECT VeryLongQueryStringThatNeedsCustomTruncatio...")] // Explicit maxLength (50 chars + ...); both production call sites use the 60-char default
        [InlineData("\r\n    SELECT Id FROM Services\r\n", null, "SELECT Id FROM Services")] // Trim() removes the leading/trailing whitespace left by flattened line breaks
        [InlineData("SELECT LongQueryStringThatExceedsTheStandardTruncationLimitF", null, "SELECT LongQueryStringThatExceedsTheStandardTruncationLimitF")] // Exactly 60 chars (AppConfig.DbSqlLogMaxLength): boundary is inclusive, no ellipsis
        [InlineData("", null, "Unknown Query")]
        [InlineData("\r\n   \r\n", null, "Unknown Query")] // whitespace-only is not empty: guards IsNullOrWhiteSpace against narrowing to IsNullOrEmpty
        [InlineData(null, null, "Unknown Query")]
        public void FormatSqlForLog_Variants_EvaluatesCorrectly(string? inputSql, int? maxLength, string expectedLoggedSql)
        {
            // Arrange & Act
            // Pass Type.Missing for null maxLength to exercise the C# optional parameter default (maxLength = 60)
            object[] parameters = maxLength.HasValue
                ? new object[] { inputSql!, maxLength.Value }
                : new object[] { inputSql!, Type.Missing };

            var formatted = TestReflection.InvokeNonPublicStatic(
                typeof(DapperExecutor),
                "FormatSqlForLog",
                parameters) as string;

            // Assert
            Assert.Equal(expectedLoggedSql, formatted);
        }

        [Theory]
        [InlineData(0, 100)]
        [InlineData(10, AppConfig.DbBackoffMaxMs)]   // 100 << 10 = 102400 -> clamped
        [InlineData(64, AppConfig.DbBackoffMaxMs)]   // shift clamp via Math.Min(attempt, 30)
        public void CalculateBackoff_ValidatesGrowthAndOverflowGuardRailCeilings(int attempt, int expectedBaseDelay)
        {
            // Arrange & Act
            // Pass four parameters to match CalculateBackoff(attempt, initialDelayMs, maxJitterMs, maxBackoffMs)
            var calculatedDelay = (int)TestReflection.InvokeNonPublicStatic(
                typeof(DapperExecutor),
                "CalculateBackoff",
                attempt,
                AppConfig.DbAsyncInitialDelayMs,
                0,
                AppConfig.DbBackoffMaxMs)!;

            // Assert
            Assert.Equal(expectedBaseDelay, calculatedDelay);
        }

        [Fact]
        public void CalculateBackoff_WithActiveJitter_AppliesRandomVarianceWithinBounds()
        {
            // Arrange
            const int attempt = 2; // 100 << 2 = 400 base delay
            const int initialDelayMs = 100;
            const int maxJitterMs = 50;
            const int maxDelayMs = 30000;

            var uniqueResults = new HashSet<int>();

            // Act: Sample multiple iterations to check distribution bounds and guarantee randomness
            for (int i = 0; i < 20; i++)
            {
                var delay = (int)TestReflection.InvokeNonPublicStatic(
                    typeof(DapperExecutor),
                    "CalculateBackoff",
                    attempt,
                    initialDelayMs,
                    maxJitterMs,
                    maxDelayMs)!;

                // Assert: Delay should fluctuate between base (400) and base + maxJitter (450)
                Assert.True(delay >= 400, $"Calculated delay ({delay}) fell below exponential base value.");
                Assert.True(delay <= 450, $"Calculated delay ({delay}) exceeded maximum jitter threshold bounds.");

                uniqueResults.Add(delay);
            }

            // Assert: Ensure variance is actually running (not returning a fixed constant)
            Assert.True(uniqueResults.Count > 1, "Backoff engine returned static values; random jitter execution appears disabled.");
        }

        #endregion

        #region Retry Log Lines And Query Hand-Over

        [Fact]
        public void ExecuteWithRetry_BusyUntilTheBudgetIsSpent_LogsEachRetryThenTheExhaustionWithTheQuery()
        {
            // Arrange
            const string sql = "SELECT COUNT(*) FROM TestServices;";
            var busy = new FaultyAsyncDbConnection(SQLiteErrorCode.Busy, "database is locked");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(busy);

            // Act
            var log = LogCapture.Run(() => { Assert.Throws<SQLiteException>(() => _executor.ExecuteScalar<int>(sql)); });

            // Assert: one "busy" line per retry, numbered from 1, then the exhaustion line, each naming the query
            for (int attempt = 1; attempt < AppConfig.DbSyncMaxAttempts; attempt++)
            {
                Assert.Contains($"Database busy (sync attempt {attempt}/{AppConfig.DbSyncMaxAttempts}). Retrying in ", log);
            }

            Assert.DoesNotContain($"sync attempt {AppConfig.DbSyncMaxAttempts}/{AppConfig.DbSyncMaxAttempts}", log);
            Assert.Contains($"Sync database operation exhausted bounded retry budget. Query: [{sql}]", log);
            Assert.Equal(AppConfig.DbSyncMaxAttempts, log.Split(new[] { $"Query: [{sql}]" }, StringSplitOptions.None).Length - 1);
        }

        [Fact]
        public async Task ExecuteWithRetryAsync_BusyUntilTheBudgetIsSpent_LogsEachRetryThenTheExhaustionWithTheQuery()
        {
            // Arrange
            const string sql = "SELECT COUNT(*) FROM TestServices;";
            var busy = new FaultyAsyncDbConnection(SQLiteErrorCode.Busy, "database is locked");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(busy);

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                await Assert.ThrowsAsync<SQLiteException>(() =>
                    _executor.ExecuteScalarAsync<int>(sql, cancellationToken: TestContext.Current.CancellationToken));
            });

            // Assert: one "busy" line per retry, numbered from 1, then the exhaustion line, each naming the query
            for (int attempt = 1; attempt < AppConfig.DbAsyncMaxAttempts; attempt++)
            {
                Assert.Contains($"Database busy (async attempt {attempt}/{AppConfig.DbAsyncMaxAttempts}). Retrying in ", log);
            }

            Assert.DoesNotContain($"async attempt {AppConfig.DbAsyncMaxAttempts}/{AppConfig.DbAsyncMaxAttempts}", log);
            Assert.Contains($"Async database operation exhausted bounded retry budget. Query: [{sql}]", log);
            Assert.Equal(AppConfig.DbAsyncMaxAttempts, log.Split(new[] { $"Query: [{sql}]" }, StringSplitOptions.None).Length - 1);
        }

        [Theory]
        [InlineData("Execute")]
        [InlineData("ExecuteScalar")]
        [InlineData("Query")]
        [InlineData("QuerySingleOrDefault")]
        [InlineData("BeginTransaction")]
        public void SyncVerb_BusyUntilTheBudgetIsSpent_LogsTheQueryItHandedToTheRetryLoop(string verb)
        {
            // Arrange
            string sql = $"SELECT '{verb}' FROM TestServices;";
            string expectedQuery = verb == "BeginTransaction" ? "BEGIN TRANSACTION" : sql;
            var busy = new FaultyAsyncDbConnection(SQLiteErrorCode.Busy, "database is locked");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(busy);

            // Act
            var log = LogCapture.Run(() =>
            {
                Assert.Throws<SQLiteException>(() =>
                {
                    switch (verb)
                    {
                        case "Execute": _executor.Execute(sql); break;
                        case "ExecuteScalar": _executor.ExecuteScalar<int>(sql); break;
                        case "Query": _executor.Query<int>(sql); break;
                        case "QuerySingleOrDefault": _executor.QuerySingleOrDefault<int>(sql); break;
                        default: _executor.BeginTransaction(); break;
                    }
                });
            });

            // Assert
            Assert.Contains($"Sync database operation exhausted bounded retry budget. Query: [{expectedQuery}]", log);
            Assert.DoesNotContain("Unknown Query", log);
        }

        [Theory]
        [InlineData("ExecuteAsync")]
        [InlineData("ExecuteScalarAsync")]
        [InlineData("QueryAsync")]
        [InlineData("QuerySingleOrDefaultAsync")]
        [InlineData("QueryFirstOrDefaultAsync")]
        [InlineData("BeginTransactionAsync")]
        public async Task AsyncVerb_BusyUntilTheBudgetIsSpent_LogsTheQueryItHandedToTheRetryLoop(string verb)
        {
            // Arrange
            string sql = $"SELECT '{verb}' FROM TestServices;";
            string expectedQuery = verb == "BeginTransactionAsync" ? "BEGIN TRANSACTION" : sql;
            var ct = TestContext.Current.CancellationToken;
            var busy = new FaultyAsyncDbConnection(SQLiteErrorCode.Busy, "database is locked");
            _mockDbContext.Setup(db => db.CreateConnection()).Returns(busy);

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                await Assert.ThrowsAsync<SQLiteException>(async () =>
                {
                    switch (verb)
                    {
                        case "ExecuteAsync": await _executor.ExecuteAsync(sql, cancellationToken: ct); break;
                        case "ExecuteScalarAsync": await _executor.ExecuteScalarAsync<int>(sql, cancellationToken: ct); break;
                        case "QueryAsync": await _executor.QueryAsync<int>(sql, cancellationToken: ct); break;
                        case "QuerySingleOrDefaultAsync": await _executor.QuerySingleOrDefaultAsync<int>(sql, cancellationToken: ct); break;
                        case "QueryFirstOrDefaultAsync": await _executor.QueryFirstOrDefaultAsync<int>(sql, cancellationToken: ct); break;
                        default: await _executor.BeginTransactionAsync(ct); break;
                    }
                });
            });

            // Assert
            Assert.Contains($"Async database operation exhausted bounded retry budget. Query: [{expectedQuery}]", log);
            Assert.DoesNotContain("Unknown Query", log);
        }

        #endregion

        public override void Dispose()
        {
            // Clear SQLite pools so it releases any file locks, then delete the temp DB
            SQLiteConnection.ClearAllPools();

            base.Dispose(); // then the retrying recursive delete
        }

        // Row type for Dapper materialization in this class.
        private class TestServiceDto
        {
            public string ServiceName { get; set; } = string.Empty;
            public int Status { get; set; }
        }
    }
}
