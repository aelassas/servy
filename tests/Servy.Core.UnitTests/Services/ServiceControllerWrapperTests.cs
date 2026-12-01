using Moq;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System.ComponentModel;
using System.ServiceProcess;

namespace Servy.Core.UnitTests.Services
{
    public class ServiceControllerWrapperTests
    {
        private const string StandardTestService = "LanmanServer";

        #region Lifecycle & Invariant Validation Tests

        [Fact]
        public void ServiceName_ValidState_ReturnsInitializedValue()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper(StandardTestService))
            {
                // Act
                var name = wrapper.ServiceName;

                // Assert
                Assert.Equal(StandardTestService, name);
            }
        }

        [Fact]
        public void InternalConstructor_NullController_ThrowsArgumentNullException()
        {
            // Arrange
            ServiceController? controller = null;

            // Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new ServiceControllerWrapper(controller!));
            Assert.Equal("controller", ex.ParamName);
        }

        [Fact]
        public void InternalConstructor_AdoptsControllerAndReturnsServiceName()
        {
            // Arrange
            using (var inner = new ServiceController(StandardTestService))
            using (var wrapper = new ServiceControllerWrapper(inner))
            {
                // Act
                var name = wrapper.ServiceName;

                // Assert
                Assert.Equal(StandardTestService, name);
            }
        }

        [Fact]
        public void MemberAccess_PostDispose_ThrowsObjectDisposedException()
        {
            // Arrange
            var wrapper = new ServiceControllerWrapper(StandardTestService);
            wrapper.Dispose();

            // Act & Assert
            Assert.Throws<ObjectDisposedException>(() => wrapper.ServiceName);
            Assert.Throws<ObjectDisposedException>(() => wrapper.DisplayName);
            Assert.Throws<ObjectDisposedException>(() => wrapper.Status);
            Assert.Throws<ObjectDisposedException>(() => wrapper.StartType);
            Assert.Throws<ObjectDisposedException>(() => wrapper.GetDependencyNames());
            Assert.Throws<ObjectDisposedException>(() => wrapper.GetDependencies(cancellationToken: TestContext.Current.CancellationToken));
            Assert.Throws<ObjectDisposedException>(() => wrapper.Start());
            Assert.Throws<ObjectDisposedException>(() => wrapper.Stop());
            Assert.Throws<ObjectDisposedException>(() => wrapper.Continue());
            Assert.Throws<ObjectDisposedException>(() => wrapper.Refresh());
            Assert.Throws<ObjectDisposedException>(() => wrapper.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(1)));
        }

        [Fact]
        public void Dispose_CalledTwice_IsIdempotentAndDoesNotThrow()
        {
            // Arrange
            var wrapper = new ServiceControllerWrapper(StandardTestService);

            // Act
            wrapper.Dispose();
            var ex = Record.Exception(() => wrapper.Dispose());

            // Assert: the second call takes the _disposed early-return branch - it neither throws
            // nor undoes the disposed state, which is what makes an explicit Dispose() inside a
            // using block safe.
            Assert.Null(ex);
            Assert.Throws<ObjectDisposedException>(() => wrapper.ServiceName);
        }

        [Fact]
        public void Dispose_FirstInvocation_ReleasesInnerController()
        {
            // Arrange
            var wrapper = new ServiceControllerWrapper(StandardTestService);
            var inner = TestReflection.GetField<ServiceController>(wrapper, "_controller");
            var disposedCount = 0;
            inner.Disposed += (sender, args) => disposedCount++;

            // Act
            wrapper.Dispose();

            // Assert: the wrapper owns the inner ServiceController, so disposing it must release
            // that controller exactly once.
            Assert.Equal(1, disposedCount);
        }

        [Fact]
        public void Dispose_CalledTwice_DoesNotReleaseInnerControllerAgain()
        {
            // Arrange
            var wrapper = new ServiceControllerWrapper(StandardTestService);
            var inner = TestReflection.GetField<ServiceController>(wrapper, "_controller");
            var disposedCount = 0;
            inner.Disposed += (sender, args) => disposedCount++;
            wrapper.Dispose();

            // Act
            wrapper.Dispose();

            // Assert: the _disposed guard takes the early-return branch, so the inner controller's
            // own Dispose() never runs a second time.
            Assert.Equal(1, disposedCount);
        }

        #endregion

        #region Tree Resolution & Dependency Hierarchy Tests

        [Fact]
        public void GetDependencies_ValidHierarchy_BuildsFullDependencyTree()
        {
            // Arrange: ServiceA -> [ServiceB, ServiceC]; ServiceB -> [ServiceD]
            using (var wrapper = new ServiceControllerWrapper("ServiceA"))
            {
                var mockA = CreateMockWrapper("ServiceA", "Service A Display", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B Display", ServiceControllerStatus.Running, new[] { "ServiceD" });
                var mockC = CreateMockWrapper("ServiceC", "Service C Display", ServiceControllerStatus.Stopped, Array.Empty<string>());
                var mockD = CreateMockWrapper("ServiceD", "Service D Display", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "ServiceA", mockA.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceD", mockD.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                Assert.Equal("ServiceA", result.ServiceName);
                Assert.Equal("Service A Display", result.DisplayName);
                Assert.True(result.IsRunning);

                Assert.Equal(2, result.Dependencies.Count);
                Assert.Equal("ServiceB", result.Dependencies[0].ServiceName);
                Assert.Equal("ServiceC", result.Dependencies[1].ServiceName);

                // Nested leaf node verification
                var nodeB = result.Dependencies[0];
                Assert.Single(nodeB.Dependencies);
                Assert.Equal("ServiceD", nodeB.Dependencies[0].ServiceName);
            }
        }

        [Fact]
        public void GetDependencies_UnsortedDisplayNames_SortsChildrenAlphabeticallyByDisplayName()
        {
            // Arrange: Root depends on ServiceZ (Display: "Alpha Service") and ServiceA (Display: "Zulu Service")
            using (var wrapper = new ServiceControllerWrapper("RootService"))
            {
                var mockRoot = CreateMockWrapper("RootService", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceZ", "ServiceA" });
                var mockZ = CreateMockWrapper("ServiceZ", "Alpha Service", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockA = CreateMockWrapper("ServiceA", "Zulu Service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "RootService", mockRoot.Object },
                    { "ServiceZ", mockZ.Object },
                    { "ServiceA", mockA.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert: "Alpha Service" (ServiceZ) must precede "Zulu Service" (ServiceA)
                Assert.Equal(2, result.Dependencies.Count);
                Assert.Equal("Alpha Service", result.Dependencies[0].DisplayName);
                Assert.Equal("ServiceZ", result.Dependencies[0].ServiceName);
                Assert.Equal("Zulu Service", result.Dependencies[1].DisplayName);
                Assert.Equal("ServiceA", result.Dependencies[1].ServiceName);
            }
        }

        [Fact]
        public void GetDependencies_SharedDependency_ResolvesFromCache()
        {
            // Arrange: Root -> [ServiceB, ServiceC]; both depend on ServiceShared (diamond)
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockC = CreateMockWrapper("ServiceC", "Service C", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockShared = CreateMockWrapper("ServiceShared", "Shared Service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceShared", mockShared.Object }
                };

                int sharedFactoryInvocations = 0;

                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "ServiceShared", StringComparison.OrdinalIgnoreCase))
                    {
                        sharedFactoryInvocations++;
                    }
                    return mocks[name];
                };

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert: ServiceShared should be expanded under both ServiceB and ServiceC, constructed only once via memoization, but cloned for independent UI state
                Assert.Equal(2, result.Dependencies.Count);
                var sharedFromB = result.Dependencies[0].Dependencies.Single();
                var sharedFromC = result.Dependencies[1].Dependencies.Single();

                Assert.Equal("ServiceShared", sharedFromB.ServiceName);
                Assert.Equal("ServiceShared", sharedFromC.ServiceName);

                // Memoization proof: SCM factory invoked only once for shared dependency
                Assert.Equal(1, sharedFactoryInvocations);

                // UI state independence: distinct node instances per tree position so IsExpanded does not mirror
                Assert.NotSame(sharedFromB, sharedFromC);

                sharedFromB.IsExpanded = true;
                Assert.False(sharedFromC.IsExpanded);
            }
        }

        [Fact]
        public void GetDependencies_SharedDependencyWithNestedChild_DeepClonesRecursively()
        {
            // Arrange: the same diamond as above, one level deeper - ServiceShared itself depends on
            // ServiceLeaf. The cache hit on ServiceShared therefore clones a node that HAS children,
            // which is the recursive case; in the test above ServiceShared is childless, so the clone
            // loop never runs.
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockC = CreateMockWrapper("ServiceC", "Service C", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockShared = CreateMockWrapper("ServiceShared", "Shared Service", ServiceControllerStatus.Running, new[] { "ServiceLeaf" });
                var mockLeaf = CreateMockWrapper("ServiceLeaf", "Leaf Service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceShared", mockShared.Object },
                    { "ServiceLeaf", mockLeaf.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert
                var sharedFromB = result.Dependencies[0].Dependencies.Single();
                var sharedFromC = result.Dependencies[1].Dependencies.Single();

                var leafFromB = sharedFromB.Dependencies.Single();
                var leafFromC = sharedFromC.Dependencies.Single();
                Assert.Equal("ServiceLeaf", leafFromB.ServiceName);
                Assert.Equal("ServiceLeaf", leafFromC.ServiceName);

                // The recursion is a DEEP clone, not a shallow reference copy: each tree position owns
                // its own leaf, so UI state set on one does not mirror onto the other.
                Assert.NotSame(leafFromB, leafFromC);

                leafFromB.IsExpanded = true;
                Assert.False(leafFromC.IsExpanded);
            }
        }

        [Fact]
        public void GetDependencies_DependencyThatIsNotRunning_IsReportedAsNotRunning()
        {
            // Arrange: one running, one stopped and one paused dependency; the display names fix the order
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceUp", "ServiceDown", "ServicePaused" });
                var mockUp = CreateMockWrapper("ServiceUp", "A Up", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockDown = CreateMockWrapper("ServiceDown", "B Down", ServiceControllerStatus.Stopped, Array.Empty<string>());
                var mockPaused = CreateMockWrapper("ServicePaused", "C Paused", ServiceControllerStatus.Paused, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceUp", mockUp.Object },
                    { "ServiceDown", mockDown.Object },
                    { "ServicePaused", mockPaused.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert
                Assert.Equal(new[] { true, false, false }, result.Dependencies.Select(n => n.IsRunning).ToArray());
            }
        }

        [Fact]
        public void GetDependencies_SharedDependency_CloneKeepsItsDisplayNameItsStateAndItsUnavailableChild()
        {
            // Arrange: Root -> [ServiceB, ServiceC]; both depend on ServiceShared, whose own dependency cannot be resolved
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockC = CreateMockWrapper("ServiceC", "Service C", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockShared = CreateMockWrapper("ServiceShared", "Shared Display", ServiceControllerStatus.Running, new[] { "Missing" });

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceShared", mockShared.Object }
                };

                Func<string, IServiceControllerWrapper> factory = name =>
                    mocks.TryGetValue(name, out var mock)
                        ? mock
                        : throw new InvalidOperationException($"Service {name} was not found on computer '.'.");

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert: the node under ServiceC is the clone of the one built under ServiceB
                var built = result.Dependencies[0].Dependencies.Single();
                var clone = result.Dependencies[1].Dependencies.Single();
                Assert.NotSame(built, clone);
                Assert.Equal("Shared Display", clone.DisplayName);
                Assert.True(clone.IsRunning);

                var missing = Assert.Single(clone.Dependencies);
                Assert.True(missing.IsUnavailable);
                Assert.Equal(string.Format(Strings.Msg_DependencyUnavailable, "Missing"), missing.DisplayName);
            }
        }

        [Fact]
        public void GetDependencies_TokenAlreadyCancelled_ThrowsOperationCanceledException()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("Root"))
            using (var cts = new CancellationTokenSource())
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ChildA" });
                var mockChildA = CreateMockWrapper("ChildA", "Child A", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ChildA", mockChildA.Object }
                };

                cts.Cancel();

                // Act & Assert
                Assert.Throws<OperationCanceledException>(() =>
                    wrapper.GetDependenciesInternal(name => mocks[name], cts.Token));
            }
        }

        [Fact]
        public void GetDependencies_TokenCancelledDuringChildEnumeration_StopsWalking()
        {
            // Arrange: Root has three children; the factory cancels once the first child has been
            // requested, so the walk has to abort on a per-child checkpoint rather than the entry one.
            using (var wrapper = new ServiceControllerWrapper("Root"))
            using (var cts = new CancellationTokenSource())
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ChildA", "ChildB", "ChildC" });
                var mockChildA = CreateMockWrapper("ChildA", "Child A", ServiceControllerStatus.Running, Array.Empty<string>());

                int childrenBuilt = 0;

                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "Root", StringComparison.OrdinalIgnoreCase)) return mockRoot.Object;

                    childrenBuilt++;
                    cts.Cancel();
                    return mockChildA.Object;
                };

                // Act & Assert
                Assert.Throws<OperationCanceledException>(() =>
                    wrapper.GetDependenciesInternal(factory, cts.Token));

                // The second and third children must never be requested.
                Assert.Equal(1, childrenBuilt);
            }
        }

        [Fact]
        public void GetDependencies_TokenCancelledAfterChildEnumeration_StopsBeforeSortedAdd()
        {
            // Arrange: Root has two leaf children; cancellation is raised only once the LAST child has
            // been handed back by the factory, so both children finish building before the token is
            // observed again. The per-child enumeration checkpoint can no longer see it, leaving the
            // post-sort checkpoint that guards Dependencies.Add as the only one able to catch it.
            using (var wrapper = new ServiceControllerWrapper("Root"))
            using (var cts = new CancellationTokenSource())
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ChildA", "ChildB" });
                var mockChildA = CreateMockWrapper("ChildA", "Child A", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockChildB = CreateMockWrapper("ChildB", "Child B", ServiceControllerStatus.Running, Array.Empty<string>());

                int childrenBuilt = 0;

                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "Root", StringComparison.OrdinalIgnoreCase)) return mockRoot.Object;

                    childrenBuilt++;

                    if (string.Equals(name, "ChildA", StringComparison.OrdinalIgnoreCase)) return mockChildA.Object;

                    // ChildB is the last dependency resolved; cancelling as it is handed back lets both
                    // children complete their own (childless) walk before the token is read again.
                    cts.Cancel();
                    return mockChildB.Object;
                };

                // Act & Assert
                Assert.Throws<OperationCanceledException>(() =>
                    wrapper.GetDependenciesInternal(factory, cts.Token));

                // Both children were built, so the abort happened after the enumeration loop, not inside it.
                Assert.Equal(2, childrenBuilt);
            }
        }

        #endregion

        #region Win32Exception & Edge Case Resolution Tests

        [Fact]
        public void GetDependencies_InvalidOperationException_ReturnsUnavailableNode()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                Func<string, IServiceControllerWrapper> factory = name =>
                    throw new InvalidOperationException($"Service {name} was not found on computer '.'.");

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                Assert.Equal("TargetService", result.ServiceName);
                Assert.Equal(string.Format(Strings.Msg_DependencyUnavailable, "TargetService"), result.DisplayName);
                Assert.False(result.IsRunning);
                Assert.False(result.IsCyclic);
                Assert.True(result.IsUnavailable);
            }
        }

        [Fact]
        public void GetDependencies_Win32ExceptionAccessDenied_ReturnsAccessDeniedNode()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                Func<string, IServiceControllerWrapper> factory = name => throw new Win32Exception(5); // ERROR_ACCESS_DENIED

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                Assert.Equal("TargetService", result.ServiceName);
                Assert.Equal(string.Format(Strings.Msg_DependencyAccessDenied, "TargetService"), result.DisplayName);
                Assert.False(result.IsRunning);
                Assert.False(result.IsCyclic);
                Assert.True(result.IsUnavailable);
            }
        }

        [Fact]
        public void GetDependencies_Win32ExceptionOtherError_ReturnsUnavailableNode()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                Func<string, IServiceControllerWrapper> factory = name => throw new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(result);
                Assert.Equal("TargetService", result.ServiceName);
                Assert.Equal(string.Format(Strings.Msg_DependencyUnavailable, "TargetService"), result.DisplayName);
                Assert.False(result.IsRunning);
                Assert.False(result.IsCyclic);
                Assert.True(result.IsUnavailable);
            }
        }

        [Fact]
        public void GetDependencies_FailingChildDependency_DoesNotAbortSiblingDependencies()
        {
            // Arrange: Root -> [ChildGoodA, ChildMissing, ChildGoodB]
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ChildGoodA", "ChildMissing", "ChildGoodB" });
                var mockGoodA = CreateMockWrapper("ChildGoodA", "Alpha Service", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockGoodB = CreateMockWrapper("ChildGoodB", "Zulu Service", ServiceControllerStatus.Running, Array.Empty<string>());

                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "Root", StringComparison.OrdinalIgnoreCase)) return mockRoot.Object;
                    if (string.Equals(name, "ChildGoodA", StringComparison.OrdinalIgnoreCase)) return mockGoodA.Object;
                    if (string.Equals(name, "ChildGoodB", StringComparison.OrdinalIgnoreCase)) return mockGoodB.Object;

                    throw new InvalidOperationException($"Service {name} was not found on computer '.'.");
                };

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert: All 3 children should be resolved, including the unavailable middle dependency
                Assert.NotNull(result);
                Assert.Equal(3, result.Dependencies.Count);

                var childMissingNode = result.Dependencies.Single(n => n.ServiceName == "ChildMissing");
                Assert.Equal(string.Format(Strings.Msg_DependencyUnavailable, "ChildMissing"), childMissingNode.DisplayName);
                Assert.False(childMissingNode.IsRunning);
                Assert.True(childMissingNode.IsUnavailable);

                Assert.Contains(result.Dependencies, n => n.ServiceName == "ChildGoodA");
                Assert.Contains(result.Dependencies, n => n.ServiceName == "ChildGoodB");

                Assert.All(result.Dependencies.Where(n => n.ServiceName != "ChildMissing"),
                    n => Assert.False(n.IsUnavailable));
            }
        }

        [Fact]
        public void GetDependencies_UnavailableChild_SortsByServiceNameNotErrorMessage()
        {
            // Arrange: "Zulu" sorts last by ServiceName, but an unavailable node's DisplayName is
            // the localized "Dependency 'Zulu' is unavailable." sentence, which sorts under 'D'.
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "Alpha", "Zulu", "Mike" });
                var mockAlpha = CreateMockWrapper("Alpha", "Alpha Service", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockMike = CreateMockWrapper("Mike", "Mike Service", ServiceControllerStatus.Running, Array.Empty<string>());

                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "Root", StringComparison.OrdinalIgnoreCase)) return mockRoot.Object;
                    if (string.Equals(name, "Alpha", StringComparison.OrdinalIgnoreCase)) return mockAlpha.Object;
                    if (string.Equals(name, "Mike", StringComparison.OrdinalIgnoreCase)) return mockMike.Object;

                    throw new InvalidOperationException($"Service {name} was not found on computer '.'.");
                };

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert: the unavailable child is ordered by its ServiceName, not by its error sentence
                Assert.Equal(new[] { "Alpha", "Mike", "Zulu" }, result.Dependencies.Select(n => n.ServiceName).ToArray());
                Assert.True(result.Dependencies.Single(n => n.ServiceName == "Zulu").IsUnavailable);
            }
        }

        [Fact]
        public void GetDependencies_CyclicDependency_MarksRevisitedNodeAsCyclic()
        {
            // Arrange: ServiceA -> ServiceB -> ServiceA (Cycle)
            using (var wrapper = new ServiceControllerWrapper("ServiceA"))
            {
                var mockA = CreateMockWrapper("ServiceA", "Service A", ServiceControllerStatus.Running, new[] { "ServiceB" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceA" });

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "ServiceA", mockA.Object },
                    { "ServiceB", mockB.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert: Root ServiceA is not cyclic
                Assert.NotNull(result);
                Assert.Equal("ServiceA", result.ServiceName);
                Assert.False(result.IsCyclic);

                // Intermediate ServiceB is not cyclic
                var nodeB = Assert.Single(result.Dependencies);
                Assert.Equal("ServiceB", nodeB.ServiceName);
                Assert.False(nodeB.IsCyclic);

                // Revisited ServiceA is marked cyclic and recursion stops (empty dependencies)
                var cyclicNodeA = Assert.Single(nodeB.Dependencies);
                Assert.Equal("ServiceA", cyclicNodeA.ServiceName);
                Assert.True(cyclicNodeA.IsCyclic);
                Assert.Empty(cyclicNodeA.Dependencies);
            }
        }

        [Fact]
        public void GetDependencies_SubtreeWithPathDependentCycle_IsNotReusedFromCache()
        {
            // Arrange: Root -> [X, Y]; X -> [S]; S -> [X]; Y -> [S]. X is a cycle only on the path through X,
            // so the S subtree built under X must not be reused from the cache under Y (#2241).
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "X", "Y" });
                var mockX = CreateMockWrapper("X", "Alpha X", ServiceControllerStatus.Running, new[] { "S" });
                var mockY = CreateMockWrapper("Y", "Bravo Y", ServiceControllerStatus.Running, new[] { "S" });
                var mockS = CreateMockWrapper("S", "Shared S", ServiceControllerStatus.Running, new[] { "X" });

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "X", mockX.Object },
                    { "Y", mockY.Object },
                    { "S", mockS.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert: under X, S's child X is the cycle placeholder ("Alpha X" sorts before "Bravo Y")
                var sUnderX = result.Dependencies[0].Dependencies.Single();
                var xUnderSUnderX = sUnderX.Dependencies.Single();
                Assert.True(xUnderSUnderX.IsCyclic);
                Assert.Empty(xUnderSUnderX.Dependencies);

                // Assert: under Y, the same X is NOT a cycle, so it is expanded and the cycle is one level
                // deeper - which only holds while the cycle-free guard keeps that subtree out of the cache
                var sUnderY = result.Dependencies[1].Dependencies.Single();
                var xUnderSUnderY = sUnderY.Dependencies.Single();
                Assert.Equal("X", xUnderSUnderY.ServiceName);
                Assert.False(xUnderSUnderY.IsCyclic);
                var cyclicS = Assert.Single(xUnderSUnderY.Dependencies);
                Assert.Equal("S", cyclicS.ServiceName);
                Assert.True(cyclicS.IsCyclic);
            }
        }

        [Fact]
        public void GetDependencies_ResolvedWrappers_AreEachDisposedOnce()
        {
            // Arrange: Root -> [ServiceB, ServiceC]; both depend on ServiceShared (diamond)
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockC = CreateMockWrapper("ServiceC", "Service C", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockShared = CreateMockWrapper("ServiceShared", "Shared Service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceShared", mockShared.Object }
                };

                // Act
                wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert: every wrapper the walk opened is released, and the cached shared node is not reopened
                mockRoot.Verify(m => m.Dispose(), Times.Once);
                mockB.Verify(m => m.Dispose(), Times.Once);
                mockC.Verify(m => m.Dispose(), Times.Once);
                mockShared.Verify(m => m.Dispose(), Times.Once);
            }
        }

        [Fact]
        public void GetDependencies_WrapperThatFailsAfterCreation_IsStillDisposed()
        {
            // Arrange: the factory hands the wrapper back, then reading its status fails
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                var mockTarget = new Mock<IServiceControllerWrapper>();
                mockTarget.Setup(m => m.Status).Throws(new InvalidOperationException("Service TargetService was not found on computer '.'."));

                // Act
                var result = wrapper.GetDependenciesInternal(_ => mockTarget.Object, TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result.IsUnavailable);
                mockTarget.Verify(m => m.Dispose(), Times.Once);
            }
        }

        [Fact]
        public void GetDependencies_DisplayNamesThatDifferInCase_SortsCaseInsensitively()
        {
            // Arrange: an ordinal sort puts every capital before every lower-case letter,
            // so it would list "Zulu Service" before "alpha service" (#7943)
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceZ", "ServiceA" });
                var mockZ = CreateMockWrapper("ServiceZ", "Zulu Service", ServiceControllerStatus.Running, Array.Empty<string>());
                var mockA = CreateMockWrapper("ServiceA", "alpha service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceZ", mockZ.Object },
                    { "ServiceA", mockA.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert
                Assert.Equal(new[] { "alpha service", "Zulu Service" }, result.Dependencies.Select(n => n.DisplayName).ToArray());
            }
        }

        [Fact]
        public void GetDependencies_CycleNamedInAnotherCase_MarksRevisitedNodeAsCyclic()
        {
            // Arrange: ServiceA -> ServiceB -> servicea. The SCM treats both spellings as one service,
            // so the second visit is a cycle although the strings differ (#7943).
            using (var wrapper = new ServiceControllerWrapper("ServiceA"))
            {
                var mockA = CreateMockWrapper("ServiceA", "Service A", ServiceControllerStatus.Running, new[] { "ServiceB" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "servicea" });

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "ServiceA", mockA.Object },
                    { "ServiceB", mockB.Object }
                };

                // Act
                var result = wrapper.GetDependenciesInternal(name => mocks[name], TestContext.Current.CancellationToken);

                // Assert
                var nodeB = Assert.Single(result.Dependencies);
                var revisited = Assert.Single(nodeB.Dependencies);
                Assert.True(revisited.IsCyclic);
                Assert.Empty(revisited.Dependencies);
            }
        }

        [Fact]
        public void GetDependencies_SharedDependencyNamedInAnotherCase_ResolvesFromCache()
        {
            // Arrange: Root -> [ServiceB, ServiceC]; ServiceB names the shared service "ServiceShared",
            // ServiceC names it "SERVICESHARED" (#7943)
            using (var wrapper = new ServiceControllerWrapper("Root"))
            {
                var mockRoot = CreateMockWrapper("Root", "Root Service", ServiceControllerStatus.Running, new[] { "ServiceB", "ServiceC" });
                var mockB = CreateMockWrapper("ServiceB", "Service B", ServiceControllerStatus.Running, new[] { "ServiceShared" });
                var mockC = CreateMockWrapper("ServiceC", "Service C", ServiceControllerStatus.Running, new[] { "SERVICESHARED" });
                var mockShared = CreateMockWrapper("ServiceShared", "Shared Service", ServiceControllerStatus.Running, Array.Empty<string>());

                var mocks = new Dictionary<string, IServiceControllerWrapper>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Root", mockRoot.Object },
                    { "ServiceB", mockB.Object },
                    { "ServiceC", mockC.Object },
                    { "ServiceShared", mockShared.Object }
                };

                int sharedFactoryInvocations = 0;
                Func<string, IServiceControllerWrapper> factory = name =>
                {
                    if (string.Equals(name, "ServiceShared", StringComparison.OrdinalIgnoreCase))
                    {
                        sharedFactoryInvocations++;
                    }
                    return mocks[name];
                };

                // Act
                var result = wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken);

                // Assert: both parents show the shared service, and it was opened once
                Assert.Equal(2, result.Dependencies.Count);
                Assert.All(result.Dependencies, parent => Assert.Single(parent.Dependencies));
                Assert.Equal(1, sharedFactoryInvocations);
            }
        }

        #endregion

        #region Test Helpers

        private static Mock<IServiceControllerWrapper> CreateMockWrapper(
            string serviceName,
            string displayName,
            ServiceControllerStatus status,
            IEnumerable<string> dependencies)
        {
            var mock = new Mock<IServiceControllerWrapper>();
            mock.Setup(m => m.ServiceName).Returns(serviceName);
            mock.Setup(m => m.DisplayName).Returns(displayName);
            mock.Setup(m => m.Status).Returns(status);
            mock.Setup(m => m.GetDependencyNames()).Returns(dependencies);
            return mock;
        }

        #endregion
    }

    /// <summary>
    /// Covers the diagnostic lines <see cref="ServiceControllerWrapper"/> writes when a dependency cannot be resolved.
    /// Lives in <see cref="LoggerCollection"/> because <see cref="LogCapture"/> swaps process-wide logger state.
    /// </summary>
    [Collection(LoggerCollection.Name)]
    public class ServiceControllerWrapperLoggingTests
    {
        [Fact]
        public void GetDependencies_Win32Exception_LogsAWarningThatNamesTheServiceAndCarriesTheException()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                Func<string, IServiceControllerWrapper> factory = name => throw new Win32Exception(Errors.ERROR_SERVICE_DOES_NOT_EXIST, "native failure text");

                // Act
                var (result, log) = LogCapture.Run(() => wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken));

                // Assert: the node only says "unavailable", so this line is the only place the native error survives
                Assert.True(result.IsUnavailable);
                Assert.Contains("[WARN] | Win32 error resolving dependency 'TargetService'.", log);
                Assert.Contains("Win32Exception: native failure text", log);
            }
        }

        [Fact]
        public void GetDependencies_InvalidOperationException_LogsTheReasonAtDebugOnly()
        {
            // Arrange
            using (var wrapper = new ServiceControllerWrapper("TargetService"))
            {
                Func<string, IServiceControllerWrapper> factory = name =>
                    throw new InvalidOperationException("Service TargetService was not found on computer '.'.");

                // Act
                var debugLog = LogCapture.Run(() => { wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken); }, LogLevel.Debug);
                var infoLog = LogCapture.Run(() => { wrapper.GetDependenciesInternal(factory, TestContext.Current.CancellationToken); });

                // Assert: a missing dependency is an expected state, so it is recorded at DEBUG and stays out of a default log
                Assert.Contains("[DEBUG] | Dependency 'TargetService' unavailable: Service TargetService was not found on computer '.'.", debugLog);
                Assert.DoesNotContain("Dependency 'TargetService' unavailable", infoLog);
            }
        }
    }
}
