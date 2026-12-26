using Microsoft.Extensions.DependencyInjection;
using Moq;
using Servy.Core.Data;
using Servy.Core.Helpers;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Services;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Helper = Servy.Testing.Helper;
using Servy.Manager.Resources;

namespace Servy.Manager.UnitTests.ViewModels
{
    [Collection(AmbientTestCollection.Name)]
    public class PerformanceViewModelTests : IDisposable
    {
        private readonly Mock<IServiceRepository> _mockServiceRepository;
        private readonly Mock<IServiceCommands> _mockServiceCommands;
        private readonly Mock<IAppConfiguration> _mockAppConfig;
        private readonly Mock<ICursorService> _mockCursorService;
        private readonly Mock<IProcessHelper> _mockProcessHelper;
        private readonly Mock<IProcessKiller> _mockProcessKiller;
        private readonly Mock<IUiDispatcher> _mockUiDispatcher;

        // Track generated SUT view model instances to enforce complete memory containment cleanup
        private readonly TrackedViewModels _allocatedViewModels = new TrackedViewModels();

        public PerformanceViewModelTests()
        {
            _mockServiceRepository = new Mock<IServiceRepository>();
            _mockServiceCommands = new Mock<IServiceCommands>();
            _mockAppConfig = new Mock<IAppConfiguration>();
            _mockCursorService = new Mock<ICursorService>();
            _mockProcessHelper = new Mock<IProcessHelper>();
            _mockUiDispatcher = new Mock<IUiDispatcher>();
            _mockProcessKiller = new Mock<IProcessKiller>();

            // InitTimer() reads PerformanceRefreshIntervalMs; give it a sane interval
            _mockAppConfig.Setup(c => c.PerformanceRefreshIntervalMs).Returns(1000);

            // Stub out formatting helpers to return predictable metric text
            _mockProcessHelper.Setup(p => p.FormatCpuUsage(It.IsAny<double>())).Returns("15%");
            _mockProcessHelper.Setup(p => p.FormatRamUsage(It.IsAny<long>())).Returns("120 MB");
        }

        private PerformanceViewModel CreateViewModel()
        {
            var vm = new PerformanceViewModel(
                _mockServiceRepository.Object,
                _mockServiceCommands.Object,
                _mockAppConfig.Object,
                _mockCursorService.Object,
                _mockProcessHelper.Object,
                _mockUiDispatcher.Object);

            _allocatedViewModels.Track(vm);
            return vm;
        }

        #region Initialization & Constructor Verification

        [Theory]
        [InlineData(0, "serviceRepository")]
        [InlineData(1, "serviceCommands")]
        [InlineData(2, "appConfig")]
        [InlineData(3, "cursorService")]
        [InlineData(4, "processHelper")]
        [InlineData(5, "uiDispatcher")]
        public void Constructor_NullGuards_ThrowsArgumentNullException(int nullIndex, string expectedParamName)
        {
            // Arrange & Act & Assert
            Helper.RunOnSTA(() =>
            {
                var ex = Assert.Throws<ArgumentNullException>(() => new PerformanceViewModel(
                    nullIndex == 0 ? null! : _mockServiceRepository.Object,
                    nullIndex == 1 ? null! : _mockServiceCommands.Object,
                    nullIndex == 2 ? null! : _mockAppConfig.Object,
                    nullIndex == 3 ? null! : _mockCursorService.Object,
                    nullIndex == 4 ? null! : _mockProcessHelper.Object,
                    nullIndex == 5 ? null! : _mockUiDispatcher.Object));

                Assert.Equal(expectedParamName, ex.ParamName);
            }, createApp: true);
        }

