using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Services;
using System.ServiceProcess;

namespace Servy.Core.UnitTests.Helpers
{
    /// <summary>
    /// Contains unit tests for the <see cref="ServiceHelper"/> class: the constructor guards, the
    /// StartServicesAsync/StopServicesAsync control and wait logic, and the timeout calculation and
    /// resolution helpers.
    /// </summary>
    public class ServiceHelperTests
    {
        private readonly int _floor = AppConfig.DefaultServiceStartTimeoutSeconds;
        private readonly int _buffer = AppConfig.ScmTimeoutBufferSeconds;

        #region Constructor Tests

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange
            var controllerProviderMock = new Mock<IServiceControllerProvider>();

            // Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new ServiceHelper(null!, controllerProviderMock.Object));

            // Assert
            Assert.Equal("serviceRepository", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceControllerProvider_ThrowsArgumentNullException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();

            // Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new ServiceHelper(serviceRepoMock.Object, null!));

            // Assert
            Assert.Equal("serviceControllerProvider", ex.ParamName);
        }

        #endregion

        #region StartServicesAsync Tests

        [Fact]
        public async Task StartServicesAsync_NullServices_ThrowsArgumentNullException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => serviceHelper.StartServicesAsync(null!, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task StartServicesAsync_ServiceAlreadyRunning_SkipsStartAndSucceeds()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            controllerProviderMock.Setup(x => x.GetService("RunningService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StartServicesAsync(new[] { "RunningService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Never);
            scMock.Verify(x => x.Dispose(), Times.Once);
        }

        [Fact]
        public async Task StartServicesAsync_ServiceNotFoundInRepository_ThrowsAggregateExceptionWithNotFoundError()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            controllerProviderMock.Setup(x => x.GetService("MissingService")).Returns(scMock.Object);
            serviceRepoMock.Setup(x => x.GetByNameAsync("MissingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync((ServiceDto?)null);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StartServicesAsync(new[] { "MissingService" }, TestContext.Current.CancellationToken));

            Assert.Single(aggEx.InnerExceptions);
            var outerEx = aggEx.InnerExceptions[0];
            Assert.NotNull(outerEx.InnerException);
            Assert.Contains("not found in database", outerEx.InnerException.Message);
        }

        [Fact]
        public async Task StartServicesAsync_StoppedService_StartsAndWaitsForRunningState()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Start()).Callback(() => currentStatus = ServiceControllerStatus.Running);

            var serviceDto = new ServiceDto
            {
                Name = "TestService",
                StartTimeout = 30
            };

            serviceRepoMock.Setup(x => x.GetByNameAsync("TestService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("TestService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StartServicesAsync(new[] { "TestService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Once);
            scMock.Verify(x => x.Dispose(), Times.Once);
        }

        [Fact]
        public async Task StartServicesAsync_TransitionalStateSettlesToRunning_BypassesStartCommand()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshCount = 0;
            // StartServicesAsync refreshes once unconditionally on entry, before its first Running
            // check. Stay pending until the SECOND refresh - the one inside the settle loop - so the
            // loop this test is named for is actually entered instead of being bypassed at entry.
            scMock.Setup(x => x.Status).Returns(() => refreshCount < 2 ? ServiceControllerStatus.StartPending : ServiceControllerStatus.Running);
            scMock.Setup(x => x.Refresh()).Callback(() => refreshCount++);

            var serviceDto = new ServiceDto { Name = "PendingService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PendingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PendingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StartServicesAsync(new[] { "PendingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Never);
        }

        [Fact]
        public async Task StartServicesAsync_PausedService_IssuesContinueCommand()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Paused;
            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Continue()).Callback(() => currentStatus = ServiceControllerStatus.Running);

            var serviceDto = new ServiceDto { Name = "PausedService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PausedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PausedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StartServicesAsync(new[] { "PausedService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Continue(), Times.Once);
        }

        [Fact]
        public async Task StartServicesAsync_StartThrowsInvalidOperationException_RethrowsIfStillStopped()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            scMock.Setup(x => x.Start()).Throws(new InvalidOperationException("Access denied."));

            var serviceDto = new ServiceDto { Name = "FailedService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("FailedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("FailedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StartServicesAsync(new[] { "FailedService" }, TestContext.Current.CancellationToken));

            // Assert
            // The rethrow arm surfaces the command's own exception as the inner one. A swallow would
            // instead reach the start-wait fast-fail, whose "entered Stopped state" exception also
            // carries the service name, so the name alone cannot tell the two arms apart.
            scMock.Verify(x => x.Start(), Times.Once);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions).InnerException);
            Assert.Equal("Access denied.", inner.Message);
        }

        [Fact]
        public async Task StartServicesAsync_StartPendingPastTheGracePeriod_KeepsWaitingUntilRunning()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            var started = false;
            int refreshesAfterStart = 0;

