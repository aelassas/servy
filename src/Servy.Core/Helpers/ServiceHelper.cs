using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using static Servy.Core.Native.Errors;

namespace Servy.Core.Helpers
{
    /// <summary>
    /// Provides helper methods to query, start, and stop Servy services via ServiceController.
    /// </summary>
    public class ServiceHelper : IServiceHelper
    {
        /// <summary>
        /// The file names of the service wrappers of the .NET 10 and the .NET Framework 4.8 build. After a switch between
        /// the two builds, the services the other build installed still run its wrappers, and they are Servy services too:
        /// they are stopped while the binaries are replaced and must be started again afterwards (#7941).
        /// </summary>
        internal static readonly string[] WrapperExecutableNames =
        {
            AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.OtherBuildServiceUIExe, AppConfig.OtherBuildServiceCLIExe
        };

        private readonly IServiceRepository _serviceRepository;
        private readonly IServiceControllerProvider _serviceControllerProvider;

        /// <summary>
        /// Initializes a new instance of the ServiceHelper class using the specified service repository.
        /// </summary>
        /// <param name="serviceRepository">The service repository used to access and manage service-related resources. Cannot be null.</param>
        [ExcludeFromCodeCoverage]
        public ServiceHelper(IServiceRepository serviceRepository)
            : this(serviceRepository, new ServiceControllerProvider())
        {
        }

        /// <summary>
        /// Initializes a new instance of the ServiceHelper class using the specified service repository and service controller provider.
        /// </summary>
        /// <param name="serviceRepository">The service repository used to access and manage service-related resources. Cannot be null.</param>
        /// <param name="serviceControllerProvider">The provider used to resolve service controller instances. Cannot be null.</param>
        public ServiceHelper(IServiceRepository serviceRepository, IServiceControllerProvider serviceControllerProvider)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _serviceControllerProvider = serviceControllerProvider ?? throw new ArgumentNullException(nameof(serviceControllerProvider));
        }

        /// <summary>
        /// Creates the elapsed-time source that the SCM wait loops evaluate their deadline against.
        /// Each call returns a fresh source, started at the moment of the call, exactly as the
        /// <see cref="Stopwatch"/> it replaces was started where the loop begins.
        /// </summary>
        /// <remarks>
        /// The deadline a wait loop compares against is floored at
        /// <see cref="AppConfig.DefaultServiceStartTimeoutSeconds"/> + <see cref="AppConfig.ScmTimeoutBufferSeconds"/>
        /// for a start and <see cref="AppConfig.DefaultStopTimeout"/> + <see cref="AppConfig.ScmTimeoutBufferSeconds"/>
        /// for a stop, and each loop body evaluates the check before it awaits the poll delay (the two
        /// wait loops first refresh the status and leave on Running or Stopped). Substituting the poll
        /// delay therefore cannot bring the deadline closer - only the elapsed-time source can - which
        /// is why this is the seam the timeout tests drive.
        /// </remarks>
        internal Func<Func<TimeSpan>> ElapsedSourceFactory { get; set; } = () =>
        {
            var stopwatch = Stopwatch.StartNew();
            return () => stopwatch.Elapsed;
        };

        #region Public Methods

        /// <inheritdoc />
        [ExcludeFromCodeCoverage]
        public List<string> GetRunningServyServices()
        {
            var wrapperExes = new HashSet<string>(WrapperExecutableNames, StringComparer.OrdinalIgnoreCase);
            return GetRunningServices(wrapperExes);
        }

