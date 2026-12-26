using Servy.Testing;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Xunit;

namespace Servy.Core.IntegrationTests.Helpers
{
    /// <summary>
    /// Integration tests for <see cref="TestProcessStarter"/>: what it leaves behind when a start fails.
    /// </summary>
    [Collection(ProcessIntegrationTestsCollection.Name)]
    public class TestProcessStarterIntegrationTests
    {
        /// <summary>
        /// Verifies that a start which stalls without a handshake is killed together with the child it had already
        /// started. A surviving child keeps the inherited output pipe of the test runner open, and the runner then
        /// waits for it after the last test (see #8734).
        /// </summary>
        [Fact]
        public void StartWithHandshake_StalledInstanceHasStartedAChild_KillsTheChildToo()
        {
            // Arrange
            // The child is a uniquely named copy of cmd.exe, so it can be found by name without knowing its PID.
            string childName = $"ServyTest_{Guid.NewGuid():N}";
            string childExe = Path.Combine(Path.GetTempPath(), childName + ".exe");
            File.Copy(TestProcessStarter.CmdPath, childExe);

            var psi = new ProcessStartInfo
            {
                FileName = TestProcessStarter.CmdPath,
                Arguments = $"/d /s /c \"\"{childExe}\" /d /s /c \"echo CHILD_UP & ping -n 60 127.0.0.1 > nul\"\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            bool childStarted = false;

            try
            {
                // Act: note the child's line but never accept it, so every attempt runs out of its budget
                Assert.Throws<InvalidOperationException>(() => TestProcessStarter.StartWithHandshake(
                    psi,
                    line =>
                    {
                        childStarted |= line.Contains("CHILD_UP");
                        return false;
                    },
                    TimeSpan.FromSeconds(3),
                    _ => { },
                    maxAttempts: 2));

                // Assert
                Assert.True(childStarted, "Precondition failed: the child must have started before its parent was killed.");
                Assert.True(
                    SpinWait.SpinUntil(() => CountProcesses(childName) == 0, TestTimeouts.CiGenerousMs),
                    "The child of a stalled instance must be killed with it.");
            }
            finally
            {
                foreach (var process in Process.GetProcessesByName(childName))
                {
                    TestProcessCleanup.KillAndDispose(process);
                }

                try { File.Delete(childExe); } catch { /* Ignore cleanup errors */ }
            }
        }

        /// <summary>
        /// Counts the running processes with the given name.
        /// </summary>
        /// <param name="name">The process name, without the <c>.exe</c> extension.</param>
        /// <returns>The number of running processes with that name.</returns>
        private static int CountProcesses(string name)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes)
            {
                process.Dispose();
            }
            return processes.Length;
        }
    }
}
