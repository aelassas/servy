using Servy.CLI.Helpers;
using Servy.CLI.Models;
using Servy.CLI.Resources;
using Servy.CLI.Validation;
using Servy.Core.Config;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Core.Services;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Command to install a Windows service with the specified options.
    /// </summary>
    public class InstallServiceCommand : BaseCommand
    {
        private readonly IServiceManager _serviceManager;
        private readonly IServiceInstallValidator _validator;

        /// <summary>
        /// Initializes a new instance of the <see cref="InstallServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceManager">Service manager to perform service operations.</param>
        /// <param name="validator">Validator for installation options.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceManager"/> or <paramref name="validator"/> is <c>null</c>.
        /// </exception>
        public InstallServiceCommand(IServiceManager serviceManager, IServiceInstallValidator validator)
        {
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        }

        /// <summary>
        /// Executes the installation of the service with the given options.
        /// </summary>
        /// <param name="opts">Installation options.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        public async Task<CommandResult> ExecuteAsync(Options.InstallServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_InstallServiceAction, opts.ServiceName);
            var suggestion = Strings.Msg_InstallServiceSuggestion;

            return await ExecuteWithHandlingAsync("install", action, suggestion, async () =>
            {
                // Install cannot go through ExecuteServiceOperationAsync (the service does not exist yet),
                // so it performs the elevation pre-flight check itself; this is the only check inside the command (Program.cs also checks before the bootstrap).
                if (!BypassElevationCheck)
                {
                    SecurityHelper.EnsureAdministrator();
                }

                // SECURITY: Read sensitive values from environment variables first,
                // falling back to command line options to prevent credential leakage.
                opts.Password = GetSecureValue(opts.Password, AppConfig.PasswordEnvVarName);
                opts.ProcessParameters = GetSecureValue(opts.ProcessParameters, AppConfig.ProcessParametersEnvVarName);
                opts.EnvironmentVariables = GetSecureValue(opts.EnvironmentVariables, AppConfig.EnvironmentVariablesEnvVarName);
                opts.FailureProgramParameters = GetSecureValue(opts.FailureProgramParameters, AppConfig.FailureProgramParametersEnvVarName);
                opts.PreLaunchParameters = GetSecureValue(opts.PreLaunchParameters, AppConfig.PreLaunchParametersEnvVarName);
                opts.PreLaunchEnvironmentVariables = GetSecureValue(opts.PreLaunchEnvironmentVariables, AppConfig.PreLaunchEnvironmentVariablesEnvVarName);
                opts.PostLaunchParameters = GetSecureValue(opts.PostLaunchParameters, AppConfig.PostLaunchParametersEnvVarName);
                opts.PreStopParameters = GetSecureValue(opts.PreStopParameters, AppConfig.PreStopParametersEnvVarName);
                opts.PostStopParameters = GetSecureValue(opts.PostStopParameters, AppConfig.PostStopParametersEnvVarName);
                opts.HeartbeatUrl = GetSecureValue(opts.HeartbeatUrl, AppConfig.HeartbeatUrlEnvVarName);

                // Validate options
                var validation = _validator.Validate(opts);
                if (!validation.IsSuccess)
                    return validation;

                // Ensure wrapper executable exists
                var wrapperExePath = AppConfig.GetServyCLIServicePath();

                if (!File.Exists(wrapperExePath))
                    return CommandResult.Fail(string.Format(Strings.Msg_WrapperNotFound, wrapperExePath));

                // Parse enums safely with defaults
                var startupType = ConfigParser.ParseEnum(opts.ServiceStartType, AppConfig.DefaultStartupType);
                var preservedStartupType = ConfigParser.ParseEnum(opts.PreservedStartupType, AppConfig.DefaultPreservedStartupType);
                var processPriority = ConfigParser.ParseEnum(opts.ProcessPriority, AppConfig.DefaultProcessPriority);
                var dateRotationType = ConfigParser.ParseEnum(opts.DateRotationType, AppConfig.DefaultDateRotationType);
                var recoveryAction = ConfigParser.ParseEnum(opts.RecoveryAction, AppConfig.DefaultRecoveryAction);

                // Parse numeric options
                long rotationSizeBytes = AppConfig.ToBytes(ConfigParser.ParseInt(opts.RotationSize, AppConfig.DefaultRotationSizeMB));
                int heartbeatInterval = ConfigParser.ParseInt(opts.HeartbeatInterval, AppConfig.DefaultHeartbeatInterval);
                int maxFailedChecks = ConfigParser.ParseInt(opts.MaxFailedChecks, AppConfig.DefaultMaxFailedChecks);
                int maxRestartAttempts = ConfigParser.ParseInt(opts.MaxRestartAttempts, AppConfig.DefaultMaxRestartAttempts);
                int heartbeatUrlTimeout = ConfigParser.ParseInt(opts.HeartbeatUrlTimeoutSeconds, AppConfig.DefaultHeartbeatUrlTimeoutSeconds);
                int preLaunchTimeout = ConfigParser.ParseInt(opts.PreLaunchTimeout, AppConfig.DefaultPreLaunchTimeoutSeconds);
                int preLaunchRetryAttempts = ConfigParser.ParseInt(opts.PreLaunchRetryAttempts, AppConfig.DefaultPreLaunchRetryAttempts);
                int maxRotations = ConfigParser.ParseInt(opts.MaxRotations, AppConfig.DefaultMaxRotations);
                int startTimeout = ConfigParser.ParseInt(opts.StartTimeout, AppConfig.DefaultStartTimeout);
                int stopTimeout = ConfigParser.ParseInt(opts.StopTimeout, AppConfig.DefaultStopTimeout);
                int preStopTimeout = ConfigParser.ParseInt(opts.PreStopTimeout, AppConfig.DefaultPreStopTimeoutSeconds);

                var options = new InstallServiceOptions
                {
                    ServiceName = opts.ServiceName,
                    Description = opts.ServiceDescription ?? string.Empty,
                    WrapperExePath = wrapperExePath,
                    RealExePath = opts.ProcessPath ?? string.Empty,
                    StartupDirectory = opts.StartupDirectory ?? string.Empty,
                    RealArgs = opts.ProcessParameters ?? string.Empty,
                    StartType = startupType,

                    // Preserve service state across system reboots (#8384)
                    PreserveServiceState = opts.PreserveServiceState,
                    PreservedStartupType = preservedStartupType,

                    ProcessPriority = processPriority,
                    CpuAffinity = opts.CpuAffinity,
                    EnableConsoleUI = opts.EnableConsoleUI,
                    StdoutPath = opts.StdoutPath,
                    StderrPath = opts.StderrPath,
                    EnableSizeRotation = opts.EnableRotation || opts.EnableSizeRotation,
                    RotationSizeInBytes = rotationSizeBytes,
                    UseLocalTimeForRotation = opts.UseLocalTimeForRotation,
                    EnableHealthMonitoring = opts.EnableHealthMonitoring,
                    HeartbeatInterval = heartbeatInterval,
                    MaxFailedChecks = maxFailedChecks,
                    RecoveryAction = recoveryAction,
                    RecoveryOnCleanExit = opts.RecoveryOnCleanExit,
                    MaxRestartAttempts = maxRestartAttempts,
                    HeartbeatUrl = opts.HeartbeatUrl,
                    HeartbeatUrlTimeoutSeconds = heartbeatUrlTimeout,
                    EnableHeartbeatUrlFlags = opts.EnableHeartbeatUrlFlags,
                    EnvironmentVariables = opts.EnvironmentVariables,
                    AllowOverriddenRuntimeVars = opts.AllowOverriddenRuntimeVars,
                    ServiceDependencies = opts.ServiceDependencies,

                    Username = opts.User?.Trim(),
                    Password = opts.Password,

                    // Pre-Launch
                    PreLaunchExePath = opts.PreLaunchPath,
                    PreLaunchStartupDirectory = opts.PreLaunchStartupDir,
                    PreLaunchArgs = opts.PreLaunchParameters,
                    PreLaunchEnvironmentVariables = opts.PreLaunchEnvironmentVariables,
                    PreLaunchStdoutPath = opts.PreLaunchStdoutPath,
                    PreLaunchStderrPath = opts.PreLaunchStderrPath,
                    PreLaunchTimeout = preLaunchTimeout,
                    PreLaunchRetryAttempts = preLaunchRetryAttempts,
                    PreLaunchIgnoreFailure = opts.PreLaunchIgnoreFailure,

                    // Failure program
                    FailureProgramPath = opts.FailureProgramPath,
                    FailureProgramStartupDirectory = opts.FailureProgramStartupDir,
                    FailureProgramExecutableArgs = opts.FailureProgramParameters,

                    // Post-Launch
                    PostLaunchExePath = opts.PostLaunchPath,
                    PostLaunchStartupDirectory = opts.PostLaunchStartupDir,
                    PostLaunchArgs = opts.PostLaunchParameters,

                    // Debug Logs
                    EnableDebugLogs = opts.EnableDebugLogs,

                    // Display name
                    DisplayName = opts.ServiceDisplayName,

                    // Max Rotations
                    MaxRotations = maxRotations,

                    // Date rotation
                    EnableDateRotation = opts.EnableDateRotation,
                    DateRotationType = dateRotationType,

                    // Start/Stop timeouts
                    StartTimeout = startTimeout,
                    StopTimeout = stopTimeout,

                    // Pre-Stop
                    PreStopExePath = opts.PreStopPath,
                    PreStopStartupDirectory = opts.PreStopStartupDir,
                    PreStopArgs = opts.PreStopParameters,
                    PreStopTimeout = preStopTimeout,
                    PreStopLogAsError = opts.PreStopLogAsError,

                    // Post-Stop
                    PostStopExePath = opts.PostStopPath,
                    PostStopStartupDirectory = opts.PostStopStartupDir,
                    PostStopArgs = opts.PostStopParameters
                };

                // Call the service manager install method
                var res = await _serviceManager.InstallServiceAsync(options, cancellationToken: cancellationToken);

                if (res.IsSuccess)
                {
                    // Use a localized string that includes the service name for clarity
                    var successMsg = string.Format(Strings.Msg_InstallSuccess, opts.ServiceName);

                    Logger.Info(successMsg);
                    return CommandResult.Ok(successMsg);
                }
                else
                {
                    var reason = string.IsNullOrWhiteSpace(res.ErrorMessage) ? Strings.Msg_UnknownError : res.ErrorMessage;
                    Logger.Error($"install: failed to install service '{opts.ServiceName}': {reason}");
                    return res.ToFailure();
                }
            });
        }

        /// <summary>
        /// Helper method to securely resolve sensitive fields by prioritizing environment variables over CLI options.
        /// </summary>
        /// <param name="optionValue">The explicit option value passed via the command-line interface.</param>
        /// <param name="envVarName">The name of the environment variable to inspect for an override value.</param>
        /// <returns>
        /// The non-whitespace environment variable value if set; otherwise, falls back to <paramref name="optionValue"/>.
        /// </returns>
        private static string GetSecureValue(string optionValue, string envVarName)
        {
            var envValue = Environment.GetEnvironmentVariable(envVarName);

            if (envValue == null)
                return optionValue;

            // Set but blank: warn and fall back to the command line rather than silently
            // installing an empty password or parameter string.
            if (string.IsNullOrWhiteSpace(envValue))
            {
                Logger.Warn($"Environment variable '{envVarName}' contains only whitespace and will be ignored.");
                return optionValue;
            }

            if (!string.IsNullOrEmpty(optionValue) && !string.Equals(envValue, optionValue, StringComparison.Ordinal))
            {
                Logger.Warn($"Environment variable '{envVarName}' is overriding the explicitly provided command-line option.");
            }

            Logger.Info($"Using value from environment variable '{envVarName}'.");
            return envValue;
        }
    }
}