        /// <inheritdoc />
        public async Task StartServicesAsync(IEnumerable<string> services, CancellationToken cancellationToken = default)
        {
            if (services == null)
                throw new ArgumentNullException(nameof(services));

            // Create a bucket to collect any errors that occur
            var exceptions = new List<Exception>();

            foreach (var serviceName in services)
            {
                // Abort the batch operation immediately if cancellation is requested
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using (var sc = _serviceControllerProvider.GetService(serviceName))
                    {
                        sc.Refresh();

                        if (sc.Status == ServiceControllerStatus.Running)
                            continue;

                        var service = await _serviceRepository.GetByNameAsync(serviceName, decrypt: false, cancellationToken: cancellationToken);
                        if (service == null)
                        {
                            throw new InvalidOperationException($"Service '{serviceName}' not found in database.");
                        }

                        // ROBUSTNESS: Leverage the symmetric helper method instead of nested ternary operations
                        int preLaunchTimeout = ResolvePreLaunchTimeout(service);

                        int timeout = CalculateStartTimeout(service.StartTimeout, preLaunchTimeout, service.PreLaunchRetryAttempts ?? 0);
                        var waitTime = TimeSpan.FromSeconds(timeout);

                        // --- ROBUSTNESS: Settle In-Flight Transitional Pending States ---
                        // If a service is transitioning (e.g., StopPending from a prior failure/command),
                        // wait for it to land on a terminal state before deciding whether to issue Start or Continue.
                        var elapsed = ElapsedSourceFactory();
                        while (sc.Status == ServiceControllerStatus.StopPending ||
                               sc.Status == ServiceControllerStatus.PausePending ||
                               sc.Status == ServiceControllerStatus.StartPending ||
                               sc.Status == ServiceControllerStatus.ContinuePending)
                        {
                            if (elapsed() > waitTime)
                                throw new System.ServiceProcess.TimeoutException();

                            cancellationToken.ThrowIfCancellationRequested();
                            await Task.Delay(AppConfig.ScmPollIntervalMs, cancellationToken);
                            sc.Refresh();
                        }

                        // If the settled state turned out to be Running, we are good to go
                        if (sc.Status == ServiceControllerStatus.Running)
                            continue;

                        // Now safely evaluate stable states and issue control commands
                        try
                        {
                            if (sc.Status == ServiceControllerStatus.Stopped)
                            {
                                sc.Start();
                            }
                            else if (sc.Status == ServiceControllerStatus.Paused)
                            {
                                sc.Continue();
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            sc.Refresh();
                            if (sc.Status == ServiceControllerStatus.Stopped || sc.Status == ServiceControllerStatus.Paused)
                            {
                                throw;
                            }
                        }

                        // Instantiate a dedicated start-wait stopwatch to decouple the fast-fail interval validation
                        // from the preceding transitional state settle loop timespan.
                        var startWaitTimer = Stopwatch.StartNew();

                        // This blocks until the service is Started or the waitTime expires
                        while (true)
                        {
                            // Force a fresh Scm status block reload at the very top of the loop.
                            // This ensures the first iteration immediately acknowledges the requested Start/Continue commands
                            // instead of evaluating stale pre-execution cached layout state variables.
                            sc.Refresh();

                            if (sc.Status == ServiceControllerStatus.Running)
                                break;

                            if (elapsed() > waitTime)
                                throw new System.ServiceProcess.TimeoutException();

                            // FAST FAIL: A service that successfully started would never re-enter Stopped.
                            // Seeing Stopped here means the wrapped process crashed during OnStart.
                            // First-iteration grace avoids false-positives before SCM applies StartPending status.
                            // Evaluated tracking properties using the dedicated startWaitTimer context.
                            if (sc.Status == ServiceControllerStatus.Stopped && startWaitTimer.ElapsedMilliseconds > AppConfig.ScmPollIntervalMs)
                            {
                                throw new InvalidOperationException(
                                    $"Service '{serviceName}' entered Stopped state during start. " +
                                    "The supervised process likely failed immediately (check the Windows Event Log and the service's stderr log).");
                            }

                            cancellationToken.ThrowIfCancellationRequested();
                            await Task.Delay(AppConfig.ScmPollIntervalMs, cancellationToken);
                        }
                    }
                }
                catch (System.ServiceProcess.TimeoutException)
                {
                    // Log the warning and add to the collection instead of throwing immediately
                    // This aligns severity and log shape with the StopServices behavior.
                    var msg = $"Timed out waiting for service '{serviceName}' to start.";
                    Logger.Warn(msg);
                    exceptions.Add(new InvalidOperationException(msg));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    // Instead of throwing, we log the error and store it
                    Logger.Error($"Failed to start '{serviceName}'.", ex);

                    // Wrap in a descriptive exception so the caller knows which one failed
                    exceptions.Add(new InvalidOperationException($"Service '{serviceName}' failed.", ex));

                    // The loop continues to the next service
                }
            }

            // After attempting all services, check if we hit any snags
            if (exceptions.Any())
            {
                throw new AggregateException("One or more services failed to start.", exceptions);
            }
        }

