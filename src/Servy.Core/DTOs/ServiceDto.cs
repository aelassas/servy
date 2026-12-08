using Newtonsoft.Json;
using System.Xml.Serialization;
using Servy.Core.Config;
using Servy.Core.Resources;

namespace Servy.Core.DTOs
{
    /// <summary>
    /// Data Transfer Object for persisting a Windows service configuration in SQLite.
    /// </summary>
    public class ServiceDto : ICloneable
    {
        #region Properties

        /// <summary>
        /// Primary key of the service record.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER PRIMARY KEY AUTOINCREMENT")] // Typically excluded from dynamic inserts, but good for completeness
        public int? Id { get; set; }

        /// <summary>
        /// Child Process PID.
        /// </summary>
        /// <remarks>
        /// This is runtime state, not configuration. The wrapper reports it through the Servy host service
        /// (<see cref="NamedPipes.INamedPipesService.UpdateRuntimeState"/>), which writes it to <c>Servy.db</c> on the
        /// wrapper's behalf, so a service log-on account never needs any access to the database.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER")]
        public int? Pid { get; set; }

        /// <summary>
        /// The unique name of the service.
        /// </summary>
        [SqlColumn("TEXT NOT NULL")]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// The <b>Display Name</b> of the service, shown in the Windows Services management console (<c>services.msc</c>).
        /// </summary>
        /// <remarks>
        /// This name is human-readable, often includes prefixes for grouping, and can be changed
        /// after the service has been installed.
        /// </remarks>
        [SqlColumn("TEXT")]
        public string? DisplayName { get; set; }

        /// <summary>
        /// Optional description of the service.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? Description { get; set; }

        /// <summary>
        /// Whether at least one of this service's sensitive fields failed to decrypt when the row was read.
        /// </summary>
        /// <remarks>
        /// Set by the repository's read path, which also prefixes <see cref="Description"/> with a
        /// <see cref="Security.DecryptionFailureMarker"/> so the service can still be shown. It carries no
        /// <see cref="SqlColumnAttribute"/>, so it is never a column and never round-trips through
        /// <c>Servy.db</c>, an export or an import: it describes one read, not the configuration.
        /// <see cref="Security.DecryptionFailureMarker.HasDecryptionFailure(ServiceDto)"/> reads this instead
        /// of the description text, so a row whose stored description already starts with a marker - the shape
        /// a Servy v9.5 save left behind (#5186) - stays savable when its secrets do decrypt, and so does a
        /// description a user happens to type in that form.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        public bool DecryptionFailed { get; set; }

        /// <summary>
        /// Whether the decryption failure this read reported was a policy refusal of the pre-v2 encryption of an older
        /// Servy version, rather than a field that does not decrypt with the current key.
        /// </summary>
        /// <remarks>
        /// Set by the repository's read path together with <see cref="DecryptionFailed"/>, and only when a sensitive field
        /// was refused because <see cref="AppConfig.AllowLegacyV1Decryption"/> is <see langword="false"/>. The key
        /// is not involved in that case and the fields that were not decrypted are left as stored, so a refusal reports the upgrade route instead of
        /// naming <c>aes_key.dat</c>. Like <see cref="DecryptionFailed"/> it describes one read, not the configuration: it
        /// is never a column and never round-trips through <c>Servy.db</c>, an export or an import.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        public bool LegacyEncryptionBlocked { get; set; }

        /// <summary>
        /// Path to the executable of the service.
        /// </summary>
        [ServicePath("executable path", isFile: true, required: true, errorResourceKey: nameof(Strings.Msg_InvalidPath))]
        [SqlColumn("TEXT NOT NULL")]
        public string ExecutablePath { get; set; } = string.Empty;

