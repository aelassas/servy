using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Servy.Core.Config
{
    /// <summary>
    /// Provides application-wide configuration.
    /// </summary>
    public static class AppConfig
    {
        #region Application Info & Links

        /// <summary>
        /// Servy's current version.
        /// </summary>
        public static readonly string Version = typeof(AppConfig).Assembly.GetName().Version?.ToString(2) ?? "unknown";

        /// <summary>
        /// Gets the name of the Windows Event Log channel used for logging and querying.
        /// Default is "Application".
        /// </summary>
        public const string EventLogName = "Application";

        /// <summary>
        /// Suffix appended to an event-log message that was cut at <see cref="EventLogMessageMaxChars"/>.
        /// </summary>
        public const string EventLogTruncationSuffix = "...[truncated]";

        /// <summary>
        /// The Event Log source under which Servy writes to the <see cref="EventLogName"/> log in the
        /// Windows Event Viewer, and the <c>ServiceBase.ServiceName</c> the Servy.Service host process
        /// reports to the Service Control Manager. It is not what registers a service: the Servy host
        /// service is registered under <see cref="ServyHostServiceName"/>, and a user service under the
        /// name its own configuration carries.
        /// </summary>
        public const string EventSource = "Servy";

        /// <summary>
        /// Servy's official documentation link.
        /// </summary>
        public const string DocumentationLink = "https://github.com/aelassas/servy/wiki";

        /// <summary>
        /// Latest GitHub release link.
        /// </summary>
        public const string LatestReleaseLink = "https://github.com/aelassas/servy/releases/latest";

        /// <summary>
        /// The URL to the Servy wiki page that documents the runtime environment variables.
        /// </summary>
        public const string RuntimeVariablesUrl = "https://github.com/aelassas/servy/wiki/Environment-Variables#protected-variables";

        /// <summary>
        /// Command-line argument used to bypass hardware acceleration and force
        /// the application to use software-based rendering.
        /// </summary>
        /// <remarks>
        /// This is primarily used to resolve "blank UI" issues in remote management
        /// environments (like MeshCentral or specialized RDP configurations) where
        /// the hardware DirectX pipeline cannot be correctly captured.
        /// </remarks>
        public const string ForceSoftwareRenderingArg = "--force-sr";

        /// <summary>
        /// The minimum required SQLite version to mitigate CVE-2025-6965.
        /// Version 3.50.2 introduced critical fixes for memory corruption.
        /// </summary>
        public static readonly Version MinRequiredSqliteVersion = new Version(3, 50, 2);

        #endregion

        #region File Paths & Directories

#if DEBUG
        /// <summary>
        /// The cached full filesystem path to the root of the repository.
        /// This property is only available in <b>DEBUG</b> builds.
        /// </summary>
        /// <remarks>
        /// This path is resolved at runtime by traversing upward from the current
        /// application base directory until the solution-level anchor is found.
        /// It serves as the primary reference point for locating development-time assets
        /// and solution-relative configurations.
        /// </remarks>
        private static readonly string RepoRoot = FindRepoRoot(AppDomain.CurrentDomain.BaseDirectory);

        /// <summary>
        /// Retrieves the Target Framework Moniker (TFM) used during the build process.
        /// This value is injected via assembly metadata and is critical for locating
        /// binaries in DEBUG environments.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown if the 'BuiltWithFramework' metadata is missing, preventing reliable path resolution.
        /// </exception>
        private static readonly string TargetFramework =
            typeof(AppConfig).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BuiltWithFramework")?.Value
            ?? throw new InvalidOperationException(
                "Assembly metadata 'BuiltWithFramework' is missing. " +
                "This attribute is required to resolve application binary paths. " +
                "Ensure the project file includes: <AssemblyMetadata Include=\"BuiltWithFramework\" Value=\"$(TargetFramework)\" />.");
#endif

        /// <summary>
        /// The file names of the Sysinternals Handle executables (<c>handle64.exe</c> on x64, <c>handle64a.exe</c> on
        /// ARM64) that earlier versions extracted to <see cref="ProgramDataPath"/> to find the processes locking a file.
        /// </summary>
        /// <remarks>
        /// Servy no longer ships or runs them: the lock holders are found through the Windows Restart Manager
        /// (<see cref="Helpers.HandleHelper"/>). The Desktop app, the Manager and the CLI delete any copy an earlier
        /// version left in the vault when they extract their binaries.
        /// </remarks>
        public static readonly IReadOnlyList<string> LegacyHandleExeFileNames = new[] { "handle64.exe", "handle64a.exe" };

        /// <summary>
        /// The base file name (without extension) of the Servy Service UI executable.
        /// </summary>
        public const string ServyServiceUIFileName = "Servy.Service";

        /// <summary>
        /// The full file name (with extension) of the Servy Service UI executable.
        /// </summary>
        public static readonly string ServyServiceUIExe = $"{ServyServiceUIFileName}.exe";

#if DEBUG
        /// <summary>
        /// Servy Desktop App Release Folder.
        /// </summary>
        public static readonly string ServyDesktopAppReleaseFolder = Path.Combine(RepoRoot, "src", "Servy", "bin", "Release", TargetFramework, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64");

        /// <summary>
        /// Servy Service Debug Folder (Manager).
        /// </summary>
        public static readonly string ServyServiceManagerDebugFolder = Path.Combine(RepoRoot, "src", "Servy.Manager", "bin", "Debug", TargetFramework);

        /// <summary>
        /// Servy Desktop App Publish Path.
        /// </summary>
        public static readonly string DesktopAppPublishReleasePath = Path.Combine(ServyDesktopAppReleaseFolder, "publish", "Servy.exe");

        /// <summary>
        /// Servy Manager Release Folder.
        /// </summary>
        public static readonly string ServyManagerReleaseFolder = Path.Combine(RepoRoot, "src", "Servy.Manager", "bin", "Release", TargetFramework, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64");

        /// <summary>
        /// Servy Manager App Publish Path.
        /// </summary>
        public static readonly string ManagerAppPublishReleasePath = Path.Combine(ServyManagerReleaseFolder, "publish", "Servy.Manager.exe");
#endif

        /// <summary>
        /// Default Servy Desktop App Publish Path (Release).
        /// </summary>
        public static readonly string DefaultDesktopAppPublishPath = Path.Combine(AppFoldersHelper.GetAppDirectory(), "Servy.exe");

        /// <summary>
        /// Default Servy Manager App Publish Path (Release).
        /// </summary>
        public static readonly string DefaultManagerAppPublishPath = Path.Combine(AppFoldersHelper.GetAppDirectory(), "Servy.Manager.exe");

        /// <summary>
        /// The base file name (without extension) of the Servy Service CLI executable.
        /// </summary>
        public const string ServyServiceCLIFileName = "Servy.Service.CLI";

        /// <summary>
        /// The full file name (with extension) of the Servy Service CLI executable.
        /// </summary>
        public static readonly string ServyServiceCLIExe = $"{ServyServiceCLIFileName}.exe";

        /// <summary>
        /// The base file name (without extension) of the Servy Restarter executable.
        /// </summary>
        public const string ServyRestarterFileName = "Servy.Restarter";

        /// <summary>
        /// The full file name (with extension) of the Servy Restarter executable.
        /// </summary>
        public static readonly string ServyRestarterExe = $"{ServyRestarterFileName}.exe";

        /// <summary>
        /// The root folder name under ProgramData.
        /// </summary>
        public const string AppFolderName = "Servy";

        /// <summary>
        /// The full root path under ProgramData where Servy stores its data.
        /// </summary>
        public static readonly string ProgramDataPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName);

        /// <summary>
        /// The name of the database folder under <see cref="ProgramDataPath"/>.
        /// </summary>
        public const string DbFolderName = "db";

        /// <summary>
        /// The file name of the SQLite configuration database in <see cref="DbFolderPath"/>.
        /// </summary>
        public const string DatabaseFileName = "Servy.db";

        /// <summary>
        /// The name of the security folder under <see cref="ProgramDataPath"/>.
        /// </summary>
        public const string SecurityFolderName = "security";

        /// <summary>
        /// The file name of the AES encryption key in <see cref="SecurityFolderPath"/>.
        /// </summary>
        public const string AESKeyFileName = "aes_key.dat";

        /// <summary>
        /// The file name of the legacy AES initialization vector in <see cref="SecurityFolderPath"/>.
        /// </summary>
        public const string AESIVFileName = "aes_iv.dat";

        /// <summary>
        /// Path to the database folder.
        /// </summary>
        public static readonly string DbFolderPath = Path.Combine(ProgramDataPath, DbFolderName);

        /// <summary>
        /// Path to the security folder containing AES key/IV files.
        /// </summary>
        public static readonly string SecurityFolderPath = Path.Combine(ProgramDataPath, SecurityFolderName);

        /// <summary>
        /// The name of the legacy folder in which earlier versions of the wrapper kept one restart-attempts counter file
        /// per service.
        /// </summary>
        /// <remarks>
        /// The counters now live in <c>Servy.db</c> and are read and written by the Servy host service on the wrapper's
        /// behalf. The folder is only read once, by the database migration that imports its counters, and is deleted once
        /// that migration has succeeded.
        /// </remarks>
        public const string RecoveryFolderName = "recovery";

        /// <summary>
        /// The folder name for storing log files.
        /// </summary>
        public const string LogsFolderName = "logs";

        /// <summary>
        /// Path to the legacy recovery folder; see <see cref="RecoveryFolderName"/>.
        /// </summary>
        public static readonly string RecoveryFolderPath = Path.Combine(ProgramDataPath, RecoveryFolderName);

        /// <summary>
        /// Path to the logs folder containing log files.
        /// </summary>
        /// <remarks>
        /// Only administrators and Local System can read or write this folder. The logs the wrappers write under their
        /// service accounts live in the folder of each service under <see cref="ServiceLogsFolderPath"/>.
        /// </remarks>
        public static readonly string LogsFolderPath = Path.Combine(ProgramDataPath, LogsFolderName);

        /// <summary>
        /// The name of the folder, under <see cref="LogsFolderPath"/>, that holds one folder per service,
        /// <c>&lt;ServiceName&gt;\</c> (<see cref="Logging.ServiceLogPaths"/>), in which that service's wrapper and restarter
        /// write their logs under its service account. A service account can write in the folders of its own services
        /// only, and not in this folder itself.
        /// </summary>
        public const string ServiceLogsFolderName = "services";

        /// <summary>
        /// The path of the folder that holds the per-service log folders; see <see cref="ServiceLogsFolderName"/>.
        /// </summary>
        public static readonly string ServiceLogsFolderPath = Path.Combine(LogsFolderPath, ServiceLogsFolderName);

        /// <summary>
        /// The file name of the log a service wrapper writes in its service's log folder under <see cref="ServiceLogsFolderPath"/>.
        /// </summary>
        public const string ServyServiceLogFileName = "Servy.Service.log";

        /// <summary>
        /// The file name of the log the restarter writes in its service's log folder under <see cref="ServiceLogsFolderPath"/>.
        /// </summary>
        public const string ServyRestarterLogFileName = "Servy.Restarter.log";

        /// <summary>
        /// The file name of the log the Servy host service writes in <see cref="LogsFolderPath"/>.
        /// </summary>
        public const string ServyHostLogFileName = "Servy.Host.log";

        /// <summary>
        /// The default SQLite connection string for the Servy application.
        /// </summary>
        /// <remarks>
        /// This string configures the connection to <c>Servy.db</c> within the <see cref="DbFolderPath"/>.
        /// It includes performance and resilience settings such as <c>Journal Mode=WAL</c> and a 5000ms busy timeout.
        /// It is not configurable: <see cref="CoreSettingsLoader.Load"/> always returns it and ignores a <c>ConnectionStrings:DefaultConnection</c> key in the application settings.
        /// </remarks>
        public static readonly string DefaultConnectionString = $"Data Source={Path.Combine(DbFolderPath, DatabaseFileName)};BusyTimeout=5000;Journal Mode=WAL;Pooling=True;";

        /// <summary>
        /// The default file path for the AES encryption key.
        /// </summary>
        /// <remarks>
        /// Points to <c>aes_key.dat</c> within the <see cref="SecurityFolderPath"/>.
        /// This path is used by every Servy component that decrypts (the UI apps, the CLI and the Servy host service) to locate the master encryption key.
        /// It is not configurable: <see cref="CoreSettingsLoader.Load"/> always returns it and ignores a <c>Security:AESKeyFilePath</c> key in the application settings.
        /// </remarks>
        public static readonly string DefaultAESKeyPath = Path.Combine(SecurityFolderPath, AESKeyFileName);

        /// <summary>
        /// The default file path for the AES initialization vector (IV).
        /// </summary>
        /// <remarks>
        /// Points to <c>aes_iv.dat</c> within the <see cref="SecurityFolderPath"/>.
        /// Maintaining a single source of truth for this path prevents "split-brain" encryption issues between the configuration UI and the Windows Service.
        /// It is not configurable: <see cref="CoreSettingsLoader.Load"/> always returns it and ignores a <c>Security:AESIVFilePath</c> key in the application settings.
        /// </remarks>
        public static readonly string DefaultAESIVPath = Path.Combine(SecurityFolderPath, AESIVFileName);

        #endregion

        #region Default Options & UI Tunables

        /// <summary>
        /// Default services refresh interval when not set in appsettings. Default is 4 seconds.
        /// </summary>
        public const int DefaultRefreshIntervalInSeconds = 4;

        /// <summary>
        /// Default monitoring refresh interval when not set in appsettings. Default is 800 ms.
        /// </summary>
        public const int DefaultMonitoringRefreshIntervalMs = 800;

        /// <summary>
        /// The default maximum number of log lines to retain in the console tab.
        /// </summary>
        /// <remarks>
        /// This value balances visibility of historical logs with application performance.
        /// Increasing this beyond the default may lead to increased memory usage and UI virtualization lag
        /// in the <c>Servy.Manager</c> views.
        /// </remarks>
        public const int DefaultConsoleMaxLines = 20_000;

        /// <summary>
        /// The absolute hard limit for the console tab.
        /// </summary>
        /// <remarks>
        /// Set to twice the <see cref="DefaultConsoleMaxLines"/>, this constant prevents
        /// exceptionally large log retention from causing OutOfMemory exceptions or
        /// unresponsiveness in the WPF rendering thread.
        /// </remarks>
        public const int MaxConsoleMaxLines = 2 * DefaultConsoleMaxLines;

        /// <summary>
        /// The default maximum number of services whose paused console state is kept in memory, besides the one on screen.
        /// </summary>
        /// <remarks>
        /// Each paused state holds up to the configured maximum number of console lines (see <see cref="DefaultConsoleMaxLines"/>).
        /// </remarks>
        public const int DefaultConsoleMaxPausedServices = 10;

        /// <summary>
        /// The default maximum number of services whose performance graph history is kept in memory, besides the one on screen.
        /// </summary>
        public const int DefaultPerformanceMaxCachedServices = 10;

        /// <summary>
        /// The default maximum number of services whose dependency tree expansion state is kept in memory, besides the one on screen.
        /// </summary>
        public const int DefaultDependenciesMaxCachedServices = 100;

        /// <summary>
        /// Default Wait chunk in milliseconds. Used in pre-launch and pre-stop hooks.
        /// </summary>
        public const int DefaultWaitChunkMs = 5_000;

        /// <summary>
        /// Specifies the default additional time, in milliseconds, used for Service Control Manager (SCM) operations.
        /// </summary>
        /// <remarks>This constant can be used to extend timeouts or delays when interacting with the
        /// Windows Service Control Manager to account for potential processing overhead.</remarks>
        public const int DefaultScmAdditionalTimeMs = 15_000;

        /// <summary>
        /// Extra buffer to ensure SCM doesn't kill the service before cleanup finishes.
        /// </summary>
        public const int ScmTimeoutBufferSeconds = 15;

        /// <summary>
        /// The default maximum time (in seconds) to wait for a service to reach the 'Running' state.
        /// </summary>
        public const int DefaultServiceStartTimeoutSeconds = 30;

        /// <summary>
        /// The interval (in milliseconds) at which the Service Manager polls the SCM for status updates.
        /// </summary>
        public const int ScmPollIntervalMs = 500;

        /// <summary>
        /// The maximum number of concurrent threads used when querying the SCM for bulk service details.
        /// </summary>
        public const int MaxParallelScmQueries = 8;

        /// <summary>
        /// The wall-clock minimum (floor), in seconds, applied by ServiceManager when a
        /// configured per-service stop timeout would otherwise be unreasonably short. Default is 60 seconds.
        /// </summary>
        public const int ScmStopTimeoutFloorSeconds = 60;

        /// <summary>
        /// Populate native service details timeout in milliseconds. This is the maximum time allowed for retrieving native service details.
        /// </summary>
        public const int PopulateNativeDetailsTimeoutMs = 5_000;

        /// <summary>
        /// The default startup type for a new service.
        /// Default is <see cref="ServiceStartType.Automatic"/>.
        /// </summary>
        public const ServiceStartType DefaultStartupType = ServiceStartType.Automatic;

        /// <summary>
        /// The default CPU priority class for the managed process.
        /// Default is <see cref="ProcessPriority.Normal"/>.
        /// </summary>
        public const ProcessPriority DefaultProcessPriority = ProcessPriority.Normal;

        /// <summary>
        /// The default value for <c>EnableConsoleUI</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableConsoleUI = false;

        /// <summary>
        /// The default value for <c>RunAsLocalSystem</c>. Default is <c>true</c>.
        /// </summary>
        public const bool DefaultRunAsLocalSystem = true;

        /// <summary>
        /// The default value for <c>EnableDebugLogs</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableDebugLogs = false;

        /// <summary>The default rolling interval for Servy's own internal log when not set in appsettings. Default is None (no date-based rotation).</summary>
        public const DateRotationType DefaultLogRollingInterval = DateRotationType.None;

        /// <summary>
        /// The default value for <c>EnableHealthMonitoring</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableHealthMonitoring = false;

        /// <summary>
        /// Default heartbeat interval in seconds. Default is 30 seconds.
        /// </summary>
        public const int DefaultHeartbeatInterval = 30;

        /// <summary>
        /// Default maximum number of failed health checks before triggering an action. Default is 3 attempts.
        /// </summary>
        public const int DefaultMaxFailedChecks = 3;

        /// <summary>
        /// Default maximum number of restart attempts after a service failure. Default is 3 attempts.
        /// </summary>
        public const int DefaultMaxRestartAttempts = 3;

        /// <summary>
        /// Default timeout applied to external heartbeat URL ping requests if no explicit timeout is configured.
        /// </summary>
        public const int DefaultHeartbeatUrlTimeoutSeconds = 10;

        /// <summary>
        /// Default flag for enabling heartbeat URL flags. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableHeartbeatUrlFlags = false;

        /// <summary>
        /// Default recovery action.
        /// </summary>
        public const RecoveryAction DefaultRecoveryAction = RecoveryAction.RestartService;

        /// <summary>
        /// Default flag for running recovery action even if the process exits successfully.
        /// </summary>
        public const bool DefaultRecoveryOnCleanExit = false;

        /// <summary>
        /// Default start timeout in seconds to wait for the process to start successfully before considering the startup as failed. Default is 10 seconds.
        /// </summary>
        public const int DefaultStartTimeout = 10;

        /// <summary>
        /// Default stop timeout in seconds to wait for the process to exit. Default is 5 seconds.
        /// </summary>
        /// <remarks>
        /// <see cref="ScmStopTimeoutFloorSeconds"/> is a separate
        /// constant used by ServiceManager as a wall-clock floor when the
        /// configured per-service value would be unreasonably short.
        /// </remarks>
        public const int DefaultStopTimeout = 5;

        /// <summary>
        /// Default flag for allowing overridden runtime environment variables. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultAllowOverriddenRuntimeVars = false;

        /// <summary>
        /// Default flag for keeping a service's Windows Startup Type in step with its explicit Start, Restart and Stop
        /// actions through Servy, so it comes back after a reboot in the state it was last left in (#8384).
        /// Default is <c>false</c>: the Startup Type is left exactly as configured.
        /// </summary>
        public const bool DefaultPreserveServiceState = false;

        /// <summary>
        /// Default automatic startup type a Start or Restart through Servy applies to a service that preserves its
        /// state across reboots (#8384). Default is <see cref="ServiceStartType.Automatic"/>; the only other accepted
        /// value is <see cref="ServiceStartType.AutomaticDelayedStart"/>.
        /// </summary>
        public const ServiceStartType DefaultPreservedStartupType = ServiceStartType.Automatic;

        /// <summary>
        /// The maximum time, in milliseconds, that the service wrapper (<c>Servy.Service.exe</c>) will wait for a launched
        /// Servy.Restarter.exe process to exit before force-terminating it.
        /// </summary>
        /// <remarks>
        /// Defaults to 240,000ms (4 minutes). This is a hard deadline imposed on the restarter
        /// from outside: a <c>RestartTimeoutSeconds</c> larger than this (see
        /// <see cref="MaxRestarterTimeoutSeconds"/>) cannot be spent when the restart is driven
        /// by the service's own recovery path.
        /// </remarks>
        public const int RestarterExeMaxWaitMs = 240_000;

        /// <summary>
        /// Minimum StartTimeout (in seconds) before requesting additional SCM time.
        /// Below this threshold the default SCM timeout is sufficient.
        /// </summary>
        public const int ScmStartupRequestThresholdSeconds = 20;

        /// <summary>
        /// Defines the safety buffer, in seconds, added to the configured service start
        /// timeout when requesting additional time from the Service Control Manager (SCM).
        /// This ensures the service has sufficient overhead to initialize without
        /// being prematurely terminated by the SCM.
        /// </summary>
        public const int ScmStartupRequestBufferSeconds = 10;

        /// <summary>
        /// The wait hint in milliseconds sent to the Service Control Manager (SCM) during a Pre-Shutdown event.
        /// </summary>
        /// <remarks>
        /// This value informs Windows how long the service expects to take to finish its cleanup.
        /// Servy defaults to 30,000ms (30 seconds) to allow for graceful shutdown of child processes
        /// and flushing of pending log buffers.
        /// </remarks>
        public const int PreShutdownWaitHintMs = 30_000;

        /// <summary>Checkpoint pulse interval (ms) used while waiting for pre-shutdown teardown to complete.</summary>
        public const int PreShutdownPulseIntervalMs = 2_000;

        /// <summary>
        /// Default timeout in seconds before considering a pre-launch task as failed. Default is 30 seconds.
        /// </summary>
        public const int DefaultPreLaunchTimeoutSeconds = 30;

        /// <summary>
        /// Default number of retry attempts for pre-launch tasks. Default is 0 attempts.
        /// </summary>
        public const int DefaultPreLaunchRetryAttempts = 0;

        /// <summary>
        /// The default value for <c>PreLaunchIgnoreFailure</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultPreLaunchIgnoreFailure = false;

        /// <summary>
        /// Represents the default timeout, in seconds, to wait before stopping a process or service.
        /// </summary>
        public const int DefaultPreStopTimeoutSeconds = 5;

        /// <summary>
        /// The default value for <c>PreStopLogAsError</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultPreStopLogAsError = false;

        /// <summary>
        /// The default value for <c>EnableSizeRotation</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableSizeRotation = false;

        /// <summary>
        /// The default value for <c>EnableSizeRotation</c> for internal log files. Default is <c>true</c>.
        /// </summary>
        public const bool DefaultEnableInternalLogSizeRotation = true;

        /// <summary>
        /// The default value for <c>EnableDateRotation</c>. Default is <c>false</c>.
        /// </summary>
        public const bool DefaultEnableDateRotation = false;

        /// <summary>
        /// Default log rotation size in Megabytes (MB). Default is 10 MB.
        /// </summary>
        public const int DefaultRotationSizeMB = 10;

        /// <summary>
        /// Default maximum number of rotated log files to keep by default.
        /// A value of 0 indicates no limit (unlimited retention).
        /// </summary>
        public const int DefaultMaxRotations = 0;

        /// <summary>
        /// The default interval used when date-based log rotation is enabled.
        /// Default is <see cref="DateRotationType.Daily"/>.
        /// </summary>
        public const DateRotationType DefaultDateRotationType = DateRotationType.Daily;

        /// <summary>
        /// Multiplier applied to <see cref="EventLogMaxResults"/> when prefetching raw events,
        /// to leave headroom for post-read provider/keyword filtering.
        /// </summary>
        public const int EventLogPrefetchCushion = 5;

        /// <summary>
        /// Default Log Level.
        /// </summary>
        public const LogLevel DefaultLogLevel = LogLevel.Info;

        /// <summary>
        /// The default value for <c>EnableEventLog</c>. Default is <c>true</c>.
        /// </summary>
        public const bool DefaultEnableEventLog = true;

        /// <summary>
        /// The default value for <c>UseLocalTimeForRotation</c>.
        /// </summary>
        /// <remarks>
        /// <para>Default is <c>false</c> (UTC).</para>
        /// <para>When set to <c>false</c>, log rotation intervals are calculated using Coordinated Universal Time (UTC).
        /// This ensures a consistent, monotonic rotation schedule that is unaffected by Daylight Saving Time transitions.</para>
        /// <para>
        /// <b>CRITICAL SIDE EFFECT:</b> Changing this value introduces a global side effect
        /// that extends beyond log file splitting boundaries. It directly dictates whether log entry line
        /// headers are written using the host system's localized time zone context (<see cref="DateTime.Now"/>)
        /// or Coordinated Universal Time (<see cref="DateTime.UtcNow"/>).
        /// </para>
        /// <para>
        /// Flipping this configuration will cause subsequent log lines within a single file to straddle
        /// two distinct time-base formats (e.g., transitioning from a 'Z' suffix to a '+02:00' suffix),
        /// which may complicate historical time-series aggregation, text parsing, and cross-environment
        /// log stream diffing.
        /// </para>
        /// </remarks>
        public const bool DefaultUseLocalTimeForRotation = false;

        /// <summary>
        /// The hard timeout for the HttpClient used in update checks.
        /// This acts as a global safety net for the request.
        /// </summary>
        /// <remarks>
        /// This value defines the absolute ceiling for network operations. If the server does not respond
        /// within this duration, the underlying <see cref="System.Net.Http.HttpClient"/> will forcibly
        /// terminate the connection.
        /// </remarks>
        public const int UpdateCheckHttpTimeoutSeconds = 20;

        /// <summary>
        /// The cooperative cancellation timeout for update checks.
        /// NOTE: This value must be strictly less than UpdateCheckHttpTimeoutSeconds.
        /// If this is greater than the HTTP timeout, the user will see a generic
        /// connection error instead of the friendly 'Update check timed out' message.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This value governs the application-level logic for cancelling pending tasks. By ensuring this
        /// is strictly less than <see cref="UpdateCheckHttpTimeoutSeconds"/>, we guarantee that the
        /// system provides a deterministic, high-level timeout notification before the lower-level
        /// transport layer reaches its hard limit.
        /// </para>
        /// <para>
        /// To ensure the relationship between <see cref="UpdateCheckHttpTimeoutSeconds"/>
        /// and <see cref="UpdateCheckTimeoutSeconds"/> remains valid, there is a unit test
        /// that validates the constraint.
        /// </para>
        /// </remarks>
        public const int UpdateCheckTimeoutSeconds = 10;

        /// <summary>
        /// The default log search window duration (3 days) used when no specific configuration value is found.
        /// </summary>
        public const int DefaultLogsWindowDays = 3;

        /// <summary>
        /// The interval in milliseconds used to poll for the existence of a target application's
        /// directory (e.g., when waiting for a sidecar app to be installed or become available).
        /// </summary>
        /// <remarks>
        /// A value of 3000ms (3 seconds) provides a balance between UI responsiveness and
        /// minimizing background I/O overhead.
        /// </remarks>
        public const int AppAvailabilityPollIntervalMs = 3_000;

        /// <summary>
        /// The GitHub API endpoint used to retrieve the latest release metadata.
        /// </summary>
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/aelassas/servy/releases/latest";

        /// <summary>
        /// Default delay in milliseconds to debounce search keystrokes before filtering in console tab.
        /// </summary>
        public const int DefaultSearchDebounceDelayMs = 300;

        /// <summary>
        /// The default maximum number of concurrent Service Control Manager (SCM) operations
        /// permitted during bulk lifecycle tasks (start, stop, or restart).
        /// </summary>
        /// <remarks>
        /// To prevent thread starvation and SCM contention, the actual degree of parallelism is
        /// throttled by a hardware-aware ceiling: <c>Math.Max(1, Math.Min(Environment.ProcessorCount * 2, MaxBulkOperationParallelism))</c>,
        /// where <c>MaxBulkOperationParallelism</c> is the configured value and this constant is its default.
        /// </remarks>
        public const int DefaultMaxBulkOperationParallelism = 8;

        /// <summary>
        /// The maximum number of log lines allowed to be loaded into Console tab at once during history loading.
        /// Prevents "Out of Memory" exceptions when opening consoles for services with massive log files.
        /// </summary>
        public const int LogTailerMaxSafeLines = 10_000;

        /// <summary>
        /// Number of lines to accumulate in the background tailer before flushing a batch to the UI dispatcher.
        /// Tuning this balances UI responsiveness against Garbage Collection (GC) pressure.
        /// </summary>
        public const int LogTailerBatchFlushThreshold = 500;

        /// <summary>
        /// The sleep duration in milliseconds before the tailing loop restarts after encountering
        /// an unexpected, unhandled exception.
        /// </summary>
        public const int LogTailerUnhandledErrorRecoveryDelayMs = 1_000;

        /// <summary>
        /// The allocation buffer size in bytes used by the log tailer during background backward-scan file operations.
        /// </summary>
        /// <remarks>
        /// This value directly controls the chunk size for sequential disk reads when parsing log file history
        /// up to the maximum line threshold, mitigating multiple small I/O calls on larger files.
        /// </remarks>
        public const int LogTailerHistoryScanBufferSize = 4_096;

        /// <summary>
        /// The allocation buffer size in bytes used by the log tailer when reading forward from the
        /// committed offset during live tailing.
        /// </summary>
        /// <remarks>
        /// The live pass splits raw bytes on the encoded newline sequence, so this is the chunk size of
        /// its sequential reads. A line longer than this buffer is simply completed by a later chunk.
        /// </remarks>
        public const int LogTailerTailReadBufferSize = 4_096;

        /// <summary>
        /// Defines the minimum execution duration threshold (in milliseconds) required to keep the splash screen visible.
        /// </summary>
        /// <remarks>
        /// This boundary constant prevents visual stutter or jarring UI flashes on high-performance environments.
        /// If the core application subsystem initialization sequence completes faster than this designated time window,
        /// the layout engine introduces an artificial padding delay before transitioning to the primary application workspace.
        /// </remarks>
        public const int SplashMinDisplayThresholdMs = 1_000;

        /// <summary>
        /// Defines the delay (in milliseconds) before resetting the wait cursor after launching the Servy Desktop application
        /// from the Servy Manager (either to open the general application window or to edit a specific service configuration).
        /// </summary>
        /// <remarks>
        /// Spawning the external Desktop process returns asynchronously before its WPF visual tree finishes initializing.
        /// This delay prevents the cursor from prematurely reverting to default while the Desktop window is painting.
        /// </remarks>
        public const int DesktopAppLaunchCursorDelayMs = 3_000;

        /// <summary>
        /// The positional launch argument string passed to indicate whether the splash screen should be bypassed on application startup.
        /// </summary>
        /// <remarks>
        /// Passed as the first positional argument by <c>ServiceCommands.OpenManagerAsync</c> in
        /// <c>Servy</c> and by <c>ServiceCommands.ConfigureServiceAsync</c> in <c>Servy.Manager</c>.
        /// The consumer, <c>AppBootstrapper.OnStartup</c>, parses that argument with
        /// <see cref="bool.TryParse(string, out bool)"/> and does not read
        /// this constant, so the value must remain a string <c>bool.TryParse</c> accepts as false.
        /// </remarks>
        public const string SkipSplashArgument = "false";

        /// <summary>
        /// The trailing URL suffix appended to the base heartbeat URI when signaling a service startup hook event.
        /// Compatible with standard dead man's switch infrastructure rules (e.g., healthchecks.io).
        /// </summary>
        public const string HeartbeatUrlStartFlag = "/start";

        /// <summary>
        /// The trailing URL suffix appended to the base heartbeat URI when signaling a critical process or monitoring loop failure event.
        /// Compatible with standard dead man's switch infrastructure rules (e.g., healthchecks.io).
        /// </summary>
        public const string HeartbeatUrlFailFlag = "/fail";

        /// <summary>
        /// The maximum degree of parallelism allowed for concurrent process-tree metric collection
        /// and service searching operations.
        /// </summary>
        /// <remarks>
        /// Bounds heavy OS calls and process inspection operations during service searches to prevent
        /// thread-pool starvation on systems with high core counts. Defaults to <see cref="Environment.ProcessorCount"/>.
        /// </remarks>
        public static readonly int ServiceSearchMaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount);

        #endregion

        #region Limits, Thresholds & Constraints

        /// <summary>
        /// The maximum allowed length for a Windows service name.
        /// </summary>
        /// <remarks>
        /// According to Windows API specifications, the maximum length for a service name
        /// is 256 characters. This limit applies to the service name itself, though
        /// display names may have different constraints.
        /// </remarks>
        public const int MaxServiceNameLength = 256;

        /// <summary>
        /// Gets the maximum number of event records returned by an event log query.
        /// This prevents excessive memory consumption when querying large logs.
        /// </summary>
        public const int EventLogMaxResults = 10_000;

        /// <summary>
        /// The default timeout in milliseconds for regular expression matching operations.
        /// </summary>
        /// <remarks>
        /// A 2000ms timeout is used as a security measure to prevent Regular Expression Denial of Service (ReDoS)
        /// attacks while providing enough headroom for complex service name or log filtering patterns.
        /// </remarks>
        public const int InputRegexTimeoutMs = 2_000;

        /// <summary>
        /// Gets a <see cref="TimeSpan"/> representation of the <see cref="InputRegexTimeoutMs"/>.
        /// </summary>
        /// <remarks>
        /// This static readonly field is used to provide a pre-allocated <see cref="TimeSpan"/> object
        /// for high-performance reuse in regex engine calls across the application.
        /// </remarks>
        public static readonly TimeSpan InputRegexTimeout = TimeSpan.FromMilliseconds(InputRegexTimeoutMs);

        /// <summary>
        /// Timeout in milliseconds to wait for an individual child process to exit after a termination signal.
        /// </summary>
        /// <remarks>
        /// A shorter timeout (2,000ms) is used here to prevent the "KillChildren" loop from hanging
        /// if one specific sub-process is non-responsive.
        /// </remarks>
        public const int KillChildWaitMs = 2_000;

        /// <summary>
        /// The absolute minimum time (in milliseconds) the system will wait for a process to
        /// exit after a kill command. This prevents race conditions in high-latency environments.
        /// </summary>
        public const int MinKillWaitMs = 1_000;

        /// <summary>
        /// Timeout in milliseconds to wait for an entire process tree to terminate.
        /// </summary>
        /// <remarks>
        /// A longer timeout (10_000ms) is allocated to allow Windows to clean up nested
        /// process hierarchies and release associated kernel handles.
        /// </remarks>
        public const int KillTreeWaitMs = 10_000;

        /// <summary>
        /// Timeout in milliseconds to wait for a parent process to exit.
        /// </summary>
        public const int KillParentWaitMs = 5_000;

        /// <summary>
        /// The number of times the Restart Manager is asked for the processes holding a file open before the lookup
        /// gives up, when the list keeps growing between the call that sizes the buffer and the call that fills it.
        /// </summary>
        public const int RestartManagerGetListMaxAttempts = 5;

        /// <summary>
        /// The maximum character length for a Windows Service display name.
        /// </summary>
        /// <remarks>
        /// This matches the SCM constraint for display strings in the Services console (services.msc).
        /// </remarks>
        public const int MaxDisplayNameLength = 256;

        /// <summary>
        /// The maximum permitted length for a service description.
        /// </summary>
        /// <remarks>
        /// While the registry can technically store larger strings, this limit prevents
        /// unnecessary bloat in the Windows Registry and the local SQLite database.
        /// </remarks>
        public const int MaxDescriptionLength = 8_192;

        /// <summary>
        /// The maximum permitted length for command-line arguments.
        /// </summary>
        /// <remarks>
        /// The theoretical Win32 limit for the CreateProcess argument string is 32,767 characters.
        /// This value is set slightly lower to provide a safety margin for internal path canonicalization.
        /// </remarks>
        public const int MaxArgumentLength = 32_000;

        /// <summary>
        /// Safety threshold that defines the maximum number of recursive expansion passes
        /// allowed when resolving nested environment variables. This prevents infinite
        /// loops caused by circular references.
        /// </summary>
        public const int MaxEnvVarExpansionPasses = 5;

        /// <summary>
        /// The maximum allowed length for a fully expanded environment variable string.
        /// Set to 32,768 characters to align with the maximum environment variable
        /// size limit on modern Windows systems.
        /// </summary>
        public const int MaxEnvVarExpandedLength = 32_768;

        /// <summary>
        /// The maximum allowed size for imported configuration files (XML or JSON) in Megabytes.
        /// </summary>
        /// <remarks>
        /// This constant acts as a safety threshold to prevent "Out of Memory" exceptions or
        /// Large Object Heap (LOH) fragmentation when parsing malformed or excessively large files.
        /// Default is 10 MB.
        /// </remarks>
        public const int MaxConfigFileSizeMB = 10;

        /// <summary>
        /// Authoritative byte count for configuration limits (Binary MiB: 1024 * 1024).
        /// </summary>
        public const long MaxConfigFileSizeBytes = (long)MaxConfigFileSizeMB * BytesInMegabyte;

        /// <summary>
        /// Tolerance, in minutes, when comparing the embedded resource timestamp against an
        /// existing extracted file: the resource is treated as "newer" (and re-extracted)
        /// only if it is at least this much younger than the file on disk.
        /// </summary>
        public const int ResourceStalenessThresholdMinutes = 20;

        /// <summary>
        /// Bytes in a Megabyte (MB). Used for converting rotation size from MB to bytes.
        /// </summary>
        public const long BytesInMegabyte = 1_024 * 1_024;

        /// <summary>
        /// The maximum time in milliseconds to wait for the standard output and error streams
        /// to drain after a process has exited. This prevents hanging the SCM thread if pipes
        /// are stuck or asynchronous reads do not complete.
        /// </summary>
        public const int OutputDrainTimeoutMs = 5_000;

        /// <summary>
        /// The minimum duration to wait after a non-critical rotation failure (e.g., transient IO contention)
        /// before attempting another rotation.
        /// </summary>
        public const int LogRotationCooldownMs = 1_000;

        /// <summary>
        /// The duration the rotation circuit breaker remains tripped after a critical failure.
        /// Defaults to 10 minutes to prevent log-storming and excessive CPU usage during persistent
        /// infrastructure issues (e.g., unmounted drives or roaming profile sync locks).
        /// </summary>
        public const int LogRotationCriticalFailureCooldownMs = 600_000; // 10 Minutes

        /// <summary>
        /// Total attempts (initial call plus retries) for the low-level <c>File.Move</c> operation
        /// during a rotation event.
        /// </summary>
        public const int LogRotationMaxSyncRetries = 3;

        /// <summary>
        /// The delay between synchronous <c>File.Move</c> retry attempts.
        /// </summary>
        public const int LogRotationSyncRetryDelayMs = 50;

        /// <summary>
        /// The maximum recursion depth for processing nested <see cref="Exception.InnerException"/> chains.
        /// This prevents a <see cref="StackOverflowException"/> or infinite loops when formatting pathological exception structures.
        /// </summary>
        public const int LoggerMaxInnerExceptionDepth = 16;

        /// <summary>
        /// The maximum character length for a formatted exception string.
        /// Excessively large stack traces or messages are truncated to prevent application memory pressure and excessive disk usage in log files.
        /// </summary>
        public const int LoggerMaxFormattedExceptionLength = 16_384; // 16 KB cap to prevent log bloat

        /// <summary>
        /// Default maximum number of backup log files to keep. When the number of rotated files exceeds this limit, the oldest files will be deleted.
        /// </summary>
        public const int LoggerDefaultMaxBackupLogFiles = 10;

        /// <summary>
        /// The maximum number of fallback log writes allowed while the primary log writer is unavailable.
        /// Initialization failures and write failures each have their own budget of this size, and both
        /// budgets are reset whenever the primary writer is initialized successfully again.
        /// Prevents unbounded growth of fallback log files if the primary logger continuously fails.
        /// </summary>
        public const int LoggerMaxFallbackWrites = 10;

        /// <summary>
        /// The maximum character length permitted for a single Windows Event Log entry.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The underlying Windows Event Log API has a strict per-entry size limit of approximately 31,839 characters.
        /// This constant enforces a truncation limit of 31,000 characters to provide a safety margin for multi-byte Unicode
        /// characters and header metadata, ensuring that log writes do not fail due to message bloat.
        /// </para>
        /// <para>
        /// When a log message exceeds this limit, the <c>SafeWriteToEventLog</c> method in <see cref="EventLogLogger"/> will truncate the string
        /// and append a <see cref="EventLogTruncationSuffix"/> suffix to maintain forensic visibility while ensuring the write operation succeeds.
        /// </para>
        /// </remarks>
        public const int EventLogMessageMaxChars = 31_000;

        /// <summary>
        /// Specifies the time to wait for a process to disappear after a forced Kill(), for the root child and each descendant.
        /// </summary>
        /// <remarks>
        /// This delay helps prevent race conditions where subsequent file system operations
        /// (like re-extracting resources) fail because the OS hasn't fully released file
        /// handles held by the terminated process tree.
        /// </remarks>
        public const int DefaultPostKillWaitMs = 3_000;

        /// <summary>
        /// Specifies the delay in milliseconds to wait after registering the PRESHUTDOWN notification
        /// with the Service Control Manager (SCM) to ensure the registration is fully processed.
        /// </summary>
        public const int PreShutdownRegistrationDelayMs = 500;

        /// <summary>
        /// Specifies the maximum duration in milliseconds to wait for the internal logger
        /// to flush its final buffers to disk during service shutdown.
        /// </summary>
        public const int LoggerFlushTimeoutMs = 1_500;

        /// <summary>
        /// Specifies the minimum safety buffer in seconds used to determine if a service
        /// has reached a stable "Running" state after a recovery reset.
        /// </summary>
        public const int ConditionalResetStabilityBufferSeconds = 30;

        /// <summary>
        /// Specifies the fixed delay in milliseconds applied when scheduling service recovery
        /// actions to prevent rapid restart loops.
        /// </summary>
        public const int RecoverySchedulingDelayMs = 5_000;

        /// <summary>
        /// Specifies the absolute maximum duration in milliseconds added to the cumulative
        /// process-tree timeout to protect the SCM from kernel-level hangs during termination.
        /// </summary>
        public const int SafeKillProcessSafetyBufferMs = 10_000;

        /// <summary>
        /// Specifies the interval in milliseconds between pulses during a safe-kill operation
        /// where the service requests additional "Wait Hint" time from the SCM.
        /// </summary>
        public const int SafeKillProcessPulseIntervalMs = 5_000;

        /// <summary>
        /// Specifies the polling interval in milliseconds when asynchronously waiting for
        /// a process to exit or reach a timeout threshold.
        /// </summary>
        public const int WaitForExitOrTimeoutDelayMs = 500;

        /// <summary>
        /// Specifies the thread yield duration in milliseconds required for the operating system
        /// to finalize console attachment or control-handler registration.
        /// </summary>
        public const int ConsoleAttachYieldMs = 50;

        /// <summary>
        /// Specifies the polling interval in milliseconds used by the service restarter
        /// when waiting for a service to transition out of a pending or transitional state.
        /// </summary>
        public const int ServiceRestarterPollIntervalMs = 500;

        /// <summary>
        /// Specifies the refresh interval in milliseconds for the CLI progress spinner
        /// to maintain a smooth visual frame rate during long-running commands.
        /// </summary>
        public const int ConsoleSpinnerDelayMs = 100;

        /// <summary>
        /// Specifies the retry delay in milliseconds applied when a clipboard operation fails
        /// due to a temporary COM locking exception.
        /// </summary>
        public const int ClipboardComRetryDelayMs = 50;

        /// <summary>
        /// The maximum time, in milliseconds, the service will wait for a tracked hook process tree
        /// (a fire-and-forget pre-launch hook or the post-launch hook) to exit after a kill signal
        /// has been issued.
        /// </summary>
        /// <remarks>
        /// This timeout prevents the service teardown sequence from hanging indefinitely if an auxiliary
        /// hook is blocked by uninterruptible I/O or a kernel-mode lock. When reached, the service
        /// will log a warning and proceed with its own shutdown to remain responsive to the
        /// Windows Service Control Manager (SCM).
        /// </remarks>
        public const int HookCleanupTimeoutMs = 5_000;

        /// <summary>
        /// The default timeout, in seconds, for service restart operations within the wrapper service.
        /// </summary>
        /// <remarks>
        /// Set to 120 seconds to ensure maximum resiliency for background operations.
        /// This extended duration allows the restarter to wait out long 'Pending' transitions
        /// (e.g., heavy I/O cleanup or database flushes) without triggering a timeout
        /// exception in the restarter (<c>Servy.Restarter.exe</c>), which is the process that waits.
        /// </remarks>
        public const int DefaultRestarterTimeoutSeconds = 120;

        /// <summary>
        /// The number of bytes read from the beginning of a file to generate a prefix digest.
        /// 4096 bytes, chosen to clear common application log headers and prologues.
        /// </summary>
        public const int FileIdentityPrefixBytes = 4_096;

        /// <summary>
        /// The safety window, in seconds, used to detect Windows PID reuse during recursive process tree traversals.
        /// </summary>
        /// <remarks>
        /// Windows recycles Process IDs (PIDs) aggressively. Without an identity check, a recursive
        /// operation might inadvertently target a new, unrelated process that has claimed the PID
        /// of a recently terminated child or parent.
        ///
        /// This constant defines the clock tolerance applied to the creation times of a parent and its
        /// detected children. A real child can never be created before its parent, so a "child" whose
        /// <see cref="System.Diagnostics.Process.StartTime"/> predates its parent's by more than this threshold
        /// (accounting for kernel-scheduling jitter) is flagged as a recycled PID and excluded from the operation;
        /// a child that started later than its parent is normal and is never flagged. When walking upward, a
        /// "parent" that started more than this threshold after its child is flagged the same way. This prevents
        /// "process suicide" or the accidental termination of system-critical infrastructure.
        /// </remarks>
        public const int PidReuseToleranceSeconds = 2;

        /// <summary>
        /// Milliseconds per second.
        /// </summary>
        public const int MillisecondsPerSecond = 1_000;

        /// <summary>
        /// Milliseconds per minute.
        /// </summary>
        public const int MillisecondsPerMinute = 60_000;

        /// <summary>
        /// Defines the consecutive failure limit before a file system access error is escalated from a
        /// warning to a high-severity error message.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Telemetry Noise Reduction:</b> In long-running background worker environments, transient filesystem
        /// locks (such as temporary file locks from antivirus sweeps, backup software indexing, or active
        /// log monitoring tools) can cause intermittent deletion failures. Logging these as errors immediately
        /// would pollute event streams with non-actionable noise.
        /// </para>
        /// <para>
        /// If the cleanup loop encounters <c>10</c> consecutive deletion failures without a successful pass,
        /// it escalates the log level to <c>Logger.Error</c> to notify administrators that rotated log files are
        /// no longer being pruned and disk space may grow unbounded.
        /// </para>
        /// </remarks>
        public const int LogRotationDeletionFailureEscalationThreshold = 10;

        /// <summary>
        /// Defines the maximum number of retry attempts allowed when performing an atomic file swap operation.
        /// </summary>
        /// <remarks>
        /// Protects against transient I/O conflicts during atomic file replacement. While content is written to a temporary file,
        /// the final file move via <see cref="File.Move(string, string, bool)"/> can hit temporary locks if background OS processes
        /// (like file indexers or antivirus filters) inspect the destination. This setting allows up to <c>3</c> retries
        /// before propagating an exception.
        /// </remarks>
        public const int WriteFileAtomicMaxRetries = 3;

        /// <summary>
        /// Specifies the delay (in milliseconds) between retries during atomic file replacement.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Win32 File Locking Dynamics:</b> When a temporary file or configuration file is written to disk,
        /// background processes like antivirus scanners or Windows Search indexing may temporarily open a shared read lock on it.
        /// </para>
        /// <para>
        /// If a lock is active during an atomic file move, the operation fails with a Win32 Error 5
        /// (<see cref="UnauthorizedAccessException"/>) or Error 32 (<see cref="IOException"/> sharing violation). This
        /// <c>100</c> millisecond delay gives external locks time to release before the next retry.
        /// </para>
        /// </remarks>
        public const int WriteFileAtomicRetryDelayMs = 100;

        /// <summary>
        /// The minimum interval, in seconds, before the same UI exception message
        /// will trigger another modal error dialog.
        /// </summary>
        /// <remarks>
        /// This debounce window prevents a flood of repetitive error messages from
        /// modal-locking the UI thread during recurring background task failures.
        /// </remarks>
        public const int UnexpectedErrorDialogDebounceSeconds = 15;

        /// <summary>
        /// The maximum allowed length for a full Windows file path, typically defined as 260 characters including the null terminator.
        /// A limit of 259 is used to safely accommodate paths without overflowing the buffer.
        /// </summary>
        public const int WriteFileAtomicMaxPathLength = 259;

        /// <summary>
        /// Absolute cap (in seconds) on the stability window used by ConditionalResetRestartAttemptsAsync
        /// before the persistent restart-attempts counter is reset. Excludes the pre-launch budget.
        /// </summary>
        public const int ConditionalResetMaxThresholdSeconds = 3_600;

        /// <summary>
        /// The maximum time, in milliseconds, that a logging thread will wait for an
        /// in-flight log file rotation to complete before timing out and dropping the entry.
        /// </summary>
        public const int LogRotationWaitTimeoutMs = 15_000;

        /// <summary>
        /// Defines the maximum Process ID (PID) value reserved for critical Windows system processes
        /// (e.g., Idle at 0, System at 4). These IDs must never be targeted for termination
        /// to avoid system-level instability or accidental kernel-space interference.
        /// </summary>
        public const int MaxReservedSystemPid = 4;

        /// <summary>
        /// The maximum allowed depth limit constraint when deserializing untrusted or external JSON data structures.
        /// </summary>
        /// <remarks>
        /// This security-relevant hardening threshold strictly bounds structural recursion depth during token parsing.
        /// Enforcing an upper ceiling of 32 effectively blocks stack-exhaustion denial-of-service (DoS) exploits
        /// engineered via deeply nested malicious JSON payloads.
        /// </remarks>
        public const int UntrustedJsonMaxDepth = 32;

        /// <summary>
        /// The maximum duration in seconds that a process will block while waiting to acquire
        /// the cross-process lock file that serializes protected cryptographic key operations.
        /// </summary>
        /// <remarks>
        /// This value prevents application startup or installation deadlocks across multiple process
        /// boundaries (e.g., CLI, Servy host service, and UI Manager) by throwing a deterministic
        /// <see cref="TimeoutException"/> if the key material lock cannot be acquired within 30 seconds.
        /// </remarks>
        public const int KeyProviderLockTimeoutSeconds = 30;

        /// <summary>
        /// Total attempts (initial read plus retries) when reading protected key files before failing.
        /// </summary>
        public const int KeyProviderReadMaxRetries = 3;

        /// <summary>
        /// The base backoff delay period in milliseconds used inside the exponential backoff
        /// strategy when retrying file-read IO operations on cryptographic keys.
        /// </summary>
        /// <remarks>
        /// This 100ms base time multiplier governs the sleep window (<c>Base * (1 &lt;&lt; attempt)</c>)
        /// during retry loops, helping to safely resolve concurrent file-system access races on the raw key storage layer.
        /// </remarks>
        public const int KeyProviderReadRetryBackoffBaseMs = 100;

        /// <summary>
        /// The number of consecutive DPAPI key-migration failures before escalation from a Warning
        /// to a system-level Error and Windows Event Log entry.
        /// </summary>
        /// <remarks>
        /// The counterpart of <see cref="LogRotationDeletionFailureEscalationThreshold"/> for key
        /// migration: below this count a failure is transient noise and is logged as a Warning, at or
        /// above it the machine is treated as persistently stuck in v7.8 null-entropy compatibility
        /// mode and an Error is raised. It must stay above 1, or the transient Warning branch is dead.
        /// </remarks>
        public const int KeyProviderMigrationFailureEscalationThreshold = 3;

        /// <summary>
        /// The AES key length in bytes generated and cached by the protected key provider.
        /// </summary>
        /// <remarks>
        /// 32 bytes is AES-256, which is the key size the <c>SecureData</c> consumer of this material
        /// expects; changing it here without changing that consumer breaks decryption at runtime.
        /// </remarks>
        public const int AesKeySizeBytes = 32;

        /// <summary>
        /// The AES initialization vector length in bytes generated and cached by the protected key provider.
        /// </summary>
        /// <remarks>
        /// 16 bytes is the AES block size and is independent of the key size.
        /// </remarks>
        public const int AesIvSizeBytes = 16;

        /// <summary>
        /// The collection of lowercase file extensions allowed for service configuration file operations.
        /// </summary>
        /// <remarks>
        /// This security policy centralizes the application's supported file types, keeping the validation
        /// boundaries in <c>PathSecurityGuard</c> synchronized with the file dialog filters and serializers.
        /// </remarks>
        public static readonly ImmutableArray<string> AllowedConfigFileExtensions = ImmutableArray.Create(".json", ".xml");

        /// <summary>
        /// Specifies the total attempts (initial call plus retries) for <c>CreateToolhelp32Snapshot</c> when encountering
        /// <c>ERROR_BAD_LENGTH</c> (0x18) caused by rapid process creation/destruction races.
        /// </summary>
        /// <remarks>
        /// On busy systems with high process churn, the kernel snapshot size estimation can race with process lifecycles.
        /// Making up to 5 attempts with thread yields follows Microsoft's recommended mitigation guidance.
        /// </remarks>
        public const int Toolhelp32SnapshotMaxRetries = 5;

        /// <summary>
        /// The lifetime, in minutes, for pooled HTTP connections used by the heartbeat client.
        /// </summary>
        public const int HeartbeatConnectionLifetimeMinutes = 15;

        #endregion

        #region Manager Configuration Bounds

        /// <summary>Minimum allowed interval for the main service list refresh.</summary>
        public const int MinRefreshIntervalInSeconds = 1;
        /// <summary>Maximum allowed interval for the main service list refresh (1 hour).</summary>
        public const int MaxRefreshIntervalInSeconds = 3_600;

        /// <summary>Minimum allowed interval for performance metric updates.</summary>
        public const int MinPerformanceRefreshIntervalMs = 100;
        /// <summary>Maximum allowed interval for performance metric updates (5 minutes).</summary>
        public const int MaxPerformanceRefreshIntervalMs = 300_000;

        /// <summary>Minimum allowed interval for log console tailing updates.</summary>
        public const int MinConsoleRefreshIntervalMs = 100;
        /// <summary>Maximum allowed interval for log console tailing updates (5 minutes).</summary>
        public const int MaxConsoleRefreshIntervalMs = 300_000;

        /// <summary>Minimum number of lines maintained in the log console buffer.</summary>
        public const int MinConsoleMaxLines = 100;

        /// <summary>Minimum number of services whose paused console state is kept, besides the one on screen; <c>0</c> disables this cache completely.</summary>
        public const int MinConsoleMaxPausedServices = 0;
        /// <summary>Maximum number of services whose paused console state is kept, besides the one on screen, so the memory they use stays bounded.</summary>
        public const int MaxConsoleMaxPausedServices = 50;

        /// <summary>Minimum number of services whose performance graph history is kept, besides the one on screen; <c>0</c> disables this cache completely.</summary>
        public const int MinPerformanceMaxCachedServices = 0;
        /// <summary>Maximum number of services whose performance graph history is kept, besides the one on screen, so the memory they use stays bounded.</summary>
        public const int MaxPerformanceMaxCachedServices = 50;

        /// <summary>Minimum allowed interval for refreshing service dependency trees.</summary>
        public const int MinDependenciesRefreshIntervalMs = 100;
        /// <summary>Maximum allowed interval for refreshing service dependency trees (5 minutes).</summary>
        public const int MaxDependenciesRefreshIntervalMs = 300_000;

        /// <summary>Minimum number of services whose dependency tree expansion state is kept, besides the one on screen; <c>0</c> disables this cache completely.</summary>
        public const int MinDependenciesMaxCachedServices = 0;
        /// <summary>Maximum number of services whose dependency tree expansion state is kept, besides the one on screen, so the memory they use stays bounded.</summary>
        public const int MaxDependenciesMaxCachedServices = 1_000;

        /// <summary>Minimum delay for search input debouncing to prevent UI flicker.</summary>
        public const int MinSearchDebounceDelayMs = 100;
        /// <summary>Maximum delay for search input debouncing.</summary>
        public const int MaxSearchDebounceDelayMs = 2_000;

        /// <summary>Minimum number of parallel tasks allowed for bulk service operations.</summary>
        public const int MinMaxBulkOperationParallelism = 1;
        /// <summary>Maximum number of parallel tasks allowed for bulk service operations.</summary>
        public const int MaxMaxBulkOperationParallelism = 64;

        /// <summary>Minimum number of days to look back when fetching event logs.</summary>
        public const int MinLogsWindowDays = 1;
        /// <summary>Maximum number of days to look back when fetching event logs.</summary>
        public const int MaxLogsWindowDays = 30;

        /// <summary>
        /// Defines the total attempts (initial call plus retries) permitted when setting text into the system clipboard.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Win32 Shared Resource Architecture:</b> The Windows Clipboard is a session-wide shared resource.
        /// When another process holds the clipboard open (e.g., Remote Desktop sessions, password managers, or security scanners),
        /// requests from other applications fail with a <see cref="System.Runtime.InteropServices.COMException"/> or
        /// <see cref="System.Runtime.InteropServices.ExternalException"/>.
        /// </para>
        /// <para>
        /// To handle these transient locks without crashing or freezing the UI dispatcher thread,
        /// the application makes up to <c>5</c> attempts before logging a warning and giving up.
        /// </para>
        /// </remarks>
        public const int ClipboardComMaxRetries = 5;

        #endregion

        #region Minimum Constraints

        /// <summary>
        /// Default minimum timeout in seconds to wait for the process to start successfully before considering the startup as failed. Default is 1 second.
        /// </summary>
        public const int MinStartTimeout = 1;

        /// <summary>
        /// Default minimum timeout in seconds to wait for exit. Default is 1 second.
        /// </summary>
        public const int MinStopTimeout = 1;

        /// <summary>
        /// Specifies the minimum allowed value, in seconds, for the pre-stop timeout setting.
        /// A value of 0 is valid and explicitly triggers fire-and-forget execution mode.
        /// </summary>
        public const int MinPreStopTimeoutSeconds = 0;

        /// <summary>
        /// Minimum rotation size in MB.
        /// </summary>
        public const int MinRotationSize = 1;

        /// <summary>
        /// Minimum number of rotated log files to keep. 0 means unlimited.
        /// </summary>
        public const int MinMaxRotations = 0;

        /// <summary>
        /// Minimum heartbeat interval in seconds.
        /// </summary>
        public const int MinHeartbeatInterval = 5;

        /// <summary>
        /// Minimum max failed checks.
        /// </summary>
        public const int MinMaxFailedChecks = 1;

        /// <summary>
        /// Minimum max restart attempts. Set to 0 for unlimited.
        /// </summary>
        public const int MinMaxRestartAttempts = 0;

        /// <summary>
        /// Minimum timeout allowed for external heartbeat URL ping requests.
        /// Prevents aggressive network dropouts due to temporary latency spikes.
        /// </summary>
        public const int MinHeartbeatUrlTimeoutSeconds = 2;

        /// <summary>
        /// Minimum pre-launch timeout in seconds.
        /// A value of 0 is valid and explicitly triggers fire-and-forget execution mode.
        /// </summary>
        public const int MinPreLaunchTimeoutSeconds = 0;

        /// <summary>
        /// Minimum pre-launch retry attempts.
        /// </summary>
        public const int MinPreLaunchRetryAttempts = 0;

        #endregion

        #region Maximum Constraints

        /// <summary>
        /// Maximum timeout in seconds to wait for the process to start (24 hours).
        /// </summary>
        public const int MaxStartTimeout = 86_400;

        /// <summary>
        /// Maximum timeout in seconds to wait for exit (24 hours).
        /// </summary>
        public const int MaxStopTimeout = 86_400;

        /// <summary>
        /// Maximum allowed pre-stop timeout in seconds (24 hours).
        /// </summary>
        public const int MaxPreStopTimeoutSeconds = 86_400;

        /// <summary>
        /// Maximum rotation size in MB (10 GB).
        /// </summary>
        public const int MaxRotationSize = 10_240;

        /// <summary>
        /// Maximum number of rotated log files to keep.
        /// </summary>
        public const int MaxMaxRotations = 10_000;

        /// <summary>
        /// Maximum heartbeat interval in seconds (24 hours).
        /// </summary>
        public const int MaxHeartbeatInterval = 86_400;

        /// <summary>
        /// Maximum allowed failed health checks.
        /// </summary>
        public const int MaxMaxFailedChecks = 100_000;

        /// <summary>
        /// Maximum allowed restart attempts.
        /// </summary>
        public const int MaxMaxRestartAttempts = 100_000;

        /// <summary>
        /// Maximum timeout allowed for external heartbeat URL ping requests.
        /// Acts as a hard boundary to prevent stalled HTTP connections from bleeding background worker threads.
        /// </summary>
        public const int MaxHeartbeatUrlTimeoutSeconds = 30;

        /// <summary>
        /// Maximum pre-launch timeout in seconds (24 hours).
        /// </summary>
        public const int MaxPreLaunchTimeoutSeconds = 86_400;

        /// <summary>
        /// Maximum pre-launch retry attempts.
        /// </summary>
        public const int MaxPreLaunchRetryAttempts = 100_000;

        /// <summary>
        /// Maximum timeout, in seconds, for service restart operations within the wrapper service.
        /// </summary>
        public const int MaxRestarterTimeoutSeconds = 86_400;

        #endregion

        #region Timing & Retry Policies

        /// <summary>
        /// Delay before retrying when the log file is not found (usually during initial startup).
        /// </summary>
        public const int LogTailerFileNotFoundRetryDelayMs = 1_000;

        /// <summary>
        /// Delay before retrying after a file I/O error (sharing violation).
        /// </summary>
        public const int LogTailerIoErrorRetryDelayMs = 200;

        /// <summary>
        /// Polling interval to check for new lines when at the End Of File (EOF).
        /// </summary>
        public const int LogTailerEofPollIntervalMs = 150;

        /// <summary>
        /// Grace period in milliseconds the service wrapper gives a restarter it has just killed, after
        /// <see cref="RestarterExeMaxWaitMs"/> ran out, to exit and release its kernel handles before the wrapper returns.
        /// </summary>
        public const int RestarterKillGracePeriodMs = 3_000;

        /// <summary>
        /// Total attempts (initial call plus retries) for asynchronous SQLite operations
        /// encountering "Database is locked". A value of 1 disables retrying.
        /// </summary>
        public const int DbAsyncMaxAttempts = 3;

        /// <summary>
        /// Initial exponential backoff delay for async database retries.
        /// </summary>
        public const int DbAsyncInitialDelayMs = 100;

        /// <summary>
        /// Maximum random jitter applied to database backoff to prevent thundering herd issues.
        /// </summary>
        public const int DbAsyncMaxJitterMs = 50;

        /// <summary>
        /// Total attempts (initial call plus retries) for synchronous SQLite operations.
        /// A value of 1 disables retrying.
        /// </summary>
        public const int DbSyncMaxAttempts = 3;

        /// <summary>
        /// Initial delay for synchronous database retries. Intentionally a quarter of
        /// <see cref="DbAsyncInitialDelayMs"/> because the sync path can run on the UI thread:
        /// this bounds the worst-case block to roughly 95 ms rather than 400 ms.
        /// </summary>
        public const int DbSyncInitialDelayMs = 25;

        /// <summary>
        /// Max jitter for synchronous database retries.
        /// </summary>
        public const int DbSyncMaxJitterMs = 10;

        /// <summary>
        /// The absolute maximum delay allowed for database retry operations, in milliseconds.
        /// </summary>
        /// <remarks>
        /// This constant serves as the upper safety cap for the exponential backoff algorithm to
        /// ensure that retries remain responsive and do not grow indefinitely during sustained
        /// infrastructure failures.
        /// </remarks>
        public const int DbBackoffMaxMs = 5_000;

        /// <summary>
        /// The maximum number of SQL characters written to a database retry log line before truncation.
        /// </summary>
        /// <remarks>
        /// This constant bounds how much of a failing query an operator sees in the log, keeping the
        /// retry warnings readable on a single line without hiding the statement that caused them.
        /// </remarks>
        public const int DbSqlLogMaxLength = 60;

        /// <summary>
        /// Interval at which the CPU metrics cache is pruned of dead/recycled process entries.
        /// </summary>
        public static readonly TimeSpan ProcessHelperPruneInterval = TimeSpan.FromMinutes(5);

        /// <summary>
        /// Safety cap for filename collision retries when creating rotated or unique log files.
        /// </summary>
        public const int RotatingStreamWriterMaxUniqueFilenameRetries = 10_000;

        /// <summary>
        /// The initial delay in milliseconds to wait before retrying a failed pre-launch process attempt.
        /// </summary>
        public const int PreLaunchRetryInitialDelayMs = 1_000;

        /// <summary>
        /// The cap, in milliseconds, on the delay before each pre-launch process retry attempt; the delays are not summed against it.
        /// </summary>
        public const int PreLaunchRetryMaxDelayMs = 10_000;

        /// <summary>
        /// Maximum allowed recovery backoff delay in milliseconds for unhandled log tailer errors.
        /// </summary>
        public const int LogTailerMaxUnhandledErrorRecoveryDelayMs = 60_000;

        /// <summary>
        /// Throttles repeated unhandled tailer errors: only every Nth consecutive
        /// error is logged, to avoid flooding the log pipeline.
        /// </summary>
        public const int LogTailerErrorLogThrottlingInterval = 60;

        /// <summary>
        /// Throttles repeated background monitoring tick errors in the Manager: the first consecutive error and then
        /// every Nth one is written to the Manager's log file, to prevent log flooding.
        /// </summary>
        public const int MonitoringTickErrorLogThrottlingInterval = 10;

        #endregion

        #region Security & Encryption

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass the user password from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPasswordEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PasswordEnvVarName = "SERVY_PASSWORD";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass process parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyProcessParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string ProcessParametersEnvVarName = "SERVY_PROCESS_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass environment variables from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyEnvironmentVariablesEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string EnvironmentVariablesEnvVarName = "SERVY_ENVIRONMENT_VARIABLES";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass failure program parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyFailureProgramParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string FailureProgramParametersEnvVarName = "SERVY_FAILURE_PROGRAM_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass pre-launch parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPreLaunchParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PreLaunchParametersEnvVarName = "SERVY_PRE_LAUNCH_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass pre-launch environment variables from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPreLaunchEnvironmentVariablesEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PreLaunchEnvironmentVariablesEnvVarName = "SERVY_PRE_LAUNCH_ENVIRONMENT_VARIABLES";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass post-launch parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPostLaunchParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PostLaunchParametersEnvVarName = "SERVY_POST_LAUNCH_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass pre-stop parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPreStopParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PreStopParametersEnvVarName = "SERVY_PRE_STOP_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass post-stop parameters from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyPostStopParametersEnvVar)
        /// </summary>
        /// <remarks>
        /// Using an environment variable prevents sensitive credentials from being exposed in plain text
        /// within command-line history, logs, or system process lists.
        /// </remarks>
        public const string PostStopParametersEnvVarName = "SERVY_POST_STOP_PARAMETERS";

        /// <summary>
        /// Specifies the name of the environment variable used to securely pass the heartbeat URL from the CLI.
        /// SYNC WITH: src/Servy.CLI/Servy.psm1 ($script:ServyHeartbeatUrlEnvVar)
        /// </summary>
        /// <remarks>
        /// A heartbeat URL is usually a capability URL (for example <c>https://hc-ping.com/&lt;uuid&gt;</c>) whose path
        /// alone lets anyone send a fake "service is alive" ping, which is why the service masks it in its logs.
        /// Using an environment variable keeps it out of command-line history and system process lists.
        /// </remarks>
        public const string HeartbeatUrlEnvVarName = "SERVY_HEARTBEAT_URL";

        /// <summary>
        /// Controls whether the system will process legacy v1 (unauthenticated) ciphertexts.
        /// </summary>
        /// <remarks>
        /// This flag is maintained as a hardcoded compile-time constant <c>false</c> to mitigate ciphertext
        /// downgrade attack vectors. Automated runtime migration windows are no longer supported. Older
        /// configurations must be modernized by exporting them with a v1-compatible version of Servy, removing
        /// the service, then importing the exported file through the Servy Manager UI or the CLI tool.
        /// </remarks>
        public const bool AllowLegacyV1Decryption = false;

        #endregion

        #region Native Error Codes

        /// <summary>Win32 ERROR_SERVICE_SPECIFIC_ERROR (1066); reported to the SCM so it reads dwServiceSpecificExitCode.</summary>
        public const int ServiceSpecificErrorCode = 1_066;

        #endregion

        #region Servy Host IPC Constants

        /// <summary>
        /// The official Windows Service name for the primary Servy host service.
        /// </summary>
        public const string ServyHostServiceName = "Servy";

        /// <summary>
        /// The display name of the Servy host service in the Services console.
        /// </summary>
        public const string ServyHostDisplayName = "Servy";

        /// <summary>
        /// The description of the Servy host service in the Services console.
        /// </summary>
        public const string ServyHostDescription = "Serves each Servy service its own configuration and runtime state over a local named pipe, so service accounts never access the Servy database.";

        /// <summary>
        /// The file name, without extension, of the Servy host service executable.
        /// </summary>
        public const string ServyHostFileName = "Servy.Host";

        /// <summary>
        /// The file name of the Servy host service executable.
        /// </summary>
        public static readonly string ServyHostExe = $"{ServyHostFileName}.exe";

        /// <summary>
        /// The file name of the service wrapper executable of the .NET Framework 4.8 build, which shares
        /// <see cref="ProgramDataPath"/> with this build (#7941).
        /// </summary>
        public const string OtherBuildServiceUIExe = "Servy.Service.Net48.exe";

        /// <summary>
        /// The file name of the CLI service wrapper executable of the .NET Framework 4.8 build, which shares
        /// <see cref="ProgramDataPath"/> with this build (#7941).
        /// </summary>
        public const string OtherBuildServiceCLIExe = "Servy.Service.CLI.Net48.exe";

        /// <summary>
        /// The file name of the restarter executable of the .NET Framework 4.8 build, which shares
        /// <see cref="ProgramDataPath"/> with this build (#7941).
        /// </summary>
        public const string OtherBuildRestarterExe = "Servy.Restarter.Net48.exe";

        /// <summary>
        /// The file name of the Servy host service executable of the .NET Framework 4.8 build, which shares
        /// <see cref="ProgramDataPath"/> with this build (#7941).
        /// </summary>
        public const string OtherBuildHostExe = "Servy.Host.Net48.exe";

        /// <summary>
        /// The file name of the Servy host service's settings file.
        /// </summary>
        public const string ServyHostSettingsFileName = "appsettings.host.json";

        /// <summary>
        /// The file name of the Servy service wrapper's settings file.
        /// </summary>
        public const string ServyServiceSettingsFileName = "appsettings.service.json";

        /// <summary>
        /// The file name of the Servy restarter's settings file.
        /// </summary>
        public const string ServyRestarterSettingsFileName = "appsettings.restarter.json";

        /// <summary>
        /// The file name of the Servy CLI's settings file.
        /// </summary>
        public const string ServyCliSettingsFileName = "appsettings.cli.json";

        /// <summary>
        /// The name of the local Named Pipe used for inter-process communication between wrapped services and the Servy host.
        /// </summary>
        public const string ServyHostNamedPipeName = "SERVY_HOST_IPC_PIPE";

        /// <summary>
        /// The IPC action identifier for retrieving service configuration and state by service name.
        /// </summary>
        public const string ServyHostGetByNameAction = "GetByName";

        /// <summary>
        /// The IPC action identifier for updating a service's runtime state (PID, previous stop timeout and active
        /// stdout/stderr paths). The configuration of the service cannot be changed over the pipe.
        /// </summary>
        public const string ServyHostUpdateRuntimeStateAction = "UpdateRuntimeState";

        /// <summary>
        /// The IPC action identifier for reading a service's persisted restart attempts counter.
        /// </summary>
        public const string ServyHostGetRestartAttemptsAction = "GetRestartAttempts";

        /// <summary>
        /// The IPC action identifier for updating a service's persisted restart attempts counter.
        /// </summary>
        public const string ServyHostUpdateRestartAttemptsAction = "UpdateRestartAttempts";

        /// <summary>
        /// The IPC action identifier with which an administrator asks the host to rebuild the named pipe's DACL from the
        /// accounts of the installed services.
        /// </summary>
        public const string ServyHostRefreshPipeAccessAction = "RefreshPipeAccess";

        /// <summary>
        /// The default connection timeout in milliseconds when connecting to the Servy host Named Pipe server.
        /// </summary>
        public const int ServyHostDefaultConnectTimeoutMs = 5000;

        /// <summary>
        /// The time in milliseconds a client waits for the Servy host to answer a request once it is connected, and the
        /// time the Servy host gives a connected client to send its request and read the answer before it closes the
        /// connection (<c>RequestTimeoutMs</c> in Servy.Host). Changing it changes both sides.
        /// </summary>
        public const int ServyHostDefaultRequestTimeoutMs = 30000;

        /// <summary>
        /// The time in seconds the desktop app, the Manager and the CLI wait for the Servy host service to reach the
        /// state they asked for when they install, stop or start it.
        /// </summary>
        public const int ServyHostServiceTimeoutSeconds = 30;

        /// <summary>
        /// The time in milliseconds the Servy host service waits, when it stops, for its listener to finish, and then
        /// once more for all the requests it is handling together.
        /// </summary>
        public const int ServyHostStopWaitMs = 2000;

        /// <summary>
        /// The number of pipe instances the Servy host keeps waiting for a client at once, so a burst of services
        /// starting together (at boot) is accepted in parallel rather than one connection at a time.
        /// </summary>
        public const int ServyHostListenerCount = 4;

        /// <summary>
        /// The time in milliseconds the Servy host waits before rebuilding its named pipe's DACL again when a service account
        /// could not be resolved, for example a domain or gMSA account while no domain controller is reachable at boot.
        /// </summary>
        public const int ServyHostUnresolvedAccountRetryDelayMs = 30000;

        /// <summary>
        /// The number of times the Servy host retries the accounts it could not resolve before it waits for the next install,
        /// reconfiguration or restart; with <see cref="ServyHostUnresolvedAccountRetryDelayMs"/>, ten minutes.
        /// </summary>
        public const int ServyHostUnresolvedAccountRetryCount = 20;

        /// <summary>
        /// The maximum permitted IPC message payload size in bytes (10 MB) to prevent heap overflow exploits or excessive memory allocation.
        /// Request frames are held to the smaller <see cref="ServyHostMaxAllowedRequestSizeBytes"/>.
        /// </summary>
        public const long ServyHostMaxAllowedMessageSizeBytes = 10 * BytesInMegabyte;

        /// <summary>
        /// The maximum permitted size in bytes (256 KB) of a request frame sent to the Servy host, which reads it before it
        /// identifies the caller. The largest legitimate request carries two extended-length paths of up to 32,767 UTF-16
        /// units each, about 197 KB as UTF-8 JSON in the worst case. Responses keep <see cref="ServyHostMaxAllowedMessageSizeBytes"/>.
        /// </summary>
        public const long ServyHostMaxAllowedRequestSizeBytes = 256 * 1_024;

        #endregion

        #region Public Methods

        /// <summary>
        /// Gets the absolute path to the Servy CLI service executable.
        /// </summary>
        /// <remarks>
        /// In <c>DEBUG</c> builds, the path points to the executable located in the application’s base directory.
        /// In <c>RELEASE</c> builds, the path points to the hardened <c>ProgramData</c> vault, where installed
        /// and portable versions of Servy place the service executables; the base directory is probed first
        /// only when a test sets <see cref="TestAllowBaseDirectoryProbe"/>.
        /// </remarks>
        /// <returns>The full file path to <c>Servy.Service.CLI.exe</c>.</returns>
        public static string GetServyCLIServicePath() => ResolveExe(ServyServiceCLIFileName);

        /// <summary>
        /// Gets the absolute path to the Servy UI service executable.
        /// </summary>
        /// <remarks>
        /// In <c>DEBUG</c> builds, the path points to the executable located in the application’s base directory.
        /// In <c>RELEASE</c> builds, the path points to the hardened <c>ProgramData</c> vault, where installed
        /// and portable versions of Servy place the service executables; the base directory is probed first
        /// only when a test sets <see cref="TestAllowBaseDirectoryProbe"/>.
        /// </remarks>
        /// <returns>The full file path to <c>Servy.Service.exe</c>.</returns>
        public static string GetServyUIServicePath() => ResolveExe(ServyServiceUIFileName);

        /// <summary>
        /// Gets the absolute path to the Servy Restarter executable.
        /// </summary>
        /// <remarks>
        /// In <c>DEBUG</c> builds, the path points to the executable located in the application’s base directory.
        /// In <c>RELEASE</c> builds, the path points to the hardened <c>ProgramData</c> vault, where installed
        /// and portable versions of Servy place the service executables; the base directory is probed first
        /// only when a test sets <see cref="TestAllowBaseDirectoryProbe"/>.
        /// </remarks>
        /// <returns>The full file path to <c>Servy.Restarter.exe</c>.</returns>
        public static string GetServyRestarterPath() => ResolveExe(ServyRestarterFileName);

        /// <summary>
        /// Converts a size in megabytes (MB) to bytes.
        /// </summary>
        /// <param name="megabytes">The size in megabytes.</param>
        /// <returns>The size in bytes.</returns>
        public static long ToBytes(int megabytes) => (long)megabytes * BytesInMegabyte;

        #endregion

        #region Private Helpers

        /// <summary>
        /// Test-only switch that lets <c>RELEASE</c> builds resolve the Servy service and restarter
        /// executables from the application's base directory when a file of that name exists there, so tests
        /// can run against binaries extracted next to the test assembly.
        /// <see langword="false"/> (the default) means only the hardened <c>ProgramData</c> vault is used.
        /// Not reachable from any settings file, environment variable or command-line option.
        /// </summary>
        /// <remarks>
        /// A file next to <c>servy-cli.exe</c> or <c>Servy.exe</c> must never win over the vault copy in
        /// production: that folder may be writable by a non-admin user, and the resolved path becomes the
        /// binPath of a LocalSystem service (#7528).
        /// <c>DEBUG</c> builds always use the base directory and ignore this switch.
        /// </remarks>
        internal static bool TestAllowBaseDirectoryProbe { get; set; }

        /// <summary>
        /// Resolves the absolute path for an executable based on the current environment and build configuration.
        /// </summary>
        /// <param name="fileName">The base name of the executable (without the .exe extension).</param>
        /// <returns>The fully qualified path to the executable; callers must verify with File.Exists.</returns>
        /// <remarks>
        /// In <c>DEBUG</c> mode, this resolves to the application's base directory (the build output folder),
        /// where the required executables are copied during the build. In <c>RELEASE</c> mode, it resolves to the hardened
        /// <c>ProgramData</c> vault, where installed and portable versions of Servy place the service executables;
        /// the application's base directory is checked first only when a test sets <see cref="TestAllowBaseDirectoryProbe"/>.
        /// </remarks>
        private static string ResolveExe(string fileName)
        {
            string exeName = $"{fileName}.exe";

#if DEBUG
            // Development
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exeName);
#else
            // 1. Check local directory first, only when a test enables it (#7528): in production a planted
            // file next to servy-cli.exe or Servy.exe must never win over the vault copy.
            if (TestAllowBaseDirectoryProbe)
            {
                string localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exeName);
                if (File.Exists(localPath))
                {
                    return localPath;
                }
            }

            // 2. Fallback to the hardened vault (Production Service mode)
            // Installed and portable versions of Servy place the service executables in the vault %ProgramData%\Servy.
            return Path.Combine(ProgramDataPath, exeName);
#endif
        }

        /// <summary>
        /// Traverses up the directory hierarchy from the specified starting point to locate the
        /// repository root, identified by the presence of the <c>Servy.sln</c> file.
        /// </summary>
        /// <param name="startDir">The directory path where the upward search begins.</param>
        /// <returns>The full filesystem path to the directory containing the Servy solution file.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the root of the drive is reached without finding <c>Servy.sln</c> in any ancestor directory.
        /// </exception>
        /// <remarks>
        /// Primarily used by the DEBUG-only <c>RepoRoot</c> field and by unit tests
        /// (which run in all build configurations) to resolve solution-relative paths.
        /// </remarks>
        public static string FindRepoRoot(string startDir)
        {
            var dir = new DirectoryInfo(startDir);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Servy.sln")))
                dir = dir.Parent;

            return dir?.FullName
                ?? throw new InvalidOperationException("Servy.sln not found in any ancestor directory.");
        }

        #endregion
    }
}