        /// <inheritdoc />
        public async Task StopServicesAsync(IEnumerable<string> services, CancellationToken cancellationToken = default)
        {
            if (services == null)
                throw new ArgumentNullException(nameof(services));

            // Create a bucket to collect any errors that occur during the batch operation
            var exceptions = new List<Exception>();

            foreach (var serviceName in services)
            {
                // Abort the batch operation immediately if cancellation is requested
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using (var sc = _serviceControllerProvider.GetService(serviceName))
                    {
                        // IMPORTANT: Always refresh to get the latest status from SCM
                        sc.Refresh();

                        // Check if it's already stopped first
                        if (sc.Status == ServiceControllerStatus.Stopped)
                            continue;

                        var service = await _serviceRepository.GetByNameAsync(serviceName, decrypt: false, cancellationToken: cancellationToken);
                        if (service == null)
                        {
                            throw new InvalidOperationException($"Service '{serviceName}' not found in database.");
                        }

                        int timeout = CalculateStopTimeout(
                            service.StopTimeout,
                            service.PreviousStopTimeout,
                            ResolvePreStopTimeout(service));
                        var waitTime = TimeSpan.FromSeconds(timeout);

                        // --- ROBUSTNESS: Settle In-Flight Transitional Pending States ---
                        var elapsed = ElapsedSourceFactory();
                        while (sc.Status == ServiceControllerStatus.StartPending ||
                               sc.Status == ServiceControllerStatus.PausePending ||
                               sc.Status == ServiceControllerStatus.ContinuePending)
                        {
                            if (elapsed() > waitTime)
                                throw new System.ServiceProcess.TimeoutException();

                            cancellationToken.ThrowIfCancellationRequested();
                            await Task.Delay(AppConfig.ScmPollIntervalMs, cancellationToken);
                            sc.Refresh();
                        }

                        // Re-check if the service transitioned to Stopped after settling
                        if (sc.Status == ServiceControllerStatus.Stopped)
                            continue;

                        try
                        {
                            // Only call Stop() if it's not already trying to stop
                            if (sc.Status != ServiceControllerStatus.StopPending)
                            {
                                sc.Stop();
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            sc.Refresh();
                            if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                            {
                                throw;
                            }
                            // else: service is already stopped or stopping - no-op
                        }

                        // Instantiate a dedicated stop-wait stopwatch to decouple the fast-fail interval validation
                        // from the preceding transitional state settle loop timespan.
                        var stopWaitTimer = Stopwatch.StartNew();

                        // This blocks until the service is Stopped or the waitTime expires
                        while (sc.Status != ServiceControllerStatus.Stopped)
                        {
                            sc.Refresh();

                            if (sc.Status == ServiceControllerStatus.Stopped)
                                break;

                            if (elapsed() > waitTime)
                                throw new System.ServiceProcess.TimeoutException();

                            // FAST FAIL: A service that accepted the stop request would not re-enter Running.
                            // Seeing Running here means something else restarted it while the stop was in flight.
                            // First-iteration grace avoids false-positives before SCM applies StopPending status.
                            if (sc.Status == ServiceControllerStatus.Running && stopWaitTimer.ElapsedMilliseconds > AppConfig.ScmPollIntervalMs)
                            {
                                throw new InvalidOperationException(
                                    $"Service '{serviceName}' re-entered Running state during stop. " +
                                    "Something else may have restarted it (a configured Recovery action, another caller, or health monitoring).");
                            }

                            cancellationToken.ThrowIfCancellationRequested();
                            await Task.Delay(AppConfig.ScmPollIntervalMs, cancellationToken);
                        }
                    }
                }
                catch (System.ServiceProcess.TimeoutException)
                {
                    // Log the warning and add to the collection instead of throwing immediately
                    Logger.Warn($"Timed out waiting for service '{serviceName}' to stop.");
                    exceptions.Add(NativeMethodsHelpers.WithEnglishLogMessage(new InvalidOperationException(string.Format(Strings.Msg_ServiceStopTimedOut, serviceName)), nameof(Strings.Msg_ServiceStopTimedOut), serviceName));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    // Capture general exceptions (Access Denied, Service Not Found, etc.)
                    Logger.Error($"An error occurred while stopping service '{serviceName}'.", ex);
                    exceptions.Add(NativeMethodsHelpers.WithEnglishLogMessage(new InvalidOperationException(
                        string.Format(Strings.Msg_ServiceStopError, serviceName), ex), nameof(Strings.Msg_ServiceStopError), serviceName));
                }
            }

            // If any services failed to stop, notify the caller of all failures at once
            if (exceptions.Any())
            {
                throw NativeMethodsHelpers.WithEnglishLogMessage(new AggregateException(Strings.Msg_ServicesStopFailed, exceptions), nameof(Strings.Msg_ServicesStopFailed));
            }
        }

