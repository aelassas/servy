using Servy.Core.Config;
using Servy.Core.Helpers;
using Servy.Core.Native;
using Servy.Core.ProcessManagement;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Xunit;

namespace Servy.Core.UnitTests.Helpers
{
    /// <summary>
    /// Unit tests for the ProcessKiller utility (input validation, the critical-process safelist, and mocked process tree operations).
    /// Integration tests that spawn real processes live in ProcessKillerIntegrationTests.
    /// </summary>
    public class ProcessKillerTests
    {
        private readonly IProcessKiller _processKiller;

        public ProcessKillerTests()
        {
            _processKiller = new ProcessKiller();
        }

        #region Unit Tests (Validation & Logic)

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void KillProcessTreeAndParents_InvalidInput_ReturnsFalse(string name)
        {
            // Arrange & Act
            var result = _processKiller.KillProcessTreeAndParents(name);

            // Assert
            Assert.False(result);
        }

        /// <summary>
        /// Supplies every entry of the ProcessKiller safelist, so the coverage of the guard cannot drift from the list it guards.
        /// </summary>
        /// <returns>One theory row per entry of the CriticalSystemProcesses safelist.</returns>
        public static TheoryData<string> AllCriticalProcessNames()
        {
            // GetFieldStatic throws when the field is renamed or removed, so the theory can never
            // degrade silently into an empty (and therefore vacuously green) data set.
            var safelist = TestReflection.GetFieldStatic<HashSet<string>>(
                typeof(ProcessKiller), "CriticalSystemProcesses");

            var data = new TheoryData<string>();
            foreach (var name in safelist)
            {
                data.Add(name);
            }

            return data;
        }

        /// <summary>
        /// Verifies that attempting to terminate a critical Windows system process by name is actively blocked by the internal guardrails.
        /// </summary>
        /// <param name="protectedName">The name of the critical system process, taken from the safelist itself.</param>
        [Theory]
        [MemberData(nameof(AllCriticalProcessNames))]
        public void KillProcessTreeAndParents_ProtectedProcessName_ReturnsFalse(string protectedName)
        {
            // Arrange & Act
            // Every entry must be refused with and without the .exe suffix the guard normalizes away,
            // whether or not the process happens to be running on this host.
            var result = _processKiller.KillProcessTreeAndParents(protectedName, killParents: true);
            var resultWithExtension = _processKiller.KillProcessTreeAndParents(protectedName + ".exe", killParents: true);

            // Assert
            // Names on the CriticalSystemProcesses safelist are never killed
            Assert.False(result);
            Assert.False(resultWithExtension);
        }

