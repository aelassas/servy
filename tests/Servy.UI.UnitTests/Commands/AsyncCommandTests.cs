using Servy.Testing;
using Servy.UI.Commands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.UI.UnitTests.Commands
{
    // LogCapture re-initializes the process-wide static Logger, so every class that uses it runs in one collection
    [Collection("StaticLogger")]
    public class AsyncCommandTests
    {
        #region Constructor Tests

        [Fact]
        public void Constructor_NullExecute_ThrowsArgumentNullException()
        {
            // Branch: execute ?? throw new ArgumentNullException

            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>(() => new AsyncCommand(null));
        }

        #endregion

        #region CanExecute Tests

        [Fact]
        public void CanExecute_IdleNoPredicate_ReturnsTrue()
        {
            // Branch: Volatile.Read == 0 && (_canExecute?.Invoke ?? true)

            // Arrange
            var command = new AsyncCommand(_ => Task.CompletedTask);

            // Act
            var result = command.CanExecute(null);

            // Assert
            Assert.True(result);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void CanExecute_WithPredicate_ReturnsPredicateResult(bool predicateResult, bool expected)
        {
            // Branch: Predicate branch of (_canExecute?.Invoke(parameter) ?? true)

            // Arrange
            var command = new AsyncCommand(_ => Task.CompletedTask, _ => predicateResult);

            // Act
            var result = command.CanExecute(null);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public async Task CanExecute_DuringExecution_ReturnsFalse()
        {
            // Branch: Volatile.Read(ref _isExecuting) == 0 (where it is 1)

            // Arrange
            var tcs = new TaskCompletionSource<bool>();
            var command = new AsyncCommand(_ => tcs.Task);

            // Act
            var executionTask = command.ExecuteAsync(null);
            var canExecuteWhileRunning = command.CanExecute(null);

            // Assert (command is currently running)
            Assert.False(canExecuteWhileRunning);

            // Act (second call, after the first one completes)
            tcs.SetResult(true);
            await executionTask;
            var canExecuteWhenIdle = command.CanExecute(null);

            // Assert (command is idle again)
            Assert.True(canExecuteWhenIdle);
        }

        [Fact]
        public void CanExecute_WithAParameter_HandsItToThePredicate()
        {
            // Arrange
            var parameter = new object();
            object seen = null;
            var command = new AsyncCommand(
                _ => Task.CompletedTask,
                p =>
                {
                    seen = p;
                    return true;
                });

            // Act
            command.CanExecute(parameter);

            // Assert
            Assert.Same(parameter, seen);
        }

        #endregion

        #region ExecuteAsync (Logic & Re-entrancy)

        [Fact]
        public async Task ExecuteAsync_PreventsReentrancy()
        {
            // Branch: if (Interlocked.CompareExchange(...) != 0) return;

            // Arrange
            int callCount = 0;
            var tcs = new TaskCompletionSource<bool>();

            var command = new AsyncCommand(async _ =>
            {
                Interlocked.Increment(ref callCount);
                await tcs.Task;
            });

            // Act
            // Trigger first execution
            var task1 = command.ExecuteAsync(null);

            // Attempt to trigger second execution while first is busy
            var task2 = command.ExecuteAsync(null);

            tcs.SetResult(true);
            await Task.WhenAll(task1, task2);

            // Assert
            // The inner logic only ran once
            Assert.Equal(1, callCount);
        }

        [Fact]
        public async Task ExecuteAsync_RespectsPredicate_InsideLock()
        {
            // Branch: if (_canExecute != null && !_canExecute(parameter)) return;

            // Arrange
            bool wasExecuted = false;
            var command = new AsyncCommand(_ => Task.Run(() => wasExecuted = true), _ => false);

            // Act
            await command.ExecuteAsync(null);

            // Assert
            Assert.False(wasExecuted);
        }

        [Fact]
        public async Task ExecuteAsync_RefusedByThePredicate_ReleasesTheReentrancyLatch()
        {
            // Arrange
            bool allowed = false;
            int runs = 0;
            var command = new AsyncCommand(
                _ =>
                {
                    runs++;
                    return Task.CompletedTask;
                },
                _ => allowed);

            // Act
            await command.ExecuteAsync(null); // refused after the latch was taken
            allowed = true;
            var canExecute = command.CanExecute(null);
            await command.ExecuteAsync(null);

            // Assert
            Assert.True(canExecute);
            Assert.Equal(1, runs);
        }

        #endregion

        #region Execute (Async Void & Exceptions)

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Execute_DoesNotThrowWhenInnerTaskFails(bool isCancellation)
        {
            // Branch: catch (Exception ex) in Execute(object parameter)
            // This test ensures the 'async void' entry point does not crash the process.

            // Arrange
            var command = new AsyncCommand(_ => isCancellation
                ? Task.FromCanceled(new CancellationToken(true))
                : throw new Exception("Command Failure"));

            // Act
            var testContext = await ExecuteAndWaitAsync(command);

            // Assert
            // Read under the same lock Post writes the list with.
            lock (testContext.UnhandledExceptions)
            {
                Assert.Empty(testContext.UnhandledExceptions);
            }
        }

        [Fact]
        public async Task Execute_InnerTaskFailsOnNamedCommand_LogsTheCommandName()
        {
            // Branch: the catch arm's _name ?? "<unnamed>" interpolation. The only other named
            // command in this file, in Execute_InnerTaskCancelled_DoesNotLogAFailure, is cancelled
            // and so never logs; without this test the name every production call site passes is
            // never observed.
            const string commandName = "StartSelectedCommand";

            // Arrange
            var command = new AsyncCommand(
                _ => throw new InvalidOperationException("Command Failure"),
                name: commandName);

            // Act
            // LogCapture owns the temporary log directory, the flush before the read and the
            // restore of the static logger's default folder afterwards.
            var log = await LogCapture.RunAsync(async () => { await ExecuteAndWaitAsync(command); });

            // Assert
            Assert.Contains($"AsyncCommand '{commandName}' execution failed.", log);
            Assert.Contains("Command Failure", log);
        }

        [Fact]
        public async Task Execute_InnerTaskFailsOnUnnamedCommand_LogsThePlaceholderName()
        {
            // Arrange
            var command = new AsyncCommand(_ => throw new InvalidOperationException("Command Failure"));

            // Act
            var log = await LogCapture.RunAsync(async () => { await ExecuteAndWaitAsync(command); });

            // Assert
            Assert.Contains("AsyncCommand '<unnamed>' execution failed.", log);
        }

        [Fact]
        public async Task Execute_InnerTaskCancelled_DoesNotLogAFailure()
        {
            // Branch: catch (OperationCanceledException) in Execute(object parameter). Without that arm
            // the cancellation falls into catch (Exception), which also swallows it but logs it at Error
            // (#2094). The cancelled row of Execute_DoesNotThrowWhenInnerTaskFails cannot tell the two apart.

            // Arrange
            var command = new AsyncCommand(
                _ => Task.FromCanceled(new CancellationToken(true)),
                name: "CancelledCommand");

            // Act
            var log = await LogCapture.RunAsync(async () => { await ExecuteAndWaitAsync(command); });

            // Assert
            // Execute_InnerTaskFailsOnNamedCommand_LogsTheCommandName is the positive control: the same
            // capture does contain this text when the delegate faults instead of being cancelled.
            Assert.DoesNotContain("execution failed", log);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ExecuteAsync_InnerTaskFailsOrIsCancelled_ReleasesTheReentrancyLatch(bool isCancellation)
        {
            // Branch: the finally block of ExecuteAsync (Interlocked.Exchange(ref _isExecuting, 0)) on the
            // faulted and cancelled paths. CanExecute_DuringExecution_ReturnsFalse covers a successful run.

            // Arrange
            var command = new AsyncCommand(_ => isCancellation
                ? Task.FromCanceled(new CancellationToken(true))
                : Task.FromException(new InvalidOperationException("Command Failure")));

            // Act
            await Assert.ThrowsAnyAsync<Exception>(() => command.ExecuteAsync(null));

            // Assert
            Assert.True(command.CanExecute(null));
        }

        [Fact]
        public async Task Execute_SuccessfulInnerTask_CompletesWithoutException()
        {
            // Branch: the success path of the try block in Execute(object parameter), the ordinary
            // "the command ran fine" path through the async void entry point. The failure and cancellation
            // tests above end in one of its two catch arms instead.

            // Arrange
            bool wasExecuted = false;
            var command = new AsyncCommand(_ =>
            {
                wasExecuted = true;
                return Task.CompletedTask;
            });

            // Act
            var testContext = await ExecuteAndWaitAsync(command);

            // Assert
            Assert.True(wasExecuted);

            // Read under the same lock Post writes the list with.
            lock (testContext.UnhandledExceptions)
            {
                Assert.Empty(testContext.UnhandledExceptions);
            }

            // The success path must also leave the re-entrancy latch released.
            Assert.True(command.CanExecute(null));
        }

        [Fact]
        public async Task Execute_WithAParameter_HandsItToThePredicateAndTheDelegate()
        {
            // Arrange
            var parameter = new object();
            object seenByPredicate = null;
            object seenByDelegate = null;
            var command = new AsyncCommand(
                p =>
                {
                    seenByDelegate = p;
                    return Task.CompletedTask;
                },
                p =>
                {
                    seenByPredicate = p;
                    return true;
                });

            // Act
            await ExecuteAndWaitAsync(command, parameter);

            // Assert
            Assert.Same(parameter, seenByPredicate);
            Assert.Same(parameter, seenByDelegate);
        }

        #endregion

        [Fact]
        public void RaiseCanExecuteChanged_DoesNotThrow()
        {
            // Arrange
            var command = new AsyncCommand(_ => Task.CompletedTask);

            // Act & Assert
            // Verifies RaiseCanExecuteChanged() is safe to call (does not throw) from a standard thread.
            // CommandManager.InvalidateRequerySuggested is a static WPF call and is not directly verifiable here.
            // Note that off the UI thread the call is a no-op rather than an error; see AsyncCommand.RaiseCanExecuteChanged.
            var exception = Record.Exception(() => command.RaiseCanExecuteChanged());

            Assert.Null(exception);
        }

        #region Helper Classes

        /// <summary>
        /// Runs <see cref="AsyncCommand.Execute"/> under a <see cref="TestSynchronizationContext"/>,
        /// waits (bounded) for the async void operation to finish and restores the previous context.
        /// </summary>
        /// <param name="command">The command to execute.</param>
        /// <param name="parameter">The command parameter, as WPF hands it to <see cref="AsyncCommand.Execute"/>.</param>
        /// <returns>The context the operation ran under, for the caller's own assertions.</returns>
        private static async Task<TestSynchronizationContext> ExecuteAndWaitAsync(AsyncCommand command, object parameter = null)
        {
            var previousContext = SynchronizationContext.Current;
            var testContext = new TestSynchronizationContext();
            try
            {
                SynchronizationContext.SetSynchronizationContext(testContext);

                command.Execute(parameter);

                // Bound the wait: a change that leaves an operation pending must fail the run
                // rather than hang it.
                var completion = testContext.WaitForCompletionAsync();
                var finished = await Task.WhenAny(completion, Task.Delay(TestTimeouts.CiGenerous));
                Assert.True(ReferenceEquals(finished, completion), "The async void operation never completed.");

                return testContext;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }

        /// <summary>
        /// A custom <see cref="SynchronizationContext"/> implementation designed to track
        /// async void operation completions and capture any unhandled exceptions during unit testing.
        /// </summary>
        private class TestSynchronizationContext : SynchronizationContext
        {
            private readonly TaskCompletionSource<bool> _tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _pendingOperations;

            /// <summary>
            /// Gets the collection of unhandled exceptions posted back to this synchronization context.
            /// </summary>
            public List<Exception> UnhandledExceptions { get; } = new List<Exception>();

            /// <summary>
            /// Notifies the context that an asynchronous operation has started.
            /// Increments the pending operation counter.
            /// </summary>
            public override void OperationStarted()
            {
                Interlocked.Increment(ref _pendingOperations);
            }

            /// <summary>
            /// Notifies the context that an asynchronous operation has completed.
            /// Decrements the pending operation counter and completes the completion task when zero.
            /// </summary>
            public override void OperationCompleted()
            {
                if (Interlocked.Decrement(ref _pendingOperations) == 0)
                {
                    _tcs.TrySetResult(true);
                }
            }

            /// <summary>
            /// Dispatches an asynchronous message to the synchronization context.
            /// </summary>
            /// <param name="d">The <see cref="SendOrPostCallback"/> delegate to call.</param>
            /// <param name="state">The object passed to the delegate.</param>
            public override void Post(SendOrPostCallback d, object state)
            {
                // Count the posted callback as pending BEFORE queueing it. AsyncVoidMethodBuilder
                // posts the rethrow and only then reports completion, so without this the counter
                // could reach zero - and the waiter resume - before the callback had run and
                // recorded the exception.
                Interlocked.Increment(ref _pendingOperations);

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    SetSynchronizationContext(this);
                    try
                    {
                        d(state);
                    }
                    catch (Exception ex)
                    {
                        lock (UnhandledExceptions)
                        {
                            UnhandledExceptions.Add(ex);
                        }
                    }
                    finally
                    {
                        OperationCompleted();
                    }
                });
            }

            /// <summary>
            /// Asynchronously waits until all tracked operations posted to this synchronization context have completed.
            /// </summary>
            /// <returns>A <see cref="Task"/> that completes when all tracked operations are finished.</returns>
            public Task WaitForCompletionAsync() => _tcs.Task;
        }

        #endregion
    }
}
