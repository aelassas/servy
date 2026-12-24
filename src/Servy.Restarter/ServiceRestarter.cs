using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Services;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;
using System.Threading;

namespace Servy.Restarter
{
    /// <summary>
    /// Implements service restart functionality using <see cref="IServiceControllerWrapper"/> abstraction.
    /// </summary>
    public class ServiceRestarter : IServiceRestarter
    {
        private readonly Func<string, IServiceControllerWrapper> _controllerFactory;
        private readonly IServyLogger _logger;

        /// <summary>
        /// Initializes a new instance of <see cref="ServiceRestarter"/>.
        /// </summary>
        /// <param name="controllerFactory">Factory method to create <see cref="IServiceControllerWrapper"/> instances for a service name.</param>
        /// <param name="logger">Optional logger instance for operational telemetry and diagnostic auditing.</param>
        public ServiceRestarter(Func<string, IServiceControllerWrapper> controllerFactory = null, IServyLogger logger = null)
        {
            _controllerFactory = controllerFactory ?? (name => new ServiceControllerWrapper(name));
            _logger = logger;
        }

        #region Helper Methods

        /// <summary>
        /// Extracts the native Win32 error code from an exception if available.
        /// </summary>
        /// <param name="ex">The exception to inspect.</param>
        /// <returns>The native error code if found; otherwise, <c>null</c>.</returns>
        private static int? ScmErrorCode(Exception ex)
            => (ex as Win32Exception ?? ex.InnerException as Win32Exception)?.NativeErrorCode;

        /// <summary>
        /// Determines whether an exception represents a transient or transitional state SCM error where retrying may succeed.
        /// </summary>
        /// <param name="ex">The exception to evaluate.</param>
        /// <returns><c>true</c> if the error is transitional; otherwise, <c>false</c>.</returns>
        private static bool IsTransitional(Exception ex)
        {
            var code = ScmErrorCode(ex);
            return ex is System.ServiceProcess.TimeoutException
                || code == Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL
                || code == Errors.ERROR_SERVICE_ALREADY_RUNNING
                || code == Errors.ERROR_SERVICE_NOT_ACTIVE;
        }

        /// <summary>
        /// Determines whether an exception represents a permanent condition indicating that the service does not exist or is marked for deletion.
        /// </summary>
        /// <param name="ex">The exception to evaluate.</param>
        /// <returns><c>true</c> if the service is missing or marked for deletion; otherwise, <c>false</c>.</returns>
        private static bool IsGone(Exception ex)
        {
            var code = ScmErrorCode(ex);
            return code == Errors.ERROR_SERVICE_DOES_NOT_EXIST || code == Errors.ERROR_SERVICE_MARKED_FOR_DELETE;
        }

        #endregion

