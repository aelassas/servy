using Moq;
using Servy.Core.Common;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Native;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System.ServiceProcess;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Core.UnitTests.Services
{
    /// <summary>
    /// Covers the "Preserve service state across system reboots" option (#8384): the explicit Start, Restart and Stop
    /// helpers of <see cref="ServiceManager"/> keep the Service Control Manager's startup type in step with the action,
    /// and an install or update with the option on applies the startup type that matches the service's live status.
    /// </summary>
    [Collection(LoggerCollection.Name)] // the warnings are read back from the static Logger
    public class ServiceManagerPreserveStateTests : IDisposable
    {
        private const string ServiceName = "PreservedService";

        /// <summary>
        /// Matches <see cref="IWindowsServiceApi.ChangeServiceConfig2(SafeServiceHandle, uint, ref SERVICE_DELAYED_AUTO_START_INFO)"/>
        /// so a test can record the delayed auto-start flag it is given.
        /// </summary>
        /// <param name="hService">The service handle.</param>
        /// <param name="dwInfoLevel">The configuration level.</param>
        /// <param name="lpInfo">The delayed auto-start information.</param>
        private delegate void DelayedAutoStartCallback(SafeServiceHandle hService, uint dwInfoLevel, ref SERVICE_DELAYED_AUTO_START_INFO lpInfo);

        private readonly FakeServiceHandles _handles = new FakeServiceHandles();
        private readonly Mock<IWindowsServiceApi> _windowsServiceApi = new Mock<IWindowsServiceApi>();
        private readonly Mock<IWin32ErrorProvider> _win32ErrorProvider = new Mock<IWin32ErrorProvider>();
        private readonly Mock<IServiceRepository> _serviceRepository = new Mock<IServiceRepository>();
        private readonly Mock<IServiceControllerWrapper> _controller = new Mock<IServiceControllerWrapper>();
        private readonly List<string> _calls = new List<string>();
        private readonly ServiceManager _serviceManager;
        private ServiceControllerStatus _status = ServiceControllerStatus.Stopped;
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        /// <summary>
        /// Arranges a Service Control Manager that records, in order, every startup type change, delayed auto-start flag,
        /// start and stop it receives.
        /// </summary>
        public ServiceManagerPreserveStateTests()
        {
            _windowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(123));
            _windowsServiceApi.Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), ServiceName, It.IsAny<uint>())).Returns(() => _handles.Service(456));
            ArrangeChangeServiceConfig(succeeds: true);
            _windowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny))
                .Callback(new DelayedAutoStartCallback((SafeServiceHandle h, uint level, ref SERVICE_DELAYED_AUTO_START_INFO info) => _calls.Add($"delayed:{info.fDelayedAutostart}")))
                .Returns(true);
            _windowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny)).Returns(true);
            _windowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>())).Returns(true);

            _controller.Setup(c => c.Status).Returns(() => _status);
            _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.Running; });
            _controller.Setup(c => c.Stop()).Callback(() => { _calls.Add("Stop"); _status = ServiceControllerStatus.Stopped; });

            _serviceRepository.Setup(x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

            _serviceManager = new ServiceManager(
                _ => _controller.Object,
                new Mock<IServiceControllerProvider>().Object,
                _windowsServiceApi.Object,
                _win32ErrorProvider.Object,
                _serviceRepository.Object)
            {
                // Every poll moves the clock past any timeout, so a wait that cannot succeed ends at once
                UtcNow = () => _now,
                DelayAsync = (_, _) => { _now = _now.AddHours(1); return Task.CompletedTask; },
            };
        }

        /// <summary>
        /// Frees the fake native handles.
        /// </summary>
        public void Dispose() => _handles.Dispose();

        /// <summary>
        /// Arranges <c>ChangeServiceConfig</c> to record the start type it is given and to succeed or fail.
        /// </summary>
        /// <param name="succeeds">What <c>ChangeServiceConfig</c> returns.</param>
        private void ArrangeChangeServiceConfig(bool succeeds)
        {
            _windowsServiceApi
                .Setup(x => x.ChangeServiceConfig(
                    It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback((SafeServiceHandle h, uint type, uint start, uint error, string? b, string? g, IntPtr t, string? d, string? a, string? p, string? n) =>
                    _calls.Add($"config:{StartTypeName(start)}"))
                .Returns(succeeds);
        }

        /// <summary>
        /// Names a native start type the way the recorded calls spell it.
        /// </summary>
        /// <param name="start">The <c>dwStartType</c> passed to <c>ChangeServiceConfig</c>.</param>
        /// <returns><c>Auto</c>, <c>Manual</c>, <c>NoChange</c>, or the number.</returns>
        private static string StartTypeName(uint start)
        {
            switch (start)
            {
                case SERVICE_AUTO_START: return "Auto";
                case SERVICE_DEMAND_START: return "Manual";
                case SERVICE_NO_CHANGE: return "NoChange";
                default: return start.ToString();
            }
        }

        /// <summary>
        /// Arranges the stored service row.
        /// </summary>
        /// <param name="preserve">The stored <see cref="ServiceDto.PreserveServiceState"/>.</param>
        /// <param name="preservedStartupType">The stored <see cref="ServiceDto.PreservedStartupType"/>.</param>
        private void ArrangeStoredService(bool? preserve, ServiceStartType? preservedStartupType = null)
        {
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto
                {
                    Name = ServiceName,
                    StartupType = (int)ServiceStartType.Automatic,
                    PreserveServiceState = preserve,
                    PreservedStartupType = (int?)preservedStartupType,
                });
        }

        #region Start

        [Theory]
        [InlineData(ServiceStartType.Automatic, "False")]
        [InlineData(ServiceStartType.AutomaticDelayedStart, "True")]
        [InlineData(ServiceStartType.Manual, "False")]
        public async Task StartPreservingState_OptionOn_AppliesThePreservedAutomaticTypeBeforeTheStart(ServiceStartType stored, string delayed)
        {
            // Arrange: Manual stored in the preserved column is normalized to Automatic
            ArrangeStoredService(true, stored);

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the startup type goes to the SCM first, so a Disabled service can start
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "config:Auto", $"delayed:{delayed}", "Start" }, _calls);
            _serviceRepository.Verify(x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task StartPreservingState_StartFails_RevertsTheStartupTypeToManual()
        {
            // Arrange: the service falls back to Stopped during its start
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.Stopped; });

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(new[] { "config:Auto", "delayed:True", "Start", "config:Manual" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_StartTimesOutWhileStillStarting_KeepsTheAutomaticType()
        {
            // Arrange: the start control is accepted, but the service is still StartPending when the budget runs out
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.StartPending; });

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the timeout is reported, and the service that may still reach Running keeps its automatic type (#8579)
            Assert.False(result.IsSuccess);
            Assert.Equal(new[] { "config:Auto", "delayed:True", "Start" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_ServiceReachesRunningRightAfterTheTimeout_KeepsTheAutomaticType()
        {
            // Arrange: the wait gives up on StartPending, and the service is Running once the start has released its controller
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.StartPending; });
            _controller.Setup(c => c.Dispose()).Callback(() => _status = ServiceControllerStatus.Running);

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the timeout is still reported, and the running service keeps its automatic type (#8579)
            Assert.False(result.IsSuccess);
            Assert.Equal(new[] { "config:Auto", "delayed:True", "Start" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_StartupTypeChangeFails_StillStartsAndSucceeds()
        {
            // Arrange
            ArrangeStoredService(true);
            ArrangeChangeServiceConfig(succeeds: false);

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: a startup type that could not be set is a logged warning, not a failed start
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "config:Auto", "Start" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_RepositoryReadFails_FallsBackToAPlainStart()
        {
            // Arrange: the option lookup fails, the plain start's own read answers
            _serviceRepository.SetupSequence(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("database locked"))
                .ReturnsAsync(new ServiceDto { Name = ServiceName, PreserveServiceState = true, PreservedStartupType = (int)ServiceStartType.Automatic });

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: no startup type change, just the start
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Start" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_RepositoryReadCancelled_Propagates()
        {
            // Arrange: only the first read is cancelled, so a swallowed cancellation would go on to start the service
            _serviceRepository.SetupSequence(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException())
                .ReturnsAsync(new ServiceDto { Name = ServiceName, PreserveServiceState = true });

            // Act & Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Empty(_calls);
        }

        [Fact]
        public async Task StartPreservingState_CancelledWhileStarting_RevertsTheStartupTypeToManual()
        {
            // Arrange: the service stays StartPending and the caller cancels during the wait for Running
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            using (var cts = new CancellationTokenSource())
            {
                _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.StartPending; cts.Cancel(); });
                _serviceManager.DelayAsync = (delay, token) => { token.ThrowIfCancellationRequested(); return Task.CompletedTask; };

                // Act
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: cts.Token));
            }

            // Assert: the automatic type applied before the start is taken back
            Assert.Equal(new[] { "config:Auto", "delayed:True", "Start", "config:Manual" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_ScmCannotBeOpened_StillStartsWithoutChangingTheStartupType()
        {
            // Arrange
            ArrangeStoredService(true);
            _windowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(0));

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Start" }, _calls);
        }

        [Fact]
        public async Task StartPreservingState_ServiceCannotBeOpenedForConfig_StillStartsWithoutChangingTheStartupType()
        {
            // Arrange
            ArrangeStoredService(true);
            _windowsServiceApi.Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), ServiceName, It.IsAny<uint>())).Returns(() => _handles.Service(0));

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Start" }, _calls);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(null)]
        public async Task StartPreservingState_OptionOff_IsAPlainStart(bool? preserve)
        {
            // Arrange
            ArrangeStoredService(preserve, ServiceStartType.AutomaticDelayedStart);

            // Act
            var result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Start" }, _calls);
        }

        #endregion

        #region Stop

        [Fact]
        public async Task StopPreservingState_OptionOn_SetsManualOnceTheServiceHasStopped()
        {
            // Arrange
            ArrangeStoredService(true);
            _status = ServiceControllerStatus.Running;

            // Act
            var result = await _serviceManager.StopServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Stop", "config:Manual" }, _calls);
            _serviceRepository.Verify(x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task StopPreservingState_StopTimesOut_LeavesTheStartupTypeUnchanged()
        {
            // Arrange: the service never leaves StopPending
            ArrangeStoredService(true);
            _status = ServiceControllerStatus.Running;
            _controller.Setup(c => c.Stop()).Callback(() => { _calls.Add("Stop"); _status = ServiceControllerStatus.StopPending; });

            // Act
            var result = await _serviceManager.StopServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(new[] { "Stop" }, _calls);
        }

        [Fact]
        public async Task StopPreservingState_ScmThrows_StillStopsAndSucceeds()
        {
            // Arrange: the Manual change after the stop throws
            ArrangeStoredService(true);
            _status = ServiceControllerStatus.Running;
            _windowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Throws(new InvalidOperationException("SCM unavailable"));

            // Act
            var result = await _serviceManager.StopServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: a startup type that could not be set never fails the stop
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Stop" }, _calls);
        }

        [Fact]
        public async Task StopPreservingState_OptionOff_IsAPlainStop()
        {
            // Arrange
            ArrangeStoredService(false);
            _status = ServiceControllerStatus.Running;

            // Act
            var result = await _serviceManager.StopServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Stop" }, _calls);
        }

        #endregion

        #region Restart

        [Fact]
        public async Task RestartPreservingState_OptionOn_NeverSetsManualAndAppliesTheAutomaticTypeOnTheStartPhase()
        {
            // Arrange
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _status = ServiceControllerStatus.Running;

            // Act
            var result = await _serviceManager.RestartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Stop", "config:Auto", "delayed:True", "Start" }, _calls);
        }

        [Fact]
        public async Task RestartPreservingState_StoppedManualService_EndsUpRunningWithTheAutomaticType()
        {
            // Arrange: installed with the option on, so Stopped and Manual
            ArrangeStoredService(true);
            _status = ServiceControllerStatus.Stopped;

            // Act
            var result = await _serviceManager.RestartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(ServiceControllerStatus.Running, _status);
            Assert.Equal(new[] { "config:Auto", "delayed:False", "Start" }, _calls);
        }

        [Fact]
        public async Task RestartPreservingState_StartPhaseTimesOutWhileStillStarting_KeepsTheAutomaticType()
        {
            // Arrange: the stop succeeds, but the service is still StartPending when the budget of the start phase runs out
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _status = ServiceControllerStatus.Running;
            _controller.Setup(c => c.Start()).Callback(() => { _calls.Add("Start"); _status = ServiceControllerStatus.StartPending; });

            // Act
            var result = await _serviceManager.RestartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the restart reports the timeout, and the service keeps its automatic type (#8579)
            Assert.False(result.IsSuccess);
            Assert.Equal(new[] { "Stop", "config:Auto", "delayed:True", "Start" }, _calls);
        }

        [Fact]
        public async Task RestartPreservingState_OptionOff_IsAPlainRestart()
        {
            // Arrange
            ArrangeStoredService(false);
            _status = ServiceControllerStatus.Running;

            // Act
            var result = await _serviceManager.RestartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "Stop", "Start" }, _calls);
        }

        #endregion

        #region Service not stored

        [Theory]
        [InlineData("Start")]
        [InlineData("Stop")]
        [InlineData("Restart")]
        public async Task PreservingState_ServiceNotStored_FailsNamingTheServiceAndTouchesNothing(string operation)
        {
            // Arrange: the repository has no row for the service, so there is no preserved startup type to read
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // Act
            OperationResult result;
            switch (operation)
            {
                case "Start":
                    result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);
                    break;
                case "Stop":
                    result = await _serviceManager.StopServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);
                    break;
                default:
                    result = await _serviceManager.RestartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);
                    break;
            }

            // Assert: the plain operation reports the missing row, nothing reaches the SCM, and the row is read twice (option lookup, then the plain operation)
            Assert.False(result.IsSuccess);
            Assert.Contains(ServiceName, result.ErrorMessage);
            Assert.Empty(_calls);
            _serviceRepository.Verify(x => x.GetByNameAsync(ServiceName, false, It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        #endregion

        #region PreservesServiceStateAsync

        [Fact]
        public async Task PreservesServiceState_OptionOn_ReturnsTrueAndReadsTheRecordWithoutDecrypting()
        {
            // Arrange
            ArrangeStoredService(true);

            // Act
            var preserves = await _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(preserves);
            // The record is read without decrypting the stored password, with the caller's token (#8384, #8392).
            _serviceRepository.Verify(x => x.GetByNameAsync(ServiceName, false, TestContext.Current.CancellationToken), Times.Once);
            _serviceRepository.Verify(x => x.GetByNameAsync(It.IsAny<string?>(), true, It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(null)]
        public async Task PreservesServiceState_OptionOffOrUnset_ReturnsFalse(bool? preserve)
        {
            // Arrange
            ArrangeStoredService(preserve);

            // Act
            var preserves = await _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(preserves);
        }

        [Fact]
        public async Task PreservesServiceState_ServiceNotStored_ReturnsFalse()
        {
            // Arrange
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // Act
            var preserves = await _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(preserves);
        }

        [Fact]
        public async Task PreservesServiceState_RecordCannotBeRead_ReturnsFalseInsteadOfThrowing()
        {
            // Arrange
            // A repository that cannot be read keeps the Disabled pre-check of the front ends rather than failing them on the read.
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("database is locked"));

            // Act
            var preserves = await _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(preserves);
        }

        [Fact]
        public async Task PreservesServiceState_ReadCancelled_PropagatesOperationCanceledException()
        {
            // Arrange
            // A cancelled read must propagate, not be swallowed into the "keep the check" warning path (#8390, #8391).
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act
            Func<Task> act = () => _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);

            // Assert
            await Assert.ThrowsAsync<OperationCanceledException>(act);
        }

        #endregion

        #region Logged warnings and the name guard

        [Fact]
        public async Task StartPreservingState_DelayedAutoStartFlagFails_StillStartsAndLogsTheFlagWarning()
        {
            // Arrange: the startup type is accepted but the delayed auto-start flag is refused
            ArrangeStoredService(true, ServiceStartType.AutomaticDelayedStart);
            _windowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny))
                .Returns(false);
            OperationResult? result = null;

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);
            });

            // Assert: a flag that could not be set is a logged warning, not a failed start
            Assert.NotNull(result);
            Assert.True(result!.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "config:Auto", "Start" }, _calls);
            Assert.Contains($"Could not set the delayed auto-start flag of service '{ServiceName}' for AutomaticDelayedStart", log);
        }

        [Fact]
        public async Task PreservesServiceState_RecordCannotBeRead_LogsTheKeepTheDisabledCheckWarning()
        {
            // Arrange
            _serviceRepository.Setup(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("database is locked"));
            var preserves = true;

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                preserves = await _serviceManager.PreservesServiceStateAsync(ServiceName, TestContext.Current.CancellationToken);
            });

            // Assert
            Assert.False(preserves);
            Assert.Contains($"[WARN] | Could not read whether service '{ServiceName}' preserves its state across reboots; keeping the Disabled check.", log);
            Assert.Contains("database is locked", log);
        }

        [Fact]
        public async Task StartPreservingState_RecordCannotBeRead_LogsTheRunThePlainOperationWarning()
        {
            // Arrange: the option lookup fails, the plain start's own read answers
            _serviceRepository.SetupSequence(x => x.GetByNameAsync(ServiceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("database is locked"))
                .ReturnsAsync(new ServiceDto { Name = ServiceName });
            OperationResult? result = null;

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                result = await _serviceManager.StartServicePreservingStateAsync(ServiceName, cancellationToken: TestContext.Current.CancellationToken);
            });

            // Assert
            Assert.NotNull(result);
            Assert.True(result!.IsSuccess, result.ErrorMessage);
            Assert.Contains($"[WARN] | Could not read whether service '{ServiceName}' preserves its state across reboots; running the plain operation.", log);
            Assert.Contains("database is locked", log);
        }

        [Theory]
        [InlineData("Start", null)]
        [InlineData("Start", "")]
        [InlineData("Start", "   ")]
        [InlineData("Stop", null)]
        [InlineData("Stop", "   ")]
        [InlineData("Restart", null)]
        [InlineData("Restart", "   ")]
        public async Task PreservingState_BlankServiceName_ThrowsBeforeReadingTheRepository(string operation, string? blankName)
        {
            // Arrange
            Func<Task<OperationResult>> act = () => operation switch
            {
                "Start" => _serviceManager.StartServicePreservingStateAsync(blankName, cancellationToken: TestContext.Current.CancellationToken),
                "Stop" => _serviceManager.StopServicePreservingStateAsync(blankName, cancellationToken: TestContext.Current.CancellationToken),
                _ => _serviceManager.RestartServicePreservingStateAsync(blankName, cancellationToken: TestContext.Current.CancellationToken),
            };

            // Act
            var ex = await Assert.ThrowsAsync<ArgumentException>(act);

            // Assert: the guard in the preserved-type lookup answers, not the plain operation's own check. Both throw the same
            // lower-case message, so the message cannot tell them apart; the repository read that never happens does.
            Assert.Equal("serviceName", ex.ParamName);
            Assert.StartsWith("service name cannot be null or whitespace.", ex.Message, StringComparison.Ordinal);
            _serviceRepository.Verify(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(_calls);
        }

        #endregion

        #region Install and update

        /// <summary>
        /// Creates install options with the option on.
        /// </summary>
        /// <param name="preservedStartupType">The configured automatic startup type.</param>
        /// <returns>The options.</returns>
        private static InstallServiceOptions CreatePreservingOptions(ServiceStartType preservedStartupType)
        {
            return new InstallServiceOptions
            {
                ServiceName = ServiceName,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartType = ServiceStartType.Disabled,
                PreserveServiceState = true,
                PreservedStartupType = preservedStartupType,
            };
        }

        [Fact]
        public async Task Install_OptionOnNewService_CreatesItManualAndStoresTheAutomaticType()
        {
            // Arrange
            uint createdStartType = 0;
            _windowsServiceApi.Setup(x => x.CreateService(
                    It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(),
                    It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(),
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback((SafeScmHandle s, string n, string dn, uint access, uint type, uint start, uint error, string? b, string? g, IntPtr t, string? d, string? a, string? p) => createdStartType = start)
                .Returns(() => _handles.Service(456));
            _serviceRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);
            ServiceDto? saved = null;
            _serviceRepository.Setup(x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, bool, bool, CancellationToken>((dto, _, _, _) => saved = dto).ReturnsAsync(1);

            // Act
            var result = await _serviceManager.InstallServiceAsync(CreatePreservingOptions(ServiceStartType.AutomaticDelayedStart), TestContext.Current.CancellationToken);

            // Assert: Manual in the SCM, no delayed flag, and the configured automatic variant in Servy.db
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal((uint)SERVICE_DEMAND_START, createdStartType);
            Assert.DoesNotContain(_calls, c => c.StartsWith("delayed:", StringComparison.Ordinal));
            Assert.NotNull(saved);
            Assert.True(saved!.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, saved.PreservedStartupType);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, saved.StartupType);
        }

        [Theory]
        [InlineData(ServiceControllerStatus.Running, "config:Auto", "delayed:True")]
        [InlineData(ServiceControllerStatus.Stopped, "config:Manual", "delayed:False")]
        [InlineData(ServiceControllerStatus.StartPending, "config:NoChange", null)]
        [InlineData(ServiceControllerStatus.StopPending, "config:NoChange", null)]
        [InlineData(ServiceControllerStatus.Paused, "config:NoChange", null)]
        public async Task Install_OptionOnExistingService_AlignsTheStartupTypeWithTheLiveStatus(ServiceControllerStatus status, string expectedConfig, string? expectedDelayed)
        {
            // Arrange
            ServiceManagerInstallArrange.ServiceAlreadyExists(_windowsServiceApi, _handles, ServiceName);
            ArrangeChangeServiceConfig(succeeds: true);
            _serviceRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);
            _status = status;

            // Act
            var result = await _serviceManager.InstallServiceAsync(CreatePreservingOptions(ServiceStartType.AutomaticDelayedStart), TestContext.Current.CancellationToken);

            // Assert: a transient or paused service keeps the startup type the SCM holds, delayed flag included
            Assert.True(result.IsSuccess, result.ErrorMessage);
            var expected = expectedDelayed == null ? new[] { expectedConfig } : new[] { expectedConfig, expectedDelayed };
            Assert.Equal(expected, _calls);
        }

        [Fact]
        public async Task Install_OptionOnExistingService_StatusCannotBeRead_LeavesTheStartupTypeUnchanged()
        {
            // Arrange: an existing service whose controller cannot report a status, so GetServiceStatus returns null
            ServiceManagerInstallArrange.ServiceAlreadyExists(_windowsServiceApi, _handles, ServiceName);
            ArrangeChangeServiceConfig(succeeds: true);
            _serviceRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);
            _controller.Setup(c => c.Status).Throws(new InvalidOperationException($"Service {ServiceName} was not found on computer '.'."));
            OperationResult? result = null;

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                result = await _serviceManager.InstallServiceAsync(CreatePreservingOptions(ServiceStartType.AutomaticDelayedStart), TestContext.Current.CancellationToken);
            });

            // Assert: the SCM keeps its startup type and delayed flag, and the unknown-state line is logged, followed by a line that claims no operation in progress (#8432)
            Assert.NotNull(result);
            Assert.True(result!.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "config:NoChange" }, _calls);
            Assert.Contains($"Service '{ServiceName}' is in an unknown state; its startup type is left unchanged (PreserveServiceState).", log);
            Assert.Contains($"Startup type of existing service '{ServiceName}' left unchanged: its live status is neither Running nor Stopped (PreserveServiceState).", log);
        }

        #endregion
    }
}