        /// <summary>
        /// Calculates the total start timeout by evaluating configured limits,
        /// mandatory floors, and pre-launch executable hooks.
        /// </summary>
        /// <param name="configuredTimeout">The timeout value from the service configuration.</param>
        /// <param name="preLaunchTimeoutSeconds">The timeout for the pre-launch executable hook in seconds, if any.</param>
        /// <param name="preLaunchRetryAttempts">The number of pre-launch retry attempts; used to scale the total pre-launch timeout and backoff allowance.</param>
        /// <returns>The calculated timeout in seconds, including SCM safety buffers, clamped to <see cref="int.MaxValue"/>.</returns>
        public static int CalculateStartTimeout(
            int? configuredTimeout,
            int preLaunchTimeoutSeconds = 0,
            int preLaunchRetryAttempts = 0)
        {
            long floor = AppConfig.DefaultServiceStartTimeoutSeconds;
            long baseline = configuredTimeout.HasValue && configuredTimeout.Value > floor
                            ? configuredTimeout.Value
                            : floor;

            long attempts = Math.Max(0L, (long)preLaunchRetryAttempts) + 1L;
            long safePreLaunch = Math.Max(0L, (long)preLaunchTimeoutSeconds);
            long totalPreLaunch = attempts * safePreLaunch;

            long totalBackoff = 0;
            long maxDelaySec = AppConfig.PreLaunchRetryMaxDelayMs / 1000;
            long initialDelayMs = AppConfig.PreLaunchRetryInitialDelayMs;

            for (long i = 1; i < attempts; i++)
            {
                long backoffSec = Math.Min((i * initialDelayMs) / 1000, maxDelaySec);
                totalBackoff += backoffSec;

                if (totalBackoff >= int.MaxValue)
                {
                    totalBackoff = int.MaxValue;
                    break;
                }
            }

            long totalSeconds = baseline + AppConfig.ScmTimeoutBufferSeconds + totalPreLaunch + totalBackoff;

            return (int)Math.Min(totalSeconds, (long)int.MaxValue);
        }

        /// <summary>
        /// Calculates the total stop timeout by evaluating configured limits,
        /// historical stop times, and mandatory safety buffers.
        /// </summary>
        /// <param name="configuredTimeout">The timeout value from the service configuration.</param>
        /// <param name="previousStopTimeout">The last recorded successful stop duration.</param>
        /// <param name="preStopTimeout">The timeout for the pre-stop executable hook, if any.</param>
        /// <param name="floorOverride">Optional floor override.</param>
        /// <returns>The calculated timeout in seconds, including safety buffers.</returns>
        public static int CalculateStopTimeout(int? configuredTimeout, int? previousStopTimeout, int preStopTimeout = 0, int? floorOverride = null)
        {
            // Standardize the floor using the default stop timeout
            int floor = floorOverride ?? AppConfig.DefaultStopTimeout;

            // Determine the baseline: highest of configured or historical duration (respecting the floor)
            int previousCapped = previousStopTimeout.HasValue
                ? Math.Min(previousStopTimeout.Value, AppConfig.MaxStopTimeout)
                : floor;

            int baseline = Math.Max(
                configuredTimeout.HasValue && configuredTimeout.Value > floor ? configuredTimeout.Value : floor,
                previousCapped);

            // Add the configurable OS/SCM buffer and the pre-stop hook duration
            int total = baseline + AppConfig.ScmTimeoutBufferSeconds + Math.Max(0, preStopTimeout);

            return total;
        }

