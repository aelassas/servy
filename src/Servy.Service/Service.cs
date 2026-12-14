using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.NamedPipes;
using Servy.Service.Bootstrap;
using Servy.Service.CommandLine;
using Servy.Service.Native;
using Servy.Service.ProcessManagement;
using Servy.Service.StreamWriters;
using Servy.Service.Timers;
using Servy.Service.Validation;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.ServiceProcess;
using System.Timers;
using static Servy.Core.Native.NativeMethods;
using ITimer = Servy.Service.Timers.ITimer;

namespace Servy.Service
{
    public partial class Service : ServiceBase, IDisposable
    {
        #region Synchronization Primitives

        /// <summary>
        /// Serializes the read-evaluate-write sequences on the persistent restart attempts counter (startup reset,
        /// health-check increments) without blocking the thread pool or the Windows Service Control Manager (SCM).
        /// </summary>
        private readonly SemaphoreSlim _restartAttemptsSemaphore = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Acts as an asynchronous gatekeeper for health monitoring and recovery orchestration.
        /// This ensures that rapid, successive process exit events or timer ticks are evaluated atomically,
        /// preventing concurrent recovery loops while keeping the OS event threads highly responsive.
        /// </summary>
        private readonly SemaphoreSlim _healthCheckSemaphore = new SemaphoreSlim(1, 1);

        #endregion

        #region Enums

        /// <summary>
        /// Specifies the reason the service teardown sequence was initiated.
        /// </summary>
        private enum TeardownReason
        {
            /// <summary>
            /// The service was stopped manually via the Service Control Manager or a stop command.
            /// </summary>
            Stop,

            /// <summary>
            /// The system is preparing to shut down. This provides an early notification
            /// with an extended timeout window before the standard shutdown begins.
            /// </summary>
            PreShutdown,

            /// <summary>
            /// The system is shutting down. This is the standard final notification
            /// and typically has a very short timeout window.
            /// </summary>
            Shutdown,
        }

        #endregion

        #region Constants

        /// <summary>
        /// The command-line argument used to signal that the service is running in a test context.
        /// When this flag is present in the startup arguments, certain environment-specific
        /// initializations (like reading the native service status handle) are bypassed.
        /// </summary>
        public const string TestModeFlag = "servy_test";

        /// <summary>
        /// The <see cref="Exception.Data"/> key with which <see cref="StartProcess"/> marks a child process
        /// start failure it has already logged, so that the catch in <see cref="OnStart(string[])"/> does not
        /// log the same exception a second time. The exception itself is rethrown unchanged.
        /// </summary>
        private const string StartFailureLoggedKey = "Servy.StartFailureLogged";

        #endregion

        #region Static Fields