            // Three polls after Start() still report StartPending, so at least one of them is evaluated
            // after the fast-fail grace period (one ScmPollIntervalMs) has passed; the fourth reports Running.
            const int pendingPolls = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Start()).Callback(() =>
            {
                started = true;
                currentStatus = ServiceControllerStatus.StartPending;
            });
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (started && ++refreshesAfterStart > pendingPolls)
                    currentStatus = ServiceControllerStatus.Running;
            });

            var serviceDto = new ServiceDto { Name = "SlowService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("SlowService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("SlowService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act - no AggregateException: StartPending past the grace period is a slow start, not a crash
            await serviceHelper.StartServicesAsync(new[] { "SlowService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Once);
            Assert.Equal(pendingPolls + 1, refreshesAfterStart);
        }

        [Fact]
        public async Task StartServicesAsync_ContinueThrowsInvalidOperationException_RethrowsIfStillPaused()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // Paused throughout: the catch's own Refresh() still sees Paused, so the rethrow arm must fire.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Paused);
            scMock.Setup(x => x.Continue()).Throws(new InvalidOperationException("Access denied."));

            var serviceDto = new ServiceDto { Name = "PausedService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PausedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PausedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // A swallow would enter the start-wait loop; with the deadline already passed it reports a
                // timeout at once instead of holding the test for the whole start timeout.
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StartServicesAsync(new[] { "PausedService" }, TestContext.Current.CancellationToken));

            // Assert - the command's own exception is the inner one; the timeout arm has no inner exception
            scMock.Verify(x => x.Continue(), Times.Once);
            scMock.Verify(x => x.Start(), Times.Never);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions).InnerException);
            Assert.Equal("Access denied.", inner.Message);
        }

        [Fact]
        public async Task StartServicesAsync_StartThrowsInvalidOperationException_SwallowsIfStatusMovedOn()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            var startAttempted = false;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Start())
                  .Callback(() => startAttempted = true)
                  .Throws(new InvalidOperationException("An instance of the service is already running."));

            // Only once our Start() has been rejected does the mock model another actor's command
            // taking effect, so the method's opening Refresh() still observes a plain Stopped service.
            // The catch's own Refresh() then sees StartPending - neither Stopped nor Paused, so the
            // benign-race arm swallows instead of rethrowing - and the wait loop's next Refresh()
            // settles the service on Running.
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (!startAttempted)
                {
                    return;
                }

                if (currentStatus == ServiceControllerStatus.Stopped)
                {
                    currentStatus = ServiceControllerStatus.StartPending;
                }
                else if (currentStatus == ServiceControllerStatus.StartPending)
                {
                    currentStatus = ServiceControllerStatus.Running;
                }
            });

            var serviceDto = new ServiceDto { Name = "RacingService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("RacingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("RacingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act (Should complete without throwing AggregateException - the swallow arm, not the rethrow arm)
            await serviceHelper.StartServicesAsync(new[] { "RacingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Once);
        }

        [Fact]
        public async Task StartServicesAsync_MultipleServicesWithFailures_AggregatesExceptions()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();

            var scMock1 = new Mock<IServiceControllerWrapper>();
            scMock1.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            scMock1.Setup(x => x.Start()).Throws(new InvalidOperationException("Error 1"));

            var scMock2 = new Mock<IServiceControllerWrapper>();
            scMock2.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            scMock2.Setup(x => x.Start()).Throws(new InvalidOperationException("Error 2"));

            controllerProviderMock.Setup(x => x.GetService("Service1")).Returns(scMock1.Object);
            controllerProviderMock.Setup(x => x.GetService("Service2")).Returns(scMock2.Object);

            serviceRepoMock.Setup(x => x.GetByNameAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { StartTimeout = 30 });

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StartServicesAsync(new[] { "Service1", "Service2" }, TestContext.Current.CancellationToken));
            Assert.Equal(2, aggEx.InnerExceptions.Count);
        }

        [Fact]
        public async Task StartServicesAsync_ServiceCrashesImmediatelyAfterStart_ThrowsFastFailInvalidOperationException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // The status never leaves Stopped: Start() is issued but the supervised process never
            // comes up. The start-wait loop's fast-fail branch is exempted on its first Refresh() by
            // the grace period (elapsed <= ScmPollIntervalMs), so it can only fire on the second one,
            // once a single real poll interval has elapsed.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);

            var serviceDto = new ServiceDto { Name = "CrashingService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("CrashingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("CrashingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StartServicesAsync(new[] { "CrashingService" }, TestContext.Current.CancellationToken));

            // The fast fail happens after the Start command, not instead of it, and it is reported as
            // the inner exception of the per-service "failed." wrapper the generic catch arm adds.
            scMock.Verify(x => x.Start(), Times.Once);
            Assert.Single(aggEx.InnerExceptions);
            var inner = aggEx.InnerExceptions[0].InnerException;
            Assert.NotNull(inner);
            Assert.IsType<InvalidOperationException>(inner);
            Assert.Contains("entered Stopped state during start", inner.Message);
        }

        [Fact]
        public async Task StartServicesAsync_CancelledInsideSettleLoop_RethrowsOperationCanceledException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // The status never settles, so the method stays inside the settle loop's
            // Task.Delay(ScmPollIntervalMs, cancellationToken) until the token is cancelled.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.StartPending);

            var serviceDto = new ServiceDto { Name = "PendingService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PendingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PendingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            using (var cts = new CancellationTokenSource())
            {
                cts.CancelAfter(50);

                // Act & Assert - a single service name is load-bearing: the per-service loop's own
                // ThrowIfCancellationRequested sits outside the try, so with a second name the
                // cancellation would escape without ever reaching the catch arms this test pins.
                // The dedicated catch (OperationCanceledException) rethrow is what lets cooperative
                // cancellation surface unchanged; the generic catch arm below it would instead have
                // collected it into the batch's AggregateException.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => serviceHelper.StartServicesAsync(new[] { "PendingService" }, cts.Token));
            }
        }

        [Fact]
        public async Task StartServicesAsync_SettleLoopDeadlineExpires_AggregatesTimeoutWithoutIssuingStart()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // StartPending enters the settle loop and never leaves it, so the deadline is the only way out.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.StartPending);

            var serviceDto = new ServiceDto { Name = "PendingService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PendingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PendingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // The deadline is floored at DefaultServiceStartTimeoutSeconds + ScmTimeoutBufferSeconds (45s)
                // and the check is the first statement of the loop body, before any poll delay is awaited -
                // so the elapsed-time source is the only seam that can bring the deadline forward.
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StartServicesAsync(new[] { "PendingService" }, TestContext.Current.CancellationToken));

            // Assert - the settle loop gives up before any control command is issued, and the SCM timeout is
            // converted into the batch's own InvalidOperationException rather than being rethrown.
            scMock.Verify(x => x.Start(), Times.Never);
            scMock.Verify(x => x.Continue(), Times.Never);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions));
            Assert.Equal("Timed out waiting for service 'PendingService' to start.", inner.Message);

            // A null InnerException is what separates the TimeoutException arm from the generic catch arm
            // below it, which would have wrapped the cause as "Service 'PendingService' failed."
            Assert.Null(inner.InnerException);
        }

        [Fact]
        public async Task StartServicesAsync_StartWaitDeadlineExpires_AggregatesTimeoutAfterIssuingStart()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // Stopped skips the settle loop entirely, so Start() is issued and the method then waits in the
            // start-wait loop for a Running it never sees - that loop has its own deadline check.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);

            var serviceDto = new ServiceDto { Name = "StuckService", StartTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("StuckService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("StuckService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StartServicesAsync(new[] { "StuckService" }, TestContext.Current.CancellationToken));

            // Assert - Start() was issued, and the deadline is evaluated ahead of the Stopped fast-fail that
            // sits below it, so the batch reports a timeout and not "entered Stopped state during start".
            scMock.Verify(x => x.Start(), Times.Once);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions));
            Assert.Equal("Timed out waiting for service 'StuckService' to start.", inner.Message);
            Assert.Null(inner.InnerException);
        }

        [Fact]
        public async Task StartServicesAsync_PreLaunchConfigured_ExtendsStartDeadlineByResolvedPreLaunchWindow()
        {
            // Arrange
            // The configured pre-launch window is what keeps this service inside its deadline: without it the
            // wait budget is only the floor plus the SCM buffer, which the elapsed source below already exceeds.
            const int preLaunchSeconds = 60;
            int withoutPreLaunch = ServiceHelper.CalculateStartTimeout(null, 0, 0);
            int withPreLaunch = ServiceHelper.CalculateStartTimeout(null, preLaunchSeconds, 0);
            Assert.True(withoutPreLaunch < withPreLaunch);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            int refreshes = 0;

            // Refresh 1 is the unconditional one on entry; refresh 2 opens the first start-wait iteration,
            // which must still see Stopped so that the deadline check below it is actually evaluated - a
            // service that reports Running on that first poll breaks out before the deadline is ever read.
            const int refreshThatReportsRunning = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsRunning)
                    currentStatus = ServiceControllerStatus.Running;
            });

            var serviceDto = new ServiceDto
            {
                Name = "PreLaunchService",
                StartTimeout = null,
                PreLaunchExecutablePath = @"C:\Apps\pre-launch.exe",
                PreLaunchTimeoutSeconds = preLaunchSeconds
            };

            serviceRepoMock.Setup(x => x.GetByNameAsync("PreLaunchService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PreLaunchService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // Sits above the no-pre-launch budget and below the pre-launch one.
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutPreLaunch + withPreLaunch) / 2.0)
            };

            // Act
            await serviceHelper.StartServicesAsync(new[] { "PreLaunchService" }, TestContext.Current.CancellationToken);

            // Assert - no AggregateException: the deadline the loop measured against included the pre-launch window.
            scMock.Verify(x => x.Start(), Times.Once);
            scMock.Verify(x => x.Dispose(), Times.Once);
            Assert.Equal(refreshThatReportsRunning, refreshes);
        }

        [Fact]
        public async Task StartServicesAsync_PreLaunchRetriesConfigured_ExtendsStartDeadlineByRetryAllowance()
        {
            // Arrange
            // The retry allowance is what keeps this service inside its deadline: without it the wait budget is
            // only the floor plus the pre-launch window, which the elapsed source below already exceeds.
            const int preLaunchSeconds = 10;
            const int retries = 3;
            int withoutRetries = ServiceHelper.CalculateStartTimeout(null, preLaunchSeconds, 0);
            int withRetries = ServiceHelper.CalculateStartTimeout(null, preLaunchSeconds, retries);
            Assert.True(withoutRetries < withRetries);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            int refreshes = 0;

            // Refresh 1 is the unconditional one on entry; refresh 2 opens the first start-wait iteration, which
            // must still see Stopped so that the deadline check below it is actually evaluated.
            const int refreshThatReportsRunning = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsRunning)
                    currentStatus = ServiceControllerStatus.Running;
            });

            var serviceDto = new ServiceDto
            {
                Name = "RetryService",
                StartTimeout = null,
                PreLaunchExecutablePath = @"C:\Apps\pre-launch.exe",
                PreLaunchTimeoutSeconds = preLaunchSeconds,
                PreLaunchRetryAttempts = retries
            };

            serviceRepoMock.Setup(x => x.GetByNameAsync("RetryService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("RetryService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // Sits above the no-retry budget and below the budget with the retry allowance.
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutRetries + withRetries) / 2.0)
            };

            // Act
            await serviceHelper.StartServicesAsync(new[] { "RetryService" }, TestContext.Current.CancellationToken);

            // Assert - no AggregateException: the deadline the loop measured against included the retry allowance.
            scMock.Verify(x => x.Start(), Times.Once);
            Assert.Equal(refreshThatReportsRunning, refreshes);
        }

        [Fact]
        public async Task StartServicesAsync_ConfiguredStartTimeoutAboveFloor_ExtendsStartDeadline()
        {
            // Arrange
            const int configured = 300;
            int withoutInput = ServiceHelper.CalculateStartTimeout(null, 0, 0);
            int withInput = ServiceHelper.CalculateStartTimeout(configured, 0, 0);
            Assert.True(withoutInput < withInput);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Stopped;
            int refreshes = 0;
            const int refreshThatReportsRunning = 3; // 1 = entry, 2 = first start-wait poll (deadline read), 3 = Running

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsRunning)
                    currentStatus = ServiceControllerStatus.Running;
            });

            serviceRepoMock.Setup(x => x.GetByNameAsync("LongStartService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "LongStartService", StartTimeout = configured });
            controllerProviderMock.Setup(x => x.GetService("LongStartService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // Sits above the budget without the configured timeout and below the budget with it.
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutInput + withInput) / 2.0)
            };

            // Act
            await serviceHelper.StartServicesAsync(new[] { "LongStartService" }, TestContext.Current.CancellationToken);

            // Assert - no AggregateException: the deadline included the configured start timeout
            scMock.Verify(x => x.Start(), Times.Once);
            Assert.Equal(refreshThatReportsRunning, refreshes);
        }

        [Fact]
        public async Task StartServicesAsync_StopPendingSettlesToStopped_IssuesStart()
        {
            // Arrange: StopPending on entry, Stopped from the settle loop's own Refresh() on
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshes = 0;
            var started = false;
            scMock.Setup(x => x.Status).Returns(() => started
                ? ServiceControllerStatus.Running
                : refreshes < 2 ? ServiceControllerStatus.StopPending : ServiceControllerStatus.Stopped);
            scMock.Setup(x => x.Refresh()).Callback(() => refreshes++);
            scMock.Setup(x => x.Start()).Callback(() => started = true);

            serviceRepoMock.Setup(x => x.GetByNameAsync("StoppingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "StoppingService", StartTimeout = 30 });
            controllerProviderMock.Setup(x => x.GetService("StoppingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StartServicesAsync(new[] { "StoppingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Start(), Times.Once);
        }

        [Fact]
        public async Task StartServicesAsync_PausePendingSettlesToPaused_IssuesContinue()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshes = 0;
            var continued = false;
            scMock.Setup(x => x.Status).Returns(() => continued
                ? ServiceControllerStatus.Running
                : refreshes < 2 ? ServiceControllerStatus.PausePending : ServiceControllerStatus.Paused);
            scMock.Setup(x => x.Refresh()).Callback(() => refreshes++);
            scMock.Setup(x => x.Continue()).Callback(() => continued = true);

            serviceRepoMock.Setup(x => x.GetByNameAsync("PausingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "PausingService", StartTimeout = 30 });
            controllerProviderMock.Setup(x => x.GetService("PausingService")).Returns(scMock.Object);

            // The settle loop reads the elapsed time once. A second read can only come from the start-wait loop,
            // which is reached without a Continue() when the settle loop is skipped; fail it at once instead of
            // holding the test for the whole start timeout.
            int elapsedReads = 0;
            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                ElapsedSourceFactory = () => () => elapsedReads++ < 1 ? TimeSpan.Zero : TimeSpan.FromDays(1)
            };

            // Act
            await serviceHelper.StartServicesAsync(new[] { "PausingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Continue(), Times.Once);
            scMock.Verify(x => x.Start(), Times.Never);
        }

        [Fact]
        public async Task StartServicesAsync_TokenAlreadyCancelled_ThrowsBeforeOpeningAnyService()
        {
            // Arrange: an already-running service would otherwise be skipped without any cancellation check
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            controllerProviderMock.Setup(x => x.GetService("RunningService")).Returns(scMock.Object);
            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => serviceHelper.StartServicesAsync(new[] { "RunningService" }, cts.Token));
                controllerProviderMock.Verify(x => x.GetService(It.IsAny<string>()), Times.Never);
            }
        }

        #endregion

        #region StopServicesAsync Tests

        [Fact]
        public async Task StopServicesAsync_NullServices_ThrowsArgumentNullException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => serviceHelper.StopServicesAsync(null!, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task StopServicesAsync_ServiceAlreadyStopped_SkipsStopAndSucceeds()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            controllerProviderMock.Setup(x => x.GetService("StoppedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StopServicesAsync(new[] { "StoppedService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Never);
            scMock.Verify(x => x.Dispose(), Times.Once);
        }

        [Fact]
        public async Task StopServicesAsync_ServiceNotFoundInRepository_ThrowsAggregateExceptionWithNotFoundError()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            controllerProviderMock.Setup(x => x.GetService("MissingService")).Returns(scMock.Object);
            serviceRepoMock.Setup(x => x.GetByNameAsync("MissingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync((ServiceDto?)null);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StopServicesAsync(new[] { "MissingService" }, TestContext.Current.CancellationToken));
            Assert.Single(aggEx.InnerExceptions);
            var outerEx = aggEx.InnerExceptions[0];
            Assert.NotNull(outerEx.InnerException);
            Assert.Contains("not found in database", outerEx.InnerException.Message);
        }

        [Fact]
        public async Task StopServicesAsync_RunningService_IssuesStopAndWaitsForStoppedState()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // Start in Running state, transition to Stopped strictly when Stop() is called
            var currentStatus = ServiceControllerStatus.Running;
            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Stop()).Callback(() => currentStatus = ServiceControllerStatus.Stopped);

            var serviceDto = new ServiceDto { Name = "TestService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("TestService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("TestService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StopServicesAsync(new[] { "TestService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
            scMock.Verify(x => x.Dispose(), Times.Once);
        }

        [Fact]
        public async Task StopServicesAsync_ServiceInStopPending_DoesNotCallStopAgain()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshCount = 0;
            // StopServicesAsync refreshes once unconditionally on entry, before its first Stopped
            // check. Stay pending until the SECOND refresh so the service is still StopPending when
            // the Stop() re-entry guard is evaluated - the guard this test is named for.
            scMock.Setup(x => x.Status).Returns(() => refreshCount < 2 ? ServiceControllerStatus.StopPending : ServiceControllerStatus.Stopped);
            scMock.Setup(x => x.Refresh()).Callback(() => refreshCount++);

            var serviceDto = new ServiceDto { Name = "StoppingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("StoppingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("StoppingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StopServicesAsync(new[] { "StoppingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopServicesAsync_SettlesFromStartPendingToStopped_SkipsStopCall()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshCount = 0;
            // The first Status read (after the unconditional entry Refresh()) must be StartPending so
            // the method enters the settle loop instead of the early "already stopped" check. The
            // SECOND Refresh() is the one inside the settle loop body; make that one observe Stopped,
            // so the loop exits NORMALLY onto Stopped - the path no other settle-loop test takes: the
            // two StartPending tests below pin Status forever and can only leave the loop by throwing,
            // and the PausePending/ContinuePending theory settles on a state that still needs Stop().
            scMock.Setup(x => x.Status).Returns(() => refreshCount < 2 ? ServiceControllerStatus.StartPending : ServiceControllerStatus.Stopped);
            scMock.Setup(x => x.Refresh()).Callback(() => refreshCount++);

            var serviceDto = new ServiceDto { Name = "SettlingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("SettlingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("SettlingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StopServicesAsync(new[] { "SettlingService" }, TestContext.Current.CancellationToken);

            // Assert - the settle loop observed the transition to Stopped and fell through to the
            // post-settle Stopped re-check, so no stop command was ever issued against a service
            // that had already reached Stopped on its own.
            scMock.Verify(x => x.Refresh(), Times.Exactly(2));
            scMock.Verify(x => x.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopServicesAsync_StopThrowsInvalidOperationException_SwallowsIfServiceIsStoppedOrStopPending()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            scMock.Setup(x => x.Status).Returns(() => currentStatus);

            // When Stop() is called, throw InvalidOperationException (e.g. SCM reports service already stopping/stopped)
            // and update currentStatus to StopPending; the catch block's own Refresh() then moves it to Stopped.
            scMock.Setup(x => x.Stop()).Callback(() =>
            {
                currentStatus = ServiceControllerStatus.StopPending;
            }).Throws(new InvalidOperationException("Service is already stopping."));

            // The first Refresh() after Stop() threw is the catch's own: it transitions status to Stopped, so this
            // test covers the Stopped half of the catch's condition (the next test covers the StopPending half)
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (currentStatus == ServiceControllerStatus.StopPending)
                {
                    currentStatus = ServiceControllerStatus.Stopped;
                }
            });

            var serviceDto = new ServiceDto { Name = "TestService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("TestService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("TestService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act (Should complete without throwing AggregateException)
            await serviceHelper.StopServicesAsync(new[] { "TestService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
        }

        [Fact]
        public async Task StopServicesAsync_StopThrowsInvalidOperationException_SwallowsIfStopPendingAtCatchTime()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            var stopAttempted = false;
            var refreshesAfterStop = 0;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Stop()).Callback(() =>
            {
                stopAttempted = true;
                currentStatus = ServiceControllerStatus.StopPending;
            }).Throws(new InvalidOperationException("Service is already stopping."));

            // The sibling test above lets the catch's own Refresh() land on Stopped, so it covers
            // the Stopped half of the catch's condition. Here the first Refresh() after Stop() threw
            // - which is the catch's own - must still report StopPending: the stop was accepted but
            // has not completed. That is the StopPending half, and only the wait loop's later
            // Refresh() calls settle the service on Stopped.
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (!stopAttempted)
                {
                    return;
                }

                if (++refreshesAfterStop > 1)
                {
                    currentStatus = ServiceControllerStatus.Stopped;
                }
            });

            var serviceDto = new ServiceDto { Name = "StoppingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("StoppingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("StoppingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act (Should complete without throwing AggregateException)
            await serviceHelper.StopServicesAsync(new[] { "StoppingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
        }

        [Fact]
        public async Task StopServicesAsync_StopThrowsInvalidOperationException_RethrowsIfStillRunning()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // Running throughout: the catch's own Refresh() still sees Running, which is neither Stopped
            // nor StopPending, so the rethrow arm must fire.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            scMock.Setup(x => x.Stop()).Throws(new InvalidOperationException("Access denied."));

            var serviceDto = new ServiceDto { Name = "FailedService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("FailedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("FailedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StopServicesAsync(new[] { "FailedService" }, TestContext.Current.CancellationToken));

            // Assert
            // A swallow would reach the stop-wait fast-fail ("re-entered Running state during stop") instead,
            // which also aggregates exactly one exception naming the service.
            scMock.Verify(x => x.Stop(), Times.Once);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions).InnerException);
            Assert.Equal("Access denied.", inner.Message);
        }

        [Fact]
        public async Task StopServicesAsync_StopFails_ReportsTheResourceMessagesWithTheirEnglishLogText()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            scMock.Setup(x => x.Stop()).Throws(new InvalidOperationException("Access denied."));

            var serviceDto = new ServiceDto { Name = "FailedService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("FailedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("FailedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StopServicesAsync(new[] { "FailedService" }, TestContext.Current.CancellationToken));

            // Assert - the desktop app shows these messages in its display language; the log keeps the English text
            Assert.StartsWith(Strings.Msg_ServicesStopFailed, aggEx.Message);
            Assert.Equal("One or more services failed to stop.", aggEx.Data[NativeMethodsHelpers.LogMessageDataKey]);
            var wrapper = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions));
            Assert.Equal(string.Format(Strings.Msg_ServiceStopError, "FailedService"), wrapper.Message);
            Assert.Equal("An error occurred while stopping service 'FailedService'.", wrapper.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public async Task StopServicesAsync_MultipleServicesWithErrors_AggregatesExceptions()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();

            var scMock1 = new Mock<IServiceControllerWrapper>();
            scMock1.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            scMock1.Setup(x => x.Stop()).Throws(new InvalidOperationException("Error 1"));

            var scMock2 = new Mock<IServiceControllerWrapper>();
            scMock2.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            scMock2.Setup(x => x.Stop()).Throws(new InvalidOperationException("Error 2"));

            controllerProviderMock.Setup(x => x.GetService("Service1")).Returns(scMock1.Object);
            controllerProviderMock.Setup(x => x.GetService("Service2")).Returns(scMock2.Object);

            serviceRepoMock.Setup(x => x.GetByNameAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { StopTimeout = 30 });

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StopServicesAsync(new[] { "Service1", "Service2" }, TestContext.Current.CancellationToken));
            Assert.Equal(2, aggEx.InnerExceptions.Count);
        }

        [Fact]
        public async Task StopServicesAsync_ServiceReEntersRunningStateDuringStop_ThrowsFastFailInvalidOperationException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // The service re-enters Running during the stop wait loop
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);

            var serviceDto = new ServiceDto { Name = "RestartingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("RestartingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("RestartingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act & Assert
            var aggEx = await Assert.ThrowsAsync<AggregateException>(() => serviceHelper.StopServicesAsync(new[] { "RestartingService" }, TestContext.Current.CancellationToken));

            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Single(aggEx.InnerExceptions);
            var inner = aggEx.InnerExceptions[0].InnerException;
            Assert.NotNull(inner);
            Assert.IsType<InvalidOperationException>(inner);
            Assert.Contains("re-entered Running state during stop", inner.Message);
        }

        [Fact]
        public async Task StopServicesAsync_StopPendingPastTheGracePeriod_KeepsWaitingUntilStopped()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            var stopIssued = false;
            int refreshesAfterStop = 0;

            // Three polls after Stop() still report StopPending, so at least one of them is evaluated
            // after the fast-fail grace period (one ScmPollIntervalMs) has passed; the fourth reports Stopped.
            const int pendingPolls = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Stop()).Callback(() =>
            {
                stopIssued = true;
                currentStatus = ServiceControllerStatus.StopPending;
            });
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (stopIssued && ++refreshesAfterStop > pendingPolls)
                    currentStatus = ServiceControllerStatus.Stopped;
            });

            var serviceDto = new ServiceDto { Name = "SlowStopService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("SlowStopService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("SlowStopService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act - no AggregateException: StopPending past the grace period is a slow stop, not a restart
            await serviceHelper.StopServicesAsync(new[] { "SlowStopService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Equal(pendingPolls + 1, refreshesAfterStop);
        }

        [Fact]
        public async Task StopServicesAsync_CancelledInsideSettleLoop_RethrowsOperationCanceledException()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // StartPending both enters the settle loop and never leaves it, so the method stays
            // inside Task.Delay(ScmPollIntervalMs, cancellationToken) until the token is cancelled.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.StartPending);

            var serviceDto = new ServiceDto { Name = "PendingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PendingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PendingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            using (var cts = new CancellationTokenSource())
            {
                cts.CancelAfter(50);

                // Act & Assert - a single service name is load-bearing: the per-service loop's own
                // ThrowIfCancellationRequested sits outside the try, so with a second name the
                // cancellation would escape without ever reaching the catch arms this test pins.
                // The dedicated catch (OperationCanceledException) rethrow is what lets cooperative
                // cancellation surface unchanged; the generic catch arm below it would instead have
                // collected it into the batch's AggregateException.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => serviceHelper.StopServicesAsync(new[] { "PendingService" }, cts.Token));
            }
        }

        [Fact]
        public async Task StopServicesAsync_SettleLoopDeadlineExpires_AggregatesTimeoutWithoutIssuingStop()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // StartPending enters the settle loop and never leaves it, so the deadline is the only way out.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.StartPending);

            var serviceDto = new ServiceDto { Name = "PendingService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("PendingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PendingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // The stop deadline is floored at DefaultStopTimeout + ScmTimeoutBufferSeconds (20s) and is
                // checked before the poll delay is awaited, so only the elapsed-time source can reach it.
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StopServicesAsync(new[] { "PendingService" }, TestContext.Current.CancellationToken));

            // Assert - the settle loop gives up before the stop command is issued.
            scMock.Verify(x => x.Stop(), Times.Never);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions));
            Assert.Equal(string.Format(Strings.Msg_ServiceStopTimedOut, "PendingService"), inner.Message);
            Assert.Equal("Timed out waiting for service 'PendingService' to stop.", inner.Data[NativeMethodsHelpers.LogMessageDataKey]);

            // A null InnerException is what separates the TimeoutException arm from the generic catch arm
            // below it, which would have wrapped the cause as "An error occurred while stopping service".
            Assert.Null(inner.InnerException);
        }

        [Fact]
        public async Task StopServicesAsync_StopWaitDeadlineExpires_AggregatesTimeoutAfterIssuingStop()
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            // Running skips the settle loop, so Stop() is issued and the method then waits in the stop-wait
            // loop for a Stopped it never sees - that loop has its own deadline check.
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);

            var serviceDto = new ServiceDto { Name = "StuckService", StopTimeout = 30 };
            serviceRepoMock.Setup(x => x.GetByNameAsync("StuckService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("StuckService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var aggEx = await Assert.ThrowsAsync<AggregateException>(
                () => serviceHelper.StopServicesAsync(new[] { "StuckService" }, TestContext.Current.CancellationToken));

            // Assert - Stop() was issued, and the deadline is evaluated ahead of the Running fast-fail that
            // sits below it, so the batch reports a timeout and not "re-entered Running state during stop".
            scMock.Verify(x => x.Stop(), Times.Once);
            var inner = Assert.IsType<InvalidOperationException>(Assert.Single(aggEx.InnerExceptions));
            Assert.Equal(string.Format(Strings.Msg_ServiceStopTimedOut, "StuckService"), inner.Message);
            Assert.Equal("Timed out waiting for service 'StuckService' to stop.", inner.Data[NativeMethodsHelpers.LogMessageDataKey]);
            Assert.Null(inner.InnerException);
        }

        [Fact]
        public async Task StopServicesAsync_StoppedSeenByThePollAfterTheDeadline_IsNotReportedAsATimeout()
        {
            // Arrange: Stopped from the first Refresh() after Stop(), with the deadline already passed
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            var stopIssued = false;
            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Stop()).Callback(() => stopIssued = true);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (stopIssued)
                    currentStatus = ServiceControllerStatus.Stopped;
            });

            serviceRepoMock.Setup(x => x.GetByNameAsync("StoppedService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "StoppedService", StopTimeout = 30 });
            controllerProviderMock.Setup(x => x.GetService("StoppedService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                ElapsedSourceFactory = () => () => TimeSpan.FromDays(1)
            };

            // Act
            var ex = await Record.ExceptionAsync(
                () => serviceHelper.StopServicesAsync(new[] { "StoppedService" }, TestContext.Current.CancellationToken));

            // Assert - the stop-wait loop leaves on the refreshed Stopped before it looks at the deadline
            Assert.Null(ex);
            scMock.Verify(x => x.Stop(), Times.Once);
        }

        [Fact]
        public async Task StopServicesAsync_PreviousStopTimeoutRecorded_ExtendsStopDeadlineByPreviousStopDuration()
        {
            // Arrange
            // The recorded previous stop duration is what keeps this service inside its deadline: without it the wait budget is only the default floor plus the SCM buffer, which the elapsed source below already exceeds.
            int withoutInput = ServiceHelper.CalculateStopTimeout(null, null, 0);
            int withInput = ServiceHelper.CalculateStopTimeout(null, 120, 0);
            Assert.True(withoutInput < withInput);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            int refreshes = 0;

            // Refresh 1 is the unconditional one on entry; refresh 2 opens the first stop-wait iteration, which
            // must still see Running so that the deadline check below it is actually evaluated.
            const int refreshThatReportsStopped = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsStopped)
                    currentStatus = ServiceControllerStatus.Stopped;
            });

            var serviceDto = new ServiceDto
            {
                Name = "PreviousStopService",
                StopTimeout = null,
                PreviousStopTimeout = 120
            };

            serviceRepoMock.Setup(x => x.GetByNameAsync("PreviousStopService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PreviousStopService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // Sits above the budget without the input and below the budget with it.
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutInput + withInput) / 2.0)
            };

            // Act
            await serviceHelper.StopServicesAsync(new[] { "PreviousStopService" }, TestContext.Current.CancellationToken);

            // Assert - no AggregateException: the deadline the loop measured against included the input.
            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Equal(refreshThatReportsStopped, refreshes);
        }

        [Fact]
        public async Task StopServicesAsync_PreStopConfigured_ExtendsStopDeadlineByResolvedPreStopWindow()
        {
            // Arrange
            // The configured pre-stop window is what keeps this service inside its deadline: without it the wait budget is only the default floor plus the SCM buffer, which the elapsed source below already exceeds.
            int withoutInput = ServiceHelper.CalculateStopTimeout(null, null, 0);
            int withInput = ServiceHelper.CalculateStopTimeout(null, null, 60);
            Assert.True(withoutInput < withInput);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            int refreshes = 0;

            // Refresh 1 is the unconditional one on entry; refresh 2 opens the first stop-wait iteration, which
            // must still see Running so that the deadline check below it is actually evaluated.
            const int refreshThatReportsStopped = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsStopped)
                    currentStatus = ServiceControllerStatus.Stopped;
            });

            var serviceDto = new ServiceDto
            {
                Name = "PreStopService",
                StopTimeout = null,
                PreStopExecutablePath = @"C:\Apps\pre-stop.exe",
                PreStopTimeoutSeconds = 60
            };

            serviceRepoMock.Setup(x => x.GetByNameAsync("PreStopService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(serviceDto);
            controllerProviderMock.Setup(x => x.GetService("PreStopService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                // Sits above the budget without the input and below the budget with it.
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutInput + withInput) / 2.0)
            };

            // Act
            await serviceHelper.StopServicesAsync(new[] { "PreStopService" }, TestContext.Current.CancellationToken);

            // Assert - no AggregateException: the deadline the loop measured against included the input.
            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Equal(refreshThatReportsStopped, refreshes);
        }

        [Fact]
        public async Task StopServicesAsync_ConfiguredStopTimeoutAboveFloor_ExtendsStopDeadline()
        {
            // Arrange
            const int configured = 120;
            int withoutInput = ServiceHelper.CalculateStopTimeout(null, null, 0);
            int withInput = ServiceHelper.CalculateStopTimeout(configured, null, 0);
            Assert.True(withoutInput < withInput);

            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            var currentStatus = ServiceControllerStatus.Running;
            int refreshes = 0;
            const int refreshThatReportsStopped = 3;

            scMock.Setup(x => x.Status).Returns(() => currentStatus);
            scMock.Setup(x => x.Refresh()).Callback(() =>
            {
                if (++refreshes >= refreshThatReportsStopped)
                    currentStatus = ServiceControllerStatus.Stopped;
            });

            serviceRepoMock.Setup(x => x.GetByNameAsync("LongStopService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "LongStopService", StopTimeout = configured });
            controllerProviderMock.Setup(x => x.GetService("LongStopService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object)
            {
                ElapsedSourceFactory = () => () => TimeSpan.FromSeconds((withoutInput + withInput) / 2.0)
            };

            // Act
            await serviceHelper.StopServicesAsync(new[] { "LongStopService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Equal(refreshThatReportsStopped, refreshes);
        }

        [Theory]
        [InlineData(ServiceControllerStatus.PausePending, ServiceControllerStatus.Paused)]
        [InlineData(ServiceControllerStatus.ContinuePending, ServiceControllerStatus.Running)]
        public async Task StopServicesAsync_PendingStateSettles_IssuesStopOnlyAfterTheSettledState(
            ServiceControllerStatus pending, ServiceControllerStatus settled)
        {
            // Arrange
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();

            int refreshes = 0;
            var stopped = false;
            ServiceControllerStatus? statusWhenStopWasIssued = null;
            ServiceControllerStatus Current() => stopped ? ServiceControllerStatus.Stopped : refreshes < 2 ? pending : settled;

            scMock.Setup(x => x.Status).Returns(() => Current());
            scMock.Setup(x => x.Refresh()).Callback(() => refreshes++);
            scMock.Setup(x => x.Stop()).Callback(() =>
            {
                statusWhenStopWasIssued = Current();
                stopped = true;
            });

            serviceRepoMock.Setup(x => x.GetByNameAsync("SettlingService", false, It.IsAny<CancellationToken>()))
                           .ReturnsAsync(new ServiceDto { Name = "SettlingService", StopTimeout = 30 });
            controllerProviderMock.Setup(x => x.GetService("SettlingService")).Returns(scMock.Object);

            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            // Act
            await serviceHelper.StopServicesAsync(new[] { "SettlingService" }, TestContext.Current.CancellationToken);

            // Assert
            scMock.Verify(x => x.Stop(), Times.Once);
            Assert.Equal(settled, statusWhenStopWasIssued);
        }

        [Fact]
        public async Task StopServicesAsync_TokenAlreadyCancelled_ThrowsBeforeOpeningAnyService()
        {
            // Arrange: an already-stopped service would otherwise be skipped without any cancellation check
            var serviceRepoMock = new Mock<IServiceRepository>();
            var controllerProviderMock = new Mock<IServiceControllerProvider>();
            var scMock = new Mock<IServiceControllerWrapper>();
            scMock.Setup(x => x.Status).Returns(ServiceControllerStatus.Stopped);
            controllerProviderMock.Setup(x => x.GetService("StoppedService")).Returns(scMock.Object);
            var serviceHelper = new ServiceHelper(serviceRepoMock.Object, controllerProviderMock.Object);

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => serviceHelper.StopServicesAsync(new[] { "StoppedService" }, cts.Token));
                controllerProviderMock.Verify(x => x.GetService(It.IsAny<string>()), Times.Never);
            }
        }

        #endregion

        #region CalculateStartTimeout Tests

        /// <summary>
        /// Verifies that when the configured timeout is null and no pre-launch hook is specified,
        /// the calculation strictly uses the default floor plus the SCM communication buffer.
        /// </summary>
        [Fact]
        public void CalculateStartTimeout_WithNullConfiguredTimeout_ReturnsDefaultFloorPlusBuffer()
        {
            // Arrange
            int? configuredTimeout = null;
            int preLaunchTimeoutSeconds = 0;
            int expected = _floor + _buffer;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(configuredTimeout, preLaunchTimeoutSeconds);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that when a configured timeout falls strictly below the mandatory floor,
        /// the system falls back to using the floor baseline instead of the weak user configuration.
        /// </summary>
        [Theory]
        [InlineData(-5)]
        [InlineData(0)]
        public void CalculateStartTimeout_WithTimeoutBelowFloor_UsesFloorBaseline(int lowConfiguredValue)
        {
            // Arrange
            int preLaunchTimeoutSeconds = 0;
            int expected = AppConfig.DefaultServiceStartTimeoutSeconds + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(lowConfiguredValue, preLaunchTimeoutSeconds);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStartTimeout_WithTimeoutExactlyEqualToFloor_UsesFloorBaseline()
        {
            // Arrange
            // Drive the input from the real floor constant rather than a magic number.
            // At configuredTimeout == floor both ternary branches yield the floor, so this pins
            // the returned value at the boundary; the below-floor and above-floor sides are
            // covered by the two neighbouring tests.
            int exactFloorValue = AppConfig.DefaultServiceStartTimeoutSeconds;
            int preLaunchTimeoutSeconds = 0;
            int expected = exactFloorValue + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(exactFloorValue, preLaunchTimeoutSeconds);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that when a valid configured timeout exceeds the mandatory floor constraint,
        /// the user-defined baseline is correctly used instead of the floor.
        /// </summary>
        [Fact]
        public void CalculateStartTimeout_WithTimeoutGreaterThanFloor_UsesConfiguredValueAsBaseline()
        {
            // Arrange
            int highConfiguredValue = _floor + 30; // Explicitly higher than the floor boundary
            int preLaunchTimeoutSeconds = 0;
            int expected = highConfiguredValue + _buffer;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(highConfiguredValue, preLaunchTimeoutSeconds);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that any specified pre-launch executable hook timeout duration is additively
        /// combined into the total returned timeout allocation.
        /// </summary>
        /// <param name="configuredTimeout">The incoming timeout configuration state.</param>
        /// <param name="preLaunchTimeout">The lifespan limit allocated for the pre-launch validation binary hook.</param>
        [Theory]
        [InlineData(null, 15)]
        [InlineData(0, 30)]
        public void CalculateStartTimeout_WithPreLaunchHookDuration_AddsPreLaunchTimeToTotal(int? configuredTimeout, int preLaunchTimeout)
        {
            // Arrange
            // Since configured values are null or 0, baseline defaults to the floor
            int expected = _floor + _buffer + preLaunchTimeout;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(configuredTimeout, preLaunchTimeout);

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies a complex integration scenario where a custom high timeout configuration
        /// and a heavy pre-launch hook duration are evaluated together.
        /// </summary>
        [Fact]
        public void CalculateStartTimeout_WithHighTimeoutAndPreLaunchHook_AddsBothToTotal()
        {
            // Arrange
            int highConfiguredValue = _floor + 120;
            int heavyPreLaunchTimeout = 45;
            int expected = highConfiguredValue + _buffer + heavyPreLaunchTimeout;

            // Act
            int actual = ServiceHelper.CalculateStartTimeout(highConfiguredValue, heavyPreLaunchTimeout);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(30, 10, 0, 30 + 15 + 10 + 0)]  // 0 retries (1 attempt): baseline(30) + buffer(15) + prelaunch(10*1) + backoff(0) = 55
        [InlineData(30, 10, 1, 30 + 15 + 20 + 1)]  // 1 retry (2 attempts): baseline(30) + buffer(15) + prelaunch(10*2) + backoff(1) = 66
        [InlineData(30, 10, 2, 30 + 15 + 30 + 3)]  // 2 retries (3 attempts): baseline(30) + buffer(15) + prelaunch(10*3) + backoff(1+2) = 78
        public void CalculateStartTimeout_WithRetryAttempts_ScalesPreLaunchAndAddsLinearBackoff(
                    int? configuredTimeout,
                    int preLaunchTimeoutSeconds,
                    int preLaunchRetryAttempts,
                    int expectedTimeout)
        {
            // Arrange & Act
            int actualTimeout = ServiceHelper.CalculateStartTimeout(
                configuredTimeout,
                preLaunchTimeoutSeconds,
                preLaunchRetryAttempts);

            // Assert
            // The production calculation is evaluated strictly against a distinct,
            // independently declared closed-form value instead of mirroring an inline loop.
            Assert.Equal(expectedTimeout, actualTimeout);
        }

        [Fact]
        public void CalculateStartTimeout_BackoffReachesMaxDelayLimit_CapsDelayValuesCorrectly()
        {
            // Arrange
            int explicitTimeout = 40;
            int preLaunchTimeout = 5;

            // Dynamically resolve the exact environmental constants used by production code
            int initialDelayMs = AppConfig.PreLaunchRetryInitialDelayMs;
            int maxBackoffCapPerIteration = AppConfig.PreLaunchRetryMaxDelayMs / 1000;

            // Enough retries that the per-iteration delay provably crosses the ceiling: the last two
            // iterations are clamped, so removing the cap in production changes the expected sum.
            int highRetryAttempts = (int)Math.Ceiling(maxBackoffCapPerIteration * 1000.0 / initialDelayMs) + 2;

            int attempts = highRetryAttempts + 1;
            int expectedTotalPreLaunch = attempts * preLaunchTimeout;

            // Static representation of the loop execution, using the same multiply-then-divide
            // integer arithmetic as production so the two agree for any initial delay, not only 1000 ms.
            int expectedTotalBackoff = 0;
            int clampedIterations = 0;
            for (int i = 1; i < attempts; i++)
            {
                int uncappedBackoff = (i * initialDelayMs) / 1000;
                if (uncappedBackoff > maxBackoffCapPerIteration)
                {
                    clampedIterations++;
                }

                expectedTotalBackoff += Math.Min(uncappedBackoff, maxBackoffCapPerIteration);
            }

            int expectedTotalTimeout = explicitTimeout + AppConfig.ScmTimeoutBufferSeconds + expectedTotalPreLaunch + expectedTotalBackoff;

            // Act
            int actualTimeout = ServiceHelper.CalculateStartTimeout(
                 configuredTimeout: explicitTimeout,
                 preLaunchTimeoutSeconds: preLaunchTimeout,
                 preLaunchRetryAttempts: highRetryAttempts);

            // Assert
            Assert.True(clampedIterations >= 2, "The arrange step must drive at least two iterations above the cap, otherwise the clamp is not exercised.");
            Assert.Equal(expectedTotalTimeout, actualTimeout);
        }

        [Fact]
        public void CalculateStartTimeout_TotalExceedingIntRange_SaturatesToIntMaxValue()
        {
            // Arrange
            // The long total (attempts * preLaunchTimeout) exceeds int range; the method must
            // clamp on the way back to int rather than let the unchecked narrowing wrap.
            int highTimeout = int.MaxValue / 2;
            int highAttempts = 3;

            // Act
            int result = ServiceHelper.CalculateStartTimeout(30, highTimeout, highAttempts);

            // Assert
            // Without the Math.Min clamp the cast would wrap to a small or negative second count,
            // and TimeSpan.FromSeconds would then make the start wait expire immediately.
            Assert.Equal(int.MaxValue, result);
        }

        [Fact]
        public void CalculateStartTimeout_NegativeRetryAttempts_NormalizesToZeroAttempts()
        {
            // Arrange
            int negativeAttempts = -5; // Malformed payload input parameters baseline check
            int preLaunchTimeout = 10;

            int expectedTimeout = AppConfig.DefaultServiceStartTimeoutSeconds +
                                  AppConfig.ScmTimeoutBufferSeconds +
                                  preLaunchTimeout;

            // Act
            int actualTimeout = ServiceHelper.CalculateStartTimeout(
                null,
                preLaunchTimeout,
                negativeAttempts);

            // Assert
            Assert.Equal(expectedTimeout, actualTimeout);
        }

        #endregion

        #region CalculateStopTimeout Tests

        [Fact]
        public void CalculateStopTimeout_WithNullConfiguredAndNullPrevious_ReturnsFloorPlusBuffer()
        {
            // Arrange & Act
            int expected = AppConfig.DefaultStopTimeout + AppConfig.ScmTimeoutBufferSeconds;
            int actual = ServiceHelper.CalculateStopTimeout(null, null);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStopTimeout_WithPreviousAboveMax_ClampsToMaxStopTimeout()
        {
            // Arrange
            int expected = AppConfig.MaxStopTimeout + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(null, AppConfig.MaxStopTimeout + 600);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStopTimeout_WithConfiguredExactlyEqualToFloor_UsesFloorBaseline()
        {
            // Arrange: pins the returned value when configuredTimeout equals the floor
            // (both ternary branches yield the floor there, so no comparison operator is being tested)
            int floor = AppConfig.DefaultStopTimeout;
            int expected = floor + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(floor, null);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(120, 30, 120)]  // Configured duration wins over historical
        [InlineData(30, 120, 120)]  // Historical duration wins over configured
        public void CalculateStopTimeout_UsesHigherOfConfiguredAndPrevious(int configured, int previous, int expectedBaseline)
        {
            // Arrange
            int expected = expectedBaseline + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(configured, previous);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStopTimeout_WithPreStopHookTimeout_IncludesPreStopInTotal()
        {
            // Arrange
            int preStopTimeout = 15;
            int expected = AppConfig.DefaultStopTimeout + AppConfig.ScmTimeoutBufferSeconds + preStopTimeout;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(null, null, preStopTimeout);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStopTimeout_NegativePreStopTimeout_NormalizesToZero()
        {
            // Arrange
            int expected = AppConfig.DefaultStopTimeout + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(null, null, -30);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void CalculateStopTimeout_WithFloorOverride_HonorsCustomFloor()
        {
            // Arrange
            int floorOverride = 60;
            int expected = floorOverride + AppConfig.ScmTimeoutBufferSeconds;

            // Act
            int actual = ServiceHelper.CalculateStopTimeout(null, null, preStopTimeout: 0, floorOverride: floorOverride);

            // Assert
            Assert.Equal(expected, actual);
        }

        #endregion

        #region ResolvePreStopTimeout Tests

        [Fact]
        public void ResolvePreStopTimeout_NullService_ReturnsZero()
        {
            // Arrange
            ServiceDto? service = null;

            // Act
            int result = ServiceHelper.ResolvePreStopTimeout(service);

            // Assert
            Assert.Equal(0, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ResolvePreStopTimeout_NullOrEmptyPreStopExecutablePath_ReturnsZero(string? path)
        {
            // Arrange
            var service = new ServiceDto
            {
                PreStopExecutablePath = path,
                PreStopTimeoutSeconds = 30
            };

            // Act
            int result = ServiceHelper.ResolvePreStopTimeout(service);

            // Assert
            Assert.Equal(0, result);
        }

        [Fact]
        public void ResolvePreStopTimeout_ExecutablePathProvidedAndTimeoutConfigured_ReturnsConfiguredTimeout()
        {
            // Arrange
            var service = new ServiceDto
            {
                PreStopExecutablePath = @"C:\Scripts\pre-stop.bat",
                PreStopTimeoutSeconds = 45
            };

            // Act
            int result = ServiceHelper.ResolvePreStopTimeout(service);

            // Assert
            Assert.Equal(45, result);
        }

        [Fact]
        public void ResolvePreStopTimeout_ExecutablePathProvidedAndTimeoutNull_ReturnsDefaultPreStopTimeout()
        {
            // Arrange
            var service = new ServiceDto
            {
                PreStopExecutablePath = @"C:\Scripts\pre-stop.bat",
                PreStopTimeoutSeconds = null
            };

            // Act
            int result = ServiceHelper.ResolvePreStopTimeout(service);

            // Assert
            Assert.Equal(AppConfig.DefaultPreStopTimeoutSeconds, result);
        }

        #endregion

        #region ResolvePreLaunchTimeout Tests

        [Fact]
        public void ResolvePreLaunchTimeout_NullService_ReturnsZero()
        {
            // Arrange
            ServiceDto? service = null;

            // Act
            int result = ServiceHelper.ResolvePreLaunchTimeout(service);

            // Assert
            Assert.Equal(0, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ResolvePreLaunchTimeout_NullOrEmptyPreLaunchExecutablePath_ReturnsZero(string? path)
        {
            // Arrange
            var service = new ServiceDto
            {
                PreLaunchExecutablePath = path,
                PreLaunchTimeoutSeconds = 30
            };

            // Act
            int result = ServiceHelper.ResolvePreLaunchTimeout(service);

            // Assert
            Assert.Equal(0, result);
        }

        [Fact]
        public void ResolvePreLaunchTimeout_ExecutablePathProvidedAndTimeoutConfigured_ReturnsConfiguredTimeout()
        {
            // Arrange
            var service = new ServiceDto
            {
                PreLaunchExecutablePath = @"C:\Scripts\pre-launch.bat",
                PreLaunchTimeoutSeconds = 45
            };

            // Act
            int result = ServiceHelper.ResolvePreLaunchTimeout(service);

            // Assert
            Assert.Equal(45, result);
        }

        [Fact]
        public void ResolvePreLaunchTimeout_ExecutablePathProvidedAndTimeoutNull_ReturnsDefaultPreLaunchTimeout()
        {
            // Arrange
            var service = new ServiceDto
            {
                PreLaunchExecutablePath = @"C:\Scripts\pre-launch.bat",
                PreLaunchTimeoutSeconds = null
            };

            // Act
            int result = ServiceHelper.ResolvePreLaunchTimeout(service);

            // Assert
            Assert.Equal(AppConfig.DefaultPreLaunchTimeoutSeconds, result);
        }

        #endregion

        #region WrapperExecutableNames Tests

        [Fact]
        public void WrapperExecutableNames_ListsTheServiceWrappersOfBothBuilds()
        {
            // Arrange
            var expected = new[] { "Servy.Service.exe", "Servy.Service.CLI.exe", "Servy.Service.Net48.exe", "Servy.Service.CLI.Net48.exe" };

            // Act
            var actual = ServiceHelper.WrapperExecutableNames;

            // Assert
            Assert.Equal(expected.OrderBy(n => n, StringComparer.Ordinal), actual.OrderBy(n => n, StringComparer.Ordinal));
            Assert.Contains(AppConfig.ServyServiceUIExe, actual);
            Assert.Contains(AppConfig.ServyServiceCLIExe, actual);
        }

        #endregion
    }
}