        [Fact]
        public void DesignTimeConstructor_InitializesEmptyGraphCollections()
        {
            // Arrange & Act
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var dtViewModel = new PerformanceViewModel())
                {
                    _allocatedViewModels.Track(dtViewModel);

                    // Assert
                    // Verify basic structural state and clean empty graph collection initialization
                    Assert.Equal(Strings.Text_NotAvailable, dtViewModel.Pid);
                    Assert.NotNull(dtViewModel.CpuPointCollection);
                    Assert.NotNull(dtViewModel.RamPointCollection);
                    Assert.Empty(dtViewModel.CpuPointCollection);
                    Assert.Empty(dtViewModel.RamPointCollection);
                }
            }, createApp: true);
        }

        #endregion

        #region Mutation & Graph Reset Behavior

        [Fact]
        public void SelectedService_ChangesSelection_ClearsBuffersAndRestartsMonitoring()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var mockService = new PerformanceService { Name = "WexflowEngine", Pid = 4321 };
                    bool propChangedFired = false;

                    vm.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName == nameof(vm.SelectedService)) propChangedFired = true;
                    };

                    // Seed points into collections to ensure buffer clearing is genuinely verified during service transitions
                    vm.CpuPointCollection.Add(new Point(1, 1));
                    vm.RamPointCollection.Add(new Point(2, 2));

                    // Act
                    vm.SelectedService = mockService;

                    // Assert - Verification Part 1: State Changes & Buffers Cleared
                    Assert.True(propChangedFired);
                    Assert.Same(mockService, vm.SelectedService);

                    // Graph buffers should be completely reset to empty points during service transitions
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Empty(vm.RamPointCollection);

                    // Assert - Verification Part 2: RestartsMonitoring
                    // Verify that the underlying monitoring lifecycle is active and tracking tokens are initialized
                    int isMonitoringFlag = TestReflection.GetField<int>(vm, "_isMonitoringFlag");
                    var timer = TestReflection.GetField<DispatcherTimer>(vm, "_timer");
                    var cancellationTokenSource = TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts");

                    Assert.Equal(1, isMonitoringFlag); // 1 flags that base class monitoring is active
                    Assert.NotNull(timer);
                    Assert.Equal(TimeSpan.FromMilliseconds(1000), timer.Interval); // PerformanceRefreshIntervalMs, not another setting
                    Assert.True(timer.IsEnabled); // The background polling loop timer is active
                    Assert.NotNull(cancellationTokenSource);
                    Assert.False(cancellationTokenSource.IsCancellationRequested); // Fresh, un-cancelled token source is active
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_SetSameReference_ShortCircuitsBranch()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "SameService" };
                    vm.SelectedService = mockService;

                    bool propertyChangedRaised = false;
                    vm.PropertyChanged += (s, e) => propertyChangedRaised = true;

                    // Act
                    vm.SelectedService = mockService;

                    // Assert
                    Assert.False(propertyChangedRaised);
                }
            }, createApp: true);
        }

        #endregion

        #region Performance Data Polling Loop (OnTickAsync) Tests

        [Fact]
        public void OnTickAsync_SelectedServiceNull_ResetsGraphLabels()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    vm.Pid = "999";
                    vm.CpuUsage = "50%";
                    vm.RamUsage = "300 MB";
                    vm.CpuPointCollection.Add(new Point(1, 1));
                    vm.RamPointCollection.Add(new Point(2, 2));

                    // Force internal state flag via reflection helper to simulate a transition away from an active tracking state
                    TestReflection.SetField(vm, "_hadSelectedService", true);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Equal(Strings.Text_NotAvailable, vm.RamUsage);
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Empty(vm.RamPointCollection);
                    Assert.False(TestReflection.GetField<bool>(vm, "_hadSelectedService"));
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_ValidService_CollectsMetricsAndHydratesPointCollections()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // 1. Establish the Synchronization Context for this STA Thread execution boundary.
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    // Stop the background DispatcherTimer to prevent concurrent automatic ticks during manual dispatcher pumping
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(2050);

                    var fakeMetrics = new ProcessMetrics(45.5, 50 * 1024 * 1024);
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(2050)).Returns(fakeMetrics);

                    // Pin formatting inputs precisely with distinguishable return strings to verify that collected metrics reach formatters rather than generic defaults
                    _mockProcessHelper.Setup(p => p.FormatCpuUsage(It.Is<double>(d => Math.Abs(d - 45.5) < 0.001))).Returns("45.5%");
                    _mockProcessHelper.Setup(p => p.FormatRamUsage(It.Is<long>(b => b == 50L * 1024 * 1024))).Returns("50 MB");

                    // Mock IUiDispatcher to invoke actions immediately on this thread
                    _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                                     .Callback<Action>(action => action())
                                     .Returns(Task.CompletedTask);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert
                    Assert.Equal("2050", vm.Pid);
                    Assert.Equal("45.5%", vm.CpuUsage);
                    Assert.Equal("50 MB", vm.RamUsage);

                    // Explicitly verify that exact metrics passed through the mock formatters
                    _mockProcessHelper.Verify(p => p.FormatCpuUsage(45.5), Times.Once);
                    _mockProcessHelper.Verify(p => p.FormatRamUsage(50L * 1024 * 1024), Times.Once);

                    Assert.NotEmpty(vm.CpuPointCollection);
                    Assert.NotEmpty(vm.CpuFillPoints);
                    Assert.NotEmpty(vm.RamPointCollection);
                    Assert.NotEmpty(vm.RamFillPoints);

                    // The metric read is preceded by one cache eviction pass for exited processes
                    _mockProcessHelper.Verify(p => p.MaintainCache(), Times.Once);
                }
            }, createApp: true);
        }

        [Fact]
        public void AddPoint_CpuPeakBelowTheFixedFloor_ScalesTheAxisAgainstThatFloor()
        {
            Helper.RunOnSTA(() =>
            {
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    // Stop the background DispatcherTimer so only the value added below reaches the buffer
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // 45.5 * GraphScaleHeadroom (1.2) is 54.6, which stays under the fixed CPU floor,
                    // so the floor - not the observed peak - is what the axis is scaled against.
                    const double cpuValue = 45.5;

                    // Act
                    TestReflection.InvokeNonPublic(vm, "AddPoint", cpuValue, MetricType.Cpu);

                    // Assert
                    // y = GraphHeight - (value / floor) * GraphHeight = 200 - (45.5 / 100) * 200 = 109.
                    // The floor is spelled out as a literal on purpose: an assertion that read the
                    // constant back would move with it and could no longer detect a change to it.
                    var point = Assert.Single(vm.CpuPointCollection);
                    Assert.Equal(109d, point.Y, 6);
                }
            }, createApp: true);
        }

        [Fact]
        public void AddPoint_CpuPeakAboveTheFixedFloor_ScalesTheAxisWithHeadroom()
        {
            Helper.RunOnSTA(() =>
            {
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    // Stop the background DispatcherTimer so only the value added below reaches the buffer
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // 90 * GraphScaleHeadroom (1.2) is 108, which beats the fixed CPU floor of 100,
                    // so the headroom product - not the floor - is what the axis is scaled against.
                    // This is the arm the floor test above cannot reach.
                    const double cpuValue = 90;

                    // Act
                    TestReflection.InvokeNonPublic(vm, "AddPoint", cpuValue, MetricType.Cpu);

                    // Assert
                    // y = GraphHeight - (value / (value * headroom)) * GraphHeight
                    //   = 200 - (90 / 108) * 200 = 33.333333.
                    // Without the headroom factor the axis would fall back to the 100 floor and y
                    // would be 20. The expected value is spelled out as a literal on purpose, for
                    // the reason the floor test above gives: an assertion that read the constants
                    // back would move with them and could no longer detect a change to them.
                    var point = Assert.Single(vm.CpuPointCollection);
                    Assert.Equal(200d / 6, point.Y, 6);
                }
            }, createApp: true);
        }

        [Fact]
        public void AddPoint_RamPeakAboveTheFixedFloor_ScalesTheAxisWithHeadroomAndClosesTheFillPolygon()
        {
            Helper.RunOnSTA(() =>
            {
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    // Stop the background DispatcherTimer so only the value added below reaches the buffer
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // 50 MB * 1.2 headroom is 60, which beats the 10 MB RAM floor, so the headroom
                    // product is the axis maximum. This is the arm the small-process test cannot reach.
                    const double ramMb = 50;

                    // Act
                    TestReflection.InvokeNonPublic(vm, "AddPoint", ramMb, MetricType.Ram);

                    // Assert
                    // y = 200 - (50 / 60) * 200 = 33.333333. Against the bare floor y would be -800,
                    // and without the headroom factor it would be 0. Literals on purpose, as in the CPU tests.
                    var point = Assert.Single(vm.RamPointCollection);
                    Assert.Equal(0d, point.X, 6);
                    Assert.Equal(200d / 6, point.Y, 6);

                    // The fill is the line plus two points on the baseline (y = GraphHeight = 200) that close
                    // the polygon: first under the last line point, then under the first one.
                    Assert.Equal(3, vm.RamFillPoints.Count);
                    Assert.Equal(point, vm.RamFillPoints[0]);
                    Assert.Equal(new Point(0, 200), vm.RamFillPoints[1]);
                    Assert.Equal(new Point(0, 200), vm.RamFillPoints[2]);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_SmallProcess_ChartsRamInMegabytesAgainstTheRamFloor()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // The PID is unchanged, so the tick charts without resetting the seeded history
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(2050);

                    // 5 MB of RAM: 5 * GraphScaleHeadroom (1.2) is 6, which stays under the 10 MB
                    // floor, so the floor is the axis maximum. The reading is given in bytes,
                    // which is the unit IProcessHelper reports.
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(2050))
                                      .Returns(new ProcessMetrics(10, 5L * 1024 * 1024));

                    _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                                     .Callback<Action>(action => action())
                                     .Returns(Task.CompletedTask);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert
                    // The history keeps its fixed capacity: the selection seeded it with 101 zeros,
                    // this sample is the 102nd value and the oldest is dequeued for it.
                    Assert.Equal(101, vm.RamPointCollection.Count);

                    // The sample is the newest value, so it is charted at the right edge:
                    // x = 100 * (GraphWidth / 100) = 400,
                    // y = GraphHeight - (5 / 10) * GraphHeight = 100.
                    // Charting the raw byte count instead of megabytes would scale the axis against
                    // the sample itself rather than the floor and put y at 33.333333 instead.
                    var last = vm.RamPointCollection[vm.RamPointCollection.Count - 1];
                    Assert.Equal(400d, last.X, 6);
                    Assert.Equal(100d, last.Y, 6);

                    // The fill polygon is the 101 line points plus two closing points on the baseline
                    // (y = GraphHeight = 200): under the last line point first, then under the first one.
                    Assert.Equal(103, vm.RamFillPoints.Count);
                    Assert.Equal(new Point(400, 200), vm.RamFillPoints[101]);
                    Assert.Equal(new Point(0, 200), vm.RamFillPoints[102]);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_ServiceStopped_ClearsPidAndDisablesCopyPidCommand()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    // Stop the background DispatcherTimer to prevent concurrent automatic ticks
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // The monitored service stopped, so the repository no longer reports a PID
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync((int?)null);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert - the running -> stopped transition clears the PID and greys out the Copy PID button
                    Assert.Null(mockService.Pid);
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                    Assert.False(vm.CopyPidCommand.CanExecute(null));

                    // The early return is what makes the branch falsifiable: no metrics are collected for a stopped service
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                    _mockProcessHelper.Verify(p => p.MaintainCache(), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_ServiceAlreadyStopped_LeavesGraphsAndLabelsUntouched()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    // The selection has no PID: the service was already stopped before this tick
                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = null };
                    vm.SelectedService = mockService;

                    // Stop the background DispatcherTimer to prevent concurrent automatic ticks
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Seed state that only ResetGraphsAndResynchronizePid would overwrite
                    vm.CpuUsage = "50%";
                    var cpuPoints = vm.CpuPointCollection;
                    var stalePoint = new Point(-1, -1);
                    cpuPoints.Add(stalePoint);

                    // The service is still stopped, so the repository reports no PID again
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync((int?)null);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert - a stopped -> stopped tick is a no-op; only the running -> stopped transition resets (#3339)
                    Assert.Null(mockService.Pid);
                    Assert.Equal("50%", vm.CpuUsage);
                    Assert.Same(cpuPoints, vm.CpuPointCollection);
                    Assert.Contains(stalePoint, vm.CpuPointCollection);
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_PidChanged_ResetsGraphsAndCollectsForTheNewPid()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Seed a point that only a graph reset can remove, so the reset is verified and not assumed
                    var stalePoint = new Point(-1, -1);
                    vm.CpuPointCollection.Add(stalePoint);
                    vm.RamPointCollection.Add(stalePoint);

                    // The service restarted, so it comes back on a different PID than the seeded one
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(9999);

                    var fakeMetrics = new ProcessMetrics(45.5, 50 * 1024 * 1024);
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(9999)).Returns(fakeMetrics);

                    _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                                     .Callback<Action>(action => action())
                                     .Returns(Task.CompletedTask);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert - the new PID is adopted and the previous process's history is not charted as the new one's
                    Assert.Equal(9999, mockService.Pid);
                    Assert.Equal("9999", vm.Pid);
                    Assert.DoesNotContain(stalePoint, vm.CpuPointCollection);
                    Assert.DoesNotContain(stalePoint, vm.RamPointCollection);

                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(9999), Times.Once);
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(2050), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_SelectionChangesDuringPidLookup_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // The user switches service while the repository call is in flight. The backing field is
                    // swapped directly so the switch does not restart the monitoring timer mid-test.
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .Callback(() => TestReflection.SetField(vm, "_selectedService",
                                               new PerformanceService { Name = "OtherService", Pid = 1 }))
                                           .ReturnsAsync(2050);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert - the superseded selection's metrics never reach the new selection's graph
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Empty(vm.CpuPointCollection);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_ValidService_PassesTheMonitoringSessionTokenToThePidLookup()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = null };
                    vm.SelectedService = mockService;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();
                    var sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Token;

                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync((int?)null);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert - the live session token, not CancellationToken.None
                    Assert.True(sessionToken.CanBeCanceled);
                    _mockServiceRepository.Verify(r => r.GetServicePidAsync("ServyDaemon", sessionToken), Times.Once);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_MonitoringCancelledBeforeMetricWalk_NeverRunsTheProcessTreeWalk()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Seed CpuUsage so the PID-changed reset raises PropertyChanged for it; that reset runs
                    // after the post-lookup drop guard and before Task.Run, which is the window to cancel in.
                    vm.CpuUsage = "50%";
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(9999);
                    vm.PropertyChanged += (sender, e) =>
                    {
                        if (e.PropertyName == nameof(vm.CpuUsage))
                            TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Cancel();
                    };

                    // Act & Assert - Task.Run sees the cancelled session token and never starts the metric walk
                    Assert.ThrowsAny<OperationCanceledException>(
                        () => PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!));
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                    _mockProcessHelper.Verify(p => p.MaintainCache(), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_MonitoringCancelledDuringPidLookup_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Seed a label that only the PID-changed branch's graph reset would overwrite
                    vm.CpuUsage = "50%";

                    // Monitoring is cancelled while the repository call is in flight, and the selection is
                    // kept, so the token term of the drop guard is the only thing that can stop this tick.
                    // The repository reports a different PID, which is what the guarded branch would adopt.
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .Callback(() => TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Cancel())
                                           .ReturnsAsync(9999);

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    task.GetAwaiter().GetResult();

                    // Assert - a tick whose monitoring session was cancelled during the PID lookup
                    // writes nothing back to the selection it was started for
                    Assert.Equal(2050, mockService.Pid);
                    Assert.Equal("50%", vm.CpuUsage);
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_MonitoringCancelledDuringMetricCollection_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(2050);

                    // Monitoring is cancelled while the metrics are being collected off the UI thread
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(2050))
                                      .Callback(() => TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Cancel())
                                      .Returns(new ProcessMetrics(45.5, 50 * 1024 * 1024));

                    _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                                     .Callback<Action>(action => action())
                                     .Returns(Task.CompletedTask);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert - metrics collected for a cancelled monitoring session are discarded
                    _mockProcessHelper.Verify(p => p.FormatCpuUsage(It.IsAny<double>()), Times.Never);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Equal(Strings.Text_NotAvailable, vm.RamUsage);
                    Assert.Empty(vm.CpuPointCollection);
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_SelectionChangesDuringMetricCollection_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                    var mockService = new PerformanceService { Name = "ServyDaemon", Pid = 2050 };
                    vm.SelectedService = mockService;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("ServyDaemon", It.IsAny<CancellationToken>()))
                                           .ReturnsAsync(2050);

                    // The user switches service while the metrics are being collected off the UI thread
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(2050))
                                      .Callback(() => TestReflection.SetField(vm, "_selectedService",
                                          new PerformanceService { Name = "OtherService", Pid = 1 }))
                                      .Returns(new ProcessMetrics(45.5, 50 * 1024 * 1024));

                    _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                                     .Callback<Action>(action => action())
                                     .Returns(Task.CompletedTask);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert - the stale service's metrics are not written into the newly selected service's graph
                    _mockProcessHelper.Verify(p => p.FormatCpuUsage(It.IsAny<double>()), Times.Never);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Equal(Strings.Text_NotAvailable, vm.RamUsage);
                    Assert.Empty(vm.CpuPointCollection);
                }
            }, createApp: true);
        }

        /// <summary>
        /// Keeps the current dispatcher pumping until <paramref name="task"/> completes, so the
        /// <see cref="Task.Run{TResult}(Func{TResult}, CancellationToken)"/> awaited inside ApplyTickAsync can finish, then observes its result.
        /// </summary>
        /// <param name="task">The tick task to await.</param>
        private static void PumpUntilCompleted(Task task)
        {
            var sw = Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                if (sw.Elapsed > TestTimeouts.CiGenerous)
                    throw new TimeoutException($"OnTickAsync did not complete within {TestTimeouts.CiGenerous.TotalSeconds:0}s.");
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(1);
            }

            task.GetAwaiter().GetResult();
        }

        #endregion

        #region Graph Snapshots of Services That Are Not Shown (#8641)

        [Fact]
        public void SelectedService_ReturnToARunningService_RestoresItsGraphsAndAppendsToThem()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - two samples for A, then two for B
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    Tick(vm, serviceA, 20, 8);
                    var shownForA = Capture(vm);

                    var serviceB = new PerformanceService { Name = "B", Pid = 200 };
                    SelectAndTick(vm, serviceB, 60, 300);
                    Tick(vm, serviceB, 70, 400);
                    var shownForB = Capture(vm);

                    // Act
                    Select(vm, serviceA);

                    // Assert - everything is back before the first new sample, and A was not polled while B was shown
                    Assert.NotEqual(shownForB, shownForA);
                    Assert.Equal(shownForA, Capture(vm));
                    Assert.Equal("100", vm.Pid);
                    Assert.True(vm.CopyPidCommand.CanExecute(null));
                    Assert.Equal(1, TestReflection.GetField<int>(vm, "_isMonitoringFlag"));
                    _mockServiceRepository.Verify(r => r.GetServicePidAsync("A", It.IsAny<CancellationToken>()), Times.Exactly(2));
                    _mockProcessHelper.Verify(p => p.GetProcessTreeMetrics(100), Times.Exactly(2));

                    // Assert - a new sample follows the old ones, on both graphs: y = 200 - value / axis maximum * 200
                    Tick(vm, serviceA, 30, 2);
                    Assert.Equal(101, vm.CpuPointCollection.Count);
                    Assert.Equal(new[] { 200d, 180d, 160d, 140d }, vm.CpuPointCollection.Skip(97).Select(point => Math.Round(point.Y, 6)));
                    Assert.Equal(101, vm.RamPointCollection.Count);
                    Assert.Equal(new[] { 200d, 100d, 40d, 160d }, vm.RamPointCollection.Skip(97).Select(point => Math.Round(point.Y, 6)));
                    Assert.Equal("30%", vm.CpuUsage);
                    Assert.Equal("2 MB", vm.RamUsage);
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_ReturnFromAStoppedService_RestoresTheGraphs()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    var shownForA = Capture(vm);

                    // Act - the stopped service is shown for one tick
                    SelectAndTick(vm, new PerformanceService { Name = "C", Pid = null }, 0, 0);
                    var shownForC = Capture(vm);
                    var pidForC = vm.Pid;
                    Select(vm, serviceA);

                    // Assert - C showed nothing, and A is back
                    Assert.Equal($"{Strings.Text_NotAvailable}|{Strings.Text_NotAvailable}||||", shownForC);
                    Assert.Equal(Strings.Text_NotAvailable, pidForC);
                    Assert.Equal(shownForA, Capture(vm));
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SelectedService_NewListItemOfTheSameService_KeepsTheGraphs(bool selectionIsClearedFirst)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    SelectAndTick(vm, new PerformanceService { Name = "ServiceA", Pid = 100 }, 10, 5);
                    var shown = Capture(vm);

                    // Act - a search replaces the items of the list; Windows ignores the case of a service name
                    if (selectionIsClearedFirst) Select(vm, null);
                    Select(vm, new PerformanceService { Name = "SERVICEA", Pid = 100 });

                    // Assert - the graphs are shown, and there is no second copy of them
                    Assert.Equal(shown, Capture(vm));
                    Assert.Empty(CachedNames(vm));
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnTickAsync_ServiceIsLeftWhileItsMetricsAreCollected_ChangesNoGraph(bool returnsBeforeTheTickEnds)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var collecting = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    var shownForA = Capture(vm);

                    // The second tick of A waits in the metric collection
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(100))
                                      .Callback(() => { collecting.Set(); release.Wait(TestTimeouts.CiGenerous); })
                                      .Returns(new ProcessMetrics(90, 900L * 1024 * 1024));
                    var staleTick = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    Assert.True(collecting.Wait(TestTimeouts.CiGenerous));

                    // Act
                    Select(vm, new PerformanceService { Name = "B", Pid = 200 });
                    var shownForB = Capture(vm);
                    if (returnsBeforeTheTickEnds) Select(vm, serviceA);
                    release.Set();
                    PumpUntilCompleted(staleTick);

                    // Assert - the late sample is neither in the graphs on screen nor in the kept ones
                    Assert.Equal(returnsBeforeTheTickEnds ? shownForA : shownForB, Capture(vm));
                    Select(vm, serviceA);
                    Assert.Equal(shownForA, Capture(vm));
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_MoreServicesThanTheCap_EvictsTheLeastRecentlyUsedOne()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - room for two services besides the one on screen
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(2);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var oldest = new PerformanceService { Name = "Oldest", Pid = 1 };
                    SelectAndTick(vm, oldest, 10, 5);
                    SelectAndTick(vm, new PerformanceService { Name = "Second", Pid = 2 }, 20, 5);
                    SelectAndTick(vm, new PerformanceService { Name = "Third", Pid = 3 }, 30, 5);
                    var beforeTheCap = CachedNames(vm);

                    // Act
                    SelectAndTick(vm, new PerformanceService { Name = "Fourth", Pid = 4 }, 40, 5);

                    // Assert - only the oldest one is gone, and it starts from zero
                    Assert.Equal(new[] { "Oldest", "Second" }, beforeTheCap);
                    Assert.Equal(new[] { "Second", "Third" }, CachedNames(vm));
                    Select(vm, oldest);
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData("Older")]
        [InlineData("OLDER")] // the service name in another case is the same service
        public void SelectedService_ReturnToAnOlderService_MakesItTheMostRecentlyUsedOne(string returnName)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - room for two services, and the older one is visited again
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(2);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    SelectAndTick(vm, new PerformanceService { Name = "Older", Pid = 1 }, 10, 5);
                    SelectAndTick(vm, new PerformanceService { Name = "Untouched", Pid = 2 }, 20, 5);
                    Select(vm, new PerformanceService { Name = returnName, Pid = 1 });
                    SelectAndTick(vm, new PerformanceService { Name = "Third", Pid = 3 }, 30, 5);

                    // Act
                    Select(vm, null);

                    // Assert
                    Assert.Equal(new[] { returnName, "Third" }, CachedNames(vm));
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_ReturnWhenEveryPlaceIsTaken_DoesNotEvictTheServiceReturnedTo()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - the only place is taken by the service the user returns to
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(1);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    var shownForA = Capture(vm);
                    SelectAndTick(vm, new PerformanceService { Name = "B", Pid = 200 }, 20, 5);

                    // Act
                    Select(vm, serviceA);

                    // Assert
                    Assert.Equal(shownForA, Capture(vm));
                    Assert.Equal(new[] { "B" }, CachedNames(vm));
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_CapIsOne_KeepsOneServiceBesidesTheOneOnScreen()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(1);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    var serviceB = new PerformanceService { Name = "B", Pid = 200 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    var shownForA = Capture(vm);
                    SelectAndTick(vm, serviceB, 20, 5);
                    var keptWhileBIsShown = CachedNames(vm);

                    // Act - back to A, then on to a third service
                    Select(vm, serviceA);
                    var shownAfterTheReturn = Capture(vm);
                    var keptWhileAIsShown = CachedNames(vm);
                    SelectAndTick(vm, new PerformanceService { Name = "C", Pid = 300 }, 30, 5);
                    var keptWhileCIsShown = CachedNames(vm);

                    // Assert - the service on screen does not count, and only the least recently used one is dropped
                    Assert.Equal(new[] { "A" }, keptWhileBIsShown);
                    Assert.Equal(shownForA, shownAfterTheReturn);
                    Assert.Equal(new[] { "B" }, keptWhileAIsShown);
                    Assert.Equal(new[] { "A" }, keptWhileCIsShown);
                    Select(vm, serviceA);
                    Assert.Equal(shownForA, Capture(vm));
                    Select(vm, serviceB);
                    Assert.Empty(vm.CpuPointCollection);
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_RunningServiceLeftBeforeItsFirstSample_TakesNoPlace()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - one place besides the service on screen, taken by a service with graphs
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(1);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    var shownForA = Capture(vm);

                    // Act - two running services are passed before either of them got a sample
                    Select(vm, new PerformanceService { Name = "B", Pid = 200 });
                    Select(vm, new PerformanceService { Name = "C", Pid = 300 });

                    // Assert - B was not kept, so A still has its place and its graphs
                    Assert.Equal(new[] { "A" }, CachedNames(vm));
                    Select(vm, serviceA);
                    Assert.Equal(shownForA, Capture(vm));
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_CapIsZero_KeepsNoGraphs()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(0);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);

                    // Act
                    Select(vm, new PerformanceService { Name = "B", Pid = 200 });

                    // Assert
                    Assert.Empty(CachedNames(vm));
                    Select(vm, serviceA);
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(null)] // stopped
        [InlineData(101)]  // restarted
        public void SelectedService_ListItemHasAnotherProcess_DropsTheKeptGraphs(int? newPid)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    SelectAndTick(vm, new PerformanceService { Name = "A", Pid = 100 }, 10, 5);
                    Select(vm, null);
                    var cachedBefore = CachedNames(vm);

                    // Act - a search found the service with another process, or without one
                    Select(vm, new PerformanceService { Name = "A", Pid = newPid });

                    // Assert - the old graphs are not shown for a moment
                    Assert.Equal(new[] { "A" }, cachedBefore);
                    Assert.Empty(CachedNames(vm));
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Empty(vm.RamPointCollection);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Equal(Strings.Text_NotAvailable, vm.RamUsage);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(false)] // while it is on screen
        [InlineData(true)]  // while another service is shown
        public void OnTickAsync_ServiceStoppedOrUninstalled_DropsItsKeptGraphs(bool whileAnotherServiceIsShown)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    if (whileAnotherServiceIsShown)
                    {
                        SelectAndTick(vm, new PerformanceService { Name = "B", Pid = 200 }, 20, 5);
                        Select(vm, serviceA);
                    }

                    // The repository returns no PID for a stopped service, nor for a missing one
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("A", It.IsAny<CancellationToken>())).ReturnsAsync((int?)null);

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert - A is empty and nothing of it is kept; the other service is not affected
                    Assert.Empty(vm.CpuPointCollection);
                    Assert.Equal(Strings.Text_NotAvailable, vm.CpuUsage);
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                    Select(vm, null);
                    Assert.Equal(whileAnotherServiceIsShown ? new[] { "B" } : new string[0], CachedNames(vm));
                }
            }, createApp: true);
        }

        [Fact]
        public void OnTickAsync_ServiceRestartedWhileAnotherIsShown_StartsNewGraphs()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                _mockAppConfig.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = new PerformanceService { Name = "A", Pid = 100 };
                    SelectAndTick(vm, serviceA, 10, 5);
                    SelectAndTick(vm, new PerformanceService { Name = "B", Pid = 200 }, 20, 5);
                    Select(vm, serviceA);
                    _mockServiceRepository.Setup(r => r.GetServicePidAsync("A", It.IsAny<CancellationToken>())).ReturnsAsync(101);
                    _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(101)).Returns(new ProcessMetrics(50, 5L * 1024 * 1024));

                    // Act
                    PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);

                    // Assert - only the sample of the new process is charted, and only its graphs are kept
                    Assert.Equal(new[] { 200d, 100d }, vm.CpuPointCollection.Skip(99).Select(point => Math.Round(point.Y, 6)));
                    Select(vm, null);
                    Assert.Equal(101, TestReflection.GetField<Dictionary<string, PerformanceSnapshot>>(vm, "_snapshots")!["A"].Pid);
                }
            }, createApp: true);
        }

        /// <summary>
        /// Selects a service and stops the timer, so only the ticks a test starts itself run.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service, or <see langword="null"/> to clear the selection.</param>
        private static void Select(PerformanceViewModel vm, PerformanceService? service)
        {
            vm.SelectedService = service;
            TestReflection.GetField<DispatcherTimer>(vm, "_timer")!.Stop();
        }

        /// <summary>
        /// Selects a service and collects one sample for it.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service; without a PID it is reported as stopped.</param>
        /// <param name="cpu">The CPU usage (%).</param>
        /// <param name="ramMb">The RAM usage (MB).</param>
        private void SelectAndTick(PerformanceViewModel vm, PerformanceService service, int cpu, int ramMb)
        {
            Select(vm, service);
            Tick(vm, service, cpu, ramMb);
        }

        /// <summary>
        /// Collects one sample for the selected service.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The selected service; without a PID it is reported as stopped.</param>
        /// <param name="cpu">The CPU usage (%).</param>
        /// <param name="ramMb">The RAM usage (MB).</param>
        private void Tick(PerformanceViewModel vm, PerformanceService service, int cpu, int ramMb)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

            _mockServiceRepository.Setup(r => r.GetServicePidAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(service.Pid);
            if (service.Pid != null)
            {
                _mockProcessHelper.Setup(p => p.GetProcessTreeMetrics(service.Pid.Value)).Returns(new ProcessMetrics(cpu, ramMb * 1024L * 1024));
            }
            _mockProcessHelper.Setup(p => p.FormatCpuUsage(It.IsAny<double>())).Returns<double>(value => $"{value:0}%");
            _mockProcessHelper.Setup(p => p.FormatRamUsage(It.IsAny<long>())).Returns<long>(value => $"{value / 1024 / 1024} MB");

            PumpUntilCompleted((Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!);
        }

        /// <summary>
        /// Writes the labels and all points of both graphs as one text, so two moments can be compared.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <returns>The CPU label, the RAM label, the CPU line and fill, and the RAM line and fill, separated by <c>|</c>.</returns>
        private static string Capture(PerformanceViewModel vm)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return string.Join("|", vm.CpuUsage, vm.RamUsage,
                vm.CpuPointCollection.ToString(culture), vm.CpuFillPoints.ToString(culture),
                vm.RamPointCollection.ToString(culture), vm.RamFillPoints.ToString(culture));
        }

        /// <summary>
        /// Gets the names of the services whose graphs are kept, in alphabetical order.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <returns>The service names.</returns>
        private static string[] CachedNames(PerformanceViewModel vm)
        {
            return TestReflection.GetField<Dictionary<string, PerformanceSnapshot>>(vm, "_snapshots")!.Keys.OrderBy(name => name).ToArray();
        }

        #endregion

        #region Command Processing & Clear Framework Flags

        [Fact]
        public async Task CopyPidCommand_ValidSelection_InvokesDownstreamCommands()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange
                    var mockService = new PerformanceService { Name = "ActiveService", Pid = 8888 };
                    vm.SelectedService = mockService;

                    // Act
                    await vm.CopyPidCommand.ExecuteAsync(null);

                    // Assert
                    _mockServiceCommands.Verify(c => c.CopyPidAsync(It.Is<Service>(s => s.Name == "ActiveService" && s.Pid == 8888), It.IsAny<CancellationToken>()), Times.Once);
                }
            }, createApp: true);
        }

        #endregion

        #region Advanced Code-Gap Coverage (CreateServiceItem)

        [Fact]
        public void CreateServiceItem_ValidServiceInput_MapsToPerformanceServiceWithMatchingNameAndPid()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service { Name = "EngineService", Pid = 4321 };

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "CreateServiceItem", service);

                    // Assert
                    var item = Assert.IsType<PerformanceService>(result);
                    Assert.Equal("EngineService", item.Name);
                    Assert.Equal(4321, item.Pid);
                }
            });
        }

        [Fact]
        public void CreateServiceItem_NullServiceInput_ReturnsInstanceWithNullFields()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(services => services.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Act
                    // The override tolerates a null row via ?. - closed #2843 changed this from throwing,
                    // so the tolerant behaviour is pinned separately from the valid-input mapping.
                    var result = TestReflection.InvokeNonPublic(vm, "CreateServiceItem", (Service?)null);

                    // Assert
                    var item = Assert.IsType<PerformanceService>(result);
                    Assert.Null(item.Name);
                    Assert.Null(item.Pid);
                }
            });
        }

        #endregion

        #region Disposal & Teardown

        /// <summary>
        /// Explicit test fixture teardown sequence to purge in-flight background CTS contexts safely.
        /// </summary>
        public void Dispose()
        {
            _allocatedViewModels.Dispose();
        }

        #endregion
    }
}
