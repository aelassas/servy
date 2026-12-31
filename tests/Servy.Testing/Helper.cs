using Servy.Core.Config;
using Servy.Core.Native;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Servy.Testing
{
    /// <summary>
    /// Provides cross-cutting infrastructure utilities for the testing suite,
    /// including resource management, STA-thread execution scaffolding, and environment privilege validation.
    /// </summary>
    public static class Helper
    {
        private static readonly object _applicationLock = new object();
        private static volatile bool _applicationCreated;
        private static Thread? _persistentAppThread;

        // WPF builds its shared BAML schema context in the static constructor of DataGrid without thread safety, so test
        // threads that start WPF concurrently can make it throw, and the runtime then caches that failure (issue #8920)
        private static readonly Lazy<bool> _wpfTypes = new Lazy<bool>(() =>
        {
            RuntimeHelpers.RunClassConstructor(typeof(DataGrid).TypeHandle);
            return true;
        });

        /// <summary>
        /// Ensures a WPF <see cref="Application"/> instance exists in the current AppDomain to support
        /// STA-thread-bound UI components, converters, or resource dictionaries during testing.
        /// </summary>
        /// <remarks>
        /// This method instantiates the shared WPF <see cref="Application"/> on a dedicated, persistent
        /// background STA thread with an active <see cref="Dispatcher"/> pump. This prevents dead-dispatcher
        /// affinity issues when multiple isolated test runs execute across transient STA threads.
        /// </remarks>
        public static Application EnsureApplication()
        {
            if (!_applicationCreated)
            {
                lock (_applicationLock)
                {
                    if (!_applicationCreated)
                    {
                        if (Application.Current == null)
                        {
                            using (var initSignal = new ManualResetEventSlim(false))
                            {
                                ExceptionDispatchInfo? initFailure = null;

                                _persistentAppThread = new Thread(() =>
                                {
                                    try
                                    {
                                        _ = _wpfTypes.Value;

                                        // Explicitly force OnExplicitShutdown process-wide lifecycle behavior
                                        // to prevent transient test window closures from tearing down the shared test host.
                                        _ = new Application
                                        {
                                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                                        };
                                    }
                                    catch (Exception ex)
                                    {
                                        // Unhandled here would terminate the whole test host with no attribution
                                        // to the caller; hand it back instead.
                                        initFailure = ExceptionDispatchInfo.Capture(ex);
                                        initSignal.Set();
                                        return;
                                    }

                                    initSignal.Set();

                                    // Keep the persistent STA message pump pumping indefinitely for the AppDomain
                                    Dispatcher.Run();
                                })
                                {
                                    IsBackground = true
                                };

                                _persistentAppThread.SetApartmentState(ApartmentState.STA);
                                _persistentAppThread.Start();

                                // Wait for the Application object to initialize on the persistent STA thread.
                                // Bounded, so a path that reaches neither Set nor a captured failure fails the
                                // calling test instead of blocking it forever.
                                if (!initSignal.Wait(TestTimeouts.CiGenerous))
                                {
                                    throw new TimeoutException(
                                        $"The persistent STA Application thread did not signal initialization within {TestTimeouts.CiGenerous.TotalSeconds}s.");
                                }

                                initFailure?.Throw();
                            }
                        }

                        _applicationCreated = true;
                    }
                }
            }

            return Application.Current!;
        }

        /// <summary>
        /// Executes a synchronous operation on a newly spawned Single-Threaded Apartment (STA) thread.
        /// </summary>
        /// <param name="action">The synchronous operation to execute.</param>
        /// <param name="createApp">If true, calls <see cref="EnsureApplication"/> before the operation runs, so the shared WPF <see cref="Application"/> exists. It lives on its own persistent STA thread, not on the thread spawned here.</param>
        public static void RunOnSTA(Action action, bool createApp = false)
        {
            RunOnSTA<object?>(() => { action(); return null; }, createApp);
        }

        /// <summary>
        /// Executes a synchronous value-returning function on a newly spawned Single-Threaded Apartment (STA) thread.
        /// </summary>
        /// <typeparam name="T">The return type value of the function.</typeparam>
        /// <param name="func">The synchronous function to execute.</param>
        /// <param name="createApp">If true, calls <see cref="EnsureApplication"/> before the operation runs, so the shared WPF <see cref="Application"/> exists. It lives on its own persistent STA thread, not on the thread spawned here.</param>
        /// <returns>The value returned by <paramref name="func"/>, evaluated on the STA thread.</returns>
        public static T RunOnSTA<T>(Func<T> func, bool createApp = false)
        {
            T result = default!;
            ExceptionDispatchInfo? capturedException = null;

            var thread = new Thread(() =>
            {
                try
                {
                    _ = _wpfTypes.Value;

                    if (createApp)
                        EnsureApplication();

                    result = func();
                }
                catch (Exception ex)
                {
                    capturedException = ExceptionDispatchInfo.Capture(ex);
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            capturedException?.Throw(); // rethrows with the original stack trace intact
            return result;
        }

        /// <summary>
        /// Executes an asynchronous operation on a newly spawned Single-Threaded Apartment (STA) thread,
        /// ensuring a message pump is maintained for the duration of the task.
        /// </summary>
        /// <param name="action">The asynchronous task to execute.</param>
        /// <param name="createApp">If true, calls <see cref="EnsureApplication"/> before the operation runs, so the shared WPF <see cref="Application"/> exists. It lives on its own persistent STA thread, not on the thread spawned here.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public static async Task RunOnSTA(Func<Task> action, bool createApp = false)
        {
            var tcs = new TaskCompletionSource<bool>();
            var thread = new Thread(() =>
            {
                try
                {
                    // Initialize the Dispatcher for the STA thread
                    var dispatcher = Dispatcher.CurrentDispatcher;

                    // Queue the test execution onto the STA thread's dispatcher.
                    // This guarantees that Dispatcher.CurrentDispatcher inside the test
                    // resolves to THIS dispatcher, which has an active message pump.
                    dispatcher.InvokeAsync(async () =>
                    {
                        try
                        {
                            _ = _wpfTypes.Value;

                            if (createApp)
                                EnsureApplication();

                            await action();
                            tcs.TrySetResult(true);
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                        finally
                        {
                            // Shut down the dispatcher loop to exit the thread cleanly
                            dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                        }
                    });

                    // Start the message pump. It will process the InvokeAsync above.
                    Dispatcher.Run();
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
                finally
                {
                    // The pump has exited; release any caller still waiting on a path that set no result.
                    tcs.TrySetResult(true);
                }
            })
            {
                // The caller is released by the TaskCompletionSource before the queued dispatcher
                // shutdown lands, so this thread is never joined. It must therefore not be a
                // foreground thread, or a shutdown that never completes keeps the test host alive
                // after a green run.
                IsBackground = true
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            // Wait for the test (and the STA thread lifecycle) to complete
            await tcs.Task;
        }

        /// <summary>
        /// Proactively probes the system's LSA policy subsystem to determine if the current runner
        /// process has sufficient security tokens to perform policy-level operations.
        /// </summary>
        /// <returns>True if the process can open LSA policy with lookup permissions; otherwise, false.</returns>
        public static bool CheckLsaPolicyAccess()
        {
            // Opens the LSA policy with the minimum lookup rights and reports whether the current process is allowed to.
            var oa = new NativeMethods.LSA_OBJECT_ATTRIBUTES
            {
                Length = Marshal.SizeOf<NativeMethods.LSA_OBJECT_ATTRIBUTES>()
            };

            IntPtr policyHandle = IntPtr.Zero;
            try
            {
                // Request lookup names permissions to check if policy manipulation can structurally be performed
                int status = NativeMethods.LsaOpenPolicy(IntPtr.Zero, ref oa, NativeMethods.POLICY_ACCESS.POLICY_LOOKUP_NAMES, out policyHandle);
                return status == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (policyHandle != IntPtr.Zero)
                {
                    NativeMethods.LsaClose(policyHandle);
                }
            }
        }

        /// <summary>
        /// Gets the absolute filesystem path to the Servy.psm1 PowerShell module file within the repository.
        /// </summary>
        /// <returns>The absolute path to the Servy.psm1 file.</returns>
        public static string GetServyPsm1Path()
        {
            string startDir = AppDomain.CurrentDomain.BaseDirectory;
            string repoRoot = AppConfig.FindRepoRoot(startDir);
            var psm1Path = Path.Combine(repoRoot, "src", "Servy.CLI", "Servy.psm1");
            return psm1Path;
        }

        /// <summary>
        /// Gets the absolute filesystem path to the Servy-Dump.ps1 PowerShell script within the repository.
        /// </summary>
        /// <returns>The absolute path to the Servy-Dump.ps1 file.</returns>
        public static string GetServyDumpPs1Path()
        {
            string startDir = AppDomain.CurrentDomain.BaseDirectory;
            string repoRoot = AppConfig.FindRepoRoot(startDir);
            return Path.Combine(repoRoot, "src", "Servy.CLI", "Servy-Dump.ps1");
        }

        /// <summary>
        /// Gets the absolute filesystem path to the servy-module-examples.ps1 PowerShell script within the repository.
        /// </summary>
        /// <returns>The absolute path to the servy-module-examples.ps1 file.</returns>
        public static string GetServyModuleExamplesPs1Path()
        {
            string startDir = AppDomain.CurrentDomain.BaseDirectory;
            string repoRoot = AppConfig.FindRepoRoot(startDir);
            return Path.Combine(repoRoot, "src", "Servy.CLI", "servy-module-examples.ps1");
        }

        /// <summary>
        /// Asynchronously polls a predicate until it returns true or a specified timeout deadline is surpassed.
        /// </summary>
        /// <param name="predicate">The conditional expression to evaluate.</param>
        /// <param name="timeout">The maximum duration allowed for the condition to become true before throwing.</param>
        /// <param name="pollInterval">The frequency at which to evaluate the condition expression. Defaults to 20ms if null.</param>
        /// <param name="cancellationToken">An optional token to monitor for cancellation requests.</param>
        public static async Task WaitUntilAsync(
            Func<bool> predicate,
            TimeSpan timeout,
            TimeSpan? pollInterval = null,
            CancellationToken cancellationToken = default)
        {
            var interval = pollInterval ?? TimeSpan.FromMilliseconds(20);
            var sw = Stopwatch.StartNew();

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (predicate())
                {
                    return;
                }

                // The predicate is evaluated at the top of each iteration, so it is always
                // re-checked once more after the final delay before the deadline is declared
                // missed (#4150). No further re-check is needed below this point.
                if (sw.Elapsed >= timeout)
                {
                    throw new TimeoutException($"Test execution boundary reached a timeout condition while waiting for state fulfillment after {timeout.TotalSeconds}s.");
                }

                await Task.Delay(interval, cancellationToken);
            }
        }
    }
}
