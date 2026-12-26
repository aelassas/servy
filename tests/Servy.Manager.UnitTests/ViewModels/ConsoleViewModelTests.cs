using Microsoft.Extensions.DependencyInjection;
using Moq;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Manager.Utils;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI.Services;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Threading;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.ViewModels
{
    [Collection(AmbientTestCollection.Name)]
    public class ConsoleViewModelTests
    {
        private readonly Mock<IServiceRepository> _serviceRepoMock;
        private readonly Mock<IServiceCommands> _serviceCommandsMock;
        private readonly Mock<IMessageBoxService> _messageBoxServiceMock;
        private readonly Mock<IAppConfiguration> _appConfigMock;
        private readonly Mock<ICursorService> _cursorServiceMock;
        private readonly Mock<IUiDispatcher> _uiDispatcherMock;
        private readonly Mock<IProcessKiller> _mockProcessKiller;

        public ConsoleViewModelTests()
        {
            _serviceRepoMock = new Mock<IServiceRepository>();
            _serviceCommandsMock = new Mock<IServiceCommands>();
            _messageBoxServiceMock = new Mock<IMessageBoxService>();
            _cursorServiceMock = new Mock<ICursorService>();
            _uiDispatcherMock = new Mock<IUiDispatcher>();
            _mockProcessKiller = new Mock<IProcessKiller>();

            // Execute dispatcher invocations inline synchronously to prevent async deadlocks during tests
            _uiDispatcherMock.Setup(d => d.YieldAsync()).Returns(Task.CompletedTask);
            _uiDispatcherMock.Setup(d => d.InvokeAsync(It.IsAny<Action>(), It.IsAny<DispatcherPriority>()))
                             .Callback<Action, DispatcherPriority>((action, priority) => action())
                             .Returns(Task.CompletedTask);

            // Default configuration values
            _appConfigMock = new Mock<IAppConfiguration>();
            _appConfigMock.Setup(c => c.ConsoleMaxLines).Returns(500);
            _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(10);
            _appConfigMock.Setup(c => c.ConsoleRefreshIntervalMs).Returns(100);
            _appConfigMock.Setup(c => c.SearchDebounceDelayMs).Returns(10); // Short debounce for testing
        }

        private ConsoleViewModel CreateViewModel()
        {
            return new ConsoleViewModel(
                _serviceRepoMock.Object,
                _serviceCommandsMock.Object,
                _messageBoxServiceMock.Object,
                _appConfigMock.Object,
                _cursorServiceMock.Object,
                _uiDispatcherMock.Object);
        }

        #region Constructor & Guard Tests

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("serviceRepository", () => new ConsoleViewModel(
                null!, _serviceCommandsMock.Object, _messageBoxServiceMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, _uiDispatcherMock.Object));
        }

        [Fact]
        public void Constructor_NullAppConfig_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("appConfig", () => new ConsoleViewModel(
                _serviceRepoMock.Object, _serviceCommandsMock.Object, _messageBoxServiceMock.Object, null!, _cursorServiceMock.Object, _uiDispatcherMock.Object));
        }

        [Fact]
        public void Constructor_NullServiceCommand_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("serviceCommands", () => new ConsoleViewModel(
                _serviceRepoMock.Object, null!, _messageBoxServiceMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, _uiDispatcherMock.Object));
        }

        [Fact]
        public void Constructor_NullCursorService_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("cursorService", () => new ConsoleViewModel(
                _serviceRepoMock.Object, _serviceCommandsMock.Object, _messageBoxServiceMock.Object, _appConfigMock.Object, null!, _uiDispatcherMock.Object));
        }

        [Fact]
        public void Constructor_NullUiDispatcher_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("uiDispatcher", () => new ConsoleViewModel(
                _serviceRepoMock.Object, _serviceCommandsMock.Object, _messageBoxServiceMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, null!));
        }

        [Fact]
        public void Constructor_NullMessageBoxService_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>("messageBoxService", () => new ConsoleViewModel(
                _serviceRepoMock.Object, _serviceCommandsMock.Object, null!, _appConfigMock.Object, _cursorServiceMock.Object, _uiDispatcherMock.Object));
        }

        [Fact]
        public void DesignTimeConstructor_InitializesSuccessfully()
        {
            // Arrange & Act & Assert
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    // Act
                    using (var dtViewModel = new ConsoleViewModel())
                    {
                        // Assert
                        Assert.NotNull(dtViewModel.RawLines);
                        Assert.Equal(Strings.Text_NotAvailable, dtViewModel.Pid);
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region Property & Command Lifecycle Tests

        [Fact]
        public void SelectedService_SwitchFromRunningToStoppedService_ShowsTheNewSelectionsPidWithoutATick()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SelectedService = new ConsoleService { Name = "RunningService", Pid = 4321 };
                    Assert.Equal("4321", vm.Pid);

                    // Act - no monitoring tick runs between the two selections (#5591)
                    vm.SelectedService = new ConsoleService { Name = "StoppedService", Pid = null };

                    // Assert
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                }
            });
        }

        [Fact]
        public void SelectedService_Change_ResetsStateAndTriggersMonitoring()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "AppService", StdoutPath = "C:\\out.log" };

                    // Seed the buffer so the reset half of this test can actually fail. SwitchServiceAsync
                    // clears RawLines before its first await, so the clear has already happened when the
                    // SelectedService setter returns.
                    vm.RawLines.Add(new LogLine("Stale line from the previously selected service", LogType.StdOut));
                    Assert.NotEmpty(vm.RawLines);

                    // Act
                    vm.SelectedService = service;

                    // Assert - Part 1: ResetsState & Property Echo Validation
                    Assert.Equal("AppService", vm.SelectedService.Name);
                    Assert.Empty(vm.RawLines);

                    // Assert - Part 2: TriggersMonitoring
                    // Verify that the underlying monitoring lifecycle is active and backing tracking structures are initialized
                    int isMonitoringFlag = TestReflection.GetField<int>(vm, "_isMonitoringFlag");
                    var timer = TestReflection.GetField<DispatcherTimer>(vm, "_timer");
                    var cancellationTokenSource = TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts");

                    Assert.Equal(1, isMonitoringFlag); // 1 flags that base class monitoring loop is active
                    Assert.NotNull(timer);
                    Assert.Equal(TimeSpan.FromMilliseconds(100), timer.Interval); // ConsoleRefreshIntervalMs, not another setting
                    Assert.True(timer.IsEnabled); // Background polling loop timer is actively running
                    Assert.NotNull(cancellationTokenSource);
                    Assert.False(cancellationTokenSource.IsCancellationRequested); // A fresh, un-cancelled token context is active
                }
            });
        }

        [Theory]
        [InlineData(4321)]
        [InlineData(null)]
        public void SelectedService_SwitchWhilePaused_ResumesWithoutASecondReload(int? newPid)
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange - the user paused the console of a running service
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SelectedService = new ConsoleService { Name = "PausedService", Pid = 1234 };
                    vm.SetPaused(true);
                    Assert.True(vm.IsPaused);
                    int sessionBefore = TestReflection.GetField<int>(vm, "_currentSessionId");
                    int pausedChanges = 0;
                    vm.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName == nameof(ConsoleViewModel.IsPaused)) pausedChanges++;
                    };

                    // Act - to another running service, or to a stopped one (#8628)
                    vm.SelectedService = new ConsoleService { Name = "OtherService", Pid = newPid };

                    // Assert
                    Assert.False(vm.IsPaused);
                    Assert.Equal(1, pausedChanges);
                    Assert.Equal(sessionBefore + 1, TestReflection.GetField<int>(vm, "_currentSessionId"));
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SetPaused_WhileTheLogsOfTheNewSelectionLoad_IsIgnoredUntilTheLoadEnds(bool loadFails)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a device path makes the load wait for the configured path lookup
                var lookup = new TaskCompletionSource<ServiceDto?>();
                _serviceRepoMock.Setup(r => r.GetByNameAsync("NewService", false, It.IsAny<CancellationToken>())).Returns(lookup.Task);

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SelectedService = new ConsoleService { Name = "NewService", Pid = 1234, StdoutPath = @"\\?\C:\new.log" };
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Act
                    vm.SetPaused(true);
                    bool pausedWhileLoading = vm.IsPaused;
                    if (loadFails)
                        lookup.SetException(new InvalidOperationException("lookup failed"));
                    else
                        lookup.SetResult(null);
                    await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                    vm.SetPaused(true);

                    // Assert - only the request made after the load pauses the console (#8628)
                    Assert.False(pausedWhileLoading);
                    Assert.True(vm.IsPaused);
                }
            });
        }

        [Fact]
        public async Task SetPaused_AfterASupersededLoadEnds_IsStillIgnoredForTheLoadingSelection()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - both selections wait for their configured path lookup
                var firstLookup = new TaskCompletionSource<ServiceDto?>();
                var secondLookup = new TaskCompletionSource<ServiceDto?>();
                _serviceRepoMock.Setup(r => r.GetByNameAsync("FirstService", false, It.IsAny<CancellationToken>())).Returns(firstLookup.Task);
                _serviceRepoMock.Setup(r => r.GetByNameAsync("SecondService", false, It.IsAny<CancellationToken>())).Returns(secondLookup.Task);

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SelectedService = new ConsoleService { Name = "FirstService", Pid = 1, StdoutPath = @"\\?\C:\first.log" };
                    vm.SelectedService = new ConsoleService { Name = "SecondService", Pid = 2, StdoutPath = @"\\?\C:\second.log" };
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Act - the load of the first service ends while the second one is still loading
                    firstLookup.SetResult(null);
                    await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                    vm.SetPaused(true);

                    // Assert
                    Assert.False(vm.IsPaused);
                    secondLookup.SetResult(null);
                }
            });
        }

        [Fact]
        public void ClearSelectionCommand_Executes_ClearsIsPaused()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SetPaused(true);
                    Assert.True(vm.IsPaused);

                    // Act
                    vm.ClearSelectionCommand.Execute(null);

                    // Assert
                    Assert.False(vm.IsPaused);
                }
            });
        }

        [Fact]
        public async Task CopyPidCommand_ValidPid_InvokesServiceCommandsMapping()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits async operation execution context)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var mockService = new ConsoleService { Name = "TestService", Pid = 5555 };
                    vm.SelectedService = mockService;

                    // Act
                    await vm.CopyPidCommand.ExecuteAsync(null);

                    // Assert
                    _serviceCommandsMock.Verify(c => c.CopyPidAsync(It.Is<Service>(s => s.Name == "TestService" && s.Pid == 5555), It.IsAny<CancellationToken>()), Times.Once);
                }
            });
        }

        [Fact]
        public async Task ShowClipboardErrorAsync_InvokesMessageBoxServiceWithClipboardFailureMessage()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Act - the view calls this from the catch around its clipboard write
                    await vm.ShowClipboardErrorAsync();

                    // Assert - the failure is reported through the message box seam with the clipboard message and caption
                    _messageBoxServiceMock.Verify(
                        m => m.ShowErrorAsync(Strings.Msg_ClipboardCopyFailed, UiAppConfig.Caption),
                        Times.Once);
                }
            });
        }

        [Fact]
        public async Task ConsoleSearchText_Filter_FiltersVisibleLinesAndTriggersDebounce()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits Helper.WaitUntilAsync polling context)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.RawLines.Add(new LogLine("Operation successful", LogType.StdOut));
                    vm.RawLines.Add(new LogLine("System Crash", LogType.StdErr));

                    // Act - Trigger Filter
                    vm.ConsoleSearchText = "Crash";

                    // Wait for the debounce + dispatcher queue
                    await Helper.WaitUntilAsync(
                        () => vm.VisibleLines.Cast<LogLine>().Count() == 1,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    // Assert
                    var filtered = vm.VisibleLines.Cast<LogLine>().ToList();
                    Assert.Single(filtered);
                    Assert.Contains("Crash", filtered[0].Text);
                }
            });
        }

        [Fact]
        public async Task ConsoleSearchText_ClearedAfterSearch_RequestsForcedScrollToBottom()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits Helper.WaitUntilAsync polling context)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.RawLines.Add(new LogLine("Operation successful", LogType.StdOut));
                    vm.RawLines.Add(new LogLine("System Crash", LogType.StdErr));

                    var scrolls = new List<bool>();
                    vm.RequestScroll += (force) => scrolls.Add(force);

                    vm.ConsoleSearchText = "Crash";
                    await Helper.WaitUntilAsync(
                        () => vm.VisibleLines.Cast<LogLine>().Count() == 1,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    // A non-empty search refreshes the view but must not scroll back to the tail
                    Assert.Empty(scrolls);

                    // Act - Clear the search
                    vm.ConsoleSearchText = string.Empty;
                    await Helper.WaitUntilAsync(
                        () => scrolls.Count > 0,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    // Assert - exactly one FORCED scroll, and the full buffer is visible again
                    Assert.Equal(new[] { true }, scrolls);
                    Assert.Equal(2, vm.VisibleLines.Cast<LogLine>().Count());
                }
            });
        }

        [Fact]
        public async Task ConsoleSearchText_DiffersFromTheLineInCaseOnly_StillMatches()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.RawLines.Add(new LogLine("Operation successful", LogType.StdOut));
                    vm.RawLines.Add(new LogLine("System Crash", LogType.StdErr));

                    // Act - lower case, while the line spells it "Crash"
                    vm.ConsoleSearchText = "crash";
                    await Helper.WaitUntilAsync(
                        () => vm.VisibleLines.Cast<LogLine>().Count() == 1,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    // Assert
                    var line = Assert.Single(vm.VisibleLines.Cast<LogLine>());
                    Assert.Equal("System Crash", line.Text);
                }
            });
        }

        [Fact]
        public async Task ConsoleSearchText_WhitespaceOnlyAfterSearch_ShowsEveryLineAndRequestsForcedScroll()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - an active search that shows one of two lines
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.RawLines.Add(new LogLine("Operation successful", LogType.StdOut));
                    vm.RawLines.Add(new LogLine("System Crash", LogType.StdErr));

                    vm.ConsoleSearchText = "Crash";
                    await Helper.WaitUntilAsync(
                        () => vm.VisibleLines.Cast<LogLine>().Count() == 1,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    var scrolls = new List<bool>();
                    vm.RequestScroll += (force) => scrolls.Add(force);

                    // Act - the search box now holds only spaces
                    vm.ConsoleSearchText = "   ";
                    await Helper.WaitUntilAsync(
                        () => scrolls.Count > 0,
                        TestTimeouts.CiGenerous,
                        TimeSpan.FromMilliseconds(20),
                        TestContext.Current.CancellationToken);

                    // Assert - treated as "no search": every line is back and the view jumps to the tail
                    Assert.Equal(2, vm.VisibleLines.Cast<LogLine>().Count());
                    Assert.Equal(new[] { true }, scrolls);
                }
            });
        }

        #endregion

        #region Base Monitoring Loop (OnTickAsync) Tests

        [Fact]
        public async Task OnTickAsync_SelectedServiceNull_ResetsConsole()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely retrieves and awaits dynamic Task return type context)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Force state variable to simulate an orphaned selection
                    TestReflection.SetField(vm, "_hadSelectedService", true);
                    vm.Pid = "1234";

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                    Assert.False(TestReflection.GetField<bool>(vm, "_hadSelectedService"));
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_SnapshotPidNull_ClearsPathsAndPid()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits underlying repository pipeline execution task)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "DeadService", Pid = 1234, StdoutPath = "log.txt", StderrPath = "err.log" };
                    vm.SelectedService = service;

                    // Simulate DB returning a service state with no active PID (stopped)
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("DeadService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = null });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert
                    Assert.Null(service.Pid);
                    Assert.Null(service.StdoutPath);
                    Assert.Null(service.StderrPath);
                    Assert.Equal(Strings.Text_NotAvailable, vm.Pid);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_SelectedServiceStopsWhilePaused_LeavesThePausedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the user paused the console of a running service
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SelectedService = new ConsoleService { Name = "StoppingService", Pid = 1234 };
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();
                    vm.SetPaused(true);
                    Assert.True(vm.IsPaused);

                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("StoppingService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = null });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert - a stopped service has nothing to resume (#8628)
                    Assert.False(vm.IsPaused);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_ServiceAlreadyStopped_DoesNotResetTheConsoleAgain()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // The selection has no PID: the service was already stopped before this tick
                    var service = new ConsoleService { Name = "StoppedService", Pid = null };
                    vm.SelectedService = service;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Seed a line that only ResetConsole -> SwitchServiceAsync would clear
                    vm.RawLines.Add(new LogLine("Line shown before the tick", LogType.StdOut));
                    int sessionBefore = TestReflection.GetField<int>(vm, "_currentSessionId");

                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("StoppedService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = null });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert - a stopped -> stopped tick is a no-op; only the running -> stopped transition resets
                    Assert.Equal(sessionBefore, TestReflection.GetField<int>(vm, "_currentSessionId"));
                    Assert.Single(vm.RawLines);
                    Assert.Null(service.Pid);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_ValidService_PassesTheMonitoringSessionTokenToTheStateLookup()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 1234, StdoutPath = "log.txt", StderrPath = "err.log" };
                    vm.SelectedService = service;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();
                    var sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Token;

                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = null });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert - the live session token, not CancellationToken.None
                    Assert.True(sessionToken.CanBeCanceled);
                    _serviceRepoMock.Verify(r => r.GetServiceConsoleStateAsync("ActiveService", sessionToken), Times.Once);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_PathsChanged_UpdatesPathsAndTriggersSwitch()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits internal file parsing tick loops)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 100, StdoutPath = "old.txt" };
                    vm.SelectedService = service;

                    // Populate RawLines with dummy data first to verify SwitchServiceAsync clears it
                    vm.RawLines.Add(new LogLine("Old Log Entry", LogType.StdOut, DateTime.Now));

                    // Simulate DB reporting a newly rotated log file path
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = 100, ActiveStdoutPath = "new.txt" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert 1: The "UpdatesPaths" half
                    Assert.Equal("new.txt", service.StdoutPath);

                    // Assert 2: The "TriggersSwitch" half
                    // SwitchServiceAsync clears the existing console buffer before re-tailing the new path.
                    // Verifying the lines collection is empty proves the switch routine successfully ran.
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_SelectionChangesDuringStateLookup_DropsTheTick()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 100, StdoutPath = "old.txt" };
                    vm.SelectedService = service;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // The user switches service while the repository call is in flight. The backing field is
                    // swapped directly so the switch does not restart the monitoring timer mid-test.
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .Callback(() => TestReflection.SetField(vm, "_selectedService",
                                        new ConsoleService { Name = "OtherService", Pid = 1 }))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = 200, ActiveStdoutPath = "stale.txt" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert - the superseded selection's PID and log paths are not applied, so the new
                    // selection's console is not re-tailed onto the previous service's files
                    Assert.Equal(100, service.Pid);
                    Assert.Equal("old.txt", service.StdoutPath);
                    Assert.Equal("old.txt", TestReflection.GetField<string>(vm, "_stdoutPath"));
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_MonitoringCancelledDuringStateLookup_DropsTheTick()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 100, StdoutPath = "old.txt" };
                    vm.SelectedService = service;

                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    // Monitoring is cancelled while the repository call is in flight, and the selection is
                    // kept, so the token term of the drop guard is the only thing that can stop this tick.
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .Callback(() => TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Cancel())
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = 200, ActiveStdoutPath = "stale.txt" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert - a tick whose monitoring session was cancelled during the state lookup
                    // writes nothing back to the selection it was started for
                    Assert.Equal(100, service.Pid);
                    Assert.Equal("old.txt", service.StdoutPath);
                    Assert.Equal("old.txt", TestReflection.GetField<string>(vm, "_stdoutPath"));
                }
            });
        }

        [Theory]
        [InlineData(100, "old.txt", null, false)]       // nothing changed: no switch
        [InlineData(100, "OLD.TXT", null, false)]       // case-only difference: no switch (#904)
        [InlineData(200, "old.txt", null, true)]        // PID changed, same files
        [InlineData(100, "old.txt", "err.txt", true)]   // only the stderr path changed
        public async Task OnTickAsync_SnapshotComparedWithCurrentState_SwitchesOnlyWhenPidOrAPathChanged(
            int snapshotPid, string snapshotStdout, string? snapshotStderr, bool expectSwitch)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 100, StdoutPath = "old.txt" };
                    vm.SelectedService = service;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = snapshotPid, ActiveStdoutPath = snapshotStdout, ActiveStderrPath = snapshotStderr });

                    // SwitchServiceAsync increments the session id once per call, so it is the "switch ran" observable
                    int sessionBefore = TestReflection.GetField<int>(vm, "_currentSessionId");

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert
                    int sessionAfter = TestReflection.GetField<int>(vm, "_currentSessionId");
                    Assert.Equal(expectSwitch ? sessionBefore + 1 : sessionBefore, sessionAfter);
                    Assert.Equal(expectSwitch ? snapshotPid : 100, service.Pid);
                    Assert.Equal(expectSwitch ? snapshotStdout : "old.txt", service.StdoutPath);
                    Assert.Equal(expectSwitch ? snapshotStderr : null, service.StderrPath);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_StderrPathDiffersInCaseOnly_DoesNotSwitch()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", Pid = 100, StdoutPath = "old.txt", StderrPath = "err.txt" };
                    vm.SelectedService = service;
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();

                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("ActiveService", It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceConsoleStateDto { Pid = 100, ActiveStdoutPath = "old.txt", ActiveStderrPath = "ERR.TXT" });

                    int sessionBefore = TestReflection.GetField<int>(vm, "_currentSessionId");

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    await task;

                    // Assert: no switch ran and the selection kept its own spelling
                    Assert.Equal(sessionBefore, TestReflection.GetField<int>(vm, "_currentSessionId"));
                    Assert.Equal("err.txt", service.StderrPath);
                }
            });
        }

        #endregion

        #region Resource Management & Disposal Tests

        [Fact]
        public void Dispose_CleansUpCancellationTokensAndEvents()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    var vm = CreateViewModel();

                    bool scrollTriggered = false;
                    vm.RequestScroll += (force) => scrollTriggered = true;

                    // Create fresh token sources to verify cancellation states on disposal
                    var expectedTailingCts = new CancellationTokenSource();
                    var expectedLogFilterCts = new CancellationTokenSource();

                    // Inject active cancellation token sources into the private instance fields using TestReflection.
                    // This explicitly exercises the disposal cleanup code path.
                    TestReflection.SetField(vm, "_tailingCts", expectedTailingCts);
                    TestReflection.SetField(vm, "_logFilterCts", expectedLogFilterCts);

                    // Act
                    vm.Dispose();

                    // Assert
                    // 1. Verify token sources were cancelled upon disposal
                    Assert.True(expectedTailingCts.IsCancellationRequested, "The active tailing cancellation token source was not cancelled during disposal.");
                    Assert.True(expectedLogFilterCts.IsCancellationRequested, "The log filter debounce cancellation token source was not cancelled during disposal.");

                    // 2. Verify instance field reference purging on the ViewModel container using nullable type flags
                    Assert.Null(TestReflection.GetField<CancellationTokenSource?>(vm, "_tailingCts"));
                    Assert.Null(TestReflection.GetField<CancellationTokenSource?>(vm, "_logFilterCts"));

                    // 3. Verify event cleanup checks - RequestScroll event delegate must be cleared (null) after disposal
                    Assert.Null(TestReflection.GetField<Action<bool>?>(vm, "RequestScroll"));
                    Assert.False(scrollTriggered, "RequestScroll event handler should not have executed.");

                    // Final cleanup of local anchors
                    expectedTailingCts.Dispose();
                    expectedLogFilterCts.Dispose();
                }
            });
        }

        [Fact]
        public void Dispose_DetachesThePausedStateEventsAndStopsTheLiveTailer()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange - a view is subscribed and a live tailer runs
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    var vm = CreateViewModel();
                    vm.PausedStateSaving += _ => { };
                    vm.PausedStateRestored += _ => { };
                    int sessionId = TestReflection.GetField<int>(vm, "_currentSessionId");
                    TestReflection.InvokeNonPublic(vm, "StartLiveTail", "out.log", LogType.StdOut, 0L, DateTime.UtcNow, sessionId, CancellationToken.None);
                    Assert.NotNull(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));

                    // Act
                    vm.Dispose();

                    // Assert
                    Assert.Null(TestReflection.GetField<Action<ConsolePausedState>>(vm, "PausedStateSaving"));
                    Assert.Null(TestReflection.GetField<Action<ConsolePausedState>>(vm, "PausedStateRestored"));
                    Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    Assert.Null(TestReflection.GetField<Delegate>(vm, "_stdoutTailerHandler"));
                }
            });
        }

        #endregion

        #region Sorting Logic Proof Tests

        [Fact]
        public async Task HistorySort_WithIdenticalTimestamps_ShouldPreserveArrivalOrder()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var sameTime = new DateTime(2026, 1, 30, 10, 0, 0, DateTimeKind.Utc);

                _appConfigMock.Setup(c => c.ConsoleMaxLines).Returns(1000);

                // Generate temporary clean workspace files to feed the internal LogTailer stream engines
                string tempStdoutFile = Path.GetTempFileName();
                string tempStderrFile = Path.GetTempFileName();

                // Write sequential log statements sharing identical log line prefix timestamp keys
                File.WriteAllText(tempStdoutFile, $"[{sameTime:yyyy-MM-dd HH:mm:ss.fff}Z] [INFO] | Line 2{Environment.NewLine}");
                File.WriteAllText(tempStderrFile, $"[{sameTime:yyyy-MM-dd HH:mm:ss.fff}Z] [ERROR] | Line 1{Environment.NewLine}");

                // Explicitly align last write timestamps so synthetic LogTailer timestamps match exactly
                File.SetLastWriteTimeUtc(tempStdoutFile, sameTime);
                File.SetLastWriteTimeUtc(tempStderrFile, sameTime);

                var serviceName = "StableSortTestService";
                var testService = new ConsoleService
                {
                    Name = serviceName,
                    StdoutPath = tempStdoutFile,
                    StderrPath = tempStderrFile
                };

                var stateDto = new ServiceConsoleStateDto
                {
                    Pid = 1234,
                    ActiveStdoutPath = tempStdoutFile,
                    ActiveStderrPath = tempStderrFile
                };

                _serviceRepoMock
                    .Setup(r => r.GetServiceConsoleStateAsync(serviceName, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(stateDto);

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var viewModel = CreateViewModel())
                {
                    try
                    {
                        // Act
                        // Setting the selected service triggers the internal SwitchServiceAsync pipeline loop,
                        // forcing the production merge-sort block to parse and arrange the matching timestamps.
                        viewModel.SelectedService = testService;

                        // Poll deterministically until history is fully loaded into RawLines
                        await Helper.WaitUntilAsync(
                            () => viewModel.RawLines.Count == 2,
                            TestTimeouts.CiGenerous,
                            cancellationToken: TestContext.Current.CancellationToken);

                        // Assert
                        // Both lines share a timestamp, so stable-sort order must follow arrival order.
                        Assert.Equal(2, viewModel.RawLines.Count);

                        // The LogLine loaded via LogTailer preserves the entire trace line format.
                        // Validate that the stable sort correctly placed the arrival elements chronologically by checking text content endings.
                        Assert.EndsWith("Line 2", viewModel.RawLines[0].Text);
                        Assert.EndsWith("Line 1", viewModel.RawLines[1].Text);
                    }
                    finally
                    {
                        // Clean up disk footprint safely
                        try { File.Delete(tempStdoutFile); } catch { /* fail-silent */ }
                        try { File.Delete(tempStderrFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public async Task HistorySort_StderrWrittenBeforeStdout_ShowsTheOlderStreamFirst()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the history lines take their time from the last write of their file
                using (var outLog = new TempFile(".log").Write("newer line\r\n"))
                using (var errLog = new TempFile(".log").Write("older line\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var lastWrite = new DateTime(2026, 1, 30, 10, 0, 0, DateTimeKind.Utc);
                    File.SetLastWriteTimeUtc(outLog.Path, lastWrite);
                    File.SetLastWriteTimeUtc(errLog.Path, lastWrite.AddMinutes(-5));

                    // Act
                    await (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", outLog.Path, errLog.Path);

                    // Assert - stdout is loaded first, so only the time puts stderr on top
                    Assert.Equal(new[] { "older line", "newer line" }, vm.RawLines.Select(l => l.Text));
                }
            });
        }

        #endregion

        #region Advanced Code-Gap Coverage (CreateServiceItem, SwitchService, StartLiveTail, Dispose Branches)

        [Fact]
        public void CreateServiceItem_ValidServiceInput_MapsNameAndPidAndLeavesThePathsNull()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service { Name = "EngineService", Pid = 4321 };

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "CreateServiceItem", service);

                    // Assert
                    var item = Assert.IsType<ConsoleService>(result);
                    Assert.Equal("EngineService", item.Name);
                    Assert.Equal(4321, item.Pid);
                    Assert.Null(item.StdoutPath);
                    Assert.Null(item.StderrPath);
                }
            });
        }

        [Fact]
        public async Task ApplyFilterWithDebounceAsync_DispatcherThrows_LogsTheFailureAndDoesNotPropagate()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    _uiDispatcherMock
                        .Setup(d => d.InvokeAsync(It.IsAny<Action>(), It.IsAny<DispatcherPriority>()))
                        .Throws(new InvalidOperationException("dispatcher unavailable"));

                    // Act
                    var thrown = new List<Exception>();
                    var log = await LogCapture.RunAsync(async () =>
                    {
                        var ex = await Record.ExceptionAsync(
                            () => (Task)TestReflection.InvokeNonPublic(vm, "ApplyFilterWithDebounceAsync")!);
                        if (ex != null) thrown.Add(ex);
                    });

                    // Assert
                    Assert.Empty(thrown);
                    Assert.Contains("Failed to apply console filter.", log);
                }
            });
        }

        [Fact]
        public void ApplyFilterWithDebounceAsync_OldCtsNotNull_CancelsAndDisposesPreviousFilterToken()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var firstCts = new CancellationTokenSource();

                    TestReflection.SetField(vm, "_logFilterCts", firstCts);

                    // Act - Mutating ConsoleSearchText causes ApplyFilterWithDebounceAsync to process an Interlocked.Exchange over firstCts
                    vm.ConsoleSearchText = "NewSearchQueryTextString";

                    // Assert
                    Assert.True(firstCts.IsCancellationRequested);
                    Assert.Throws<ObjectDisposedException>(() => _ = firstCts.Token);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_EmptyPaths_ClearsBufferAndSkipsHistoryReload()
        {
            // Arrange, Act & Assert (Kept Async Task - genuinely awaits programmatic log-switching infrastructure logic)
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.RawLines.Add(new LogLine("Cleared On Switch", LogType.StdOut));

                    // Act - Pass empty paths so no log history is loaded
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", string.Empty, string.Empty)!;
                    await task;

                    // Assert - Verify that the internal branch evaluation safely skipped AddRange loops since paths were empty
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_InvalidPath_CompletesCleanlyWithoutThrowing()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Act - Pass an invalid path string containing a null character; File.Exists catches invalid path errors internally
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", "\0", "\0")!;
                    var exception = await Record.ExceptionAsync(() => task);

                    // Assert - Verify that SwitchServiceAsync completes cleanly without throwing exceptions
                    Assert.Null(exception);
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_WhenTaskWhenAllFaults_SwallowsExceptionAndLogsError()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Act - Pass a path with invalid path characters (null byte) to force GetHistoryAsync/Task.WhenAll to throw an ArgumentException
                    string invalidPathWithNullChar = "invalid\0path.log";
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", invalidPathWithNullChar, null)!;
                    var exception = await Record.ExceptionAsync(() => task);

                    // Assert - Verify that the general catch block in SwitchServiceAsync swallows the exception safely without throwing
                    Assert.Null(exception);
                }
            });
        }

        [Theory]
        [InlineData(typeof(ObjectDisposedException), "Attempted to switch logs after disposal; ignoring.", false)]
        [InlineData(typeof(OperationCanceledException), "Service switch cancelled (superseded or disposing); ignoring.", false)]
        [InlineData(typeof(InvalidOperationException), "Failed to resume/switch logs.", true)]
        public async Task SwitchServiceAsync_WhenTheConfiguredPathLookupThrows_CompletesWithoutThrowingAndLogsItsOwnArm(
            Type exceptionType, string expectedLogLine, bool expectsErrorLine)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: a UNC path makes SwitchServiceAsync read the configured paths before it opens anything
                var thrown = Assert.IsAssignableFrom<Exception>(Activator.CreateInstance(exceptionType, "boom"));
                _serviceRepoMock.Setup(r => r.GetByNameAsync("UncService", false, It.IsAny<CancellationToken>()))
                    .ThrowsAsync(thrown);

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "UncService" });

                    // Act
                    Exception? exception = null;
                    var log = await LogCapture.RunAsync(async () =>
                    {
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", @"\\server\share\out.log", null)!;
                        exception = await Record.ExceptionAsync(() => task);
                    }, Servy.Core.Logging.LogLevel.Debug);

                    // Assert: swallowed, by the arm written for it - a disposal or a superseded switch is not reported as a failure
                    Assert.Null(exception);
                    Assert.Contains(expectedLogLine, log);
                    Assert.Equal(expectsErrorLine, log.Contains("Failed to resume/switch logs."));
                    _serviceRepoMock.Verify(r => r.GetByNameAsync("UncService", false, It.IsAny<CancellationToken>()), Times.Once);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_HistoryLoaded_RequestsOneForcedScroll()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a log file with two lines of history
                string outFile = Path.GetTempFileName();
                File.WriteAllLines(outFile, new[] { "O1", "O2" });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        var scrolls = new List<bool>();
                        vm.RequestScroll += (force) => scrolls.Add(force);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", outFile, null)!;
                        await task;

                        // Assert - the history is shown and the view is told once to jump to its end
                        Assert.Equal(2, vm.RawLines.Count);
                        Assert.Equal(new[] { true }, scrolls);
                    }
                    finally
                    {
                        try { File.Delete(outFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Theory]
        [InlineData(true, true, false, new[] { "O3", "O4", "E3", "E4" })]   // two streams: half the budget each
        [InlineData(true, false, false, new[] { "O1", "O2", "O3", "O4" })]  // stdout only: the whole budget (#3309)
        [InlineData(false, true, false, new[] { "E1", "E2", "E3", "E4" })]  // stderr only: the whole budget (#5204)
        [InlineData(true, true, true, new[] { "O1", "O2", "O3", "O4" })]    // both streams in ONE file: read once
        public async Task SwitchServiceAsync_HistoryBudget_IsSplitOnlyBetweenTwoDistinctStreams(
            bool hasStdout, bool hasStderr, bool sameFile, string[] expectedTexts)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a budget of 4 lines, and 4 lines in each file
                _appConfigMock.Setup(c => c.ConsoleMaxLines).Returns(4);
                string outFile = Path.GetTempFileName();
                string errFile = Path.GetTempFileName();
                File.WriteAllLines(outFile, new[] { "O1", "O2", "O3", "O4" });
                File.WriteAllLines(errFile, new[] { "E1", "E2", "E3", "E4" });

                // The same-file row hands stderr the stdout path in another case, so the comparison mode is pinned too
                string? stdoutPath = hasStdout ? outFile : string.Empty;
                string? stderrPath = !hasStderr ? null : (sameFile ? outFile.ToUpperInvariant() : errFile);

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", stdoutPath, stderrPath)!;
                        await task;

                        // Assert - order between the two streams is the sort's business; the budget is about which lines
                        Assert.Equal(expectedTexts.OrderBy(t => t), vm.RawLines.Select(l => l.Text).OrderBy(t => t));
                        if (sameFile)
                        {
                            Assert.All(vm.RawLines, l => Assert.Equal(LogType.StdOut, l.Type));
                        }
                    }
                    finally
                    {
                        try { File.Delete(outFile); } catch { /* fail-silent */ }
                        try { File.Delete(errFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_DevicePathThatDiffersFromTheConfiguredPath_IsNotOpened()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: a readable log reached through a device path, while the row configures another file
                string logFile = Path.GetTempFileName();
                File.WriteAllText(logFile, "Reported line" + Environment.NewLine);
                string devicePath = @"\\?\" + Path.GetFullPath(logFile);
                _serviceRepoMock.Setup(r => r.GetByNameAsync("DeviceService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "DeviceService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "DeviceService" });

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", devicePath, null)!;
                        await task;

                        // Assert: the reported path was not read
                        Assert.Empty(vm.RawLines);
                    }
                    finally
                    {
                        try { File.Delete(logFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_DevicePathAndConfiguredPathCannotBeResolved_IsNotOpened()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a readable log reached through a device path, while the row's configured path
                // contains a NUL so Path.GetFullPath(configured) throws
                string logFile = Path.GetTempFileName();
                File.WriteAllText(logFile, "Reported line" + Environment.NewLine);
                string devicePath = @"\\?\" + Path.GetFullPath(logFile);
                _serviceRepoMock.Setup(r => r.GetByNameAsync("DeviceService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "DeviceService", StdoutPath = "bad\0name.log" });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "DeviceService" });

                        // Act
                        var log = await LogCapture.RunAsync(async () =>
                        {
                            var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", devicePath, null)!;
                            await task;
                        });

                        // Assert - the reported path was refused through the warning, not opened
                        Assert.Empty(vm.RawLines);
                        Assert.Contains("Not opening the log path", log);
                    }
                    finally
                    {
                        try { File.Delete(logFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_NtPrefixUncPathThatDiffersFromTheConfiguredPath_ConsultsTheRepositoryAndIsNotOpened()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: a stored active path that reaches a share through the \??\UNC\ object-manager prefix,
                // while the row configures a local file
                string ntUncPath = @"\??\UNC\server\share\out.log";
                _serviceRepoMock.Setup(r => r.GetByNameAsync("NtUncService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "NtUncService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "NtUncService" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", ntUncPath, null)!;
                    await task;

                    // Assert: the path was treated as UNC (the configured paths were read) and nothing was read from it
                    _serviceRepoMock.Verify(r => r.GetByNameAsync("NtUncService", false, It.IsAny<CancellationToken>()), Times.Once);
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_SupersededWhileTheConfiguredPathLookupIsPending_LeavesTheNewerSessionsBufferAlone()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    // Arrange: a newer switch "happens" while the lookup is in flight - the callback moves the session id on
                    TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "UncService" });
                    _serviceRepoMock.Setup(r => r.GetByNameAsync("UncService", false, It.IsAny<CancellationToken>()))
                        .Callback(() => TestReflection.SetField(vm, "_currentSessionId", TestReflection.GetField<int>(vm, "_currentSessionId") + 1))
                        .ReturnsAsync(new ServiceDto { Name = "UncService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });
                    vm.RawLines.Add(new LogLine("Line of the newer session", LogType.StdOut));

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", @"\\server\share\out.log", null)!;
                    await task;

                    // Assert: the superseded call returned before it cleared the buffer
                    var line = Assert.Single(vm.RawLines);
                    Assert.Equal("Line of the newer session", line.Text);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_SupersededWhileTheHistoryIsLoading_AddsNoLinesAndStartsNoLiveTail()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a log file with history the superseded call would otherwise show
                string outFile = Path.GetTempFileName();
                File.WriteAllLines(outFile, new[] { "O1", "O2" });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        // SwitchServiceAsync raises PropertyChanged(Pid) after it cleared the buffer and before it starts
                        // the history read, so the handler moves the session id on where a newer switch would
                        bool superseded = false;
                        vm.PropertyChanged += (s, e) =>
                        {
                            if (e.PropertyName == nameof(ConsoleViewModel.Pid) && !superseded)
                            {
                                superseded = true;
                                TestReflection.SetField(vm, "_currentSessionId", TestReflection.GetField<int>(vm, "_currentSessionId") + 1);
                            }
                        };

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", outFile, null)!;
                        await task;

                        // Assert: the superseded call neither showed its history nor started tailing the old file
                        Assert.True(superseded);
                        Assert.Empty(vm.RawLines);
                        Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    }
                    finally
                    {
                        try { File.Delete(outFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Theory]
        [InlineData("//server/share/out.log")]
        [InlineData(@"\/server\share\out.log")]
        [InlineData(@"/\server\share\out.log")]
        public async Task SwitchServiceAsync_UncPathWrittenWithForwardSlashes_ConsultsTheRepositoryAndIsNotOpened(string uncPath)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row configures a local file, so the reported share path must be refused
                _serviceRepoMock.Setup(r => r.GetByNameAsync("SlashService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "SlashService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "SlashService" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", uncPath, null)!;
                    await task;

                    // Assert: the path was treated as UNC (the configured paths were read) and nothing was read from it
                    _serviceRepoMock.Verify(r => r.GetByNameAsync("SlashService", false, It.IsAny<CancellationToken>()), Times.Once);
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Theory]
        [InlineData(" \\\\server\\share\\out.log")]     // a space before the two separators
        [InlineData("\t\\\\server\\share\\out.log")]    // a tab
        [InlineData(" \\??\\UNC\\server\\share\\out.log")] // whitespace before the NT prefix
        public async Task SwitchServiceAsync_UncPathWithLeadingWhitespace_ConsultsTheRepositoryAndIsNotOpened(string uncPath)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row configures a local file, so the reported share path must be refused
                _serviceRepoMock.Setup(r => r.GetByNameAsync("PaddedService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "PaddedService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "PaddedService" });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", uncPath, null)!;
                    await task;

                    // Assert: the path was treated as UNC (the configured paths were read) and nothing was read from it
                    _serviceRepoMock.Verify(r => r.GetByNameAsync("PaddedService", false, It.IsAny<CancellationToken>()), Times.Once);
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_NtPrefixPathThatDiffersFromTheConfiguredPath_IsNotOpened()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: a readable log reached through the \??\ object-manager prefix, while the row configures another file
                string logFile = Path.GetTempFileName();
                File.WriteAllText(logFile, "Reported line" + Environment.NewLine);
                string ntPath = @"\??\" + Path.GetFullPath(logFile);
                _serviceRepoMock.Setup(r => r.GetByNameAsync("NtService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "NtService", StdoutPath = Path.Combine(Path.GetTempPath(), "configured-stdout.log") });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "NtService" });

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", ntPath, null)!;
                        await task;

                        // Assert: the configured paths were consulted and the reported path was not read
                        _serviceRepoMock.Verify(r => r.GetByNameAsync("NtService", false, It.IsAny<CancellationToken>()), Times.Once);
                        Assert.Empty(vm.RawLines);
                    }
                    finally
                    {
                        try { File.Delete(logFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public async Task SwitchServiceAsync_DevicePathThatIsTheConfiguredPath_IsOpened()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the same device path is the one configured for stdout
                string logFile = Path.GetTempFileName();
                File.WriteAllText(logFile, "Configured line" + Environment.NewLine);
                string devicePath = @"\\?\" + Path.GetFullPath(logFile);
                _serviceRepoMock.Setup(r => r.GetByNameAsync("DeviceService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "DeviceService", StdoutPath = devicePath.ToUpperInvariant() });

                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    try
                    {
                        TestReflection.SetField(vm, "_selectedService", new ConsoleService { Name = "DeviceService" });

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "SwitchServiceAsync", devicePath, null)!;
                        await task;

                        // Assert: the configured path was read
                        var line = Assert.Single(vm.RawLines);
                        Assert.EndsWith("Configured line", line.Text);
                    }
                    finally
                    {
                        try { File.Delete(logFile); } catch { /* fail-silent */ }
                    }
                }
            });
        }

        [Fact]
        public void StartLiveTail_LogReceivedOnActiveSession_AppendsToRawLinesAndTrimsExcessRows()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    TestReflection.SetField(vm, "_maxLines", 2);

                    var scrolls = new List<bool>();
                    vm.RequestScroll += (force) => scrolls.Add(force);

                    // Read current Session ID to pass down as a synchronized parameter match
                    int activeSessionId = TestReflection.GetField<int>(vm, "_currentSessionId");

                    // Act - Start a live tailer for stdout
                    TestReflection.InvokeNonPublic(vm, "StartLiveTail", "out.log", LogType.StdOut, 0L, DateTime.UtcNow, activeSessionId, TestContext.Current.CancellationToken);

                    // StartLiveTail must record the tailer, because StopActiveTailers relies on it to
                    // sever the handler closure later.
                    Assert.NotNull(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));

                    // Construct a test payload batch block of 3 log lines to pass directly through the tailer's event handler pipeline
                    var newLinesBatch = new List<LogLine>
                    {
                        new LogLine("Row 1", LogType.StdOut),
                        new LogLine("Row 2", LogType.StdOut),
                        new LogLine("Row 3", LogType.StdOut)
                    };

                    // Raise the event inside the log tailer instance to simulate inbound disk streaming updates
                    var handlerDelegate = TestReflection.GetField<Delegate>(vm, "_stdoutTailerHandler");

                    // Act - Direct programmatic dispatch invoke step
                    handlerDelegate!.DynamicInvoke(new object[] { newLinesBatch });

                    // Assert - Proves both AddRange and TrimToSize internal loops executed safely, capping length to 2 rows
                    Assert.Equal(2, vm.RawLines.Count);
                    Assert.Equal("Row 2", vm.RawLines[0].Text);
                    Assert.Equal("Row 3", vm.RawLines[1].Text);

                    // Assert - one follow-the-tail request, not a forced jump
                    Assert.Equal(new[] { false }, scrolls);
                }
            });
        }

        [Fact]
        public void StartLiveTail_LogReceivedWhileSelectionIsActive_BypassesCollectionMutationToPreserveUserFocus()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    vm.SetPaused(true); // User is selecting text in the UI terminal window frame

                    int currentSessionId = TestReflection.GetField<int>(vm, "_currentSessionId");

                    TestReflection.InvokeNonPublic(vm, "StartLiveTail", "out.log", LogType.StdOut, 0L, DateTime.UtcNow, currentSessionId, TestContext.Current.CancellationToken);

                    var handlerDelegate = TestReflection.GetField<Delegate>(vm, "_stdoutTailerHandler");
                    var newLinesBatch = new List<LogLine> { new LogLine("Ignored live incoming console data string line", LogType.StdOut) };

                    // Act
                    handlerDelegate!.DynamicInvoke(new object[] { newLinesBatch });

                    // Assert - Handler must not touch RawLines while the user is selecting (paused)
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public void StartLiveTail_LogReceivedOnStaleSession_BypassesCollectionMutationSilently()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    int currentSessionId = TestReflection.GetField<int>(vm, "_currentSessionId");
                    int staleSessionId = currentSessionId - 1; // A session id one behind the current one simulates a callback from a superseded switch

                    TestReflection.InvokeNonPublic(vm, "StartLiveTail", "out.log", LogType.StdOut, 0L, DateTime.UtcNow, staleSessionId, TestContext.Current.CancellationToken);

                    var handlerDelegate = TestReflection.GetField<Delegate>(vm, "_stdoutTailerHandler");
                    var newLinesBatch = new List<LogLine> { new LogLine("Obsolete service log line output", LogType.StdOut) };

                    // Act
                    handlerDelegate!.DynamicInvoke(new object[] { newLinesBatch });

                    // Assert
                    Assert.Empty(vm.RawLines);
                }
            });
        }

        [Fact]
        public void StartLiveTail_UnsupportedLogType_ThrowsAndTracksNoTailer()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    int sessionId = TestReflection.GetField<int>(vm, "_currentSessionId");

                    // Act
                    var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                        TestReflection.InvokeNonPublic(vm, "StartLiveTail", "out.log", (LogType)99, 0L, DateTime.UtcNow, sessionId, TestContext.Current.CancellationToken));

                    // Assert
                    Assert.Equal("type", ex.ParamName);
                    Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStderrTailer"));
                }
            });
        }

        [Fact]
        public void SetPaused_SelectionCleared_ReTriggerServicesSwitchPipeline()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "ActiveService", StdoutPath = "out.log", StderrPath = "err.log" };
                    vm.SelectedService = service;

                    // A pause is ignored until the logs of the new selection are loaded (#8628)
                    Assert.True(SpinWait.SpinUntil(() => !TestReflection.GetField<bool>(vm, "_isSwitchingService"), TestTimeouts.CiGenerous));
                    vm.SetPaused(true);
                    Assert.True(vm.IsPaused);

                    // Capture the tracking session ID right before deactivating the selection loop
                    int initialSessionId = TestReflection.GetField<int>(vm, "_currentSessionId");

                    // Act - Toggle selection state back to false to trigger the internal conditional reset pathway loop block
                    vm.SetPaused(false);

                    // Assert
                    // 1. Verify the foundational UI pause flag state flipped back cleanly
                    Assert.False(vm.IsPaused);

                    // 2. Verify that the internal switch pipeline was actively re-triggered.
                    // Re-triggering the log-switching engine forces the view model to increment the session identifier
                    // to completely sever past background async streams.
                    int postDeactivationSessionId = TestReflection.GetField<int>(vm, "_currentSessionId");

                    Assert.True(postDeactivationSessionId > initialSessionId,
                        $"The service switch pipeline was not re-triggered. The tracking session ID remained at {initialSessionId}.");
                }
            });
        }

        [Fact]
        public void Dispose_CalledMultipleTimes_ReturnsSilentlyThroughInternalDisposedValueGuard()
        {
            // Arrange, Act & Assert
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    var vm = CreateViewModel();

                    // Arrange - Verify initial state before disposal context
                    bool isDisposedBefore = TestReflection.GetField<int>(vm, "_isDisposed") == 1;
                    Assert.False(isDisposedBefore, "A new ConsoleViewModel wrapper should not initialize in a pre-disposed state.");

                    // Act - First explicit teardown execution context
                    vm.Dispose();

                    // Assert - Guard must be active after primary disposal loop pass
                    bool isDisposedAfterFirst = TestReflection.GetField<int>(vm, "_isDisposed") == 1;
                    Assert.True(isDisposedAfterFirst, "The internal _isDisposed state guard was not toggled on the primary cleanup path execution.");

                    using (var sentinelCts = new CancellationTokenSource())
                    {
                        // Arrange - a token planted after the first Dispose stands in for state that a
                        // second, unguarded pass through ClearActiveSearchContext would cancel and dispose
                        TestReflection.SetField(vm, "_searchCts", sentinelCts);

                        // Act - Second teardown pass, reached naturally; nothing resets the guard in between
                        var doubleDisposeException = Record.Exception(vm.Dispose);

                        // Assert - The early return leaves the planted token untouched; without the guard
                        // the dispose body would run a second time and cancel it
                        Assert.Null(doubleDisposeException);
                        Assert.False(sentinelCts.IsCancellationRequested, "The disposed guard did not exit early: the second Dispose ran the dispose body again.");
                        Assert.Equal(1, TestReflection.GetField<int>(vm, "_isDisposed"));
                    }
                }
            });
        }

        #endregion

        #region Paused State Per Service Tests

        /// <summary>
        /// Selects a service, stops the monitoring timer and waits until the logs of the service are loaded.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="service">The service.</param>
        /// <returns>A task that completes when the logs are loaded.</returns>
        private static async Task SelectAndLoadAsync(ConsoleViewModel vm, ConsoleService service)
        {
            vm.SelectedService = service;
            TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();
            await WaitForLoadAsync(vm);
        }

        /// <summary>
        /// Waits until the logs of the selected service are loaded.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <returns>A task that completes when the logs are loaded.</returns>
        private static async Task WaitForLoadAsync(ConsoleViewModel vm)
        {
            for (int i = 0; i < 1000 && TestReflection.GetField<bool>(vm, "_isSwitchingService"); i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.False(TestReflection.GetField<bool>(vm, "_isSwitchingService"), "The logs were not loaded in time.");
        }

        /// <summary>
        /// Makes the repository report a state for the service <c>App</c>, whatever the case of the requested name.
        /// </summary>
        /// <param name="pid">The process ID, or <see langword="null"/> for a stopped service.</param>
        /// <param name="stdoutPath">The active standard output path.</param>
        private void SetupAppState(int? pid, string? stdoutPath)
        {
            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync(It.Is<string>(name => name.ToLowerInvariant() == "app"), It.IsAny<CancellationToken>()))
                            .ReturnsAsync(new ServiceConsoleStateDto { Pid = pid, ActiveStdoutPath = stdoutPath });
        }

        [Fact]
        public async Task SelectedService_ReturnWithANewListItem_RestoresThePauseByServiceName()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service was left, and a search recreated its list item without paths
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    SetupAppState(1, log.Path);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "App", Pid = 1, StdoutPath = log.Path });
                    var lines = vm.RawLines.ToList();
                    Assert.Equal(2, lines.Count);
                    vm.SetPaused(true);
                    await SelectAndLoadAsync(vm, null!);
                    Assert.False(vm.IsPaused);
                    Assert.Empty(vm.RawLines);
                    var item = new ConsoleService { Name = "APP", Pid = 1 };
                    var scrolls = new List<bool>();
                    vm.RequestScroll += force => scrolls.Add(force);

                    // Act
                    await SelectAndLoadAsync(vm, item);

                    // Assert - the kept lines are back, nothing scrolls or tails, and the next tick finds nothing to reload
                    Assert.True(vm.IsPaused);
                    Assert.Equal(lines, vm.RawLines);
                    Assert.Empty(scrolls);
                    Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    Assert.Equal(log.Path, item.StdoutPath);
                    int session = TestReflection.GetField<int>(vm, "_currentSessionId");
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    Assert.Equal(session, TestReflection.GetField<int>(vm, "_currentSessionId"));
                    Assert.True(vm.IsPaused);
                }
            });
        }

        [Theory]
        [InlineData("stopped")]
        [InlineData("restarted")]
        [InlineData("uninstalled")]
        [InlineData("other log")]
        [InlineData("log cleared")]
        [InlineData("log deleted")]
        [InlineData("lookup failed")]
        public async Task SelectedService_ReturnAfterTheSavedStateBecameInvalid_IsNotPaused(string change)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service was left
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "App", Pid = 1, StdoutPath = log.Path };
                    SetupAppState(1, log.Path);
                    await SelectAndLoadAsync(vm, service);
                    vm.SetPaused(true);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2 });
                    Assert.True(TestReflection.GetField<Dictionary<string, ConsolePausedState>>(vm, "_pausedStates")!.ContainsKey("app"));

                    switch (change)
                    {
                        case "stopped": SetupAppState(null, null); break;
                        case "restarted": SetupAppState(3, log.Path); break;
                        case "uninstalled":
                            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("App", It.IsAny<CancellationToken>())).ReturnsAsync((ServiceConsoleStateDto?)null);
                            break;
                        case "other log": SetupAppState(1, log.Path + ".new"); break;
                        case "log cleared": File.WriteAllText(log.Path, "new\r\n"); break;
                        case "log deleted": File.Delete(log.Path); break;
                        case "lookup failed":
                            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("App", It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database locked"));
                            break;
                    }

                    // Act
                    await SelectAndLoadAsync(vm, service);

                    // Assert - the console loaded the log as it is now, and the old state is gone
                    Assert.False(vm.IsPaused);
                    AssertNoSavedPausedState(vm);
                    int expectedLines = change == "log deleted" ? 0 : change == "log cleared" ? 1 : 2;
                    Assert.Equal(expectedLines, vm.RawLines.Count);
                }
            });
        }

        [Fact]
        public async Task SelectedService_LeftAgainBeforeTheRestoreEnds_KeepsTheSavedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the state lookup of the first return does not answer yet
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new ConsoleService { Name = "App", Pid = 1, StdoutPath = log.Path };
                    await SelectAndLoadAsync(vm, service);
                    vm.SetPaused(true);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2 });
                    var lookup = new TaskCompletionSource<ServiceConsoleStateDto?>();
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("App", It.IsAny<CancellationToken>())).Returns(lookup.Task);
                    vm.SelectedService = service;

                    // Act - the user leaves before the answer, which then comes too late, and returns
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2 });
                    lookup.SetResult(null);
                    await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                    Assert.False(vm.IsPaused);
                    SetupAppState(1, log.Path);
                    await SelectAndLoadAsync(vm, service);

                    // Assert
                    Assert.True(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_SelectedServiceRestartsWhilePaused_LeavesThePausedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the user paused the console of a running service
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "App", Pid = 1 });
                    vm.SetPaused(true);
                    Assert.True(vm.IsPaused);
                    SetupAppState(2, null);

                    // Act - the new process ID is the first sign of the restart
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;

                    // Assert
                    Assert.False(vm.IsPaused);
                    Assert.Equal("2", vm.Pid);
                }
            });
        }

        /// <summary>
        /// Makes the repository report a running service with one log.
        /// </summary>
        /// <param name="name">The name of the service.</param>
        /// <param name="pid">The process ID.</param>
        /// <param name="stdoutPath">The active standard output path.</param>
        private void SetupRunning(string name, int pid, string stdoutPath)
        {
            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync(name, It.IsAny<CancellationToken>()))
                            .ReturnsAsync(new ServiceConsoleStateDto { Pid = pid, ActiveStdoutPath = stdoutPath });
        }

        /// <summary>
        /// Selects a running service, waits until its log is loaded and pauses its console.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="name">The name of the service, whose process ID is always 1.</param>
        /// <param name="stdoutPath">The path of its log, which has lines.</param>
        /// <returns>The paused service, which is still selected.</returns>
        private async Task<ConsoleService> SelectAndPauseAsync(ConsoleViewModel vm, string name, string stdoutPath)
        {
            SetupRunning(name, 1, stdoutPath);
            var service = new ConsoleService { Name = name, Pid = 1, StdoutPath = stdoutPath };
            await SelectAndLoadAsync(vm, service);
            Assert.False(vm.IsPaused);
            Assert.NotEmpty(vm.RawLines);
            vm.SetPaused(true);
            Assert.True(vm.IsPaused);
            return service;
        }

        /// <summary>
        /// Pauses the console of a running service, leaves it and returns to it.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="name">The name of the service.</param>
        /// <param name="stdoutPath">The path of its log, which has lines.</param>
        /// <returns>The service, which is selected and paused again.</returns>
        private async Task<ConsoleService> PauseLeaveAndReturnAsync(ConsoleViewModel vm, string name, string stdoutPath)
        {
            var service = await SelectAndPauseAsync(vm, name, stdoutPath);
            await SelectAndLoadAsync(vm, null!);
            await SelectAndLoadAsync(vm, service);
            Assert.True(vm.IsPaused);
            AssertNoSavedPausedState(vm);
            return service;
        }

        /// <summary>
        /// Checks that no paused state is kept, neither for a service that is not shown nor for the selected one.
        /// </summary>
        /// <param name="vm">The view model.</param>
        private static void AssertNoSavedPausedState(ConsoleViewModel vm)
        {
            Assert.Empty(SavedNames(vm));
            Assert.Null(TestReflection.GetField<ConsolePausedState>(vm, "_pendingPausedState"));
        }

        /// <summary>
        /// Gets the names of the services whose paused state is kept, in alphabetical order.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <returns>The service names.</returns>
        private static string[] SavedNames(ConsoleViewModel vm)
        {
            return TestReflection.GetField<Dictionary<string, ConsolePausedState>>(vm, "_pausedStates")!.Keys.OrderBy(name => name).ToArray();
        }

        /// <summary>
        /// Waits until a condition holds.
        /// </summary>
        /// <param name="condition">The condition.</param>
        /// <returns>A task that completes when the condition holds.</returns>
        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (int i = 0; i < 1000 && !condition(); i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.True(condition(), "The condition did not hold in time.");
        }

        /// <summary>
        /// Runs a test while a log file cannot be read.
        /// </summary>
        /// <param name="path">The path of the log file.</param>
        /// <param name="denied"><see langword="true"/> to deny access to the file, <see langword="false"/> to lock it.</param>
        /// <param name="test">The test.</param>
        /// <returns>A task that completes when the test ended and the file can be read again.</returns>
        private static async Task WithUnreadableLogAsync(string path, bool denied, Func<Task> test)
        {
            if (!denied)
            {
                // A stopped tailer closes its handle a moment later
                FileStream? exclusive = null;
                await WaitUntilAsync(() =>
                {
                    try { exclusive = exclusive ?? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException) { /* try again */ }
                    return exclusive != null;
                });
                using (exclusive)
                {
                    await test();
                }
                return;
            }

            var file = new FileInfo(path);
            using (var identity = WindowsIdentity.GetCurrent())
            {
                Assert.NotNull(identity.User);
                var deny = new FileSystemAccessRule(identity.User, FileSystemRights.ReadData, AccessControlType.Deny);
                var acl = file.GetAccessControl();
                acl.AddAccessRule(deny);
                file.SetAccessControl(acl);
                try
                {
                    Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(path));
                    await test();
                }
                finally
                {
                    acl.RemoveAccessRule(deny);
                    file.SetAccessControl(acl);
                }
            }
        }

        [Fact]
        public async Task SelectedService_MorePausedServicesThanTheCap_EvictsTheLeastRecentlyUsedOne()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - room for two paused services
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(2);
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var first = await SelectAndPauseAsync(vm, "First", log.Path);
                    var second = await SelectAndPauseAsync(vm, "Second", log.Path);
                    var third = await SelectAndPauseAsync(vm, "Third", log.Path);

                    // Act
                    await SelectAndLoadAsync(vm, null!);

                    // Assert - the oldest one opens live, the others are still paused
                    Assert.Equal(new[] { "Second", "Third" }, TestReflection.GetField<Dictionary<string, ConsolePausedState>>(vm, "_pausedStates")!.Keys.OrderBy(name => name));
                    await SelectAndLoadAsync(vm, first);
                    Assert.False(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                    Assert.NotNull(TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    await SelectAndLoadAsync(vm, second);
                    Assert.True(vm.IsPaused);
                    await SelectAndLoadAsync(vm, third);
                    Assert.True(vm.IsPaused);
                }
            });
        }

        [Theory]
        [InlineData("Older")]
        [InlineData("OLDER")] // the service name in another case is the same service
        public async Task SelectedService_ReturnToAnOlderPausedService_EvictsTheUntouchedOneFirst(string returnName)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - room for two paused services, and the older one is visited again
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(2);
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await SelectAndPauseAsync(vm, "Older", log.Path);
                    await SelectAndPauseAsync(vm, "Untouched", log.Path);
                    SetupRunning(returnName, 1, log.Path);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = returnName, Pid = 1, StdoutPath = log.Path });
                    Assert.True(vm.IsPaused);
                    await SelectAndPauseAsync(vm, "Third", log.Path);

                    // Act
                    await SelectAndLoadAsync(vm, null!);

                    // Assert
                    Assert.Equal(new[] { returnName, "Third" }, SavedNames(vm));
                }
            });
        }

        [Theory]
        [InlineData(1, new[] { "Left" })]
        [InlineData(2, new[] { "Left", "Other" })]
        public async Task SelectedService_ReturnToTheOldestPausedServiceFromAPausedOne_DoesNotEvictIt(int cap, string[] expectedNames)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - every place is taken and the selected service is paused as well, so the return frees the place it needs
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(cap);
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var oldest = await SelectAndPauseAsync(vm, "Oldest", log.Path);
                    if (cap == 2) await SelectAndPauseAsync(vm, "Other", log.Path);
                    await SelectAndPauseAsync(vm, "Left", log.Path);

                    // Act
                    await SelectAndLoadAsync(vm, oldest);

                    // Assert - the service on screen does not count
                    Assert.True(vm.IsPaused);
                    Assert.Equal(expectedNames, SavedNames(vm));
                }
            });
        }

        [Fact]
        public async Task SelectedService_CapIsOne_KeepsOnePausedServiceBesidesTheOneOnScreen()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - two paused services and room for one of them
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(1);
                using (var logA = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (var logB = new TempFile(".log").Write("one\r\ntwo\r\nthree\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var serviceA = await SelectAndPauseAsync(vm, "A", logA.Path);
                    var linesOfA = vm.RawLines.ToList();
                    var serviceB = await SelectAndPauseAsync(vm, "B", logB.Path);
                    var linesOfB = vm.RawLines.ToList();

                    foreach (var round in new[] { 1, 2 })
                    {
                        // Act - back and forth
                        await SelectAndLoadAsync(vm, serviceA);

                        // Assert - each of them comes back paused with its own lines, and the other one is kept
                        Assert.True(vm.IsPaused, $"A in round {round}");
                        Assert.Equal(linesOfA, vm.RawLines);
                        Assert.Equal(new[] { "B" }, SavedNames(vm));
                        await SelectAndLoadAsync(vm, serviceB);
                        Assert.True(vm.IsPaused, $"B in round {round}");
                        Assert.Equal(linesOfB, vm.RawLines);
                        Assert.Equal(new[] { "A" }, SavedNames(vm));
                    }

                    // Act - a third paused service takes the only place away from A
                    var serviceC = await SelectAndPauseAsync(vm, "C", logA.Path);

                    // Assert - only the least recently used one opens live
                    Assert.Equal(new[] { "B" }, SavedNames(vm));
                    await SelectAndLoadAsync(vm, serviceB);
                    Assert.True(vm.IsPaused);
                    Assert.Equal(linesOfB, vm.RawLines);
                    await SelectAndLoadAsync(vm, serviceC);
                    Assert.True(vm.IsPaused);
                    await SelectAndLoadAsync(vm, serviceA);
                    Assert.False(vm.IsPaused);
                    Assert.Equal(new[] { "C" }, SavedNames(vm));
                }
            });
        }

        [Fact]
        public async Task SelectedService_CapIsZero_KeepsNoPausedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(0);
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    int saves = 0;
                    vm.PausedStateSaving += _ => saves++;
                    var service = await SelectAndPauseAsync(vm, "App", log.Path);

                    // Act
                    await SelectAndLoadAsync(vm, null!);

                    // Assert - nothing was saved, not even for a moment, and the service opens live
                    Assert.Equal(0, saves);
                    AssertNoSavedPausedState(vm);
                    await SelectAndLoadAsync(vm, service);
                    Assert.False(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                }
            });
        }

        [Theory]
        [InlineData("stopped")]
        [InlineData("restarted")]
        [InlineData("log deleted")]
        public async Task SelectedService_SavedStateBecameInvalid_FreesItsPlace(string change)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - both places are taken, and the state of the newest service becomes invalid
                _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(2);
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (var brokenLog = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await SelectAndPauseAsync(vm, "Valid", log.Path);
                    var broken = await SelectAndPauseAsync(vm, "Broken", brokenLog.Path);
                    await SelectAndLoadAsync(vm, null!);
                    switch (change)
                    {
                        case "stopped":
                            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("Broken", It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceConsoleStateDto());
                            break;
                        case "restarted": SetupRunning("Broken", 2, brokenLog.Path); break;
                        case "log deleted": File.Delete(brokenLog.Path); break;
                    }
                    await SelectAndLoadAsync(vm, broken);
                    Assert.False(vm.IsPaused);

                    // Act - another service takes the free place
                    await SelectAndPauseAsync(vm, "New", log.Path);
                    await SelectAndLoadAsync(vm, null!);

                    // Assert
                    Assert.Equal(new[] { "New", "Valid" }, TestReflection.GetField<Dictionary<string, ConsolePausedState>>(vm, "_pausedStates")!.Keys.OrderBy(name => name));
                }
            });
        }

        [Fact]
        public async Task SelectedService_ReturnToAPausedService_DoesNotReadItsLog()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service was left, and its log can be opened but every read of it fails
                using (var file = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = await SelectAndPauseAsync(vm, "App", file.Path);
                    await SelectAndLoadAsync(vm, null!);
                    using (var writer = new FileStream(file.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                    {
                        writer.Lock(0, writer.Length);
                        Assert.Throws<IOException>(() =>
                        {
                            using (var reader = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) reader.ReadByte();
                        });

                        // Act
                        var log = await LogCapture.RunAsync(() => SelectAndLoadAsync(vm, service), Servy.Core.Logging.LogLevel.Debug);

                        // Assert - a history load would have reported the failed read
                        Assert.True(vm.IsPaused);
                        Assert.Equal(2, vm.RawLines.Count);
                        Assert.DoesNotContain("History load", log);
                    }
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SelectedService_ReturnWhenTheLogCannotBeOpened_IsNotPaused(bool denied)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service was left
                using (var file = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = await SelectAndPauseAsync(vm, "App", file.Path);
                    await SelectAndLoadAsync(vm, null!);
                    await WithUnreadableLogAsync(file.Path, denied, async () =>
                    {
                        // Act
                        var log = await LogCapture.RunAsync(() => SelectAndLoadAsync(vm, service));

                        // Assert
                        Assert.False(vm.IsPaused);
                        Assert.Empty(vm.RawLines);
                        AssertNoSavedPausedState(vm);
                        Assert.Contains("Could not check the logs of a paused console; showing its live logs.", log);
                    });
                }
            });
        }

        [Fact]
        public async Task SelectedService_ReturnFailsBeforeTheLogsAreChecked_LeavesAnEmptyUnpausedConsole()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a device path makes the return look up the configured path, which fails by then
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    string devicePath = @"\\?\" + log.Path;
                    _serviceRepoMock.Setup(r => r.GetByNameAsync("App", false, It.IsAny<CancellationToken>()))
                                    .ReturnsAsync(new ServiceDto { Name = "App", StdoutPath = devicePath });
                    var service = await SelectAndPauseAsync(vm, "App", devicePath);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2, StdoutPath = log.Path });
                    Assert.Single(TestReflection.GetField<Dictionary<string, ConsolePausedState>>(vm, "_pausedStates")!);
                    Assert.Equal(2, vm.RawLines.Count);
                    _serviceRepoMock.Setup(r => r.GetByNameAsync("App", false, It.IsAny<CancellationToken>()))
                                    .ThrowsAsync(new InvalidOperationException("database locked"));

                    // Act
                    await SelectAndLoadAsync(vm, service);

                    // Assert - neither the saved state nor the lines of the other service are left
                    Assert.False(vm.IsPaused);
                    Assert.Empty(vm.RawLines);
                    AssertNoSavedPausedState(vm);
                }
            });
        }

        [Fact]
        public async Task ClearSelectionCommand_AfterAReturnToAPausedService_DropsItsSavedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await PauseLeaveAndReturnAsync(vm, "App", log.Path);

                    // Act
                    vm.ClearSelectionCommand.Execute(null);
                    AssertNoSavedPausedState(vm);
                    await WaitUntilAsync(() => TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer") != null);

                    // Assert
                    Assert.False(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                }
            });
        }

        [Theory]
        [InlineData("stopped", true, 0)]
        [InlineData("uninstalled", true, 0)]
        [InlineData("restarted", true, 2)]
        [InlineData("other log", true, 0)]
        [InlineData("other log", false, 0)]
        [InlineData("log cleared", true, 1)]
        [InlineData("log cleared", false, 1)]
        [InlineData("log replaced", true, 2)]
        [InlineData("log deleted", true, 0)]
        [InlineData("log deleted", false, 0)]
        public async Task OnTickAsync_SelectedPausedServiceChanges_DropsItsPause(string change, bool wasLeft, int expectedLines)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the selected service is paused, with or without a return to it
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    if (wasLeft) await PauseLeaveAndReturnAsync(vm, "App", log.Path);
                    else await SelectAndPauseAsync(vm, "App", log.Path);

                    switch (change)
                    {
                        case "stopped": SetupAppState(null, null); break;
                        case "uninstalled":
                            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("App", It.IsAny<CancellationToken>())).ReturnsAsync((ServiceConsoleStateDto?)null);
                            break;
                        case "restarted": SetupAppState(3, log.Path); break;
                        case "other log": SetupAppState(1, log.Path + ".new"); break;
                        case "log cleared": File.WriteAllText(log.Path, "new\r\n"); break;
                        case "log replaced": File.SetCreationTimeUtc(log.Path, File.GetCreationTimeUtc(log.Path).AddHours(-1)); break;
                        case "log deleted": File.Delete(log.Path); break;
                    }

                    // Act
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;

                    // Assert - the console shows the logs as they are now
                    Assert.False(vm.IsPaused);
                    AssertNoSavedPausedState(vm);
                    await WaitUntilAsync(() => vm.RawLines.Count == expectedLines);
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OnTickAsync_LogOfTheSelectedPausedServiceCannotBeOpened_DropsItsPause(bool denied)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await PauseLeaveAndReturnAsync(vm, "App", log.Path);
                    await WithUnreadableLogAsync(log.Path, denied, async () =>
                    {
                        // Act
                        await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;

                        // Assert
                        Assert.False(vm.IsPaused);
                        AssertNoSavedPausedState(vm);
                        await WaitUntilAsync(() => vm.RawLines.Count == 0);
                    });
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_ReportsThePathsOfANewListItemDuringTheRestore_KeepsTheSavedState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a search recreated the list item without paths, and the check of its saved state does not end yet
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await SelectAndPauseAsync(vm, "App", log.Path);
                    await SelectAndLoadAsync(vm, null!);
                    var lookup = new TaskCompletionSource<ServiceConsoleStateDto?>();
                    _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync("App", It.IsAny<CancellationToken>())).Returns(lookup.Task);
                    vm.SelectedService = new ConsoleService { Name = "App", Pid = 1 };
                    TestReflection.GetField<DispatcherTimer>(vm, "_timer")?.Stop();
                    SetupRunning("App", 1, log.Path);

                    // Act
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;
                    lookup.SetResult(null);
                    await WaitForLoadAsync(vm);

                    // Assert
                    Assert.True(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                }
            });
        }

        [Theory]
        [InlineData(false, 0, false)]  // the tailer of the selected service failed
        [InlineData(false, -1, true)]  // the tailer of an earlier session failed
        [InlineData(true, 0, true)]    // the tailer was only disposed
        public async Task HandleTailFailure_EndsOnlyThePauseOfItsOwnSession(bool disposed, int sessionOffset, bool expectedPaused)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await PauseLeaveAndReturnAsync(vm, "App", log.Path);
                    int sessionId = TestReflection.GetField<int>(vm, "_currentSessionId") + sessionOffset;
                    Exception exception = disposed ? new ObjectDisposedException("tailer") : (Exception)new IOException("disk error");

                    // Act
                    TestReflection.InvokeNonPublic(vm, "HandleTailFailure", exception, sessionId);

                    // Assert - the pause is saved for the next visit only when it did not end
                    Assert.Equal(expectedPaused, vm.IsPaused);
                    await SelectAndLoadAsync(vm, null!);
                    Assert.Equal(expectedPaused ? new[] { "App" } : new string[0], SavedNames(vm));
                }
            });
        }

        [Fact]
        public async Task HandleTailFailure_ConsoleIsNotPaused_DoesNotReloadTheLogs()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the console of a running service shows live output
                using (var log = new TempFile(".log").Write("one\r\ntwo\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    SetupRunning("App", 1, log.Path);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "App", Pid = 1, StdoutPath = log.Path });
                    Assert.False(vm.IsPaused);
                    int sessionId = TestReflection.GetField<int>(vm, "_currentSessionId");
                    var tailer = TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer");
                    Assert.NotNull(tailer);

                    // Act
                    TestReflection.InvokeNonPublic(vm, "HandleTailFailure", new IOException("disk error"), sessionId);

                    // Assert - no new session was started and the lines and the tailer are the same
                    Assert.Equal(sessionId, TestReflection.GetField<int>(vm, "_currentSessionId"));
                    Assert.Same(tailer, TestReflection.GetField<LogTailer>(vm, "_activeStdoutTailer"));
                    Assert.False(vm.IsPaused);
                    Assert.Equal(2, vm.RawLines.Count);
                }
            });
        }

        /// <summary>
        /// Makes the repository report a running service <c>App</c> with process ID 1 and two logs.
        /// </summary>
        /// <param name="stdoutPath">The active standard output path.</param>
        /// <param name="stderrPath">The active standard error path.</param>
        private void SetupAppStateWithStderr(string stdoutPath, string stderrPath)
        {
            _serviceRepoMock.Setup(r => r.GetServiceConsoleStateAsync(It.Is<string>(name => name.ToLowerInvariant() == "app"), It.IsAny<CancellationToken>()))
                            .ReturnsAsync(new ServiceConsoleStateDto { Pid = 1, ActiveStdoutPath = stdoutPath, ActiveStderrPath = stderrPath });
        }

        /// <summary>
        /// Selects the service <c>App</c> with two logs, waits until they are loaded and pauses its console.
        /// </summary>
        /// <param name="vm">The view model.</param>
        /// <param name="stdoutPath">The path of its standard output log, which has lines.</param>
        /// <param name="stderrPath">The path of its standard error log, which has lines.</param>
        /// <returns>The paused service, which is still selected.</returns>
        private async Task<ConsoleService> SelectAndPauseWithStderrAsync(ConsoleViewModel vm, string stdoutPath, string stderrPath)
        {
            SetupAppStateWithStderr(stdoutPath, stderrPath);
            var service = new ConsoleService { Name = "App", Pid = 1, StdoutPath = stdoutPath, StderrPath = stderrPath };
            await SelectAndLoadAsync(vm, service);
            vm.SetPaused(true);
            Assert.True(vm.IsPaused);
            return service;
        }

        [Fact]
        public async Task SelectedService_ReturnToAPausedServiceWithAStderrLog_RestoresBothStreams()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service with two logs was left
                using (var outLog = new TempFile(".log").Write("out one\r\nout two\r\n"))
                using (var errLog = new TempFile(".log").Write("err one\r\nerr two\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    await SelectAndPauseWithStderrAsync(vm, outLog.Path, errLog.Path);
                    var lines = vm.RawLines.ToList();
                    Assert.Equal(4, lines.Count);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2 });
                    var item = new ConsoleService { Name = "App", Pid = 1 };

                    // Act
                    await SelectAndLoadAsync(vm, item);

                    // Assert - the lines of both logs are back, and the new list item has both paths again
                    Assert.True(vm.IsPaused);
                    Assert.Equal(lines, vm.RawLines);
                    Assert.Equal(outLog.Path, item.StdoutPath);
                    Assert.Equal(errLog.Path, item.StderrPath);
                    Assert.Null(TestReflection.GetField<LogTailer>(vm, "_activeStderrTailer"));
                }
            });
        }

        [Theory]
        [InlineData("other stderr log", 4)]
        [InlineData("stderr log cleared", 3)]
        [InlineData("stderr log deleted", 2)]
        public async Task SelectedService_ReturnAfterTheStderrLogChanged_IsNotPaused(string change, int expectedLines)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a paused service with two logs was left
                using (var outLog = new TempFile(".log").Write("out one\r\nout two\r\n"))
                using (var errLog = new TempFile(".log").Write("err one\r\nerr two\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = await SelectAndPauseWithStderrAsync(vm, outLog.Path, errLog.Path);
                    await SelectAndLoadAsync(vm, new ConsoleService { Name = "Other", Pid = 2 });

                    switch (change)
                    {
                        case "other stderr log": SetupAppStateWithStderr(outLog.Path, errLog.Path + ".new"); break;
                        case "stderr log cleared": File.WriteAllText(errLog.Path, "new\r\n"); break;
                        case "stderr log deleted": File.Delete(errLog.Path); break;
                    }

                    // Act
                    await SelectAndLoadAsync(vm, service);

                    // Assert - the console loaded the logs as they are now, and the old state is gone
                    Assert.False(vm.IsPaused);
                    AssertNoSavedPausedState(vm);
                    Assert.Equal(expectedLines, vm.RawLines.Count);
                }
            });
        }

        [Theory]
        [InlineData("stderr log cleared", true, 3)]
        [InlineData("stderr log cleared", false, 3)]
        [InlineData("stderr log deleted", true, 2)]
        [InlineData("stderr log deleted", false, 2)]
        public async Task OnTickAsync_StderrLogOfTheSelectedPausedServiceIsLost_DropsItsPause(string change, bool wasLeft, int expectedLines)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - the selected service is paused with two logs, with or without a return to it
                using (var outLog = new TempFile(".log").Write("out one\r\nout two\r\n"))
                using (var errLog = new TempFile(".log").Write("err one\r\nerr two\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = await SelectAndPauseWithStderrAsync(vm, outLog.Path, errLog.Path);
                    if (wasLeft)
                    {
                        await SelectAndLoadAsync(vm, null!);
                        await SelectAndLoadAsync(vm, service);
                        Assert.True(vm.IsPaused);
                    }

                    switch (change)
                    {
                        case "stderr log cleared": File.WriteAllText(errLog.Path, "new\r\n"); break;
                        case "stderr log deleted": File.Delete(errLog.Path); break;
                    }

                    // Act
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;

                    // Assert - the console shows the logs as they are now
                    Assert.False(vm.IsPaused);
                    AssertNoSavedPausedState(vm);
                    await WaitUntilAsync(() => vm.RawLines.Count == expectedLines);
                }
            });
        }

        [Fact]
        public async Task OnTickAsync_StderrLogClearedAfterAReturnFromAnotherPausedService_DropsItsPause()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - a service with one log was paused between leaving App and returning to it
                using (var outLog = new TempFile(".log").Write("out one\r\nout two\r\n"))
                using (var errLog = new TempFile(".log").Write("err one\r\nerr two\r\n"))
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = await SelectAndPauseWithStderrAsync(vm, outLog.Path, errLog.Path);
                    await SelectAndPauseAsync(vm, "Other", outLog.Path);
                    await SelectAndLoadAsync(vm, service);
                    Assert.True(vm.IsPaused);
                    File.WriteAllText(errLog.Path, "new\r\n");

                    // Act
                    await (Task)TestReflection.InvokeNonPublic(vm, "OnTickAsync")!;

                    // Assert - the checkpoint of the restored state is checked, not that of the other service
                    Assert.False(vm.IsPaused);
                    await WaitUntilAsync(() => vm.RawLines.Count == 3);
                }
            });
        }

        #endregion
    }
}
