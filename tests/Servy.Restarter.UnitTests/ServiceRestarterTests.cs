using Moq;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Services;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using Xunit;

namespace Servy.Restarter.UnitTests
{
    public class ServiceRestarterTests
    {
        private readonly Mock<IServiceControllerWrapper> _mockController;
        private readonly Mock<IServyLogger> _mockLogger;
        private readonly ServiceRestarter _restarter;
        private readonly ServiceRestarter _restarterWithLogger;

        public ServiceRestarterTests()
        {
            _mockController = new Mock<IServiceControllerWrapper>();
            _mockLogger = new Mock<IServyLogger>();
            // Inject factory returning the mock controller
            _restarter = new ServiceRestarter(name => _mockController.Object);
            _restarterWithLogger = new ServiceRestarter(name => _mockController.Object, _mockLogger.Object);
        }

        #region Factory Initialization Tests

        [Fact]
        public void Constructor_NullFactory_InstallsWorkingDefaultFactory()
        {
            // Arrange
            var defaultRestarter = new ServiceRestarter(null);

            // Act
            // Passing an empty string or null forces the default factory lambda to execute
            // and immediately throw an ArgumentException from the real ServiceController constructor stack.
            var ex = Record.Exception(() =>
                defaultRestarter.RestartService(string.Empty, TimeSpan.FromMilliseconds(1)));

            // Assert
            // The exception must be a native parameter validation error rather than a NullReferenceException,
            // which confirms that the internal fallback factory is installed and functional.
            Assert.NotNull(ex);
            Assert.IsNotType<NullReferenceException>(ex);
            Assert.IsAssignableFrom<ArgumentException>(ex);
        }

        #endregion

        #region Phase 1: Settle / Initial Pending Loops