        private static readonly HttpClient SharedPingClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(AppConfig.HeartbeatConnectionLifetimeMinutes)
        });

        #endregion

        #region Private Fields

        /// <summary>The interval, in milliseconds, at which the launcher checks the process status and invokes the OnScmHeartbeat delegate.</summary>
        private readonly int _waitChunkMs = AppConfig.DefaultWaitChunkMs;
        /// <summary>Additional time, in milliseconds, used for Service Control Manager (SCM) operations.</summary>
        private readonly int _scmAdditionalTimeMs = AppConfig.DefaultScmAdditionalTimeMs;

        private readonly Helpers.IServiceHelper _serviceHelper;
        private IServyLogger? _logger;
        private readonly IStreamWriterFactory _streamWriterFactory;
        private readonly ITimerFactory _timerFactory;
        private readonly IProcessFactory _processFactory;
        /// <summary>Seam over the console and Service Control Manager native calls; the production implementation forwards each one unchanged.</summary>
        private readonly IScmNative _scmNative;
        /// <summary>Seam over the machine-touching and process-global start-up calls of the production constructor; the production implementation forwards each one unchanged. Null on the injection constructors, which perform no production setup.</summary>
        private readonly IServiceBootstrapEnvironment? _bootstrapEnvironment;
        private readonly IPathValidator _pathValidator;
        private string? _serviceName;
        private string? _realExePath;
        private string? _realArgs;
        private string? _workingDir;
        private IProcessWrapper? _childProcess;
        private IStreamWriter? _stdoutWriter;
        private IStreamWriter? _stderrWriter;
        private ITimer? _healthCheckTimer;
        private int _maxFailedChecks;
        private int _failedChecks = 0;
        private RecoveryAction _recoveryAction;
        private readonly object _teardownLock = new object();
        private volatile bool _isRecovering = false;
        private int _maxRestartAttempts = AppConfig.DefaultMaxRestartAttempts; // Maximum number of restart attempts
        private List<EnvironmentVariable> _environmentVariables = new List<EnvironmentVariable>();
        private bool _recoveryActionEnabled = false;
        private string? _restartAttemptsServiceName;
        private bool _preLaunchEnabled = false;
        private StartOptions? _options;
        private CancellationTokenSource? _cancellationSource;
        private readonly INamedPipesService? _namedPipesService;
        private readonly List<Hook> _trackedHooks = new List<Hook>();
        private IntPtr _serviceHandle;
        private uint _checkPoint = 0;
        private volatile bool _disposed = false; // Tracks whether teardown has completed; ExecuteTeardown sets it, so it is true after a plain SCM stop as well as after Dispose
        private volatile bool _isTearingDown = false;
        private volatile bool _isRebooting = false;

        #endregion

        #region Events

        /// <summary>
        /// Event invoked when the service stops, used for testing purposes.
        /// </summary>
        public event Action? OnStoppedForTest;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="Service"/> class
        /// using the default production implementations for all dependencies.
        /// </summary>
        /// <remarks>
        /// This constructor is intended for the Windows Service Control Manager (SCM).
        /// It performs the production start-up: logger initialization, event source registration and
        /// loading <c>appsettings.service.json</c>. The wrapper opens no database and sets up no
        /// cryptography; it reads its configuration through the Servy host named pipe.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        public Service() : this(
            new Helpers.ServiceHelper(new CommandLineProvider(), new Core.Helpers.ProcessHelper()),
            new EventLogLogger(AppConfig.EventSource),
            new StreamWriterFactory(),
            new TimerFactory(),
            new ProcessFactory(),
            new PathValidator(),
            new NamedPipesService(),
            new ServiceBootstrapEnvironment()
          )
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Service"/> class with full dependency injection.
        /// </summary>
        /// <param name="serviceHelper">The service helper.</param>
        /// <param name="logger">The logger wrapper.</param>
        /// <param name="streamWriterFactory">The stream writer factory.</param>
        /// <param name="timerFactory">The timer factory.</param>
        /// <param name="processFactory">The process factory.</param>
        /// <param name="pathValidator">The path validator.</param>
        /// <param name="namedPipesService">The named pipe service instance to use for asynchronous IPC communications.</param>
        /// <remarks>
        /// <b>NOTE:</b> This constructor is primarily intended for <b>Unit Testing</b> and <b>Inversion of Control (IoC)</b> containers.
        /// <para>
        /// Unlike the production constructors, this version <b>DOES NOT</b>:
        /// <list type="bullet">
        /// <item><description>Initialize the global <see cref="Logger"/> utility.</description></item>
        /// <item><description>Ensure the event log source exists.</description></item>
        /// <item><description>Load <c>appsettings.service.json</c> (the <c>Timing:*</c> settings and the logging configuration).</description></item>
        /// </list>
        /// The caller is responsible for ensuring any required global state is initialized prior to use.
        /// </para>
        /// </remarks>
        public Service(
            Helpers.IServiceHelper serviceHelper,
            IServyLogger logger,
            IStreamWriterFactory streamWriterFactory,
            ITimerFactory timerFactory,
            IProcessFactory processFactory,
            IPathValidator pathValidator,
            INamedPipesService namedPipesService
            ) // allow injection
            : this(serviceHelper, logger, streamWriterFactory, timerFactory, processFactory, pathValidator, namedPipesService, new ScmNative())
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Service"/> class with full dependency injection,
        /// including the console and Service Control Manager native seam.
        /// </summary>
        /// <param name="serviceHelper">The service helper.</param>
        /// <param name="logger">The logger wrapper.</param>
        /// <param name="streamWriterFactory">The stream writer factory.</param>
        /// <param name="timerFactory">The timer factory.</param>
        /// <param name="processFactory">The process factory.</param>
        /// <param name="pathValidator">The path validator.</param>
        /// <param name="namedPipesService">The named pipe service instance to use for asynchronous IPC communications.</param>
        /// <param name="scmNative">The console and Service Control Manager native seam.</param>
        /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
        /// <remarks>
        /// This overload exists so a test can observe the native calls the SCM path makes. The public
        /// constructors pass <see cref="ScmNative"/>, whose members forward unchanged, so production
        /// behaviour is identical either way.
        /// </remarks>
        internal Service(
            Helpers.IServiceHelper serviceHelper,
            IServyLogger logger,
            IStreamWriterFactory streamWriterFactory,
            ITimerFactory timerFactory,
            IProcessFactory processFactory,
            IPathValidator pathValidator,
            INamedPipesService namedPipesService,
            IScmNative scmNative
            )
        {
            ServiceName = AppConfig.EventSource;
            AutoLog = false; // Servy owns its event-log output via LoggerConfigurator

            _serviceHelper = serviceHelper ?? throw new ArgumentNullException(nameof(serviceHelper));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _streamWriterFactory = streamWriterFactory ?? throw new ArgumentNullException(nameof(streamWriterFactory));
            _timerFactory = timerFactory ?? throw new ArgumentNullException(nameof(timerFactory));
            _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
            _pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
            _namedPipesService = namedPipesService ?? throw new ArgumentNullException(nameof(namedPipesService));
            _scmNative = scmNative ?? throw new ArgumentNullException(nameof(scmNative));
            _options = null;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Service"/> class with core dependencies and performs
        /// production setup through the supplied bootstrap environment.
        /// </summary>
        /// <param name="serviceHelper">The service helper instance to use.</param>
        /// <param name="logger">The logger instance to use for logging.</param>
        /// <param name="streamWriterFactory">Factory to create rotating stream writers for stdout and stderr.</param>
        /// <param name="timerFactory">Factory to create timers for health monitoring.</param>
        /// <param name="processFactory">Factory to create process wrappers for launching and managing child processes.</param>
        /// <param name="pathValidator">Path Validator.</param>
        /// <param name="namedPipesService">The named pipe service instance to use for asynchronous IPC communications.</param>
        /// <param name="bootstrapEnvironment">The seam over the machine-touching and process-global start-up calls.</param>
        /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
        /// <remarks>
        /// This overload exists so a test can construct the production start-up path without touching the
        /// event log, ProgramData or the process-global logger. The public constructor passes
        /// <see cref="ServiceBootstrapEnvironment"/>, whose members forward unchanged, so production
        /// behaviour is identical either way.
        /// </remarks>
        internal Service(
            Helpers.IServiceHelper serviceHelper,
            IServyLogger logger,
            IStreamWriterFactory streamWriterFactory,
            ITimerFactory timerFactory,
            IProcessFactory processFactory,
            IPathValidator pathValidator,
            INamedPipesService namedPipesService,
            IServiceBootstrapEnvironment bootstrapEnvironment
            )
        {
            _serviceHelper = serviceHelper ?? throw new ArgumentNullException(nameof(serviceHelper));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _streamWriterFactory = streamWriterFactory ?? throw new ArgumentNullException(nameof(streamWriterFactory));
            _timerFactory = timerFactory ?? throw new ArgumentNullException(nameof(timerFactory));
            _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
            _pathValidator = pathValidator ?? throw new ArgumentNullException(nameof(pathValidator));
            _namedPipesService = namedPipesService ?? throw new ArgumentNullException(nameof(namedPipesService));
            _bootstrapEnvironment = bootstrapEnvironment ?? throw new ArgumentNullException(nameof(bootstrapEnvironment));
            _scmNative = new ScmNative();
            _options = null;

            // Each service logs in its own folder, the only log folder its service account can write
            _bootstrapEnvironment.InitializeLogger(AppConfig.ServyServiceLogFileName, GetLogDirectory(_serviceHelper.GetArgs()));

            try
            {
                ServiceName = AppConfig.EventSource;

                // Ensure event source exists
                _bootstrapEnvironment.EnsureEventSourceExists();

                // Load configuration from appsettings.service.json
                var config = _bootstrapEnvironment.BuildConfiguration();

                if (int.TryParse(config["Timing:WaitChunkMs"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var waitChunkMs) && waitChunkMs > 0)
                {
                    _waitChunkMs = waitChunkMs;
                }

                if (int.TryParse(config["Timing:ScmAdditionalTimeMs"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var scmAdditionalTimeMs) && scmAdditionalTimeMs > 0)
                {
                    _scmAdditionalTimeMs = scmAdditionalTimeMs;
                }

                // Centralized logging bootstrapper
                _bootstrapEnvironment.ConfigureLogging(config, instanceLogger: _logger);
                CoreSettingsLoader.WarnAboutIgnoredSettings(config, AppConfig.ServyServiceSettingsFileName, _logger);

                var isEventLogEnabled = ConfigParser.ParseBool(config["EnableEventLog"], AppConfig.DefaultEnableEventLog, "EnableEventLog");
                AutoLog = isEventLogEnabled;

                // --- Log Service-specific timing configurations ---
                _bootstrapEnvironment.ReportDebug("Servy Service Context Configuration Loaded:",
                    $"  WaitChunkMs: {_waitChunkMs}" + Environment.NewLine +
                    $"  ScmAdditionalTimeMs: {_scmAdditionalTimeMs}");

                // Enable Shutdown Notifications
                CanShutdown = true;
            }
            catch (Exception ex)
            {
                // Without Logger.Initialize in the constructor, this would be lost.
                _bootstrapEnvironment.LogError("Fatal error during service construction.", ex);

                // If a non-zero environment exit code was already set, preserve it.
                // Otherwise, set a generic service failure code.
                if (Environment.ExitCode == 0)
                {
                    Environment.ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                }

                // By explicitly calling Environment.Exit here, we guarantee the SCM registers
                // the custom exit code immediately, completely preventing the 1053 timeout hang.
                TerminateProcess(Environment.ExitCode);
            }
        }

        /// <summary>
        /// Gets the folder the wrapper writes its log in: the log folder of the service named on its command line,
        /// <c>logs\services\&lt;ServiceName&gt;\</c> (<see cref="ServiceLogPaths.GetFolderPath"/>).
        /// </summary>
        /// <param name="args">The wrapper's command line, as <see cref="Helpers.IServiceHelper.GetArgs"/> returns it;
        /// element 1 is the service name, as <see cref="CommandLine.StartOptionsParser.Parse"/> reads it.</param>
        /// <returns>
        /// The service's log folder, or <see cref="AppConfig.ServiceLogsFolderPath"/> when the command line names no
        /// service; such a wrapper fails to start in <see cref="OnStart(string[])"/> anyway.
        /// </returns>
        internal static string GetLogDirectory(string[]? args)
        {
            var serviceName = args != null && args.Length > 1 ? args[1] : null;
            return string.IsNullOrWhiteSpace(serviceName) ? AppConfig.ServiceLogsFolderPath : ServiceLogPaths.GetFolderPath(serviceName!);
        }

        #endregion

        #region Lifecycle (OnStart / OnStop / OnShutdown / OnCustomCommand / Dispose)

        /// <summary>
        /// Called when the Windows service is started.
        /// Initializes startup options, configures logging, validates working directories,
        /// runs the optional pre-launch process (if configured), and starts the monitored service process.
        /// Also sets up health monitoring for the service.
        /// <para>
        /// When recovery is enabled, this method schedules a background evaluation of the persistent
        /// restart-attempt counter (see <see cref="ConditionalResetRestartAttemptsAsync"/>). The counter is
        /// deliberately preserved across reboots and across rapid crash-restart cycles - including restarts
        /// triggered by <c>Servy.Restarter.exe</c> - so that recovery quotas such as <c>MaxRestartAttempts</c>
        /// remain meaningful; it is reset to zero only once the service has run stably past the detection
        /// window. With recovery disabled, the counter is not touched at startup.
        /// </para>
        /// </summary>
        /// <param name="args">Command-line arguments passed to the service by the Service Control Manager.</param>
        protected override void OnStart(string[] args)
        {
            try
            {
                _scmNative.DetachConsole();

                // Check if we are running in a test context to bypass environment-specific hooks
                bool isTestMode = args.Length > 0 &&
                                  string.Equals(args[0], TestModeFlag, StringComparison.OrdinalIgnoreCase);

                // Load startup options
                var fullArgs = _serviceHelper.GetArgs();
                var options = _serviceHelper.ParseOptions(_namedPipesService!, fullArgs);

                if (options == null)
                {
                    // Set a non-zero exit code so Windows knows it failed
                    ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                    throw new InvalidOperationException("Failed to initialize service options.");
                }

                // PROMOTE LOGGER IMMEDIATELY
                // Now every log from this point forward (including validation errors) is prefixed.
                // DO NOT DISPOSE the root logger: the scoped logger delegates every write back to it,
                // and EventLogLogger.Dispose() clears the _isInitialized flag that its write path
                // checks first, so disposing the root would silence the scoped logger.
                _logger = _logger?.CreateScoped(options.ServiceName!);

                // Log and Validate using the new scoped _logger
                if (!_serviceHelper.ValidateAndLog(options, _logger))
                {
                    ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                    Stop();
                    return;
                }

                _options = options;

                _preLaunchEnabled = !string.IsNullOrWhiteSpace(options.PreLaunchExecutablePath);

                if (!isTestMode)
                {
                    // ServiceBase exposes the status handle directly; the native SetServiceStatus calls below need it.
                    _serviceHandle = GetNativeServiceHandle();

                    if (_serviceHandle != IntPtr.Zero)
                    {
                        _logger?.Info($"Service handle obtained natively: 0x{_serviceHandle.ToInt64():X}");
                    }
                    else
                    {
                        throw new InvalidOperationException("Native ServiceHandle is zero/invalid.");
                    }
                }

                // Ensure working directory is valid
                _serviceHelper.EnsureValidStartupDirectory(options, _logger);

                _serviceName = options.ServiceName;
                _recoveryActionEnabled = IsRecoveryEnabled(options);
                _maxRestartAttempts = options.MaxRestartAttempts;
                _maxFailedChecks = options.MaxFailedChecks;
                _recoveryAction = options.RecoveryAction;

                // Request timeout for startup to accommodate slow process
                if (_options.StartTimeoutInSeconds > AppConfig.ScmStartupRequestThresholdSeconds) // Use a lower threshold to be safe
                {
                    _serviceHelper.RequestAdditionalTime(this, ClampTimeout(_options.StartTimeoutInSeconds + AppConfig.ScmStartupRequestBufferSeconds), _logger);
                }

                // Set up the persistent restart attempts counter
                SetupRestartAttempts(options);

                // Set up service logging
                HandleLogWriters(options);

                // ROBUSTNESS: Instantiating the new CTS *before* updating the field ensures that
                // concurrent background tasks checking the token never experience a temporary 'null' window.
                // We create this early so that pre-launch processes can observe teardown requests.
                var cts = new CancellationTokenSource();

                // ROBUSTNESS: Capture the token structure immediately while the CTS instance is guaranteed alive.
                // This shields the fire-and-forget task from throwing an ObjectDisposedException if a rapid
                // recovery cycle or crash loop invokes Interlocked.Exchange and disposes 'cts' down the line.
                var capturedToken = cts.Token;

                var oldCts = Interlocked.Exchange(ref _cancellationSource, cts);

                if (oldCts != null)
                {
                    try
                    {
                        oldCts.Cancel();
                    }
                    catch (ObjectDisposedException) { /* already disposed */ }
                    catch (AggregateException ex)
                    {
                        _logger?.Warn($"Exception(s) raised during CTS cancellation: {ex.Message}");
                    }
                    finally
                    {
                        oldCts.Dispose();
                    }
                }

                // Run pre-launch process if configured
                if (!StartPreLaunchProcess(options))
                {
                    // Abort if pre-launch fails and service is not allowed to start.
                    // A stop requested during the wait is not a failure and keeps exit code 0.
                    if (!_isTearingDown) ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                    Stop();
                    return;
                }

                // Start the monitored main process
                StartMonitoredProcess(options, capturedToken);

                // Evaluate the restart attempts counter in the background; it is reset only after a stable run
                if (_recoveryActionEnabled)
                {
                    _ = Task.Run(() => ConditionalResetRestartAttemptsAsync(options, capturedToken), capturedToken)
                        .ContinueWith(t =>
                        {
                            if (t.IsFaulted)
                            {
                                _logger?.Error("Background restart-attempts reset failed.", t.Exception?.Flatten().InnerException);
                            }
                        }); // Note: No TaskContinuationOptions here, so it runs for all outcomes.
                }

                // Enable service health monitoring
                SetupHealthMonitoring(options);

                // Final step: Inform SCM we are running and specifically that we accept PRESHUTDOWN
                if (_serviceHandle != IntPtr.Zero)
                {
                    // By wrapping this in a Task.Delay, we allow ServiceBase's internal OnStart()
                    // sequence to complete and report SERVICE_RUNNING first. We then safely overwrite
                    // the state to include SERVICE_ACCEPT_PRESHUTDOWN, bypassing .NET's internal limitations.
                    // Note this REPLACES the accepted-controls mask rather than adding to it: SERVICE_ACCEPT_SHUTDOWN,
                    // set by CanShutdown = true, is dropped, so OnShutdown becomes a fallback path only (see its remarks).
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            // 1. Wait, but respect cancellation if Stop() races us
                            await Task.Delay(AppConfig.PreShutdownRegistrationDelayMs, capturedToken);

                            // 2. Validate state before touching the native handle
                            if (capturedToken.IsCancellationRequested || _isTearingDown || _disposed || _serviceHandle == IntPtr.Zero)
                            {
                                _logger?.Info("Skipping PRESHUTDOWN registration: Service is already tearing down.");
                                return;
                            }

                            var status = new SERVICE_STATUS
                            {
                                dwServiceType = SERVICE_WIN32_OWN_PROCESS,
                                dwCurrentState = SERVICE_RUNNING,
                                dwControlsAccepted = SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_PRESHUTDOWN,
                                dwWin32ExitCode = 0,
                                dwServiceSpecificExitCode = 0,
                                dwCheckPoint = 0,
                                dwWaitHint = 0
                            };

                            if (!_scmNative.SetServiceStatus(_serviceHandle, ref status))
                            {
                                int error = _scmNative.GetLastWin32Error();
                                _logger?.Error($"Failed to register PRESHUTDOWN support via native Win32. Error: {error}");
                            }
                            else
                            {
                                _logger?.Info("Service signaled RUNNING to SCM with PRESHUTDOWN support natively enabled.");
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            // 3. Gracefully handle the race condition where Delay is aborted
                            _logger?.Info("PRESHUTDOWN registration aborted due to service shutdown.");
                        }
                        catch (Exception ex)
                        {
                            // 4. Prevent unobserved task exceptions from crashing the finalizer thread
                            _logger?.Error("Unexpected error during PRESHUTDOWN registration.", ex);
                        }
                    }, capturedToken); // Pass capturedToken to Task.Run to prevent execution if already cancelled
                }
            }
            catch (Exception ex)
            {
                // A child process start failure was already logged by StartProcess.
                if (!ex.Data.Contains(StartFailureLoggedKey)) _logger?.Error("Exception in OnStart.", ex);
                if (ExitCode == 0) ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                Stop();
            }
        }

        /// <summary>
        /// Exposes the protected <see cref="OnStart(string[])"/> method for testing purposes.
        /// Starts the service using the <see cref="TestModeFlag"/> to bypass environment-specific
        /// initializations like reading the native service status handle.
        /// </summary>
        public void StartForTest()
        {
            // Passing the TestModeFlag ensures that the service logic runs without
            // attempting to hook into the Windows Service Control Manager.
            OnStart(new string[] { TestModeFlag });
        }

        /// <summary>
        /// Called when the service receives a Stop command from the Service Control Manager (SCM).
        /// Triggers the standardized teardown sequence.
        /// </summary>
        protected override void OnStop()
        {
            ExecuteTeardown(TeardownReason.Stop);

            // Flush logs right before returning control to SCM
            FlushAndShutdownLogger();

            base.OnStop();
        }

        /// <summary>
        /// Handles custom control commands sent to the service by the Service Control Manager (SCM).
        /// Specifically intercepts the Pre-Shutdown signal to begin an orchestrated teardown.
        /// </summary>
        /// <param name="command">The control code sent by the SCM.</param>
        protected override void OnCustomCommand(int command)
        {
            if (command == SERVICE_CONTROL_PRESHUTDOWN)
            {
                if (_isRebooting)
                {
                    _logger?.Info("Pre-Shutdown bypassed: System reboot initiated by recovery logic.");
                    // Signal stopped immediately so the OS doesn't wait for us
                    UpdateServiceStatus(SERVICE_STOPPED, 0);
                    FlushAndShutdownLogger();
                    return;
                }

                _logger?.Info("Pre-Shutdown received. Starting orchestrated teardown...");

                if (_serviceHandle == IntPtr.Zero)
                {
                    _logger?.Error("Service handle is null! SCM notification impossible. Falling back to synchronous teardown.");

                    // Log the completion intention right before the logger is destroyed
                    _logger?.Info("Pre-Shutdown fallback path entered. Initiating synchronous teardown before Environment.Exit.");
                    try
                    {
                        ExecuteTeardown(TeardownReason.PreShutdown);
                    }
                    catch (Exception ex)
                    {
                        _logger?.Error($"Fallback teardown failed: {ex.Message}");
                    }
                    finally
                    {
                        var code = Environment.ExitCode != 0 ? Environment.ExitCode : 1;
                        FlushAndShutdownLogger();
                        TerminateProcess(code);
                    }
                    return;
                }

                // 1. Immediately tell SCM we are transitioning to a stop state and need a 30s window.
                // This moves the service into the STOP_PENDING state in the eyes of the OS.
                UpdateServiceStatus(SERVICE_STOP_PENDING, AppConfig.PreShutdownWaitHintMs);

                Task<bool> stopTask = Task.Run(() => ExecuteTeardown(TeardownReason.PreShutdown));

                // 2. Wait in pulses.
                // We increment the checkpoint each pulse to prove to the SCM that we haven't hung.
                // This loop is guaranteed to terminate because the underlying teardown logic
                // (SafeKillProcess) enforces an absolute, stopwatch-backed timeout limit.
                bool teardownSucceeded = false;
                try
                {
                    while (!stopTask.Wait(AppConfig.PreShutdownPulseIntervalMs))
                    {
                        _checkPoint++;
                        UpdateServiceStatus(SERVICE_STOP_PENDING, AppConfig.PreShutdownWaitHintMs);
                    }
                    teardownSucceeded = stopTask.Status == TaskStatus.RanToCompletion && stopTask.Result;
                }
                catch (AggregateException ex)
                {
                    _logger?.Error($"Teardown task faulted during pre-shutdown wait: {ex.Flatten().InnerException?.Message}", ex);
                }

                // 3. Final Signal: Inform the SCM that the service has successfully reached the STOPPED state.
                if (teardownSucceeded)
                {
                    _logger?.Info("Pre-Shutdown handling complete. Setting SERVICE_STOPPED.");
                }
                else
                {
                    _logger?.Error("Pre-Shutdown teardown reported failure; signaling SERVICE_STOPPED with non-zero exit code so SCM records the failure.");
                    if (ExitCode == 0) ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                }
                UpdateServiceStatus(SERVICE_STOPPED, 0);

                // 4. SHUTDOWN LOGGER LAST
                FlushAndShutdownLogger();

                return;
            }

            base.OnCustomCommand(command);
        }

        /// <summary>
        /// Called when the system is shutting down.
        /// Mimics the Stop command to ensure child processes and hooks are cleaned up before the OS terminates the process.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Fallback path, not the normal one. This requires <see cref="ServiceBase.CanShutdown"/> to be set to
        /// <see langword="true"/> in the service constructor, but once the native PRESHUTDOWN registration in
        /// <c>OnStart</c> succeeds it publishes <c>SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_PRESHUTDOWN</c>, which
        /// drops the <c>SERVICE_ACCEPT_SHUTDOWN</c> bit that <see cref="ServiceBase.CanShutdown"/> had set - and
        /// the SCM does not send <c>SERVICE_CONTROL_SHUTDOWN</c> to a service registered for preshutdown anyway.
        /// The shutdown teardown normally runs from <c>OnCustomCommand</c> instead.
        /// </para>
        /// <para>
        /// This handler therefore fires only where that registration did not take effect: test mode (the service
        /// handle stays <see cref="IntPtr.Zero"/>), an early stop that cancels the
        /// <see cref="AppConfig.PreShutdownRegistrationDelayMs"/> delay (500 ms) before the
        /// native call, a failing <c>SetServiceStatus</c>, or after <c>ServiceBase</c> re-publishes its own status
        /// in answer to <c>SERVICE_CONTROL_INTERROGATE</c>. Do not remove it, or those paths lose their cleanup.
        /// </para>
        /// </remarks>
        protected override void OnShutdown()
        {
            if (_isRebooting)
            {
                _logger?.Info("Shutdown bypassed: System reboot initiated by recovery logic.");
                FlushAndShutdownLogger();
                return;
            }

            ExecuteTeardown(TeardownReason.Shutdown);

            // Save final logs before the OS kills the process
            FlushAndShutdownLogger();

            base.OnShutdown();
        }

        /// <summary>
        /// Releases the unmanaged resources used by the <see cref="Service"/> and optionally releases the managed resources.
        /// </summary>
        /// <param name="disposing">
        /// <c>true</c> to release both managed and unmanaged resources;
        /// <c>false</c> to release only unmanaged resources.
        /// </param>
        /// <remarks>
        /// This method follows the standard .NET Dispose pattern. It ensures that
        /// <see cref="ExecuteTeardown(TeardownReason)"/> is called to gracefully
        /// stop background processes and cleanup orchestration state before the
        /// object is destroyed.
        /// </remarks>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // 1. Reuse existing orchestration logic to stop the service
                // This is called while managed resources are still valid.
                ExecuteTeardown(TeardownReason.Stop);

                // 2. Catch-all for test environments and manual disposal
                FlushAndShutdownLogger();
            }

            // 3. Call the base class implementation to complete the chain
            base.Dispose(disposing);
        }

        #endregion

        #region Restart Attempts Persistence

        /// <summary>
        /// Remembers which service's restart attempts counter this instance reads and writes. The counter lives in
        /// <c>Servy.db</c> and is read and written through the Servy host service
        /// (<see cref="INamedPipesService.GetRestartAttemptsAsync"/> and <see cref="INamedPipesService.UpdateRestartAttemptsAsync"/>);
        /// the service account has no access to the database itself.
        /// </summary>
        /// <param name="options">The service startup options containing the service name.</param>
        private void SetupRestartAttempts(StartOptions options)
        {
            _restartAttemptsServiceName = options.ServiceName;
        }

        /// <summary>
        /// Internal unprotected read logic. Assumes _restartAttemptsSemaphore is held by the caller.
        /// </summary>
        /// <param name="ct">The cancellation token.</param>
        /// <returns>The counter and the time it was last written; 0 attempts and no time when it was never written.</returns>
        private async Task<RestartAttemptsDto> ReadAttemptsInternalAsync(CancellationToken ct)
        {
            var state = await _namedPipesService!.GetRestartAttemptsAsync(_restartAttemptsServiceName!, ct) ?? new RestartAttemptsDto();
            if (state.Attempts < 0)
            {
                _logger?.Warn("Invalid restart attempts counter received. Resetting counter to 0.");
                await WriteAttemptsInternalAsync(0, ct);
                return new RestartAttemptsDto();
            }

            return state;
        }

        /// <summary>
        /// Internal unprotected write logic. Assumes _restartAttemptsSemaphore is held by the caller.
        /// </summary>
        /// <param name="attempts">The number of restart attempts to persist.</param>
        /// <param name="ct">The cancellation token.</param>
        /// <remarks>
        /// The Servy host stamps the write with the current UTC time; writing the unchanged count therefore anchors the
        /// counter to the current OS session.
        /// </remarks>
        private async Task WriteAttemptsInternalAsync(int attempts, CancellationToken ct)
        {
            await _namedPipesService!.UpdateRestartAttemptsAsync(_restartAttemptsServiceName!, attempts, ct);
        }

        /// <summary>
        /// Retrieves the current restart attempts counter safely.
        /// </summary>
        /// <param name="ct">The cancellation token.</param>
        /// <returns>The counter; 0 when the service is shutting down; <see langword="null"/> when it cannot be read.</returns>
        private async Task<int?> GetRestartAttemptsAsync(CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(_restartAttemptsServiceName)) return 0;

            var acquired = false;
            try
            {
                await _restartAttemptsSemaphore.WaitAsync(ct);
                acquired = true;
                return (await ReadAttemptsInternalAsync(ct)).Attempts;
            }
            catch (OperationCanceledException)
            {
                // Graceful exit: the service is likely shutting down
                return 0;
            }
            catch (ObjectDisposedException)
            {
                // Teardown disposed the semaphore while we were waiting
                return 0;
            }
            catch (Exception ex)
            {
                _logger?.Error($"The restart attempts counter of '{_restartAttemptsServiceName}' is unreadable ({ex.Message}); the MaxRestartAttempts cap cannot be enforced.");
                return null;
            }
            finally
            {
                if (acquired) ReleaseSafe(_restartAttemptsSemaphore);
            }
        }

        /// <summary>
        /// Asynchronously saves the current number of restart attempts through the Servy host.
        /// </summary>
        /// <param name="attempts">The restart attempts count to persist.</param>
        /// <param name="ct">A cancellation token to observe while waiting for the semaphore or the host.</param>
        /// <returns>A task representing the asynchronous save operation.</returns>
        private async Task SaveRestartAttemptsAsync(int attempts, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_restartAttemptsServiceName)) return;

            var acquired = false;
            try
            {
                // Pass the CancellationToken to WaitAsync to prevent hangs during service shutdown
                await _restartAttemptsSemaphore.WaitAsync(ct);
                acquired = true;
                await WriteAttemptsInternalAsync(attempts, ct);
            }
            catch (OperationCanceledException)
            {
                // Graceful exit if the service is stopping; no logging required
            }
            catch (ObjectDisposedException)
            {
                // Teardown disposed the semaphore while we were waiting
            }
            catch (Exception ex)
            {
                _logger?.Error($"Failed to save the restart attempts counter of '{_restartAttemptsServiceName}': {ex.Message}");
            }
            finally
            {
                if (acquired) ReleaseSafe(_restartAttemptsSemaphore);
            }
        }

        /// <summary>
        /// Evaluates whether the persistent restart attempts counter should be reset to zero.
        /// The entire read-evaluate-write sequence is guarded to prevent TOCTOU race conditions
        /// between startup and health checks.
        /// </summary>
        /// <param name="options">The startup options containing heartbeat and timeout configurations used to calculate the stability threshold.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <remarks>
        /// This method performs two distinct checks:
        /// <list type="number">
        /// <item>
        /// <description>
        /// <b>Reboot Detection:</b> Compares the time the counter was last written (kept with it in <c>Servy.db</c>)
        /// against the system boot time (calculated via <see cref="Environment.TickCount64"/>). If it was written before the
        /// current OS session, the count is maintained because the service is likely starting due to a "Restart Computer"
        /// recovery action.
        /// </description>
        /// </item>
        /// <item>
        /// <description>
        /// <b>Stability Reset:</b> If within the same OS session, it resets the counter only if the time elapsed
        /// since the last failure exceeds a calculated threshold (heartbeat interval + failed check allowance + buffer).
        /// This ensures that stable runs clear the "punishment" history, while rapid crash loops continue to increment it.
        /// </description>
        /// </item>
        /// </list>
        /// </remarks>
        private async Task ConditionalResetRestartAttemptsAsync(StartOptions options, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_restartAttemptsServiceName)) return;

            var acquired = false;
            try
            {
                // Wait for the lock to secure the entire transaction
                await _restartAttemptsSemaphore.WaitAsync(cancellationToken);
                acquired = true;

                // 1. Protected Read (Exit early if already 0)
                var state = await ReadAttemptsInternalAsync(cancellationToken);
                if (state.Attempts == 0) return;

                // A counter that was never stamped is treated as written before this boot
                DateTime lastWriteUtc = state.UpdatedAtUtc ?? DateTime.MinValue;

                // The boot time comes from the GetSystemBootTimeUtc seam: the current UTC time minus the 64-bit
                // millisecond uptime counter, which cannot overflow for ~292 million years.
                DateTime systemBootTimeUtc = GetSystemBootTimeUtc();

                // 2. Session Persistence Check
                // If the counter was last written before the current system boot,
                // the service is starting in a new OS session. We maintain the existing counter
                // to ensure recovery quotas (like RestartComputer) are respected across reboots.
                if (lastWriteUtc < systemBootTimeUtc)
                {
                    // We are running in a new OS session for the first time.
                    // Rewrite the unchanged counter to anchor it to the current session so future
                    // stability checks can decide based on in-session uptime.
                    await WriteAttemptsInternalAsync(state.Attempts, cancellationToken);
                    return;
                }

                // 3. Evaluate Thresholds
                long product = (long)options.HeartbeatIntervalInSeconds * options.MaxFailedChecks;
                int detectionWindowSeconds = product > int.MaxValue ? int.MaxValue : (int)product;

                // Base threshold: detection window + buffer (min 30s or the detection window itself)
                int bufferSeconds = Math.Max(detectionWindowSeconds, AppConfig.ConditionalResetStabilityBufferSeconds);
                int resetThresholdSeconds = detectionWindowSeconds + bufferSeconds;

                // Cap at 1 hour (the cap excludes the pre-launch budget), but ensure we always wait at least one full detection cycle
                int cap = AppConfig.ConditionalResetMaxThresholdSeconds;

                // If the detection window itself already exceeds the cap, the cap is meaningless -
                // the contract is broken at configuration time. The warning repeats on every evaluation that
                // gets this far (a non-zero counter, still inside the current session), not once per service.
                if (detectionWindowSeconds > cap)
                {
                    _logger?.Warn(
                        $"Detection window ({detectionWindowSeconds}s) exceeds the reset cap ({cap}s); " +
                        $"the configured ConditionalResetMaxThresholdSeconds will be ignored for this service.");

                    resetThresholdSeconds = detectionWindowSeconds;
                }
                else
                {
                    resetThresholdSeconds = Math.Min(resetThresholdSeconds, cap);
                }

                if (_preLaunchEnabled)
                {
                    resetThresholdSeconds += options.PreLaunchTimeoutInSeconds;
                }

                // 4. Protected Write if threshold is met
                double secondsSinceLastAttempt = (DateTime.UtcNow - lastWriteUtc).TotalSeconds;
                if (secondsSinceLastAttempt > resetThresholdSeconds)
                {
                    _logger?.Info($"Resetting restart attempts counter. Stable for {secondsSinceLastAttempt:F1} seconds.");
                    await WriteAttemptsInternalAsync(0, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Graceful exit if the service is stopping; no logging required
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Error during conditional reset evaluation: {ex.Message}");
            }
            finally
            {
                if (acquired) ReleaseSafe(_restartAttemptsSemaphore);
            }
        }

        #endregion

        #region Pre-Launch and Hooks

        /// <summary>
        /// Starts the pre-launch process, if configured, before the main service process.
        /// </summary>
        /// <param name="options">The service start options containing the pre-launch configuration.</param>
        /// <returns>
        /// <c>true</c> if the pre-launch process completed successfully or was skipped;
        /// <c>false</c> if it failed and <see cref="StartOptions.PreLaunchIgnoreFailure"/> is <c>false</c>,
        /// or if a service stop was requested before an attempt or during the back-off wait (whatever that setting is).
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method runs the configured pre-launch executable synchronously before the main service process.
        /// It applies the specified working directory, command-line arguments, environment variables, and
        /// optionally logs standard output and error to the provided file paths.
        /// </para>
        /// <para>
        /// The process is allowed to run for <see cref="StartOptions.PreLaunchTimeoutInSeconds"/> seconds per attempt
        /// (a value of 0 launches it fire-and-forget without waiting).
        /// If the process exits with a non-zero code or times out, it is retried up to
        /// <see cref="StartOptions.PreLaunchRetryAttempts"/> times.
        /// </para>
        /// <para>
        /// If <see cref="StartOptions.PreLaunchIgnoreFailure"/> is <c>true</c>, the service will continue starting
        /// even if all attempts fail. Otherwise, the service startup will be aborted.
        /// </para>
        /// <para>
        /// If <see cref="StartOptions.PreLaunchTimeoutInSeconds"/> is set to 0, the pre-launch hook runs in fire-and-forget
        /// mode and stdout/stderr redirection and retries are not available.
        /// </para>
        /// </remarks>
        private bool StartPreLaunchProcess(StartOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.PreLaunchExecutablePath))
            {
                _logger?.Info("No pre-launch executable configured. Skipping.");
                return true; // proceed with service start
            }

            // 1. Prepare configuration and shared options
            // Pre-Launch is the only hook with dedicated environment variables,
            // all other hooks reuse the main service environment variables.
            // This design is intentional.
            var vars = options.PreLaunchEnvironmentVariables;
            var args = options.PreLaunchExecutableArgs ?? string.Empty;

            var workingDir = string.IsNullOrWhiteSpace(options.PreLaunchStartupDirectory)
                ? options.StartupDirectory
                : options.PreLaunchStartupDirectory;

            var fireAndForget = options.PreLaunchTimeoutInSeconds == 0;

            var launchOptions = new ProcessLaunchOptions
            {
                AuditContext = "Pre-Launch",
                ExecutablePath = options.PreLaunchExecutablePath,
                Arguments = args,
                StartupDirectory = workingDir,
                EnvironmentVariables = vars,
                AllowOverriddenRuntimeVars = options.AllowOverriddenRuntimeVars,
                WaitChunkMs = _waitChunkMs,
                ScmAdditionalTimeMs = _scmAdditionalTimeMs,
                OnScmHeartbeat = new Action<int>((time) => _serviceHelper.RequestAdditionalTime(this, time, null)),
                StdoutPath = options.PreLaunchStdoutPath,
                StderrPath = options.PreLaunchStderrPath,
                RedirectToWriters = !fireAndForget,
                FireAndForget = fireAndForget,
                LogErrorAsWarning = options.PreLaunchIgnoreFailure,
                EnableConsoleUI = options.EnableConsoleUI,
            };

            // 2. Handle Fire-and-Forget Mode
            // If Timeout is 0, we don't care about the exit code or output; we just launch and move on.
            if (fireAndForget)
            {
                return RunFireAndForgetPreLaunch(launchOptions, options.PreLaunchIgnoreFailure);
            }

            // 3. Handle Synchronous Mode with Retries
            launchOptions.TimeoutMs = ClampTimeout(options.PreLaunchTimeoutInSeconds);
            return RunSynchronousPreLaunch(launchOptions, options);
        }

        /// <summary>
        /// Converts a timeout value from seconds to milliseconds and clamps it to the maximum
        /// allowed value for a 32-bit signed integer.
        /// </summary>
        /// <param name="timeout">The timeout value in seconds.</param>
        /// <returns>
        /// The timeout in milliseconds, or <see cref="int.MaxValue"/> if the
        /// calculated value exceeds the capacity of a 32-bit signed integer.
        /// </returns>
        /// <remarks>
        /// This method prevents <see cref="OverflowException"/> when converting long-running
        /// service timeouts. It ensures compatibility with underlying Win32 and .NET APIs
        /// that require an <see cref="int"/> millisecond value.
        /// </remarks>
        private int ClampTimeout(long timeout)
        {
            return (int)Math.Min(int.MaxValue, timeout * AppConfig.MillisecondsPerSecond);
        }

        /// <summary>
        /// Launches the pre-launch process in fire-and-forget mode and tracks it for cleanup.
        /// </summary>
        /// <param name="launchOptions">The initialized process launch parameters.</param>
        /// <param name="ignoreFailure">If <see langword="true"/>, the service will start even if the process fails to launch.</param>
        /// <returns><see langword="true"/> if launched successfully or if failures are suppressed.</returns>
        private bool RunFireAndForgetPreLaunch(ProcessLaunchOptions launchOptions, bool ignoreFailure)
        {
            try
            {
                _logger?.Info($"Running pre-launch program (fire-and-forget): {launchOptions.ExecutablePath}");
                _logger?.Info("Redirection and retries are ignored in fire-and-forget mode.");

                var process = ProcessLauncher.Start(launchOptions, _processFactory, _logger!);

                if (process.UnderlyingProcess is Process nativeProcess)
                {
                    lock (_trackedHooks)
                    {
                        // We track this so if the main service stops while the fire-and-forget
                        // process is still running, we can kill the orphan.
                        _trackedHooks.Add(new Hook { OperationName = "Pre-Launch", Process = nativeProcess });
                    }
                }
                else
                {
                    process.Dispose();
                }

                return true;
            }
            catch (Exception ex)
            {
                if (ignoreFailure)
                    _logger?.Warn("Failed to launch fire-and-forget pre-launch process.", ex);
                else
                    _logger?.Error("Failed to launch fire-and-forget pre-launch process.", ex);
                return ignoreFailure;
            }
        }

        /// <summary>
        /// Executes the pre-launch process synchronously, handling retries and exit code evaluation.
        /// </summary>
        /// <param name="launchOptions">The initialized process launch parameters.</param>
        /// <param name="options">The original start options for access to retry and ignore settings.</param>
        /// <returns>
        /// <see langword="true"/> if the process eventually returned exit code 0 or if failures are configured to be ignored;
        /// <see langword="false"/> otherwise, and always when a service stop is requested before an attempt or during the back-off wait.
        /// </returns>
        private bool RunSynchronousPreLaunch(ProcessLaunchOptions launchOptions, StartOptions options)
        {
            int maxAttempts = options.PreLaunchRetryAttempts + 1;
            bool ignoreFailure = options.PreLaunchIgnoreFailure;

            // Local function to handle conditional logging based on PreLaunchIgnoreFailure
            void LogIssue(string message, Exception? ex = null)
            {
                if (ignoreFailure)
                    _logger?.Warn(message, ex);
                else if (ex != null)
                    _logger?.Error(message, ex);
                else
                    _logger?.Error(message);
            }

            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                // Short-circuit check before starting an attempt
                if (_isTearingDown || (_cancellationSource?.IsCancellationRequested == true))
                {
                    LogIssue("Pre-launch process aborted due to service teardown.");
                    return false;
                }

                _logger?.Info($"Starting pre-launch process (attempt {attempt}/{maxAttempts})...");

                try
                {
                    // ProcessLauncher.Start handles the ScmHeartbeat pulses during the wait.
                    using (var process = ProcessLauncher.Start(launchOptions, _processFactory, _logger!))
                    {
                        if (process.ExitCode == 0)
                        {
                            _logger?.Info("Pre-launch process completed successfully.");
                            return true;
                        }

                        LogIssue($"Pre-launch process exited with code {process.ExitCode}.");
                    }
                }
                catch (Exception ex)
                {
                    LogIssue($"Pre-launch process attempt {attempt} failed.", ex);
                }

                // Apply back-off only if further retries remain
                if (attempt < maxAttempts)
                {
                    // Calculate delay: Linear back-off (attempt * initial delay) capped at max delay
                    int delayMs = Math.Min(attempt * AppConfig.PreLaunchRetryInitialDelayMs, AppConfig.PreLaunchRetryMaxDelayMs);

                    _logger?.Info($"Waiting {delayMs}ms before pre-launch retry {attempt + 1}/{maxAttempts}...");

                    int elapsed = 0;
                    while (elapsed < delayMs)
                    {
                        // Token/Teardown-aware short-circuit
                        if (_isTearingDown || (_cancellationSource?.IsCancellationRequested == true))
                        {
                            LogIssue("Pre-launch process aborted during back-off wait due to service teardown.");
                            return false;
                        }

                        int slice = Math.Max(1, Math.Min(_waitChunkMs, delayMs - elapsed));

                        if (_cancellationSource != null)
                        {
                            // If the wait handle is signaled, cancellation is requested
                            if (_cancellationSource.Token.WaitHandle.WaitOne(slice))
                            {
                                LogIssue("Pre-launch process aborted during back-off wait due to service teardown.");
                                return false;
                            }
                        }
                        else
                        {
                            Thread.Sleep(slice);
                        }

                        // Pulse the SCM during the wait so the service is not killed by timeout.
                        _serviceHelper.RequestAdditionalTime(this, _scmAdditionalTimeMs, null);
                        elapsed += slice;
                    }
                }
            }

            // Final failure handling
            LogIssue("Pre-launch process failed after all retry attempts.");

            if (ignoreFailure)
            {
                _logger?.Warn("Ignoring pre-launch failure and continuing service start.");
                return true;
            }

            return false; // stop service start
        }

        /// <summary>
        /// Starts the configured post-launch executable, if defined.
        /// </summary>
        /// <remarks>
        /// This method launches an external program specified in the service options
        /// after the wrapped process has successfully started.
        /// - If <see cref="_options"/> is <c>null</c> or no <c>PostLaunchExecutablePath</c> is set, the method does nothing.
        /// - Environment variables in arguments are expanded before execution.
        /// - The working directory defaults to <c>PostLaunchStartupDirectory</c>,
        ///   or falls back to the main service's working directory if not set.
        /// - The process is started in a fire-and-forget manner: it is not awaited, but its handle is kept in
        ///   <c>_trackedHooks</c> so teardown can kill it if it is still running.
        /// - Launch failures (e.g., file not found, access denied) are caught and logged by
        ///   <see cref="RunFireAndForgetHook"/>; nothing is thrown to the caller.
        /// </remarks>
        private void StartPostLaunchProcess()
        {
            RunFireAndForgetHook(
                "Post-Launch",
                exePath: _options?.PostLaunchExecutablePath,
                rawArgs: _options?.PostLaunchExecutableArgs,
                hookWorkingDir: _options?.PostLaunchStartupDirectory,
                track: true);
        }

        /// <summary>
        /// Executes a secondary process as a "fire-and-forget" hook, optionally tracking its lifecycle
        /// to ensure resources are cleaned up or managed appropriately.
        /// </summary>
        /// <param name="hookName">A descriptive name for the hook, used for logging and tracking purposes.</param>
        /// <param name="exePath">The file path to the executable to be launched. If null or empty, the hook execution is aborted.</param>
        /// <param name="rawArgs">The command-line arguments string to pass to the executable.</param>
        /// <param name="hookWorkingDir">
        /// The directory in which the process should start. If null or whitespace, defaults to the
        /// primary service working directory specified in <c>_options</c>.
        /// </param>
        /// <param name="track">
        /// If <c>true</c>, the launched process is added to the internal <c>_trackedHooks</c> collection
        /// for management; otherwise, the process resources are disposed immediately after launch.
        /// </param>
        /// <remarks>
        /// This method encapsulates process startup logic using <see cref="ProcessLauncher"/> and
        /// applies service-wide environment variables. Any exceptions during process creation or
        /// environment validation are caught and logged silently to prevent service interruption.
        /// </remarks>
        private void RunFireAndForgetHook(
            string hookName, string? exePath, string? rawArgs,
            string? hookWorkingDir, bool track)
        {
            if (_options == null || string.IsNullOrWhiteSpace(exePath)) return;
            try
            {
                var workingDir = string.IsNullOrWhiteSpace(hookWorkingDir)
                    ? _options.StartupDirectory : hookWorkingDir;
                var launchOptions = new ProcessLaunchOptions
                {
                    AuditContext = hookName,
                    ExecutablePath = exePath,
                    Arguments = rawArgs ?? string.Empty,
                    StartupDirectory = workingDir,
                    EnvironmentVariables = _options.EnvironmentVariables,
                    AllowOverriddenRuntimeVars = _options.AllowOverriddenRuntimeVars,
                    FireAndForget = true,
                    EnableConsoleUI = _options.EnableConsoleUI,
                };
                _logger?.Info($"Running {hookName} program: {launchOptions.ExecutablePath}");
                var process = ProcessLauncher.Start(launchOptions, _processFactory, _logger!);
                if (track && process.UnderlyingProcess is Process p)
                    lock (_trackedHooks) _trackedHooks.Add(new Hook { OperationName = hookName, Process = p });
                else process.Dispose();
            }
            catch (Exception ex) { _logger?.Error($"Failed to run {hookName} program.", ex); }
        }

        /// <summary>
        /// Executes the configured failure program if specified in the service options.
        /// This is invoked when the child process exits with a non-zero code while recovery
        /// is disabled, or after all recovery attempts have been exhausted
        /// (restartAttempts >= MaxRestartAttempts). It is NOT invoked when the main child
        /// process fails to start - that path stops the service without running the failure program.
        /// </summary>
        /// <remarks>
        /// The failure program path, arguments, and working directory are taken from
        /// the service options:
        /// - <c>FailureProgramPath</c>: the full path to the program to run.
        /// - <c>FailureProgramExecutableArgs</c>: the command-line arguments to pass.
        /// - <c>FailureProgramStartupDirectory</c>: the working directory for the program.
        ///
        /// Exceptions thrown while attempting to start the failure program are caught
        /// and logged to avoid crashing the service.
        /// </remarks>
        private void RunFailureProgram()
        {
            RunFireAndForgetHook(
                 "Failure-Program",
                 exePath: _options?.FailureProgramPath,
                 rawArgs: _options?.FailureProgramExecutableArgs,
                 hookWorkingDir: _options?.FailureProgramStartupDirectory,
                 track: false);
        }

        /// <summary>
        /// Executes an optional pre-stop executable.
        /// Supports fire-and-forget or synchronous wait with SCM heartbeat pulses.
        /// </summary>
        /// <param name="options">The service configuration options.</param>
        /// <returns><see langword="true"/> if the process succeeded or failures are ignored; otherwise <see langword="false"/>.</returns>
        private bool StartPreStopProcess(StartOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.PreStopExecutablePath))
            {
                _logger?.Info("No pre-stop executable configured. Skipping.");
                return true;
            }

            _logger?.Info("Starting pre-stop process...");
            bool logAsError = options.PreStopLogAsError;

            // Helper to keep the catch block and failure logic clean
            void LogIssue(string message, Exception? ex = null)
            {
                if (!logAsError)
                    _logger?.Warn(message, ex);
                else if (ex != null)
                    _logger?.Error(message, ex);
                else
                    _logger?.Error(message);
            }

            try
            {
                // 1. Prepare Environment and Arguments
                var args = options.PreStopExecutableArgs ?? string.Empty;

                var workingDir = string.IsNullOrWhiteSpace(options.PreStopStartupDirectory)
                    ? options.StartupDirectory
                    : options.PreStopStartupDirectory;

                // 2. Configure Launch Options
                var effectiveTimeoutMs = ClampTimeout(options.PreStopTimeoutInSeconds);

                var launchOptions = new ProcessLaunchOptions
                {
                    AuditContext = "Pre-Stop",
                    ExecutablePath = options.PreStopExecutablePath,
                    Arguments = args,
                    StartupDirectory = workingDir,
                    EnvironmentVariables = options.EnvironmentVariables,
                    AllowOverriddenRuntimeVars = options.AllowOverriddenRuntimeVars,
                    FireAndForget = (effectiveTimeoutMs == 0),
                    TimeoutMs = effectiveTimeoutMs,
                    WaitChunkMs = _waitChunkMs,
                    ScmAdditionalTimeMs = _scmAdditionalTimeMs,
                    OnScmHeartbeat = time => _serviceHelper.RequestAdditionalTime(this, time, null),
                    LogErrorAsWarning = !logAsError,
                    EnableConsoleUI = options.EnableConsoleUI,
                };

                // 3. Launch and Evaluate
                using (var process = ProcessLauncher.Start(launchOptions, _processFactory, _logger!))
                {
                    if (launchOptions.FireAndForget)
                    {
                        _logger?.Info("Pre-stop configured as fire-and-forget. Continuing service stop immediately.");
                        return true;
                    }

                    if (process.ExitCode == 0)
                    {
                        _logger?.Info("Pre-stop process completed successfully.");
                        return true;
                    }

                    LogIssue($"Pre-stop process '{launchOptions.ExecutablePath}' exited with code {process.ExitCode}.");
                }
            }
            catch (Exception ex)
            {
                LogIssue("Pre-stop process failed.", ex);
            }

            // 4. Final Policy Handling
            if (!logAsError)
            {
                _logger?.Warn("Ignoring pre-stop failure and continuing service stop.");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Initiates a fire-and-forget post-stop executable if configured.
        /// This runs after the main process and its tree have been terminated.
        /// </summary>
        private void StartPostStopProcess()
        {
            RunFireAndForgetHook(
                 "Post-Stop",
                 exePath: _options?.PostStopExecutablePath,
                 rawArgs: _options?.PostStopExecutableArgs,
                 hookWorkingDir: _options?.PostStopStartupDirectory,
                 track: false);
        }

        /// <summary>
        /// Iterates through all tracked process hooks and ensures their underlying resources are released.
        /// Caller must hold lock(_trackedHooks).
        /// </summary>
        /// <remarks>
        /// This method should be called during service shutdown or when a service recovery cycle
        /// requires a fresh state. It explicitly disposes of each <see cref="Hook"/> to prevent
        /// native process handle leaks from Pre-Launch or Post-Launch operations.
        /// </remarks>
        private void CleanupTrackedHooks()
        {
            foreach (var hook in _trackedHooks)
            {
                // Safely dispose each hook to release native handles
                try { hook.Dispose(); }
                catch (Exception ex)
                {
                    _logger?.Warn($"Failed to dispose tracked hook: {ex.Message}");
                }
            }

            // Clear the collection while still under the lock
            _trackedHooks.Clear();
        }

        #endregion

        #region Child Process and Output Redirection

        /// <summary>
        /// Starts the monitored child process using the executable path, arguments, and working directory from the options.
        /// Also sets the process priority accordingly.
        /// </summary>
        /// <param name="options">The start options containing executable details and priority.</param>
        /// <param name="token">The cancellation token for the operation.</param>
        private void StartMonitoredProcess(StartOptions options, CancellationToken token)
        {
            StartProcess(
                options.ExecutablePath!,
                options.ExecutableArgs!,
                options.StartupDirectory!,
                options.EnvironmentVariables,
                options.AllowOverriddenRuntimeVars,
                token);
            SetProcessPriority(options.Priority);
            SetProcessCpuAffinity(options.CpuAffinity);
        }

        /// <summary>
        /// Sets the processor affinity mask of the child process.
        /// Logs info on success or a warning if it fails.
        /// </summary>
        /// <param name="affinityInput">The comma-separated core list, range, or hex mask string.</param>
        public void SetProcessCpuAffinity(string? affinityInput)
        {
            if (_childProcess == null)
            {
                _logger?.Warn("SetProcessCpuAffinity called before child process was started; ignoring.");
                return;
            }

            if (string.IsNullOrWhiteSpace(affinityInput))
                return;

            try
            {
                IntPtr mask = AffinityHelper.ParseAffinity(affinityInput);
                if (mask != IntPtr.Zero)
                {
                    _childProcess.ProcessorAffinity = mask;
                    _logger?.Info($"Set process CPU affinity to 0x{mask.ToInt64():X} ({affinityInput}).");
                }
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Failed to set CPU affinity ('{affinityInput}'): {ex.Message}");
            }
        }

        /// <summary>
        /// Starts the child process.
        /// Redirects standard output and error streams, and sets up event handlers for output, error, and exit events.
        /// </summary>
        /// <param name="realExePath">The full path to the executable to run.</param>
        /// <param name="realArgs">The arguments to pass to the executable.</param>
        /// <param name="workingDir">The working directory for the process.</param>
        /// <param name="environmentVariables">Environment variables to pass to the process.</param>
        /// <param name="allowOverriddenRuntimeVars">If set to <c>true</c>, allows runtime environment variables to be overridden; if <c>false</c>, preserves existing runtime variables.</param>
        /// <param name="token">The cancellation token for the operation.</param>
        private void StartProcess(
            string realExePath,
            string realArgs,
            string workingDir,
            List<EnvironmentVariable> environmentVariables,
            bool allowOverriddenRuntimeVars,
            CancellationToken token = default)
        {
            _ = AllocConsole(); // inherited
            _ = SetConsoleCtrlHandler(IntPtr.Zero, false); // inherited
            _ = SetConsoleOutputCP(CP_UTF8);

            var enableConsoleUI = _options?.EnableConsoleUI == true;

            // Delegate ProcessStartInfo generation to the central factory engine
            var psi = ProcessLauncher.CreateStartInfo(
                realExePath,
                realArgs,
                workingDir,
                environmentVariables,
                allowOverriddenRuntimeVars,
                enableConsoleUI,
                _logger,
                "StartProcess");

            _realExePath = psi.FileName;
            _realArgs = psi.Arguments;
            _workingDir = psi.WorkingDirectory;
            _environmentVariables = environmentVariables ?? new List<EnvironmentVariable>();

            if (enableConsoleUI)
            {
                _logger?.Info("Console UI support enabled. Standard output is being rendered to an internal console; stdout/stderr redirection is bypassed.");
            }

            _childProcess = _processFactory.Create(psi, _logger);

            // Enable events and attach output/error handlers
            _childProcess.EnableRaisingEvents = true;
            if (!enableConsoleUI)
            {
                _childProcess.OutputDataReceived += OnOutputDataReceived;
                _childProcess.ErrorDataReceived += OnErrorDataReceived;
            }
            _childProcess.Exited += OnProcessExited;

            // Start the process safely
            try
            {
                // UseShellExecute is false, so Start() cannot return false (there is no process to reuse):
                // an unstartable executable surfaces as Win32Exception.
                _childProcess.Start();
                _logger?.Info($"Started child process with PID: {_childProcess.Id}");
            }
            catch (Exception ex)
            {
                // Start-up failures are logged here only; OnStart's catch must not log them again.
                _logger?.Error($"Failed to start process '{_realExePath}': {ex.Message}");
                ex.Data[StartFailureLoggedKey] = true;

                CleanupFailedProcess();

                _ = FreeConsole();

                // Re-throw so the caller (OnStart) stops the service and signals the SCM
                throw;
            }
            finally
            {
                _ = SetConsoleCtrlHandler(IntPtr.Zero, true);
            }

            // --- The code below this point ONLY executes if Start() was successful ---

            // Persist PID and PreviousStopTimeout
            PersistProcessState(_childProcess.Id, true);

            // Begin async reading of output and error streams
            if (!enableConsoleUI)
            {
                _childProcess.BeginOutputReadLine();
                _childProcess.BeginErrorReadLine();
            }

            // Fire and forget the post-launch script when process confirmed running
            var capturedProcess = _childProcess;
            var capturedToken = token;

            Task.Run(async () =>
            {
                try
                {
                    if (await capturedProcess.WaitAndCheckStillRunningAsync(TimeSpan.FromSeconds(_options!.StartTimeoutInSeconds), capturedToken))
                    {
                        EmitHeartbeatPing(_options.HeartbeatUrl, AppConfig.HeartbeatUrlStartFlag, _options.HeartbeatUrlTimeoutInSeconds);
                        StartPostLaunchProcess();
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!string.IsNullOrWhiteSpace(_options?.PostLaunchExecutablePath))
                        _logger?.Info("Post-launch action cancelled because service is stopping.");
                }
                catch (Exception ex)
                {
                    _logger?.Error("Unexpected error in post-launch action.", ex);
                }
            }, capturedToken);
        }

        /// <summary>
        /// Initializes the stdout and stderr log writers based on the provided start options.
        /// </summary>
        /// <param name="options">The start options containing paths and rotation settings for stdout and stderr.</param>
        /// <remarks>
        /// - If <see cref="StartOptions.StdoutPath"/> is valid, a <see cref="Core.IO.RotatingStreamWriter"/> is created for stdout.
        /// - If <see cref="StartOptions.StderrPath"/> is provided:
        ///     - If it equals <see cref="StartOptions.StdoutPath"/> (case-insensitive), stderr shares the stdout writer.
        ///     - Otherwise, a separate <see cref="Core.IO.RotatingStreamWriter"/> is created for stderr.
        /// - If <see cref="StartOptions.StderrPath"/> is null, empty, or whitespace, no stderr writer is created.
        /// </remarks>
        private void HandleLogWriters(StartOptions options)
        {
            // Helper method to create a rotating writer if the path is valid.
            // Returns null silently for a null/whitespace path; logs an error if the path is invalid.
            IStreamWriter? CreateWriter(string? path)
            {
                if (string.IsNullOrWhiteSpace(path))
                    return null;

                if (!_pathValidator.IsValidPath(path))
                {
                    _logger?.Error($"Invalid log file path: {path}");
                    return null;
                }

                try
                {
                    return _streamWriterFactory.Create(
                        path,
                        options.EnableSizeRotation,
                        options.RotationSizeInBytes,
                        options.EnableDateRotation,
                        options.DateRotationType,
                        options.MaxRotations,
                        options.UseLocalTimeForRotation
                        );
                }
                catch (Exception ex)
                {
                    _logger?.Error($"Could not open log file '{path}'; continuing without redirection for this stream.", ex);
                    return null;
                }
            }

            // Always create stdout writer if path is valid
            _stdoutWriter = CreateWriter(options.StdoutPath);

            // Only create stderr writer if a path is provided
            if (!string.IsNullOrWhiteSpace(options.StderrPath))
            {
                // A non-null _stdoutWriter already implies StdoutPath is non-blank and passed IsValidPath
                // (CreateWriter returns null otherwise), so only StderrPath still needs validating here.
                if (_stdoutWriter != null && _pathValidator.IsValidPath(options.StderrPath))
                {
                    var canonStdErr = Helper.NormalizePath(options.StderrPath);
                    var canonStdOut = Helper.NormalizePath(options.StdoutPath);

                    // If stderr path equals stdout path (explicitly), use the same writer
                    if (string.Equals(canonStdErr, canonStdOut, StringComparison.OrdinalIgnoreCase))
                    {
                        _stderrWriter = _stdoutWriter;
                        return;
                    }
                }
                _stderrWriter = CreateWriter(options.StderrPath);
            }
        }

        /// <summary>
        /// Handles redirected standard output from the child process.
        /// Writes output lines to the rotating stdout writer and logs errors.
        /// </summary>
        private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            var writer = _stdoutWriter;        // snapshot
            if (writer == null) return;
            try { writer.WriteLine(e.Data); }
            catch (ObjectDisposedException) { /* shutting down */ }
            catch (Exception ex) { _logger?.Warn($"Failed to write stdout line: {ex.Message}"); }
        }

        /// <summary>
        /// Handles redirected standard error output from the child process.
        /// Writes error lines to the rotating stderr writer and logs errors.
        /// </summary>
        private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            var writer = _stderrWriter;        // snapshot
            if (writer == null) return;
            try { writer.WriteLine(e.Data); }
            catch (ObjectDisposedException) { /* shutting down */ }
            catch (Exception ex) { _logger?.Warn($"Failed to write stderr line: {ex.Message}"); }
        }

        /// <summary>
        /// Sets the priority class of the child process.
        /// Logs info on success or a warning if it fails.
        /// </summary>
        /// <param name="priority">The process priority to set.</param>
        public void SetProcessPriority(ProcessPriorityClass priority)
        {
            if (_childProcess == null)
            {
                _logger?.Warn("SetProcessPriority called before child process was started; ignoring.");
                return;
            }

            try
            {
                _childProcess.PriorityClass = priority;
                _logger?.Info($"Set process priority to {_childProcess.PriorityClass}.");
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Failed to set priority: {ex.Message}");
            }
        }

        #endregion

        #region Exit Handling and Process State

        /// <summary>
        /// Event handler for the child process's Exited event.
        /// Evaluates the exit code and determines whether to perform a graceful shutdown
        /// or trigger the recovery sequence based on failure thresholds.
        /// </summary>
        /// <param name="sender">The source of the event (the child process).</param>
        /// <param name="e">Event data containing no specific exit information.</param>
        private async void OnProcessExited(object? sender, EventArgs e)
        {
            try
            {
                // Initial fast-path check
                if (_isTearingDown || _disposed || _isRebooting || _options == null) return;

                _logger?.Info("Child process exit detected via event.");

                bool needsRecovery = false;
                bool shouldStop = false;
                int exitCode = -1;

                // The await sits inside this method's outer try: if teardown disposes the semaphore while
                // we are suspended here, the ObjectDisposedException is caught by our handler below.
                await _healthCheckSemaphore.WaitAsync(_cancellationSource?.Token ?? CancellationToken.None);

                try
                {
                    // Re-check state after acquiring the lock to ensure we didn't
                    // race with ExecuteTeardown while waiting for the semaphore.
                    if (_isTearingDown || _disposed) return;

                    // State cleanup inside the lock boundary to eliminate telemetry snapshot sync races
                    ClearProcessState();

                    try
                    {
                        exitCode = _childProcess?.ExitCode ?? -1;
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warn($"Failed to get exit code: {ex.Message}");
                    }

                    (needsRecovery, shouldStop) = EvaluateExitOutcome(exitCode, "OnProcessExited");
                }
                finally
                {
                    // Ensure we only release if the semaphore wasn't disposed mid-try
                    try { _healthCheckSemaphore.Release(); }
                    catch (ObjectDisposedException) { /* Ignored during teardown */ }
                }

                // Determine if this is an error exit that will result in a hard service stop
                bool isCleanExit = exitCode == 0 && !(_options.RecoveryOnCleanExit && _recoveryActionEnabled);
                bool isErrorStop = shouldStop && !isCleanExit; // True if it's an unrecovered crash or quota hit

                // Trigger failure signal if local recovery handles it OR if recovery is disabled and it's an error exit
                if ((needsRecovery || isErrorStop) && !_isTearingDown && !_disposed)
                {
                    EmitHeartbeatPing(_options.HeartbeatUrl, AppConfig.HeartbeatUrlFailFlag, _options.HeartbeatUrlTimeoutInSeconds);
                }

                // Actions outside the lock to avoid holding the semaphore during I/O or delays
                if (shouldStop)
                {
                    if (exitCode != 0) RunFailureProgram();
                    Stop();
                }
                else if (needsRecovery)
                {
                    // Calculate delay: Heartbeat interval minus a 5s buffer, minimum 5s.
                    var delayMs = Math.Max(ClampTimeout(_options.HeartbeatIntervalInSeconds) - AppConfig.RecoverySchedulingDelayMs, AppConfig.RecoverySchedulingDelayMs);
                    _logger?.Info($"[OnProcessExited] Failure threshold reached. Scheduling recovery in {delayMs / AppConfig.MillisecondsPerSecond}s...");

                    // Fire-and-forget the recovery task safely
                    _ = ScheduleRecoveryAsync(delayMs);
                }
            }
            catch (ObjectDisposedException)
            {
                _logger?.Info("OnProcessExited: Semaphore disposed during wait. Teardown in progress.");
            }
            catch (OperationCanceledException)
            {
                _logger?.Info("OnProcessExited: Process exit cancelled. Teardown in progress.");
            }
            catch (Exception ex)
            {
                _logger?.Error("OnProcessExited failed.", ex);
            }

            // Helper local function to handle the asynchronous wait and safety checks
            async Task ScheduleRecoveryAsync(int delay)
            {
                bool recoveryTriggered = false;
                try
                {
                    // Use the cancellation token to allow the delay to be aborted during service shutdown
                    await Task.Delay(delay, _cancellationSource?.Token ?? CancellationToken.None);

                    // Re-check state after the delay to ensure we aren't mid-shutdown
                    if (!_isTearingDown && !_disposed)
                    {
                        await InitiateRecoveryAsync();
                        recoveryTriggered = true; // Successfully handed off to the recovery orchestrator
                    }
                }
                catch (OperationCanceledException)
                {
                    _logger?.Info("Scheduled recovery cancelled due to service shutdown.");
                }
                catch (Exception ex)
                {
                    _logger?.Error($"Unexpected error during scheduled recovery: {ex.Message}");
                }
                finally
                {
                    // SAFETY RESET: If we reach this line, InitiateRecoveryAsync was skipped
                    // or the delay threw an exception. We MUST clear the gatekeeper flag.
                    // Only reset if we didn't hand off to the orchestrator.
                    // If we hand off, InitiateRecoveryAsync() is responsible for managing the state.
                    if (!recoveryTriggered)
                    {
                        // Use the token here to ensure we don't block shutdown if contention is high
                        var ct = _cancellationSource?.Token ?? CancellationToken.None;
                        try
                        {
                            await _healthCheckSemaphore.WaitAsync(ct);
                            try { _isRecovering = false; }
                            finally { _healthCheckSemaphore.Release(); }
                        }
                        catch (OperationCanceledException)
                        {
                            _logger?.Info("ScheduleRecoveryAsync: Cleanup cancelled; service shutting down.");
                        }
                        catch (ObjectDisposedException)
                        {
                            _logger?.Info("ScheduleRecoveryAsync: Semaphore disposed; cleanup abandoned.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Evaluates child process exit code against recovery configuration options,
        /// logging the event and determining whether to trigger recovery or stop the service.
        /// </summary>
        /// <param name="exitCode">The exit code of the terminated process, or null if unreachable.</param>
        /// <param name="source">The caller context tag for log messages (e.g., "OnProcessExited" or "CheckHealth").</param>
        /// <param name="isHealthCheck">Indicates whether the evaluation originates from periodic health monitoring polling, allowing failure tracking regardless of process exit event state.</param>
        /// <returns>A tuple indicating whether recovery is needed or if the service should stop.</returns>
        private (bool NeedsRecovery, bool ShouldStop) EvaluateExitOutcome(int? exitCode, string source, bool isHealthCheck = false)
        {
            if (_options == null)
            {
                return (false, true);
            }

            if (exitCode == 0)
            {
                if (_options.RecoveryOnCleanExit && (_recoveryActionEnabled || isHealthCheck))
                {
                    _logger?.Info($"[{source}] Child process exited successfully (Code 0). RecoveryOnCleanExit is ENABLED. Checking recovery...");
                    return (RegisterFailureAndCheckRecovery(source), false);
                }

                _logger?.Info($"[{source}] Child process exited successfully (Code 0). Service will stop.");
                return (false, true);
            }

            string exitCodeText = exitCode.HasValue
                ? $"{exitCode.Value} (0x{exitCode.Value:X8})"
                : "unavailable";

            // Registers failure and checks recovery thresholds if recovery is enabled or if invoked from a health check pass.
            // Otherwise, logs an error and initiates a service stop sequence.
            if (_recoveryActionEnabled || isHealthCheck)
            {
                _logger?.Warn($"[{source}] Child process exited with code {exitCodeText}. Recovery is enabled; registering failure...");
                return (RegisterFailureAndCheckRecovery(source), false);
            }

            _logger?.Error($"[{source}] Process exited with code {exitCodeText} and recovery is disabled.");
            return (false, true);
        }

        /// <summary>
        /// Updates the service's existing database row with the PID, and optionally PreviousStopTimeout; sets
        /// ActiveStdoutPath and ActiveStderrPath when <paramref name="pid"/> is non-null and clears them when it is null.
        /// Does nothing if the service has no row.
        /// </summary>
        /// <param name="pid">PID.</param>
        /// <param name="setPreviousStopTimeout">Indicates whether to set previous stop timeout.</param>
        private void PersistProcessState(int? pid, bool setPreviousStopTimeout)
        {
            if (string.IsNullOrWhiteSpace(_serviceName))
                return;

            try
            {
                // Only the runtime state crosses the pipe: the host writes these columns and nothing else, so the
                // service account can never change its own (or any other) service's configuration.
                var state = new ServiceRuntimeStateDto
                {
                    Pid = pid,
                    ActiveStdoutPath = pid == null ? null : _options?.StdoutPath,
                    ActiveStderrPath = pid == null ? null : _options?.StderrPath,
                    UpdatePreviousStopTimeout = setPreviousStopTimeout,
                    PreviousStopTimeout = setPreviousStopTimeout ? _options?.StopTimeoutInSeconds : null,
                };

                _namedPipesService!.UpdateRuntimeState(_serviceName, state);
            }
            catch (Exception ex)
            {
                _logger?.Error($"Failed to persist PID {pid} for service '{_serviceName}'.", ex);
            }
        }

        /// <summary>
        /// Resets PID to null in database and clears ActiveStdoutPath and ActiveStderrPath.
        /// </summary>
        private void ClearProcessState()
        {
            PersistProcessState(null, false);
        }

        #endregion

        #region Health Monitoring and Recovery

        /// <summary>
        /// Determines whether health monitoring and automated recovery actions are fully enabled based on startup options.
        /// </summary>
        private static bool IsRecoveryEnabled(StartOptions options)
        {
            return options.EnableHealthMonitoring &&
                   options.HeartbeatIntervalInSeconds > 0 &&
                   options.MaxFailedChecks > 0 &&
                   options.RecoveryAction != RecoveryAction.None;
        }

        /// <summary>
        /// Sets up health monitoring for the child process using a timer.
        /// Starts the timer only when recovery is enabled (<see cref="IsRecoveryEnabled"/>): health monitoring is on,
        /// the heartbeat interval and max failed checks are positive, and the recovery action is not <see cref="RecoveryAction.None"/>.
        /// </summary>
        /// <param name="options">The start options containing health check configuration.</param>
        private void SetupHealthMonitoring(StartOptions options)
        {
            if (_recoveryActionEnabled)
            {
                _healthCheckTimer = _timerFactory.Create(options.HeartbeatIntervalInSeconds * (double)AppConfig.MillisecondsPerSecond);
                _healthCheckTimer.Elapsed += CheckHealth;
                _healthCheckTimer.AutoReset = true;
                _healthCheckTimer.Start();

                _logger?.Info("Health monitoring started.");
            }
        }

        /// <summary>
        /// Periodically evaluates the health of the child process.
        /// Increments failure counters if the process is missing or crashed, and triggers recovery logic
        /// when the maximum failure threshold is reached.
        /// </summary>
        /// <param name="sender">The timer instance that triggered the health check.</param>
        /// <param name="e">Event data containing the time the check was triggered.</param>
        /// <remarks>
        /// This method acts as an async void event handler for timer ticks and delegates execution to
        /// <see cref="CheckHealthCoreAsync"/>.
        /// </remarks>
        private async void CheckHealth(object? sender, ElapsedEventArgs e)
        {
            await CheckHealthCoreAsync(sender, e);
        }

        /// <summary>
        /// Core internal asynchronous implementation for health monitoring checks.
        /// Implements a thread-safe "gatekeeper" pattern using <see cref="_isRecovering"/>.
        /// Exposed internally for deterministic testing and genuine task awaiting.
        /// </summary>
        /// <param name="sender">The timer instance that triggered the health check.</param>
        /// <param name="e">Event data containing the time the check was triggered.</param>
        internal async Task CheckHealthCoreAsync(object? sender, ElapsedEventArgs? e)
        {
            try
            {
                // Preliminary fast-fail check outside the lock
                if (_isTearingDown || _disposed || _isRebooting || _isRecovering) return;

                bool needsRecovery = false;
                bool shouldStop = false;
                bool performStabilityCheck = false;

                // 1. FAST ASYNCHRONOUS LOCK: Only evaluate memory state
                try
                {
                    await _healthCheckSemaphore.WaitAsync(_cancellationSource?.Token ?? CancellationToken.None);
                }
                catch (ObjectDisposedException)
                {
                    // Teardown in progress; abandon recovery quietly.
                    _logger?.Info("CheckHealth: Semaphore disposed during wait. Teardown in progress.");
                    return;
                }
                catch (OperationCanceledException)
                {
                    _logger?.Info("CheckHealth: health check cancelled. Teardown in progress.");
                    return;
                }

                try
                {
                    // Double-check: If we are already recovering, exit immediately
                    if (_isTearingDown || _disposed || _isRecovering) return;

                    // Capture _childProcess into a local variable to ensure atomicity.
                    var process = _childProcess;

                    bool isFailed = process == null || process.HasExited;
                    if (isFailed)
                    {
                        int? exitCode = null;
                        try { exitCode = process?.ExitCode; } catch (Exception ex) { _logger?.Warn($"Health check could not read ExitCode (treating as failure): {ex.Message}"); }

                        (needsRecovery, shouldStop) = EvaluateExitOutcome(exitCode, "CheckHealth", isHealthCheck: true);

                        // PLACEMENT 1: Alert the external monitor immediately if we are escalating to full recovery action
                        if (needsRecovery && _options != null)
                        {
                            EmitHeartbeatPing(_options.HeartbeatUrl, AppConfig.HeartbeatUrlFailFlag, _options.HeartbeatUrlTimeoutInSeconds);
                        }
                    }
                    else
                    {
                        // PROCESS IS HEALTHY
                        if (_failedChecks > 0)
                        {
                            _logger?.Info("Child process is healthy again. Resetting transient failure count.");

                            // PLACEMENT 2: Send an explicit structural /start signal showing recovery completed
                            if (_options != null)
                                EmitHeartbeatPing(_options.HeartbeatUrl, AppConfig.HeartbeatUrlStartFlag, _options.HeartbeatUrlTimeoutInSeconds);

                            // Always reset memory count immediately so we don't trigger recovery again unnecessarily
                            _failedChecks = 0;
                        }
                        else
                        {
                            // PLACEMENT 3: Standard routine operational tick (clean pass)
                            if (_options != null)
                                EmitHeartbeatPing(_options.HeartbeatUrl, string.Empty, _options.HeartbeatUrlTimeoutInSeconds);
                        }

                        // Flag to perform the stability check (a host pipe round trip) outside the lock
                        performStabilityCheck = true;
                    }
                }
                finally
                {
                    try { _healthCheckSemaphore.Release(); }
                    catch (ObjectDisposedException) { /* Ignored during teardown */ }
                }

                // Actions outside the critical section
                if (performStabilityCheck)
                {
                    // STABILITY CHECK (host pipe I/O)
                    // This is safely outside the health lock, preventing it from stalling OnProcessExited.
                    await ConditionalResetRestartAttemptsAsync(_options!, _cancellationSource?.Token ?? CancellationToken.None);
                }

                if (shouldStop) Stop();

                // Runs outside the health lock so recovery cannot stall OnProcessExited.
                if (needsRecovery) await InitiateRecoveryAsync();
            }
            catch (Exception ex)
            {
                _logger?.Error("Critical error in health check loop.", ex);
            }
        }

        /// <summary>
        /// Atomically registers a health check failure and evaluates if recovery should be initiated.
        /// Assumes the caller has already acquired the _healthCheckSemaphore.
        /// </summary>
        /// <param name="source">The caller context tag for log messages (e.g., "OnProcessExited" or "CheckHealth").</param>
        private bool RegisterFailureAndCheckRecovery(string source)
        {
            // Gatekeeper: If we are already recovering, do not increment or log more failures
            if (_isRecovering) return false;

            _failedChecks++;

            if (_failedChecks >= _maxFailedChecks)
            {
                // Set this immediately to block other threads/timers from incrementing
                // while we are waiting for the recovery task to execute.
                _isRecovering = true;

                // Log inside the threshold block to guarantee it prints exactly once per recovery cycle
                _logger?.Warn($"[{source}] Health check failed ({_failedChecks}/{_maxFailedChecks}). Initiating recovery.");
                return true;
            }

            _logger?.Warn($"[{source}] Health check failed ({_failedChecks}/{_maxFailedChecks}).");
            return false;
        }

        /// <summary>
        /// Orchestrates the recovery sequence when the child process is deemed unhealthy.
        /// Handles restart quota management, persistence of attempts, and execution of the recovery strategy.
        /// </summary>
        /// <remarks>
        /// This method uses a "Gatekeeper" pattern via the <c>_isRecovering</c> flag to ensure that
        /// only one recovery action is executed at a time, even if multiple health checks fail
        /// simultaneously. The flag is reset in a <c>finally</c> block so that monitoring can resume
        /// after a non-terminal action or after any action that threw. After a successful
        /// <see cref="RecoveryAction.RestartService"/> or <see cref="RecoveryAction.RestartComputer"/>
        /// the gate deliberately stays closed, because this service instance is about to be replaced.
        /// </remarks>
        private async Task InitiateRecoveryAsync()
        {
            // Tracks if we actually succeeded in executing a terminal action.
            bool recoveryActionSucceeded = false;
            // We use this flag to decide if the gate should reopen.
            // For Reboot/RestartService, the gate should stay closed forever for this instance.
            bool shouldReopenGate = true;

            try
            {
                bool shouldStop = false;
                int currentAttempts = 0;

                try
                {
                    await _healthCheckSemaphore.WaitAsync(_cancellationSource?.Token ?? CancellationToken.None);
                }
                catch (ObjectDisposedException)
                {
                    // Teardown in progress; abandon recovery quietly.
                    _logger?.Info("InitiateRecoveryAsync: Semaphore disposed during wait. Teardown in progress.");
                    return;
                }
                catch (OperationCanceledException)
                {
                    _logger?.Info("InitiateRecoveryAsync: Wait cancelled. Teardown in progress.");
                    return;
                }

                try
                {
                    // Guard: teardown or a reboot may have started while we waited for the lock
                    if (_isTearingDown || _disposed || _isRebooting) return;

                    // _maxRestartAttempts == 0 means unlimited restart attempts
                    if (_maxRestartAttempts > 0)
                    {
                        var ct = _cancellationSource?.Token ?? CancellationToken.None;
                        var ca = await GetRestartAttemptsAsync(ct);

                        // A read cancelled by a stop comes back as 0, which is not a count: a stop that began
                        // during the read abandons the recovery instead of dispatching it as attempt 1
                        if (ct.IsCancellationRequested || _isTearingDown || _disposed) return;

                        if (ca == null)
                        {
                            _logger?.Error("Failed to read restart attempts from persistent storage. Aborting recovery.");
                            return;
                        }

                        currentAttempts = ca.Value;

                        if (currentAttempts >= _maxRestartAttempts)
                        {
                            _logger?.Error($"Maximum restart attempts reached ({_maxRestartAttempts}). Stopping service.");
                            await SaveRestartAttemptsAsync(0, ct);  // Reset for next manual start
                            shouldStop = true;
                        }
                        else
                        {
                            currentAttempts++;
                            await SaveRestartAttemptsAsync(currentAttempts, ct);
                        }
                    }

                    // Set the recovery state (MANDATORY for both limited and unlimited)
                    if (!shouldStop)
                    {
                        _failedChecks = 0;
                        _isRecovering = true; // Set flag to block other health checks: GATE CLOSED

                        // Determine if we *intend* to lock the gate forever
                        // If the action is terminal for this process instance, don't reopen the gate.
                        if (_recoveryAction == RecoveryAction.RestartComputer ||
                            _recoveryAction == RecoveryAction.RestartService)
                        {
                            shouldReopenGate = false;
                        }
                    }
                }
                finally
                {
                    // ALWAYS release the semaphore in a finally block.
                    // Teardown may have disposed it while we were inside the guarded region.
                    try { _healthCheckSemaphore.Release(); }
                    catch (ObjectDisposedException) { /* Ignored during teardown */ }
                }

                if (shouldStop)
                {
                    RunFailureProgram();
                    Stop();
                    return;
                }

                // Teardown does not take _healthCheckSemaphore, so a stop may have begun since the guard above
                if (_isTearingDown || _disposed) return;

                try
                {
                    // Execute the action and mark success only if no exception occurred
                    ExecuteRecoveryAction(currentAttempts);
                    recoveryActionSucceeded = true;
                }
                catch (Exception ex)
                {
                    _logger?.Error($"Critical error during recovery execution: {ex.Message}");
                    // recoveryActionSucceeded remains false
                }
            }
            finally
            {
                // REOPEN GATE IF:
                // 1. The action wasn't meant to be terminal (shouldReopenGate is true) OR
                // 2. The terminal action failed (recoveryActionSucceeded is false)
                if (shouldReopenGate || !recoveryActionSucceeded)
                {
                    _isRecovering = false;
                }
            }
        }

        /// <summary>
        /// Dispatches the configured <see cref="RecoveryAction"/> by delegating to
        /// the appropriate <see cref="Helpers.IServiceHelper"/> method (restart service,
        /// restart child process, or reboot computer).
        /// </summary>
        /// <remarks>
        /// This method is invoked exclusively by <see cref="InitiateRecoveryAsync"/>
        /// after the gatekeeper flag (<see cref="_isRecovering"/>) has been set and
        /// restart-attempt persistence has been recorded. It assumes the quota check
        /// has already passed and does not enforce <see cref="_maxRestartAttempts"/>.
        /// </remarks>
        /// <param name="attemptCount">The current restart attempt number, logged for diagnostics.</param>
        private void ExecuteRecoveryAction(int attemptCount)
        {
            // LOGGING: Omit the attempt counter in unlimited mode to prevent displaying a misleading '0'.
            string attemptStatus = _maxRestartAttempts > 0
                ? $"({attemptCount}/{_maxRestartAttempts})"
                : "(unlimited)";

            _logger?.Warn($"Performing recovery action '{_recoveryAction}' {attemptStatus}.");

            // Prune exited hooks
            lock (_trackedHooks)
            {
                for (int i = _trackedHooks.Count - 1; i >= 0; i--)
                {
                    var h = _trackedHooks[i];
                    try
                    {
                        if (h.Process == null || h.Process.HasExited)
                        {
                            h.Dispose();
                            _trackedHooks.RemoveAt(i);
                        }
                    }
                    catch { /* leave for teardown */ }
                }
            }

            switch (_recoveryAction)
            {
                case RecoveryAction.RestartService:
                    _serviceHelper.RestartService(_serviceName!, _logger);
                    break;

                case RecoveryAction.RestartProcess:
                    _serviceHelper.RestartProcess(
                        _childProcess,
                        (exe, args, dir, envVars, allowOverriddenRuntimeVars, ct) =>
                        {
                            // Mutually exclusive with ExecuteTeardown, which holds this lock for its whole run:
                            // either the relaunch completes first and Cleanup kills the new child, or teardown
                            // has begun and the relaunch is skipped. Teardown never waits on this thread.
                            lock (_teardownLock)
                            {
                                if (_isTearingDown || _disposed)
                                {
                                    _logger?.Info("Recovery relaunch skipped: the service is stopping.");
                                    return false;
                                }

                                StartProcess(exe, args, dir, envVars, allowOverriddenRuntimeVars, ct);
                                SetProcessPriority(_options?.Priority ?? ProcessPriorityClass.Normal);
                                SetProcessCpuAffinity(_options?.CpuAffinity);
                                return true;
                            }
                        },
                        _realExePath!,
                        _realArgs!,
                        _workingDir!,
                        _environmentVariables,
                        _options?.AllowOverriddenRuntimeVars ?? false,
                        _logger,
                        ClampTimeout(_options?.StopTimeoutInSeconds ?? AppConfig.DefaultStopTimeout),
                        _cancellationSource?.Token ?? CancellationToken.None
                    );
                    break;

                case RecoveryAction.RestartComputer:
                    try
                    {
                        _isRebooting = true;
                        _serviceHelper.RestartComputer(_logger);
                    }
                    catch
                    {
                        _isRebooting = false; // reboot didn't happen; allow recovery/teardown to continue
                        throw;
                    }
                    break;

                default:
                    _logger?.Info($"Recovery action '{_recoveryAction}' requires no specific logic.");
                    break;
            }
        }

        /// <summary>
        /// Asynchronously emits an out-of-band diagnostic heartbeat ping to the configured external monitoring endpoint.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This operation runs entirely inside a fire-and-forget background task context. It is designed to be
        /// non-blocking and fail-silent to ensure that network latency, DNS failures, or remote proxy outages
        /// never delay or destabilize the primary process supervision loop.
        /// </para>
        /// <para>
        /// Outbound requests are managed using a short timeout threshold to prevent backing up thread pool workers
        /// or exhausting available network socket allocations during persistent endpoint blackouts.
        /// </para>
        /// <para>
        /// If a lifecycle suffix is provided but extended flags are disabled (<see cref="StartOptions.EnableHeartbeatUrlFlags"/> is false),
        /// the method exits immediately without scheduling a background task or making a network request.
        /// </para>
        /// </remarks>
        /// <param name="baseUrl">The absolute base target destination URL (e.g., "https://hc-ping.com/your-uuid" or "https://hc-ping.com/your-uuid?key=val").</param>
        /// <param name="suffix">An optional trailing lifecycle flag state indicator to append to the base URL (e.g., "start" or "fail"). Pass null or empty for a standard health check loop pass.</param>
        /// <param name="timeoutSeconds">The maximum duration in seconds allowed for the HTTP connection handshake and headers transmission before automatic cancellation.</param>
        private void EmitHeartbeatPing(string? baseUrl, string suffix, int timeoutSeconds)
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || _options == null || !_options.EnableHealthMonitoring) return;

            // Capture the configuration state instantly on the caller thread to avoid thread-race NullReferenceExceptions
            bool enableFlags = _options.EnableHeartbeatUrlFlags;

            if (!string.IsNullOrEmpty(suffix) && !enableFlags) return;

            // Fire-and-forget safely wrapped in an isolated background Task context
            Task.Run(async () =>
            {
                try
                {
                    // Parse the base URL first so a malformed value fails here rather than at request time
                    var baseUri = new Uri(baseUrl);
                    var targetUri = baseUri;
                    if (!string.IsNullOrEmpty(suffix))
                    {
                        var builder = new UriBuilder(baseUri);

                        // UriBuilder keeps the existing query when only the path changes, so the flag lands in the path.
                        string currentPath = builder.Path.EndsWith("/") ? builder.Path : builder.Path + "/";
                        builder.Path = currentPath + suffix.TrimStart('/');

                        targetUri = builder.Uri;
                    }

                    var flagLabel = string.IsNullOrEmpty(suffix) ? "routine" : suffix.TrimStart('/');
                    _logger?.Debug($"Emitting heartbeat ping to: {Helpers.ServiceHelper.MaskUrl(targetUri.ToString())} (flag: {flagLabel})");

                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
                    {
                        // Execute using ResponseHeadersRead to avoid allocating buffers or reading potential body payload bytes
                        using (var response = await SharedPingClient.GetAsync(targetUri, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                        {
                            if (!response.IsSuccessStatusCode)
                            {
                                _logger?.Debug($"Heartbeat ping to {Helpers.ServiceHelper.MaskUrl(targetUri.ToString())} (flag: {flagLabel}) returned unexpected status code: {(int)response.StatusCode} ({response.StatusCode})");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Fail-silent constraint: Log strictly at debug/trace level to eliminate local disk saturation if the network goes completely down
                    _logger?.Debug($"Heartbeat ping to base URL '{Helpers.ServiceHelper.MaskUrl(baseUrl)}' failed silently.", ex);
                }
            });
        }

        #endregion

        #region Teardown and Process Termination

        /// <summary>
        /// Orchestrates the shared teardown logic for both service stops and system shutdowns.
        /// Handles cancellation, event invocation, and resource cleanup.
        /// </summary>
        /// <param name="reason">The context of the teardown (e.g., "Stop" or "Shutdown") used for logging purposes.</param>
        /// <returns>
        /// <see langword="true"/> if the teardown completed in this call or had already run (or is running) on another;
        /// <see langword="false"/> if it threw, in which case the tearing-down flag is cleared so a later stop can retry.
        /// </returns>
        private bool ExecuteTeardown(TeardownReason reason)
        {
            // Use a local flag to track if we actually performed the work
            bool performedCleanup = false;

            lock (_teardownLock)
            {
                if (_disposed || _isTearingDown) return true;

                _isTearingDown = true;

                // Stop health check timer IMMEDIATELY to prevent interference
                try
                {
                    if (_healthCheckTimer != null)
                    {
                        _healthCheckTimer.Elapsed -= CheckHealth;
                        _healthCheckTimer.Stop();
                        _healthCheckTimer.Dispose();
                        _healthCheckTimer = null;
                    }
                    _logger?.Info("Health check timer disabled during teardown");
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"Error stopping health check timer: {ex.Message}");
                }

                try
                {
                    _logger?.Info($"Executing teardown for reason: {reason}");
                    _cancellationSource?.Cancel();
                    OnStoppedForTest?.Invoke();

                    Cleanup();

                    performedCleanup = true;
                }
                catch (Exception ex)
                {
                    _logger?.Error($"Teardown error during {reason}.", ex);

                    // Reset the tearing down flag so the service can attempt recovery
                    // if the child process exits or the SCM attempts another stop.
                    _isTearingDown = false;
                }
                finally
                {
                    // Only dispose of core resources and set _disposed = true
                    // if the teardown actually succeeded.
                    if (performedCleanup)
                    {
                        _disposed = true;

                        try { _cancellationSource?.Dispose(); } catch (Exception ex) { _logger?.Warn($"Disposing _cancellationSource failed: {ex.Message}"); }
                        _cancellationSource = null;

                        try { _restartAttemptsSemaphore.Dispose(); } catch (Exception ex) { _logger?.Warn($"Disposing _restartAttemptsSemaphore failed: {ex.Message}"); }
                        try { _healthCheckSemaphore.Dispose(); } catch (Exception ex) { _logger?.Warn($"Disposing _healthCheckSemaphore failed: {ex.Message}"); }
                    }
                }
            }

            return performedCleanup;
        }

        /// <summary>
        /// Orchestrates the full cleanup sequence: unhooking events, running the pre-stop hook,
        /// terminating the child process tree, and running the post-stop hook.
        /// </summary>
        private void Cleanup()
        {
            // reset PID
            ClearProcessState();

            // 0. Robustness Guard: If options are null, we haven't initialized hooks or process paths yet.
            if (_options == null)
            {
                _logger?.Debug("Cleanup called before service options were initialized. Bypassing hook execution.");
                return;
            }

            try
            {
                // 1. Unhook Exited event early so we don't trigger "unexpected exit" logic
                if (_childProcess != null)
                    _childProcess.Exited -= OnProcessExited;

                // 2. Pre-Stop Hook
                // Even if this fails, we usually want to continue killing the main process
                var preStopSuccess = StartPreStopProcess(_options);

                if (!preStopSuccess && _options.PreStopLogAsError)
                {
                    _logger?.Error("Pre-stop failed. Manual intervention may be required, but continuing cleanup to avoid orphans.");
                }

                // 3. Main Kill Sequence (with SCM Heartbeats)
                if (_childProcess != null)
                {
                    SafeKillProcess(_childProcess, ClampTimeout(_options.StopTimeoutInSeconds));

                    // Only cancel if redirection was active AND the stream is actually open
                    if (_childProcess.StartInfo.RedirectStandardOutput)
                    {
                        try { _childProcess.CancelOutputRead(); } catch { /* Ignore if already stopped */ }
                        _childProcess.OutputDataReceived -= OnOutputDataReceived;
                    }
                    if (_childProcess.StartInfo.RedirectStandardError)
                    {
                        try { _childProcess.CancelErrorRead(); } catch { /* Ignore if already stopped */ }
                        _childProcess.ErrorDataReceived -= OnErrorDataReceived;
                    }
                }

                // 4. Final Cleanup of all tracked processes
                lock (_trackedHooks)
                {
                    foreach (var hook in _trackedHooks)
                    {
                        if (hook.Process == null) continue;

                        try
                        {
                            // Always check HasExited first
                            if (!HasTrackedHookExited(hook.Process))
                            {
                                var opName = string.IsNullOrWhiteSpace(hook.OperationName) ? "unnamed" : hook.OperationName;
                                int pid = 0;

                                // Process.Id can throw if the process is in a weird state
                                try { pid = hook.Process.Id; } catch { /* Ignored */ }

                                _logger?.Info($"Cleaning up orphaned {opName} hook process tree (PID: {pid}).");

                                // 1. Issue the kill request
                                try
                                {
                                    KillTrackedHook(hook.Process);
                                }
                                catch (Exception killEx)
                                {
                                    _logger?.Warn($"Failed to send Kill signal to {opName} hook: {killEx.Message}");
                                }

                                // 2. Bounded wait with SCM heartbeat pulses
                                int timeoutMs = GetHookCleanupTimeoutMs();
                                int pulseIntervalMs = AppConfig.SafeKillProcessPulseIntervalMs;
                                int elapsedMs = 0;

                                while (!HasTrackedHookExited(hook.Process) && elapsedMs < timeoutMs)
                                {
                                    int waitTime = Math.Min(pulseIntervalMs, timeoutMs - elapsedMs);

                                    // Request additional time to prevent SCM from terminating the service during a slow kernel teardown
                                    _serviceHelper.RequestAdditionalTime(this, _scmAdditionalTimeMs, null);

                                    if (WaitForTrackedHookExit(hook.Process, waitTime))
                                    {
                                        break;
                                    }

                                    elapsedMs += waitTime;
                                }

                                // 3. Evaluate outcome
                                if (!HasTrackedHookExited(hook.Process))
                                {
                                    _logger?.Warn($"Tracked hook '{opName}' (PID: {pid}) did not exit within the {timeoutMs}ms budget. Proceeding with teardown to avoid SCM hang.");
                                }
                                else
                                {
                                    _logger?.Info($"Tracked hook '{opName}' cleaned up successfully.");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            // Log locally for debug, but don't let it stop the loop
                            _logger?.Error("Cleanup of tracked hook failed.", ex);
                        }
                    }

                    // Cleanup and dispose tracked hooks
                    CleanupTrackedHooks();
                }

                // 5. Post-Stop Hook
                StartPostStopProcess();

                try
                {
                    // Dispose output writers for stdout and stderr streams
                    var stdout = Interlocked.Exchange(ref _stdoutWriter, null);
                    var stderr = Interlocked.Exchange(ref _stderrWriter, null);

                    try { stdout?.Dispose(); }
                    catch (Exception ex) { _logger?.Warn($"Failed to dispose stdout writer: {ex.Message}"); }

                    if (!ReferenceEquals(stderr, stdout))
                    {
                        try { stderr?.Dispose(); }
                        catch (Exception ex) { _logger?.Warn($"Failed to dispose stderr writer: {ex.Message}"); }
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"Failed to dispose output writers: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger?.Error($"Failed to kill child process: {ex.Message}");
            }
            finally
            {
                if (_childProcess != null)
                {
                    _childProcess.Dispose();
                    _childProcess = null;
                }
            }
        }

        /// <summary>
        /// Cleans up the child process object if it fails to start, ensuring event handlers
        /// are detached and the object is disposed before it can cause secondary exceptions.
        /// </summary>
        private void CleanupFailedProcess()
        {
            if (_childProcess == null) return;

            try
            {
                // Unsubscribe from events we attached before calling .Start()
                _childProcess.OutputDataReceived -= OnOutputDataReceived;
                _childProcess.ErrorDataReceived -= OnErrorDataReceived;
                _childProcess.Exited -= OnProcessExited;

                _childProcess.Dispose();
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Secondary error during failed process cleanup: {ex.Message}");
            }
            finally
            {
                _childProcess = null;
            }
        }

        /// <summary>
        /// Stops the specified process and its descendant processes in a service-safe manner.
        /// Attempts a graceful shutdown of the main process first (Ctrl+C / close window),
        /// then initiates cleanup of any remaining descendant processes.
        /// The stop sequence runs on a background thread while periodically reporting
        /// wait hints to the Service Control Manager.
        /// </summary>
        /// <param name="process">The process to stop.</param>
        /// <param name="timeoutMs">
        /// The maximum time, in milliseconds, to allow each stop operation to complete.
        /// The same timeout is applied to the main process and descendant cleanup.
        /// </param>
        private void SafeKillProcess(IProcessWrapper process, int timeoutMs)
        {
            // Intentionally do NOT skip when process.HasExited: descendants may still be
            // alive even after the parent exits, so we always run the cleanup path.
            if (process == null) return;

            try
            {
                _logger?.Info($"Starting stop sequence for {process.Format()} (Timeout: {timeoutMs}ms)");

                // 1. Run the blocking process.Stop call on a background thread
                // This ensures we call it exactly once with the full timeout.

                // Capture lineage info while the parent is definitely alive
                var parentPid = 0;
                var parentStartTime = DateTime.MinValue;
                try
                {
                    parentPid = process.Id;
                    parentStartTime = process.StartTime;
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"SafeKillProcess error while getting process PID and StartTime: {ex.Message}");
                }

                // --- PRE-STOP SCAN ---
                int childCount = 0;
                try
                {
                    // Use GetAllDescendants to scan the entire deep tree instead of just Level 1
                    var initialChildren = GetProcessDescendants(parentPid, parentStartTime);
                    childCount = initialChildren.Count;

                    if (childCount > 0)
                    {
                        var formattedChildren = initialChildren.Select(child =>
                        {
                            var formatted = $"  - {child.Format()}";
                            child.Dispose(); // Dispose immediately after formatting to avoid handle leaks
                            return formatted;
                        });

                        var childrenList = string.Join(Environment.NewLine, formattedChildren);
                        _logger?.Info($"Pre-stop scan found {childCount} active descendants for PID {parentPid}:{Environment.NewLine}{childrenList}");
                    }
                    else
                    {
                        _logger?.Info($"Pre-stop scan found no active descendants for PID {parentPid}.");
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"Could not complete pre-stop scan: {ex.Message}");
                }
                // ---------------------

                // Total timeout = time for main process to stop + time for descendants to stop + safety buffer
                var totalTimeoutMs = 2L * timeoutMs + childCount * ((long)timeoutMs + AppConfig.DefaultPostKillWaitMs) + AppConfig.SafeKillProcessSafetyBufferMs;

                Task<bool?> stopTask = Task.Run(() =>
                {
                    // Send Ctrl+C to the root wrapper first.
                    // This natively broadcasts the signal to all console-sharing children (like Python).
                    _logger?.Info("Signaling main wrapper process (broadcasts to console group)...");
                    bool? mainExitedGracefully;
                    if (process.HasExited)
                    {
                        mainExitedGracefully = null; // pre-exited
                    }
                    else
                    {
                        mainExitedGracefully = process.Stop(timeoutMs);
                    }

                    // Clean up descendants afterward.
                    // Thanks to native P/Invoke, we can still trace children even if the parent exited instantly.
                    _logger?.Info($"Initiating descendant cleanup for PID {parentPid}...");
                    process.StopDescendants(parentPid, parentStartTime, timeoutMs);

                    return mainExitedGracefully;
                });

                // 2. Wait for the task to complete in SafeKillProcessPulseIntervalMs pulses
                // This prevents ContextSwitchDeadlock and keeps the SCM happy.

                var maxWaitTime = TimeSpan.FromMilliseconds(totalTimeoutMs);
                var sw = Stopwatch.StartNew();

                bool waitCompleted;
                try
                {
                    while (true)
                    {
                        try { waitCompleted = stopTask.Wait(AppConfig.SafeKillProcessPulseIntervalMs); }
                        catch (AggregateException) { break; } // task finished with fault/cancel
                        if (waitCompleted) break;
                        if (sw.Elapsed > maxWaitTime)
                        {
                            _logger?.Error("Stop operation exceeded safety limit. The process tree may be hung at the kernel level.");
                            break; // Exit the loop and let the service finish/crash
                        }

                        // Pulse the SCM wait-hint (_scmAdditionalTimeMs) once per SafeKillProcessPulseIntervalMs tick.
                        _serviceHelper.RequestAdditionalTime(this, _scmAdditionalTimeMs, null);
                    }
                }
                finally { sw.Stop(); }

                // 3. SAFE RESULT RETRIEVAL
                // We only access .Result if the task truly succeeded.
                bool outcomeHandled = false;
                bool? res = null;

                if (stopTask.Status == TaskStatus.RanToCompletion)
                {
                    res = stopTask.Result;
                }
                else if (stopTask.IsFaulted)
                {
                    // Flatten the AggregateException and get the root cause
                    // (e.g., the actual Win32Exception or InvalidOperationException)
                    var innerEx = stopTask.Exception?.Flatten().InnerException;
                    _logger?.Error($"SafeKillProcess background task failed: {innerEx?.Message}", innerEx);
                    outcomeHandled = true;
                }
                else if (stopTask.IsCanceled)
                {
                    _logger?.Warn("SafeKillProcess was canceled before the stop sequence could finish.");
                    outcomeHandled = true;
                }
                else
                {
                    // Timeout: task is still running.
                    _logger?.Warn($"Child process '{process.Format()}' stop sequence did not complete within the safety budget; the kill task is still running and will be abandoned.");

                    // Observe the orphan, and record why the abandoned kill actually ended.
                    _ = stopTask.ContinueWith(
                        t => _logger?.Warn($"Abandoned stop task for '{process.Format()}' later faulted: {t.Exception?.Flatten().InnerException?.Message}"),
                        TaskContinuationOptions.OnlyOnFaulted);

                    outcomeHandled = true;
                }

                // 4. Handle Logging (only if we have a valid result)
                if (!outcomeHandled)
                {
                    HandleStopResult(process, res);
                }
            }
            catch (Exception ex)
            {
                _logger?.Warn("SafeKillProcess error: " + ex.Message);
            }
        }

        /// <summary>
        /// Logs the outcome of a stop operation for the specified child process.
        /// </summary>
        /// <param name="process">The process wrapper representing the child process whose stop result is being handled. Cannot be null.</param>
        /// <param name="result">The result of the stop operation:
        /// <see langword="true"/> if the process stopped gracefully;
        /// <see langword="false"/> if the process was forcefully terminated;
        /// <see langword="null"/> if the process had already exited before the stop sequence ran.</param>
        private void HandleStopResult(IProcessWrapper process, bool? result)
        {
            var message = string.Empty;

            if (result == true)
                message = $"Child process '{process.Format()}' stopped gracefully with exit code {process.ExitCode}.";
            else if (result == false)
                message = $"Child process '{process.Format()}' was forcefully terminated.";
            else // null
                message = $"Child process '{process.Format()}' had already exited before the stop sequence ran.";

            _logger?.Info(message);
        }

        /// <summary>
        /// Sends the kill request for a tracked hook's whole process tree by calling
        /// <see cref="Process.Kill(bool)"/>.
        /// </summary>
        /// <param name="process">The tracked hook's process.</param>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Propagated from <see cref="Process.Kill(bool)"/> when the process could not be terminated.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Propagated from <see cref="Process.Kill(bool)"/> when the process is a remote one.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Propagated from <see cref="Process.Kill(bool)"/> when the process has already exited or
        /// no process is associated with the object.
        /// </exception>
        /// <remarks>
        /// This is a seam over <see cref="Process.Kill(bool)"/>; the production implementation forwards
        /// to it unchanged, so the tracked-hook loop in <see cref="Cleanup"/> behaves exactly as it did
        /// when it called the method directly. It is overridable because no user-mode test can make
        /// <c>Kill</c> fail on a live process it owns, so the "Failed to send Kill signal" warning was
        /// never executed under test.
        /// </remarks>
        protected virtual void KillTrackedHook(Process process)
        {
            process.Kill(entireProcessTree: true);
        }

        /// <summary>
        /// Gets a value indicating whether a tracked hook's process has exited by reading
        /// <see cref="Process.HasExited"/>.
        /// </summary>
        /// <param name="process">The tracked hook's process.</param>
        /// <returns>
        /// <see langword="true"/> if the process has exited; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Propagated from <see cref="Process.HasExited"/> when no process is associated with the object.
        /// </exception>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Propagated from <see cref="Process.HasExited"/> when the exit code could not be read.
        /// </exception>
        /// <remarks>
        /// This is a seam over <see cref="Process.HasExited"/>; the production implementation forwards
        /// to it unchanged. It is overridable so a test can model a hook that survives the kill for the
        /// whole <see cref="AppConfig.HookCleanupTimeoutMs"/> budget, which no ordinary user-mode
        /// process does.
        /// </remarks>
        protected virtual bool HasTrackedHookExited(Process process)
        {
            return process.HasExited;
        }

        /// <summary>
        /// Gets the total time, in milliseconds, that <see cref="Cleanup"/> spends waiting for a
        /// tracked hook's process to exit, by reading <see cref="AppConfig.HookCleanupTimeoutMs"/>.
        /// </summary>
        /// <returns>The hook cleanup budget, in milliseconds.</returns>
        /// <remarks>
        /// This is a seam over <see cref="AppConfig.HookCleanupTimeoutMs"/>; the production
        /// implementation forwards to it unchanged, so the bounded wait in <see cref="Cleanup"/>
        /// behaves exactly as it did when it read the constant directly. It is overridable because the
        /// shipped budget equals <see cref="AppConfig.SafeKillProcessPulseIntervalMs"/>, which leaves
        /// the loop a single wait and makes its pulse chunking unobservable; a test needs a budget
        /// that is not a multiple of the pulse interval.
        /// </remarks>
        protected virtual int GetHookCleanupTimeoutMs()
        {
            return AppConfig.HookCleanupTimeoutMs;
        }

        /// <summary>
        /// Gets the UTC time at which the current OS session started.
        /// </summary>
        /// <returns>The current UTC time minus the system uptime.</returns>
        /// <remarks>
        /// This is a seam over <see cref="Environment.TickCount64"/>, read by the session-persistence check in
        /// <see cref="ConditionalResetRestartAttemptsAsync"/>. It is overridable because a test that needs a
        /// restart counter older than the reset cap cannot have one on a machine that booted more recently
        /// than that: the counter would be treated as written before boot and the threshold would never be
        /// evaluated.
        /// </remarks>
        protected virtual DateTime GetSystemBootTimeUtc()
        {
            return DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        }

        /// <summary>
        /// Waits up to <paramref name="timeoutMs"/> milliseconds for a tracked hook's process to exit
        /// by calling <see cref="Process.WaitForExit(int)"/>.
        /// </summary>
        /// <param name="process">The tracked hook's process.</param>
        /// <param name="timeoutMs">The maximum time to wait, in milliseconds.</param>
        /// <returns>
        /// <see langword="true"/> if the process exited within the wait; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Propagated from <see cref="Process.WaitForExit(int)"/> when no process is associated with
        /// the object.
        /// </exception>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Propagated from <see cref="Process.WaitForExit(int)"/> when the wait handle could not be
        /// opened.
        /// </exception>
        /// <remarks>
        /// This is a seam over <see cref="Process.WaitForExit(int)"/>; the production implementation
        /// forwards to it unchanged. It is overridable so the bounded wait's pulse and budget
        /// arithmetic can be observed without a test really waiting.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        protected virtual bool WaitForTrackedHookExit(Process process, int timeoutMs)
        {
            return process.WaitForExit(timeoutMs);
        }

        /// <summary>
        /// Enumerates the entire descendant tree of a process by calling
        /// <see cref="ProcessExtensions.GetAllDescendants(int, DateTime)"/>.
        /// </summary>
        /// <param name="parentPid">The process ID of the parent whose descendants are enumerated.</param>
        /// <param name="parentStartTime">
        /// The start time of the parent process, used by the enumeration to reject a recycled PID.
        /// </param>
        /// <returns>
        /// A flattened list of the parent's descendants. The caller owns every returned
        /// <see cref="Process"/> and must dispose it to avoid leaking native handles.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Propagated from <see cref="ProcessExtensions.GetAllDescendants(int, DateTime)"/> when
        /// <paramref name="parentPid"/> is not positive.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Propagated from <see cref="ProcessExtensions.GetAllDescendants(int, DateTime)"/> when
        /// <paramref name="parentStartTime"/> is <see cref="DateTime.MinValue"/>.
        /// </exception>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Propagated from <see cref="ProcessExtensions.GetAllDescendants(int, DateTime)"/> when the
        /// Toolhelp32 snapshot cannot be created.
        /// </exception>
        /// <remarks>
        /// This is a seam over <see cref="ProcessExtensions.GetAllDescendants(int, DateTime)"/>; the
        /// production implementation forwards to it unchanged, so the pre-stop scan in
        /// <see cref="SafeKillProcess(IProcessWrapper, int)"/> behaves exactly as it did when it called
        /// the static method directly. It is overridable because that scan walks the real process table:
        /// with the mocked process wrappers the tests use, the lineage matches nothing live, so the scan
        /// always ended in its own catch and neither the found arm, the empty arm nor the per-child
        /// disposal was ever executed under test. The count the scan returns also feeds the stop safety
        /// budget, so it is behaviour and not only logging.
        /// </remarks>
        protected virtual List<Process> GetProcessDescendants(int parentPid, DateTime parentStartTime)
        {
            return ProcessExtensions.GetAllDescendants(parentPid, parentStartTime);
        }

        /// <summary>
        /// Terminates the wrapper process (Servy.Service.exe) with the supplied exit code by calling <see cref="Environment.Exit(int)"/>.
        /// </summary>
        /// <param name="exitCode">The exit code to report to the operating system.</param>
        /// <remarks>
        /// This is a seam over <see cref="Environment.Exit(int)"/>; the production implementation forwards
        /// to it unchanged, so every caller behaves exactly as it did when it called
        /// <see cref="Environment.Exit(int)"/> directly. It is overridable so the pre-shutdown fallback in
        /// <see cref="OnCustomCommand(int)"/>, which runs when no service handle is available, can be
        /// observed from a test without ending the test host. Like <see cref="Environment.Exit(int)"/>,
        /// the production implementation does not return.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        protected virtual void TerminateProcess(int exitCode)
        {
            Environment.Exit(exitCode);
        }

        /// <summary>
        /// Gets the native status handle the Service Control Manager assigned to this service.
        /// </summary>
        /// <returns>
        /// <see cref="System.ServiceProcess.ServiceBase.ServiceHandle"/>, which is
        /// <see cref="IntPtr.Zero"/> when the process is not running under the SCM.
        /// </returns>
        /// <remarks>
        /// <see cref="System.ServiceProcess.ServiceBase.ServiceHandle"/> is protected, so it cannot be
        /// read through an injected seam. Overridable instead, so a test can supply a handle without a
        /// real SCM registration. The production body is the property read it replaces.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        protected virtual IntPtr GetNativeServiceHandle()
        {
            return ServiceHandle;
        }

        /// <summary>
        /// Updates the service status by calling the Win32 SetServiceStatus API.
        /// This informs the SCM of the service's current state and expected wait times.
        /// </summary>
        /// <param name="state">The current state of the service (e.g., <c>SERVICE_STOP_PENDING</c> or <c>SERVICE_STOPPED</c>).</param>
        /// <param name="waitHint">The estimated time for the pending operation in milliseconds.</param>
        /// <remarks>
        /// Overridable so the pre-shutdown orchestration in <see cref="OnCustomCommand(int)"/> can be
        /// observed without a real service handle driving the SetServiceStatus P/Invoke.
        /// </remarks>
        protected virtual void UpdateServiceStatus(int state, int waitHint)
        {
            try
            {
                if (_serviceHandle == IntPtr.Zero)
                {
                    _logger?.Error("Service handle is null, cannot update status");
                    return;
                }

                int win32ExitCode = 0;
                int specificExitCode = 0;
                if (state == SERVICE_STOPPED && ExitCode != 0)
                {
                    // ERROR_SERVICE_SPECIFIC_ERROR tells SCM to read dwServiceSpecificExitCode
                    win32ExitCode = AppConfig.ServiceSpecificErrorCode; // ERROR_SERVICE_SPECIFIC_ERROR
                    specificExitCode = ExitCode;
                }

                // Construct the Win32 status structure.
                SERVICE_STATUS status = new SERVICE_STATUS
                {
                    dwServiceType = SERVICE_WIN32_OWN_PROCESS,
                    dwCurrentState = state,
                    // If stopped, we accept nothing. Otherwise, we maintain our acceptance of Stop and Preshutdown.
                    dwControlsAccepted = state == SERVICE_STOPPED
                        ? 0
                        : (SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_PRESHUTDOWN),
                    dwWin32ExitCode = win32ExitCode,
                    dwServiceSpecificExitCode = specificExitCode,
                    dwCheckPoint = (state == SERVICE_STOPPED || state == SERVICE_RUNNING) ? 0 : (int)_checkPoint,
                    dwWaitHint = waitHint
                };

                // Invoke the P/Invoke method to update the SCM
                if (!_scmNative.SetServiceStatus(_serviceHandle, ref status))
                {
                    int error = _scmNative.GetLastWin32Error();
                    _logger?.Error($"SetServiceStatus failed with Win32 error code: {error}");
                }
            }
            catch (Exception ex)
            {
                _logger?.Error($"Exception in UpdateServiceStatus: {ex.Message}");
            }
        }

        /// <summary>
        /// Safely flushes and shuts down the loggers with a strict timeout
        /// to prevent OS-level RPC hangs during system shutdown.
        /// </summary>
        private void FlushAndShutdownLogger()
        {
            // Snapshot + clear synchronously so concurrent callers can no longer reach the old logger.
            IServyLogger? toDispose = Interlocked.Exchange(ref _logger, null);

            try
            {
                var flushTask = Task.Run(() =>
                {
                    try { Logger.Shutdown(); } catch { /* fail-silent */ }
                    try { toDispose?.Dispose(); } catch { /* fail-silent */ }
                });

                if (!flushTask.Wait(AppConfig.LoggerFlushTimeoutMs))
                {
                    // Observe orphan so it can't surface an unobserved exception later.
                    _ = flushTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            catch
            {
                // Fail-silent (per existing contract)
            }
        }

        /// <summary>
        /// Safely releases a <see cref="SemaphoreSlim"/> instance, catching and ignoring any <see cref="ObjectDisposedException"/>
        /// </summary>
        /// <param name="semaphoreSlim">The <see cref="SemaphoreSlim"/> instance to release.</param>
        private static void ReleaseSafe(SemaphoreSlim semaphoreSlim)
        {
            try { semaphoreSlim.Release(); }
            catch (ObjectDisposedException) { /* teardown disposed it while we held it */ }
        }

        #endregion
    }
}
