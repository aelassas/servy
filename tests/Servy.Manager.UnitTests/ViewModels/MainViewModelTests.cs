using Microsoft.Extensions.DependencyInjection;
using Moq;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Theming;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using static Servy.Manager.ViewModels.MainViewModel;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.ViewModels
{
    [Collection(AmbientTestCollection.Name)]
    public class MainViewModelTests : IDisposable
    {
        private readonly Mock<IServiceManager> _serviceManagerMock;
        private readonly Mock<IServiceRepository> _serviceRepositoryMock;
        private readonly Mock<IHelpService> _helpServiceMock;
        private readonly Mock<IServiceCommands> _serviceCommandsMock;
        private readonly Mock<IMessageBoxService> _messageBoxServiceMock;
        private readonly Mock<IAppConfiguration> _appConfigMock;
        private readonly Mock<ICursorService> _cursorServiceMock;
        private readonly Mock<IProcessHelper> _processHelperMock;
        private readonly Mock<IProcessKiller> _processKillerMock;

        // Child ViewModels
        private readonly Mock<PerformanceViewModel> _performanceViewModelMock;
        private readonly Mock<ConsoleViewModel> _consoleViewModelMock;
        private readonly Mock<DependenciesViewModel> _dependenciesViewModelMock;
        private readonly Mock<IEventLogService> _eventLogServiceMock;
        private readonly Mock<LogsViewModel> _logsViewModelMock;

        // Track generated SUT view model instances to enforce complete memory containment cleanup
        private readonly TrackedViewModels _allocatedViewModels = new TrackedViewModels();

        public MainViewModelTests()
        {
            _serviceManagerMock = new Mock<IServiceManager>();
            _serviceRepositoryMock = new Mock<IServiceRepository>();
            _helpServiceMock = new Mock<IHelpService>();
            _serviceCommandsMock = new Mock<IServiceCommands>();
            _messageBoxServiceMock = new Mock<IMessageBoxService>();
            _cursorServiceMock = new Mock<ICursorService>();
            _processHelperMock = new Mock<IProcessHelper>();
            _processKillerMock = new Mock<IProcessKiller>();

            var uiDispatcherMock = new Mock<IUiDispatcher>();
            uiDispatcherMock.Setup(d => d.YieldAsync()).Returns(Task.CompletedTask);

            _appConfigMock = new Mock<IAppConfiguration>();
            _appConfigMock.Setup(c => c.RefreshIntervalInSeconds).Returns(5);
            _appConfigMock.Setup(c => c.PerformanceRefreshIntervalMs).Returns(1000);
            _appConfigMock.Setup(c => c.ConsoleMaxLines).Returns(500);
            _appConfigMock.Setup(c => c.ConsoleMaxPausedServices).Returns(10);
            _appConfigMock.Setup(c => c.PerformanceMaxCachedServices).Returns(10);
            _appConfigMock.Setup(c => c.DependenciesRefreshIntervalMs).Returns(1000);
            _appConfigMock.Setup(c => c.DependenciesMaxCachedServices).Returns(100);
            _appConfigMock.Setup(c => c.ConsoleRefreshIntervalMs).Returns(500);
            _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(true);
            _appConfigMock.Setup(c => c.MaxBulkOperationParallelism).Returns(2);

            _performanceViewModelMock = new Mock<PerformanceViewModel>(
                _serviceRepositoryMock.Object,
                _serviceCommandsMock.Object,
                _appConfigMock.Object,
                _cursorServiceMock.Object,
                _processHelperMock.Object,
                uiDispatcherMock.Object);

            _consoleViewModelMock = new Mock<ConsoleViewModel>(
                _serviceRepositoryMock.Object,
                _serviceCommandsMock.Object,
                _messageBoxServiceMock.Object,
                _appConfigMock.Object,
                _cursorServiceMock.Object,
                uiDispatcherMock.Object);

            _dependenciesViewModelMock = new Mock<DependenciesViewModel>(
                _serviceRepositoryMock.Object,
                _serviceManagerMock.Object,
                _serviceCommandsMock.Object,
                _appConfigMock.Object,
                _cursorServiceMock.Object,
                uiDispatcherMock.Object,
                _messageBoxServiceMock.Object);

            _eventLogServiceMock = new Mock<IEventLogService>();

            _logsViewModelMock = new Mock<LogsViewModel>(
                _appConfigMock.Object,
                _eventLogServiceMock.Object,
                _cursorServiceMock.Object,
                _messageBoxServiceMock.Object);
        }

        private MainViewModel CreateViewModel(Dispatcher? dispatcher = null)
        {
            // Always fall back to the explicit thread-bound Dispatcher context
            // instead of cross-contaminating shared static application references.
            var vm = new MainViewModel(
                _serviceManagerMock.Object,
                _serviceRepositoryMock.Object,
                _serviceCommandsMock.Object,
                _helpServiceMock.Object,
                _messageBoxServiceMock.Object,
                _performanceViewModelMock.Object,
                _consoleViewModelMock.Object,
                _dependenciesViewModelMock.Object,
                _logsViewModelMock.Object,
                _appConfigMock.Object,
                _cursorServiceMock.Object,
                _processHelperMock.Object,
                dispatcher ?? Dispatcher.CurrentDispatcher
            );

            _allocatedViewModels.Track(vm);
            return vm;
        }

        #region Private Message Pump Redirection Helpers

        /// <summary>
        /// Centralizes the message pump execution frame ceremony to eliminate copy-pasted boilerplate,
        /// ensuring asynchronous operations push background tasks onto the STA apartment cleanly.
        /// </summary>
        private static void RunOnPump(Dispatcher dispatcher, Func<Task> action)
        {
            var frame = new DispatcherFrame();
            ExceptionDispatchInfo? pumpFailure = null;

            _ = dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await action();
                }
                catch (Exception ex)
                {
                    // Capture rather than swallow, so the frame still unwinds cleanly but a command that
                    // throws fails its test instead of disappearing. Callers that expect an exception
                    // catch it inside their own action before it reaches here.
                    pumpFailure = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    frame.Continue = false;
                }
            }, DispatcherPriority.Normal);

            var sw = Stopwatch.StartNew();
            var watchdog = new DispatcherTimer(DispatcherPriority.Send)
            {
                Interval = TestTimeouts.CiGenerous
            };
            watchdog.Tick += (s, e) => { frame.Continue = false; };
            watchdog.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { watchdog.Stop(); }
            Assert.True(sw.Elapsed < TestTimeouts.CiGenerous, "Pump timed out");
            pumpFailure?.Throw();
        }

        #endregion

        #region Constructors & Properties

        [Theory]
        [InlineData(0, "serviceManager")]
        [InlineData(1, "serviceRepository")]
        [InlineData(2, "serviceCommands")]
        [InlineData(3, "helpService")]
        [InlineData(4, "messageBoxService")]
        [InlineData(5, "performanceVM")]
        [InlineData(6, "consoleVM")]
        [InlineData(7, "dependenciesVM")]
        [InlineData(8, "logsVM")]
        [InlineData(9, "appConfig")]
        [InlineData(10, "cursorService")]
        [InlineData(11, "processHelper")]
        public void Constructor_NullGuards_ThrowsArgumentNullException(int nullParamIndex, string expectedParamName)
        {
            // Arrange & Act & Assert
            Helper.RunOnSTA(() =>
            {
                var ex = Assert.Throws<ArgumentNullException>(() => new MainViewModel(
                    nullParamIndex == 0 ? null! : _serviceManagerMock.Object,
                    nullParamIndex == 1 ? null! : _serviceRepositoryMock.Object,
                    nullParamIndex == 2 ? null! : _serviceCommandsMock.Object,
                    nullParamIndex == 3 ? null! : _helpServiceMock.Object,
                    nullParamIndex == 4 ? null! : _messageBoxServiceMock.Object,
                    nullParamIndex == 5 ? null! : _performanceViewModelMock.Object,
                    nullParamIndex == 6 ? null! : _consoleViewModelMock.Object,
                    nullParamIndex == 7 ? null! : _dependenciesViewModelMock.Object,
                    nullParamIndex == 8 ? null! : _logsViewModelMock.Object,
                    nullParamIndex == 9 ? null! : _appConfigMock.Object,
                    nullParamIndex == 10 ? null! : _cursorServiceMock.Object,
                    nullParamIndex == 11 ? null! : _processHelperMock.Object,
                    Dispatcher.CurrentDispatcher));

                Assert.Equal(expectedParamName, ex.ParamName);
            }, createApp: true);
        }

        [Fact]
        public void Constructor_DesignTime_DoesNotThrow()
        {
            // Arrange & Act & Assert
            Helper.RunOnSTA(() =>
            {
                var vm = new MainViewModel();
                _allocatedViewModels.Track(vm);
                Assert.NotNull(vm);
            }, createApp: true);
        }

        [Fact]
        public void ServiceCommands_Setter_UpdatesChildViewModels()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var newCommands = new Mock<IServiceCommands>().Object;

                // Act
                vm.ServiceCommands = newCommands;

                // Assert
                Assert.Equal(newCommands, vm.PerformanceVM.ServiceCommands);
                Assert.Equal(newCommands, vm.ConsoleVM.ServiceCommands);
                Assert.Equal(newCommands, vm.DependenciesVM.ServiceCommands);
            }, createApp: true);
        }

        [Fact]
        public void ServiceCommands_Setter_StoresTheValue()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var newCommands = new Mock<IServiceCommands>().Object;

                // Act
                vm.ServiceCommands = newCommands;

                // Assert
                Assert.Same(newCommands, vm.ServiceCommands);
            }, createApp: true);
        }

        [Fact]
        public void ServiceCommands_Setter_RaisesPropertyChanged()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var newCommands = new Mock<IServiceCommands>().Object;
                var raised = new List<string?>();
                vm.PropertyChanged += (s, e) => raised.Add(e.PropertyName);

                // Act
                vm.ServiceCommands = newCommands;

                // Assert
                Assert.Contains(nameof(MainViewModel.ServiceCommands), raised);
            }, createApp: true);
        }

        [Fact]
        public void ServiceCommands_Setter_Null_ThrowsArgumentNullException()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var original = vm.ServiceCommands;

                // Act
                var ex = Assert.Throws<ArgumentNullException>(() => vm.ServiceCommands = null!);

                // Assert
                Assert.Equal("value", ex.ParamName);
                Assert.Same(original, vm.ServiceCommands);
            }, createApp: true);
        }

        [Fact]
        public void AppConfig_PropertyChanged_UpdatesConfiguratorEnabled()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                // Initialize state: set to false and fire change notification
                _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(false);
                _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.IsDesktopAppAvailable)));
                Assert.False(vm.IsConfiguratorEnabled);

                // Act 1 (Control)
                // Flip the mock value to true. If the view model filters correctly, raising an irrelevant
                // property will NOT trigger a re-read, and the VM state will stay 'false'.
                _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(true);
                _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs("OtherProperty"));

                // Assert 1: Verify the unrelated property change notification was ignored cleanly
                Assert.False(vm.IsConfiguratorEnabled);

                // Act 2 (Positive Path)
                // Now fire the expected property change to prove that it reacts to the matching name filter rule
                _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.IsDesktopAppAvailable)));

                // Assert 2: Verify the target property filter caught the notification and updated the state
                Assert.True(vm.IsConfiguratorEnabled);
            }, createApp: true);
        }

        #endregion

        #region Search & SelectAll Cascades

        [Fact]
        public async Task SearchCommand_PopulatesServicesAndHandlesSelectAllStates()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var services = new List<Service>
                {
                    new Service { Name = "S1", IsInstalled = true },
                    new Service { Name = "S2", IsInstalled = true }
                };

                // The query is pinned: the loose mock returns no rows for any other text, so a search that
                // drops what the user typed fails the row count below
                vm.SearchText = "Servy";
                _serviceCommandsMock.Setup(c => c.SearchServicesAsync("Servy", true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(services);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                // Assert
                var view = vm.ServicesView.Cast<ServiceRowViewModel>().ToList();
                Assert.Equal(2, view.Count);

                // Branch 1: SelectAll true -> All children true
                vm.SelectAll = true;
                Assert.True(view[0].IsChecked);
                Assert.True(view[1].IsChecked);

                // Branch 2: Child modified to false -> SelectAll becomes null (Indeterminate)
                view[0].IsChecked = false;
                Assert.Null(vm.SelectAll);
                Assert.True(vm.HasSelectedServices);

                // Branch 3: All children false -> SelectAll becomes false
                view[1].IsChecked = false;
                Assert.False(vm.SelectAll);
                Assert.False(vm.HasSelectedServices);

                // Branch 4: Double-set skip - redundant set must be a no-op
                var raised = false;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(vm.SelectAll)) raised = true; };
                vm.SelectAll = false;
                Assert.False(raised);

                await Task.CompletedTask;
            }, createApp: true);
        }
        [Fact]
        public async Task SearchCommand_HandsThePipelineTokenToTheFetch()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                // Capture, during the fetch, both the token the search received and the token of the
                // source the pipeline swapped in. A search that passes CancellationToken.None gets a token
                // that cannot be canceled and is not equal to the source's token.
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                CancellationToken received = default;
                CancellationToken expected = default;

                _serviceCommandsMock.Setup(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                    .Callback<string, bool, CancellationToken>((query, calculatePerf, token) =>
                    {
                        received = token;
                        expected = TestReflection.GetField<CancellationTokenSource>(vm, "_searchCts").Token;
                    })
                    .ReturnsAsync(new List<Service>());

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                // Assert
                Assert.True(received.CanBeCanceled);
                Assert.Equal(expected, received);

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_SecondSearch_DisposesAndUnhooksPreviousRows()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                _serviceCommandsMock.SetupSequence(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new List<Service> { new Service { Name = "Old", IsInstalled = true } })
                    .ReturnsAsync(new List<Service> { new Service { Name = "New", IsInstalled = true } });

                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                var oldRow = vm.ServicesView.Cast<ServiceRowViewModel>().Single();
                Assert.Equal("Old", oldRow.Name);

                // Act
                // The second search rebuilds the collection, which runs the search's own dispose-and-unhook
                // loop over the rows the first search created. MainViewModel.Dispose has a separate loop.
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                // Assert
                Assert.Equal("New", vm.ServicesView.Cast<ServiceRowViewModel>().Single().Name);

                // The previous row was disposed, so it no longer holds its subscription to its Service model
                Assert.True(TestReflection.GetField<bool>(oldRow, "_disposed"));

                // And it was unhooked from the parent, so a stale row can no longer drive the parent's
                // selection state. ServiceRowViewModel.Dispose does not clear its own PropertyChanged
                // invocation list, so this is what pins the explicit unsubscription rather than the Dispose.
                var raised = false;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(vm.HasSelectedServices)) raised = true; };
                oldRow.IsChecked = true;
                Assert.False(raised);

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_RunThreeTimes_ReportsEachRowCountInTheFooterWithItsOwnTemplate()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - two rows for the first search, one for the second, none for the third
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                _serviceCommandsMock.SetupSequence(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new List<Service>
                    {
                        new Service { Name = "A", IsInstalled = true },
                        new Service { Name = "B", IsInstalled = true },
                    })
                    .ReturnsAsync(new List<Service> { new Service { Name = "C", IsInstalled = true } })
                    .ReturnsAsync(new List<Service>());

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });
                var rowsAfterFirst = vm.ServicesView.Cast<ServiceRowViewModel>().Count();
                var footerAfterFirst = vm.FooterText;

                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });
                var rowsAfterSecond = vm.ServicesView.Cast<ServiceRowViewModel>().Count();
                var footerAfterSecond = vm.FooterText;

                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });
                var rowsAfterThird = vm.ServicesView.Cast<ServiceRowViewModel>().Count();
                var footerAfterThird = vm.FooterText;

                // Assert - the rows are the ones the pipeline counted
                Assert.Equal(2, rowsAfterFirst);
                Assert.Equal(1, rowsAfterSecond);
                Assert.Equal(0, rowsAfterThird);

                // Assert - each count picked its own template ({1} is the duration, so compare the part before it)
                Assert.StartsWith(string.Format(Strings.Footer_Service_Many, "2", "|").Split('|')[0], footerAfterFirst);
                Assert.StartsWith(string.Format(Strings.Footer_Service_One, "1", "|").Split('|')[0], footerAfterSecond);
                Assert.StartsWith(string.Format(Strings.Footer_Service_None, "0", "|").Split('|')[0], footerAfterThird);

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_SupersededWhileApplyIsQueued_KeepsGridAndStartsNoRefresh()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                _serviceCommandsMock.SetupSequence(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new List<Service> { new Service { Name = "Old", IsInstalled = true } })
                    .ReturnsAsync(new List<Service> { new Service { Name = "New", IsInstalled = true } });

                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                var oldRow = vm.ServicesView.Cast<ServiceRowViewModel>().Single();
                var ctsBefore = TestReflection.GetField<CancellationTokenSource>(vm, "_cts");

                // When the second search queues its Background apply callback (after the rows-built check),
                // cancel it at Normal priority so the cancellation lands before the callback runs.
                var cancelPosted = false;
                DispatcherHookEventHandler onPosted = (s, e) =>
                {
                    var searches = _serviceCommandsMock.Invocations.Count(i => i.Method.Name == nameof(IServiceCommands.SearchServicesAsync));
                    if (!cancelPosted && searches == 2 && e.Operation.Priority == DispatcherPriority.Background)
                    {
                        cancelPosted = true;
                        currentDispatcher.BeginInvoke(DispatcherPriority.Normal,
                            new Action(() => TestReflection.InvokeNonPublic(vm, "ClearActiveSearchContext")));
                    }
                };
                currentDispatcher.Hooks.OperationPosted += onPosted;

                try
                {
                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SearchCommand.ExecuteAsync(null);
                    });
                }
                finally
                {
                    currentDispatcher.Hooks.OperationPosted -= onPosted;
                }

                // Assert
                Assert.True(cancelPosted, "The second search never queued its apply callback.");

                // The superseded search did not replace the grid or dispose the rows it holds
                Assert.Same(oldRow, vm.ServicesView.Cast<ServiceRowViewModel>().Single());
                Assert.False(TestReflection.GetField<bool>(oldRow, "_disposed"));

                // And it did not swap the refresh token source, so no refresh was started
                Assert.Same(ctsBefore, TestReflection.GetField<CancellationTokenSource>(vm, "_cts"));

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_NullDispatcher_ExitsWithoutSearching()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vm = CreateViewModel();
                TestReflection.SetField(vm, "_dispatcher", null);

                // Act
                await vm.SearchCommand.ExecuteAsync(null);

                // Assert
                _serviceCommandsMock.Verify(c => c.SearchServicesAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_ServiceCommandsThrows_ShowsTheUnexpectedErrorWarning()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                _serviceCommandsMock.Setup(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new InvalidOperationException("SCM unavailable"));
                _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>()))
                    .Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SearchCommand.ExecuteAsync(null);
                });

                // Assert
                _messageBoxServiceMock.Verify(
                    m => m.ShowWarningAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption),
                    Times.Once);
                Assert.False(vm.IsBusy);

                await Task.CompletedTask;
            }, createApp: true);
        }

        #endregion

        #region Background Refresh, Ghost PIDs & Data Drift

        [Fact]
        public void TimerLifecycle_CreateStartStop_ManagesResourcesCorrectly()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                // Ctor already created and started the timer.
                var timer = TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer");
                Assert.NotNull(timer);
                Assert.True(timer.IsEnabled);

                // Ctor also installed the refresh session.
                var sessionCts = TestReflection.GetField<CancellationTokenSource?>(vm, "_cts");
                Assert.NotNull(sessionCts);
                var sessionToken = sessionCts.Token;
                Assert.False(sessionToken.IsCancellationRequested);

                // Act & Assert - each step below acts on the timer, then asserts the field it leaves behind
                // Stop -> field nulled
                vm.StopRefreshTimer();
                Assert.Null(TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));

                // The dropped timer was stopped, not merely forgotten
                Assert.False(timer.IsEnabled);

                // OnTick was detached from it
                var tickDelegate = TestReflection.GetField<Delegate?>(timer, "Tick");
                Assert.True(tickDelegate is null || tickDelegate.GetInvocationList().All(d => d.Method.Name != "OnTick"));

                // The refresh session was cancelled and released
                Assert.True(sessionToken.IsCancellationRequested);
                Assert.Null(TestReflection.GetField<CancellationTokenSource?>(vm, "_cts"));

                // Re-create branch (_refreshTimer == null)
                vm.CreateAndStartTimer();
                var recreated = TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer");
                Assert.NotNull(recreated);
                Assert.True(recreated.IsEnabled);

                // Restart branch (exists but disabled)
                recreated.Stop();
                vm.CreateAndStartTimer();
                Assert.True(recreated.IsEnabled);
                Assert.Same(recreated, TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));
            }, createApp: true);
        }

        [Fact]
        public void CreateAndStartTimer_AfterDispose_CreatesNoTimerAndNoSession()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - Dispose runs StopRefreshTimer, which nulls both fields
                var vm = CreateViewModel();
                vm.Dispose();
                Assert.Null(TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));
                Assert.Null(TestReflection.GetField<CancellationTokenSource?>(vm, "_cts"));

                // Act
                vm.CreateAndStartTimer();

                // Assert - the disposed guard returned before either was rebuilt
                Assert.Null(TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));
                Assert.Null(TestReflection.GetField<CancellationTokenSource?>(vm, "_cts"));
            }, createApp: true);
        }

        [Fact]
        public void CreateTimer_ConfiguredRefreshInterval_IsTheTimerIntervalInSeconds()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange - 7 is neither the suite default (5) nor AppConfig.DefaultRefreshIntervalInSeconds (4)
                _appConfigMock.Setup(c => c.RefreshIntervalInSeconds).Returns(7);

                // Act - the constructor creates and starts the refresh timer
                var vm = CreateViewModel();

                // Assert
                var timer = TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer");
                Assert.NotNull(timer);
                Assert.Equal(TimeSpan.FromSeconds(7), timer.Interval);

                // Act - a timer re-created after a stop reads the setting again
                vm.StopRefreshTimer();
                _appConfigMock.Setup(c => c.RefreshIntervalInSeconds).Returns(9);
                vm.CreateAndStartTimer();

                // Assert
                var recreated = TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer");
                Assert.NotNull(recreated);
                Assert.Equal(TimeSpan.FromSeconds(9), recreated.Interval);
            }, createApp: true);
        }

        [Fact]
        public async Task OnTick_OverlappingTicks_PreventedByInterlocked()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vm = CreateViewModel();

                // Setup a TaskCompletionSource to pause the first invocation inside GetAllServices
                // to GUARANTEE that tick 1 remains inside its execution block when tick 2 fires.
                var getAllServicesCalledTcs = new TaskCompletionSource<bool>();
                var unblockGetAllServicesTcs = new TaskCompletionSource<bool>();

                _serviceManagerMock
                    .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                    .Callback(() =>
                    {
                        getAllServicesCalledTcs.TrySetResult(true);
                    })
                    .Returns(() =>
                    {
                        // Bounded: a missing release must fail the test, not park a pool thread forever.
                        Assert.True(unblockGetAllServicesTcs.Task.Wait(TestTimeouts.CiGenerous),
                            "Test never released the first tick.");
                        return new List<ServiceInfo>();
                    });

                // Ensure snapshot has an item so RefreshAllServicesAsync doesn't exit early
                var service = new Service { Name = "TestService" };
                var serviceRowVm = new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object);

                lock (TestReflection.GetField<object>(vm, "_servicesLock")!)
                {
                    var servicesCollection = (BulkObservableCollection<ServiceRowViewModel>)
                        TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    servicesCollection.Add(serviceRowVm);
                }

                // Act
                // 1. Fire first tick
                TestReflection.InvokeNonPublic(vm, "OnTick", null!, EventArgs.Empty);

                // Wait until the first tick has actually entered GetAllServices
                var completedTask = await Task.WhenAny(getAllServicesCalledTcs.Task, Task.Delay(TestTimeouts.CiGenerous));
                Assert.Same(getAllServicesCalledTcs.Task, completedTask); // Ensure tick 1 entered GetAllServices before proceeding

                try
                {
                    // 2. Fire second tick while the first tick is guaranteed to be in-flight (_isRefreshingFlag == 1)
                    TestReflection.InvokeNonPublic(vm, "OnTick", null!, EventArgs.Empty);
                }
                finally
                {
                    // Unblock the first tick on all execution paths so threads are not leaked
                    unblockGetAllServicesTcs.TrySetResult(true);
                }

                // Allow the dispatcher to flush remaining continuations
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);

                // Assert
                // Verify that GetAllServices was invoked EXACTLY once
                _serviceManagerMock.Verify(m => m.GetAllServices(It.IsAny<CancellationToken>()), Times.Once);
            }, createApp: true);
        }

        [Fact]
        public async Task OnTick_ExceptionThrown_SwallowsExceptionAndResetsRefreshingFlag()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    // Seed one row: with an empty snapshot RefreshAllServicesAsync returns before
                    // GetAllServices is ever called (#6492), so the arranged failure would never fire.
                    TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!
                        .Add(new ServiceRowViewModel(new Service { Name = "TestService" }, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    // Setup the service manager to throw a generic exception during status refresh
                    _serviceManagerMock
                        .Setup(r => r.GetAllServices(It.IsAny<CancellationToken>()))
                        .Throws(new InvalidOperationException("Simulated background refresh failure"));

                    // Act
                    // Invoke OnTick (async void) and await its completion deterministically via Helper.WaitUntilAsync
                    TestReflection.InvokeNonPublic(vm, "OnTick", null, null);

                    await Helper.WaitUntilAsync(() =>
                    {
                        int flag = TestReflection.GetField<int>(vm, "_isRefreshingFlag");
                        return flag == 0;
                    }, TestTimeouts.CiGenerous, cancellationToken: TestContext.Current.CancellationToken);

                    // Assert - the arranged failure really fired, and the flag was released after it
                    _serviceManagerMock.Verify(m => m.GetAllServices(It.IsAny<CancellationToken>()), Times.Once);

                    int isRefreshingFlag = TestReflection.GetField<int>(vm, "_isRefreshingFlag");
                    Assert.Equal(0, isRefreshingFlag);
                }
            });
        }

        [Fact]
        public void GetServiceUpdateInfo_OsAndDbDrift_ResolvesGhostPidsAndUpdatesDto()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var vm = CreateViewModel();
                var targetService = new Service
                {
                    Name = "DriftService",
                    Pid = 9999,
                    Description = "Old UI Desc",
                    StartupType = ServiceStartType.Manual
                };

                var osMockPayload = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                {
                    {
                        "DriftService",
                        new ServiceInfo
                        {
                            Name = "DriftService",
                            Status = ServiceStatus.Stopped,
                            Description = "New OS Desc",
                            StartupType = ServiceStartType.Automatic,
                            LogOnAs = "CustomUser"
                        }
                    }
                };

                var databaseDto = new ServiceDto
                {
                    Name = "DriftService",
                    Pid = 9999,
                    Description = "Old DB Desc",
                    StartupType = (int)ServiceStartType.Manual
                };

                // Act
                var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", targetService, osMockPayload, databaseDto, TestContext.Current.CancellationToken);

                var resultType = result!.GetType();
                var uiUpdateInfo = resultType.GetField("Item1")!.GetValue(result);
                var updatedDatabaseDto = (ServiceDto)resultType.GetField("Item2")!.GetValue(result)!;

                // Assert
                Assert.NotNull(updatedDatabaseDto);
                Assert.Equal("DriftService", updatedDatabaseDto.Name);
                Assert.Equal("New OS Desc", updatedDatabaseDto.Description);
                Assert.Equal((int)ServiceStartType.Automatic, updatedDatabaseDto.StartupType);

                Assert.NotNull(uiUpdateInfo);
                var uiUpdateType = uiUpdateInfo.GetType();

                bool requiresPidUpdate = (bool)uiUpdateType.GetProperty("RequiresPidUpdate")!.GetValue(uiUpdateInfo)!;
                int? newPid = (int?)uiUpdateType.GetProperty("NewPid")!.GetValue(uiUpdateInfo);
                var status = uiUpdateType.GetProperty("Status")!.GetValue(uiUpdateInfo);
                var startupType = uiUpdateType.GetProperty("StartupType")!.GetValue(uiUpdateInfo);
                var description = uiUpdateType.GetProperty("Description")!.GetValue(uiUpdateInfo);
                var logOnAs = uiUpdateType.GetProperty("LogOnAs")!.GetValue(uiUpdateInfo);

                Assert.True(requiresPidUpdate);
                Assert.Null(newPid);
                Assert.Equal(ServiceStatus.Stopped, status);
                Assert.Equal(ServiceStartType.Automatic, startupType);
                Assert.Equal("New OS Desc", description);
                Assert.Equal("CustomUser", logOnAs);
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_MissingDependencyThrowsNre_IsSwallowedByCatchAll()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vm = CreateViewModel();

                // Seed one row for BOTH acts: with an empty snapshot RefreshAllServicesAsync returns
                // before it dereferences either dependency (#6492), so no act would reach the catch-all.
                TestReflection.SetField(vm, "_services",
                    new BulkObservableCollection<ServiceRowViewModel>()
                    {
                        new ServiceRowViewModel(new Service { Name = "TestService" }, _serviceCommandsMock.Object, _cursorServiceMock.Object)
                    });

                // Act 1: Force a NullReferenceException inside Task.Run by nulling the _serviceManager dependency field
                TestReflection.SetField(vm, "_serviceManager", null);
                var log1 = await LogCapture.RunAsync(async () =>
                {
                    var task1 = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task1;
                });

                // Assert 1: The NullReferenceException is caught by the generic exception handler and logged with its cause.
                // Downstream repository calls are never reached.
                Assert.Contains("Failed to refresh all services.", log1);
                Assert.Contains(nameof(NullReferenceException), log1);
                _serviceRepositoryMock.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                _serviceManagerMock.Verify(m => m.GetAllServices(It.IsAny<CancellationToken>()), Times.Never);

                // Clear mock tracking data state before beginning Act 2
                _serviceManagerMock.Invocations.Clear();
                _serviceRepositoryMock.Invocations.Clear();

                // Act 2: Restore the manager but corrupt the _serviceRepository dependency field slot instead
                TestReflection.SetField(vm, "_serviceManager", _serviceManagerMock.Object);
                TestReflection.SetField(vm, "_serviceRepository", null);

                var log2 = await LogCapture.RunAsync(async () =>
                {
                    var task2 = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task2;
                });

                // Assert 2: The manager is queried for OS info, but the resulting NullReferenceException on the repository call
                // is caught by the generic exception handler (and logged with its cause), preventing DTO snapshot loading.
                Assert.Contains("Failed to refresh all services.", log2);
                Assert.Contains(nameof(NullReferenceException), log2);
                _serviceManagerMock.Verify(m => m.GetAllServices(It.IsAny<CancellationToken>()), Times.Once);
                _serviceRepositoryMock.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_ServiceUpdatesPresent_AppliesUpdatesAndUpdatesSelectAllState()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var rowVm = new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object)
                    {
                        IsChecked = true
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(rowVm);

                    var osServiceInfo = new ServiceInfo
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Running
                    };

                    var serviceDto = new ServiceDto
                    {
                        Name = "TestService",
                        Pid = 4321
                    };

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo> { osServiceInfo });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto> { serviceDto });

                    _processHelperMock
                        .Setup(p => p.GetProcessTreeMetrics(4321))
                        .Returns(new ProcessMetrics(10.0, 1024));

                    // Act - Invoke RefreshAllServicesAsync to process service updates
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task;

                    // Assert 1: Verify ApplyServiceUpdate updated the target service's UI state
                    Assert.Equal(ServiceStatus.Running, service.Status);
                    Assert.Equal(4321, service.Pid);

                    // Assert 2: Verify UpdateSelectAllState ran and stabilized selection state
                    Assert.True(vm.SelectAll);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_RunningRowWhosePidIsUnchanged_KeepsThePid()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row already shows the PID the database holds, so the tick has no PID update to apply
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service { Name = "TestService", Status = ServiceStatus.Running, Pid = 4321 };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo> { new ServiceInfo { Name = "TestService", Status = ServiceStatus.Running } });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto> { new ServiceDto { Name = "TestService", Pid = 4321 } });

                    _processHelperMock
                        .Setup(p => p.GetProcessTreeMetrics(4321))
                        .Returns(new ProcessMetrics(10.0, 1024));

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task;

                    // Assert: the tick ran (the metrics arrived) and left the PID alone
                    Assert.Equal(10.0, service.CpuUsage);
                    Assert.Equal(4321, service.Pid);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_ScmDisplayNameDiffersFromRow_UpdatesTheRowDisplayName()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        DisplayName = "Old display name",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                DisplayName = "New display name",
                                Status = ServiceStatus.Stopped
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto> { new ServiceDto { Name = "TestService" } });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task;

                    // Assert
                    Assert.Equal("New display name", service.DisplayName);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_MetadataDrift_WritesOnlyTheTwoColumnsAndReadsWithoutDecrypting()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the stored description has drifted from the one the SCM reports, which is what the
                // tick syncs. The DTO also carries the stored ciphertext of two sensitive fields, so a write
                // back of the whole row would be visible (#7328).
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                Description = "from the SCM",
                                StartupType = ServiceStartType.Manual,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                Description = "stale",
                                StartupType = (int)ServiceStartType.Automatic,
                                Parameters = "SERVY_ENC:v2:stored-parameters",
                                EnvironmentVariables = "SERVY_ENC:v2:stored-environment",
                            }
                        });

                    // Act
                    var token = TestContext.Current.CancellationToken;
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", token)!;
                    await task;

                    // Assert: the tick's token reaches the SCM read, the DB read and the write-back
                    _serviceManagerMock.Verify(m => m.GetAllServices(token), Times.Once);

                    // the read does not decrypt, the drift is written through the two-column update, and
                    // the whole-row upsert that re-encrypted and nulled the sensitive columns is never reached
                    _serviceRepositoryMock.Verify(r => r.GetAllAsync(false, token), Times.Once);
                    _serviceRepositoryMock.Verify(r => r.GetAllAsync(true, It.IsAny<CancellationToken>()), Times.Never);
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        "TestService", "from the SCM", (int)ServiceStartType.Manual, token), Times.Once);
                    _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                }
            }, createApp: true);
        }

        /// <summary>
        /// The refresh tick syncs a drifted startup type from the SCM into Servy.db only for a service whose
        /// PreserveServiceState is off. With the option on, Servy.db keeps the configured automatic variant while the SCM
        /// holds the live Manual type, so nothing is written back (#8384).
        /// </summary>
        /// <param name="preserveServiceState">The stored PreserveServiceState of the service.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefreshAllServicesAsync_StartupTypeDrift_WrittenBackOnlyWhenPreserveServiceStateIsOff(bool preserveServiceState)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the description matches, only the startup type differs (SCM Manual, Servy.db Automatic)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "PreservedService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "PreservedService",
                                Status = ServiceStatus.Stopped,
                                Description = "same",
                                StartupType = ServiceStartType.Manual,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "PreservedService",
                                Description = "same",
                                StartupType = (int)ServiceStartType.Automatic,
                                PreserveServiceState = preserveServiceState,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        "PreservedService", "same", (int)ServiceStartType.Manual, It.IsAny<CancellationToken>()),
                        preserveServiceState ? Times.Never() : Times.Once());
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()),
                        preserveServiceState ? Times.Never() : Times.Once());
                }
            }, createApp: true);
        }

        /// <summary>
        /// When the description of a service with PreserveServiceState on drifts, the refresh tick writes the new
        /// description back with the stored automatic startup type, never the live Manual type the SCM reports (#8384).
        /// </summary>
        [Fact]
        public async Task RefreshAllServicesAsync_PreserveServiceStateOnAndDescriptionDrift_KeepsStoredStartupType()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: both the description and the startup type differ (SCM Manual, Servy.db AutomaticDelayedStart)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "PreservedService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "PreservedService",
                                Status = ServiceStatus.Stopped,
                                Description = "from the SCM",
                                StartupType = ServiceStartType.Manual,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "PreservedService",
                                Description = "stale",
                                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                                PreserveServiceState = true,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        "PreservedService", "from the SCM", (int)ServiceStartType.AutomaticDelayedStart, It.IsAny<CancellationToken>()), Times.Once);
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), (int)ServiceStartType.Manual, It.IsAny<CancellationToken>()), Times.Never);
                }
            }, createApp: true);
        }

        /// <summary>
        /// When the startup type of a service could not be read, the refresh tick shows
        /// <see cref="ServiceStartType.Unknown"/> on the row and leaves the stored startup type alone (#8820).
        /// </summary>
        [Fact]
        public async Task RefreshAllServicesAsync_StartupTypeUnread_ShowsUnknownAndStoresNothing()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the description matches, only the startup type differs (SCM read failed, Servy.db Automatic)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "UnreadStartupService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "UnreadStartupService",
                                Status = ServiceStatus.Stopped,
                                Description = "same",
                                StartupType = ServiceStartType.Unknown,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "UnreadStartupService",
                                Description = "same",
                                StartupType = (int)ServiceStartType.Automatic,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
                    Assert.Equal(ServiceStartType.Unknown, service.StartupType);
                }
            }, createApp: true);
        }

        /// <summary>
        /// When the description drifts while the startup type could not be read, the refresh tick writes the new
        /// description back with the stored startup type, never <see cref="ServiceStartType.Unknown"/> (#8820).
        /// </summary>
        [Fact]
        public async Task RefreshAllServicesAsync_StartupTypeUnreadAndDescriptionDrift_KeepsStoredStartupType()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: both the description and the startup type differ (SCM read failed, Servy.db Automatic)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "UnreadStartupService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "UnreadStartupService",
                                Status = ServiceStatus.Stopped,
                                Description = "from the SCM",
                                StartupType = ServiceStartType.Unknown,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "UnreadStartupService",
                                Description = "stale",
                                StartupType = (int)ServiceStartType.Automatic,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        "UnreadStartupService", "from the SCM", (int)ServiceStartType.Automatic, It.IsAny<CancellationToken>()), Times.Once);
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), (int)ServiceStartType.Unknown, It.IsAny<CancellationToken>()), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_StoredDescriptionCarriesDecryptionFailureMarker_WritesNothing()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the stored description is a persisted marker (#5186) in front of the original
                // description, so both columns drift from what the SCM reports. The marker is read from the
                // stored text before GetServiceUpdateInfo overwrites it, so the row stays out of the
                // write-back instead of having its stored description replaced (#7377)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                Description = "from the SCM",
                                StartupType = ServiceStartType.Manual,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                Description = DecryptionFailureMarker.LegacyBlocked
                                    + DecryptionFailureMarker.OriginalDescriptionSeparator
                                    + "the original description",
                                StartupType = (int)ServiceStartType.Automatic,
                            }
                        });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task;

                    // Assert: nothing is written for the marked row, although the stored description and the
                    // stored startup type both differ from what the SCM reports
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
                    _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_NoMetadataDrift_WritesNothing()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the stored description and startup type already match what the SCM reports
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                Description = "in sync",
                                StartupType = ServiceStartType.Manual,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                Description = "in sync",
                                StartupType = (int)ServiceStartType.Manual,
                            }
                        });

                    // Act
                    var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                    await task;

                    // Assert
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData("B", "B")]
        [InlineData(null, "")]
        public async Task RefreshAllServicesAsync_NotInstalledRowWithNewerStoredDescription_KeepsTheStoredDescription(string? storedDescription, string expectedRowDescription)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row was loaded with "A"; the database now holds a different value (a null one included); the SCM does not know the service (#8042)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Description = "A"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>());

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                Description = storedDescription,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the stored description is not overwritten, and the row follows it (a null one shows as empty)
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
                    Assert.Equal(expectedRowDescription, service.Description);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_NotInstalledRowWithNewerStoredDisplayName_ShowsTheStoredDisplayName()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row was loaded with "Old Name"; the database now holds "New Name"; the SCM does not know the service (#8046)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        DisplayName = "Old Name"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>());

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                DisplayName = "New Name",
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the row follows the stored display name
                    Assert.Equal("New Name", service.DisplayName);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_NotInstalledRowWithNewerStoredUserAccount_ShowsTheStoredLogOnAs()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row was loaded with one custom account; the database now holds another; the SCM does not know the service (#8046)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        LogOnAs = "OldUser"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>());

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                RunAsLocalSystem = false,
                                UserAccount = "NewUser",
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the row shows the stored account the way the load maps it
                    Assert.Equal("NewUser", service.LogOnAs);
                }
            }, createApp: true);
        }

        /// <summary>
        /// Maps a built-in account key to the localized label the Manager grid shows for it.
        /// </summary>
        /// <param name="key">One of <c>LocalSystem</c>, <c>LocalService</c> or <c>NetworkService</c>.</param>
        /// <returns>The matching <see cref="Strings"/> resource value.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is not one of the three keys.</exception>
        private static string GetBuiltInAccountLabel(string key)
        {
            switch (key)
            {
                case "LocalSystem":
                    return Strings.Account_LocalSystem;
                case "LocalService":
                    return Strings.Account_LocalService;
                case "NetworkService":
                    return Strings.Account_NetworkService;
                default:
                    throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown built-in account key.");
            }
        }

        [Theory]
        [InlineData(Core.Config.ServiceAccounts.LocalSystem, "LocalSystem")]
        [InlineData(Core.Config.ServiceAccounts.LocalService, "LocalService")]
        [InlineData(Core.Config.ServiceAccounts.NetworkService, "NetworkService")]
        public async Task RefreshAllServicesAsync_ScmReportsABuiltInAccount_ShowsItsDisplayLabel(string scmAccount, string expectedLabelKey)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row shows a custom account; the SCM now reports a built-in one by its raw name (#8253)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        LogOnAs = "OldUser"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Stopped,
                                LogOnAs = scmAccount,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto { Name = "TestService" }
                        });

                    var expected = GetBuiltInAccountLabel(expectedLabelKey);

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the localized label, not the raw SCM name
                    Assert.NotEqual(scmAccount, expected);
                    Assert.Equal(expected, service.LogOnAs);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(true, "SomeUser", "LocalSystem")]
        [InlineData(null, "SomeUser", "LocalSystem")]
        [InlineData(false, @"NT AUTHORITY\NetworkService", "NetworkService")]
        public async Task RefreshAllServicesAsync_NotInstalledRowWithStoredBuiltInAccount_ShowsItsDisplayLabel(bool? runAsLocalSystem, string storedAccount, string expectedLabelKey)
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row shows a custom account; the SCM does not know the service; the database holds a built-in one (#8253)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        LogOnAs = "OldUser"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>());

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                RunAsLocalSystem = runAsLocalSystem,
                                UserAccount = storedAccount,
                            }
                        });

                    var expected = GetBuiltInAccountLabel(expectedLabelKey);

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the localized label, not the stored account or the raw alias
                    Assert.Equal(expected, service.LogOnAs);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_ScmDetailsUnavailable_ShowsThePlaceholderAndStoresNothing()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the SCM lists the service, but its native details could not be read (#8044)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Description = "Real description"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                StartupType = ServiceStartType.Automatic,
                                Description = Servy.Core.Resources.Strings.Msg_DetailsUnavailableTimedOut,
                                DetailsUnavailable = true,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                Description = "Real description",
                                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the row shows the placeholder, and neither it nor the unrefined start type is stored
                    _serviceRepositoryMock.Verify(r => r.UpdateDescriptionAndStartupTypeAsync(
                        It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
                    Assert.Equal(Servy.Core.Resources.Strings.Msg_DetailsUnavailableTimedOut, service.Description);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_ScmDetailsUnavailableAndAccountUnread_KeepsTheRowLogOnAs()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the row was loaded with a custom account; the SCM lists the service but returned no account (#8051)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        LogOnAs = @".\svc-account"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                StartupType = ServiceStartType.Automatic,
                                Description = Servy.Core.Resources.Strings.Msg_DetailsUnavailableTimedOut,
                                DetailsUnavailable = true,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                RunAsLocalSystem = false,
                                UserAccount = @".\svc-account",
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: an unread account is not shown as Local System; the row keeps the account it had
                    Assert.Equal(@".\svc-account", service.LogOnAs);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_ScmDetailsUnavailableButAccountRead_ShowsTheReadAccount()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: the SCM read the account, then a later detail query failed (#8051)
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        LogOnAs = "OldUser"
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo
                            {
                                Name = "TestService",
                                Status = ServiceStatus.Running,
                                StartupType = ServiceStartType.Automatic,
                                LogOnAs = @".\svc-account",
                                Description = Servy.Core.Resources.Strings.Msg_DetailsUnavailableTimedOut,
                                DetailsUnavailable = true,
                            }
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto
                            {
                                Name = "TestService",
                                RunAsLocalSystem = false,
                                UserAccount = "OldUser",
                            }
                        });

                    // Act
                    var task = TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", CancellationToken.None) as Task;
                    Assert.NotNull(task);
                    await task;

                    // Assert: the account the SCM did return is shown
                    Assert.Equal(@".\svc-account", service.LogOnAs);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task RefreshAllServicesAsync_BlankAndDuplicateNamedOsServices_SkipsThemAndKeepsFirstOccurrence()
        {
            // Arrange, Act & Assert
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_processKillerMock.Object)))
                using (var vm = CreateViewModel())
                {
                    var service = new Service
                    {
                        Name = "TestService",
                        Status = ServiceStatus.Stopped,
                        Pid = null
                    };

                    var rowVm = new ServiceRowViewModel(service, _serviceCommandsMock.Object, _cursorServiceMock.Object)
                    {
                        IsChecked = true
                    };

                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                    collection.Add(rowVm);

                    // The OS enumeration carries a null name and a blank name, which must be skipped,
                    // then the tracked service followed by a case-insensitive duplicate of it that
                    // must be ignored rather than overwrite the first occurrence.
                    _serviceManagerMock
                        .Setup(m => m.GetAllServices(It.IsAny<CancellationToken>()))
                        .Returns(new List<ServiceInfo>
                        {
                            new ServiceInfo { Name = null, Status = ServiceStatus.Running },
                            new ServiceInfo { Name = "   ", Status = ServiceStatus.Running },
                            new ServiceInfo { Name = "TestService", Status = ServiceStatus.Running },
                            new ServiceInfo { Name = "TESTSERVICE", Status = ServiceStatus.Stopped },
                        });

                    _serviceRepositoryMock
                        .Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<ServiceDto>
                        {
                            new ServiceDto { Name = "TestService", Pid = 4321 },
                        });

                    _processHelperMock
                        .Setup(p => p.GetProcessTreeMetrics(4321))
                        .Returns(new ProcessMetrics(10.0, 1024));

                    // Act
                    var log = await LogCapture.RunAsync(async () =>
                    {
                        var task = (Task)TestReflection.InvokeNonPublic(vm, "RefreshAllServicesAsync", TestContext.Current.CancellationToken)!;
                        await task;
                    });

                    // Assert: the blank name and the case-insensitive duplicate are each logged
                    Assert.Contains("Service with no name ignored during refresh.", log);
                    Assert.Contains("Duplicate service name under OrdinalIgnoreCase ignored during refresh: 'TESTSERVICE'.", log);

                    // Assert: the refresh completed - the unnamed entries were skipped instead of
                    // being used as dictionary keys - and the first "TestService" occurrence won,
                    // so the later "TESTSERVICE" duplicate did not push the status back to Stopped.
                    Assert.Equal(ServiceStatus.Running, service.Status);
                    Assert.Equal(4321, service.Pid);
                }
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_ExceptionBranch_ReturnsNullsSafely()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    var vm = CreateViewModel();
                    var service = new Service { Name = "CrashService", Pid = 1234, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "CrashService", new ServiceInfo { Name = "CrashService", Status = ServiceStatus.Running } }
                    };
                    var serviceDto = new ServiceDto { Name = "CrashService", Pid = 1234 };

                    _processHelperMock.Setup(p => p.GetProcessTreeMetrics(1234)).Throws(new Exception("Process performance counter corrupt"));

                    // Act
                    var (result, log) = LogCapture.Run(() =>
                        TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken));

                    // Assert
                    Assert.NotNull(result);

                    var type = result.GetType();
                    var updateInfo = type.GetField("Item1")!.GetValue(result);
                    var updatedDto = type.GetField("Item2")!.GetValue(result);

                    Assert.Null(updateInfo);
                    Assert.Null(updatedDto);

                    // The swallowed failure is logged with its cause
                    Assert.Contains("Failed to prepare refresh for CrashService.", log);
                    Assert.Contains("Process performance counter corrupt", log);
                }
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_TokenAlreadyCancelled_RethrowsInsteadOfReturningNulls()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange
                    var vm = CreateViewModel();
                    var service = new Service { Name = "CancelledService", Pid = 1234, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "CancelledService", new ServiceInfo { Name = "CancelledService", Status = ServiceStatus.Running } }
                    };
                    var serviceDto = new ServiceDto { Name = "CancelledService", Pid = 1234 };
                    var cancelled = new CancellationToken(canceled: true);

                    // Act & Assert
                    Assert.Throws<OperationCanceledException>(() =>
                        TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, cancelled));

                    // Assert - the method stopped at the entry check, before any metric collection
                    _processHelperMock.Verify(p => p.MaintainCache(), Times.Never);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                }
            }, createApp: true);
        }

        #endregion

        #region Bulk Operations (ExecuteBulkOperationAsync)

        private async Task<Exception?> SetupAndRunBulkOperation(Action<MainViewModel> configureTest, Func<MainViewModel, Task> commandAction)
        {
            // 1. Enforce thread-local dispatcher alignment
            var threadDispatcher = Dispatcher.CurrentDispatcher;
            var vm = CreateViewModel(threadDispatcher);

            var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");

            var svc1 = new Service { Name = "S1", IsInstalled = true };
            var svc2 = new Service { Name = "S2", IsInstalled = true };

            var row1 = new ServiceRowViewModel(svc1, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true };
            var row2 = new ServiceRowViewModel(svc2, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true };

            collection.Add(row1);
            collection.Add(row2);

            configureTest(vm);

            Exception? capturedException = null;

            // 2. Wrap via the unified message pump helper and track internal exception bubbles
            RunOnPump(threadDispatcher, async () =>
            {
                try
                {
                    await commandAction(vm);
                }
                catch (Exception ex)
                {
                    capturedException = ex;
                }
            });

            return capturedException;
        }

        [Fact]
        public async Task BulkOperations_NoServicesSelected_ShowsInfoMessage()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                // Explicitly mock the early-exit message dialog to return instantly!
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()))
                                      .Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.StartSelectedCommand.ExecuteAsync(null);
                });

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.Msg_NoServicesSelected, UiAppConfig.Caption), Times.Once);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_MixedRows_StartsOnlyCheckedAndInstalledServices()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act - the helper adds S1 and S2 (installed and checked); two more rows each fail one term of the filter
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(new Service { Name = "Unchecked", IsInstalled = true }, _serviceCommandsMock.Object, _cursorServiceMock.Object));
                    collection.Add(new ServiceRowViewModel(new Service { Name = "NotInstalled", IsInstalled = false }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });

                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm => await vm.StartSelectedCommand.ExecuteAsync(null));

                // Assert - only the two checked and installed rows were started
                Assert.Null(exception);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.Is<Service>(s => s.Name == "S1"), false, It.IsAny<CancellationToken>()), Times.Once);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.Is<Service>(s => s.Name == "S2"), false, It.IsAny<CancellationToken>()), Times.Once);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()), Times.Exactly(2));
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_RowsPresentButNoneEligible_ShowsInfoMessageAndAsksNothing()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange - one installed row that is not checked, one checked row that is not installed
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                collection.Add(new ServiceRowViewModel(new Service { Name = "Unchecked", IsInstalled = true }, _serviceCommandsMock.Object, _cursorServiceMock.Object));
                collection.Add(new ServiceRowViewModel(new Service { Name = "NotInstalled", IsInstalled = false }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });

                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.StopSelectedCommand.ExecuteAsync(null);
                });

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.Msg_NoServicesSelected, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                _serviceCommandsMock.Verify(c => c.StopServiceAsync(It.IsAny<Service>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_NullMessageBoxService_ExitsEarly()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange & Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    TestReflection.SetField(vm, "_messageBoxService", null);
                }, async vm => await vm.StartSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_UserCancelsConfirmation_AbortsOperation()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange & Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
                }, async vm => await vm.StartSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_Success_ShowsSuccessInfo()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm => await vm.StartSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.Msg_OperationCompletedSuccessfully, UiAppConfig.Caption), Times.Once);

                // The Start command asks the Start question, not the Stop or Restart one
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(Strings.Confirm_StartSelectedServices, UiAppConfig.Caption), Times.Once);
            }, createApp: true);
        }

        [Theory]
        [InlineData("Start")]
        [InlineData("Stop")]
        [InlineData("Restart")]
        public async Task BulkOperations_EachVerb_HandsTheSessionTokenToTheServiceCommand(string verb)
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);
                CancellationToken sessionToken = default;

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_cts").Token;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.RestartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm =>
                {
                    if (verb == "Start") await vm.StartSelectedCommand.ExecuteAsync(null);
                    else if (verb == "Stop") await vm.StopSelectedCommand.ExecuteAsync(null);
                    else await vm.RestartSelectedCommand.ExecuteAsync(null);
                });

                // Assert - the live session token, not CancellationToken.None, reaches every row's command
                Assert.Null(exception);
                Assert.True(sessionToken.CanBeCanceled);
                if (verb == "Start")
                    _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), false, sessionToken), Times.Exactly(2));
                else if (verb == "Stop")
                    _serviceCommandsMock.Verify(c => c.StopServiceAsync(It.IsAny<Service>(), false, sessionToken), Times.Exactly(2));
                else
                    _serviceCommandsMock.Verify(c => c.RestartServiceAsync(It.IsAny<Service>(), false, sessionToken), Times.Exactly(2));
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_PartialFailure_ShowsWarningDetails()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

                    _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.Is<Service>(s => s.Name == "S1"), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.Is<Service>(s => s.Name == "S2"), false, It.IsAny<CancellationToken>())).ReturnsAsync(false);
                }, async vm => await vm.StopSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(It.Is<string>(msg => msg.Contains("S2")), UiAppConfig.Caption), Times.Once);

                // The Stop command asks the Stop question, not the Start or Restart one
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(Strings.Confirm_StopSelectedServices, UiAppConfig.Caption), Times.Once);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_TwoOfThreeFail_WarningNamesOnlyTheFailedServicesUnderTheAppCaption()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act - the helper adds S1 and S2; S3 is added here. S1 succeeds, S2 and S3 fail
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                    collection.Add(new ServiceRowViewModel(new Service { Name = "S3", IsInstalled = true }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });

                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.Is<Service>(s => s.Name == "S1"), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm => await vm.StopSelectedCommand.ExecuteAsync(null));

                // Assert - the exact text: the details template, the failed names only, in row order, joined with ", "
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(
                    string.Format(Strings.Msg_OperationCompletedWithErrorsDetails, "S2, S3"), UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            }, createApp: true);
        }

        [Theory]
        [InlineData("ja", "S2\u3001S3")]    // the ideographic comma
        [InlineData("zh-CN", "S2\u3001S3")]
        [InlineData("fr", "S2, S3")]
        public async Task BulkOperations_TwoOfThreeFailUnderTranslatedUi_JoinsTheFailedNamesWithTheListSeparatorOfThatLanguage(string culture, string expectedNames)
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new UiCultureScope(culture))
                {
                    // Arrange
                    _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                    // Act - the helper adds S1 and S2; S3 is added here. S1 succeeds, S2 and S3 fail
                    var exception = await SetupAndRunBulkOperation(vm =>
                    {
                        var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                        collection.Add(new ServiceRowViewModel(new Service { Name = "S3", IsInstalled = true }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });

                        _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                        _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.Is<Service>(s => s.Name == "S1"), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                    }, async vm => await vm.StopSelectedCommand.ExecuteAsync(null));

                    // Assert - the translated details template, with the names joined as that language writes a list
                    Assert.Null(exception);
                    _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(
                        string.Format(Strings.Msg_OperationCompletedWithErrorsDetails, expectedNames), UiAppConfig.Caption), Times.Once);
                    _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
                }
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_InfoDialogsTurnedOff_SucceedsWithoutTheInfoDialog()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    TestReflection.SetField(vm, "_showInfoDialogs", false);
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm => await vm.StartSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()), Times.Exactly(2));
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_InfoDialogsTurnedOffAndAllFail_StillShowsTheWarning()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    TestReflection.SetField(vm, "_showInfoDialogs", false);
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(false);
                }, async vm => await vm.StopSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(Strings.Msg_AllOperationsFailed, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_TotalFailure_ShowsAllFailedWarning()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.RestartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(false);
                }, async vm => await vm.RestartSelectedCommand.ExecuteAsync(null));

                // Assert
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(Strings.Msg_AllOperationsFailed, UiAppConfig.Caption), Times.Once);

                // The Restart command asks the Restart question, not the Start or Stop one
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(Strings.Confirm_RestartSelectedServices, UiAppConfig.Caption), Times.Once);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_RestartSelected_RestartsEachSelectedServiceAndReportsSuccess()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                var exception = await SetupAndRunBulkOperation(vm =>
                {
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                    _serviceCommandsMock.Setup(c => c.RestartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
                }, async vm => await vm.RestartSelectedCommand.ExecuteAsync(null));

                // Assert - success is only reachable through RestartServiceAsync: Start and Stop are not set up and answer false
                Assert.Null(exception);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.Msg_OperationCompletedSuccessfully, UiAppConfig.Caption), Times.Once);
                _serviceCommandsMock.Verify(c => c.RestartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()), Times.Exactly(2));
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                _serviceCommandsMock.Verify(c => c.StopServiceAsync(It.IsAny<Service>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }, createApp: true);
        }

        [Theory]
        [InlineData(false, "Failed to stop selected services.")]
        [InlineData(true, "Failed to restart selected services.")]
        public async Task BulkOperations_StopOrRestartThrows_LogsItsOwnOperationName(bool restart, string expectedLogLine)
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                Exception? exception = null;

                // Act
                var log = await LogCapture.RunAsync(async () =>
                {
                    exception = await SetupAndRunBulkOperation(vm =>
                    {
                        _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                        _serviceCommandsMock.Setup(c => c.StopServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()))
                                            .ThrowsAsync(new InvalidOperationException("stop blew up"));
                        _serviceCommandsMock.Setup(c => c.RestartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()))
                                            .ThrowsAsync(new InvalidOperationException("restart blew up"));
                    }, async vm =>
                    {
                        if (restart) await vm.RestartSelectedCommand.ExecuteAsync(null);
                        else await vm.StopSelectedCommand.ExecuteAsync(null);
                    });
                });

                // Assert
                Assert.Null(exception);
                Assert.Contains(expectedLogLine, log);
                Assert.DoesNotContain("Failed to start selected services", log);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_ExceptionThrown_HandledAndBusyStateReset()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vmRef = (MainViewModel)null!;
                Exception? exception = null;

                // Act
                var log = await LogCapture.RunAsync(async () =>
                {
                    exception = await SetupAndRunBulkOperation(vm =>
                    {
                        vmRef = vm;

                        _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()))
                                              .ReturnsAsync(true);

                        _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()))
                                              .ThrowsAsync(new InvalidOperationException("Fatal Access Violation"));
                    }, async vm =>
                    {
                        await vm.StartSelectedCommand.ExecuteAsync(null);
                    });
                });

                // Assert - the "Handled" half: the catch swallowed it, so nothing escaped the command.
                // Without this the IsBusy and ResetCursor assertions are satisfied by the finally block
                // alone, and deleting ExecuteBulkOperationAsync's catch keeps the test green.
                Assert.Null(exception);
                Assert.False(vmRef.IsBusy);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.AtLeastOnce);

                // Assert - the failure is attributed in the log, with the cause. Also the positive control
                // for the cancellation test: the same capture does see the line.
                Assert.Contains("Failed to start selected services.", log);
                Assert.Contains("Fatal Access Violation", log);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_OperationCanceled_IsSwallowedWithoutErrorLog()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vmRef = (MainViewModel)null!;
                Exception? exception = null;

                // Act
                var log = await LogCapture.RunAsync(async () =>
                {
                    exception = await SetupAndRunBulkOperation(vm =>
                    {
                        vmRef = vm;

                        _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()))
                                              .ReturnsAsync(true);

                        _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()))
                                              .ThrowsAsync(new OperationCanceledException());
                    }, async vm =>
                    {
                        await vm.StartSelectedCommand.ExecuteAsync(null);
                    });
                });

                // Assert - cancellation is the expected shutdown path: nothing escapes, nothing is logged as a
                // failure, no result dialog is shown, and the busy state is released.
                Assert.Null(exception);
                Assert.DoesNotContain("Failed to start selected services", log);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowWarningAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                Assert.False(vmRef.IsBusy);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.AtLeastOnce);
            }, createApp: true);
        }

        [Fact]
        public async Task BulkOperations_Throttling_EnforcesMaxParallelismCap()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);

                _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
                _messageBoxServiceMock.Setup(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;
                collection.Clear();

                // Generate 5 checked service lines to thrash against our MaxBulkOperationParallelism = 2 threshold cap
                for (int i = 1; i <= 5; i++)
                {
                    var svc = new Service { Name = $"S{i}", IsInstalled = true };
                    collection.Add(new ServiceRowViewModel(svc, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });
                }

                var gate = new TaskCompletionSource<bool>();
                var arrived = new SemaphoreSlim(0);
                int currentInFlightCount = 0;
                int maxObservedParallelism = 0;

                // CONCURRENCY TRACKING SEAM: Inject deterministic gating into the asynchronous mock execution path
                _serviceCommandsMock.Setup(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()))
                    .Returns(async (Service s, bool flag, CancellationToken token) =>
                    {
                        var active = Interlocked.Increment(ref currentInFlightCount);
                        int observed;
                        while (active > (observed = Volatile.Read(ref maxObservedParallelism)) &&
                               Interlocked.CompareExchange(ref maxObservedParallelism, active, observed) != observed)
                        {
                        }

                        arrived.Release();
                        await gate.Task;

                        Interlocked.Decrement(ref currentInFlightCount);
                        return true;
                    });

                // Act
                var executeTask = Task.Run(() =>
                {
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.StartSelectedCommand.ExecuteAsync(null);
                    });
                });

                try
                {
                    // Assert: Prove exactly 2 worker slots fill concurrently, while the 3rd slot is held back by the cap
                    Assert.True(await arrived.WaitAsync(TestTimeouts.CiGenerous), "First task failed to reach execution gate.");
                    Assert.True(await arrived.WaitAsync(TestTimeouts.CiGenerous), "Second task failed to reach execution gate.");
                    Assert.False(await arrived.WaitAsync(TimeSpan.FromMilliseconds(200)), "Throttling cap violated! Third task entered execution gate concurrently.");
                }
                finally
                {
                    // Unblock the gate so all 5 tasks complete cleanly
                    gate.SetResult(true);
                    await executeTask;
                }

                // Assert
                // 1. Validate that parallel worker processing never crossed our configured limit of 2
                Assert.True(maxObservedParallelism <= 2, $"Throttling regression detected! Max concurrent tasks reached: {maxObservedParallelism}");

                // 2. Prove all selected worker nodes reached completion bounds
                _serviceCommandsMock.Verify(c => c.StartServiceAsync(It.IsAny<Service>(), false, It.IsAny<CancellationToken>()), Times.Exactly(5));
            }, createApp: true);
        }

        #endregion

        #region Helpers & Standalone Commands

        [Fact]
        public async Task RemoveService_ChecksAccessAndRemovesFromCollection()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");

                collection.Add(new ServiceRowViewModel(new Service { Name = "ToRemove" }, _serviceCommandsMock.Object, _cursorServiceMock.Object));
                collection.Add(new ServiceRowViewModel(new Service { Name = "ToKeep" }, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                // Act & Assert - Branch 1: Current Thread execution path (UI Thread context match)
                vm.RemoveService("ToRemove");
                Assert.Single(collection);

                // Act - Branch 2: Worker Background Thread execution path (InvokeAsync fallback branch)
                RunOnPump(currentDispatcher, async () =>
                {
                    // 1. Kick off the service removal on a background thread pool worker
                    await Task.Run(() => vm.RemoveService("ToKeep"));

                    // 2. Yield and await a lower-priority operation on the local message pump.
                    // This forces the pump to fully process the collection removal InvokeAsync action
                    // queued up by RemoveService before dropping the frame execution loop.
                    await currentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                });

                // Assert
                Assert.Empty(collection);

                await Task.CompletedTask;

            }, createApp: true);
        }

        [Fact]
        public async Task RemoveService_LastCheckedRowRemoved_RaisesHasSelectedServices()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vm = CreateViewModel(Dispatcher.CurrentDispatcher);
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                collection.Add(new ServiceRowViewModel(new Service { Name = "Checked" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true });
                collection.Add(new ServiceRowViewModel(new Service { Name = "Unchecked" }, _serviceCommandsMock.Object, _cursorServiceMock.Object));
                Assert.True(vm.HasSelectedServices);

                var raised = false;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(vm.HasSelectedServices)) raised = true; };

                // Act
                vm.RemoveService("Checked");

                // Assert
                Assert.False(vm.HasSelectedServices);
                Assert.True(raised, "HasSelectedServices was not raised after the last checked row was removed.");

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task RemoveService_NameNotFound_LeavesCollectionUnchanged()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");

                collection.Add(new ServiceRowViewModel(new Service { Name = "Present" }, _serviceCommandsMock.Object, _cursorServiceMock.Object));

                // Act - the locked lookup matches nothing, so the method logs a warning and returns
                // without unsubscribing, removing or disposing anything.
                var log = LogCapture.Run(() => vm.RemoveService("DoesNotExist"));

                // Assert - the collection still holds the one unrelated row, untouched
                Assert.Single(collection);
                Assert.Equal("Present", collection[0].Service?.Name);
                Assert.Contains("RemoveService(DoesNotExist) called, but no matching service found in the collection.", log);

                await Task.CompletedTask;

            }, createApp: true);
        }

        [Fact]
        public async Task SetLanguageCommand_UserConfirmsTheRestart_StoresTheLanguageChecksItsMenuItemAndRestarts()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"Language\": \"en\", \"RefreshIntervalInSeconds\": 7}");
                    Assert.Equal("appsettings.manager.json", Path.GetFileName(vm.LanguageSettingsPath));
                    vm.LanguageSettingsPath = settingsPath;
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(AppLanguage.ChineseSimplified);
                    });

                    // Assert
                    Assert.Equal(AppLanguage.ChineseSimplified, vm.Language);
                    Assert.True(vm.IsChineseSimplifiedSelected);
                    Assert.False(vm.IsEnglishSelected);
                    Assert.False(vm.IsSystemLanguageSelected);
                    Assert.Equal(AppLanguage.ChineseSimplified, StartupCulture.ReadLanguage(settingsPath));
                    Assert.Contains("\"RefreshIntervalInSeconds\": 7", File.ReadAllText(settingsPath));
                    Assert.Contains(nameof(MainViewModel.Language), raised);
                    Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);
                    Assert.Equal(1, restarts);
                    Assert.Equal(AppLanguage.ChineseSimplified, StartupCulture.ReadLanguage(Path.Combine(directory, "appsettings.desktop.json")));
                    _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(
                        string.Format(global::Servy.UI.Resources.Strings.Msg_LanguageRestartConfirmManager, LanguageDisplayNames.For(AppLanguage.ChineseSimplified), UiAppConfig.Caption),
                        UiAppConfig.Caption), Times.Once);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Theory]
        [InlineData(AppLanguage.French)]
        [InlineData(AppLanguage.German)]
        [InlineData(AppLanguage.Spanish)]
        [InlineData(AppLanguage.Japanese)]
        [InlineData(AppLanguage.Italian)]
        [InlineData(AppLanguage.PortuguesePortugal)]
        [InlineData(AppLanguage.PortugueseBrazil)]
        [InlineData(AppLanguage.Korean)]
        [InlineData(AppLanguage.TraditionalChinese)]
        public async Task SetLanguageCommand_UserConfirmsATranslatedLanguage_StoresItAndChecksOnlyItsMenuItem(AppLanguage language)
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"Language\": \"en\"}");
                    vm.LanguageSettingsPath = settingsPath;
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);
                    var expectedItem = "Is" + language + "Selected";

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(language);
                    });

                    // Assert
                    var menu = LanguageMenuState(vm);
                    Assert.Equal(language, vm.Language);
                    Assert.Equal(new[] { expectedItem }, menu.Where(item => item.Value).Select(item => item.Key));
                    Assert.All(menu.Keys, name => Assert.Contains(name, raised));
                    Assert.Equal(language, StartupCulture.ReadLanguage(settingsPath));
                    Assert.Equal(language, StartupCulture.ReadLanguage(Path.Combine(directory, "appsettings.desktop.json")));
                    Assert.Equal(1, restarts);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetLanguageCommand_UserConfirmsEnglishThenSystem_ChecksOnlyThatMenuItem()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"Language\": \"en\"}");
                    vm.LanguageSettingsPath = settingsPath;
                    vm.RestartApplication = () => { };
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    // Leave both items first, so each selection below is a real change whatever language the view model started with
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(AppLanguage.ChineseSimplified);
                    });

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(AppLanguage.English);
                    });
                    var afterEnglish = LanguageMenuState(vm);
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(AppLanguage.System);
                    });
                    var afterSystem = LanguageMenuState(vm);

                    // Assert
                    Assert.Equal(new[] { nameof(MainViewModel.IsEnglishSelected) }, afterEnglish.Where(item => item.Value).Select(item => item.Key));
                    Assert.Equal(new[] { nameof(MainViewModel.IsSystemLanguageSelected) }, afterSystem.Where(item => item.Value).Select(item => item.Key));
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task Constructor_InfoDialogSettingsPath_PointsAtTheManagerSettingsFileAndReadsTheStoredValue()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var vm = CreateViewModel(Dispatcher.CurrentDispatcher);

                // Act
                var path = vm.InfoDialogSettingsPath;
                var expected = InfoDialogSettings.Read(path);

                // Assert
                Assert.Equal("appsettings.manager.json", Path.GetFileName(path));
                Assert.True(Path.IsPathRooted(path));
                Assert.Equal(expected, vm.ShowInfoDialogs);

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_UserConfirmsTheRestart_TurnsThemOffForBothApplicationsAppliesItAndRestarts()
        {
            // Arrange
            await Helper.RunOnSTA(async () =>
            {
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    var desktopPath = Path.Combine(directory, "appsettings.desktop.json");
                    File.WriteAllText(settingsPath, "{\"RefreshIntervalInSeconds\": 7}");
                    File.WriteAllText(desktopPath, "{\"LogLevel\": \"INFO\"}");
                    vm.InfoDialogSettingsPath = settingsPath;
                    TestReflection.SetField(vm, "_showInfoDialogs", true);
                    var applied = new List<bool>();
                    vm.ApplyShowInfoDialogs = value => applied.Add(value);
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    var expectedText = string.Format(global::Servy.UI.Resources.Strings.Msg_ShowInfoDialogsRestartConfirmManager, UiAppConfig.Caption);
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(expectedText, UiAppConfig.Caption)).ReturnsAsync(true);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.ToggleShowInfoDialogsCommand.ExecuteAsync(null);
                    });

                    // Assert
                    Assert.False(vm.ShowInfoDialogs);
                    Assert.Equal(new[] { false }, applied);
                    Assert.Contains(nameof(MainViewModel.ShowInfoDialogs), raised);
                    Assert.False(InfoDialogSettings.Read(settingsPath));
                    Assert.False(InfoDialogSettings.Read(desktopPath));
                    Assert.Contains("\"RefreshIntervalInSeconds\": 7", File.ReadAllText(settingsPath));
                    Assert.Contains("\"LogLevel\": \"INFO\"", File.ReadAllText(desktopPath));
                    Assert.Equal(1, restarts);
                    _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(expectedText, UiAppConfig.Caption), Times.Once);
                    _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_DialogsOffAndUserConfirms_TurnsThemBackOnAndRestarts()
        {
            // Arrange
            await Helper.RunOnSTA(async () =>
            {
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"ShowInfoDialogs\": false}");
                    vm.InfoDialogSettingsPath = settingsPath;
                    TestReflection.SetField(vm, "_showInfoDialogs", false);
                    var applied = new List<bool>();
                    vm.ApplyShowInfoDialogs = value => applied.Add(value);
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.ToggleShowInfoDialogsCommand.ExecuteAsync(null);
                    });

                    // Assert
                    Assert.True(vm.ShowInfoDialogs);
                    Assert.Equal(new[] { true }, applied);
                    Assert.True(InfoDialogSettings.Read(settingsPath));
                    Assert.True(InfoDialogSettings.Read(Path.Combine(directory, "appsettings.desktop.json")));
                    Assert.Equal(1, restarts);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_UserDeclinesTheRestart_KeepsTheStoredValueAndRevertsTheMenuItem()
        {
            // Arrange
            await Helper.RunOnSTA(async () =>
            {
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    const string content = "{\"ShowInfoDialogs\": true, \"RefreshIntervalInSeconds\": 7}";
                    File.WriteAllText(settingsPath, content);
                    vm.InfoDialogSettingsPath = settingsPath;
                    TestReflection.SetField(vm, "_showInfoDialogs", true);
                    var applied = new List<bool>();
                    vm.ApplyShowInfoDialogs = value => applied.Add(value);
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.ToggleShowInfoDialogsCommand.ExecuteAsync(null);
                    });

                    // Assert
                    Assert.True(vm.ShowInfoDialogs);
                    Assert.DoesNotContain(false, applied);
                    Assert.Contains(nameof(MainViewModel.ShowInfoDialogs), raised);
                    Assert.Equal(content, File.ReadAllText(settingsPath));
                    Assert.False(File.Exists(Path.Combine(directory, "appsettings.desktop.json")));
                    Assert.Equal(0, restarts);
                    _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
                    _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ApplyShowInfoDialogs_ProductionSeam_SetsTheProcessWideSetting(bool enabled)
        {
            // Arrange
            await Helper.RunOnSTA(() =>
            {
                var original = InfoDialogSettings.IsEnabled;
                var vm = CreateViewModel(Dispatcher.CurrentDispatcher);

                try
                {
                    InfoDialogSettings.IsEnabled = !enabled;

                    // Act
                    vm.ApplyShowInfoDialogs(enabled);

                    // Assert
                    Assert.Equal(enabled, InfoDialogSettings.IsEnabled);
                }
                finally
                {
                    InfoDialogSettings.IsEnabled = original;
                }

                return Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetThemeCommand_UserConfirmsTheRestart_StoresTheThemeChecksItsMenuItemAndRestarts()
        {
            // Arrange
            await Helper.RunOnSTA(async () =>
            {
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerThemeMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"Theme\": \"light\", \"RefreshIntervalInSeconds\": 7}");
                    Assert.Equal("appsettings.manager.json", Path.GetFileName(vm.ThemeSettingsPath));
                    vm.ThemeSettingsPath = settingsPath;
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetThemeCommand.ExecuteAsync(AppTheme.Dark);
                    });

                    // Assert
                    Assert.Equal(AppTheme.Dark, vm.Theme);
                    Assert.True(vm.IsDarkThemeSelected);
                    Assert.False(vm.IsLightThemeSelected);
                    Assert.False(vm.IsSystemThemeSelected);
                    Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(settingsPath));
                    Assert.Contains("\"RefreshIntervalInSeconds\": 7", File.ReadAllText(settingsPath));
                    Assert.Contains(nameof(MainViewModel.Theme), raised);
                    Assert.Contains(nameof(MainViewModel.IsSystemThemeSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsLightThemeSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsDarkThemeSelected), raised);
                    Assert.Equal(1, restarts);
                    Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(Path.Combine(directory, "appsettings.desktop.json")));
                    _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(
                        string.Format(global::Servy.UI.Resources.Strings.Msg_ThemeRestartConfirmManager, ThemeSwitcher.DisplayName(AppTheme.Dark), UiAppConfig.Caption),
                        UiAppConfig.Caption), Times.Once);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetThemeCommand_UserDeclines_KeepsTheThemeRaisesTheMenuStateAndDoesNotRestart()
        {
            // Arrange
            await Helper.RunOnSTA(async () =>
            {
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerThemeMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    vm.ThemeSettingsPath = settingsPath;
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    var before = vm.Theme;
                    var target = before == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetThemeCommand.ExecuteAsync(target);
                    });

                    // Assert
                    Assert.Equal(before, vm.Theme);
                    Assert.False(File.Exists(settingsPath));
                    Assert.Equal(0, restarts);
                    Assert.Contains(nameof(MainViewModel.IsSystemThemeSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsLightThemeSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsDarkThemeSelected), raised);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetThemeCommand_UserConfirmsLightThenSystem_ChecksOnlyThatMenuItem()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerThemeMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{\"Theme\": \"light\"}");
                    vm.ThemeSettingsPath = settingsPath;
                    vm.RestartApplication = () => { };
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    // Leave both items first, so each selection below is a real change whatever theme the view model started with
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetThemeCommand.ExecuteAsync(AppTheme.Dark);
                    });

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetThemeCommand.ExecuteAsync(AppTheme.Light);
                    });
                    var afterLight = ThemeMenuState(vm);
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetThemeCommand.ExecuteAsync(AppTheme.System);
                    });
                    var afterSystem = ThemeMenuState(vm);

                    // Assert
                    Assert.Equal(new[] { nameof(MainViewModel.IsLightThemeSelected) }, afterLight.Where(item => item.Value).Select(item => item.Key));
                    Assert.Equal(new[] { nameof(MainViewModel.IsSystemThemeSelected) }, afterSystem.Where(item => item.Value).Select(item => item.Key));
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        private static Dictionary<string, bool> ThemeMenuState(MainViewModel viewModel)
        {
            return new Dictionary<string, bool>
            {
                { nameof(MainViewModel.IsSystemThemeSelected), viewModel.IsSystemThemeSelected },
                { nameof(MainViewModel.IsLightThemeSelected), viewModel.IsLightThemeSelected },
                { nameof(MainViewModel.IsDarkThemeSelected), viewModel.IsDarkThemeSelected },
            };
        }

        private static Dictionary<string, bool> LanguageMenuState(MainViewModel viewModel)
        {
            return new Dictionary<string, bool>
            {
                { nameof(MainViewModel.IsSystemLanguageSelected), viewModel.IsSystemLanguageSelected },
                { nameof(MainViewModel.IsEnglishSelected), viewModel.IsEnglishSelected },
                { nameof(MainViewModel.IsChineseSimplifiedSelected), viewModel.IsChineseSimplifiedSelected },
                { nameof(MainViewModel.IsFrenchSelected), viewModel.IsFrenchSelected },
                { nameof(MainViewModel.IsGermanSelected), viewModel.IsGermanSelected },
                { nameof(MainViewModel.IsSpanishSelected), viewModel.IsSpanishSelected },
                { nameof(MainViewModel.IsJapaneseSelected), viewModel.IsJapaneseSelected },
                { nameof(MainViewModel.IsItalianSelected), viewModel.IsItalianSelected },
                { nameof(MainViewModel.IsPortuguesePortugalSelected), viewModel.IsPortuguesePortugalSelected },
                { nameof(MainViewModel.IsPortugueseBrazilSelected), viewModel.IsPortugueseBrazilSelected },
                { nameof(MainViewModel.IsKoreanSelected), viewModel.IsKoreanSelected },
                { nameof(MainViewModel.IsTraditionalChineseSelected), viewModel.IsTraditionalChineseSelected },
            };
        }

        [Fact]
        public async Task SetLanguageCommand_UserDeclinesTheRestart_StillRaisesTheMenuStateSoTheClickedItemIsUnchecked()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    vm.LanguageSettingsPath = Path.Combine(directory, "appsettings.manager.json");
                    vm.RestartApplication = () => { };
                    var target = vm.Language == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                    var raised = new List<string?>();
                    vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(target);
                    });

                    // Assert
                    Assert.Contains(nameof(MainViewModel.Language), raised);
                    Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
                    Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetLanguageCommand_UserDeclinesTheRestart_StoresNothingAndDoesNotRestart()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    vm.LanguageSettingsPath = Path.Combine(directory, "appsettings.manager.json");
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    var before = vm.Language;
                    var target = before == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(target);
                    });

                    // Assert
                    Assert.Equal(before, vm.Language);
                    Assert.Empty(Directory.GetFiles(directory));
                    Assert.Equal(0, restarts);
                    _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetLanguageCommand_SettingsFileCannotBeWritten_KeepsTheLanguageShowsTheErrorAndDoesNotRestart()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange: a settings file that is not valid JSON is refused, not overwritten
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var directory = Path.Combine(Path.GetTempPath(), "ServyManagerLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    var settingsPath = Path.Combine(directory, "appsettings.manager.json");
                    File.WriteAllText(settingsPath, "{ this is not json");
                    vm.LanguageSettingsPath = settingsPath;
                    var restarts = 0;
                    vm.RestartApplication = () => restarts++;
                    _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                    var before = vm.Language;
                    var target = before == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;

                    // Act
                    RunOnPump(currentDispatcher, async () =>
                    {
                        await vm.SetLanguageCommand.ExecuteAsync(target);
                    });

                    // Assert
                    Assert.Equal(before, vm.Language);
                    Assert.Equal("{ this is not json", File.ReadAllText(settingsPath));
                    Assert.Equal(0, restarts);
                    _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
                }
                finally
                {
                    Directory.Delete(directory, true);
                }

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task SetLanguageCommand_AlreadySelectedItemClicked_AsksNothingAndRaisesTheMenuStateToKeepItChecked()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var current = vm.Language;
                var restarts = 0;
                vm.RestartApplication = () => restarts++;
                var raised = new List<string?>();
                vm.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.SetLanguageCommand.ExecuteAsync(current);
                });

                // Assert
                Assert.Equal(current, vm.Language);
                Assert.Equal(0, restarts);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                Assert.Contains(nameof(MainViewModel.Language), raised);
                Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);

                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ConfigureCommand_ShouldDelegateToConfigureServiceAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var dummyService = new Service();
                var sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_cts").Token;

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.ConfigureCommand.ExecuteAsync(dummyService);
                });

                // Assert - the live session token, not CancellationToken.None, reaches the service command
                Assert.True(sessionToken.CanBeCanceled);
                _serviceCommandsMock.Verify(c => c.ConfigureServiceAsync(dummyService, sessionToken), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ImportXmlCommand_ShouldDelegateToImportXmlConfigAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_cts").Token;

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.ImportXmlCommand.ExecuteAsync(null);
                });

                // Assert - the live session token, not CancellationToken.None, reaches the service command
                Assert.True(sessionToken.CanBeCanceled);
                _serviceCommandsMock.Verify(c => c.ImportXmlConfigAsync(sessionToken), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task ImportJsonCommand_ShouldDelegateToImportJsonConfigAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                var sessionToken = TestReflection.GetField<CancellationTokenSource>(vm, "_cts").Token;

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.ImportJsonCommand.ExecuteAsync(null);
                });

                // Assert - the live session token, not CancellationToken.None, reaches the service command
                Assert.True(sessionToken.CanBeCanceled);
                _serviceCommandsMock.Verify(c => c.ImportJsonConfigAsync(sessionToken), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task OpenDocumentationCommand_ShouldDelegateToOpenDocumentationAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                _helpServiceMock.Setup(h => h.OpenDocumentationAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.OpenDocumentationCommand.ExecuteAsync(null);
                });

                // Assert
                _helpServiceMock.Verify(h => h.OpenDocumentationAsync(UiAppConfig.Caption), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task CheckUpdatesCommand_ShouldDelegateToCheckUpdatesAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                _helpServiceMock.Setup(h => h.CheckUpdatesAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.CheckUpdatesCommand.ExecuteAsync(null);
                });

                // Assert
                _helpServiceMock.Verify(h => h.CheckUpdatesAsync(UiAppConfig.Caption), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task OpenAboutDialogCommand_ShouldDelegateToOpenAboutDialogAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                _helpServiceMock.Setup(h => h.OpenAboutDialogAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    await vm.OpenAboutDialogCommand.ExecuteAsync(null);
                });

                // Assert
                _helpServiceMock.Verify(h => h.OpenAboutDialogAsync(
                    string.Format(Strings.Text_About,
                    Core.Config.AppConfig.Version,
                    Core.Helpers.Helper.GetBuiltWithFramework(),
                    DateTime.Now.Year),
                    UiAppConfig.Caption,
                    It.IsAny<CancellationToken>()), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        [Fact]
        public async Task Refresh_ShouldTriggerSearchServicesAsync()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                var currentDispatcher = Dispatcher.CurrentDispatcher;
                var vm = CreateViewModel(currentDispatcher);
                _serviceCommandsMock.Setup(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                                     .ReturnsAsync(new List<Service>());

                // Act
                RunOnPump(currentDispatcher, async () =>
                {
                    // This internally triggers SearchServicesAsync and handles the background workers safely
                    await vm.RefreshAsync();
                });

                // Assert
                _serviceCommandsMock.Verify(c => c.SearchServicesAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Once);
                await Task.CompletedTask;
            }, createApp: true);
        }

        #endregion

        #region Value Mutation & INotifyPropertyChanged Properties

        [Fact]
        public void Properties_TriStateSelectAll_MutatesAndFiresNotification()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;

                var childRow1 = new ServiceRowViewModel(new Service { Name = "S1" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true };
                var childRow2 = new ServiceRowViewModel(new Service { Name = "S2" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = false };

                TestReflection.SetField(vm, "_isUpdatingSelectAll", true);
                collection.Add(childRow1);
                collection.Add(childRow2);
                TestReflection.SetField(vm, "_isUpdatingSelectAll", false);

                var notifications = new List<string>();
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != null) notifications.Add(e.PropertyName);
                };

                TestReflection.SetField(vm, "_selectAll", true);

                // Act
                vm.SelectAll = null;

                // Assert - assigning null collapses to false once child rows are re-derived
                Assert.False(vm.SelectAll);
                Assert.False(childRow1.IsChecked);
                Assert.False(childRow2.IsChecked);
                Assert.Contains(nameof(vm.SelectAll), notifications);
                Assert.Contains(nameof(vm.HasSelectedServices), notifications);
            }, createApp: true);
        }

        [Fact]
        public void StandardUIProperties_MutateValues_RaisesNotificationsAndBypassesOnEquality()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var changedProps = new List<string>();
                vm.PropertyChanged += (s, e) => { if (e.PropertyName != null) changedProps.Add(e.PropertyName); };

                // Act & Assert - IsBusy
                vm.IsBusy = true;
                Assert.True(vm.IsBusy);
                Assert.Contains(nameof(vm.IsBusy), changedProps);

                changedProps.Clear();
                vm.IsBusy = true;
                Assert.Empty(changedProps);

                // Act & Assert - FooterText
                changedProps.Clear();
                vm.FooterText = "Total Services: 5";
                Assert.Equal("Total Services: 5", vm.FooterText);
                Assert.Contains(nameof(vm.FooterText), changedProps);

                changedProps.Clear();
                vm.FooterText = "Total Services: 5";
                Assert.Empty(changedProps);

                // Act & Assert - SearchButtonText
                changedProps.Clear();
                vm.SearchButtonText = "Locating...";
                Assert.Equal("Locating...", vm.SearchButtonText);
                Assert.Contains(nameof(vm.SearchButtonText), changedProps);

                changedProps.Clear();
                vm.SearchButtonText = "Locating...";
                Assert.Empty(changedProps);

                // Act & Assert - SearchText
                changedProps.Clear();
                vm.SearchText = "WexflowCore";
                Assert.Equal("WexflowCore", vm.SearchText);
                Assert.Contains(nameof(vm.SearchText), changedProps);

                changedProps.Clear();
                vm.SearchText = "WexflowCore";
                Assert.Empty(changedProps);

                // Act & Assert - IsConfiguratorEnabled
                changedProps.Clear();
                vm.IsConfiguratorEnabled = false;
                Assert.False(vm.IsConfiguratorEnabled);
                Assert.Contains(nameof(vm.IsConfiguratorEnabled), changedProps);

                changedProps.Clear();
                vm.IsConfiguratorEnabled = false;
                Assert.Empty(changedProps);

            }, createApp: true);
        }

        [Fact]
        public void SelectAll_Setter_CascadesCorrectlyToChildren()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;

                // Both rows are highlighted, so the IsSelected assertions below can only pass if the setter clears them
                var childRow1 = new ServiceRowViewModel(new Service { Name = "S1" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsSelected = true };
                var childRow2 = new ServiceRowViewModel(new Service { Name = "S2" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsSelected = true };
                collection.Add(childRow1);
                collection.Add(childRow2);

                bool selectAllNotified = false;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(vm.SelectAll)) selectAllNotified = true;
                };

                // Act - Cascade true to all children
                vm.SelectAll = true;

                // Assert
                Assert.True(childRow1.IsChecked);
                Assert.True(childRow2.IsChecked);
                Assert.False(childRow1.IsSelected);
                Assert.False(childRow2.IsSelected);
                Assert.True(selectAllNotified);

                // Act - Idempotent re-assignment should no-op and not re-notify
                selectAllNotified = false;
                vm.SelectAll = true;

                // Assert
                Assert.False(selectAllNotified);
            }, createApp: true);
        }

        [Fact]
        public void SelectAll_Setter_WhileUpdatingGuardLatched_DoesNotCascadeToChildren()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services")!;

                var childRow1 = new ServiceRowViewModel(new Service { Name = "S1" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true };
                var childRow2 = new ServiceRowViewModel(new Service { Name = "S2" }, _serviceCommandsMock.Object, _cursorServiceMock.Object) { IsChecked = true };
                collection.Add(childRow1);
                collection.Add(childRow2);

                // Act & Assert - Loop-suppression check: with the re-entrancy guard latched,
                // the setter updates the backing state but must NOT cascade changes to the child rows.
                TestReflection.SetField(vm, "_isUpdatingSelectAll", true);
                try
                {
                    childRow1.IsChecked = false;
                    vm.SelectAll = null;                  // differs from current false -> passes equality check

                    Assert.Null(vm.SelectAll);             // Backing field is updated
                    Assert.False(childRow1.IsChecked);
                    Assert.True(childRow2.IsChecked);      // ... but no cascade reached child rows due to guard latch
                }
                finally
                {
                    // Restore the re-entrancy guard so vm state remains clean
                    TestReflection.SetField(vm, "_isUpdatingSelectAll", false);
                }
            }, createApp: true);
        }

        [Fact]
        public void IsConfiguratorEnabled_MutatesValueAndFiresNotification()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();
                bool notified = false;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(vm.IsConfiguratorEnabled)) notified = true;
                };

                // Act
                vm.IsConfiguratorEnabled = !vm.IsConfiguratorEnabled;

                // Assert
                Assert.True(notified);

                notified = false;
                vm.IsConfiguratorEnabled = vm.IsConfiguratorEnabled;
                Assert.False(notified);
            }, createApp: true);
        }

        #endregion

        #region Commands

        [Fact]
        public void AsyncCommands_AreExposedAndProperlyInitialized()
        {
            // Arrange & Act
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                // Assert
                Assert.NotNull(vm.SearchCommand);
                Assert.NotNull(vm.ConfigureCommand);
                Assert.NotNull(vm.ImportXmlCommand);
                Assert.NotNull(vm.ImportJsonCommand);
                Assert.NotNull(vm.StartSelectedCommand);
                Assert.NotNull(vm.StopSelectedCommand);
                Assert.NotNull(vm.RestartSelectedCommand);
                Assert.NotNull(vm.OpenDocumentationCommand);
                Assert.NotNull(vm.CheckUpdatesCommand);
                Assert.NotNull(vm.OpenAboutDialogCommand);
            }, createApp: true);
        }

        #endregion

        #region Complete Branch & Exception Circuit Coverage Tests

        [Fact]
        public void GetServiceUpdateInfo_TargetPidHasValueAndGreaterThanZero_MaintainsCacheAndFetchesMetrics()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange
                    var vm = CreateViewModel();

                    var service = new Service { Name = "MetricsSvc", Pid = 4321, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "MetricsSvc", new ServiceInfo { Name = "MetricsSvc", Status = ServiceStatus.Running, } }
                    };
                    var serviceDto = new ServiceDto { Name = "MetricsSvc", Pid = 4321 };

                    _processHelperMock.Setup(p => p.GetProcessTreeMetrics(4321)).Returns(new ProcessMetrics(12.5, 2048576));

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                    // Assert
                    Assert.NotNull(result);
                    var resultType = result.GetType();
                    var updateInfo = (ServiceUpdateInfo)resultType.GetField("Item1")!.GetValue(result)!;

                    Assert.Equal(12.5, updateInfo.CpuUsage);
                    Assert.Equal(2048576, updateInfo.RamUsage);
                    _processHelperMock.Verify(p => p.MaintainCache(), Times.Once);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(4321), Times.Once);
                }
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_RowPidDiffersFromStoredPid_UsesTheStoredPid()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange
                    var vm = CreateViewModel();
                    var service = new Service { Name = "Svc", Pid = 1111, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Svc", new ServiceInfo { Name = "Svc", Status = ServiceStatus.Running } }
                    };
                    var serviceDto = new ServiceDto { Name = "Svc", Pid = 2222 };
                    _processHelperMock.Setup(p => p.GetProcessTreeMetrics(2222)).Returns(new ProcessMetrics(1.5, 4096));

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                    // Assert
                    Assert.NotNull(result);
                    var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;
                    Assert.True(updateInfo.RequiresPidUpdate);
                    Assert.Equal(2222, updateInfo.NewPid);
                    Assert.Equal(1.5, updateInfo.CpuUsage);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(2222), Times.Once);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(1111), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_StoredPidIsNull_FallsBackToTheRowPid()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange
                    var vm = CreateViewModel();
                    var service = new Service { Name = "Svc", Pid = 1111, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Svc", new ServiceInfo { Name = "Svc", Status = ServiceStatus.Running } }
                    };
                    var serviceDto = new ServiceDto { Name = "Svc", Pid = null };
                    _processHelperMock.Setup(p => p.GetProcessTreeMetrics(1111)).Returns(new ProcessMetrics(2.5, 8192));

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                    // Assert
                    Assert.NotNull(result);
                    var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;
                    Assert.False(updateInfo.RequiresPidUpdate);
                    Assert.Equal(2.5, updateInfo.CpuUsage);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(1111), Times.Once);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void GetServiceUpdateInfo_StoredPidIsNotPositive_CollectsNoMetrics(int storedPid)
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange
                    var vm = CreateViewModel();
                    var service = new Service { Name = "Svc", Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Svc", new ServiceInfo { Name = "Svc", Status = ServiceStatus.Running } }
                    };
                    var serviceDto = new ServiceDto { Name = "Svc", Pid = storedPid };

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                    // Assert
                    Assert.NotNull(result);
                    var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;
                    Assert.Null(updateInfo.CpuUsage);
                    Assert.Null(updateInfo.RamUsage);
                    _processHelperMock.Verify(p => p.MaintainCache(), Times.Never);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                }
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_NotInstalledRowWithStoredPid_DropsThePidAndCollectsNoMetrics()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(services => services.AddSingleton(_processKillerMock.Object)))
                {
                    // Arrange: the SCM does not know the service, but the row and the database still hold a PID
                    var vm = CreateViewModel();
                    var service = new Service { Name = "Svc", Pid = 4321, Status = ServiceStatus.Running };
                    var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase);
                    var serviceDto = new ServiceDto { Name = "Svc", Pid = 4321 };

                    // Act
                    var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                    // Assert
                    Assert.NotNull(result);
                    var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;
                    Assert.Equal(ServiceStatus.NotInstalled, updateInfo.Status);
                    Assert.True(updateInfo.RequiresPidUpdate);
                    Assert.Null(updateInfo.NewPid);
                    _processHelperMock.Verify(p => p.MaintainCache(), Times.Never);
                    _processHelperMock.Verify(p => p.GetProcessTreeMetrics(It.IsAny<int>()), Times.Never);
                }
            }, createApp: true);
        }

        [Theory]
        [InlineData((int)ServiceStartType.Manual, ServiceStartType.Manual)] // a valid stored value wins over the default
        [InlineData(99, ServiceStartType.Automatic)] // out of range falls back to AppConfig.DefaultStartupType (#6073)
        [InlineData((int)ServiceStartType.Unknown, ServiceStartType.Automatic)] // 0 is a member, but not a startup type (#8827)
        public void GetServiceUpdateInfo_StartupTypeNullInOsButPresentInDto_FallsBackToTheValidatedDtoStartupType(
            int storedStartupType, ServiceStartType expected)
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var service = new Service { Name = "FallbackSvc", Status = ServiceStatus.Running };

                // Completely omit the service from the OS dictionary map.
                // This simulates an environment where the service is missing from OS query tracking,
                // forcing the calculation pipeline to execute its ServiceDto fallback path.
                var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase);

                // Store a non-default member or an out-of-range integer: Automatic is AppConfig.DefaultStartupType,
                // so it could not tell the stored value from the default.
                var serviceDto = new ServiceDto { Name = "FallbackSvc", StartupType = storedStartupType };

                // Act
                var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, serviceDto, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;

                Assert.Equal(expected, updateInfo.StartupType);
            }, createApp: true);
        }

        [Fact]
        public void GetServiceUpdateInfo_ServiceDtoNull_SetsRequiresPidUpdateTrueAndNewPidNull()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var service = new Service { Name = "OrphanedSvc", Pid = 999 };
                var allServices = new Dictionary<string, ServiceInfo>(StringComparer.OrdinalIgnoreCase);

                // Act
                var result = TestReflection.InvokeNonPublic(vm, "GetServiceUpdateInfo", service, allServices, null!, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                var updateInfo = (ServiceUpdateInfo)result.GetType().GetField("Item1")!.GetValue(result)!;
                Assert.True(updateInfo.RequiresPidUpdate);
                Assert.Null(updateInfo.NewPid);
            }, createApp: true);
        }

        [Fact]
        public void ApplyServiceUpdate_AppliesAllPropertiesSafelyToTargetUiService()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var targetService = new Service
                {
                    Name = "Svc",
                    Pid = 10,
                    CpuUsage = 0,
                    RamUsage = 0,
                    IsInstalled = false,
                    Status = ServiceStatus.Stopped,
                    StartupType = ServiceStartType.Manual,
                    LogOnAs = "OldUser",
                    Description = "Old Desc"
                };

                var info = new ServiceUpdateInfo(targetService)
                {
                    RequiresPidUpdate = true,
                    NewPid = 20,
                    CpuUsage = 5.5,
                    RamUsage = 1024,
                    IsInstalled = true,
                    Status = ServiceStatus.Running,
                    StartupType = ServiceStartType.Automatic,
                    LogOnAs = "NewUser",
                    Description = "New Desc"
                };

                // Act
                TestReflection.InvokeNonPublic(vm, "ApplyServiceUpdate", info);

                // Assert
                Assert.Equal(20, targetService.Pid);
                Assert.True(targetService.IsPidEnabled);
                Assert.Equal(5.5, targetService.CpuUsage);
                Assert.Equal(1024, targetService.RamUsage);
                Assert.True(targetService.IsInstalled);
                Assert.Equal(ServiceStatus.Running, targetService.Status);
                Assert.Equal(ServiceStartType.Automatic, targetService.StartupType);
                Assert.Equal("NewUser", targetService.LogOnAs);
                Assert.Equal("New Desc", targetService.Description);
            }, createApp: true);
        }

        [Fact]
        public void Service_PropertyChanged_IsCheckedPropertyName_TriggersSelectAllAndHasSelectedServicesCascade()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                // Seed the collection so UpdateSelectAllState() can evaluate an expected tri-state
                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                var childRow = new ServiceRowViewModel(new Service { Name = "S1" }, _serviceCommandsMock.Object, _cursorServiceMock.Object)
                {
                    IsChecked = true
                };

                TestReflection.SetField(vm, "_isUpdatingSelectAll", true);
                collection.Add(childRow);
                TestReflection.SetField(vm, "_isUpdatingSelectAll", false);

                bool hasSelectedServicesNotified = false;
                bool selectAllNotified = false;

                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.HasSelectedServices))
                        hasSelectedServicesNotified = true;
                    if (e.PropertyName == nameof(MainViewModel.SelectAll))
                        selectAllNotified = true;
                };

                // Act - Simulate a child row selection status change notification event
                TestReflection.InvokeNonPublic(vm, "Service_PropertyChanged", childRow, new PropertyChangedEventArgs(nameof(ServiceRowViewModel.IsChecked)));

                // Assert both components of the cascade are executed and raised
                Assert.True(selectAllNotified, "The SelectAll property update cascade was not triggered or notified.");
                Assert.True(hasSelectedServicesNotified, "The HasSelectedServices property change notification was not raised.");
                Assert.True(vm.SelectAll, "The tri-state SelectAll flag failed to resolve to true based on collection status.");
            }, createApp: true);
        }

        [Fact]
        public void UpdateSelectAllState_CollectionEmpty_SetsSelectAllFalse()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var servicesCollection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                servicesCollection.Clear();

                // Act
                TestReflection.InvokeNonPublic(vm, "UpdateSelectAllState");

                // Assert
                Assert.False(vm.SelectAll);
            }, createApp: true);
        }

        [Fact]
        public void Dispose_DisposesAllFourChildViewModelsTheRowVmsAndTheCommandEngine()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var uiDispatcherMock = new Mock<IUiDispatcher>();
                uiDispatcherMock.Setup(d => d.YieldAsync()).Returns(Task.CompletedTask);

                // Set CallBase = true so Moq executes MonitoringViewModelBase.Dispose() and sets _isDisposed = 1
                var mockPerformance = new Mock<PerformanceViewModel>(_serviceRepositoryMock.Object, _serviceCommandsMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, _processHelperMock.Object, uiDispatcherMock.Object) { CallBase = true };
                var mockConsole = new Mock<ConsoleViewModel>(_serviceRepositoryMock.Object, _serviceCommandsMock.Object, _messageBoxServiceMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, uiDispatcherMock.Object) { CallBase = true };
                var mockDependencies = new Mock<DependenciesViewModel>(_serviceRepositoryMock.Object, _serviceManagerMock.Object, _serviceCommandsMock.Object, _appConfigMock.Object, _cursorServiceMock.Object, uiDispatcherMock.Object, _messageBoxServiceMock.Object) { CallBase = true };

                // The class-level _logsViewModelMock has no CallBase, so its generated Dispose(bool) does
                // nothing and _isDisposed stays 0 whatever MainViewModel does. LogsVM needs its own mock.
                var mockLogs = new Mock<LogsViewModel>(_appConfigMock.Object, _eventLogServiceMock.Object, _cursorServiceMock.Object, _messageBoxServiceMock.Object) { CallBase = true };

                var vm = new MainViewModel(
                    _serviceManagerMock.Object,
                    _serviceRepositoryMock.Object,
                    _serviceCommandsMock.Object,
                    _helpServiceMock.Object,
                    _messageBoxServiceMock.Object,
                    mockPerformance.Object,
                    mockConsole.Object,
                    mockDependencies.Object,
                    mockLogs.Object,
                    _appConfigMock.Object,
                    _cursorServiceMock.Object,
                    _processHelperMock.Object,
                    Dispatcher.CurrentDispatcher
                );

                _allocatedViewModels.Track(vm);

                // Seed one row so the drain loop's per-row Dispose is reached
                var rowVm = new ServiceRowViewModel(new Service(), _serviceCommandsMock.Object, _cursorServiceMock.Object);
                TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services").Add(rowVm);

                // Act
                var exception = Record.Exception(() => vm.Dispose());

                // Assert
                Assert.Null(exception);
                Assert.Equal(1, TestReflection.GetField<int>(mockPerformance.Object, "_isDisposed"));
                Assert.Equal(1, TestReflection.GetField<int>(mockConsole.Object, "_isDisposed"));
                Assert.Equal(1, TestReflection.GetField<int>(mockDependencies.Object, "_isDisposed"));
                Assert.Equal(1, TestReflection.GetField<int>(mockLogs.Object, "_isDisposed"));

                // The per-row Dispose is what runs each row's Service.PropertyChanged unsubscription
                Assert.True(TestReflection.GetField<bool>(rowVm, "_disposed"));

                // The shared command engine is torn down last, after the child VMs stopped referencing it
                _serviceCommandsMock.Verify(c => c.Dispose(), Times.Once);
            }, createApp: true);
        }

        #endregion

        #region Disposal & Teardown

        [Fact]
        public void Dispose_CleansUpTimersAndSubscriptions_SafelyHandlesDoubleDispose()
        {
            // Arrange
            Helper.RunOnSTA(() =>
            {
                var vm = CreateViewModel();

                var collection = TestReflection.GetField<BulkObservableCollection<ServiceRowViewModel>>(vm, "_services");
                collection.Add(new ServiceRowViewModel(new Service(), _serviceCommandsMock.Object, _cursorServiceMock.Object));

                // Verify pre-conditions: timer is active before disposal
                Assert.NotNull(TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));

                // Act
                vm.Dispose();

                // Assert: Collection is emptied
                Assert.Empty(collection);

                // Assert: Refresh timer has been completely dismantled and field nullified
                Assert.Null(TestReflection.GetField<DispatcherTimer?>(vm, "_refreshTimer"));

                // Assert: Event subscription is verified detached.
                // We change the mock's property return value, fire the PropertyChanged event,
                // and verify that the view model does NOT update its state (meaning it unsubscribed).
                var originalConfiguratorState = vm.IsConfiguratorEnabled;
                bool dynamicToggleState = !originalConfiguratorState;

                _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(dynamicToggleState);
                _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.IsDesktopAppAvailable)));

                // If unsubscription succeeded, the View Model's property will remain untouched
                Assert.Equal(originalConfiguratorState, vm.IsConfiguratorEnabled);

                // Assert: Double dispose scenario does not throw exceptions
                var doubleDisposeException = Record.Exception(() => vm.Dispose());
                Assert.Null(doubleDisposeException);
            }, createApp: true);
        }

        /// <summary>
        /// Explicit test fixture teardown sequence to purge in-flight background CTS contexts and unsubscribed events safely.
        /// </summary>
        public void Dispose()
        {
            _allocatedViewModels.Dispose();
        }

        #endregion
    }
}
