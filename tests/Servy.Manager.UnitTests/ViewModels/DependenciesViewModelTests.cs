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

        #region Expansion State of Services That Are Not Shown (#8642)

        [Fact]
        public async Task SelectedService_SwitchAwayAndBack_RestoresTheExpandedNodesOfTheCurrentTree()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - three levels; the node below the collapsed node C is expanded too
                SetupTree("A", () => Node("A", Node("B", Node("D", Node("E"))), Node("C", Node("F", Node("G")))));
                SetupTree("Other", () => Node("Other", Node("B", Node("D"))));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                Find(vm, @"A\B\D").IsExpanded = true;
                Find(vm, @"A\C\F").IsExpanded = true;
                var firstRoot = Assert.Single(vm.DependencyTree);

                // Act
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                var expandedInOther = ExpandedPaths(vm);
                await SelectAsync(vm, serviceA);

                // Assert - the state is back on a tree that was loaded again, and the other service did not get it
                Assert.Equal(new[] { "Other" }, expandedInOther);
                Assert.NotSame(firstRoot, Assert.Single(vm.DependencyTree));
                _mockServiceManager.Verify(m => m.GetDependencies("A", It.IsAny<CancellationToken>()), Times.Exactly(2));
                Assert.Equal(new[] { "A", @"A\B", @"A\B\D", @"A\C\F" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_SwitchAwayAndBack_KeepsACollapsedRootCollapsed()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange
                SetupTree("A", () => Node("A", Node("B", Node("C"))));
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, "A").IsExpanded = false;
                Find(vm, @"A\B").IsExpanded = true;

                // Act
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                await SelectAsync(vm, serviceA);

                // Assert
                Assert.Equal(new[] { @"A\B" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task LoadDependencyTreeAsync_Refresh_OpensACollapsedRootAgain()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange
                SetupTree("A", () => Node("A", Node("B", Node("C"))));
                await SelectAsync(vm, new DependencyService { Name = "A" });
                Find(vm, "A").IsExpanded = false;
                Find(vm, @"A\B").IsExpanded = true;

                // Act
                await vm.LoadDependencyTreeAsync(null);

                // Assert
                Assert.Equal(new[] { "A", @"A\B" }, ExpandedPaths(vm));
            });
        }

        [Theory]
        [InlineData(false)] // the user switches to another service and back
        [InlineData(true)]  // the user refreshes the tree
        public async Task DependencyTree_SameDependencyUnderTwoParents_KeepsTheirStatesApart(bool refresh)
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - Shared is expanded below B only
                SetupTree("A", () => Node("A", Node("B", Node("Shared", Node("X"))), Node("C", Node("Shared", Node("X")))));
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                Find(vm, @"A\C").IsExpanded = true;
                Find(vm, @"A\B\Shared").IsExpanded = true;

                // Act
                if (refresh)
                {
                    await vm.LoadDependencyTreeAsync(null);
                }
                else
                {
                    await SelectAsync(vm, new DependencyService { Name = "Other" });
                    await SelectAsync(vm, serviceA);
                }

                // Assert
                Assert.Equal(new[] { "A", @"A\B", @"A\B\Shared", @"A\C" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_NodeInstanceSharedByTwoBranchesAndACycle_KeepsOnePathPerBranch()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - one Shared instance below B and C, which also points back to the root
                var shared = Node("Shared");
                var root = Node("A", Node("B", shared), Node("C", shared));
                shared.Dependencies.Add(root);
                SetupTree("A", () => root);
                SetupTree("Other", () => Node("Other"));
                await SelectAsync(vm, new DependencyService { Name = "A" });
                shared.IsExpanded = true;

                // Act
                await SelectAsync(vm, new DependencyService { Name = "Other" });

                // Assert - the walk ends, and has the shared node once per branch
                var kept = TestReflection.GetField<Dictionary<string, HashSet<string>>>(vm, "_expansions")["A"];
                Assert.Equal(new[] { @"A\B\Shared", @"A\C\Shared" }, kept.OrderBy(path => path, StringComparer.Ordinal));
            });
        }

        [Fact]
        public async Task SelectedService_NamesDifferInCase_RestoresTheExpansionState()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - the second selection and its tree have the same names in upper case
                SetupTree("ServiceA", () => Node("ServiceA", Node("Dep", Node("Leaf"))));
                SetupTree("SERVICEA", () => Node("SERVICEA", Node("DEP", Node("LEAF"))));
                SetupTree("Other", () => Node("Other"));
                await SelectAsync(vm, new DependencyService { Name = "ServiceA" });
                Find(vm, @"ServiceA\Dep").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });

                // Act
                await SelectAsync(vm, new DependencyService { Name = "SERVICEA" });

                // Assert - the state is applied and its entry is taken out of the cache
                Assert.Equal(new[] { "SERVICEA", @"SERVICEA\DEP" }, ExpandedPaths(vm));
                Assert.Empty(TestReflection.GetField<Dictionary<string, HashSet<string>>>(vm, "_expansions"));
                Assert.Empty(TestReflection.GetField<List<string>>(vm, "_expansionOrder"));
            });
        }

        [Fact]
        public async Task SelectedService_DependencyRemovedMeanwhile_DropsItsPathAndKeepsTheOthers()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange
                var tree = Node("A", Node("B", Node("D")), Node("C", Node("E")));
                SetupTree("A", () => tree);
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                Find(vm, @"A\C").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                tree = Node("A", Node("C", Node("E")));

                // Act
                await SelectAsync(vm, serviceA);
                var expandedWithoutB = ExpandedPaths(vm);
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                var kept = TestReflection.GetField<Dictionary<string, HashSet<string>>>(vm, "_expansions")["A"].ToArray();

                // Assert - B is not remembered, so it is collapsed when it comes back later
                Assert.Equal(new[] { "A", @"A\C" }, expandedWithoutB);
                Assert.Equal(new[] { @"A\C" }, kept);
                tree = Node("A", Node("B", Node("D")), Node("C", Node("E")));
                await SelectAsync(vm, serviceA);
                Assert.Equal(new[] { "A", @"A\C" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_DependencyAddedMeanwhile_ShowsItCollapsedAndKeepsTheOthers()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange
                var tree = Node("A", Node("B", Node("D")));
                SetupTree("A", () => tree);
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                tree = Node("A", Node("New", Node("D")), Node("B", Node("D"), Node("New", Node("X"))));

                // Act
                await SelectAsync(vm, serviceA);

                // Assert
                Assert.False(Find(vm, @"A\New").IsExpanded);
                Assert.False(Find(vm, @"A\B\New").IsExpanded);
                Assert.Equal(new[] { "A", @"A\B" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_DependencyMovedToAnotherParent_DoesNotGetItsOldState()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - Moved is expanded below B
                var tree = Node("A", Node("B", Node("Moved", Node("X"))), Node("C", Node("Y")));
                SetupTree("A", () => tree);
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                Find(vm, @"A\B\Moved").IsExpanded = true;
                Find(vm, @"A\C").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                tree = Node("A", Node("B", Node("Z")), Node("C", Node("Moved", Node("X")), Node("Y")));

                // Act
                await SelectAsync(vm, serviceA);

                // Assert
                Assert.False(Find(vm, @"A\C\Moved").IsExpanded);
                Assert.Equal(new[] { "A", @"A\B", @"A\C" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_CacheSizeZero_KeepsNothing()
        {
            await RunWithViewModelAsync(0, async vm =>
            {
                // Arrange
                SetupTree("A", () => Node("A", Node("B", Node("C"))));
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, "A").IsExpanded = false;
                Find(vm, @"A\B").IsExpanded = true;

                // Act
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                var kept = TestReflection.GetField<Dictionary<string, HashSet<string>>>(vm, "_expansions").Count;
                await SelectAsync(vm, serviceA);

                // Assert - the tree has its default state
                Assert.Equal(0, kept);
                Assert.Equal(new[] { "A" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_CacheSizeOne_KeepsOneServiceBesidesTheOneOnScreen()
        {
            await RunWithViewModelAsync(1, async vm =>
            {
                // Arrange - A is kept while B is shown
                foreach (var name in new[] { "A", "B", "C" })
                {
                    SetupTree(name, () => Node(name, Node("Dep", Node("Leaf"))));
                }

                await SelectAsync(vm, new DependencyService { Name = "A" });
                Find(vm, @"A\Dep").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "B" });
                Find(vm, @"B\Dep").IsExpanded = true;
                var keptWhileBIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();

                // Act - back to A, then on to a third service
                await SelectAsync(vm, new DependencyService { Name = "A" });
                var shownAfterTheReturn = ExpandedPaths(vm);
                var keptWhileAIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();
                await SelectAsync(vm, new DependencyService { Name = "C" });
                var keptWhileCIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();

                // Assert - the service on screen does not count, and only the least recently used one is dropped
                Assert.Equal(new[] { "A" }, keptWhileBIsShown);
                Assert.Equal(new[] { "A", @"A\Dep" }, shownAfterTheReturn);
                Assert.Equal(new[] { "B" }, keptWhileAIsShown);
                Assert.Equal(new[] { "A" }, keptWhileCIsShown);
                await SelectAsync(vm, new DependencyService { Name = "A" });
                Assert.Equal(new[] { "A", @"A\Dep" }, ExpandedPaths(vm));
                await SelectAsync(vm, new DependencyService { Name = "B" });
                Assert.Equal(new[] { "B" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_MoreServicesThanTheCacheSize_DropsTheLeastRecentlyUsedOnly()
        {
            await RunWithViewModelAsync(2, async vm =>
            {
                // Arrange - A and B are kept while C is shown
                foreach (var name in new[] { "A", "B", "C", "D" })
                {
                    SetupTree(name, () => Node(name, Node("Dep", Node("Leaf"))));
                }

                foreach (var name in new[] { "A", "B", "C" })
                {
                    await SelectAsync(vm, new DependencyService { Name = name });
                    Find(vm, name + @"\Dep").IsExpanded = true;
                }

                var keptWhileCIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();

                // Act - the return to A makes B the least recently used one, and D then needs a place for A
                await SelectAsync(vm, new DependencyService { Name = "A" });
                var keptWhileAIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();
                await SelectAsync(vm, new DependencyService { Name = "D" });
                var keptWhileDIsShown = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();

                // Assert - the service on screen does not count
                Assert.Equal(new[] { "A", "B" }, keptWhileCIsShown);
                Assert.Equal(new[] { "B", "C" }, keptWhileAIsShown);
                Assert.Equal(new[] { "C", "A" }, keptWhileDIsShown);
                await SelectAsync(vm, new DependencyService { Name = "A" });
                Assert.Equal(new[] { "A", @"A\Dep" }, ExpandedPaths(vm));
                await SelectAsync(vm, new DependencyService { Name = "B" });
                Assert.Equal(new[] { "B" }, ExpandedPaths(vm));
            });
        }

        [Theory]
        [InlineData(true, false)]  // uninstalled while another service was shown
        [InlineData(true, true)]   // uninstalled while it was shown, then refreshed
        [InlineData(false, false)] // lost its last dependency while another service was shown
        [InlineData(false, true)]  // lost its last dependency while it was shown, then refreshed
        public async Task SelectedService_UninstalledOrWithoutDependencies_DropsOnlyItsOwnState(bool uninstalled, bool refresh)
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - Kept and A are both kept while Other is shown
                var tree = Node("A", Node("B", Node("C")));
                SetupTree("A", () => tree);
                SetupTree("Kept", () => Node("Kept", Node("B", Node("C"))));
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, new DependencyService { Name = "Kept" });
                Find(vm, @"Kept\B").IsExpanded = true;
                await SelectAsync(vm, serviceA);
                Find(vm, "A").IsExpanded = false;
                Find(vm, @"A\B").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                var keptBefore = TestReflection.GetField<List<string>>(vm, "_expansionOrder").ToArray();

                // Act
                if (refresh) await SelectAsync(vm, serviceA);
                tree = uninstalled ? null : Node("A");
                if (refresh) await vm.LoadDependencyTreeAsync(null);
                else await SelectAsync(vm, serviceA);
                await SelectAsync(vm, new DependencyService { Name = "Other" });

                // Assert - A starts with the default state when it has dependencies again
                Assert.Equal(new[] { "Kept", "A" }, keptBefore);
                Assert.Equal(new[] { "Kept" }, TestReflection.GetField<List<string>>(vm, "_expansionOrder"));
                tree = Node("A", Node("B", Node("C")));
                await SelectAsync(vm, serviceA);
                Assert.Equal(new[] { "A" }, ExpandedPaths(vm));
                await SelectAsync(vm, new DependencyService { Name = "Kept" });
                Assert.Equal(new[] { "Kept", @"Kept\B" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_LeftBeforeItsTreeIsLoaded_KeepsItsState()
        {
            using (var gate = new ManualResetEventSlim(true))
            {
                await RunWithViewModelAsync(100, async vm =>
                {
                    try
                    {
                        // Arrange
                        SetupTree("A", () =>
                        {
                            gate.Wait(TestTimeouts.CiGenerous);
                            return Node("A", Node("B", Node("C")));
                        });
                        SetupTree("Other", () => Node("Other"));
                        var serviceA = new DependencyService { Name = "A" };
                        await SelectAsync(vm, serviceA);
                        Find(vm, "A").IsExpanded = false;
                        Find(vm, @"A\B").IsExpanded = true;
                        await SelectAsync(vm, new DependencyService { Name = "Other" });

                        // Act - A is selected and left again while its dependencies are still being read
                        gate.Reset();
                        vm.SelectedService = serviceA;
                        var shownWhileLoading = vm.DependencyTree.Count;
                        await SelectAsync(vm, new DependencyService { Name = "Other" });
                        gate.Set();
                        await SelectAsync(vm, serviceA);

                        // Assert
                        Assert.Equal(0, shownWhileLoading);
                        Assert.Equal(new[] { @"A\B" }, ExpandedPaths(vm));
                    }
                    finally
                    {
                        gate.Set();
                    }
                });
            }
        }

        [Theory]
        [InlineData(false)] // the load throws
        [InlineData(true)]  // Windows cannot read the service, which gives an unavailable root
        public async Task SelectedService_LoadFailed_KeepsTheStateForTheNextLoad(bool unavailableRoot)
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange
                var fail = false;
                SetupTree("A", () =>
                {
                    if (!fail) return Node("A", Node("B", Node("C")));
                    if (!unavailableRoot) throw new InvalidOperationException("SCM error");
                    return new ServiceDependencyNode("A", "A", isUnavailable: true);
                });
                SetupTree("Other", () => Node("Other"));
                var serviceA = new DependencyService { Name = "A" };
                await SelectAsync(vm, serviceA);
                Find(vm, @"A\B").IsExpanded = true;
                await SelectAsync(vm, new DependencyService { Name = "Other" });

                // Act - the return to A fails, and so does a refresh; then the user leaves A and comes back
                fail = true;
                await SelectAsync(vm, serviceA);
                await vm.LoadDependencyTreeAsync(null);
                await SelectAsync(vm, new DependencyService { Name = "Other" });
                fail = false;
                await SelectAsync(vm, serviceA);

                // Assert
                Assert.Equal(new[] { "A", @"A\B" }, ExpandedPaths(vm));
            });
        }

        [Fact]
        public async Task SelectedService_ClearedAndSelectedAgainWithANewListItem_RestoresTheExpandedNodes()
        {
            await RunWithViewModelAsync(100, async vm =>
            {
                // Arrange - a service with an expanded node below the root
                SetupTree("A", () => Node("A", Node("B", Node("D")), Node("C")));
                await SelectAsync(vm, new DependencyService { Name = "A" });
                Find(vm, @"A\B").IsExpanded = true;

                // Act - a search clears the list, so nothing is selected before the new item of the same service
                await SelectAsync(vm, null!);
                var treeWithoutSelection = vm.DependencyTree.ToArray();
                var isServiceSelectedWithoutSelection = vm.IsServiceSelected;
                await SelectAsync(vm, new DependencyService { Name = "A" });

                // Assert - nothing is shown in between, and the new item gets the state of the old one
                Assert.Empty(treeWithoutSelection);
                Assert.False(isServiceSelectedWithoutSelection);
                Assert.Equal(new[] { "A", @"A\B" }, ExpandedPaths(vm));
            });
        }

        /// <summary>
        /// Runs a test body on an STA thread with a view model that keeps the expansion state of the given number of services.
        /// </summary>
        /// <param name="maxCachedServices">The value of <see cref="IAppConfiguration.DependenciesMaxCachedServices"/>.</param>
        /// <param name="body">The test body.</param>
        /// <returns>A task that completes when the test body has finished and the view model is disposed.</returns>
        private Task RunWithViewModelAsync(int maxCachedServices, Func<DependenciesViewModel, Task> body)
        {
            _mockAppConfig.Setup(c => c.DependenciesMaxCachedServices).Returns(maxCachedServices);

            return Helper.RunOnSTA(async () =>
            {
                using (new AmbientAppServicesScope(sc => sc.AddSingleton(_mockProcessKiller.Object)))
                using (var viewModel = CreateViewModel())
                {
                    await body(viewModel);
                }
            }, createApp: true);
        }

        /// <summary>
        /// Selects a service and waits until its dependencies are loaded.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        /// <param name="service">The service to select.</param>
        /// <returns>A task that completes when the load has finished.</returns>
        private static async Task SelectAsync(DependenciesViewModel viewModel, DependencyService service)
        {
            viewModel.SelectedService = service;
            await Helper.WaitUntilAsync(
                () => !viewModel.IsBusy,
                TestTimeouts.CiGenerous,
                TimeSpan.FromMilliseconds(20),
                TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Sets the dependencies that the service manager returns for a service.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        /// <param name="createTree">Creates the tree of each load; <see langword="null"/> stands for a service that is not installed.</param>
        private void SetupTree(string serviceName, Func<ServiceDependencyNode?> createTree)
        {
            _mockServiceManager.Setup(m => m.GetDependencies(serviceName, It.IsAny<CancellationToken>())).Returns(() => createTree());
        }

        /// <summary>
        /// Creates a collapsed node.
        /// </summary>
        /// <param name="serviceName">The service name, also used as display name.</param>
        /// <param name="dependencies">The nodes below it.</param>
        /// <returns>The node.</returns>
        private static ServiceDependencyNode Node(string serviceName, params ServiceDependencyNode[] dependencies)
        {
            var node = new ServiceDependencyNode(serviceName, serviceName);
            foreach (var dependency in dependencies)
            {
                node.Dependencies.Add(dependency);
            }

            return node;
        }

        /// <summary>
        /// Finds a node of the tree on screen.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        /// <param name="path">The service names from the root to the node, separated by backslashes.</param>
        /// <returns>The node.</returns>
        private static ServiceDependencyNode Find(DependenciesViewModel viewModel, string path)
        {
            IEnumerable<ServiceDependencyNode> level = viewModel.DependencyTree;
            ServiceDependencyNode? found = null;
            foreach (var name in path.Split('\\'))
            {
                found = Assert.Single(level, node => node.ServiceName == name);
                level = found.Dependencies;
            }

            return found!;
        }

        /// <summary>
        /// Lists the paths of the expanded nodes of the tree on screen, in alphabetical order.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        /// <returns>The paths, with the service names separated by backslashes.</returns>
        private static string[] ExpandedPaths(DependenciesViewModel viewModel)
        {
            IEnumerable<string> Walk(ServiceDependencyNode node, string path)
            {
                var below = node.Dependencies.SelectMany(child => Walk(child, path + @"\" + child.ServiceName));
                return node.IsExpanded ? new[] { path }.Concat(below) : below;
            }

            return viewModel.DependencyTree
                .SelectMany(root => Walk(root, root.ServiceName))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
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