        [Fact]
        public void RestartService_InitialStateIsPending_LoopsAndSettles()
        {
            // Arrange
            // We simulate a real state machine tracking variable
            var currentStatus = ServiceControllerStatus.StopPending;

            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            // When Refresh is called, we simulate the SCM advancing the state from StopPending to Stopped
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (currentStatus == ServiceControllerStatus.StopPending)
                {
                    currentStatus = ServiceControllerStatus.Stopped;
                }
            });

            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                currentStatus = ServiceControllerStatus.Running;
            });

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);

            // 1. First Refresh happens inside the while loop to move from StopPending -> Stopped
            // 2. Second Refresh happens explicitly right before the Start phase check
            _mockController.Verify(c => c.Refresh(), Times.Exactly(2));

            // Ensure it skipped the stop command because the settle loop left it in a 'Stopped' state
            _mockController.Verify(c => c.Stop(), Times.Never);

            // Ensure it successfully proceeded to issue the start command
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartService_WaitForStoppedTimesOut_WrapsInSystemTimeoutException()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)  // Settle phase check bypass
                .Returns(ServiceControllerStatus.Running); // Stop phase conditional trigger

            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Throws<System.ServiceProcess.TimeoutException>();

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            Assert.Contains("did not reach Stopped within", ex.Message);
            Assert.IsType<System.ServiceProcess.TimeoutException>(ex.InnerException);
            _mockController.Verify(c => c.Stop(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(ServiceControllerStatus.StartPending)]
        [InlineData(ServiceControllerStatus.StopPending)]
        [InlineData(ServiceControllerStatus.ContinuePending)]
        [InlineData(ServiceControllerStatus.PausePending)]
        public void RestartService_StuckInPendingState_ThrowsTimeoutException(ServiceControllerStatus pendingState)
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(pendingState);

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterStuckInPendingStateTimeout));

            Assert.Contains($"stuck in {pendingState} state", ex.Message);

            // Ensure controller is cleanly disposed of even if the service is stuck in a pending block lifecycle phase
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region Phase 2: Stop Step Boundaries

        [Fact]
        public void RestartService_StopIssuedButNoTimeToAwaitStopped_ThrowsTimeoutException()
        {
            // Arrange
            const string serviceName = "MyService";
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)  // Step 1: Passes pending check
                .Returns(ServiceControllerStatus.Running); // Step 2: Enters Stop block

            // Act & Assert
            // Force remaining time to evaluate to <= 0 immediately inside the phase execution by using zero timeout
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService(serviceName, TimeSpan.Zero));

            Assert.Contains($"Timeout expired before the wait for service '{serviceName}' to reach Stopped could begin.", ex.Message);
            _mockController.Verify(c => c.Stop(), Times.Once); // Stop is issued before the time check

            // Verify context handle cleanup rules execute on immediate stop timeouts
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartService_StopSucceedsAndWaitForStoppedSucceeds_ProceedsToStartPhase()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)   // Settle phase check bypass (not pending)
                .Returns(ServiceControllerStatus.Running)   // Stop-phase entry check (not yet Stopped)
                .Returns(ServiceControllerStatus.Stopped);  // Start-phase check after Refresh (not Running -> proceeds to Start)

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            // Stop() and WaitForStatus(Stopped, ...) both return normally, so the stop phase completes
            // and execution proceeds to the start phase instead of a timeout or transitional-error branch.
            Assert.Equal(RestartResult.Restarted, result);
            _mockController.Verify(c => c.Stop(), Times.Once);
            _mockController.Verify(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()), Times.Once);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StopThrowsTransitionalException_HandlesTransitionalErrorToStopped(bool throwInvalidOperation)
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)        // Step 1: Passes initial pending check
                .Returns(ServiceControllerStatus.Running)        // Step 2: Enters Stop block
                .Returns(ServiceControllerStatus.StopPending)    // HandleTransitionalError: First Refresh check (skips Stop() because pending)
                .Returns(ServiceControllerStatus.Stopped);       // HandleTransitionalError: Reached target status

            // First call to Stop() in Stop phase throws to enter HandleTransitionalError. Both arms of the
            // command-site filter are exercised: the SCM raises Win32Exception (ERROR_SERVICE_CANNOT_ACCEPT_CTRL)
            // as readily as InvalidOperationException when the control request lands mid-transition.
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.Setup(c => c.Stop()).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockController.Verify(c => c.Stop(), Times.Once); // Called once in primary Stop phase; skipped in HandleTransitionalError due to StopPending
            _mockController.Verify(c => c.Start(), Times.Once); // Continues cleanly to start phase
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(Errors.ERROR_SERVICE_ALREADY_RUNNING)]
        [InlineData(Errors.ERROR_SERVICE_NOT_ACTIVE)]
        public void RestartService_StopThrowsOtherTransitionalScmCode_HandlesTransitionalErrorToStopped(int scmErrorCode)
        {
            // Arrange
            // IsTransitional treats ERROR_SERVICE_ALREADY_RUNNING and ERROR_SERVICE_NOT_ACTIVE as
            // retryable exactly like ERROR_SERVICE_CANNOT_ACCEPT_CTRL, but only the latter is driven
            // by the sibling test above, so narrowing the other two arms would go unnoticed.
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)        // Step 1: Passes initial pending check
                .Returns(ServiceControllerStatus.Running)        // Step 2: Enters Stop block
                .Returns(ServiceControllerStatus.StopPending)    // HandleTransitionalError: First Refresh check (skips Stop() because pending)
                .Returns(ServiceControllerStatus.Stopped);       // HandleTransitionalError: Reached target status

            _mockController.Setup(c => c.Stop()).Throws(new Win32Exception(scmErrorCode));

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockController.Verify(c => c.Stop(), Times.Once); // Called once in primary Stop phase; skipped in HandleTransitionalError due to StopPending
            _mockController.Verify(c => c.Start(), Times.Once); // Continues cleanly to start phase
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region Phase 3: Start Step Boundaries

        [Fact]
        public void RestartService_WaitForRunningTimesOut_WrapsInSystemTimeoutException()
        {
            // Arrange
            // Stopped until Start is issued, then StartPending for the rest of the budget
            var currentStatus = ServiceControllerStatus.Stopped;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);
            _mockController.Setup(c => c.Start()).Callback(() => currentStatus = ServiceControllerStatus.StartPending);

            // Each wait slice runs out, as the real WaitForStatus does
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            Assert.Contains("did not reach Running within", ex.Message);
            Assert.IsType<System.ServiceProcess.TimeoutException>(ex.InnerException);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartService_TimeoutExpiresAfterStartIssued_ThrowsTimeoutException()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)  // Step 1 check
                .Returns(ServiceControllerStatus.Stopped)  // Step 2 check (skips stop block)
                .Returns(ServiceControllerStatus.Stopped); // Step 3 pre-start validation check

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TimeSpan.Zero));

            Assert.Contains("Timeout expired before the wait for service", ex.Message);
            _mockController.Verify(c => c.Start(), Times.Once);

            // Ensure start timeouts pass the object disposal verification check
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StartThrowsTransitionalException_HandlesTransitionalErrorToRunning(bool throwInvalidOperation)
        {
            // Arrange
            var currentStatus = ServiceControllerStatus.Stopped;
            var startCallCount = 0;

            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;

                // 1. First call to Start() throws the transitional error block. Both arms of the
                // command-site filter are exercised: the SCM raises Win32Exception as readily as
                // InvalidOperationException when the control request lands mid-transition.
                if (startCallCount == 1)
                {
                    if (throwInvalidOperation)
                    {
                        throw new InvalidOperationException("Service is in a transitional lock state.", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));
                    }

                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }

                // 2. Second call to Start() happens inside HandleTransitionalError
                // and transitions the mock to a pending state.
                if (startCallCount == 2)
                {
                    currentStatus = ServiceControllerStatus.StartPending;
                }
            });

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);

            // Verifies the structural recovery path:
            // Call 1: Outer block (Throws Exception)
            // Call 2: Inner HandleTransitionalError block (Succeeds)
            _mockController.Verify(c => c.Start(), Times.Exactly(2));

            // Verifies that HandleTransitionalError issues the final wait command
            // to block until the transition to Running completes fully.
            _mockController.Verify(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()), Times.Once);

            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartService_ServiceStopsDuringStart_ThrowsWithoutWaitingOutTheTimeout()
        {
            // Arrange
            // The service accepts Start and reports StartPending, then fails during its start:
            // the first wait slice runs out and the next refresh finds it Stopped.
            var currentStatus = ServiceControllerStatus.Stopped;
            var started = false;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                started = true;
                currentStatus = ServiceControllerStatus.StartPending;
            });
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (started) currentStatus = ServiceControllerStatus.Stopped;
            });
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            // The failed start ends the wait after one slice instead of the whole budget, and its
            // InvalidOperationException carries no SCM error code, so the start-phase filter rethrows it.
            var failure = Assert.IsType<InvalidOperationException>(ex);
            Assert.Contains("stopped during its start", failure.Message);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()), Times.Once);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("stopped during its start")), It.IsAny<Exception>()), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void HandleTransitionalError_ServiceStopsDuringReissuedStart_ThrowsWithoutWaitingOutTheTimeout()
        {
            // Arrange
            // The primary Start fails transitionally, which routes execution into the recovery loop. The
            // re-issued Start is accepted and reports StartPending, then the service fails during its start:
            // the first wait slice runs out and the next refresh finds it Stopped.
            var currentStatus = ServiceControllerStatus.Stopped;
            var startCallCount = 0;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;
                if (startCallCount == 1)
                {
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }

                currentStatus = ServiceControllerStatus.StartPending;
            });
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (startCallCount > 1) currentStatus = ServiceControllerStatus.Stopped;
            });
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            // The failed start ends the recovery wait after one slice, and the recovery loop's filter
            // rethrows the InvalidOperationException instead of polling until the budget expires.
            var failure = Assert.IsType<InvalidOperationException>(ex);
            Assert.Contains("stopped during its start", failure.Message);
            _mockController.Verify(c => c.Start(), Times.Exactly(2));
            _mockController.Verify(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()), Times.Once);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("stopped during its start")), It.IsAny<Exception>()), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region Internal: HandleTransitionalError Deep Exceptions Loops

        [Fact]
        public void HandleTransitionalError_TargetReachedOnFirstRefresh_ReturnsEarly()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)  // 1. Settle loop sanity check
                .Returns(ServiceControllerStatus.Stopped)  // 2. Stop-phase completion check
                .Returns(ServiceControllerStatus.Stopped)  // 3. Pre-Start execution entry check
                .Returns(ServiceControllerStatus.Running); // 4. HandleTransitionalError: First dynamic loop refresh evaluates true

            // Trigger an initial transitional error state to bounce execution into the handler
            _mockController.Setup(c => c.Start()).Throws(new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)));

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);

            // Verify that only the single, outer lifecycle start command was issued.
            // If an off-by-one status check failure happens, the handler loop will execute a secondary retry pass.
            _mockController.Verify(c => c.Start(), Times.Once,
                "The transitional error loop executed a secondary retry loop pass instead of exiting early on the first successful refresh status validation.");

            // Verify the sequence consumes exactly 2 structural refresh calls (1 during the start attempt phase, 1 inside the handler)
            _mockController.Verify(c => c.Refresh(), Times.Exactly(2),
                "The internal refresh orchestration layout does not align with the single-iteration early-return pattern profile.");

            _mockController.Verify(c => c.WaitForStatus(It.IsAny<ServiceControllerStatus>(), It.IsAny<TimeSpan>()), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        /// <summary>
        /// Verifies that the timeout of the recovery loop names the wait, and not a refused command, when the SCM accepted
        /// the recovery <c>Stop</c> and the service did not stop before the budget expired (issue #8618).
        /// </summary>
        [Fact]
        public void HandleTransitionalError_AcceptedStopWaitTimesOut_DoesNotSayTheCommandWasRefused()
        {
            // Arrange
            var stopCallCount = 0;
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopCallCount++;
                if (stopCallCount == 1)
                {
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }
            });
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, budget) =>
                {
                    // Outlast the budget a little, so a timer that wakes early cannot leave room for another pass.
                    Thread.Sleep(budget + TimeSpan.FromMilliseconds(50));
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterMidLoopExpiryBudget));

            // Assert
            Assert.Equal(2, stopCallCount);
            Assert.DoesNotContain("did not accept a recovery command", ex.Message);
            Assert.Contains("the wait for Stopped ran out with the budget; the transition may still complete.", ex.Message);
            Assert.IsType<System.ServiceProcess.TimeoutException>(ex.InnerException);
        }

        [Fact]
        public void HandleTransitionalError_RemainingTimeExpiresInsideLoop_ThrowsTimeoutException()
        {
            // Arrange
            bool hasSlept = false;
            int stopCallCount = 0;

            // 1. Return Running for all status checks so it doesn't hit targetStatus prematurely
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            // 2. Stop() throws InvalidOperationException on the 1st call to force entry into HandleTransitionalError.
            // On subsequent calls inside HandleTransitionalError, it also throws so execution stays in the loop.
            var transitional = new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));
            _mockController.Setup(c => c.Stop()).Callback(() => stopCallCount++).Throws(transitional);

            // 3. Refresh() burns the budget ONCE after HandleTransitionalError has been entered (stopCallCount > 0)
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (stopCallCount > 0 && !hasSlept)
                {
                    Thread.Sleep(TestTimeouts.ServiceRestarterMidLoopExpiryBurn);
                    hasSlept = true;
                }
            });

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterMidLoopExpiryBudget));

            // Assert
            Assert.True(hasSlept, "The handler loop body was never reached; the budget expired before entry.");

            // The loop-exhaustion exit, pinned to its own wording: every command was refused,
            // so no recovery command was ever accepted. The in-try expiry exit the sibling
            // TimeExpiresAfterPendingCheckSucceeds test covers cannot satisfy this assertion.
            Assert.Contains("failed to reach Stopped within the timeout period; the SCM did not accept a recovery command before the budget expired.", ex.Message);

            // The last transitional error is the only place the SCM's own reason survives.
            Assert.Same(transitional, ex.InnerException);

            _mockController.Verify(c => c.Refresh(), Times.AtLeastOnce(),
                "The transitional error loop condition was short-circuited; code execution failed to traverse internal mid-loop monitoring steps.");

            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void HandleTransitionalError_BudgetExpiresBeforeTheWaitOnALaterPass_AttachesTheLastTransitionalError()
        {
            // Arrange
            var waitTimeout = new System.ServiceProcess.TimeoutException("Still stopping.");
            var stopCallCount = 0;

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopCallCount++;
                if (stopCallCount == 1)
                {
                    // Primary stop phase: route execution into the recovery loop.
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }

                if (stopCallCount == 3)
                {
                    // Second recovery pass: use up the budget before the pre-wait check.
                    Thread.Sleep(TestTimeouts.ServiceRestarterMidLoopExpiryBurn);
                }
            });

            // First recovery pass: the wait itself times out, which the loop records and retries.
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Throws(waitTimeout);

            // Act
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterLaterPassExpiryBudget));

            // Assert
            Assert.Equal(3, stopCallCount);

            // The in-try expiry exit, reached on a pass after a failed one: the first pass's
            // wait timeout is the last transitional error and must ride along.
            Assert.Contains("the transition may still complete", ex.Message);
            Assert.Same(waitTimeout, ex.InnerException);
        }

        [Fact]
        public void HandleTransitionalError_TimeExpiresAfterPendingCheckSucceeds_ThrowsBeforeWaitForStatus()
        {
            // Arrange
            bool stopThrown = false;
            bool hasSlept = false;

            // The status is Running until the primary Stop command is issued, so the settle phase and
            // the stop-phase entry check both pass, and StopPending afterwards, so the handler loop
            // takes the pending branch that re-issues nothing and therefore never throws. That
            // isolates the "time ran out right after the pending check, before WaitForStatus" exit
            // from the exception-driven one the sibling RemainingTimeExpiresInsideLoop test covers.
            var status = ServiceControllerStatus.Running;
            _mockController.Setup(c => c.Status).Returns(() => status);

            // Stop() throws to route execution into HandleTransitionalError, and flips the status to
            // pending on its way out.
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopThrown = true;
                status = ServiceControllerStatus.StopPending;
            }).Throws(new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)));

            // Burn the whole remaining budget on the first Refresh() inside the handler loop.
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (stopThrown && !hasSlept)
                {
                    Thread.Sleep(TestTimeouts.ServiceRestarterMidLoopExpiryBurn);
                    hasSlept = true;
                }
            });

            // Act & Assert
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterMidLoopExpiryBudget));

            // Assert
            Assert.True(hasSlept, "The handler loop body was never reached; the budget expired before entry.");

            // The in-try expiry exit, pinned to its own wording: the service is mid-transition and the
            // budget ran out before WaitForStatus could be entered. The loop-exhaustion exit the sibling
            // RemainingTimeExpiresInsideLoop test covers cannot satisfy this assertion.
            Assert.Contains("failed to reach Stopped within the timeout period. The service is in transition and the budget expired before the wait could begin; the transition may still complete.", ex.Message);

            // The throw happens right after the pending check, so the wait is never entered - neither
            // here nor in the primary stop phase, which Stop() left before reaching it.
            _mockController.Verify(c => c.WaitForStatus(It.IsAny<ServiceControllerStatus>(), It.IsAny<TimeSpan>()), Times.Never);

            // Only the primary Stop is issued: the recovery poll takes the pending branch, which
            // deliberately does not re-issue the command.
            _mockController.Verify(c => c.Stop(), Times.Once);

            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void HandleTransitionalError_WaitForStatusTimesOutInsideLoop_RetriesUntilTargetIsReached()
        {
            // Arrange
            // The handler's catch filter lists System.ServiceProcess.TimeoutException next to
            // InvalidOperationException and Win32Exception. Here WaitForStatus throws inside the handler,
            // which only that term catches: without it a wait timeout inside the handler propagates as a
            // raw ServiceProcess.TimeoutException instead of being retried until the budget expires.
            var currentStatus = ServiceControllerStatus.Running;
            var stopCallCount = 0;
            var stoppedWaitCount = 0;

            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopCallCount++;

                // 1. The primary Stop phase fails, bouncing execution into the handler.
                if (stopCallCount == 1)
                {
                    throw new InvalidOperationException("Service is in a transitional lock state.", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));
                }

                // 2. The handler re-issues Stop successfully and then waits.
            });

            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Callback(() =>
                {
                    stoppedWaitCount++;

                    // The SCM completes the stop but the wait itself expires first, which is the
                    // only way into the handler's ServiceProcess.TimeoutException arm.
                    currentStatus = ServiceControllerStatus.Stopped;

                    if (stoppedWaitCount == 1)
                    {
                        throw new System.ServiceProcess.TimeoutException();
                    }
                });

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterHandleTransitionalErrorTimeout);

            // Assert
            // Recovery continued instead of the raw ServiceProcess.TimeoutException escaping RestartService:
            // the next handler iteration observed Stopped and the start phase completed the restart.
            Assert.Equal(RestartResult.Restarted, result);
            Assert.Equal(1, stoppedWaitCount);
            Assert.Equal(2, stopCallCount);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region Disappearance Guard Tests

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StatusThrowsInSettleLoop_ReturnsServiceNotFoundWithoutStopOrStart(bool throwInvalidOperation)
        {
            // Arrange
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.Setup(c => c.Status).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StatusThrowsMarkedForDeleteInSettleLoop_ReturnsServiceNotFoundWithoutStopOrStart(bool throwInvalidOperation)
        {
            // Arrange
            // IsGone accepts ERROR_SERVICE_MARKED_FOR_DELETE alongside ERROR_SERVICE_DOES_NOT_EXIST,
            // but every other disappearance test drives it with ERROR_SERVICE_DOES_NOT_EXIST only.
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service marked for delete", new Win32Exception(Errors.ERROR_SERVICE_MARKED_FOR_DELETE))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_MARKED_FOR_DELETE);

            _mockController.Setup(c => c.Status).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StatusThrowsNonGoneInSettleLoop_PropagatesException(bool throwInvalidOperation)
        {
            // Arrange
            // ERROR_SERVICE_CANNOT_ACCEPT_CTRL is transitional, not "gone", so the settle-phase
            // status catch must rethrow instead of reporting the service as uninstalled.
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service busy", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.Setup(c => c.Status).Throws(exceptionToThrow);

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            // The original instance must surface unwrapped, which is what the bare rethrow guarantees.
            Assert.Same(exceptionToThrow, thrown);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RefreshThrowsInSettleLoop_ReturnsServiceNotFoundWithoutStopOrStart(bool throwInvalidOperation)
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StopPending);

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.Setup(c => c.Refresh()).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RefreshThrowsNonGoneInSettleLoop_PropagatesException(bool throwInvalidOperation)
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StopPending);

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service busy", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.Setup(c => c.Refresh()).Throws(exceptionToThrow);

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.Same(exceptionToThrow, thrown);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StatusThrowsAtStopEntry_ReturnsServiceNotFoundWithoutStopOrStart(bool throwInvalidOperation)
        {
            // Arrange
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running) // Settle loop check (not pending)
                .Throws(exceptionToThrow); // Stop-entry status check

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StatusThrowsNonGoneAtStopEntry_PropagatesException(bool throwInvalidOperation)
        {
            // Arrange
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service busy", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running) // Settle loop check (not pending)
                .Throws(exceptionToThrow); // Stop-entry status check

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.Same(exceptionToThrow, thrown);
            _mockController.Verify(c => c.Stop(), Times.Never);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RefreshThrowsInStartPhase_ReturnsServiceNotFoundWithoutStartCommand(bool throwInvalidOperation)
        {
            // Arrange
            // We bypass the Settle loop by returning Stopped instantly, which also skips the Stop phase.
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)  // Settle loop entry
                .Returns(ServiceControllerStatus.Stopped); // Stop phase skip-check

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.Setup(c => c.Refresh()).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RefreshThrowsNonGoneInStartPhase_PropagatesException(bool throwInvalidOperation)
        {
            // Arrange
            // We bypass the Settle loop by returning Stopped instantly, which also skips the Stop phase.
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)  // Settle loop entry
                .Returns(ServiceControllerStatus.Stopped); // Stop phase skip-check

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service busy", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.Setup(c => c.Refresh()).Throws(exceptionToThrow);

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.Same(exceptionToThrow, thrown);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_HandleTransitionalErrorReProbeThrows_ReturnsServiceNotFoundImmediately(bool throwInvalidOperation)
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)  // Step 1 check
                .Returns(ServiceControllerStatus.Running); // Step 2 check

            _mockController.Setup(c => c.Stop()).Throws(new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)));

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            // Recovery poll 1's Refresh throws a transitional error, so the catch block falls past
            // the outer IsGone check and reaches the re-probe; the re-probe's own Refresh then
            // throws the "gone" error, which is the branch this test exists to pin.
            _mockController.SetupSequence(c => c.Refresh())
                .Throws(new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)))
                .Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_HandleTransitionalErrorReProbeThrowsNonGone_ContinuesLoopAndRestarts(bool throwInvalidOperation)
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)  // Settle loop check
                .Returns(ServiceControllerStatus.Running)  // Stop-entry check, so the Stop command is issued
                .Returns(ServiceControllerStatus.Stopped)  // Recovery poll 2: target state reached
                .Returns(ServiceControllerStatus.Stopped); // Start-phase check: not Running yet

            _mockController.Setup(c => c.Stop()).Throws(
                new InvalidOperationException("Transitional", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)));

            var probeException = throwInvalidOperation
                ? new InvalidOperationException("Service busy", new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);

            _mockController.SetupSequence(c => c.Refresh())
                .Throws(probeException) // Recovery poll 1: drives the transitional catch
                .Throws(probeException) // Re-probe inside that catch: not gone, so the loop must go on
                .Pass()                  // Recovery poll 2
                .Pass();                 // Start-phase refresh

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            // Falling through the re-probe catch, instead of returning ServiceNotFound, is what lets the
            // recovery loop sleep, poll again, observe the target state and complete the restart.
            Assert.Equal(RestartResult.Restarted, result);
            _mockController.Verify(c => c.Refresh(), Times.Exactly(4));
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartService_AlreadyRunningAtStartPhase_DoesNotIssueStart()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)   // Settle loop check
                .Returns(ServiceControllerStatus.Stopped)   // Stop phase check (skips stop command)
                .Returns(ServiceControllerStatus.Running);   // Pre-start phase status check

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StopReportsServiceGone_ReturnsServiceNotFoundWithoutStart(bool throwInvalidOperation)
        {
            // Arrange
            // The Stop command itself reporting the service as uninstalled (a "gone" error from the
            // command-site catch) must return ServiceNotFound rather than propagate.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.Setup(c => c.Stop()).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Stop(), Times.Once);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StopRefusedPermanently_PropagatesExceptionWithoutRecoveryOrStart(bool throwInvalidOperation)
        {
            // Arrange
            // Closed #6505: a permanent SCM refusal (access denied, a disabled service, a logon failure)
            // used to be retried as a pending transition for the whole budget and surfaced as a
            // TimeoutException with no cause. The stop-phase rethrow is what keeps the real error visible.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            var refusal = new Win32Exception(Errors.ERROR_ACCESS_DENIED);
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Access denied", refusal)
                : (Exception)refusal;

            _mockController.Setup(c => c.Stop()).Throws(exceptionToThrow);

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            // The original instance must surface unwrapped, which is what the bare rethrow guarantees.
            Assert.Same(exceptionToThrow, thrown);
            Assert.IsNotType<System.TimeoutException>(thrown);
            // Times.Once is the assertion that pins the rethrow itself: without it the refusal reaches
            // the recovery loop, which re-issues Stop() on the next poll.
            _mockController.Verify(c => c.Stop(), Times.Once);
            _mockController.Verify(c => c.Start(), Times.Never);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StartReportsServiceGone_ReturnsServiceNotFound(bool throwInvalidOperation)
        {
            // Arrange
            // Stopped throughout skips the stop phase and takes the start-phase pre-check past Running,
            // so the Start command is the first thing that can fail.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.Setup(c => c.Start()).Throws(exceptionToThrow);

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_StartRefusedPermanently_PropagatesExceptionWithoutRecovery(bool throwInvalidOperation)
        {
            // Arrange
            // The start-phase half of closed #6505, with the same consequence if the rethrow is lost.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            var refusal = new Win32Exception(Errors.ERROR_ACCESS_DENIED);
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Access denied", refusal)
                : (Exception)refusal;

            _mockController.Setup(c => c.Start()).Throws(exceptionToThrow);

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.Same(exceptionToThrow, thrown);
            Assert.IsNotType<System.TimeoutException>(thrown);
            // Without the rethrow the refusal enters recovery, which re-issues Start() on the next poll.
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RecoveryPollReportsServiceGone_ReturnsServiceNotFoundFromStartPhase(bool throwInvalidOperation)
        {
            // Arrange
            // A transitional Start failure enters recovery; the recovery poll's own status read then
            // reports the service gone, so HandleTransitionalError hands ServiceNotFound back to the
            // start-phase catch, which must return it.
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Service missing", new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST))
                : (Exception)new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)  // Settle loop check: stable
                .Returns(ServiceControllerStatus.Stopped)  // Stop-phase entry check: nothing to stop
                .Returns(ServiceControllerStatus.Stopped)  // Start-phase pre-check: not Running
                .Throws(exceptionToThrow);                 // Recovery poll 1: the service is gone

            _mockController.Setup(c => c.Start()).Throws(new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));

            // Act
            var result = _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            // ServiceNotFound rather than Restarted: the start-phase catch must return what the
            // recovery reported instead of falling through to its own success result.
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        [Theory]
        [InlineData(true)]  // Test InvalidOperationException path
        [InlineData(false)] // Test Win32Exception path
        public void RestartService_RecoveryPollRefusedPermanently_PropagatesException(bool throwInvalidOperation)
        {
            // Arrange
            // The recovery-loop half of closed #6505: a permanent refusal raised by the poll itself
            // must leave the loop at once instead of being polled to the end of the budget.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            var refusal = new Win32Exception(Errors.ERROR_ACCESS_DENIED);
            var exceptionToThrow = throwInvalidOperation
                ? new InvalidOperationException("Access denied", refusal)
                : (Exception)refusal;

            _mockController.SetupSequence(c => c.Refresh())
                .Pass()                    // Start-phase refresh
                .Throws(exceptionToThrow); // Recovery poll 1: permanently refused

            _mockController.Setup(c => c.Start()).Throws(new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));

            // Act
            var thrown = Record.Exception(() =>
                _restarter.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.Same(exceptionToThrow, thrown);
            Assert.IsNotType<System.TimeoutException>(thrown);
            // Without the rethrow the loop treats the refusal as a transition and re-issues Start().
            _mockController.Verify(c => c.Start(), Times.Once);
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region Logger Telemetry Coverage Tests

        [Fact]
        public void RestartService_WithLogger_LogsFullSuccessfulLifecycle()
        {
            // Arrange
            var currentStatus = ServiceControllerStatus.StartPending;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (currentStatus == ServiceControllerStatus.StartPending)
                {
                    currentStatus = ServiceControllerStatus.Running;
                }
            });

            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                currentStatus = ServiceControllerStatus.Stopped;
            });

            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                currentStatus = ServiceControllerStatus.Running;
            });

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);

            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("is currently in pending state")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Issuing Stop command")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("successfully reached Stopped state")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Issuing Start command")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("successfully reached Running state")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_LogsAlreadyStoppedAndAlreadyRunning()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Running);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);

            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("is already Stopped; skipping stop phase")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Info(It.Is<string>(s => s.Contains("is already Running; no start required")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_SettlePhaseStatusReadFails_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            var gone = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.Setup(c => c.Status).Throws(gone);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Settle-phase status read failed")), gone), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_SettlePhaseRefreshFails_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            var gone = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);
            _mockController.Setup(c => c.Refresh()).Throws(gone);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Settle-phase controller refresh failed")), gone), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_SettlePhaseStuckPending_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);

            // Act
            var ex = Record.Exception(() =>
                _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterStuckInPendingStateTimeout));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("Timeout expired while waiting for service")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StopPhaseEntryStatusFails_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            var gone = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)
                .Throws(gone);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Stop-phase entry status check failed")), gone), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StopCommandReportsServiceGone_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            var goneEx = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.Setup(c => c.Stop()).Throws(goneEx);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Stop command failed for 'MyService'; treating as uninstalled.")), goneEx), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StopIssuedWithNoBudgetRemaining_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Running);

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TimeSpan.Zero));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("Timeout expired before wait could begin for service")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StopWaitForStatusTimesOut_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Running);
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Throws<System.ServiceProcess.TimeoutException>();

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("failed to reach Stopped state within")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StartPhaseInitialRefreshFails_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped);
            var gone = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.Setup(c => c.Refresh()).Throws(gone);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Start-phase initial status check failed")), gone), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StartCommandReportsServiceGone_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            var goneEx = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.Setup(c => c.Start()).Throws(goneEx);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Start command failed for 'MyService'; treating as uninstalled.")), goneEx), Times.Once);
        }


        [Fact]
        public void RestartService_WithLogger_StartIssuedWithNoBudgetRemaining_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped);

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TimeSpan.Zero));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("Timeout expired before wait could begin for service") && s.Contains("Running state")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_StartWaitForStatusTimesOut_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            // Stopped until Start is issued, then StartPending for the rest of the budget
            var currentStatus = ServiceControllerStatus.Stopped;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);
            _mockController.Setup(c => c.Start()).Callback(() => currentStatus = ServiceControllerStatus.StartPending);

            // Each wait slice runs out, as the real WaitForStatus does
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("failed to reach Running state within")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_DirectStopFails_LogsWarnAndEntersTransitionalRecoveryLoop()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped);

            var stopRefused = new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
            _mockController.Setup(c => c.Stop()).Throws(stopRefused);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Direct Stop operation failed")), stopRefused), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Entering transitional recovery loop")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Re-issuing Stop command")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("reached target state")), It.IsAny<Exception>()), Times.AtLeastOnce());
        }

        [Fact]
        public void RestartService_WithLogger_DirectStartFails_LogsWarnAndEntersTransitionalRecoveryLoop()
        {
            // Arrange
            var currentStatus = ServiceControllerStatus.Stopped;
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            var startRefused = new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
            var startCallCount = 0;
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;
                if (startCallCount == 1)
                {
                    throw startRefused;
                }
            });

            // Transition to Running on Refresh inside HandleTransitionalError after the initial Start attempt
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (startCallCount > 0)
                {
                    currentStatus = ServiceControllerStatus.Running;
                }
            });

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Direct Start operation failed")), startRefused), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Entering transitional recovery loop")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_RecoveryPollReportsServiceGone_LogsWarnAndReturnsServiceNotFound()
        {
            // Arrange
            var goneEx = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped)
                .Returns(ServiceControllerStatus.Stopped)
                .Throws(goneEx);

            _mockController.Setup(c => c.Start()).Throws(new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Recovery poll failed for service 'MyService' while targeting 'Running'; treating as uninstalled.")), goneEx), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_TransitionalPollThrowsAndProbeFails_LogsBothWarnsAndReturnsServiceNotFound()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)
                .Returns(ServiceControllerStatus.Running);

            _mockController.Setup(c => c.Stop()).Throws(new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));

            var pollEx = new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
            var probeEx = new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
            _mockController.SetupSequence(c => c.Refresh())
                .Throws(pollEx)
                .Throws(probeEx);

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.ServiceNotFound, result);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Transitional error poll encountered exception")), pollEx), Times.Once);
            _mockLogger.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Post-exception status probe failed")), probeEx), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_TransitionalRecoveryExhaustsBudget_LogsErrorAndThrowsTimeout()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockController.Setup(c => c.Stop()).Throws(new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL));

            // Act
            var ex = Record.Exception(() => _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterMidLoopExpiryBudget));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("Transitional recovery loop exhausted full timeout")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_LogsRecoveryLoopPendingWaitAndStartReissue()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped)        // settle phase: already stable
                .Returns(ServiceControllerStatus.Stopped)        // stop-phase entry: nothing to stop
                .Returns(ServiceControllerStatus.Stopped)        // start-phase check: not Running yet
                .Returns(ServiceControllerStatus.StopPending)    // recovery poll 1: still stopping, so Start was refused
                .Returns(ServiceControllerStatus.Stopped)        // post-exception re-probe: still installed
                .Returns(ServiceControllerStatus.Stopped);       // recovery poll 2: stable, accepts Start again

            var startCallCount = 0;
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;
                if (startCallCount == 1)
                {
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }
            });

            var waitCallCount = 0;
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback(() =>
                {
                    waitCallCount++;
                    if (waitCallCount == 1)
                    {
                        throw new System.ServiceProcess.TimeoutException("Still transitioning.");
                    }
                });

            // Act
            var result = _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterRestartTimeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("is currently in pending state") && s.Contains("waiting for transition to complete")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Re-issuing Start command")), It.IsAny<Exception>()), Times.Once);
            _mockLogger.Verify(l => l.Debug(It.Is<string>(s => s.Contains("reached target state") && s.Contains("after waiting")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartService_WithLogger_LogsAnErrorWhenTheRecoveryBudgetExpiresBeforeTheWait()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            var stopCallCount = 0;
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopCallCount++;
                if (stopCallCount == 1)
                {
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }

                // Burn the whole recovery budget inside the poll, so the pre-wait check fails.
                Thread.Sleep(TestTimeouts.ServiceRestarterMidLoopExpiryBurn);
            });

            // Act
            var ex = Assert.Throws<System.TimeoutException>(() =>
                _restarterWithLogger.RestartService("MyService", TestTimeouts.ServiceRestarterMidLoopExpiryBudget));

            // Assert
            Assert.Contains("the transition may still complete", ex.Message);
            _mockLogger.Verify(l => l.Error(It.Is<string>(s => s.Contains("Timeout expired while waiting for service") && s.Contains("to reach 'Stopped'")), It.IsAny<Exception>()), Times.Once);
        }

        #endregion

        #region Remaining Budget Propagation Tests

        [Fact]
        public void RestartService_WaitsWithTheRemainingBudget_NotTheFullTimeout()
        {
            // Arrange
            var timeout = TestTimeouts.ServiceRestarterRestartTimeout;
            var burn = TestTimeouts.ServiceRestarterMidLoopExpiryBurn;
            var waits = new List<(ServiceControllerStatus Target, TimeSpan Budget)>();

            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)   // settle check: stable
                .Returns(ServiceControllerStatus.Running)   // stop-phase entry: Stop is issued
                .Returns(ServiceControllerStatus.Stopped);  // start-phase check: Start is issued

            // The Stop command itself uses up part of the budget before the stop wait.
            _mockController.Setup(c => c.Stop()).Callback(() => Thread.Sleep(burn));

            _mockController.Setup(c => c.WaitForStatus(It.IsAny<ServiceControllerStatus>(), It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((target, budget) =>
                {
                    waits.Add((target, budget));
                    Thread.Sleep(burn); // the stop wait uses up part of the budget
                });

            // Act
            var result = _restarter.RestartService("MyService", timeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            Assert.Equal(2, waits.Count);
            Assert.Equal(ServiceControllerStatus.Stopped, waits[0].Target);
            Assert.Equal(ServiceControllerStatus.Running, waits[1].Target);

            // Each wait gets what is left of the one budget, never the full timeout again.
            Assert.True(waits[0].Budget > TimeSpan.Zero);
            Assert.True(waits[0].Budget < timeout);

            // The Running wait is sliced to AppConfig.ServiceRestarterPollIntervalMs, so waits[1] says nothing about
            // the budget handed to it: RestartService_StartWaitSlices_StayWithinTheRemainingBudget pins that.
        }

        [Fact]
        public void RestartService_StartWaitSlices_StayWithinTheRemainingBudget()
        {
            // Arrange
            var timeout = TestTimeouts.ServiceRestarterRestartTimeout;
            var burn = TestTimeouts.ServiceRestarterMidLoopExpiryBurn;
            var currentStatus = ServiceControllerStatus.Running;
            var runningSlices = new List<TimeSpan>();

            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            // The Stop command and the stop wait each use up one burn of the budget.
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                Thread.Sleep(burn);
                currentStatus = ServiceControllerStatus.Stopped;
            });
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Stopped, It.IsAny<TimeSpan>()))
                .Callback(() => Thread.Sleep(burn));

            // Start is accepted, but the service stays StartPending, so every Running slice runs out.
            _mockController.Setup(c => c.Start()).Callback(() => currentStatus = ServiceControllerStatus.StartPending);
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    runningSlices.Add(slice);
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Record.Exception(() => _restarter.RestartService("MyService", timeout));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            Assert.NotEmpty(runningSlices);
            var spent = TimeSpan.FromTicks(runningSlices.Sum(s => s.Ticks));

            // Two burns were spent before Start, so the slices add up to about timeout - 2 * burn.
            // Handing the start wait the full timeout makes them add up to about timeout, so the
            // threshold sits one burn below it (half the gap each way).
            Assert.True(spent < timeout - burn,
                $"The Running slices added up to {spent}, so the start wait was not limited to the budget left after the stop phase.");
        }

        [Fact]
        public void HandleTransitionalError_StopRecovery_WaitsWithTheRemainingBudget()
        {
            // Arrange
            var timeout = TestTimeouts.ServiceRestarterRestartTimeout;
            var burn = TestTimeouts.ServiceRestarterMidLoopExpiryBurn;
            var stopCallCount = 0;
            var waits = new List<(ServiceControllerStatus Target, TimeSpan Budget)>();

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            // The primary Stop burns part of the budget and then fails transitionally, which routes
            // execution into the recovery loop; the loop's own Stop is accepted.
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                stopCallCount++;
                if (stopCallCount == 1)
                {
                    Thread.Sleep(burn);
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }
            });

            // The recovery loop burns more of the budget before it waits, once.
            var hasSlept = false;
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (stopCallCount > 0 && !hasSlept)
                {
                    hasSlept = true;
                    Thread.Sleep(burn);
                }
            });

            _mockController.Setup(c => c.WaitForStatus(It.IsAny<ServiceControllerStatus>(), It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((target, budget) => waits.Add((target, budget)));

            // Act
            var result = _restarter.RestartService("MyService", timeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            Assert.Equal(2, stopCallCount);
            Assert.Single(waits);
            Assert.Equal(ServiceControllerStatus.Stopped, waits[0].Target);
            Assert.True(hasSlept, "The recovery loop body was never reached.");

            // Two burns were spent before the recovery wait: one by the primary command, one inside the
            // loop. Dropping either leaves at most one burn off the timeout, so the threshold sits
            // between the two (half a burn of margin each way against a timer that wakes early).
            Assert.True(waits[0].Budget < timeout - TimeSpan.FromTicks(burn.Ticks * 3 / 2),
                "The recovery loop waited with a budget that does not account for the time already spent.");
        }

        [Fact]
        public void HandleTransitionalError_StartRecovery_WaitsWithTheRemainingBudget()
        {
            // Arrange
            var timeout = TestTimeouts.ServiceRestarterRestartTimeout;
            var burn = TestTimeouts.ServiceRestarterMidLoopExpiryBurn;
            var startCallCount = 0;
            var waits = new List<(ServiceControllerStatus Target, TimeSpan Budget)>();

            // Stopped throughout: the stop phase is skipped and the start phase issues Start.
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            // The primary Start burns part of the budget and then fails transitionally, which routes
            // execution into the recovery loop; the loop's own Start is accepted.
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;
                if (startCallCount == 1)
                {
                    Thread.Sleep(burn);
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }
            });

            // The recovery loop burns more of the budget before it waits, once.
            var hasSlept = false;
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (startCallCount > 0 && !hasSlept)
                {
                    hasSlept = true;
                    Thread.Sleep(burn);
                }
            });

            _mockController.Setup(c => c.WaitForStatus(It.IsAny<ServiceControllerStatus>(), It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((target, budget) => waits.Add((target, budget)));

            // Act
            var result = _restarter.RestartService("MyService", timeout);

            // Assert
            Assert.Equal(RestartResult.Restarted, result);
            Assert.Equal(2, startCallCount);
            Assert.Single(waits);
            Assert.Equal(ServiceControllerStatus.Running, waits[0].Target);
            Assert.True(hasSlept, "The recovery loop body was never reached.");

            // The Running wait is sliced to AppConfig.ServiceRestarterPollIntervalMs, so waits[0] says nothing about
            // the budget handed to it: HandleTransitionalError_StartRecovery_WaitSlices_StayWithinTheRemainingBudget pins that.
        }

        [Fact]
        public void HandleTransitionalError_StartRecovery_WaitSlices_StayWithinTheRemainingBudget()
        {
            // Arrange
            var timeout = TestTimeouts.ServiceRestarterRestartTimeout;
            var burn = TestTimeouts.ServiceRestarterMidLoopExpiryBurn;
            var startCallCount = 0;
            var currentStatus = ServiceControllerStatus.Stopped;
            var runningSlices = new List<TimeSpan>();

            // Stopped until the recovery loop's own Start is accepted, then StartPending for good.
            _mockController.Setup(c => c.Status).Returns(() => currentStatus);

            // The primary Start burns part of the budget and then fails transitionally, which routes
            // execution into the recovery loop; the loop's own Start is accepted.
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                startCallCount++;
                if (startCallCount == 1)
                {
                    Thread.Sleep(burn);
                    throw new Win32Exception(Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL);
                }
                currentStatus = ServiceControllerStatus.StartPending;
            });

            // The recovery loop burns more of the budget before it waits, once.
            var hasSlept = false;
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (startCallCount > 0 && !hasSlept)
                {
                    hasSlept = true;
                    Thread.Sleep(burn);
                }
            });

            // The service never reaches Running, so every Running slice runs out.
            _mockController.Setup(c => c.WaitForStatus(ServiceControllerStatus.Running, It.IsAny<TimeSpan>()))
                .Callback<ServiceControllerStatus, TimeSpan>((_, slice) =>
                {
                    runningSlices.Add(slice);
                    Thread.Sleep(slice);
                    throw new System.ServiceProcess.TimeoutException();
                });

            // Act
            var ex = Record.Exception(() => _restarter.RestartService("MyService", timeout));

            // Assert
            Assert.IsType<System.TimeoutException>(ex);
            Assert.Equal(2, startCallCount);
            Assert.True(hasSlept, "The recovery loop body was never reached.");
            Assert.NotEmpty(runningSlices);
            var spent = TimeSpan.FromTicks(runningSlices.Sum(s => s.Ticks));

            // Two burns were spent before the recovery wait (the primary Start and the loop), so the slices
            // add up to about timeout - 2 * burn. Handing the recovery wait the budget it was entered with
            // (without the loop's own burn) makes them add up to about timeout - burn, so the threshold sits
            // between the two (half a burn of margin each way).
            Assert.True(spent < timeout - TimeSpan.FromTicks(burn.Ticks * 3 / 2),
                $"The Running slices added up to {spent}, so the recovery wait was not limited to the budget left after the time already spent.");
        }

        #endregion
    }
}