        /// <summary>
        /// Resolves the pre-stop timeout in seconds for the specified service.
        /// </summary>
        /// <param name="service">The service instance to evaluate.</param>
        /// <returns>
        /// <c>0</c> if no pre-stop executable path is configured; otherwise, the configured
        /// <see cref="ServiceDto.PreStopTimeoutSeconds"/> or <see cref="AppConfig.DefaultPreStopTimeoutSeconds"/> as fallback.
        /// </returns>
        public static int ResolvePreStopTimeout(ServiceDto service) =>
            string.IsNullOrEmpty(service?.PreStopExecutablePath)
                ? 0
                : (service?.PreStopTimeoutSeconds ?? AppConfig.DefaultPreStopTimeoutSeconds);

        /// <summary>
        /// Resolves the pre-launch timeout in seconds for the specified service.
        /// </summary>
        /// <param name="service">The service instance to evaluate.</param>
        /// <returns>
        /// <c>0</c> if no pre-launch executable path is configured; otherwise, the configured
        /// <see cref="ServiceDto.PreLaunchTimeoutSeconds"/> or <see cref="AppConfig.DefaultPreLaunchTimeoutSeconds"/> as fallback.
        /// </returns>
        public static int ResolvePreLaunchTimeout(ServiceDto service) =>
            string.IsNullOrEmpty(service?.PreLaunchExecutablePath)
                ? 0
                : (service?.PreLaunchTimeoutSeconds ?? AppConfig.DefaultPreLaunchTimeoutSeconds);

        #endregion

        #region Private Methods