        /// <summary>
        /// Verifies that providing an invalid or non-positive process identifier results in a safe bypass returning false.
        /// </summary>
        /// <param name="invalidPid">The numerical identifier simulating an invalid process ID.</param>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-999)]
        public void KillProcessTreeAndParents_InvalidPid_ReturnsFalse(int invalidPid)
        {
            // Arrange & Act
            var result = _processKiller.KillProcessTreeAndParents(invalidPid, killParents: true);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void KillProcessTreeAndParents_ProcessNotFound_ReturnsTrue()
        {
            // Arrange & Act
            var result = _processKiller.KillProcessTreeAndParents("NonExistentProcess_Unique_999");

            // Assert
            Assert.True(result);
        }

        [Theory]
        [InlineData("app.exe", "app")]
        [InlineData("APP.EXE", "APP")]
        [InlineData("App.Exe", "App")]
        [InlineData("app", "app")]
        public void StripExe_ShouldNormalizeExtensionsCaseInsensitively(string input, string expected)
        {
            // Arrange & Act
            // Invoke the private 'StripExe' static method directly using the TestReflection engine.
            // This bypasses live process-table dependencies and targets the text manipulation algorithm directly.
            string actual = TestReflection.InvokeNonPublicStatic(typeof(ProcessKiller), "StripExe", input) as string;

            // Assert
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void KillProcessesUsingFile_InvalidInput_ReturnsFalse(string path)
        {
            // Arrange, Act & Assert
            Assert.False(_processKiller.KillProcessesUsingFile(path));
        }

        [Fact]
        public void KillProcessesUsingFile_MissingFile_ReturnsTrue()
        {
            // Arrange
            string fakePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".txt");

            // Act
            var result = _processKiller.KillProcessesUsingFile(fakePath);

            // Assert
            // Missing target file means nothing to kill: the method logs at Info and reports success.
            Assert.True(result);
        }

        #endregion

        #region Mock Process Accessor Tests

        private sealed class FakeSystemProcess : ISystemProcess
        {
            private DateTime _startTime = DateTime.UtcNow;

            public int Id { get; set; }
            public string ProcessName { get; set; } = string.Empty;
            public string ExecutablePath { get; set; }
            public DateTime StartTime
            {
                get => StartTimeThunk != null ? StartTimeThunk() : _startTime;
                set => _startTime = value;
            }
            public bool HasExited { get; set; }
            public Func<DateTime> StartTimeThunk { get; set; }
            public bool Killed { get; private set; }

            /// <summary>
            /// Gets or sets the value <see cref="WaitForExit(int)"/> returns, so a test can drive the
            /// "did not exit within the safety window" arms without waiting for a real timeout.
            /// </summary>
            public bool WaitForExitResult { get; set; } = true;

            /// <summary>
            /// Gets or sets the exception <see cref="Kill"/> throws, so a test can drive the
            /// already-exited and access-denied arms of the kill loops.
            /// </summary>
            public Exception KillException { get; set; }

            public void Kill()
            {
                if (KillException != null) throw KillException;
                Killed = true;
            }

            public bool WaitForExit(int milliseconds) => WaitForExitResult;
            public void Dispose() { }
        }

        private sealed class FakeSystemProcessAccessor : ISystemProcessAccessor
        {
            public Dictionary<int, FakeSystemProcess> Processes { get; } = new Dictionary<int, FakeSystemProcess>();
            public Dictionary<int, ProcessInfoNode> Snapshot { get; set; } = new Dictionary<int, ProcessInfoNode>();
            public Dictionary<int, List<int>> ByParent { get; set; } = new Dictionary<int, List<int>>();
            public int CurrentPid { get; set; } = 9999;

            /// <summary>
            /// Gets or sets the start time <see cref="GetCurrentProcess"/> reports, so a test can place the current
            /// process at a known point of the ancestor chain. When <see langword="null"/> the process starts "now".
            /// </summary>
            public DateTime? CurrentStartTime { get; set; }

            /// <summary>
            /// Gets or sets the exception <see cref="BuildSnapshotAndChildMap"/> throws, so a test can
            /// drive the entry points' Win32Exception and catch-all arms.
            /// </summary>
            public Exception SnapshotException { get; set; }

            /// <summary>
            /// Gets the per-PID exceptions <see cref="GetProcessById(int)"/> throws, so a test can make a
            /// single snapshot match exit between the snapshot and the handle open.
            /// </summary>
            public Dictionary<int, Exception> GetProcessByIdErrors { get; } = new Dictionary<int, Exception>();

            public ISystemProcess GetProcessById(int pid)
            {
                if (GetProcessByIdErrors.TryGetValue(pid, out var error)) throw error;
                if (Processes.TryGetValue(pid, out var proc)) return proc;
                throw new ArgumentException($"Process {pid} not found.");
            }

            public ISystemProcess GetCurrentProcess()
            {
                var current = new FakeSystemProcess { Id = CurrentPid, ProcessName = "TestSelf" };
                if (CurrentStartTime.HasValue) current.StartTime = CurrentStartTime.Value;
                return current;
            }

            public (Dictionary<int, ProcessInfoNode> Snapshot, Dictionary<int, List<int>> ByParent) BuildSnapshotAndChildMap()
            {
                if (SnapshotException != null) throw SnapshotException;
                return (Snapshot, ByParent);
            }
        }

        [Fact]
        public void KillProcessTreeAndParents_ByPid_ProcessNotFound_ReturnsTrue()
        {
            // Arrange
            // No process is registered, so the accessor throws ArgumentException for any PID.
            var accessor = new FakeSystemProcessAccessor();
            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(12345, killParents: true);

            // Assert
            Assert.True(result, "A PID absent from the process table reports success (nothing left to kill), matching the by-name overload's contract for a missing target.");
        }

        /// <summary>
        /// Verifies that a target which exits between the snapshot and the handle open is reported as
        /// "nothing left to kill" by the by-PID overload too, for the InvalidOperationException form of
        /// that race (the #5514 fix), not only for the ArgumentException form.
        /// </summary>
        [Fact]
        public void KillProcessTreeAndParents_ByPid_TargetExitsBeforeHandleOpens_ReturnsTrue()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            accessor.GetProcessByIdErrors[12345] = new InvalidOperationException("exited");
            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(12345, killParents: true);

            // Assert
            Assert.True(result, "A target that exits before its handle opens is not a failure, whichever exception reports it.");
        }

        [Fact]
        public void KillProcessTreeAndParents_ByName_TargetFoundInSnapshot_KillsMatchedProcess()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var target = new FakeSystemProcess
            {
                Id = 300,
                ProcessName = "myworker",
                ExecutablePath = @"C:\Apps\myworker.exe",
                StartTime = now
            };

            accessor.Processes[300] = target;
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };
            accessor.ByParent[300] = new List<int>();

            var killer = new ProcessKiller(accessor);

