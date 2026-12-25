using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Manager.Config;
using Servy.Manager.Design;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Manager.Utils;
using Servy.UI;
using Servy.UI.Commands;
using Servy.UI.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using static Servy.Manager.Utils.LogTailer;

namespace Servy.Manager.ViewModels
{
    /// <summary>
    /// ViewModel for the Console view, responsible for real-time log tailing,
    /// service monitoring, and log filtering.
    /// </summary>
    public class ConsoleViewModel : MonitoringViewModelBase
    {
        #region Fields

        private readonly IServiceRepository _serviceRepository;
        private readonly IMessageBoxService _messageBoxService;

        // Controls console log filter debouncing
        private CancellationTokenSource _logFilterCts;
        // Controls the lifecycle of the background LogTailer streams
        private CancellationTokenSource _tailingCts;

        private string _consoleSearchText;
        private readonly int _maxLines;
        private string _stdoutPath;
        private string _stderrPath;
        private int _currentSessionId = 0; // Track the "active" switch request
        private volatile bool _isPaused;
        private volatile bool _isSwitchingService; // Set from a new selection until its logs are loaded

        // Paused consoles of the services that are not shown, by service name (Windows ignores its case)
        private readonly Dictionary<string, ConsolePausedState> _pausedStates =
            new Dictionary<string, ConsolePausedState>(StringComparer.OrdinalIgnoreCase);
        // The names in _pausedStates, from the least to the most recently used
        private readonly List<string> _pausedStateOrder = new List<string>();
        private readonly int _maxPausedServices;
        // Paused state of the selected service until it is restored; from then on, the console itself has it
        private ConsolePausedState _pendingPausedState;

        // How far each log was read when the console was paused
        private LogCheckpoint _pausedStdoutCheckpoint;
        private LogCheckpoint _pausedStderrCheckpoint;

        private readonly IAppConfiguration _appConfig;

        // Active tailers and their handlers to prevent memory leaks during service switching
        private LogTailer _activeStdoutTailer;
        private NewLinesHandler _stdoutTailerHandler;

        private LogTailer _activeStderrTailer;
        private NewLinesHandler _stderrTailerHandler;

        #endregion

        #region Events

        /// <summary>
        /// Occurs when the view should scroll to the bottom.
        /// Boolean parameter indicates if the scroll is a "forced" reset (e.g., after clearing search).
        /// </summary>
        public event Action<bool> RequestScroll;

        /// <summary>
        /// Occurs when a paused console is left for another service, while its lines are still shown.
        /// The view adds the first line in view and the selected lines to the state.
        /// </summary>
        public event Action<ConsolePausedState> PausedStateSaving;

        /// <summary>
        /// Occurs when the lines and the paused state of a service are back after a return to it.
        /// The view selects the selected lines again and scrolls back to the first line in view.
        /// </summary>
        public event Action<ConsolePausedState> PausedStateRestored;

        #endregion

        #region Properties - Log Data

        /// <summary>
        /// Gets the full collection of log lines received from the service.
        /// </summary>
        public BulkObservableCollection<LogLine> RawLines { get; } = new BulkObservableCollection<LogLine>();

        /// <summary>
        /// Gets the filtered view of log lines based on the <see cref="ConsoleSearchText"/>.
        /// </summary>
        public ICollectionView VisibleLines { get; }

        /// <summary>
        /// Gets or sets the text used to filter the console logs.
        /// Triggering a refresh on the <see cref="VisibleLines"/> and requesting a scroll if cleared.
        /// </summary>
        public string ConsoleSearchText
        {
            get => _consoleSearchText;
            set
            {
                if (_consoleSearchText == value) return;
                _consoleSearchText = value;
                OnPropertyChanged(nameof(ConsoleSearchText));

                // Trigger debounced refresh instead of immediate refresh
                _ = ApplyFilterWithDebounceAsync();
            }
        }

        /// <summary>
        /// Gets a value indicating whether log tailing is currently paused due to active UI selection.
        /// </summary>
        public bool IsPaused => _isPaused;

        #endregion

        #region Properties - Service Data

        private ConsoleService _selectedService;

