using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Service.Helpers;
using Servy.Service.Native;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Service.ProcessManagement
{
    /// <summary>
    /// Wraps a <see cref="Process"/> to allow abstraction and easier testing.
    /// </summary>
    public class ProcessWrapper : IProcessWrapper
    {
        private static readonly object ConsoleStateLock = new object();
        private readonly Process _process;
        private readonly IServyLogger _logger;
        private bool _disposed;

        #region Internal Test Seams

        /// <summary>
        /// Gets or sets the enumerator <see cref="StopTree"/> and <see cref="StopDescendants"/> resolve a
        /// process's direct children through. Defaults to <see cref="ProcessExtensions.GetChildren"/>;
        /// substituted by tests so the cascade can be handed a controlled child set, which is the only way
        /// to observe how often each enumerated child is disposed and to drive a child whose disposal throws.
        /// </summary>
        internal Func<int, DateTime, List<Process>> ChildEnumerator { get; set; } = ProcessExtensions.GetChildren;

        /// <summary>
        /// Gets or sets how <see cref="TryStopGracefullyOrKill"/> asks a process to close its main window.
        /// Defaults to <see cref="Process.CloseMainWindow"/>; substituted by tests to drive the window
        /// request's success and both of its failure arms without a process whose window call really fails.
        /// </summary>
        /// <remarks>
        /// The default forwards unchanged to <see cref="Process.CloseMainWindow"/> on the calling thread, so
        /// an unconfigured wrapper behaves exactly as it did before this seam existed.
        /// </remarks>
        internal Func<Process, bool> MainWindowCloser { get; set; } = p => p.CloseMainWindow();

        /// <summary>
        /// Gets or sets how <see cref="TryStopGracefullyOrKill"/> force-kills a process. Defaults to
        /// <see cref="Process.Kill()"/>; substituted by tests to drive the kill-failure arm.
        /// </summary>
        /// <remarks>
        /// The default forwards unchanged to <see cref="Process.Kill()"/> on the calling thread, so an
        /// unconfigured wrapper behaves exactly as it did before this seam existed. <see cref="Kill(bool)"/>
        /// keeps its own <see cref="ProcessHelper.KillProcessTree"/> call, whose failure arm is already
        /// covered.
        /// </remarks>
        internal Action<Process> ProcessKiller { get; set; } = p => p.Kill();

        /// <summary>
        /// Gets or sets how <see cref="TryStopGracefullyOrKill"/> and <see cref="Kill(bool)"/> wait for a
        /// process to exit. Defaults to <see cref="Process.WaitForExit(int)"/>; substituted by tests to drive
        /// the graceful-exit and post-kill-timeout arms deterministically.
        /// </summary>
        /// <remarks>
        /// The default forwards unchanged to <see cref="Process.WaitForExit(int)"/> with the same timeout, on
        /// the calling thread, so an unconfigured wrapper behaves exactly as it did before this seam existed.
        /// The public <see cref="WaitForExit(int)"/> member is deliberately not routed through it.
        /// </remarks>
        internal Func<Process, int, bool> ExitWaiter { get; set; } = (p, ms) => p.WaitForExit(ms);

        /// <summary>
        /// Gets or sets the console calls <see cref="SendCtrlC"/> delivers a CTRL+C through.
        /// Defaults to <see cref="ConsoleCtrlNative"/>; substituted by tests so the attach, signal and
        /// detach sequence and each of its failure arms can be observed without a real
        /// <c>GenerateConsoleCtrlEvent</c>, which would reach the test host's own console group.
        /// </summary>
        /// <remarks>
        /// The default forwards every member unchanged to <see cref="NativeMethods"/> and
        /// <see cref="Marshal.GetLastWin32Error"/>, with the same arguments, in the same order and on
        /// the calling thread, so an unconfigured wrapper behaves exactly as it did before this seam
        /// existed.
        /// </remarks>
        internal IConsoleCtrlNative ConsoleNative { get; set; } = new ConsoleCtrlNative();

        #endregion

        /// <summary>
        /// Initializes a new instance of the <see cref="ProcessWrapper"/> class with the specified <see cref="ProcessStartInfo"/>.
        /// </summary>
        /// <param name="psi">The process start information.</param>
        /// <param name="logger">The logger.</param>
        public ProcessWrapper(ProcessStartInfo psi, IServyLogger logger)
        {
            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _logger = logger;
        }

        #region Properties and Events

        /// <inheritdoc />
        public event DataReceivedEventHandler OutputDataReceived
        {
            add
            {
                ThrowIfDisposed();
                _process.OutputDataReceived += value;
            }
            remove
            {
                ThrowIfDisposed();
                _process.OutputDataReceived -= value;
            }
        }

        /// <inheritdoc />
        public event DataReceivedEventHandler ErrorDataReceived
        {
            add
            {
                ThrowIfDisposed();
                _process.ErrorDataReceived += value;
            }
            remove
            {
                ThrowIfDisposed();
                _process.ErrorDataReceived -= value;
            }
        }

        /// <inheritdoc />
        public event EventHandler Exited
        {
            add
            {
                ThrowIfDisposed();
                _process.Exited += value;
            }
            remove
            {
                ThrowIfDisposed();
                _process.Exited -= value;
            }
        }

        /// <inheritdoc />
        public int Id
        {
            get
            {
                ThrowIfDisposed();
                return _process.Id;
            }
        }

        /// <inheritdoc />
        public bool HasExited
        {
            get
            {
                ThrowIfDisposed();
                return _process.HasExited;
            }
        }

        /// <inheritdoc />
        public int ExitCode
        {
            get
            {
                ThrowIfDisposed();
                return _process.ExitCode;
            }
        }

        /// <inheritdoc />
        public bool EnableRaisingEvents
        {
            get
            {
                ThrowIfDisposed();
                return _process.EnableRaisingEvents;
            }
            set
            {
                ThrowIfDisposed();
                _process.EnableRaisingEvents = value;
            }
        }

        /// <inheritdoc />
        public DateTime StartTime
        {
            get
            {
                ThrowIfDisposed();
                return _process.StartTime;
            }
        }

        /// <inheritdoc />
        public ProcessPriorityClass PriorityClass
        {
            get
            {
                ThrowIfDisposed();
                return _process.PriorityClass;
            }
            set
            {
                ThrowIfDisposed();
                _process.PriorityClass = value;
            }
        }

        /// <inheritdoc />
        public IntPtr ProcessorAffinity
        {
            get
            {
                ThrowIfDisposed();
                return _process.ProcessorAffinity;
            }
            set
            {
                ThrowIfDisposed();
                _process.ProcessorAffinity = value;
            }
        }

        /// <inheritdoc />
        public ProcessStartInfo StartInfo
        {
            get
            {
                ThrowIfDisposed();
                return _process.StartInfo;
            }
        }

        /// <inheritdoc />
        public Process UnderlyingProcess
        {
            get
            {
                ThrowIfDisposed();
                return _process;
            }
        }

        #endregion

        /// <inheritdoc />
        public bool Start()
        {
            ThrowIfDisposed();
            return _process.Start();
        }

        /// <inheritdoc />
        public async Task<bool> WaitAndCheckStillRunningAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            var sw = Stopwatch.StartNew();

            while (sw.Elapsed < timeout)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (_process.HasExited)
                    return false; // process exited before becoming healthy

                await Task.Delay(AppConfig.WaitForExitOrTimeoutDelayMs, cancellationToken);
            }

            return !_process.HasExited;
        }

        /// <inheritdoc />
        public bool? Stop(int timeoutMs)
        {
            ThrowIfDisposed();
            return TryStopGracefullyOrKill(_process, timeoutMs: timeoutMs, postKillWaitMs: AppConfig.DefaultPostKillWaitMs);
        }

        /// <summary>
        /// Attempts to gracefully stop a process via Ctrl+C and CloseMainWindow, falling back to a forced kill.
        /// </summary>
        /// <param name="process">The target process.</param>
        /// <param name="timeoutMs">The timeout in milliseconds to wait for a graceful exit.</param>
        /// <param name="postKillWaitMs">The timeout in milliseconds to wait after a forced kill is issued.</param>
        /// <returns>
        /// <see langword="null"/> if the process was already dead;
        /// <see langword="true"/> if the process stopped gracefully;
        /// <see langword="false"/> if the process had to be forcefully killed.
        /// </returns>
        private bool? TryStopGracefullyOrKill(Process process, int timeoutMs, int postKillWaitMs)
        {
            try
            {
                // Force the underlying .NET wrapper to drop its cached state and
                // query the Windows kernel directly for the true, real-time handle status.
                process.Refresh();

                if (process.HasExited)
                {
                    return null;
                }
            }
            catch (InvalidOperationException)
            {
                // Process handle has been closed/disposed or is no longer associated with an active OS process.
                return null;
            }

            bool? sent = SendCtrlC(process);
            if (!sent.HasValue)
            {
                return null;
            }

            if (!sent.Value)
            {
                try
                {
                    sent = MainWindowCloser(process);
                }
                catch (InvalidOperationException ex) when (process.HasExited)
                {
                    // Truly dead between Ctrl+C and CloseMainWindow.
                    _logger?.Debug($"CloseMainWindow noted process exit for '{process.Format()}': {ex.Message}");
                    return null;
                }
                catch (Exception ex)
                {
                    // Window operation failed but process is still alive - fall through to force-kill.
                    _logger?.Warn($"CloseMainWindow failed for '{process.Format()}': {ex.Message}. Falling through to force-kill.");
                    sent = false;
                }
            }

            if (sent.Value && ExitWaiter(process, timeoutMs))
            {
                return true;
            }

            // Force kill
            _logger?.Info($"Graceful shutdown not supported or timed out. Forcing kill: {process.Format()}");

            try
            {
                ProcessKiller(process);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Kill failed for '{process.Format()}': {ex.Message}");
            }

            if (!ExitWaiter(process, postKillWaitMs))
            {
                _logger?.Warn($"Process '{process.Format()}' killed, but did not exit within {postKillWaitMs / (double)AppConfig.MillisecondsPerSecond}s.");
            }

            return false;
        }

        /// <summary>
        /// Stops the specified process and all its descendant processes.
        /// </summary>
        /// <param name="process">Process.</param>
        /// <param name="timeoutMs">Timeout in Milliseconds.</param>
        private void StopTree(Process process, int timeoutMs)
        {
            var parentPid = 0;
            var parentStartTime = DateTime.MinValue;
            try
            {
                parentPid = process.Id;
                parentStartTime = process.StartTime;
            }
            catch (Exception ex)
            {
                _logger?.Warn($"StopTree could not read process PID/StartTime (descendant enumeration may be incomplete): {ex.Message}");
            }

            // 1. RECURSION: Hunt down grandchildren first
            List<Process> children;
            try
            {
                children = ChildEnumerator(parentPid, parentStartTime);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Descendant enumeration for PID {parentPid} failed; skipping sub-tree stop: {ex.Message}");
                children = new List<Process>();
            }

            // The finally below owns the whole enumerated set, including the children this loop never
            // reaches when the cascade throws, so the loop body must not dispose its own child as well.
            try
            {
                foreach (var child in children)
                {
                    _logger?.Info($"Cascading stop to deeper descendant: {child.Format()}...");
                    StopTree(child, timeoutMs);
                }
            }
            finally
            {
                foreach (var child in children)
                {
                    try { child.Dispose(); }
                    catch (Exception ex) { _logger?.Debug($"Failed to dispose enumerated child handle: {ex.Message}"); }
                }
            }

            // 2. TERMINATION: Kill the current node now that its children are dead
            _logger?.Info($"Terminating node: {process.Format()}");

            bool? result = TryStopGracefullyOrKill(process, timeoutMs, AppConfig.DefaultPostKillWaitMs);

            if (result == null)
            {
                _logger?.Info($"Process '{process.Format()}' has already exited.");
            }
            else if (result == true)
            {
                int? exitCode = null;
                try
                {
                    exitCode = process.ExitCode;
                }
                catch (InvalidOperationException)
                {
                    // Process was attached/enumerated externally (e.g., via PID enumeration in GetChildren)
                    // and not started directly by this .NET Process instance.
                }

                if (exitCode.HasValue)
                {
                    _logger?.Info($"Process '{process.Format()}' canceled with code {exitCode.Value}.");
                }
                else
                {
                    _logger?.Info($"Process '{process.Format()}' canceled gracefully.");
                }
            }
            else
            {
                _logger?.Info($"Process '{process.Format()}' terminated.");
            }
        }

        /// <inheritdoc />
        public void StopDescendants(int parentPid, DateTime parentStartTime, int timeoutMs)
        {
            ThrowIfDisposed();

            if (parentPid <= 0 || parentStartTime == DateTime.MinValue)
            {
                _logger?.Warn("Descendant sweep skipped: the parent PID/StartTime could not be captured, so orphans (if any) were not enumerated.");
                return;
            }

            _logger?.Info($"Scanning for top-level descendants of PID {parentPid}...");

            List<Process> children;
            try
            {
                children = ChildEnumerator(parentPid, parentStartTime);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Descendant enumeration for PID {parentPid} failed; skipping cascaded stop: {ex.Message}");
                return;
            }

            if (children.Count == 0)
            {
                _logger?.Info($"No active descendants found for PID {parentPid}.");
                return;
            }

            // The finally below owns the whole enumerated set, including the children this loop never
            // reaches when the cascade throws, so the loop body must not dispose its own child as well.
            try
            {
                foreach (var child in children)
                {
                    _logger?.Info($"Found descendant: {child.Format()}. Initiating cascaded kill...");
                    StopTree(child, timeoutMs);
                }
            }
            finally
            {
                foreach (var child in children)
                {
                    try { child.Dispose(); }
                    catch (Exception ex) { _logger?.Debug($"Failed to dispose enumerated child handle: {ex.Message}"); }
                }
            }
        }

        /// <inheritdoc />
        public string Format()
        {
            ThrowIfDisposed();
            return _process.Format();
        }

        /// <inheritdoc />
        public bool Kill(bool entireProcessTree = false)
        {
            ThrowIfDisposed();
            try
            {
                if (_process.HasExited) return true;
                ProcessHelper.KillProcessTree(_process);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Kill failed for '{_process.Format()}': {ex.Message}");
                return false;
            }

            if (!ExitWaiter(_process, AppConfig.DefaultPostKillWaitMs))
            {
                _logger?.Warn($"Process '{_process.Format()}' killed, but did not exit within {AppConfig.DefaultPostKillWaitMs / (double)AppConfig.MillisecondsPerSecond}s.");
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        public bool WaitForExit(int milliseconds)
        {
            ThrowIfDisposed();
            if (_process.HasExited) return true;
            return _process.WaitForExit(milliseconds);
        }

        /// <inheritdoc />
        public void WaitForExit()
        {
            ThrowIfDisposed();
            _process.WaitForExit();
        }

        /// <inheritdoc />
        public void BeginOutputReadLine()
        {
            ThrowIfDisposed();
            _process.BeginOutputReadLine();
        }

        /// <inheritdoc />
        public void BeginErrorReadLine()
        {
            ThrowIfDisposed();
            _process.BeginErrorReadLine();
        }

        /// <inheritdoc />
        public void CancelOutputRead()
        {
            ThrowIfDisposed();
            _process.CancelOutputRead();
        }

        /// <inheritdoc />
        public void CancelErrorRead()
        {
            ThrowIfDisposed();
            _process.CancelErrorRead();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Releases unmanaged and optionally managed resources.
        /// </summary>
        /// <param name="disposing">
        /// <see langword="true"/> when called from <see cref="Dispose()"/>. This type has no finalizer,
        /// so it is never <see langword="false"/>; the parameter exists for derived types to override.
        /// </param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            if (disposing)
            {
                _process.Dispose();
            }

            _disposed = true;
        }

        /// <summary>
        /// Throws an <see cref="ObjectDisposedException"/> if this instance has already been disposed.
        /// </summary>
        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ProcessWrapper));
        }

        /// <summary>
        /// Classifies a Win32 error code returned from an <c>AttachConsole</c> call into a signal outcome.
        /// </summary>
        /// <param name="error">The Win32 error code returned by <see cref="Marshal.GetLastWin32Error"/>.</param>
        /// <returns>
        /// <see langword="true"/> if the process shares a console (e.g., <see cref="Errors.ERROR_PIPE_NOT_CONNECTED"/>);
        /// <see langword="false"/> if the attach failed due to handle issues (<see cref="Errors.ERROR_INVALID_HANDLE"/>, <see cref="Errors.ERROR_GEN_FAILURE"/>) or unexpected error conditions;
        /// <see langword="null"/> if the target process has already exited (<see cref="Errors.ERROR_INVALID_PARAMETER"/>).
        /// </returns>
        internal static bool? ClassifyAttachFailure(int error)
        {
            switch (error)
            {
                case Errors.ERROR_PIPE_NOT_CONNECTED:
                    return true;

                case Errors.ERROR_INVALID_HANDLE:
                case Errors.ERROR_GEN_FAILURE:
                    return false;

                case Errors.ERROR_INVALID_PARAMETER:
                    return null;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Attempts to send a CTRL+C signal to a console-based process to initiate a graceful shutdown.
        /// </summary>
        /// <param name="process">The native process to which the signal will be sent.</param>
        /// <returns>
        /// <see langword="true"/> if the signal was successfully generated, or if the process shares a console
        /// the service cannot attach to (<see cref="Errors.ERROR_PIPE_NOT_CONNECTED"/>), in which case no signal is
        /// generated here and the process is assumed to have received the root wrapper's earlier broadcast;
        /// <see langword="false"/> if the process does not have a console or the signal could not be sent;
        /// <see langword="null"/> if the process has already exited.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method temporarily attaches the current process to the target's console using the Win32
        /// <c>AttachConsole</c> API. While attached, it uses <c>GenerateConsoleCtrlEvent</c> to broadcast
        /// the CTRL_C_EVENT to the console group.
        /// </para>
        /// <para>
        /// <b>Safety:</b> To prevent the calling service from terminating itself when the signal is broadcast,
        /// the service's own Ctrl+C handler is suppressed using <c>SetConsoleCtrlHandler(null, true)</c>
        /// before the signal is generated, and the same ignore flag is re-asserted afterwards rather than
        /// cleared, because ignoring Ctrl+C is the service's steady state (set in <c>OnStart</c>).
        /// </para>
        /// </remarks>
        private bool? SendCtrlC(Process process)
        {
            // ConsoleStateLock serializes Ctrl+C delivery inside THIS service wrapper process (main child, hooks
            // and the descendant cascade). FreeConsole/AttachConsole/SetConsoleCtrlHandler are
            // process-wide state, so two signals in flight at once would corrupt each other. Other
            // Servy services run in their own Servy.Service.exe process and need no coordination.
            lock (ConsoleStateLock)
            {
                // ALWAYS free the console first to prevent stale locks from previous iterations
                _ = ConsoleNative.FreeConsole();

                if (!ConsoleNative.AttachConsole(process.Id))
                {
                    int error = ConsoleNative.GetLastWin32Error();   // must be first - HasExited clobbers the last-error slot

                    // Double check if the process has actually exited under our feet.
                    // If the process is dead, any attach failure means it's already gone.
                    if (process.HasExited)
                    {
                        return null;
                    }

                    bool? outcome = ClassifyAttachFailure(error);

                    if (error == Errors.ERROR_PIPE_NOT_CONNECTED)
                    {
                        // No signal is generated here: the process shares the root's console, so it has
                        // already received the broadcast Service.cs sends to the root wrapper first.
                        // The 'true' returned below therefore means "assumed already signalled", which is
                        // why the caller is allowed to wait out the graceful timeout.
                        _logger?.Info($"Process '{process.Format()}' shares a console group. Awaiting graceful shutdown...");
                    }
                    else if (outcome == false)
                    {
                        _logger?.Warn($"Sending Ctrl+C: Failed to attach to '{process.Format()}': {new Win32Exception(error).Message} (Error: {error})");
                    }

                    return outcome;
                }

                // CRITICAL: Make sure Ctrl+C is ignored in the calling process (the service) before the signal
                // is generated. Passing 'null' as the handler and 'true' as the add flag tells the OS to ignore
                // CTRL_C_EVENT for this specific process. The flag is not undone afterwards: the finally block
                // below re-asserts it, because ignoring Ctrl+C is the service's steady state (set in OnStart).
                if (!ConsoleNative.SetConsoleCtrlHandler(IntPtr.Zero, true))
                {
                    int error = ConsoleNative.GetLastWin32Error();
                    _logger?.Error($"Failed to suppress console control handlers in the service (Win32 Error: {error}). Aborting signal to prevent service self-termination.");
                    _ = ConsoleNative.FreeConsole();
                    return false;
                }

                try
                {
                    // CRITICAL: Yield to the OS to allow the handler registration
                    // and console attachment to propagate through conhost.exe before firing the event.
                    Thread.Sleep(AppConfig.ConsoleAttachYieldMs);

                    // Don't call GenerateConsoleCtrlEvent immediately after SetConsoleCtrlHandler.
                    // A delay was observed as of Windows 10, version 2004 and Windows Server 2019.
                    // The Win32 API Trap:
                    // CTRL_C_EVENT: This signal cannot be limited to a specific process group.
                    // If dwProcessGroupId is nonzero, this function will succeed, but
                    // the CTRL + C signal will not be received by processes within
                    // the specified process group.
                    // So passing the specific process group ID instead of 0 will not work.
                    if (!ConsoleNative.GenerateConsoleCtrlEvent(CtrlEvents.CTRL_C_EVENT, 0))
                    {
                        int error = ConsoleNative.GetLastWin32Error();
                        _logger?.Warn(
                            $"GenerateConsoleCtrlEvent failed for '{process.Format()}': " +
                            $"{new Win32Exception(error).Message} (Error: {error}). " +
                            $"Falling through to CloseMainWindow / force-kill.");
                        return false;
                    }

                    _logger?.Info($"Sent Ctrl+C to process '{process.Format()}'.");
                }
                finally
                {
                    // Detach from the child's console
                    _ = ConsoleNative.FreeConsole();

                    // Re-assert the service's own ignore flag (set in OnStart) - the service must not be
                    // killable by a console control event outside of child-process creation.
                    if (!ConsoleNative.SetConsoleCtrlHandler(IntPtr.Zero, true))
                    {
                        int error = ConsoleNative.GetLastWin32Error();
                        _logger?.Error($"Failed to re-assert the service's console control handler (Win32 Error: {error}).");
                    }
                }

                return true;
            }
        }
    }
}