        /// <summary>
        /// Queries the Service Control Manager (SCM) via native Win32 APIs to safely find all active services
        /// associated with a specific set of executables without relying on registry subkey read capabilities.
        /// </summary>
        /// <param name="wrapperExes">The set of executable filenames to search for (e.g., "Servy.Service.exe").</param>
        /// <returns>A list containing the names of all currently running services that match any of the specified executables.</returns>
        /// <remarks>
        /// This method bypasses <see cref="ServiceController.ServicesDependedOn"/> (and related
        /// SCM round-trips) to prevent COM timeout issues in large-scale deployments.
        /// It reads each service's binary path via the native <c>QueryServiceConfig</c> API,
        /// expands environment variables, and safely parses out executable paths that contain
        /// quotes or command-line arguments.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when an unexpected error occurs while querying the SCM.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="wrapperExes"/> is null or empty.</exception>
        [ExcludeFromCodeCoverage]
        private List<string> GetRunningServices(HashSet<string> wrapperExes)
        {
            if (wrapperExes == null || wrapperExes.Count == 0)
                throw new ArgumentException("At least one wrapper executable name must be provided.", nameof(wrapperExes));

            var result = new List<string>();

            // Open a safe context handle wrapper to the Service Control Manager via NativeMethods
            using (SafeScmHandle scmHandle = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT))
            {
                if (scmHandle.IsInvalid)
                {
                    throw NativeMethodsHelpers.WithEnglishLogMessage(new InvalidOperationException(Strings.Msg_ScmOpenFailed, new Win32Exception(Marshal.GetLastWin32Error())), nameof(Strings.Msg_ScmOpenFailed));
                }

                try
                {
                    // 1. Get all services via SCM
                    ServiceController[] services = ServiceController.GetServices();
                    try
                    {
                        foreach (var sc in services)
                        {
                            // ROBUSTNESS: Wrap the inner enumeration iteration body entirely inside a local try-catch boundary.
                            // This ensures that any single unqueryable service (deleted mid-loop via a TOCTOU race or locked down via explicit permissions)
                            // will be cleanly bypassed instead of crashing discovery for all the other active services.
                            try
                            {
                                // Only care about running services
                                if (sc.Status != ServiceControllerStatus.Running)
                                    continue;

                                // Query ImagePath using native QueryServiceConfig to bypass the HKLM Registry permission wall completely
                                using (SafeServiceHandle serviceHandle = NativeMethods.OpenService(scmHandle, sc.ServiceName, NativeMethods.SERVICE_QUERY_CONFIG))
                                {
                                    if (serviceHandle.IsInvalid)
                                    {
                                        // If an individual service has been locked down from observation, log and fail-safe over it
                                        Logger.Info($"Bypassing service metadata mapping context for '{sc.ServiceName}': Access Denied querying configuration descriptor.");
                                        continue;
                                    }

                                    // Determine the buffer length constraint allocation requirements dynamically
                                    NativeMethods.QueryServiceConfig(serviceHandle, IntPtr.Zero, 0, out int bytesNeeded);
                                    int lastError = Marshal.GetLastWin32Error();

                                    if (lastError != ERROR_INSUFFICIENT_BUFFER)
                                        continue;

                                    IntPtr bufferPtr = Marshal.AllocHGlobal(bytesNeeded);
                                    try
                                    {
                                        if (NativeMethods.QueryServiceConfig(serviceHandle, bufferPtr, bytesNeeded, out _))
                                        {
                                            var config = Marshal.PtrToStructure<NativeMethods.QUERY_SERVICE_CONFIG>(bufferPtr);

                                            // Marshal out the lpBinaryPathName pointer address fields safely since it's defined as IntPtr inside NativeMethods
                                            string pathName = Marshal.PtrToStringAuto(config.lpBinaryPathName);

                                            if (string.IsNullOrWhiteSpace(pathName)) continue;

                                            // 2a. Expand variables first (e.g., %SystemRoot% -> C:\Windows)
                                            string expandedPath = Environment.ExpandEnvironmentVariables(pathName);
                                            string exePath = null;

                                            // 2b. Extract the actual exe path (Handling quotes and arguments)
                                            IntPtr argsPtr = NativeMethods.CommandLineToArgvW(expandedPath, out int argc);
                                            if (argsPtr != IntPtr.Zero)
                                            {
                                                try
                                                {
                                                    if (argc >= 1)
                                                    {
                                                        // Read the first pointer (index 0) from the array of pointers.
                                                        IntPtr firstArgPtr = Marshal.ReadIntPtr(argsPtr);

                                                        // Convert the native Unicode string at that address into a C# string.
                                                        exePath = Marshal.PtrToStringUni(firstArgPtr);
                                                    }
                                                }
                                                finally
                                                {
                                                    // CRITICAL: We must free the memory allocated by shell32.dll
                                                    NativeMethods.LocalFree(argsPtr);
                                                }
                                            }

                                            // 2c. Fallback and Comparison Logic
                                            if (exePath == null)
                                            {
                                                exePath = expandedPath; // best-effort; matches below only when the ImagePath has no arguments
                                            }

                                            try
                                            {
                                                var exeName = Path.GetFileName(exePath);
                                                if (wrapperExes.Contains(exeName))
                                                {
                                                    result.Add(sc.ServiceName);
                                                }
                                            }
                                            catch (ArgumentException) { /* Handle invalid paths gracefully */ }
                                        }
                                    }
                                    finally
                                    {
                                        Marshal.FreeHGlobal(bufferPtr);
                                    }
                                }
                            }
                            catch (Exception iterationException)
                            {
                                // One problematic or transiently uninstalled service must not break resource checking loops.
                                Logger.Warn($"GetRunningServices: Skipping unqueryable service iteration context for '{sc.ServiceName}'. Details: {iterationException.Message}");
                            }
                        }
                    }
                    finally
                    {
                        foreach (var sc in services)
                            sc.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    // Wrap any wholesale SCM communication layer failures in a deterministic exception type so callers
                    // can distinguish an operational failure from a successfully completed loop resulting in an empty tracking dataset.
                    var exeNames = string.Join(", ", wrapperExes);
                    throw NativeMethodsHelpers.WithEnglishLogMessage(new InvalidOperationException(string.Format(Strings.Msg_ServicesQueryFailed, exeNames), ex), nameof(Strings.Msg_ServicesQueryFailed), exeNames);
                }
            }

            return result;
        }

        #endregion
    }
}