            // Act
            // The snapshot name carries the .exe suffix the request does not, which is what StripExe normalizes away.
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(target.Killed, "A live process matching the requested name in the snapshot must be found and killed.");
        }

        [Fact]
        public void KillProcessTreeAndParents_ByName_KillParents_KillsMatchedProcessAndItsParent()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var target = new FakeSystemProcess
            {
                Id = 300,
                ProcessName = "myworker",
                ExecutablePath = @"C:\Apps\myworker.exe",
                StartTime = now
            };
            // Started before the target, so the PID-reuse guard accepts it as the genuine parent.
            var supervisor = new FakeSystemProcess
            {
                Id = 400,
                ProcessName = "supervisor",
                ExecutablePath = @"C:\Apps\supervisor.exe",
                StartTime = now.AddMinutes(-5)
            };

            accessor.Processes[300] = target;
            accessor.Processes[400] = supervisor;

            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 400, Name = "myworker.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 1, Name = "supervisor.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: true);

            // Assert
            Assert.True(result);
            Assert.True(target.Killed, "The matched target must be killed by the tree walk.");
            Assert.True(supervisor.Killed, "With killParents requested, the matched target's parent must be walked and killed too.");
        }

        [Fact]
        public void KillProcessTreeAndParents_AncestorWalkHitsRecycledPid_DoesNotProtectGenuineParent()
        {
            // Arrange
            // Chain above the current process: 9999 -> 600 (genuine ancestor) -> 500 (a PID recycled by a process
            // that started after its "child") -> 400 (the target's genuine parent). 400 only reaches the protected
            // set through the recycled 500, so it must stay killable.
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;
            accessor.CurrentStartTime = now.AddMinutes(-10);

            var target = new FakeSystemProcess { Id = 300, ProcessName = "myworker", ExecutablePath = @"C:\Apps\myworker.exe", StartTime = now.AddMinutes(-1) };
            var supervisor = new FakeSystemProcess { Id = 400, ProcessName = "supervisor", ExecutablePath = @"C:\Apps\supervisor.exe", StartTime = now.AddMinutes(-5) };
            var recycled = new FakeSystemProcess { Id = 500, ProcessName = "recycled", ExecutablePath = @"C:\Apps\recycled.exe", StartTime = now };
            var ancestor = new FakeSystemProcess { Id = 600, ProcessName = "ancestor", ExecutablePath = @"C:\Apps\ancestor.exe", StartTime = now.AddMinutes(-20) };

            accessor.Processes[300] = target;
            accessor.Processes[400] = supervisor;
            accessor.Processes[500] = recycled;
            accessor.Processes[600] = ancestor;

            accessor.Snapshot[9999] = new ProcessInfoNode { ParentId = 600, Name = "TestSelf.exe" };
            accessor.Snapshot[600] = new ProcessInfoNode { ParentId = 500, Name = "ancestor.exe" };
            accessor.Snapshot[500] = new ProcessInfoNode { ParentId = 400, Name = "recycled.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 1, Name = "supervisor.exe" };
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 400, Name = "myworker.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: true);

            // Assert
            Assert.True(result);
            Assert.True(target.Killed, "The matched target must be killed by the tree walk.");
            Assert.True(supervisor.Killed, "A parent reachable only through a recycled PID must not be protected as an ancestor.");
        }

        [Fact]
        public void KillProcessTreeAndParents_AncestorWalkWithGenuineChain_StillProtectsAncestors()
        {
            // Arrange
            // Same shape, but every link started before its child: 400 really is an ancestor of the current process
            // and must stay protected.
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;
            accessor.CurrentStartTime = now.AddMinutes(-1);

            var target = new FakeSystemProcess { Id = 300, ProcessName = "myworker", ExecutablePath = @"C:\Apps\myworker.exe", StartTime = now };
            var supervisor = new FakeSystemProcess { Id = 400, ProcessName = "supervisor", ExecutablePath = @"C:\Apps\supervisor.exe", StartTime = now.AddMinutes(-5) };

            accessor.Processes[300] = target;
            accessor.Processes[400] = supervisor;

            accessor.Snapshot[9999] = new ProcessInfoNode { ParentId = 400, Name = "TestSelf.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 1, Name = "supervisor.exe" };
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 400, Name = "myworker.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: true);

            // Assert
            Assert.True(result);
            Assert.True(target.Killed, "The matched target must be killed by the tree walk.");
            Assert.False(supervisor.Killed, "A genuine ancestor of the current process must stay protected.");
        }

        [Fact]
        public void KillParentProcesses_Win32ExceptionOnStartTime_FailsClosedAndAbortsWalk()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var parent = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "parent",
                StartTimeThunk = () => throw new Win32Exception(5, "Access Denied")
            };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.False(parent.Killed, "Parent should not be killed when StartTime raises Win32Exception (fail closed).");
        }

        [Fact]
        public void KillParentProcesses_PidReusedChildStartedBeforeParent_AbortsParentWalk()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now.AddMinutes(-5) };
            // Parent started after child (recycled PID)
            var parent = new FakeSystemProcess { Id = 200, ProcessName = "parent", StartTime = now };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.False(parent.Killed, "Recycled parent PID should abort walk without killing parent.");
        }

        [Fact]
        public void WalkAndKillChildren_CycleInSnapshot_SkipsCycleAndPreventsInfiniteRecursion()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            // Both processes share a start time so the PID-reuse tolerance window is satisfied in
            // BOTH directions of the cycle. With asymmetric start times the temporal guard halts the
            // walk on the way back up and the visited-set cycle guard is never reached.
            var parent = new FakeSystemProcess { Id = 100, ProcessName = "parent", StartTime = now };
            var child = new FakeSystemProcess { Id = 200, ProcessName = "child", StartTime = now };

            accessor.Processes[100] = parent;
            accessor.Processes[200] = child;

            // Cyclic map: 100 -> [200], 200 -> [100]
            accessor.ByParent[100] = new List<int> { 200 };
            accessor.ByParent[200] = new List<int> { 100 };

            var killer = new ProcessKiller(accessor);

            // Act & Assert
            // Must complete cleanly without StackOverflowException
            var exception = Record.Exception(() => killer.KillChildren(100));
            Assert.Null(exception);
            Assert.True(child.Killed, "Child process should be killed while walking down the cycle.");
            // The walk re-enters PID 100 as a child of PID 200 and kills it there; the recursion is
            // then stopped by the visited-set guard on the second encounter with PID 200. Without
            // that guard this arrangement recurses forever.
            Assert.True(parent.Killed, "Walk should re-enter the cycle and kill PID 100 as a child of PID 200.");
        }

        [Fact]
        public void WalkAndKillChildren_SpoofedCriticalProcessNameInNonSystemDirectory_KillsSpoofedDescendant()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var parent = new FakeSystemProcess { Id = 100, ProcessName = "wrapped_service", StartTime = now.AddMinutes(-10) };
            // Descendant spoofing critical system process name from non-system location
            var spoofedChild = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "svchost.exe",
                ExecutablePath = @"C:\Users\Public\svchost.exe",
                StartTime = now.AddMinutes(-5)
            };

            accessor.Processes[100] = parent;
            accessor.Processes[200] = spoofedChild;

            accessor.ByParent[100] = new List<int> { 200 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.True(spoofedChild.Killed, "A process spoofing a critical system name from a non-system path must be killed.");
        }

        [Fact]
        public void WalkAndKillChildren_SpoofedCriticalProcessNameWithNullExecutablePath_KillsSpoofedDescendant()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var parent = new FakeSystemProcess { Id = 100, ProcessName = "wrapped_service", StartTime = now.AddMinutes(-10) };
            // Descendant spoofing critical system process name whose executable path cannot be read
            var spoofedChild = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "svchost.exe",
                ExecutablePath = string.Empty, // Simulates MainModule returning null on access denied
                StartTime = now.AddMinutes(-5)
            };

            accessor.Processes[100] = parent;
            accessor.Processes[200] = spoofedChild;

            accessor.ByParent[100] = new List<int> { 200 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.True(spoofedChild.Killed, "A process with a critical system name but unreadable executable path must fail closed and be killed.");
        }

        [Fact]
        public void WalkAndKillChildren_LegitimateCriticalProcessInSystem32_ProtectsLegitimateSystemProcess()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var parent = new FakeSystemProcess { Id = 100, ProcessName = "wrapped_service", StartTime = now.AddMinutes(-10) };
            // Legitimate system process executing from System32
            var systemChild = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "svchost.exe",
                ExecutablePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "svchost.exe"),
                StartTime = now.AddMinutes(-5)
            };

            accessor.Processes[100] = parent;
            accessor.Processes[200] = systemChild;

            accessor.ByParent[100] = new List<int> { 200 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.False(systemChild.Killed, "A legitimate critical system process executing from System32 must be protected.");
        }

        /// <summary>
        /// Verifies that a parent still listed in the snapshot but no longer openable ends the upward
        /// walk, rather than skipping over the dead link and killing the grandparent.
        /// </summary>
        /// <param name="invalidOperation">True to make the parent's handle open fail with InvalidOperationException, false for ArgumentException.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void KillParentProcesses_ParentVanishedAfterSnapshot_AbortsWalkBeforeGrandparent(bool invalidOperation)
        {
            // Arrange
            // PID 200 is registered in the snapshot only, so GetProcessById throws ArgumentException for it
            // unless the InvalidOperationException form of the race is registered below.
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var grandparent = new FakeSystemProcess { Id = 300, ProcessName = "gp", StartTime = now.AddMinutes(-10) };

            accessor.Processes[100] = child;
            accessor.Processes[300] = grandparent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 300, Name = "parent" };
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 1, Name = "gp" };

            if (invalidOperation)
            {
                accessor.GetProcessByIdErrors[200] = new InvalidOperationException("exited");
            }

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.True(child.Killed, "The tree kill still runs after the parent walk aborts.");
            Assert.False(grandparent.Killed, "A vanished parent ends the upward walk; it must not skip to the grandparent.");
        }

        /// <summary>
        /// Verifies that a legitimate critical system process found as a parent stops the upward walk
        /// instead of being terminated.
        /// </summary>
        [Fact]
        public void KillParentProcesses_ParentIsCriticalSystemProcess_IsNotKilled()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var parent = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "services",
                ExecutablePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "services.exe"),
                StartTime = now.AddMinutes(-10)
            };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "services.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.False(parent.Killed, "A protected parent stops the upward walk.");
        }

        /// <summary>
        /// Verifies that an unreadable start time on the walk's starting child fails the PID-reuse guard
        /// closed, while SafeStartTime still lets the target's own tree kill run.
        /// </summary>
        [Fact]
        public void KillParentProcesses_ChildStartTimeUnreadable_AbortsWalkButStillKillsTarget()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess
            {
                Id = 100,
                ProcessName = "child",
                StartTimeThunk = () => throw new Win32Exception(5, "Access Denied")
            };
            var parent = new FakeSystemProcess { Id = 200, ProcessName = "parent", StartTime = now.AddMinutes(-10) };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.False(parent.Killed, "Without the child start time the PID-reuse check cannot run, so the walk fails closed.");
            Assert.True(child.Killed, "SafeStartTime keeps the unreadable start time from skipping the tree kill.");
        }

        /// <summary>
        /// Verifies that a cycle in the snapshot parent chain is stopped by the visited set rather than
        /// recursing until the stack is exhausted.
        /// </summary>
        [Fact]
        public void KillParentProcesses_ParentCycleInSnapshot_TerminatesAndKillsParent()
        {
            // Arrange
            // 100 -> 200 -> 100. Equal start times satisfy the PID-reuse tolerance in both directions,
            // so only the visited set can stop the recursion.
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var parent = new FakeSystemProcess { Id = 200, ProcessName = "parent", StartTime = now };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 100, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result);
            Assert.True(parent.Killed, "The walk kills the parent once and the cycle guard ends the recursion.");
        }

        /// <summary>
        /// Verifies that a parent which times out or refuses to die is logged rather than escalated, and
        /// that the target's own tree kill still runs.
        /// </summary>
        /// <param name="failure">Which failure the parent simulates: a wait timeout, an already-exited kill, or an access-denied kill.</param>
        [Theory]
        [InlineData("timeout")]
        [InlineData("exited")]
        [InlineData("other")]
        public void KillParentProcesses_ParentKillFailsOrTimesOut_StillKillsTarget(string failure)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var parent = new FakeSystemProcess { Id = 200, ProcessName = "parent", StartTime = now.AddMinutes(-10) };

            switch (failure)
            {
                case "timeout": parent.WaitForExitResult = false; break;
                case "exited": parent.KillException = new InvalidOperationException("exited"); break;
                case "other": parent.KillException = new Win32Exception(5, "Access Denied"); break;
                default: throw new ArgumentOutOfRangeException(nameof(failure));
            }

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;

            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.True(result, "A parent that cannot be killed is logged, not escalated.");
            Assert.True(child.Killed, "A failed parent kill must not abort the target's own tree kill.");
        }

        /// <summary>
        /// Verifies that a name whose only snapshot match is a protected PID is reported as a refusal
        /// rather than as "nothing to kill".
        /// </summary>
        [Fact]
        public void KillProcessTreeAndParents_ByName_OnlyMatchIsTheCurrentProcess_RefusesAndReturnsFalse()
        {
            // Arrange
            // The fake's own PID is always in protectedPids, so giving it the requested name makes the
            // only match a protected one.
            var accessor = new FakeSystemProcessAccessor();
            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: false);

            // Assert
            Assert.False(result, "A name whose only match is protected is a refusal, not 'nothing to kill'.");
        }

        /// <summary>
        /// Verifies that a protected match is skipped while the unprotected matches of the same name are
        /// still killed.
        /// </summary>
        [Fact]
        public void KillProcessTreeAndParents_ByName_ProtectedAndUnprotectedMatch_KillsOnlyTheUnprotectedOne()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var other = new FakeSystemProcess { Id = 300, ProcessName = "myworker", StartTime = DateTime.UtcNow };

            accessor.Processes[300] = other;
            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(other.Killed, "A protected match must not suppress the kill of the unprotected ones.");
        }

        /// <summary>
        /// Verifies that a matched PID which exits between the snapshot and the handle open is dropped
        /// without stopping the kill of the remaining matches.
        /// </summary>
        /// <param name="invalidOperation">True to make the handle open fail with InvalidOperationException, false for ArgumentException.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void KillProcessTreeAndParents_ByName_MatchExitsBeforeHandleOpens_KillsTheRemainingMatch(bool invalidOperation)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var survivor = new FakeSystemProcess { Id = 301, ProcessName = "myworker", StartTime = DateTime.UtcNow };

            accessor.Processes[301] = survivor;
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };
            accessor.Snapshot[301] = new ProcessInfoNode { ParentId = 1, Name = "myworker.exe" };
            accessor.GetProcessByIdErrors[300] = invalidOperation
                ? new InvalidOperationException("exited")
                : (Exception)new ArgumentException("not running");

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents("myworker", killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(survivor.Killed, "One match exiting early must not stop the kill of the others.");
        }

        /// <summary>
        /// Verifies that both entry points report a failed process-table snapshot as an error rather than
        /// as a successful no-op.
        /// </summary>
        /// <param name="byName">True to exercise the by-name overload, false for the by-PID overload.</param>
        /// <param name="win32">True to make the snapshot fail with Win32Exception, false with InvalidOperationException.</param>
        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void KillProcessTreeAndParents_SnapshotThrows_ReturnsFalse(bool byName, bool win32)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor
            {
                SnapshotException = win32
                    ? new Win32Exception(5, "Access Denied")
                    : (Exception)new InvalidOperationException("snapshot failed")
            };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = byName
                ? killer.KillProcessTreeAndParents("myworker", killParents: true)
                : killer.KillProcessTreeAndParents(300, killParents: true);

            // Assert
            Assert.False(result, "A failed snapshot is an error, not a successful no-op.");
        }

        /// <summary>
        /// Verifies that a parent which has already exited leaves the children undatable, so the
        /// PID-reuse guard refuses them rather than killing blind.
        /// </summary>
        [Fact]
        public void KillChildren_ParentAlreadyExited_SkipsChildrenItCannotDate()
        {
            // Arrange
            // PID 100 is in the maps only: GetProcessById throws, so parentStartTime stays MinValue.
            var accessor = new FakeSystemProcessAccessor();
            var child = new FakeSystemProcess { Id = 101, ProcessName = "child", StartTime = DateTime.UtcNow };

            accessor.Processes[101] = child;
            accessor.Snapshot[101] = new ProcessInfoNode { ParentId = 100, Name = "child" };
            accessor.ByParent[100] = new List<int> { 101 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.False(child.Killed, "Without the parent start time the child cannot be told apart from a recycled PID.");
        }

        /// <summary>
        /// Verifies that the downward walk leaves a listed child alone when that child is an ancestor of the
        /// current process (the #1639 fix), while an ordinary sibling is still killed.
        /// </summary>
        [Fact]
        public void KillChildren_ChildIsAnAncestorOfTheCurrentProcess_IsNotKilled()
        {
            // Arrange
            // 100 -> [400, 401], and 400 is also the parent of the current process (9999).
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;
            accessor.CurrentStartTime = now;

            var parent = new FakeSystemProcess { Id = 100, ProcessName = "launcher", StartTime = now.AddMinutes(-10) };
            var host = new FakeSystemProcess { Id = 400, ProcessName = "host", ExecutablePath = @"C:\Apps\host.exe", StartTime = now.AddMinutes(-5) };
            var sibling = new FakeSystemProcess { Id = 401, ProcessName = "sibling", ExecutablePath = @"C:\Apps\sibling.exe", StartTime = now.AddMinutes(-5) };

            accessor.Processes[100] = parent;
            accessor.Processes[400] = host;
            accessor.Processes[401] = sibling;

            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 400, Name = "TestSelf.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 100, Name = "host.exe" };
            accessor.ByParent[100] = new List<int> { 400, 401 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.False(host.Killed, "A descendant that is an ancestor of the current process must stay protected.");
            Assert.True(sibling.Killed, "The walk still kills the unprotected sibling.");
        }

        /// <summary>
        /// Verifies that a listed child which started before its parent is treated as a recycled PID and
        /// left alone, while the root is still killed.
        /// </summary>
        [Fact]
        public void KillProcessTree_ChildStartedBeforeParent_IsTreatedAsRecycledAndSkipped()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var root = new FakeSystemProcess { Id = 100, ProcessName = "root", StartTime = now };
            var recycled = new FakeSystemProcess { Id = 101, ProcessName = "unrelated", StartTime = now.AddMinutes(-5) };

            accessor.Processes[100] = root;
            accessor.Processes[101] = recycled;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 1, Name = "root" };
            accessor.ByParent[100] = new List<int> { 101 };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(root.Killed);
            Assert.False(recycled.Killed, "A 'child' older than its parent inherited the PID and is not a descendant.");
        }

        /// <summary>
        /// Verifies that an unreadable root start time degrades the tree kill to best-effort: the root is
        /// still killed, and the descendants that can no longer be dated against it are refused.
        /// </summary>
        [Fact]
        public void KillProcessTree_RootStartTimeUnreadable_KillsRootButNotChildren()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();

            var root = new FakeSystemProcess
            {
                Id = 100,
                ProcessName = "root",
                StartTimeThunk = () => throw new Win32Exception(5, "Access Denied")
            };
            var child = new FakeSystemProcess { Id = 101, ProcessName = "child", StartTime = DateTime.UtcNow };

            accessor.Processes[100] = root;
            accessor.Processes[101] = child;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 1, Name = "root" };
            accessor.ByParent[100] = new List<int> { 101 };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(root.Killed, "An unreadable root start time degrades to best-effort; the root itself is still killed.");
            Assert.False(child.Killed, "The children cannot be dated against a MinValue root, so the walk refuses them.");
        }

        /// <summary>
        /// Verifies that one descendant which times out or refuses to die does not stop the walk over its
        /// siblings or the kill of the root.
        /// </summary>
        /// <param name="failure">Which failure the first child simulates: a wait timeout, an already-gone kill, an already-exited kill, or an access-denied kill.</param>
        [Theory]
        [InlineData("timeout")]
        [InlineData("gone")]
        [InlineData("exited")]
        [InlineData("other")]
        public void WalkAndKillChildren_OneChildFailsToDie_StillKillsItsSiblingAndTheRoot(string failure)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var root = new FakeSystemProcess { Id = 100, ProcessName = "root", StartTime = now.AddMinutes(-1) };
            var failing = new FakeSystemProcess { Id = 101, ProcessName = "failing", StartTime = now };
            var sibling = new FakeSystemProcess { Id = 102, ProcessName = "sibling", StartTime = now };

            switch (failure)
            {
                case "timeout": failing.WaitForExitResult = false; break;
                case "gone": failing.KillException = new ArgumentException("gone"); break;
                case "exited": failing.KillException = new InvalidOperationException("exited"); break;
                case "other": failing.KillException = new Win32Exception(5, "Access Denied"); break;
                default: throw new ArgumentOutOfRangeException(nameof(failure));
            }

            accessor.Processes[100] = root;
            accessor.Processes[101] = failing;
            accessor.Processes[102] = sibling;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 1, Name = "root" };
            accessor.ByParent[100] = new List<int> { 101, 102 };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(100, killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(sibling.Killed, "One child failing must not stop the walk over its siblings.");
            Assert.True(root.Killed, "One child failing must not stop the kill of the root.");
        }

        /// <summary>
        /// Verifies that a root which times out or cannot be killed is logged and reported as handled,
        /// rather than surfacing as an exception to the caller.
        /// </summary>
        /// <param name="throws">True to make the root's Kill throw, false to make its wait time out.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void KillProcessTree_RootKillFailsOrTimesOut_IsLoggedNotThrown(bool throws)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var root = new FakeSystemProcess { Id = 100, ProcessName = "root", StartTime = DateTime.UtcNow };

            if (throws)
            {
                root.KillException = new Win32Exception(5, "Access Denied");
            }
            else
            {
                root.WaitForExitResult = false;
            }

            accessor.Processes[100] = root;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 1, Name = "root" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = false;
            var ex = Record.Exception(() => result = killer.KillProcessTreeAndParents(100, killParents: false));

            // Assert
            Assert.Null(ex);
            Assert.True(result, "A root that cannot be killed is logged inside the tree walk, so the call still reports success.");
        }

        /// <summary>
        /// Pins the PID-reuse tolerance of the downward walk: a child that started up to <see cref="AppConfig.PidReuseToleranceSeconds"/>
        /// before its parent is scheduling jitter and is still killed, one that started further back is a recycled PID.
        /// </summary>
        [Theory]
        [InlineData(-1, true)]  // inside the tolerance: scheduling jitter, still a child
        [InlineData(1, false)]  // outside the tolerance: a recycled PID
        public void KillProcessTree_ChildOlderThanItsParent_IsDecidedAtThePidReuseTolerance(int secondsBeyondTolerance, bool expectKilled)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var root = new FakeSystemProcess { Id = 100, ProcessName = "root", StartTime = now };
            var child = new FakeSystemProcess
            {
                Id = 101,
                ProcessName = "child",
                StartTime = now.AddSeconds(-(AppConfig.PidReuseToleranceSeconds + secondsBeyondTolerance))
            };

            accessor.Processes[100] = root;
            accessor.Processes[101] = child;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 1, Name = "root" };
            accessor.ByParent[100] = new List<int> { 101 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillProcessTreeAndParents(100, killParents: false);

            // Assert
            Assert.Equal(expectKilled, child.Killed);
        }

        /// <summary>
        /// Pins the PID-reuse tolerance of the upward walk: a parent that started up to <see cref="AppConfig.PidReuseToleranceSeconds"/>
        /// after its child is still the genuine parent, one that started further on is a recycled PID.
        /// </summary>
        [Theory]
        [InlineData(-1, true)]  // inside the tolerance: still the genuine parent
        [InlineData(1, false)]  // outside the tolerance: a recycled parent PID
        public void KillParentProcesses_ParentYoungerThanItsChild_IsDecidedAtThePidReuseTolerance(int secondsBeyondTolerance, bool expectKilled)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var child = new FakeSystemProcess { Id = 100, ProcessName = "child", StartTime = now };
            var parent = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = "parent",
                StartTime = now.AddSeconds(AppConfig.PidReuseToleranceSeconds + secondsBeyondTolerance)
            };

            accessor.Processes[100] = child;
            accessor.Processes[200] = parent;
            accessor.Snapshot[100] = new ProcessInfoNode { ParentId = 200, Name = "child" };
            accessor.Snapshot[200] = new ProcessInfoNode { ParentId = 1, Name = "parent" };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillProcessTreeAndParents(100, killParents: true);

            // Assert
            Assert.Equal(expectKilled, parent.Killed);
        }

        /// <summary>
        /// Pins the PID-reuse tolerance of the ancestor walk: a parent that started up to <see cref="AppConfig.PidReuseToleranceSeconds"/>
        /// after the current process stays in the protected set, one that started further on is a recycled PID.
        /// </summary>
        [Theory]
        [InlineData(-1, false)] // inside the tolerance: a genuine ancestor, stays protected
        [InlineData(1, true)]   // outside the tolerance: a recycled PID, not an ancestor
        public void KillProcessTreeAndParents_AncestorYoungerThanTheCurrentProcess_IsDecidedAtThePidReuseTolerance(int secondsBeyondTolerance, bool expectKilled)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;
            var selfStart = now.AddMinutes(-10);
            accessor.CurrentStartTime = selfStart;

            var target = new FakeSystemProcess { Id = 300, ProcessName = "myworker", StartTime = now };
            var supervisor = new FakeSystemProcess
            {
                Id = 400,
                ProcessName = "supervisor",
                StartTime = selfStart.AddSeconds(AppConfig.PidReuseToleranceSeconds + secondsBeyondTolerance)
            };

            accessor.Processes[300] = target;
            accessor.Processes[400] = supervisor;
            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 400, Name = "TestSelf.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 1, Name = "supervisor.exe" };
            accessor.Snapshot[300] = new ProcessInfoNode { ParentId = 400, Name = "myworker.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillProcessTreeAndParents("myworker", killParents: true);

            // Assert
            Assert.Equal(expectKilled, supervisor.Killed);
        }

        /// <summary>
        /// Verifies that an ancestor whose start time cannot be read stays in the protected set, so the
        /// ancestor walk fails closed.
        /// </summary>
        [Fact]
        public void KillProcessTreeAndParents_ByPid_AncestorWithUnreadableStartTime_StaysProtected()
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            accessor.CurrentStartTime = DateTime.UtcNow;

            var host = new FakeSystemProcess
            {
                Id = 400,
                ProcessName = "host",
                ExecutablePath = @"C:\Apps\host.exe",
                StartTimeThunk = () => throw new Win32Exception(5, "Access Denied")
            };

            accessor.Processes[400] = host;
            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 400, Name = "TestSelf.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 1, Name = "host.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(400, killParents: false);

            // Assert
            Assert.False(result, "An ancestor that cannot be dated is still an ancestor: the kill is refused.");
            Assert.False(host.Killed);
        }

        /// <summary>
        /// Verifies that the ancestor walk keeps comparing against the last start time it could read, so a
        /// recycled PID above an undatable ancestor is still recognised and stays killable.
        /// </summary>
        [Fact]
        public void KillProcessTreeAndParents_ByPid_RecycledPidAboveAnUndatableAncestor_IsNotProtected()
        {
            // Arrange
            // 9999 -> 400 (start time unreadable) -> 500 (started ten minutes after the current process).
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;
            accessor.CurrentStartTime = now.AddMinutes(-10);

            var host = new FakeSystemProcess
            {
                Id = 400,
                ProcessName = "host",
                ExecutablePath = @"C:\Apps\host.exe",
                StartTimeThunk = () => throw new Win32Exception(5, "Access Denied")
            };
            var recycled = new FakeSystemProcess { Id = 500, ProcessName = "recycled", ExecutablePath = @"C:\Apps\recycled.exe", StartTime = now };

            accessor.Processes[400] = host;
            accessor.Processes[500] = recycled;
            accessor.Snapshot[accessor.CurrentPid] = new ProcessInfoNode { ParentId = 400, Name = "TestSelf.exe" };
            accessor.Snapshot[400] = new ProcessInfoNode { ParentId = 500, Name = "host.exe" };
            accessor.Snapshot[500] = new ProcessInfoNode { ParentId = 1, Name = "recycled.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(500, killParents: false);

            // Assert
            Assert.True(result);
            Assert.True(recycled.Killed, "A PID that started after the current process is not one of its ancestors.");
        }

        /// <summary>
        /// Pins the reserved-PID refusal of the by-PID overload: a process at or below
        /// <see cref="AppConfig.MaxReservedSystemPid"/> is refused whatever its name, the next PID is an ordinary process.
        /// </summary>
        [Theory]
        [InlineData(4, false)] // System: reserved, refused whatever its name
        [InlineData(5, true)]  // first PID above the reserved range: an ordinary process
        public void KillProcessTreeAndParents_ByPid_ReservedSystemPid_IsRefused(int pid, bool expectKilled)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var process = new FakeSystemProcess
            {
                Id = pid,
                ProcessName = "notcritical",
                ExecutablePath = @"C:\Apps\notcritical.exe",
                StartTime = DateTime.UtcNow
            };

            accessor.Processes[pid] = process;
            accessor.Snapshot[pid] = new ProcessInfoNode { ParentId = 0, Name = "notcritical.exe" };

            var killer = new ProcessKiller(accessor);

            // Act
            bool result = killer.KillProcessTreeAndParents(pid, killParents: false);

            // Assert
            Assert.Equal(expectKilled, result);
            Assert.Equal(expectKilled, process.Killed);
        }

        /// <summary>
        /// Pins every arm of the system-directory provenance check: a critical name is protected under SysWOW64, SystemApps,
        /// WinSxS or as the Windows-root explorer.exe, and only there (a shared prefix or the Windows root itself is not enough).
        /// </summary>
        [Theory]
        [InlineData("svchost.exe", @"SysWOW64\svchost.exe", false)]
        [InlineData("searchhost.exe", @"SystemApps\Contoso.Search\SearchHost.exe", false)]
        [InlineData("wmiprvse.exe", @"WinSxS\amd64_contoso\WmiPrvSE.exe", false)]
        [InlineData("explorer.exe", @"explorer.exe", false)]
        [InlineData("svchost.exe", @"System32Evil\svchost.exe", true)] // shares the prefix, not the directory
        [InlineData("svchost.exe", @"svchost.exe", true)]              // the Windows root itself is not a system directory
        public void WalkAndKillChildren_CriticalNameUnderTheWindowsDirectory_IsProtectedOnlyInASystemDirectory(
            string processName, string pathUnderWindows, bool expectKilled)
        {
            // Arrange
            var accessor = new FakeSystemProcessAccessor();
            var now = DateTime.UtcNow;

            var parent = new FakeSystemProcess { Id = 100, ProcessName = "wrapped_service", StartTime = now.AddMinutes(-10) };
            var child = new FakeSystemProcess
            {
                Id = 200,
                ProcessName = processName,
                ExecutablePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), pathUnderWindows),
                StartTime = now.AddMinutes(-5)
            };

            accessor.Processes[100] = parent;
            accessor.Processes[200] = child;
            accessor.ByParent[100] = new List<int> { 200 };

            var killer = new ProcessKiller(accessor);

            // Act
            killer.KillChildren(100);

            // Assert
            Assert.Equal(expectKilled, child.Killed);
        }

        #endregion
    }
}