        /// <inheritdoc />
        public RestartResult RestartService(string serviceName, TimeSpan timeout)
        {
            using (var controller = _controllerFactory(serviceName))
            {
                var stopwatch = Stopwatch.StartNew();

                // 1. Settle: If Pending, wait for it to reach a stable state first
                while (true)
                {
                    ServiceControllerStatus current;
                    try
                    {
                        current = controller.Status;
                        if (!IsPendingState(current)) break;

                        _logger?.Debug($"Service '{serviceName}' is currently in pending state '{current}'; waiting to settle.");
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                    {
                        if (IsGone(ex))
                        {
                            // ROBUSTNESS: Service was uninstalled or marked for deletion.
                            _logger?.Warn($"Settle-phase status read failed for '{serviceName}'; treating as uninstalled.", ex);
                            return RestartResult.ServiceNotFound;
                        }
                        throw;
                    }

                    var remaining = timeout - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                    {
                        _logger?.Error($"Timeout expired while waiting for service '{serviceName}' to leave pending state '{current}'.");
                        throw new System.TimeoutException($"Service '{serviceName}' stuck in {current} state.");
                    }

                    var sleepFor = (int)Math.Min(AppConfig.ServiceRestarterPollIntervalMs, remaining.TotalMilliseconds);
                    if (sleepFor > 0) Thread.Sleep(sleepFor);

                    try
                    {
                        controller.Refresh();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                    {
                        if (IsGone(ex))
                        {
                            // ROBUSTNESS: Handle the service being uninstalled or marked for deletion during the refresh cycle.
                            _logger?.Warn($"Settle-phase controller refresh failed for '{serviceName}'; treating as uninstalled.", ex);
                            return RestartResult.ServiceNotFound;
                        }
                        throw;
                    }
                }

                // 2. Stop phase
                // ROBUSTNESS: Secure the stop-phase entry check against mid-flight uninstalls
                // to prevent unhandled top-level crashes before entering the main execution frame.
                ServiceControllerStatus stopEntryStatus;
                try
                {
                    stopEntryStatus = controller.Status;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                {
                    if (IsGone(ex))
                    {
                        // Clean exit if the service was uninstalled or marked for deletion between the settle phase and this query
                        _logger?.Warn($"Stop-phase entry status check failed for '{serviceName}'; treating as uninstalled.", ex);
                        return RestartResult.ServiceNotFound;
                    }
                    throw;
                }

                if (stopEntryStatus != ServiceControllerStatus.Stopped)
                {
                    try
                    {
                        _logger?.Debug($"Issuing Stop command for service '{serviceName}' (current status: {stopEntryStatus}).");
                        controller.Stop();
                        var stopRemaining = timeout - stopwatch.Elapsed;
                        if (stopRemaining <= TimeSpan.Zero)
                        {
                            _logger?.Error($"Timeout expired before wait could begin for service '{serviceName}' to reach Stopped state.");
                            throw new System.TimeoutException(
                                $"Timeout expired before the wait for service '{serviceName}' to reach Stopped could begin. " +
                                "The Stop command was issued; the service is stopping and will not be restarted by this run.");
                        }

                        try
                        {
                            controller.WaitForStatus(ServiceControllerStatus.Stopped, stopRemaining);
                            _logger?.Debug($"Service '{serviceName}' successfully reached Stopped state.");
                        }
                        catch (System.ServiceProcess.TimeoutException ex)
                        {
                            _logger?.Error($"Service '{serviceName}' failed to reach Stopped state within {stopRemaining}.");
                            throw new System.TimeoutException(
                                $"Service '{serviceName}' did not reach Stopped within {stopRemaining}.", ex);
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                    {
                        if (IsGone(ex))
                        {
                            _logger?.Warn($"Stop command failed for '{serviceName}'; treating as uninstalled.", ex);
                            return RestartResult.ServiceNotFound;
                        }
                        if (!IsTransitional(ex)) throw;

                        // Fallback: the SCM returned a transitional error code (the service entered or left a pending state between our check and the call)
                        _logger?.Warn($"Direct Stop operation failed for '{serviceName}'; entering transitional error recovery.", ex);
                        var transitionalResult = HandleTransitionalError(serviceName, controller, ServiceControllerStatus.Stopped, timeout - stopwatch.Elapsed);
                        if (transitionalResult.HasValue) return transitionalResult.Value;
                    }
                }
                else
                {
                    _logger?.Debug($"Service '{serviceName}' is already Stopped; skipping stop phase.");
                }

                // 3. Start phase
                try
                {
                    controller.Refresh();
                    if (controller.Status == ServiceControllerStatus.Running)
                    {
                        _logger?.Info($"Service '{serviceName}' is already Running; no start required.");
                        return RestartResult.Restarted; // already running, nothing left to do
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                {
                    if (IsGone(ex))
                    {
                        _logger?.Warn($"Start-phase initial status check failed for '{serviceName}'; treating as uninstalled.", ex);
                        return RestartResult.ServiceNotFound;
                    }
                    throw;
                }

                try
                {
                    _logger?.Debug($"Issuing Start command for service '{serviceName}'.");
                    controller.Start();
                    var remaining = timeout - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                    {
                        _logger?.Error($"Timeout expired before wait could begin for service '{serviceName}' to reach Running state.");
                        throw new System.TimeoutException(
                            $"Timeout expired before the wait for service '{serviceName}' to reach Running could begin. " +
                            "The Start command was issued; the service may still complete the transition.");
                    }

                    try
                    {
                        WaitForRunningOrStopped(serviceName, controller, remaining);
                        _logger?.Debug($"Service '{serviceName}' successfully reached Running state.");
                    }
                    catch (System.ServiceProcess.TimeoutException ex)
                    {
                        _logger?.Error($"Service '{serviceName}' failed to reach Running state within {remaining}.");
                        throw new System.TimeoutException(
                            $"Service '{serviceName}' did not reach Running within {remaining}.", ex);
                    }

                    return RestartResult.Restarted;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                {
                    if (IsGone(ex))
                    {
                        _logger?.Warn($"Start command failed for '{serviceName}'; treating as uninstalled.", ex);
                        return RestartResult.ServiceNotFound;
                    }
                    if (!IsTransitional(ex)) throw;

                    // Fallback: the SCM returned a transitional error code (the service entered or left a pending state between our check and the call)
                    _logger?.Warn($"Direct Start operation failed for '{serviceName}'; entering transitional error recovery.", ex);
                    var transitionalResult = HandleTransitionalError(serviceName, controller, ServiceControllerStatus.Running, timeout - stopwatch.Elapsed);
                    if (transitionalResult.HasValue) return transitionalResult.Value;
                    return RestartResult.Restarted;
                }
            }
        }

        /// <summary>
        /// Determines whether the specified service status represents a transitional (pending) state.
        /// </summary>
        /// <param name="status">The <see cref="ServiceControllerStatus"/> to evaluate.</param>
        /// <returns>
        /// <c>true</c> if the service is currently in a "Pending" state (Start, Stop, Continue, or Pause);
        /// otherwise, <c>false</c>.
        /// </returns>
        private bool IsPendingState(ServiceControllerStatus status)
        {
            return status == ServiceControllerStatus.StartPending ||
                   status == ServiceControllerStatus.StopPending ||
                   status == ServiceControllerStatus.ContinuePending ||
                   status == ServiceControllerStatus.PausePending;
        }

        /// <summary>
        /// Waits for the service to reach <see cref="ServiceControllerStatus.Running"/> in slices of
        /// <see cref="AppConfig.ServiceRestarterPollIntervalMs"/>, and ends the wait at once when the service
        /// lands on <see cref="ServiceControllerStatus.Stopped"/> between two slices.
        /// </summary>
        /// <param name="serviceName">Windows Service name.</param>
        /// <param name="controller">The <see cref="IServiceControllerWrapper"/> instance to wait on.</param>
        /// <param name="timeout">The maximum <see cref="TimeSpan"/> to wait for <see cref="ServiceControllerStatus.Running"/>.</param>
        /// <exception cref="System.ServiceProcess.TimeoutException">
        /// Thrown if the service reaches neither <see cref="ServiceControllerStatus.Running"/> nor
        /// <see cref="ServiceControllerStatus.Stopped"/> within <paramref name="timeout"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown if the service stops during its start. It carries no SCM error code, so the
        /// transitional and "service gone" filters of the callers rethrow it.
        /// </exception>
        /// <remarks>
        /// A service that fails during its start goes from <see cref="ServiceControllerStatus.StartPending"/> to
        /// <see cref="ServiceControllerStatus.Stopped"/> and cannot leave it by itself, so a single
        /// <see cref="IServiceControllerWrapper.WaitForStatus"/> for the whole budget would hold the restarter
        /// until the budget expires and report a timeout instead of the failed start.
        /// </remarks>
        private void WaitForRunningOrStopped(string serviceName, IServiceControllerWrapper controller, TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            var pollInterval = TimeSpan.FromMilliseconds(AppConfig.ServiceRestarterPollIntervalMs);

            while (true)
            {
                var remaining = timeout - stopwatch.Elapsed;
                try
                {
                    controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromTicks(Math.Max(0, Math.Min(remaining.Ticks, pollInterval.Ticks))));
                    return;
                }
                catch (System.ServiceProcess.TimeoutException)
                {
                    if (stopwatch.Elapsed >= timeout) throw;
                }

                // A service that fails during its start lands on Stopped and cannot leave it by itself
                controller.Refresh();
                if (controller.Status == ServiceControllerStatus.Stopped)
                {
                    _logger?.Error($"Service '{serviceName}' stopped during its start instead of reaching Running state.");
                    throw new InvalidOperationException($"Service '{serviceName}' stopped during its start instead of reaching Running.");
                }
            }
        }

        /// <summary>
        /// Handles race conditions where a service enters a transitional state between
        /// a status check and a command execution.
        /// </summary>
        /// <param name="serviceName">Windows Service name.</param>
        /// <param name="controller">The <see cref="IServiceControllerWrapper"/> instance to manage.</param>
        /// <param name="targetStatus">The desired <see cref="ServiceControllerStatus"/> (typically Running or Stopped).</param>
        /// <param name="timeout">The maximum <see cref="TimeSpan"/> allowed for the entire recovery operation.</param>
        /// <returns>
        /// A <see cref="RestartResult"/> if the operation detected that the service was uninstalled or lost (<see cref="RestartResult.ServiceNotFound"/>);
        /// otherwise, <c>null</c> when the target status is successfully reached.
        /// </returns>
        /// <exception cref="System.TimeoutException">
        /// Thrown if the service fails to reach the <paramref name="targetStatus"/>
        /// before the <paramref name="timeout"/> expires.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown if <paramref name="targetStatus"/> is <see cref="ServiceControllerStatus.Running"/> and the
        /// service stops during its start.
        /// </exception>
        /// <remarks>
        /// This method uses an interrogation loop with <see cref="IServiceControllerWrapper.Refresh"/>
        /// to wait out the <see cref="InvalidOperationException"/>, <see cref="Win32Exception"/>
        /// and <see cref="System.ServiceProcess.TimeoutException"/> errors raised while the Windows SCM
        /// holds the service in a state transition. A re-probe after each failure distinguishes a service
        /// that is still transitioning from one that has been uninstalled.
        /// </remarks>
        private RestartResult? HandleTransitionalError(string serviceName, IServiceControllerWrapper controller, ServiceControllerStatus targetStatus, TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            _logger?.Debug($"Entering transitional recovery loop for service '{serviceName}' targeting state '{targetStatus}'.");

            Exception last = null;

            while (stopwatch.Elapsed < timeout)
            {
                try
                {
                    controller.Refresh();
                    var status = controller.Status;
                    if (status == targetStatus)
                    {
                        _logger?.Debug($"Transitional recovery loop confirmed service '{serviceName}' reached target state '{targetStatus}'.");
                        return null;
                    }

                    // Only re-issue the command when the service is in a stable state that will accept it.
                    // While pending, the SCM rejects the control request (ERROR_SERVICE_CANNOT_ACCEPT_CTRL) -
                    // wait the transition out instead.
                    if (!IsPendingState(status))
                    {
                        if (targetStatus == ServiceControllerStatus.Stopped)
                        {
                            _logger?.Debug($"Re-issuing Stop command for service '{serviceName}' during recovery poll.");
                            controller.Stop();
                        }
                        else if (targetStatus == ServiceControllerStatus.Running)
                        {
                            _logger?.Debug($"Re-issuing Start command for service '{serviceName}' during recovery poll.");
                            controller.Start();
                        }
                    }
                    else
                    {
                        _logger?.Debug($"Service '{serviceName}' is currently in pending state '{status}'; waiting for transition to complete.");
                    }

                    var remaining = timeout - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                    {
                        _logger?.Error($"Timeout expired while waiting for service '{serviceName}' to reach '{targetStatus}'.");
                        throw new System.TimeoutException(
                            $"Service '{serviceName}' failed to reach {targetStatus} within the timeout period. " +
                            "The service is in transition and the budget expired before the wait could begin; " +
                            "the transition may still complete.", last);
                    }

                    // A start in progress (just re-issued, or StartPending) fails at once when the service lands on Stopped
                    if (targetStatus == ServiceControllerStatus.Running
                        && (status == ServiceControllerStatus.StartPending || !IsPendingState(status)))
                    {
                        WaitForRunningOrStopped(serviceName, controller, remaining);
                    }
                    else
                    {
                        controller.WaitForStatus(targetStatus, remaining);
                    }
                    _logger?.Debug($"Service '{serviceName}' reached target state '{targetStatus}' after waiting.");
                    return null;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception || ex is System.ServiceProcess.TimeoutException)
                {
                    if (IsGone(ex))
                    {
                        _logger?.Warn($"Recovery poll failed for service '{serviceName}' while targeting '{targetStatus}'; treating as uninstalled.", ex);
                        return RestartResult.ServiceNotFound;
                    }
                    if (!IsTransitional(ex)) throw;

                    last = ex;
                    _logger?.Warn($"Transitional error poll encountered exception while targeting '{targetStatus}' for '{serviceName}'.", ex);

                    // ROBUSTNESS: Re-probe status to detect a mid-flight uninstall or deletion mark
                    try
                    {
                        controller.Refresh();
                        _ = controller.Status;
                    }
                    catch (Exception probeEx) when (probeEx is InvalidOperationException || probeEx is Win32Exception)
                    {
                        if (IsGone(probeEx))
                        {
                            _logger?.Warn($"Post-exception status probe failed for service '{serviceName}'; treating as uninstalled.", probeEx);
                            return RestartResult.ServiceNotFound;
                        }
                    }

                    // Still transitional or experiencing transient SCM access blocks; wait before the next poll
                    var remaining = timeout - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero) break;
                    Thread.Sleep((int)Math.Min(AppConfig.ServiceRestarterPollIntervalMs, remaining.TotalMilliseconds));
                }
            }

            _logger?.Error($"Transitional recovery loop exhausted full timeout waiting for service '{serviceName}' to reach '{targetStatus}'.");
            // Only the two waits above throw this type, so the last command was accepted or the service was already pending.
            var waitRanOut = last is System.ServiceProcess.TimeoutException;
            throw new System.TimeoutException(
                $"Service '{serviceName}' failed to reach {targetStatus} within the timeout period; " +
                (waitRanOut
                    ? $"the wait for {targetStatus} ran out with the budget; the transition may still complete."
                    : "the SCM did not accept a recovery command before the budget expired."), last);
        }
    }
}
