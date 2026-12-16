using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Infrastructure.Data;
using Servy.Infrastructure.Helpers;
using Servy.UI.Localization;
using Servy.UI.Services;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Servy.UI.Bootstrapping
{
    /// <summary>
    /// Orchestrates the application lifecycle and initialization for Servy desktop applications.
    /// </summary>
    /// <remarks>
    /// This class centralizes shared logic for Rendering Tier detection, unhandled exception
    /// orchestration, configuration loading via JSON, embedded resource extraction, and target app availability monitoring.
    /// </remarks>
    [ExcludeFromCodeCoverage] // This class is inherently difficult to unit test due to its tight coupling with WPF application lifecycle and static dependencies.
    public class AppBootstrapper
    {
        #region Private Fields

        private readonly object _errorDialogLock = new object();
        private readonly BootstrapperOptions _options;
        private readonly IProcessKiller _processKiller;
        private ProtectedKeyProvider _protectedKeyProvider;

        private FileSystemWatcher _availabilityWatcher;
        private FileSystemEventHandler _availabilityChangedHandler;
        private RenamedEventHandler _availabilityRenamedHandler;
        private ErrorEventHandler _availabilityErrorHandler;
        private readonly CancellationTokenSource _appLifetimeCts = new CancellationTokenSource();
        private Task _backgroundInitTask;
        private volatile ServyServicesPause _servicesPause;

        /// <summary>
        /// Completed once the background start-up has started the Servy services paused for an update again, so that
        /// <see cref="WaitForBackgroundInitialization"/> stops waiting at that point rather than when the whole start-up
        /// task ends.
        /// </summary>
        /// <remarks>
        /// The start-up task can still be waiting for the deferred warning dialog after the resume. That dialog runs on the
        /// UI thread <see cref="OnExit"/> blocks, so waiting for the whole task would always run to the timeout when the
        /// session ends with the dialog open (#8171).
        /// </remarks>
        private readonly TaskCompletionSource<bool> _servicesResumed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTime _lastErrorDialogShown = DateTime.MinValue;
        private string _lastErrorDialogSignature = string.Empty;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the token cancelled when the application begins shutting down, so services doing I/O
        /// can unwind instead of resuming after <see cref="OnExit"/>.
        /// </summary>
        public CancellationToken AppLifetimeToken => _appLifetimeCts.Token;

        /// <summary>
        /// Gets the initialized application database context.
        /// </summary>
        private AppDbContext DbContext { get; set; }

        /// <summary>
        /// Gets the repository responsible for managing service data.
        /// </summary>
        public IServiceRepository ServiceRepository { get; private set; }

        /// <summary>
        /// Gets the provider for managing sensitive encrypted data.
        /// </summary>
        private ISecureData SecureData { get; set; }

        /// <summary>
        /// Gets the connection string used for database operations.
        /// </summary>
        private string ConnectionString { get; set; }

        /// <summary>
        /// Gets the file path where the AES encryption key is stored.
        /// </summary>
        private string AESKeyFilePath { get; set; }

        /// <summary>
        /// Gets the file path where the AES initialization vector (IV) is stored.
        /// </summary>
        private string AESIVFilePath { get; set; }

        /// <summary>
        /// Gets a value indicating whether software rendering has been forced due to environment constraints or manual override.
        /// </summary>
        public bool ForceSoftwareRendering { get; private set; }

        #endregion

        /// <summary>
        /// Initializes a new instance of the AppBootstrapper class.
        /// </summary>
        /// <param name="options">Configuration options for the bootstrap process.</param>
        /// <param name="processKiller">Service responsible for terminating child processes.</param>
        public AppBootstrapper(
            BootstrapperOptions options,
            IProcessKiller processKiller
            )
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(options.LogFileName)) throw new ArgumentException("BootstrapperOptions.LogFileName is required.", nameof(options));
            if (string.IsNullOrWhiteSpace(options.ResourcesNamespace)) throw new ArgumentException("BootstrapperOptions.ResourcesNamespace is required.", nameof(options));
            if (string.IsNullOrWhiteSpace(options.SecurityWarningTitle)) throw new ArgumentException("BootstrapperOptions.SecurityWarningTitle is required.", nameof(options));
            if (string.IsNullOrWhiteSpace(options.SecurityWarningMessage)) throw new ArgumentException("BootstrapperOptions.SecurityWarningMessage is required.", nameof(options));
            if (string.IsNullOrWhiteSpace(options.SqliteVersionWarningTitle)) throw new ArgumentException("BootstrapperOptions.SqliteVersionWarningTitle is required.", nameof(options));
            if (string.IsNullOrWhiteSpace(options.SqliteVersionWarningMessageFormat)) throw new ArgumentException("BootstrapperOptions.SqliteVersionWarningMessageFormat is required.", nameof(options));
            _processKiller = processKiller ?? throw new ArgumentNullException(nameof(processKiller));
        }

        /// <summary>
        /// Handles the synchronous portion of the application startup.
        /// Configures logging, rendering modes, and global exception handlers.
        /// </summary>
        /// <param name="app">The active WPF application instance.</param>
        /// <param name="e">Startup arguments.</param>
        /// <returns><see langword="true"/> if security and environment checks passed; otherwise <see langword="false"/>.</returns>
        public bool OnStartup(Application app, StartupEventArgs e)
        {
            // 1. Initialize Configuration and Logger settings immediately
            LoadConfiguration();

            // 2. Initialize Logger with the correct settings before any logging occurs
            Logger.Initialize(_options.LogFileName);
            ApplyLoggerSettings();

            // The language was selected before the logger existed; report what that found now
            StartupCulture.LogOutcome(StartupCulture.Last);

            // 3. Global AppDomain exceptions (Fatal)
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
            {
                Exception ex = args.ExceptionObject as Exception;
                Logger.Error("FATAL: AppDomain Unhandled Exception. Process is terminating.", ex);

                var dispatcher = app.Dispatcher;
                if (!dispatcher.HasShutdownStarted)
                {
                    try
                    {
                        dispatcher.Invoke(() => DialogOwner.ShowMessageBox(
                            Strings.Msg_FatalError_Body,
                            Strings.Msg_FatalError_Title,
                            MessageBoxButton.OK,
                            MessageBoxImage.Error));
                        return;
                    }
                    catch (Exception handlerEx) { Logger.Error("Error displaying fatal error dialog", handlerEx); }
                }
                // No safe UI surface available; the Logger.Error line above is the user's
                // only signal. Avoid MessageBox.Show on a non-UI thread.
            };

            // 4. UI Thread exceptions (Dispatcher)
            app.DispatcherUnhandledException += (sender, args) =>
            {
                Logger.Error("UI Dispatcher Exception", args.Exception);

                if (args.Exception is OutOfMemoryException)
                {
                    // ROBUSTNESS CRASH STRATEGY: Intentionally let the process fail-fast on OOM.
                    // Leaving the exception unhandled lets it bubble up naturally and trigger
                    // OS-level diagnostic handlers rather than hanging on a stalled event pump.
                    Logger.Error("Non-recoverable OutOfMemoryException detected. Terminating process pipeline.");
                    args.Handled = false;
                    return;
                }

                bool shouldShowDialog;
                lock (_errorDialogLock)
                {
                    var now = DateTime.UtcNow;

                    // Key on the fault SITE, not the fault instance message: exception messages embed PIDs,
                    // file paths, and timestamps, which causes a varying message to defeat the rate limit entirely.
                    var site = args.Exception.TargetSite is MethodBase m ? $"{m.DeclaringType?.FullName}.{m.Name}" : "?";
                    var currentExceptionSignature = args.Exception.GetType().FullName + "@" + site;

                    // Allow the dialog if it is a new exception signature, or if the debounce window has elapsed
                    shouldShowDialog = currentExceptionSignature != _lastErrorDialogSignature
                                       || (now - _lastErrorDialogShown) > TimeSpan.FromSeconds(AppConfig.UnexpectedErrorDialogDebounceSeconds);

                    if (shouldShowDialog)
                    {
                        _lastErrorDialogSignature = currentExceptionSignature;
                        _lastErrorDialogShown = now;
                    }
                }

                if (shouldShowDialog)
                {
                    // Message box is kept modal to inform the user immediately, but rate-limited via debounce
                    DialogOwner.ShowMessageBox(
                        Strings.Msg_UnexpectedError_Body,
                        Strings.Msg_UnexpectedError_Title,
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                // Suppress the exception to keep the application alive and prevent a hard crash,
                // allowing operators to save current work or diagnose other active services.
                args.Handled = true;
            };

            // 5. Security Check: Admin Rights
            if (!SecurityHelper.IsAdministrator())
            {
                DialogOwner.ShowMessageBox(_options.SecurityWarningMessage, _options.SecurityWarningTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                app.Shutdown(1);
                return false; // ABORT STARTUP
            }

            // 6. Security Check: SQLite Environment
            if (!DatabaseValidator.IsSqliteVersionSafe(out var detectedVersion))
            {
                string message = string.Format(_options.SqliteVersionWarningMessageFormat, detectedVersion, AppConfig.MinRequiredSqliteVersion);
                DialogOwner.ShowMessageBox(message, _options.SqliteVersionWarningTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                app.Shutdown(1);
                return false; // ABORT STARTUP
            }

            // 7. Rendering Detection
            var renderingTier = RenderCapability.Tier >> 16;
            var isRemote = SystemParameters.IsRemoteSession;
            ForceSoftwareRendering = e.Args.Any(arg => arg.Equals(AppConfig.ForceSoftwareRenderingArg, StringComparison.OrdinalIgnoreCase));

            Logger.Info($"Startup initialized. RenderingTier={renderingTier}, RemoteSession={isRemote}, ForceSoftwareRendering={ForceSoftwareRendering}");

            // Fallback to software rendering for stability in RDP or low-tier graphics scenarios
            if (renderingTier == 0 || isRemote || ForceSoftwareRendering)
            {
                Logger.Warn("Low rendering capabilities detected. Forcing Software Rendering Mode.");
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            return true; // PROCEED
        }

        /// <summary>
        /// Loads the application configuration from the application settings synchronously to ensure settings are available for immediate use.
        /// </summary>
        private void LoadConfiguration()
        {
            var settings = CoreSettingsLoader.Load();
            ConnectionString = settings.ConnectionString;
            AESKeyFilePath = settings.AESKeyFilePath;
            AESIVFilePath = settings.AESIVFilePath;
        }

        /// <summary>
        /// Applies the loaded logger settings to the static logger instance based on the standard configuration parameters.
        /// </summary>
        private void ApplyLoggerSettings()
        {
            var config = ConfigurationManager.AppSettings;
            LoggerConfigurator.ConfigureFromAppSettings(config);
            CoreSettingsLoader.WarnAboutIgnoredSettings(config, Path.GetFileName(AppDomain.CurrentDomain.SetupInformation.ConfigurationFile));
            _options.CustomConfigAction?.Invoke(config);
        }

        /// <summary>
        /// Asynchronously initializes the application and handles any critical faults
        /// that occur before the UI is ready.
        /// </summary>
        /// <param name="app">The active WPF application instance.</param>
        /// <param name="e">The startup event arguments.</param>
        /// <param name="caption">Error dialog caption.</param>
        /// <returns>A <see cref="Task"/> representing the execution.</returns>
        public async Task InitializeAppWithFaultHandlingAsync(Application app, StartupEventArgs e, string caption)
        {
            try
            {
                await InitializeAppAsync(app, e);
            }
            catch (OperationCanceledException)
            {
                Logger.Info("Startup cancelled; application is shutting down.");
            }
            catch (Exception ex)
            {
                Logger.Error("Critical Startup Fault in InitializeApp", ex);

                await app.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        // Consolidated Fault Handling UI layer using localized resources consistently
                        DialogOwner.ShowMessageBox(
                            string.Format(Strings.Msg_StartupError_Format, ex.Message),
                            caption,
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    }
                    finally
                    {
                        app.Shutdown(1);
                    }
                });
            }
        }

        /// <summary>
        /// Asynchronously handles heavy initialization tasks such as database migrations, configuration loading, resource extraction, and window orchestration.
        /// </summary>
        /// <param name="app">The active WPF application instance.</param>
        /// <param name="e">The startup event arguments.</param>
        /// <returns>A Task representing the asynchronous initialization process.</returns>
        public async Task InitializeAppAsync(Application app, StartupEventArgs e)
        {
            // Record the System variables as they are at start, so one changed later is picked up (#7393)
            SystemEnvironmentHelper.InitializeForApplication();

            string serviceName = null;
            var showSplash = true;
            // --lang and its value are not positional: drop them before reading the splash flag and the service name
            var positionalArgs = StartupCulture.StripLanguageArg(e.Args)
                .Where(arg => !arg.Equals(AppConfig.ForceSoftwareRenderingArg, StringComparison.OrdinalIgnoreCase)).ToList();

            if (positionalArgs.Count > 0)
            {
                // The first positional argument controls splash screen visibility ("true"/"false").
                if (bool.TryParse(positionalArgs[0], out var parsed))
                {
                    showSplash = parsed;
                    if (positionalArgs.Count > 1) serviceName = positionalArgs[1];
                }
                else
                {
                    // Positional argument is not a boolean flag, treat it directly as the target service name
                    serviceName = positionalArgs[0];
                }
            }

            Window splash = null;
            try
            {
                // 1. Show Splash Screen if required
                if (showSplash && _options.SplashWindowFactory != null)
                {
                    splash = _options.SplashWindowFactory();
                    splash?.Show();
                    await Task.Yield(); // Allow the UI thread to pump messages and render the window
                }

                // 2. Parallelized System Initialization (Off-UI Thread)
                // Note: Configuration and Logger settings are already loaded synchronously in OnStartup.
                // Kept so that OnExit can give an in-flight resume of the paused Servy services time to finish (#8166)
                _backgroundInitTask = Task.Run(async () =>
                {
                    var stopwatch = Stopwatch.StartNew();

                    // Registry-backed and unbounded; must not run on the UI thread, and must be
                    // inside the measured window so the splash floor reflects real elapsed time.
                    Helper.EnsureEventSourceExists();

                    AppFoldersHelper.EnsureFolders(ConnectionString, AESKeyFilePath, AESIVFilePath);

                    var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();

                    // The keys come first: a schema migration may have to encrypt values stored in clear text (#7579)
                    _protectedKeyProvider = new ProtectedKeyProvider(AESKeyFilePath, AESIVFilePath);
                    SecureData = new SecureData(_protectedKeyProvider);

                    DbContext = new AppDbContext(ConnectionString);
                    var secureData = SecureData;
                    DatabaseInitializer.InitializeDatabase(DbContext, connection => SQLiteDbInitializer.Initialize(connection, secureData));

                    var dapperExecutor = new DapperExecutor(DbContext);
                    var xmlSerializer = new XmlServiceSerializer();
                    var jsonSerializer = new JsonServiceSerializer();

                    ServiceRepository = new ServiceRepository(dapperExecutor, SecureData, xmlSerializer, jsonSerializer);
                    var sh = new ServiceHelper(ServiceRepository);
                    var resourceHelper = new ResourceHelper(sh, _processKiller);

                    var ct = _appLifetimeCts.Token;

                    Func<string, IServiceControllerWrapper> controllerFactory = name => new ServiceControllerWrapper(name);
                    var hostInstaller = new ServyHostInstaller(new WindowsServiceApi(), new Win32ErrorProvider(), new ServiceControllerProvider(controllerFactory));

                    // Non-critical warnings raised while the services are paused are collected and shown after the resume: a
                    // modal dialog awaited inside the try keeps every service the pause stopped down until someone clicks OK.
                    var deferredWarnings = new List<(string Message, string Title)>();

                    var pause = new ServyServicesPause(sh, hostInstaller);
                    _servicesPause = pause;
                    try
                    {
                        // Binary Resource Extraction
                        var resourceItems = new List<ResourceItem>
                        {
                            new ResourceItem{ FileNameWithoutExtension = AppConfig.ServyServiceUIFileName, Extension= "exe"},
                            // The service wrapper launches the restarter from its own folder, so it is extracted next to it
                            new ResourceItem{ FileNameWithoutExtension = AppConfig.ServyRestarterFileName, Extension= "exe"}
                        };

#if DEBUG
                        if (!await resourceHelper.CopyEmbeddedResourceAsync(asm, _options.ResourcesNamespace, AppConfig.ServyServiceUIFileName, "pdb", cancellationToken: ct))
                        {
                            string resourceName = $"{AppConfig.ServyServiceUIFileName}.pdb";
                            Logger.Warn($"Failed to extract embedded resource '{resourceName}'. " + "File-lock diagnostics will be unavailable this session.");
                            await app.Dispatcher.InvokeAsync(() => ShowStartupWarning(
                                splash ?? app.MainWindow,
                                string.Format(Resources.Strings.Msg_FailedCopyingEmbeddedResource, resourceName),
                                _options.ResourceExtractionWarningTitle));
                        }

                        if (!await resourceHelper.CopyEmbeddedResourceAsync(asm, _options.ResourcesNamespace, AppConfig.ServyRestarterFileName, "pdb", cancellationToken: ct))
                        {
                            string resourceName = $"{AppConfig.ServyRestarterFileName}.pdb";
                            Logger.Warn($"Failed to extract embedded resource '{resourceName}'.");
                            await app.Dispatcher.InvokeAsync(() => ShowStartupWarning(
                                splash ?? app.MainWindow,
                                string.Format(Resources.Strings.Msg_FailedCopyingEmbeddedResource, resourceName),
                                _options.ResourceExtractionWarningTitle));
                        }

                        if (!await resourceHelper.CopyEmbeddedResourceAsync(asm, _options.ResourcesNamespace, AppConfig.ServyHostFileName, "pdb", cancellationToken: ct))
                        {
                            await app.Dispatcher.InvokeAsync(() => ShowStartupWarning(
                                splash ?? app.MainWindow,
                                string.Format(Resources.Strings.Msg_FailedCopyingEmbeddedResource, $"{AppConfig.ServyHostFileName}.pdb"),
                                _options.ResourceExtractionWarningTitle));
                        }
#else
                        // Runtime DLL requirements
                        resourceItems.AddRange(new List<ResourceItem>
                        {
                            new ResourceItem{ FileNameWithoutExtension = "Dapper", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "e_sqlite3", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "Microsoft.Bcl.AsyncInterfaces", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "Newtonsoft.Json", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "Servy.Core", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "Servy.Infrastructure", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Buffers", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Collections.Immutable", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Data.SQLite", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Memory", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Numerics.Vectors", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Runtime.CompilerServices.Unsafe", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Security.AccessControl", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Security.Principal.Windows", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Threading.AccessControl", Extension= "dll" },
                            new ResourceItem{ FileNameWithoutExtension = "System.Threading.Tasks.Extensions", Extension= "dll" },
                        });
#endif
                        // Replacing the service wrapper, a DLL it loads or the host needs every running Servy service and the
                        // host stopped. They are stopped once for all the files and the host reinstall, and started once at
                        // the end, rather than once per file: after an upgrade on a machine with many services that would
                        // delay start-up a lot.
                        if (resourceItems.Any(item => resourceHelper.IsExtractionNeeded(asm, _options.ResourcesNamespace, item.FileNameWithoutExtension, item.Extension))
                            || resourceHelper.IsExtractionNeeded(asm, _options.ResourcesNamespace, AppConfig.ServyHostFileName, "exe"))
                        {
                            await pause.PauseAsync(ct);
                        }

                        if (!await resourceHelper.CopyResources(asm, _options.ResourcesNamespace, resourceItems, stopServices: false, cancellationToken: ct))
                        {
                            throw WithEnglishLogMessage(new InvalidOperationException(Strings.Msg_EmbeddedResourcesExtractionFailed),
                                nameof(Strings.Msg_EmbeddedResourcesExtractionFailed));
                        }

                        // The Servy host service serves every Servy service its configuration
                        if (!await resourceHelper.CopyEmbeddedResourceAsync(asm, _options.ResourcesNamespace, AppConfig.ServyHostFileName, "exe", cancellationToken: ct))
                        {
                            throw WithEnglishLogMessage(new InvalidOperationException(string.Format(Strings.Msg_EmbeddedResourceExtractionFailed, AppConfig.ServyHostExe)),
                                nameof(Strings.Msg_EmbeddedResourceExtractionFailed), AppConfig.ServyHostExe);
                        }

                        // File locks are found through the Restart Manager now: remove the Sysinternals Handle executables
                        // an earlier version extracted to the vault. A failure is logged and does not stop the start-up.
                        resourceHelper.DeleteLegacyHandleExecutables();

                        // Purge every non-administrative entry in the vault, then grant the service accounts their access
                        // again, newly extracted files included (#7526). Debug builds extract next to the executable, so the
                        // grants they add there come after the extraction as well (#8378).
                        await new ServyExePermissionsHardener().SecureVaultAsync(ServiceRepository, ct);
                        // Install the Servy host service when it is missing, keep its startup type Automatic, and start it
                        var hostExePath = Path.Combine(resourceHelper.BaseExtractionDirectory, AppConfig.ServyHostExe);
                        var hostResult = await hostInstaller.EnsureInstalledAndRunningAsync(hostExePath, sh, ct);
                        if (hostResult.IsSuccess)
                        {
                            // Services installed by an earlier version do not depend on the host yet
                            var installed = await ServiceRepository.GetAllAsync(decrypt: false, ct);
                            await hostInstaller.EnsureServicesDependOnHostAsync(installed.Select(s => s.Name), ct);
                        }
                        else
                        {
                            deferredWarnings.Add((
                                string.Format(Resources.Strings.Msg_ServyHostUnavailable, hostResult.ErrorMessage),
                                Resources.Strings.Msg_ServyHostUnavailableTitle));
                        }
                    }
                    finally
                    {
                        try
                        {
                            await pause.ResumeAsync();
                        }
                        finally
                        {
                            _servicesResumed.TrySetResult(true);
                        }
                    }

                    // The paused services are running again, so a dialog may now wait for the user: one dialog for
                    // all the warnings, rather than one per warning in a row. Not once the application is exiting:
                    // the dispatcher is shutting down, so the dialog would only hold the exit up.
                    if (deferredWarnings.Count > 0 && !ct.IsCancellationRequested)
                    {
                        var (message, title) = CombineWarnings(deferredWarnings);
                        await app.Dispatcher.InvokeAsync(() => ShowStartupWarning(splash ?? app.MainWindow, message, title));
                    }

                    stopwatch.Stop();

                    // Prevent "splash screen flicker" by ensuring it stays visible for a minimum duration
                    if (splash != null)
                    {
                        var remainingMs = AppConfig.SplashMinDisplayThresholdMs - (int)stopwatch.ElapsedMilliseconds;
                        if (remainingMs > 0)
                        {
                            await Task.Delay(remainingMs);
                        }
                    }
                });
                await _backgroundInitTask;

                // 3. Instantiate and show the primary MainWindow
                if (_options.MainWindowFactoryAsync != null)
                {
                    var mainWindow = await _options.MainWindowFactoryAsync(serviceName);
                    if (app.MainWindow != mainWindow && mainWindow != null)
                    {
                        app.MainWindow = mainWindow;
                    }
                }
            }
            catch (Exception ex)
            {
                // Rethrow the exception after tracking it to let the upper-level fault handling wrapper catch it deterministically.
                Logger.Error("Startup initialization failed", ex);
                throw;
            }
            finally
            {
                // Ensure splash is cleaned up even if startup fails
                if (splash?.IsVisible == true)
                {
                    splash.Close();
                }
            }
        }

        /// <summary>
        /// Starts a real-time, resilient background monitor to track the availability of the target application.
        /// </summary>
        /// <param name="targetAppPublishPath">The path to the target application executable.</param>
        /// <param name="updateAvailabilityCallback">The callback to invoke when the target application's availability state changes.</param>
        /// <param name="app">The active WPF application instance.</param>
        public async Task StartAvailabilityMonitorAsync(string targetAppPublishPath, Action<bool> updateAvailabilityCallback, Application app)
        {
            if (string.IsNullOrEmpty(targetAppPublishPath)) return;

            string directory = Path.GetDirectoryName(targetAppPublishPath);
            string fileName = Path.GetFileName(targetAppPublishPath);

            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrEmpty(fileName)) return;

            // Outer loop keeps the monitor alive for the lifetime of the application
            while (!_appLifetimeCts.Token.IsCancellationRequested)
            {
                try
                {
                    // PHASE 1: Waiting for Installation
                    // Deferred Attachment: Wait for the directory to exist naturally on disk.
                    while (!Directory.Exists(directory))
                    {
                        await Task.Delay(AppConfig.AppAvailabilityPollIntervalMs, _appLifetimeCts.Token);
                    }

                    // PHASE 2: Attachment
                    // Initialize the watcher now that the path is valid.
                    _availabilityWatcher = new FileSystemWatcher(directory, fileName)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
                    };

                    _availabilityChangedHandler = (s, e) => UpdateAvailabilityState(targetAppPublishPath, updateAvailabilityCallback, app);
                    _availabilityRenamedHandler = (s, e) => UpdateAvailabilityState(targetAppPublishPath, updateAvailabilityCallback, app);
                    _availabilityErrorHandler = (s, e) =>
                    {
                        var ex = e.GetException();
                        Logger.Warn($"FileSystemWatcher for {fileName} entered an error state: {ex?.GetType().Name} - {ex?.Message}", ex);
                        // Re-sync UI with the actual on-disk state
                        UpdateAvailabilityState(targetAppPublishPath, updateAvailabilityCallback, app);
                    };

                    _availabilityWatcher.Created += _availabilityChangedHandler;
                    _availabilityWatcher.Deleted += _availabilityChangedHandler;
                    _availabilityWatcher.Changed += _availabilityChangedHandler;
                    _availabilityWatcher.Renamed += _availabilityRenamedHandler;

                    // Error reports buffer overflows only; a renamed or deleted root directory is
                    // detected by the Phase 3 heartbeat below.
                    _availabilityWatcher.Error += _availabilityErrorHandler;

                    _availabilityWatcher.EnableRaisingEvents = true;   // arm last

                    // Perform an initial check immediately upon attachment
                    UpdateAvailabilityState(targetAppPublishPath, updateAvailabilityCallback, app);

                    // PHASE 3: The Heartbeat
                    // FileSystemWatcher is completely blind if its own root directory is renamed or deleted.
                    // We use a low-cost heartbeat to verify the directory still exists.
                    while (Directory.Exists(directory))
                    {
                        await Task.Delay(AppConfig.AppAvailabilityPollIntervalMs, _appLifetimeCts.Token);
                    }

                    // PHASE 4: Recovery
                    // If the code reaches this point, the parent directory was renamed or deleted.
                    // We clean up the stale watcher, force a UI update to 'False', and let the
                    // outer loop drop us seamlessly back into Phase 1 to wait for it to return.
                    app.Dispatcher.Invoke(() =>
                    {
                        CleanupAvailabilityWatcher();
                        UpdateAvailabilityState(targetAppPublishPath, updateAvailabilityCallback, app);
                    });
                }
                catch (TaskCanceledException)
                {
                    CleanupAvailabilityWatcher();
                    return;
                }
                catch (Exception ex)
                {
                    Logger.Error($"Availability monitor cycle failed for {fileName}; restarting after delay", ex);
                    try { CleanupAvailabilityWatcher(); } catch { /* ignore */ }
                    try { await Task.Delay(AppConfig.AppAvailabilityPollIntervalMs, _appLifetimeCts.Token); }
                    catch (TaskCanceledException) { CleanupAvailabilityWatcher(); return; }
                }
            }
        }

        /// <summary>
        /// Reports whether the target application executable exists, by queuing <paramref name="updateAvailabilityCallback"/>
        /// on the UI thread without waiting for it.
        /// </summary>
        /// <param name="targetAppPublishPath">The path to the target application executable.</param>
        /// <param name="updateAvailabilityCallback">The callback that receives <see langword="true"/> when the file exists.</param>
        /// <param name="app">The active WPF application instance, whose dispatcher runs the callback.</param>
        private void UpdateAvailabilityState(string targetAppPublishPath, Action<bool> updateAvailabilityCallback, Application app)
        {
            // Dispatch to UI thread to safely update data-bound properties from the watcher's background thread
            app.Dispatcher.InvokeAsync(() =>
            {
                updateAvailabilityCallback(File.Exists(targetAppPublishPath));
            });
        }

        /// <summary>
        /// Safely detaches event handlers and disposes of the current availability watcher to prevent
        /// memory leaks and ensure a clean state before re-attachment or shutdown.
        /// </summary>
        private void CleanupAvailabilityWatcher()
        {
            if (_availabilityWatcher != null)
            {
                // Disable event raising first to prevent race conditions during detachment
                _availabilityWatcher.EnableRaisingEvents = false;

                if (_availabilityChangedHandler != null)
                {
                    _availabilityWatcher.Created -= _availabilityChangedHandler;
                    _availabilityWatcher.Deleted -= _availabilityChangedHandler;
                    _availabilityWatcher.Changed -= _availabilityChangedHandler;
                }

                if (_availabilityRenamedHandler != null)
                {
                    _availabilityWatcher.Renamed -= _availabilityRenamedHandler;
                }

                if (_availabilityErrorHandler != null)
                {
                    _availabilityWatcher.Error -= _availabilityErrorHandler;
                }

                _availabilityWatcher.Dispose();
                _availabilityWatcher = null;
            }
        }

        /// <summary>
        /// Orchestrates the deterministic cleanup of application resources during the exit sequence.
        /// </summary>
        /// <param name="e">The <see cref="ExitEventArgs"/> containing the event data.</param>
        public void OnExit(ExitEventArgs e)
        {
            // Stop the monitor first - it re-creates and re-arms _availabilityWatcher on every
            // Phase 2 pass, so cleaning up before cancelling lets it attach a fresh watcher
            // that nothing will ever dispose.
            TryRun(() => _appLifetimeCts.Cancel(), nameof(_appLifetimeCts));
            // The background start-up runs on a thread-pool thread, which the process exit tears down: give the resume of
            // the Servy services it paused for an update time to finish, before the database it reads is disposed (#8166).
            TryRun(WaitForBackgroundInitialization, nameof(_backgroundInitTask));
            TryRun(CleanupAvailabilityWatcher, nameof(CleanupAvailabilityWatcher));
            // Do NOT dispose _appLifetimeCts here - the async Task monitor (StartAvailabilityMonitorAsync)
            // still accesses .Token. Let the GC reclaim it after the monitor unwinds.

            TryRun(() => SecureData?.Dispose(), nameof(SecureData));
            TryRun(() => _protectedKeyProvider?.Dispose(), nameof(_protectedKeyProvider));
            TryRun(() => DbContext?.Dispose(), nameof(DbContext));
        }

        /// <summary>
        /// Blocks until the background start-up task has finished or has started the Servy services paused for an update again,
        /// whichever comes first, so that the <c>finally</c> that resumes them is not torn down with the process, for at most
        /// the minimum start timeout of <see cref="ServiceHelper.CalculateStartTimeout"/> per paused service plus one for the
        /// Servy host.
        /// </summary>
        /// <remarks>
        /// Returns at once when the task has already completed. A faulted or cancelled task does not throw here: its
        /// exception was already observed and logged by the start-up itself. The wait does not cover the deferred warning
        /// dialog shown after the resume: that dialog needs the UI thread this method blocks (#8171).
        /// </remarks>
        private void WaitForBackgroundInitialization()
        {
            var task = _backgroundInitTask;
            if (task == null || task.IsCompleted)
                return;

            var pausedServices = _servicesPause?.StoppedServices.Count ?? 0;
            var timeout = TimeSpan.FromSeconds((double)ServiceHelper.CalculateStartTimeout(null) * (pausedServices + 1));

            if (Task.WaitAny(new[] { task, _servicesResumed.Task }, timeout) < 0)
            {
                Logger.Warn($"The start-up work was still running {timeout.TotalSeconds:0} s after the application began to exit; " +
                    "Servy services stopped for the update may not have been started again.");
            }
        }

        /// <summary>
        /// Attempts to execute a cleanup action within a safety block to prevent exit-time crashes.
        /// </summary>
        /// <param name="action">The cleanup action to execute.</param>
        /// <param name="name">The name of the resource being cleaned up, used for logging.</param>
        private static void TryRun(Action action, string name)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // We use Warn here because failure to dispose at exit is rarely
                // fatal but should be noted for debugging resource leaks.
                Logger.Warn($"{name} cleanup failed", ex);
            }
        }

        /// <summary>
        /// Combines the non-critical start-up warnings into the text and caption of the one dialog that shows them.
        /// </summary>
        /// <param name="warnings">The warnings collected while the Servy services were paused, in the order they occurred; at least one.</param>
        /// <returns>
        /// The single warning's own message and caption when there is one; otherwise every message, in order and separated by a
        /// blank line, under the generic <see cref="Resources.Strings.Msg_StartupWarningsTitle"/> caption.
        /// </returns>
        private static (string Message, string Title) CombineWarnings(IReadOnlyList<(string Message, string Title)> warnings)
        {
            if (warnings.Count == 1)
            {
                return warnings[0];
            }

            var message = string.Join(Environment.NewLine + Environment.NewLine, warnings.Select(w => w.Message));
            return (message, Resources.Strings.Msg_StartupWarningsTitle);
        }

        /// <summary>
        /// Shows a non-critical start-up warning, owned by <paramref name="owner"/> when there is one. Must run on the UI thread.
        /// </summary>
        /// <param name="owner">
        /// The splash screen, or else the main window; <c>null</c> when the app was started without a splash ("false") and the
        /// main window is not created yet.
        /// </param>
        /// <param name="message">The warning text.</param>
        /// <param name="title">The dialog caption.</param>
        /// <remarks>
        /// <see cref="MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage)"/> throws
        /// <see cref="ArgumentNullException"/> on a <c>null</c> owner, which would turn the warning into a fatal start-up error,
        /// so the owner-less overload is used then - nothing Topmost can cover it.
        /// </remarks>
        private static void ShowStartupWarning(Window owner, string message, string title)
        {
            if (owner != null)
            {
                MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// Stores the English text of a Servy.Core resource message under <see cref="NativeMethodsHelpers.LogMessageDataKey"/>
        /// in the exception's <see cref="Exception.Data"/>, and returns the exception so that it can be thrown.
        /// </summary>
        /// <remarks>
        /// The <see cref="Exception.Message"/> stays in the display language, because the start-up error dialog shows it.
        /// <see cref="Logger"/> reads the stored entry when it formats a logged exception, so the file log stays in English.
        /// </remarks>
        /// <param name="exception">The exception, whose message is the same resource in the display language.</param>
        /// <param name="resourceName">The name of the Servy.Core resource the message was built from.</param>
        /// <param name="args">The values formatted into the resource, if any.</param>
        /// <returns>The same <paramref name="exception"/>.</returns>
        private static InvalidOperationException WithEnglishLogMessage(InvalidOperationException exception, string resourceName, params object[] args)
        {
            var english = Strings.ResourceManager.GetString(resourceName, CultureInfo.InvariantCulture) ?? resourceName;
            exception.Data[NativeMethodsHelpers.LogMessageDataKey] = args.Length == 0 ? english : string.Format(CultureInfo.InvariantCulture, english, args);
            return exception;
        }
    }
}
