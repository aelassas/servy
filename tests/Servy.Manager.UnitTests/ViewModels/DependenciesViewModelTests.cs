using Microsoft.Extensions.DependencyInjection;
using Moq;
using Servy.Core.Data;
using Servy.Core.Helpers;
using Servy.Core.Services;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI.Services;
using System.Windows.Threading;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.ViewModels
{
    [Collection(AmbientTestCollection.Name)]
    public class DependenciesViewModelTests
    {
        private readonly Mock<IServiceRepository> _mockServiceRepository;
        private readonly Mock<IServiceManager> _mockServiceManager;
        private readonly Mock<IServiceCommands> _mockServiceCommands;
        private readonly Mock<IAppConfiguration> _mockAppConfig;
        private readonly Mock<ICursorService> _mockCursorService;
        private readonly Mock<IUiDispatcher> _mockUiDispatcher;
        private readonly Mock<IMessageBoxService> _mockMessageBoxService;
        private readonly Mock<IProcessKiller> _mockProcessKiller;

        public DependenciesViewModelTests()
        {
            _mockServiceRepository = new Mock<IServiceRepository>();
            _mockServiceManager = new Mock<IServiceManager>();
            _mockServiceCommands = new Mock<IServiceCommands>();
            _mockAppConfig = new Mock<IAppConfiguration>();
            _mockCursorService = new Mock<ICursorService>();
            _mockUiDispatcher = new Mock<IUiDispatcher>();
            _mockMessageBoxService = new Mock<IMessageBoxService>();
            _mockProcessKiller = new Mock<IProcessKiller>();

            _mockAppConfig.Setup(c => c.DependenciesRefreshIntervalMs).Returns(1000);

            _mockUiDispatcher.Setup(d => d.InvokeAsync(It.IsAny<Action>()))
                             .Callback<Action>(action => action())
                             .Returns(Task.CompletedTask);
        }

        /// <summary>
        /// Initializer utility that instantiates the target ViewModel.
        /// </summary>
        private DependenciesViewModel CreateViewModel()
        {
            return new DependenciesViewModel(
                _mockServiceRepository.Object,
                _mockServiceManager.Object,
                _mockServiceCommands.Object,
                _mockAppConfig.Object,
                _mockCursorService.Object,
                _mockUiDispatcher.Object,
                _mockMessageBoxService.Object);
        }

        #region Constructor & Initialization Guard Tests

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                null!, _mockServiceManager.Object, _mockServiceCommands.Object,
                _mockAppConfig.Object, _mockCursorService.Object, _mockUiDispatcher.Object, _mockMessageBoxService.Object));

            Assert.Equal("serviceRepository", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceManager_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, null!, _mockServiceCommands.Object,
                _mockAppConfig.Object, _mockCursorService.Object, _mockUiDispatcher.Object, _mockMessageBoxService.Object));

            Assert.Equal("serviceManager", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullAppConfig_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, _mockServiceManager.Object, _mockServiceCommands.Object,
                null!, _mockCursorService.Object, _mockUiDispatcher.Object, _mockMessageBoxService.Object));

            Assert.Equal("appConfig", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullMessageBoxService_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, _mockServiceManager.Object, _mockServiceCommands.Object,
                _mockAppConfig.Object, _mockCursorService.Object, _mockUiDispatcher.Object, null!));

            Assert.Equal("messageBoxService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceCommands_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, _mockServiceManager.Object, null!,
                _mockAppConfig.Object, _mockCursorService.Object, _mockUiDispatcher.Object, _mockMessageBoxService.Object));

            // Guarded by the ServiceSearchViewModelBase constructor, which runs before this class's body
            Assert.Equal("serviceCommands", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullCursorService_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, _mockServiceManager.Object, _mockServiceCommands.Object,
                _mockAppConfig.Object, null!, _mockUiDispatcher.Object, _mockMessageBoxService.Object));

            // Guarded by the SearchableViewModelBase constructor, which runs before this class's body
            Assert.Equal("cursorService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullUiDispatcher_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new DependenciesViewModel(
                _mockServiceRepository.Object, _mockServiceManager.Object, _mockServiceCommands.Object,
                _mockAppConfig.Object, _mockCursorService.Object, null!, _mockMessageBoxService.Object));

            // Guarded by the ServiceSearchViewModelBase constructor, which runs before this class's body
            Assert.Equal("uiDispatcher", ex.ParamName);
        }

        [Fact]
        public void DesignTimeConstructor_InitializesSuccessfully()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? dtViewModel = null;
                    try
                    {
                        // Act
                        dtViewModel = new DependenciesViewModel();

                        // Assert
                        Assert.NotNull(dtViewModel.DependencyTree);
                        Assert.Equal(Strings.Text_NotAvailable, dtViewModel.Pid);
                    }
                    finally
                    {
                        dtViewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region Property & Selection Mutation Tracking Tests

        [Fact]
        public void SelectedService_ChangeSelection_FiresNotifyPropertyChangedEvents()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "TestService", Pid = 1234 };
                        bool selectionChangedFired = false;
                        bool serviceSelectedFired = false;

                        viewModel.PropertyChanged += (s, e) =>
                        {
                            if (e.PropertyName == nameof(viewModel.SelectedService)) selectionChangedFired = true;
                            if (e.PropertyName == nameof(viewModel.IsServiceSelected)) serviceSelectedFired = true;
                        };

                        // Act
                        viewModel.SelectedService = mockService;

                        // Assert
                        Assert.True(selectionChangedFired);
                        Assert.True(serviceSelectedFired);
                        Assert.True(viewModel.IsServiceSelected);
                        Assert.Same(mockService, viewModel.SelectedService);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_SwitchFromRunningToStoppedService_ShowsTheNewSelectionsPidWithoutATick()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        viewModel.SelectedService = new DependencyService { Name = "RunningService", Pid = 4321 };
                        Assert.Equal("4321", viewModel.Pid);

                        // Act - no monitoring tick runs between the two selections (#5591)
                        viewModel.SelectedService = new DependencyService { Name = "StoppedService", Pid = null };

                        // Assert
                        Assert.Equal(Strings.Text_NotAvailable, viewModel.Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task SelectedService_SetSameReference_DoesNotFireEventsOrReload()
        {
            await Helper.RunOnSTA(async () =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "TestService" };

                        // First assignment: Legitimately triggers the initial dependency load pipeline loop
                        viewModel.SelectedService = mockService;

                        // Fail loudly if the fire-and-forget first load never lands, so the Times.Once
                        // assertion below can only be about the second assignment. Yielding here also
                        // lets the STA dispatcher message pump run, which Thread.Sleep would block.
                        await Helper.WaitUntilAsync(
                            () => _mockServiceManager.Invocations.Count > 0,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        bool anyPropertyChangedFired = false;
                        viewModel.PropertyChanged += (s, e) => anyPropertyChangedFired = true;

                        // Act
                        // Second assignment: Same exact reference. Should short-circuit completely.
                        viewModel.SelectedService = mockService;

                        // Assert
                        // 1. Verify the notification suppression pathway holds true
                        Assert.False(anyPropertyChangedFired);

                        // 2. Verify the 'OrReload' optimization contract.
                        // Since we verified that the initial load was registered by the wait above,
                        // a count of EXACTLY once proves that the redundant second assignment was cleanly ignored.
                        _mockServiceManager.Verify(m => m.GetDependencies("TestService", It.IsAny<CancellationToken>()), Times.Once);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region Command Traversal & Tree Expansion Structure Tests

        [Fact]
        public void ExpandAllCommand_Executes_ExpandsEveryNodeWithCycleGuard()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();

                        var childNode = new ServiceDependencyNode("ChildService", "Friendly Child", isRunning: false, isCyclic: false);
                        var rootNode = new ServiceDependencyNode("RootService", "Friendly Root", isRunning: false, isCyclic: false);

                        rootNode.Dependencies.Add(childNode);
                        childNode.Dependencies.Add(rootNode); // Create circular dependency edge reference

                        viewModel.DependencyTree.Add(rootNode);

                        // Act
                        viewModel.ExpandAllCommand.Execute(null);

                        // Assert
                        Assert.True(rootNode.IsExpanded);
                        Assert.True(childNode.IsExpanded);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void CollapseAllCommand_Executes_CollapsesEveryNode()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();

                        var childNode = new ServiceDependencyNode("Child", "Child Service") { IsExpanded = true };
                        var rootNode = new ServiceDependencyNode("Root", "Root Service") { IsExpanded = true };
                        rootNode.Dependencies.Add(childNode);

                        viewModel.DependencyTree.Add(rootNode);

                        // Act
                        viewModel.CollapseAllCommand.Execute(null);

                        // Assert
                        Assert.False(rootNode.IsExpanded);
                        Assert.False(childNode.IsExpanded);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void CopyPidCommand_ValidSelectionWithPid_InvokesServiceCommandsMapping()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "TestService", Pid = 5555 };
                        viewModel.SelectedService = mockService;

                        // Act
                        viewModel.CopyPidCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                        // Assert
                        _mockServiceCommands.Verify(c => c.CopyPidAsync(It.Is<Service>(s => s.Name == "TestService" && s.Pid == 5555), It.IsAny<CancellationToken>()), Times.Once);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region LoadDependencyTreeAsync Core Branch Execution Tests

        [Fact]
        public void LoadDependencyTreeAsync_SelectedServiceNull_ClearsTreeAndReturnsEarly()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        viewModel.DependencyTree.Add(new ServiceDependencyNode("Stale", "Stale"));

                        // Act
                        viewModel.LoadDependencyTreeAsync(null).GetAwaiter().GetResult();

                        // Assert
                        Assert.Empty(viewModel.DependencyTree);
                        _mockServiceManager.Verify(m => m.GetDependencies(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
                        Assert.False(viewModel.IsBusy);   // the early return never enters the IsBusy block
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_ManagerReturnsValidRoot_PopulatesAndExpandsTree()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ServyCore" };
                        var expectedRoot = new ServiceDependencyNode("ServyCore", "Friendly Core") { IsExpanded = false };

                        _mockServiceManager.Setup(m => m.GetDependencies("ServyCore", It.IsAny<CancellationToken>()))
                                           .Returns(expectedRoot);

                        // Act
                        viewModel.SelectedService = mockService;

                        // allow the STA dispatcher message pump to process incoming UI collection modification updates concurrently.
                        await Helper.WaitUntilAsync(
                            () => viewModel.DependencyTree.Count > 0,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Assert
                        Assert.Single(viewModel.DependencyTree);
                        Assert.Same(expectedRoot, viewModel.DependencyTree[0]);
                        Assert.True(expectedRoot.IsExpanded);
                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_ManagerReturnsNull_LeavesTheTreeEmptyAndShowsNoDialog()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange - a listed service that is not installed: GetDependencies answers null
                        _mockServiceManager.Setup(m => m.GetDependencies("NotInstalled", It.IsAny<CancellationToken>()))
                                           .Returns((ServiceDependencyNode?)null);

                        viewModel = CreateViewModel();
                        TestReflection.SetField(viewModel, "_selectedService", new DependencyService { Name = "NotInstalled" });
                        viewModel.DependencyTree.Add(new ServiceDependencyNode("Stale", "Stale"));

                        // Act
                        await viewModel.LoadDependencyTreeAsync(null);

                        // Assert - the walk ran, the stale tree is gone, and a null answer is not an error
                        _mockServiceManager.Verify(m => m.GetDependencies("NotInstalled", It.IsAny<CancellationToken>()), Times.Once);
                        Assert.Empty(viewModel.DependencyTree);
                        Assert.Empty(_mockMessageBoxService.Invocations);
                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_Refresh_RestoresPreviouslyExpandedBranches()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ServyCore" };

                        // Every load hands back a fresh graph, as ServiceControllerWrapper does: its
                        // fullyExpanded cache is per call, so the second root and child are different
                        // instances whose IsExpanded both start out false.
                        ServiceDependencyNode? secondChild = null;
                        var loads = 0;
                        _mockServiceManager.Setup(m => m.GetDependencies("ServyCore", It.IsAny<CancellationToken>()))
                                           .Returns(() =>
                                           {
                                               var root = new ServiceDependencyNode("ServyCore", "Friendly Core");
                                               var child = new ServiceDependencyNode("ServyDep", "Friendly Dep");
                                               root.Dependencies.Add(child);
                                               if (++loads == 2) secondChild = child;
                                               return root;
                                           });

                        viewModel.SelectedService = mockService; // Triggers the 1st Load invocation internally

                        await Helper.WaitUntilAsync(
                            () => viewModel.DependencyTree.Count > 0 && !viewModel.IsBusy,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // the user opens the child branch, which the two-way IsExpanded binding
                        // records on the node instance
                        viewModel.DependencyTree[0].Dependencies[0].IsExpanded = true;

                        // Act
                        await viewModel.LoadDependencyTreeAsync(null); // Triggers the 2nd Load invocation

                        // Assert
                        Assert.NotNull(secondChild);
                        Assert.Single(viewModel.DependencyTree);
                        Assert.Same(secondChild, viewModel.DependencyTree[0].Dependencies[0]);
                        Assert.True(viewModel.DependencyTree[0].IsExpanded);
                        Assert.True(secondChild!.IsExpanded);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_Refresh_LeavesCollapsedBranchesCollapsed()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        ServiceDependencyNode? secondChild = null;
                        var loads = 0;
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ServyCore" };

                        _mockServiceManager.Setup(m => m.GetDependencies("ServyCore", It.IsAny<CancellationToken>()))
                                           .Returns(() =>
                                           {
                                               var root = new ServiceDependencyNode("ServyCore", "Friendly Core");
                                               var child = new ServiceDependencyNode("ServyDep", "Friendly Dep");
                                               root.Dependencies.Add(child);
                                               if (++loads == 2) secondChild = child;
                                               return root;
                                           });

                        viewModel.SelectedService = mockService; // Triggers the 1st Load invocation internally

                        await Helper.WaitUntilAsync(
                            () => viewModel.DependencyTree.Count > 0 && !viewModel.IsBusy,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Act - the user leaves the child collapsed, so only the root was ever expanded
                        await viewModel.LoadDependencyTreeAsync(null); // Triggers the 2nd Load invocation

                        // Assert
                        Assert.NotNull(secondChild);
                        Assert.True(viewModel.DependencyTree[0].IsExpanded);
                        Assert.False(secondChild!.IsExpanded);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_SelectionChange_DoesNotLeakExpandedBranchesToNewService()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        var serviceA = new DependencyService { Name = "ServiceA" };
                        var serviceB = new DependencyService { Name = "ServiceB" };

                        var sharedChildA = new ServiceDependencyNode("RpcSs", "RPC Subsystem");
                        var rootA = new ServiceDependencyNode("ServiceA", "Friendly Service A");
                        rootA.Dependencies.Add(sharedChildA);

                        ServiceDependencyNode? childB = null;
                        _mockServiceManager.Setup(m => m.GetDependencies("ServiceA", It.IsAny<CancellationToken>()))
                                           .Returns(rootA);

                        _mockServiceManager.Setup(m => m.GetDependencies("ServiceB", It.IsAny<CancellationToken>()))
                                           .Returns(() =>
                                           {
                                               var root = new ServiceDependencyNode("ServiceB", "Friendly Service B");
                                               childB = new ServiceDependencyNode("RpcSs", "RPC Subsystem");
                                               root.Dependencies.Add(childB);
                                               return root;
                                           });

                        // 1. Select Service A and wait for its tree to load
                        viewModel.SelectedService = serviceA;

                        await Helper.WaitUntilAsync(
                            () => viewModel.DependencyTree.Count > 0 && !viewModel.IsBusy,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Expand RpcSs on Service A's tree
                        viewModel.DependencyTree[0].Dependencies[0].IsExpanded = true;

                        // 2. Act: Switch selection to Service B
                        viewModel.SelectedService = serviceB;

                        await Helper.WaitUntilAsync(
                            () => viewModel.DependencyTree.Count > 0 &&
                                  viewModel.DependencyTree[0].ServiceName == "ServiceB" &&
                                  !viewModel.IsBusy,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Assert: RpcSs child branch on Service B should remain collapsed
                        Assert.NotNull(childB);
                        Assert.Equal("ServiceB", viewModel.DependencyTree[0].ServiceName);
                        Assert.False(childB!.IsExpanded);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_ManagerThrowsException_DisplaysErrorMessageBox()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "FaultyService" };
                        var exception = new InvalidOperationException("SCM Connection Error");

                        _mockServiceManager.Setup(m => m.GetDependencies("FaultyService", It.IsAny<CancellationToken>())).Throws(exception);

                        // Act
                        viewModel.SelectedService = mockService; // Triggers the 1st Load invocation internally (fire-and-forget)

                        // Wait securely for the fire-and-forget task to fully drain
                        // its catch/finally frames by polling until IsBusy is false AND the first error box has landed.
                        await Helper.WaitUntilAsync(
                            () => !viewModel.IsBusy && _mockMessageBoxService.Invocations.Count == 1,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Act: Manual second call to verify explicit refresh command execution paths
                        // Fully await the execution task asynchronously to keep the UI dispatcher pump fluid
                        await viewModel.LoadDependencyTreeAsync(null); // Triggers the 2nd Load invocation

                        // Assert
                        // Verify it was hit exactly twice (once via setter initialization, once via manual call)
                        _mockMessageBoxService.Verify(
                            m => m.ShowErrorAsync(Strings.Msg_FailedToLoadDependencyTree, It.IsAny<string>()),
                            Times.Exactly(2));

                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_ManagerThrowsOperationCanceledException_SwallowsSilently()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "CancelledService" };

                        _mockServiceManager.Setup(m => m.GetDependencies("CancelledService", It.IsAny<CancellationToken>()))
                                           .Throws(new OperationCanceledException());

                        // Act
                        viewModel.SelectedService = mockService; // Triggers the 1st Load invocation internally (fire-and-forget)

                        // Wait securely for the fire-and-forget task to drain its catch/finally frames
                        await Helper.WaitUntilAsync(
                            () => !viewModel.IsBusy,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Act: Manual second call, fully awaited
                        await viewModel.LoadDependencyTreeAsync(null); // Triggers the 2nd Load invocation

                        // Assert: unlike the general catch above, cancellation stays silent - no dialog at all
                        _mockMessageBoxService.Verify(
                            m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()),
                            Times.Never);

                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_SupersededLoadFinishing_DoesNotClearIsBusyOfTheNewerLoad()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange - each SCM walk is held open by its own gate. The first walk fails once released so that
                        // its error dialog marks the exact moment its continuation (catch + finally) runs on the dispatcher.
                        var firstGate = new ManualResetEventSlim(false);
                        var secondGate = new ManualResetEventSlim(false);
                        var calls = 0;
                        var firstLoadHandled = false;

                        _mockServiceManager.Setup(m => m.GetDependencies("ServyCore", It.IsAny<CancellationToken>()))
                                           .Returns(() =>
                                           {
                                               if (Interlocked.Increment(ref calls) == 1)
                                               {
                                                   firstGate.Wait(TestTimeouts.CiGenerous);
                                                   throw new InvalidOperationException("first walk failed");
                                               }

                                               secondGate.Wait(TestTimeouts.CiGenerous);
                                               return new ServiceDependencyNode("ServyCore", "Friendly Core");
                                           });
                        _mockMessageBoxService.Setup(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()))
                                              .Returns(() =>
                                              {
                                                  Volatile.Write(ref firstLoadHandled, true);
                                                  return Task.CompletedTask;
                                              });

                        viewModel = CreateViewModel();
                        viewModel.SelectedService = new DependencyService { Name = "ServyCore" }; // 1st load, blocked in its gate
                        await Helper.WaitUntilAsync(
                            () => Volatile.Read(ref calls) == 1,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        var secondLoad = viewModel.LoadDependencyTreeAsync(null); // 2nd load supersedes the 1st
                        await Helper.WaitUntilAsync(
                            () => Volatile.Read(ref calls) == 2,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Act - the superseded (first) walk finishes while the second is still running
                        firstGate.Set();
                        await Helper.WaitUntilAsync(
                            () => Volatile.Read(ref firstLoadHandled),
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // Assert
                        Assert.True(viewModel.IsBusy, "A superseded load cleared IsBusy while the newer load was still running.");

                        secondGate.Set();
                        await secondLoad;
                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_SupersededLoadReturningATree_DoesNotAddItsRoot()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    var firstGate = new ManualResetEventSlim(false);
                    try
                    {
                        // Arrange - the walk for ServiceA is held open; the walk for ServiceB returns at once
                        var staleRoot = new ServiceDependencyNode("ServiceA", "Friendly Service A");
                        var freshRoot = new ServiceDependencyNode("ServiceB", "Friendly Service B");
                        var firstStarted = 0;

                        _mockServiceManager.Setup(m => m.GetDependencies("ServiceA", It.IsAny<CancellationToken>()))
                                           .Returns(() =>
                                           {
                                               Volatile.Write(ref firstStarted, 1);
                                               firstGate.Wait(TestTimeouts.CiGenerous);
                                               return staleRoot;
                                           });
                        _mockServiceManager.Setup(m => m.GetDependencies("ServiceB", It.IsAny<CancellationToken>()))
                                           .Returns(freshRoot);

                        viewModel = CreateViewModel();
                        TestReflection.SetField(viewModel, "_selectedService", new DependencyService { Name = "ServiceA" });
                        var supersededLoad = viewModel.LoadDependencyTreeAsync(null);
                        await Helper.WaitUntilAsync(
                            () => Volatile.Read(ref firstStarted) == 1,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);

                        // The user switches to ServiceB, whose load completes while ServiceA's walk is still running
                        TestReflection.SetField(viewModel, "_selectedService", new DependencyService { Name = "ServiceB" });
                        await viewModel.LoadDependencyTreeAsync(null);
                        Assert.Same(freshRoot, Assert.Single(viewModel.DependencyTree));

                        // Act - the superseded walk now returns its tree
                        firstGate.Set();
                        await supersededLoad;

                        // Assert - only the current service's root is shown
                        Assert.Same(freshRoot, Assert.Single(viewModel.DependencyTree));
                        Assert.False(viewModel.IsBusy);
                    }
                    finally
                    {
                        firstGate.Set();
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task Dispose_WhileALoadIsInFlight_CancelsTheLoadToken()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    // Arrange
                    var gate = new ManualResetEventSlim(false);
                    var captured = CancellationToken.None;
                    var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                    _mockServiceManager.Setup(m => m.GetDependencies("ServyCore", It.IsAny<CancellationToken>()))
                                       .Callback<string?, CancellationToken>((_, token) =>
                                       {
                                           captured = token;
                                           started.TrySetResult(true);
                                       })
                                       .Returns(() =>
                                       {
                                           gate.Wait(TestTimeouts.CiGenerous);
                                           return (ServiceDependencyNode?)null;
                                       });

                    var viewModel = CreateViewModel();
                    var disposed = false;
                    try
                    {
                        viewModel.SelectedService = new DependencyService { Name = "ServyCore" };
                        await Helper.WaitUntilAsync(
                            () => started.Task.IsCompleted,
                            TestTimeouts.CiGenerous,
                            TimeSpan.FromMilliseconds(20),
                            TestContext.Current.CancellationToken);
                        Assert.False(captured.IsCancellationRequested);

                        // Act
                        disposed = true;
                        viewModel.Dispose();

                        // Assert
                        Assert.True(captured.IsCancellationRequested);
                    }
                    finally
                    {
                        gate.Set();
                        if (!disposed)
                        {
                            viewModel.Dispose();
                        }
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region Background Worker Loop Ticking Framework Evaluation Tests

        [Fact]
        public void BaseMonitoring_OnTickAsync_SelectionNull_ResetsDisplaysAndClearsFlag()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();

                        TestReflection.SetField(viewModel, "_hadSelectedService", true);
                        viewModel.Pid = "1234";

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert
                        Assert.Equal(Strings.Text_NotAvailable, viewModel.Pid);
                        var flagValue = TestReflection.GetField<bool>(viewModel, "_hadSelectedService");
                        Assert.False(flagValue);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void BaseMonitoring_OnTickAsync_PidNotFound_ResetsPidDisplay()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ActiveService", Pid = 999 };
                        viewModel.SelectedService = mockService;

                        _mockServiceRepository.Setup(r => r.GetServicePidAsync("ActiveService", It.IsAny<CancellationToken>()))
                                              .ReturnsAsync((int?)null);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert
                        Assert.Equal(Strings.Text_NotAvailable, viewModel.Pid);
                        Assert.Null(mockService.Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void BaseMonitoring_OnTickAsync_PidChanged_UpdatesModelPropertiesAndText()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ActiveService", Pid = 100 };
                        viewModel.SelectedService = mockService;

                        _mockServiceRepository.Setup(r => r.GetServicePidAsync("ActiveService", It.IsAny<CancellationToken>()))
                                              .ReturnsAsync(200);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert
                        Assert.Equal("200", viewModel.Pid);
                        Assert.Equal(200, mockService.Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void BaseMonitoring_OnTickAsync_ValidService_PassesTheMonitoringSessionTokenToThePidLookup()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ActiveService", Pid = 999 };
                        viewModel.SelectedService = mockService;
                        TestReflection.GetField<DispatcherTimer>(viewModel, "_timer")?.Stop();
                        var sessionToken = TestReflection.GetField<CancellationTokenSource>(viewModel, "_monitoringCts").Token;

                        _mockServiceRepository.Setup(r => r.GetServicePidAsync("ActiveService", It.IsAny<CancellationToken>()))
                                              .ReturnsAsync((int?)null);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert - the live session token, not CancellationToken.None
                        Assert.True(sessionToken.CanBeCanceled);
                        _mockServiceRepository.Verify(r => r.GetServicePidAsync("ActiveService", sessionToken), Times.Once);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void SelectedService_Set_CreatesTheTimerWithTheConfiguredDependenciesInterval()
        {
            Helper.RunOnSTA(() =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        viewModel = CreateViewModel();

                        // Act - selecting a service starts the monitoring session on the timer the constructor's InitTimer() created
                        viewModel.SelectedService = new DependencyService { Name = "ActiveService", Pid = 999 };

                        // Assert - DependenciesRefreshIntervalMs (1000 in this suite), in milliseconds
                        var timer = TestReflection.GetField<DispatcherTimer>(viewModel, "_timer");
                        Assert.NotNull(timer);
                        timer.Stop();
                        Assert.Equal(TimeSpan.FromMilliseconds(1000), timer.Interval);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void BaseMonitoring_OnTickAsync_SelectionChangesDuringPidLookup_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ActiveService", Pid = 100 };
                        viewModel.SelectedService = mockService;

                        TestReflection.GetField<DispatcherTimer>(viewModel, "_timer")?.Stop();

                        // The user switches service while the repository call is in flight. The backing field
                        // is swapped directly so the switch does not restart the monitoring timer mid-test.
                        var vm = viewModel;
                        _mockServiceRepository.Setup(r => r.GetServicePidAsync("ActiveService", It.IsAny<CancellationToken>()))
                                              .Callback(() => TestReflection.SetField(vm, "_selectedService",
                                                  new DependencyService { Name = "OtherService", Pid = 1 }))
                                              .ReturnsAsync(200);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert - the superseded selection's PID is neither stored on it nor shown
                        Assert.Equal(100, mockService.Pid);
                        Assert.NotEqual("200", viewModel.Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public void BaseMonitoring_OnTickAsync_MonitoringCancelledDuringPidLookup_DropsTheTick()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        viewModel = CreateViewModel();
                        var mockService = new DependencyService { Name = "ActiveService", Pid = 100 };
                        viewModel.SelectedService = mockService;

                        TestReflection.GetField<DispatcherTimer>(viewModel, "_timer")?.Stop();

                        // Monitoring is cancelled while the repository call is in flight, and the selection
                        // is kept, so the token term of the drop guard is the only thing that can stop
                        // this tick.
                        var vm = viewModel;
                        _mockServiceRepository.Setup(r => r.GetServicePidAsync("ActiveService", It.IsAny<CancellationToken>()))
                                              .Callback(() => TestReflection.GetField<CancellationTokenSource>(vm, "_monitoringCts").Cancel())
                                              .ReturnsAsync(200);

                        // Act
                        var task = (Task)TestReflection.InvokeNonPublic(viewModel, "OnTickAsync")!;
                        task.GetAwaiter().GetResult();

                        // Assert - a tick whose monitoring session was cancelled during the PID lookup
                        // writes nothing back to the selection it was started for
                        Assert.Equal(100, mockService.Pid);
                        Assert.NotEqual("200", viewModel.Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        #endregion

        #region Search Pipeline Tests

        [Fact]
        public async Task SearchCommand_PopulatesServicesWithMappedNameAndPid()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        _mockUiDispatcher.Setup(d => d.YieldAsync()).Returns(Task.CompletedTask);
                        _mockServiceCommands
                            .Setup(c => c.SearchServicesAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                            .ReturnsAsync(new List<Service>
                            {
                                new Service { Name = "svc-a", Pid = 111 },
                                new Service { Name = "svc-b", Pid = null }
                            });

                        viewModel = CreateViewModel();

                        // Act
                        await viewModel.SearchCommand.ExecuteAsync(null);

                        // Assert: CreateServiceItem carries both Name and Pid across, including a null Pid
                        var items = viewModel.Services.Cast<DependencyService>().ToList();
                        Assert.Equal(2, items.Count);
                        Assert.Equal("svc-a", items[0].Name);
                        Assert.Equal(111, items[0].Pid);
                        Assert.Equal("svc-b", items[1].Name);
                        Assert.Null(items[1].Pid);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        [Fact]
        public async Task SearchCommand_SearchThrows_LogsTheFailureShowsNoDialogAndRestoresTheIdleState()
        {
            await Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                {
                    DependenciesViewModel? viewModel = null;
                    try
                    {
                        // Arrange
                        _mockUiDispatcher.Setup(d => d.YieldAsync()).Returns(Task.CompletedTask);
                        _mockServiceCommands
                            .Setup(c => c.SearchServicesAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                            .ThrowsAsync(new InvalidOperationException("database unavailable"));

                        viewModel = CreateViewModel();
                        _mockMessageBoxService.Invocations.Clear();
                        _mockCursorService.Invocations.Clear();

                        // Act
                        var log = await LogCapture.RunAsync(() => viewModel.SearchCommand.ExecuteAsync(null));

                        // Assert: the failure is logged, no dialog is shown, and the search UI is idle again
                        Assert.Contains("Search pipeline failed in DependenciesViewModel.", log);
                        Assert.Contains("database unavailable", log);
                        Assert.Empty(_mockMessageBoxService.Invocations);
                        _mockCursorService.Verify(c => c.ResetCursor(), Times.Once);
                        Assert.False(viewModel.IsBusy);
                        Assert.Equal(Strings.Button_Search, viewModel.SearchButtonText);
                        Assert.Empty(viewModel.Services);
                    }
                    finally
                    {
                        viewModel?.Dispose();
                    }
                }
            }, createApp: true);
        }

        #endregion
    }
}