        /// <summary>
        /// Optional startup directory for the service executable.
        /// </summary>
        [ServicePath("startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? StartupDirectory { get; set; }

        /// <summary>
        /// Optional parameters to pass to the service executable.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? Parameters { get; set; }

        /// <summary>
        /// Startup type of the service (stored as int, represents <see cref="Servy.Core.Enums.ServiceStartType"/>).
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? StartupType { get; set; }

        /// <summary>
        /// Whether the service's Windows Startup Type follows its explicit Start, Restart and Stop actions through Servy
        /// (the automatic type in <see cref="PreservedStartupType"/> while it runs, Manual while it is stopped), so that
        /// it comes back after a reboot in the state it was last left in through Servy (#8384).
        /// Stored as <c>INTEGER NOT NULL DEFAULT 0</c>; <c>null</c> means <see cref="AppConfig.DefaultPreserveServiceState"/>.
        /// </summary>
        [SqlColumn("INTEGER NOT NULL DEFAULT 0")]
        public bool? PreserveServiceState { get; set; }

        /// <summary>
        /// The automatic startup type a Start or Restart through Servy applies while <see cref="PreserveServiceState"/> is on
        /// (stored as int, represents <see cref="Servy.Core.Enums.ServiceStartType.Automatic"/> or
        /// <see cref="Servy.Core.Enums.ServiceStartType.AutomaticDelayedStart"/>). <c>null</c> means
        /// <see cref="AppConfig.DefaultPreservedStartupType"/>; any other value is normalized to it on load and import.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? PreservedStartupType { get; set; }

        /// <summary>
        /// Process priority of the service (stored as int, represents <see cref="Servy.Core.Enums.ProcessPriority"/>).
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? Priority { get; set; }

        /// <summary>
        /// Logical CPUs the process may run on (e.g., '0-3,8' or '0xFF00').
        /// </summary>
        [SqlColumn("TEXT")]
        public string? CpuAffinity { get; set; }

        /// <summary>
        /// Timeout in seconds to wait for the process to start successfully before considering the startup as failed.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? StartTimeout { get; set; }

        /// <summary>
        /// Timeout in seconds to wait for the process to exit.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? StopTimeout { get; set; }

        /// <summary>
        /// Whether to enable the console user interface for the service.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableConsoleUI { get; set; }

        /// <summary>
        /// Optional path for the standard output log.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? StdoutPath { get; set; }

        /// <summary>
        /// Optional path for the standard error log.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? StderrPath { get; set; }

        /// <summary>
        /// Whether size-based log rotation is enabled.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableSizeRotation { get; set; }

        /// <summary>
        /// Maximum size of the log file in Megabytes (MB) before rotation.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? RotationSize { get; set; }

        /// <summary>
        /// Whether date-based log rotation is enabled.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableDateRotation { get; set; }

        /// <summary>
        /// Date rotation type (stored as int, represents <see cref="Servy.Core.Enums.DateRotationType"/>).
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? DateRotationType { get; set; }

        /// <summary>
        /// Maximum number of rotated log files to keep.
        /// Set to 0 for unlimited.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? MaxRotations { get; set; }

        /// <summary>
        /// Whether to use local system time for log rotation.
        /// </summary>
        /// <remarks>
        /// <para>Default is <c>false</c> (UTC).</para>
        /// <para>Set to <c>true</c> to rotate logs based on the server's local time (e.g., exactly at local midnight).
        /// This is often preferred for manual log inspection but can be affected by Daylight Saving Time transitions.</para>
        /// <para>Set to <c>false</c> to use Coordinated Universal Time (UTC).
        /// This ensures a consistent, 24-hour rotation interval regardless of time zone or DST changes.</para>
        /// </remarks>
        [SqlColumn("INTEGER")]
        public bool? UseLocalTimeForRotation { get; set; }

        /// <summary>
        /// Whether debug logs are enabled.
        /// When enabled, environment variables and process parameters are recorded in the local
        /// log file at <c>%ProgramData%\Servy\logs\services\&lt;ServiceName&gt;\Servy.Service.log</c>. Sensitive data is
        /// never written to the Windows Event Log; the CLI <c>show</c> command and <c>Show-ServyService</c> mask it
        /// unless <c>--decrypt</c> / <c>-Decrypt</c> is passed.
        /// Not recommended for production environments, as the local log file may contain
        /// sensitive information.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableDebugLogs { get; set; }

        /// <summary>
        /// Whether health monitoring is enabled.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableHealthMonitoring { get; set; }

        /// <summary>
        /// Heartbeat interval in seconds for health monitoring.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? HeartbeatInterval { get; set; }

        /// <summary>
        /// Maximum number of consecutive failed health checks before triggering recovery.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? MaxFailedChecks { get; set; }

        /// <summary>
        /// Recovery action for the service (stored as int, represents <see cref="Servy.Core.Enums.RecoveryAction"/>).
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? RecoveryAction { get; set; }

        /// <summary>
        /// Whether to run recovery action even if the process exits successfully.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? RecoveryOnCleanExit { get; set; }

        /// <summary>
        /// Maximum number of restart attempts if the service fails.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? MaxRestartAttempts { get; set; }

        /// <summary>
        /// Absolute URL used to send out-of-band diagnostic heartbeat pings (e.g., dead man's switch platforms like healthchecks.io).
        /// While the process is healthy, Servy periodically hits this endpoint to prove host and agent vitality.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? HeartbeatUrl { get; set; }

        /// <summary>
        /// Maximum time in seconds allowed for the heartbeat URL request to complete before it is cancelled.
        /// Value must be between <see cref="AppConfig.MinHeartbeatUrlTimeoutSeconds"/> and <see cref="AppConfig.MaxHeartbeatUrlTimeoutSeconds"/>;
        /// values outside that range are rejected by <see cref="Servy.Core.Validation.IServiceValidationRules"/> at install time.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? HeartbeatUrlTimeoutSeconds { get; set; }

        /// <summary>
        /// Indicates whether start/fail status suffixes are appended to the heartbeat URL.
        /// When true, Servy appends <see cref="AppConfig.HeartbeatUrlStartFlag"/> on startup and <see cref="AppConfig.HeartbeatUrlFailFlag"/> on failure.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? EnableHeartbeatUrlFlags { get; set; }

        /// <summary>
        /// Path to the process to run on failure.
        /// </summary>
        [ServicePath("failure program executable path", isFile: true, errorResourceKey: nameof(Strings.Msg_InvalidFailureProgramPath))]
        [SqlColumn("TEXT")]
        public string? FailureProgramPath { get; set; }

        /// <summary>
        /// Working directory for the failure program.
        /// </summary>
        [ServicePath("failure program startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidFailureProgramStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? FailureProgramStartupDirectory { get; set; }

        /// <summary>
        /// Command-line parameters for the failure program.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? FailureProgramParameters { get; set; }

        /// <summary>
        /// Optional environment variables for the service, in key=value format separated by semicolons.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? EnvironmentVariables { get; set; }

        /// <summary>
        /// Whether to allow overriding of protected runtime variables (e.g., <c>JAVA_HOME</c>, <c>JAVA_OPTS</c>, <c>CATALINA_OPTS</c>) by the service's environment variables.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? AllowOverriddenRuntimeVars { get; set; }

        /// <summary>
        /// Optional names of dependent services, separated by semicolons.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? ServiceDependencies { get; set; }

        /// <summary>
        /// Whether to run the service as LocalSystem account.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER")]
        public bool? RunAsLocalSystem { get; set; }

        /// <summary>
        /// Optional user account name to run the service under.
        /// </summary>
        /// <remarks>
        /// Exported only for a passwordless account (see <see cref="ShouldSerializeUserAccount"/>); on import,
        /// an account that is not passwordless is discarded and the imported record carries LocalSystem. A CLI or
        /// Manager import over a service that already exists then keeps its stored account if that account has a
        /// password (ServiceRepository.ApplyRuntimeState).
        /// </remarks>
        [SqlColumn("TEXT")]
        public string? UserAccount { get; set; }

        /// <summary>
        /// Optional password for the user account (stored encrypted in the database).
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("TEXT")]
        public string? Password { get; set; }

        /// <summary>
        /// Optional path to an executable that runs before the service starts.
        /// </summary>
        [ServicePath("pre-launch executable path", isFile: true, errorResourceKey: nameof(Strings.Msg_InvalidPreLaunchPath))]
        [SqlColumn("TEXT")]
        public string? PreLaunchExecutablePath { get; set; }

        /// <summary>
        /// Optional startup directory for the pre-launch executable.
        /// </summary>
        [ServicePath("pre-launch startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidPreLaunchStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? PreLaunchStartupDirectory { get; set; }

        /// <summary>
        /// Optional parameters for the pre-launch executable.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PreLaunchParameters { get; set; }

        /// <summary>
        /// Optional environment variables for the pre-launch executable, in key=value format.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PreLaunchEnvironmentVariables { get; set; }

        /// <summary>
        /// Optional path for the pre-launch executable's standard output log.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PreLaunchStdoutPath { get; set; }

        /// <summary>
        /// Optional path for the pre-launch executable's standard error log.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PreLaunchStderrPath { get; set; }

        /// <summary>
        /// Maximum time in seconds to wait for the pre-launch executable to complete.
        /// </summary>
        /// <value>
        /// The default is synchronous execution. Set to 0 to execute the pre-launch hook
        /// asynchronously (fire-and-forget), which disables stdout/stderr redirection
        /// and retry support for the hook.
        /// </value>
        [SqlColumn("INTEGER")]
        public int? PreLaunchTimeoutSeconds { get; set; }

        /// <summary>
        /// Maximum number of retry attempts for the pre-launch executable.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? PreLaunchRetryAttempts { get; set; }

        /// <summary>
        /// Whether to ignore failure of the pre-launch executable.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? PreLaunchIgnoreFailure { get; set; }

        /// <summary>
        /// Optional path to an executable that runs after the service starts.
        /// </summary>
        /// <remarks>
        /// Post-launch hooks always run asynchronously and do not support supervisor features
        /// (stdout capture, timeouts, or retries).
        /// </remarks>
        [ServicePath("post-launch executable path", isFile: true, errorResourceKey: nameof(Strings.Msg_InvalidPostLaunchPath))]
        [SqlColumn("TEXT")]
        public string? PostLaunchExecutablePath { get; set; }

        /// <summary>
        /// Optional startup directory for the post-launch executable.
        /// </summary>
        [ServicePath("post-launch startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidPostLaunchStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? PostLaunchStartupDirectory { get; set; }

        /// <summary>
        /// Optional parameters for the post-launch executable.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PostLaunchParameters { get; set; }

        /// <summary>
        /// Previous Timeout in seconds to wait for the process to exit.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER")]
        public int? PreviousStopTimeout { get; set; }

        /// <summary>
        /// Absolute file path where standard output is currently being redirected; null if not redirected or not running.
        /// </summary>
        /// <remarks>
        /// This is runtime state, not configuration. The wrapper reports it through the Servy host service
        /// (<see cref="NamedPipes.INamedPipesService.UpdateRuntimeState"/>), which writes it to <c>Servy.db</c> on the
        /// wrapper's behalf, so a service log-on account never needs any access to the database.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("TEXT")]
        public string? ActiveStdoutPath { get; set; }

        /// <summary>
        /// Absolute file path where standard error output is currently being redirected; null if not redirected or not running.
        /// </summary>
        /// <remarks>
        /// This is runtime state, not configuration. The wrapper reports it through the Servy host service
        /// (<see cref="NamedPipes.INamedPipesService.UpdateRuntimeState"/>), which writes it to <c>Servy.db</c> on the
        /// wrapper's behalf, so a service log-on account never needs any access to the database.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("TEXT")]
        public string? ActiveStderrPath { get; set; }

        /// <summary>
        /// The number of restart attempts the wrapper has recorded for the service, counted against <see cref="MaxRestartAttempts"/>.
        /// </summary>
        /// <remarks>
        /// Runtime state, read and written only through the Servy host service
        /// (<see cref="NamedPipes.INamedPipesService.GetRestartAttemptsAsync"/> and
        /// <see cref="NamedPipes.INamedPipesService.UpdateRestartAttemptsAsync"/>). It replaces the per-service counter
        /// files earlier versions kept in <c>%ProgramData%\Servy\recovery</c>.
        /// </remarks>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER")]
        public int? RestartAttempts { get; set; }

        /// <summary>
        /// The UTC time, in ticks, at which <see cref="RestartAttempts"/> was last written; <see langword="null"/> when it
        /// never was.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        [SqlColumn("INTEGER")]
        public long? RestartAttemptsUpdatedAtTicks { get; set; }

        /// <summary>
        /// Optional path to an executable that runs before the service stops.
        /// </summary>
        [ServicePath("pre-stop executable path", isFile: true, errorResourceKey: nameof(Strings.Msg_InvalidPreStopPath))]
        [SqlColumn("TEXT")]
        public string? PreStopExecutablePath { get; set; }

        /// <summary>
        /// Optional startup directory for the pre-stop executable.
        /// </summary>
        [ServicePath("pre-stop startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidPreStopStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? PreStopStartupDirectory { get; set; }

        /// <summary>
        /// Optional parameters for the pre-stop executable.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PreStopParameters { get; set; }

        /// <summary>
        /// Maximum time in seconds to wait for the pre-stop executable to complete.
        /// </summary>
        [SqlColumn("INTEGER")]
        public int? PreStopTimeoutSeconds { get; set; }

        /// <summary>
        /// Whether to log pre-stop failure as error.
        /// </summary>
        [SqlColumn("INTEGER")]
        public bool? PreStopLogAsError { get; set; }

        /// <summary>
        /// Optional path to an executable that runs after the service stops.
        /// </summary>
        [ServicePath("post-stop executable path", isFile: true, errorResourceKey: nameof(Strings.Msg_InvalidPostStopPath))]
        [SqlColumn("TEXT")]
        public string? PostStopExecutablePath { get; set; }

        /// <summary>
        /// Optional startup directory for the post-stop executable.
        /// </summary>
        [ServicePath("post-stop startup directory", isFile: false, errorResourceKey: nameof(Strings.Msg_InvalidPostStopStartupDirectory))]
        [SqlColumn("TEXT")]
        public string? PostStopStartupDirectory { get; set; }

        /// <summary>
        /// Optional parameters for the post-stop executable.
        /// </summary>
        [SqlColumn("TEXT")]
        public string? PostStopParameters { get; set; }

        #endregion

        #region ICloneable Implementation

        /// <summary>
        /// Creates a shallow copy of the current <see cref="ServiceDto"/>.
        /// </summary>
        /// <returns>A new <see cref="ServiceDto"/> object with copied property values.</returns>
        /// <remarks>
        /// <para>
        /// This method uses <c>MemberwiseClone</c> to perform a bitwise copy of the object's fields.
        /// For value types and strings, this effectively creates a copy of the data.
        /// </para>
        /// <para>
        /// <b>Note:</b> If this DTO is expanded to include mutable reference types (like Lists or Classes),
        /// those objects will not be deeply cloned; the reference itself will be copied, leading
        /// to shared state between the original and the clone.
        /// </para>
        /// </remarks>
        public object Clone() => MemberwiseClone();

        #endregion

        #region ShouldSerialize Methods

        // Conditional-serialization hooks, one per optional property, honoured by both the JSON
        // and the XML serializer. Two rules apply, chosen per property type:
        //   - string properties are omitted when null, empty or whitespace-only;
        //   - nullable value types are omitted only when they have no value, so an assigned
        //     value is always written, including false and 0.
        // Name and ExecutablePath are required and deliberately have no hook, so they are
        // always emitted.

        public bool ShouldSerializeDisplayName() => !string.IsNullOrWhiteSpace(DisplayName);
        public bool ShouldSerializeDescription() => !string.IsNullOrWhiteSpace(Description);
        public bool ShouldSerializeStartupDirectory() => !string.IsNullOrWhiteSpace(StartupDirectory);
        public bool ShouldSerializeParameters() => !string.IsNullOrWhiteSpace(Parameters);
        public bool ShouldSerializeStartupType() => StartupType.HasValue;
        public bool ShouldSerializePreserveServiceState() => PreserveServiceState.HasValue;
        public bool ShouldSerializePreservedStartupType() => PreservedStartupType.HasValue;
        public bool ShouldSerializePriority() => Priority.HasValue;
        public bool ShouldSerializeCpuAffinity() => !string.IsNullOrWhiteSpace(CpuAffinity);
        public bool ShouldSerializeStartTimeout() => StartTimeout.HasValue;
        public bool ShouldSerializeStopTimeout() => StopTimeout.HasValue;
        public bool ShouldSerializeEnableConsoleUI() => EnableConsoleUI.HasValue;
        public bool ShouldSerializeStdoutPath() => !string.IsNullOrWhiteSpace(StdoutPath);
        public bool ShouldSerializeStderrPath() => !string.IsNullOrWhiteSpace(StderrPath);
        public bool ShouldSerializeEnableSizeRotation() => EnableSizeRotation.HasValue;
        public bool ShouldSerializeRotationSize() => RotationSize.HasValue;
        public bool ShouldSerializeEnableDateRotation() => EnableDateRotation.HasValue;
        public bool ShouldSerializeDateRotationType() => DateRotationType.HasValue;
        public bool ShouldSerializeMaxRotations() => MaxRotations.HasValue;
        public bool ShouldSerializeUseLocalTimeForRotation() => UseLocalTimeForRotation.HasValue;
        public bool ShouldSerializeEnableDebugLogs() => EnableDebugLogs.HasValue;
        public bool ShouldSerializeEnableHealthMonitoring() => EnableHealthMonitoring.HasValue;
        public bool ShouldSerializeHeartbeatInterval() => HeartbeatInterval.HasValue;
        public bool ShouldSerializeMaxFailedChecks() => MaxFailedChecks.HasValue;
        public bool ShouldSerializeRecoveryAction() => RecoveryAction.HasValue;
        public bool ShouldSerializeRecoveryOnCleanExit() => RecoveryOnCleanExit.HasValue;
        public bool ShouldSerializeMaxRestartAttempts() => MaxRestartAttempts.HasValue;
        public bool ShouldSerializeHeartbeatUrl() => !string.IsNullOrWhiteSpace(HeartbeatUrl);
        public bool ShouldSerializeHeartbeatUrlTimeoutSeconds() => HeartbeatUrlTimeoutSeconds.HasValue;
        public bool ShouldSerializeEnableHeartbeatUrlFlags() => EnableHeartbeatUrlFlags.HasValue;
        public bool ShouldSerializeFailureProgramPath() => !string.IsNullOrWhiteSpace(FailureProgramPath);
        public bool ShouldSerializeFailureProgramStartupDirectory() => !string.IsNullOrWhiteSpace(FailureProgramStartupDirectory);
        public bool ShouldSerializeFailureProgramParameters() => !string.IsNullOrWhiteSpace(FailureProgramParameters);
        public bool ShouldSerializeEnvironmentVariables() => !string.IsNullOrWhiteSpace(EnvironmentVariables);
        public bool ShouldSerializeAllowOverriddenRuntimeVars() => AllowOverriddenRuntimeVars.HasValue;
        public bool ShouldSerializeServiceDependencies() => !string.IsNullOrWhiteSpace(ServiceDependencies);

        /// <summary>
        /// Writes UserAccount only for an account that may be passwordless (see
        /// <see cref="ServiceAccounts.CanBePasswordless"/>: a passwordless account other than LocalSystem, or a
        /// local user account), and only when no password is set and the service does not run as LocalSystem.
        /// A local account is stored with no password only when it was configured with a blank password; the
        /// import on the target machine checks that it can still log on with one. An account with a password
        /// is never written, because the password cannot travel with it.
        /// </summary>
        /// <remarks>
        /// No logon is attempted here: this hook also runs for every named-pipe frame that carries a
        /// <see cref="ServiceDto"/>, and a logon per frame would flood the Security event log.
        /// </remarks>
        /// <returns><c>true</c> when UserAccount is a passwordless account that may be exported; otherwise, <c>false</c>.</returns>
        public bool ShouldSerializeUserAccount() =>
            RunAsLocalSystem != true
            && string.IsNullOrEmpty(Password)
            && ServiceAccounts.CanBePasswordless(UserAccount);
        public bool ShouldSerializePreLaunchExecutablePath() => !string.IsNullOrWhiteSpace(PreLaunchExecutablePath);
        public bool ShouldSerializePreLaunchStartupDirectory() => !string.IsNullOrWhiteSpace(PreLaunchStartupDirectory);
        public bool ShouldSerializePreLaunchParameters() => !string.IsNullOrWhiteSpace(PreLaunchParameters);
        public bool ShouldSerializePreLaunchEnvironmentVariables() => !string.IsNullOrWhiteSpace(PreLaunchEnvironmentVariables);
        public bool ShouldSerializePreLaunchStdoutPath() => !string.IsNullOrWhiteSpace(PreLaunchStdoutPath);
        public bool ShouldSerializePreLaunchStderrPath() => !string.IsNullOrWhiteSpace(PreLaunchStderrPath);
        public bool ShouldSerializePreLaunchTimeoutSeconds() => PreLaunchTimeoutSeconds.HasValue;
        public bool ShouldSerializePreLaunchRetryAttempts() => PreLaunchRetryAttempts.HasValue;
        public bool ShouldSerializePreLaunchIgnoreFailure() => PreLaunchIgnoreFailure.HasValue;
        public bool ShouldSerializePostLaunchExecutablePath() => !string.IsNullOrWhiteSpace(PostLaunchExecutablePath);
        public bool ShouldSerializePostLaunchStartupDirectory() => !string.IsNullOrWhiteSpace(PostLaunchStartupDirectory);
        public bool ShouldSerializePostLaunchParameters() => !string.IsNullOrWhiteSpace(PostLaunchParameters);
        public bool ShouldSerializePreStopExecutablePath() => !string.IsNullOrWhiteSpace(PreStopExecutablePath);
        public bool ShouldSerializePreStopStartupDirectory() => !string.IsNullOrWhiteSpace(PreStopStartupDirectory);
        public bool ShouldSerializePreStopParameters() => !string.IsNullOrWhiteSpace(PreStopParameters);
        public bool ShouldSerializePreStopTimeoutSeconds() => PreStopTimeoutSeconds.HasValue;
        public bool ShouldSerializePreStopLogAsError() => PreStopLogAsError.HasValue;
        public bool ShouldSerializePostStopExecutablePath() => !string.IsNullOrWhiteSpace(PostStopExecutablePath);
        public bool ShouldSerializePostStopStartupDirectory() => !string.IsNullOrWhiteSpace(PostStopStartupDirectory);
        public bool ShouldSerializePostStopParameters() => !string.IsNullOrWhiteSpace(PostStopParameters);

        #endregion
    }
}