        /// <summary>
        /// Gets or sets the currently selected service for console monitoring.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>WARNING:</b> This setter has significant side effects and is NOT a lightweight operation.
        /// Setting this property triggers the following:
        /// </para>
        /// <list type="number">
        /// <item>
        /// <description><b>State Capture:</b> Synchronizes internal <c>_stdoutPath</c> and <c>_stderrPath</c> fields.</description>
        /// </item>
        /// <item>
        /// <description><b>Pause Reset:</b> Returns to live tailing, so a pause never carries over to another service (issue #8628).
        /// The paused state of the previous service is kept, and restored when it is selected again (issue #8633),
        /// for up to <see cref="IAppConfiguration.ConsoleMaxPausedServices"/> services besides the one on screen (issues #8634 and #8647).</description>
        /// </item>
        /// <item>
        /// <description><b>File I/O:</b> Initiates <see cref="SwitchServiceAsync"/>, which clears the current log buffer,
        /// performs asynchronous disk reads to load history, and starts new background tailing tasks.</description>
        /// </item>
        /// <item>
        /// <description><b>Timer Orchestration:</b> Restarts the console state polling loop by calling
        /// <see cref="MonitoringViewModelBase.StopMonitoring"/> and <see cref="MonitoringViewModelBase.StartMonitoring"/>, resetting the cancellation tokens.</description>
        /// </item>
        /// </list>
        /// </remarks>
        public ConsoleService SelectedService
        {
            get => _selectedService;
            set
            {
                if (ReferenceEquals(_selectedService, value)) return;

                // Saved first, because a refreshed list selects a new item of the same service.
                // Evicted last, so a service is never evicted by the return to it.
                SavePausedState();
                _pendingPausedState = TakePausedState(value);
                EvictPausedStates();

                _selectedService = value;
                _stdoutPath = value?.StdoutPath;
                _stderrPath = value?.StderrPath;
                OnPropertyChanged(nameof(SelectedService));
                SetPidText(value); // value may be null; SetPidText already falls back to NotAvailable
                CopyPidCommand.RaiseCanExecuteChanged();

                _isSwitchingService = true;
                ResetPaused();

                // Safe fire-and-forget
                _ = SwitchServiceAsync(_stdoutPath, _stderrPath);

                StopMonitoring();
                StartMonitoring();
            }
        }

        #endregion

        #region Commands

        /// <summary>
        /// Command to clear selection and resume log tailing.
        /// </summary>
        public ICommand ClearSelectionCommand { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleViewModel"/> class.
        /// Sets up log filtering and refresh timers.
        /// </summary>
        /// <param name="serviceRepository">Repository for service data access.</param>
        /// <param name="serviceCommands">Commands for service operations.</param>
        /// <param name="messageBoxService">Service used to display modal user dialogs.</param>
        /// <param name="appConfig">Application configuration settings.</param>
        /// <param name="cursorService">Service used to control the cursor state.</param>
        /// <param name="uiDispatcher">Dispatcher for UI thread operations.</param>
        public ConsoleViewModel(
            IServiceRepository serviceRepository,
            IServiceCommands serviceCommands,
            IMessageBoxService messageBoxService,
            IAppConfiguration appConfig,
            ICursorService cursorService,
            IUiDispatcher uiDispatcher
            ) : base(cursorService, uiDispatcher, serviceCommands)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _messageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            ClearSelectionCommand = new RelayCommand<object>(_ => SetPaused(false));

            // Capture while on the UI thread during creation
            _maxLines = _appConfig.ConsoleMaxLines;
            _maxPausedServices = _appConfig.ConsoleMaxPausedServices;

            InitTimer();

            VisibleLines = new ListCollectionView(RawLines)
            {
                Filter = (obj) =>
                {
                    if (string.IsNullOrWhiteSpace(ConsoleSearchText)) return true;
                    var line = obj as LogLine;
                    return line?.Text.IndexOf(ConsoleSearchText, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            };
        }

        /// <summary>
        /// Design-Time constructor.
        /// </summary>
        public ConsoleViewModel() : this(
            new UI.Design.DesignTimeServiceRepository(),
            new DesignTimeServiceCommands(),
            new UI.Design.DesignTimeMessageBoxService(),
            new DesignTimeAppConfig(),
            new UI.Design.DesignTimeCursorService(),
            new UI.Design.DesignTimeUiDispatcher()
            )
        { }

        #endregion

        #region MonitoringViewModelBase Implementation

        /// <inheritdoc />
        protected override ServiceItemBase SelectedServiceItem => SelectedService;

        /// <inheritdoc />
        protected override int RefreshIntervalMs => _appConfig.ConsoleRefreshIntervalMs;

        /// <inheritdoc />
        protected override ServiceItemBase CreateServiceItem(Service service)
        {
            return new ConsoleService { Name = service?.Name, Pid = service?.Pid };
        }

        /// <inheritdoc />
        protected override void ResetMonitoringState()
        {
            ResetConsole();
        }

        /// <inheritdoc />
        protected override async Task ApplyTickAsync(ServiceItemBase selection, CancellationToken token)
        {
            var currentSelection = (ConsoleService)selection;
            var serviceDto = await _serviceRepository.GetServiceConsoleStateAsync(currentSelection.Name, token);
            var stateSnapshot = serviceDto?.Clone();

            // Drop this tick if the user switched services while we were awaiting the DB call.
            if (!ReferenceEquals(currentSelection, _selectedService) || token.IsCancellationRequested) return;

            if (stateSnapshot?.Pid == null)
            {
                _pendingPausedState = null;
                if (currentSelection.Pid != null)      // only act on the running -> stopped transition
                {
                    ResetConsole();
                    currentSelection.Pid = null;
                    currentSelection.StdoutPath = null;
                    currentSelection.StderrPath = null;
                    CopyPidCommand.RaiseCanExecuteChanged();
                }
                return;
            }

            if (currentSelection.Pid != stateSnapshot.Pid
                || !string.Equals(_stdoutPath, stateSnapshot.ActiveStdoutPath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(_stderrPath, stateSnapshot.ActiveStderrPath, StringComparison.OrdinalIgnoreCase))
            {
                // The lines of a paused console belong to the process or the logs that are gone
                ResetPaused();

                // Not for a state that is still being restored: a new list item has no paths yet, but its saved state fits
                if (_pendingPausedState != null && !IsStateOf(_pendingPausedState, stateSnapshot))
                {
                    _pendingPausedState = null;
                }

                currentSelection.Pid = stateSnapshot.Pid;
                _stdoutPath = stateSnapshot.ActiveStdoutPath;
                _stderrPath = stateSnapshot.ActiveStderrPath;
                currentSelection.StdoutPath = stateSnapshot.ActiveStdoutPath;
                currentSelection.StderrPath = stateSnapshot.ActiveStderrPath;

                _ = SwitchServiceAsync(stateSnapshot.ActiveStdoutPath, stateSnapshot.ActiveStderrPath);
                CopyPidCommand.RaiseCanExecuteChanged();
                SetPidText(currentSelection);
            }
            else if (_isPaused)
            {
                await LeavePauseIfLogsAreLostAsync(token);
            }
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Waits for the configured debounce delay (<see cref="IAppConfiguration.SearchDebounceDelayMs"/>)
        /// after the last keystroke before refreshing the visible lines collection to prevent UI jank.
        /// </summary>
        private async Task ApplyFilterWithDebounceAsync()
        {
            // Thread-safe CTS swap for debouncing
            var newCts = new CancellationTokenSource();
            var oldCts = Interlocked.Exchange(ref _logFilterCts, newCts);
            Helpers.Helper.CancelAndDisposeSafely(oldCts);

            var token = newCts.Token;

            try
            {
                // Wait for the user to stop typing
                await Task.Delay(_appConfig.SearchDebounceDelayMs, token);

                // Return to the UI thread to refresh the View safely via the injected abstraction.
                // The abstraction inherently protects against null dispatchers during shutdown.
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        VisibleLines.Refresh();

                        // If the search is cleared, trigger a scroll to the bottom
                        // Request the scroll AFTER the refresh is processed by the CollectionView
                        if (string.IsNullOrWhiteSpace(ConsoleSearchText))
                        {
                            RequestScroll?.Invoke(true);
                        }
                    }
                }, DispatcherPriority.Background);
            }
            catch (OperationCanceledException)
            {
                // Task was cancelled by a newer keystroke; exit gracefully.
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to apply console filter.", ex);
            }
        }

        /// <summary>
        /// Unsubscribes and disposes a single active tailer and handler pair.
        /// </summary>
        /// <param name="tailer">A reference to the <see cref="LogTailer"/> instance to unsubscribe from and dispose.</param>
        /// <param name="handler">A reference to the <see cref="NewLinesHandler"/> delegate attached to the tailer's event.</param>
        private static void StopTailer(ref LogTailer tailer, ref NewLinesHandler handler)
        {
            if (tailer != null)
            {
                if (handler != null)
                {
                    tailer.OnNewLines -= handler;
                    handler = null;
                }
                tailer.Dispose();
                tailer = null;
            }
        }

        /// <summary>
        /// Disposes of active log tailers and unsubscribes from their events to prevent memory leaks.
        /// </summary>
        private void StopActiveTailers()
        {
            StopTailer(ref _activeStdoutTailer, ref _stdoutTailerHandler);
            StopTailer(ref _activeStderrTailer, ref _stderrTailerHandler);
        }

        /// <summary>
        /// Orchestrates switching active log tailers or resuming live log streaming for the current service.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This method handles both initial service transitions and live tailing resume sequences (such as when
        /// unpausing or clearing text selection via <see cref="SetPaused(bool)"/>). Resuming live tailing triggers
        /// a complete pipeline reset: it cancels existing tailers, re-reads merged stdout/stderr historical logs
        /// from disk up to <c>_maxLines</c>, sorts the log lines by timestamp, and establishes fresh tailing streams.
        /// </para>
        /// <para>
        /// Uses an incrementing Session ID to ensure that asynchronous history reads or delayed log updates from previously
        /// active sessions or superseded transitions (still pending in the Dispatcher queue) are safely discarded.
        /// </para>
        /// <para>
        /// A UNC or device path is opened only when it is the selected service's configured path for that stream; otherwise
        /// that stream is not shown, so the elevated Manager never authenticates to a share the service account chose.
        /// </para>
        /// <para>
        /// When the selected service has a saved paused state that is still valid, its lines and its pause are restored
        /// instead: its logs are checked but not read, and no live tailing starts. Resuming reloads the logs.
        /// </para>
        /// <para>
        /// When the switch fails, the saved paused state of the service is dropped and the console is left empty and unpaused.
        /// </para>
        /// </remarks>
        /// <param name="stdoutPath">Path to the standard output log file.</param>
        /// <param name="stderrPath">Path to the standard error log file.</param>
        private async Task SwitchServiceAsync(string stdoutPath, string stderrPath)
        {
            // 1. Increment session and cancel previous work
            int sessionId = Interlocked.Increment(ref _currentSessionId);

            try
            {
                var newCts = new CancellationTokenSource();
                var oldCts = Interlocked.Exchange(ref _tailingCts, newCts);
                Helpers.Helper.CancelAndDisposeSafely(oldCts);

                var token = newCts.Token;

                var service = _selectedService;
                var serviceName = service?.Name ?? string.Empty;
                ConsolePausedState pausedState = null;

                if (service != null && _pendingPausedState != null)
                {
                    pausedState = await GetValidPausedStateAsync(serviceName, _pendingPausedState, token);

                    // Re-check: see the stale-session guard below.
                    if (sessionId != _currentSessionId) return;

                    if (pausedState == null)
                    {
                        _pendingPausedState = null;
                    }
                    else
                    {
                        // A search recreates the list items, and a new item has no paths yet
                        service.Pid = pausedState.Pid;
                        service.StdoutPath = _stdoutPath = stdoutPath = pausedState.StdoutPath;
                        service.StderrPath = _stderrPath = stderrPath = pausedState.StderrPath;
                        SetPidText(service);
                        CopyPidCommand.RaiseCanExecuteChanged();
                    }
                }

                if (IsUncOrDevicePath(stdoutPath) || IsUncOrDevicePath(stderrPath))
                {
                    var configured = await _serviceRepository.GetByNameAsync(_selectedService?.Name, decrypt: false, token);

                    // Re-check: see the stale-session guard below.
                    if (sessionId != _currentSessionId) return;

                    stdoutPath = KeepOpenablePath(stdoutPath, configured?.StdoutPath);
                    stderrPath = KeepOpenablePath(stderrPath, configured?.StderrPath);
                }

                // Explicitly stop and dispose old tailers to sever event handler closures
                StopActiveTailers();

                RawLines.Clear();
                OnPropertyChanged(nameof(Pid));

                if (pausedState != null)
                {
                    bool logsLost = await ArePausedLogsLostAsync(pausedState.StdoutCheckpoint, stdoutPath, pausedState.StderrCheckpoint, stderrPath, token);

                    // Re-check: see the stale-session guard below.
                    if (sessionId != _currentSessionId) return;

                    if (!logsLost)
                    {
                        RestorePausedState(pausedState);
                        return;
                    }

                    _pendingPausedState = null;
                }

                // 2. Load History in parallel
                bool hasUniqueStderr = !string.IsNullOrWhiteSpace(stderrPath) &&
                       !string.Equals(stdoutPath, stderrPath, StringComparison.OrdinalIgnoreCase);

                bool hasTwoStreams = !string.IsNullOrWhiteSpace(stdoutPath) && hasUniqueStderr;
                int historyLimit = hasTwoStreams ? _maxLines / 2 : _maxLines;

                using (var stdoutHistoryTailer = new LogTailer())
                using (var stderrHistoryTailer = new LogTailer())
                {
                    var stdoutTask = !string.IsNullOrWhiteSpace(stdoutPath)
                        ? stdoutHistoryTailer.GetHistoryAsync(stdoutPath, LogType.StdOut, historyLimit, cancellationToken: token)
                        : Task.FromResult<HistoryResult>(null);

                    // This is where the same-file policy is enforced: skip stderr entirely when it
                    // resolves to the same file as stdout, otherwise every line would be read and
                    // shown twice. A null stderr result below is the outcome of this decision.
                    var stderrTask = hasUniqueStderr
                        ? stderrHistoryTailer.GetHistoryAsync(stderrPath, LogType.StdErr, historyLimit, cancellationToken: token)
                        : Task.FromResult<HistoryResult>(null);

                    // Wait for the necessary reads to complete
                    var results = await Task.WhenAll(stdoutTask, stderrTask);

                    // 3. STALE-SESSION GUARD: a newer SelectedService was set while history was loading;
                    // drop these results to avoid mixing logs from the previous service.
                    if (sessionId != _currentSessionId) return;

                    var outRes = results[0];
                    var errRes = results[1];

                    // 4. Merge and Sort history
                    var combinedHistory = new List<LogLine>();
                    if (outRes != null) combinedHistory.AddRange(outRes.Lines);
                    if (errRes != null) combinedHistory.AddRange(errRes.Lines);

                    if (combinedHistory.Count > 0)
                    {
                        // Enforce sorting stability during Introspective Sort operations by capturing original sequence indexes
                        // as a secondary tie-breaker constraint. This prevents stdout/stderr line interleaving jank on tied timestamps.
                        var indexedHistory = new List<(LogLine Line, int Index)>(combinedHistory.Count);
                        for (int i = 0; i < combinedHistory.Count; i++)
                        {
                            indexedHistory.Add((combinedHistory[i], i));
                        }

                        // Perform an in-place sort on a background thread.
                        await Task.Run(() =>
                        {
                            indexedHistory.Sort((a, b) =>
                            {
                                int byTime = DateTime.Compare(a.Line.Timestamp, b.Line.Timestamp);
                                return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
                            });
                        });

                        // Re-check: see the stale-session guard above.
                        if (sessionId != _currentSessionId) return;

                        combinedHistory.Clear();
                        for (int i = 0; i < indexedHistory.Count; i++)
                        {
                            combinedHistory.Add(indexedHistory[i].Line);
                        }

                        RawLines.AddRange(combinedHistory);
                        RequestScroll?.Invoke(true);
                    }

                    // Re-check: see the stale-session guard above.
                    if (sessionId != _currentSessionId) return;

                    // 5. Start Live Tailing, passing the Session ID
                    // Start StdOut tailer. A null result means the matching history task was skipped
                    // above, so a non-null result is itself the "this stream is in play" signal.
                    if (outRes != null)
                    {
                        StartLiveTail(stdoutPath, LogType.StdOut, outRes.Position, outRes.CreationTimeUtc, sessionId, token);
                    }

                    // Start StdErr tailer. The same-file check that prevents duplicate UI entries was
                    // already made where stderrTask was built: errRes is non-null only when
                    // hasUniqueStderr held there.
                    if (errRes != null)
                    {
                        StartLiveTail(stderrPath, LogType.StdErr, errRes.Position, errRes.CreationTimeUtc, sessionId, token);
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                Logger.Debug("Attempted to switch logs after disposal; ignoring.");
            }
            catch (OperationCanceledException)
            {
                Logger.Debug("Service switch cancelled (superseded or disposing); ignoring.");
            }
            catch (Exception ex)
            {
                try
                {
                    // Log the error so we know why the resume failed
                    Logger.Error("Failed to resume/switch logs.", ex);
                }
                catch
                {
                    // Secondary catch blocks unhandled exception propagation if Logger itself fails
                }

                if (sessionId == _currentSessionId)
                {
                    _pendingPausedState = null;
                    ResetPaused();
                    StopActiveTailers();
                    RawLines.Clear();
                }
            }
            finally
            {
                // A superseded load leaves the flag to the newer session
                if (sessionId == _currentSessionId) _isSwitchingService = false;
            }
        }

        /// <summary>
        /// Determines whether a path is a UNC path (<c>\\server\share</c>) or a device path (<c>\\.\</c>, <c>\\?\</c>):
        /// any path that starts with two directory separators, or with the NT object-manager prefix <c>\??\</c>.
        /// </summary>
        /// <param name="path">The path to check, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when <paramref name="path"/> is a UNC or device path.</returns>
        private static bool IsUncOrDevicePath(string path)
        {
            var trimmed = path?.TrimStart();
            if (trimmed == null || trimmed.Length < 2)
                return false;

            // \??\ is the object-manager prefix: .NET and Win32 pass it through unchanged,
            // so \??\UNC\server\share reaches a share without two leading separators.
            if (trimmed.StartsWith(@"\??\", StringComparison.Ordinal))
                return true;

            return (trimmed[0] == '\\' || trimmed[0] == '/')
                && (trimmed[1] == '\\' || trimmed[1] == '/');
        }

        /// <summary>
        /// Returns a log path to open, or <see langword="null"/> when it is a UNC or device path that differs from the
        /// configured path for its stream.
        /// </summary>
        /// <param name="path">The active path the service reported.</param>
        /// <param name="configured">The path configured for the same stream, or <see langword="null"/>.</param>
        /// <returns>
        /// <paramref name="path"/> when it is neither a UNC nor a device path, or when it equals <paramref name="configured"/>
        /// (ignoring case, after <see cref="Path.GetFullPath(string)"/>); otherwise <see langword="null"/>.
        /// </returns>
        private static string KeepOpenablePath(string path, string configured)
        {
            if (!IsUncOrDevicePath(path))
                return path;

            if (!string.IsNullOrWhiteSpace(configured))
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(configured), StringComparison.OrdinalIgnoreCase))
                        return path;
                }
                catch (Exception)
                {
                    // A path that cannot be resolved is never opened
                }
            }

            Logger.Warn($"Not opening the log path '{path}': it is a UNC or device path that differs from the configured path.");
            return null;
        }

        /// <summary>
        /// Keeps the state of the console for the selected service as the most recently used one when it is paused, so a return to
        /// that service can restore it. When its saved state is not restored yet, that state is kept.
        /// Does nothing when <see cref="IAppConfiguration.ConsoleMaxPausedServices"/> is <c>0</c>.
        /// </summary>
        private void SavePausedState()
        {
            if (_maxPausedServices <= 0 || string.IsNullOrEmpty(_selectedService?.Name)) return;

            var state = _pendingPausedState;
            if (_isPaused && _selectedService.Pid != null && RawLines.Count > 0)
            {
                state = new ConsolePausedState(_selectedService.Pid.Value, _stdoutPath, _stderrPath, RawLines)
                {
                    StdoutCheckpoint = _pausedStdoutCheckpoint,
                    StderrCheckpoint = _pausedStderrCheckpoint,
                };
                PausedStateSaving?.Invoke(state);
            }

            if (state == null) return;

            _pausedStates[_selectedService.Name] = state;
            _pausedStateOrder.Add(_selectedService.Name);
        }

        /// <summary>
        /// Removes the saved paused state of a service, so the selected service does not count and never has a second copy that
        /// could become outdated.
        /// </summary>
        /// <param name="service">The service, or <see langword="null"/>.</param>
        /// <returns>The saved paused state, or <see langword="null"/> when there is none.</returns>
        private ConsolePausedState TakePausedState(ConsoleService service)
        {
            var serviceName = service?.Name;
            if (string.IsNullOrEmpty(serviceName) || !_pausedStates.TryGetValue(serviceName, out var state)) return null;

            RemovePausedState(serviceName);
            return state;
        }

        /// <summary>
        /// Drops the saved paused state of a service, which frees its place for another service.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        private void RemovePausedState(string serviceName)
        {
            _pausedStates.Remove(serviceName);
            _pausedStateOrder.RemoveAll(name => string.Equals(name, serviceName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Drops the least recently used paused states until no more than
        /// <see cref="IAppConfiguration.ConsoleMaxPausedServices"/> services are left besides the one on screen.
        /// </summary>
        private void EvictPausedStates()
        {
            while (_pausedStates.Count > _maxPausedServices)
            {
                RemovePausedState(_pausedStateOrder[0]);
            }
        }

        /// <summary>
        /// Determines whether a saved paused state belongs to the process and the logs a service has now.
        /// </summary>
        /// <param name="state">The saved state.</param>
        /// <param name="current">The current state of the service, or <see langword="null"/> when it is not installed.</param>
        /// <returns><see langword="true"/> when the process ID and both log paths are the same.</returns>
        private static bool IsStateOf(ConsolePausedState state, ServiceConsoleStateDto current)
        {
            return current?.Pid == state.Pid
                && string.Equals(current.ActiveStdoutPath, state.StdoutPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(current.ActiveStderrPath, state.StderrPath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Checks, without reading log lines, whether a log of a paused console was cleared, deleted, replaced or cannot be opened.
        /// </summary>
        /// <param name="stdoutCheckpoint">How far the standard output log was read, or <see langword="null"/> when it was not.</param>
        /// <param name="stdoutPath">The path of the standard output log, or <see langword="null"/>.</param>
        /// <param name="stderrCheckpoint">How far the standard error log was read, or <see langword="null"/> when it was not.</param>
        /// <param name="stderrPath">The path of the standard error log, or <see langword="null"/>.</param>
        /// <param name="token">Cancellation token for the check.</param>
        /// <returns><see langword="true"/> when the paused lines no longer match a log, or when that could not be checked.</returns>
        private static async Task<bool> ArePausedLogsLostAsync(
            LogCheckpoint stdoutCheckpoint, string stdoutPath, LogCheckpoint stderrCheckpoint, string stderrPath, CancellationToken token)
        {
            try
            {
                // Off the UI thread: a log can be on a slow drive
                return await Task.Run(() => stdoutCheckpoint?.WasClearedBefore(stdoutPath) == true
                    || stderrCheckpoint?.WasClearedBefore(stderrPath) == true, token);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                Logger.Warn("Could not check the logs of a paused console; showing its live logs.", ex);
                return true;
            }
        }

        /// <summary>
        /// Leaves the paused state of the selected service when one of its logs was cleared, deleted, replaced or cannot be opened.
        /// </summary>
        /// <param name="token">Cancellation token for the check.</param>
        /// <returns>A task that completes when the logs are checked.</returns>
        private async Task LeavePauseIfLogsAreLostAsync(CancellationToken token)
        {
            int sessionId = _currentSessionId;
            bool logsLost = await ArePausedLogsLostAsync(_pausedStdoutCheckpoint, _stdoutPath, _pausedStderrCheckpoint, _stderrPath, token);

            // A resume or another selection in the meantime started a new session
            if (logsLost && !token.IsCancellationRequested && sessionId == _currentSessionId) LeaveBrokenPause();
        }

        /// <summary>
        /// Drops the paused state of the selected service and, when its console is paused, reloads its logs live.
        /// </summary>
        private void LeaveBrokenPause()
        {
            _pendingPausedState = null;
            if (!_isPaused) return;

            ResetPaused();
            _ = SwitchServiceAsync(_stdoutPath, _stderrPath);
        }

        /// <summary>
        /// Gets the saved paused state of a service if that service still runs in the same process with the same logs.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        /// <param name="state">Its saved state.</param>
        /// <param name="token">Cancellation token for the state lookup.</param>
        /// <returns>
        /// The saved state, or <see langword="null"/> when the service was stopped, restarted or uninstalled since,
        /// or when its current state could not be read.
        /// </returns>
        private async Task<ConsolePausedState> GetValidPausedStateAsync(string serviceName, ConsolePausedState state, CancellationToken token)
        {
            try
            {
                var current = await _serviceRepository.GetServiceConsoleStateAsync(serviceName, token);

                return IsStateOf(state, current) ? state : null;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                Logger.Warn($"Could not check the paused console state of '{serviceName}'; showing its live logs.", ex);
                return null;
            }
        }

        /// <summary>
        /// Shows the lines of a saved state again and pauses the console, without a scroll to the end.
        /// </summary>
        /// <param name="state">The saved state of the selected service.</param>
        private void RestorePausedState(ConsolePausedState state)
        {
            RawLines.AddRange(state.Lines);
            _pendingPausedState = null;

            _pausedStdoutCheckpoint = state.StdoutCheckpoint;
            _pausedStderrCheckpoint = state.StderrCheckpoint;
            _isPaused = true;
            OnPropertyChanged(nameof(IsPaused));

            PausedStateRestored?.Invoke(state);
        }

        /// <summary>
        /// Leaves the paused state without reloading the logs, for callers that load or clear them right after.
        /// </summary>
        private void ResetPaused()
        {
            if (!_isPaused) return;

            _isPaused = false;
            OnPropertyChanged(nameof(IsPaused));
        }

        /// <summary>
        /// Clears the console buffers, resets UI labels and leaves the paused state.
        /// </summary>
        private void ResetConsole()
        {
            Pid = Strings.Text_NotAvailable;
            _stdoutPath = null; // Clear these so Resume doesn't re-trigger
            _stderrPath = null;
            ResetPaused();

            _ = SwitchServiceAsync(string.Empty, string.Empty);
        }

        /// <summary>
        /// Initializes a live tailer for a single stream and subscribes to its updates.
        /// </summary>
        /// <param name="path">The log file path.</param>
        /// <param name="type">The type of log (StdOut/StdErr).</param>
        /// <param name="pos">The byte position to start reading from.</param>
        /// <param name="created">The file creation time for rotation detection.</param>
        /// <param name="sessionId">The session ID this tailer belongs to.</param>
        /// <param name="cancellationToken">Cancellation token for the tailing task.</param>
        private void StartLiveTail(string path, LogType type, long pos, DateTime created, int sessionId, CancellationToken cancellationToken)
        {
            var tailer = new LogTailer();

            // Store the lambda in a local variable so we can safely register and track it
            NewLinesHandler handler = (lines) =>
            {
                _uiDispatcher.InvokeAsync(() =>
                {
                    // ONLY add the lines if this tailer still belongs to the ACTIVE session
                    if (sessionId != _currentSessionId) return;

                    // HARD STOP: do not mutate collection while user is selecting
                    if (_isPaused)
                        return;

                    RawLines.AddRange(lines);
                    RawLines.TrimToSize(_maxLines);

                    RequestScroll?.Invoke(false);
                }, DispatcherPriority.Background);
            };

            tailer.OnNewLines += handler;

            // Track the tailer and handler for explicit disposal
            switch (type)
            {
                case LogType.StdOut:
                    _activeStdoutTailer = tailer;
                    _stdoutTailerHandler = handler;
                    break;
                case LogType.StdErr:
                    _activeStderrTailer = tailer;
                    _stderrTailerHandler = handler;
                    break;
                default:
                    tailer.Dispose();
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported LogType provided for live tailing.");
            }

            _ = tailer.RunFromPositionAsync(path, type, pos, created, cancellationToken)
                .ContinueWith(t =>
                {
                    // OnlyOnFaulted guarantees t.IsFaulted, so t.Exception is non-null here.
                    HandleTailFailure(t.Exception.Flatten().InnerException, sessionId);
                }, TaskContinuationOptions.OnlyOnFaulted);
        }

        /// <summary>
        /// Logs the failure of a live tailer and ends the pause of the console it belongs to.
        /// </summary>
        /// <param name="exception">The exception that ended the tailer.</param>
        /// <param name="sessionId">The session ID the tailer belongs to.</param>
        private void HandleTailFailure(Exception exception, int sessionId)
        {
            if (exception is ObjectDisposedException)
            {
                Logger.Debug("LogTailer disposed.");
                return;
            }

            Logger.Warn($"Log tailing failed: {exception?.Message}");

            _uiDispatcher.InvokeAsync(() =>
            {
                if (sessionId == _currentSessionId) LeaveBrokenPause();
            }, DispatcherPriority.Background);
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Displays an error modal dialog informing the user that copying log lines to the system clipboard failed.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        public async Task ShowClipboardErrorAsync()
        {
            await _messageBoxService.ShowErrorAsync(Strings.Msg_ClipboardCopyFailed, UiAppConfig.Caption);
        }

        /// <summary>
        /// Sets the paused state of log tailing, used to manage UI selection preservation during log updates.
        /// A request to pause is ignored while the logs of a newly selected service are loading: the scroll or
        /// selection behind it still belongs to the previous service.
        /// </summary>
        /// <param name="isPaused">
        /// <see langword="true"/> to pause log stream updates while user is interacting or selecting text;
        /// otherwise <see langword="false"/> to resume stream updates.
        /// </param>
        public void SetPaused(bool isPaused)
        {
            if (_isPaused == isPaused) return;
            if (isPaused && _isSwitchingService) return;

            _isPaused = isPaused;
            if (isPaused)
            {
                _pausedStdoutCheckpoint = _activeStdoutTailer?.Checkpoint;
                _pausedStderrCheckpoint = _activeStderrTailer?.Checkpoint;
            }
            OnPropertyChanged(nameof(IsPaused));

            // When the user "Resumes" (Selection cleared)
            if (!_isPaused)
            {
                // Without this the switch below would restore the saved pause
                _pendingPausedState = null;

                // Restart the process (This will reload history + start new tailer)
                // Re-run the switch logic using the current paths.
                // This will stop the old tailer, reload the merged history,
                // and start a fresh live tail.
                _ = SwitchServiceAsync(_stdoutPath, _stderrPath);
            }
        }

        /// <summary>
        /// Cleans up resources, cancels background tasks, and explicitly unsubscribes
        /// from timer events to prevent memory leaks.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // 1. Dispose active log tailers
                StopActiveTailers();

                // 2. Dispose Tailing CTS
                var oldTailingCts = Interlocked.Exchange(ref _tailingCts, null);
                Helpers.Helper.CancelAndDisposeSafely(oldTailingCts);

                // 3. Dispose Log Filter Debounce CTS
                var oldFilterCts = Interlocked.Exchange(ref _logFilterCts, null);
                Helpers.Helper.CancelAndDisposeSafely(oldFilterCts);

                // 4. Detach all event subscribers to prevent rooting disposed ViewModels/Views
                RequestScroll = null;
                PausedStateSaving = null;
                PausedStateRestored = null;
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}
