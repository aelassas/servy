using CommandLine;
using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Validation;
using System;
using System.Globalization;
using System.Linq;

namespace Servy.CLI.Validation
{
    /// <summary>
    /// Validates the options of the <c>install</c> and <c>update</c> commands in the CLI environment.
    /// This class bridges CLI-specific options with the shared core validation logic.
    /// </summary>
    public class ServiceInstallValidator : IServiceInstallValidator
    {
        private readonly IServiceValidationRules _serviceValidationRules;

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceInstallValidator"/> class with the specified validation rules.
        /// </summary>
        /// <param name="serviceValidationRules">Shared validation rules for service installation.</param>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="serviceValidationRules"/> is null.</exception>
        public ServiceInstallValidator(IServiceValidationRules serviceValidationRules)
        {
            _serviceValidationRules = serviceValidationRules ?? throw new ArgumentNullException(nameof(serviceValidationRules));
        }

        /// <summary>
        /// Validates the provided <see cref="InstallServiceOptions"/> by mapping them to a domain DTO
        /// and executing centralized validation rules.
        /// </summary>
        /// <param name="opts">The command-line options provided for the install command.</param>
        /// <returns>
        /// A <see cref="CommandResult"/> indicating whether validation passed or detailing the first encountered issue.
        /// </returns>
        public CommandResult Validate(InstallServiceOptions opts)
        {
            if (opts == null) throw new ArgumentNullException(nameof(opts));

            // Map raw CLI strings to a ServiceDto first; any int/enum parse failure
            // short-circuits to CommandResult.Fail before the core validation runs.
            if (!TryMapToDto(opts, opts.ServiceName, opts.ProcessPath, new ServiceDto(), out var dto, out var mappingError))
            {
                Logger.Error($"Service install option mapping failed: {mappingError}");
                return CommandResult.Fail(mappingError);
            }

            return ValidateDto(dto, opts.ServiceName, "install");
        }

        /// <summary>
        /// Merges the given <see cref="UpdateServiceOptions"/> into the stored configuration and validates the result with the
        /// same rules as <see cref="Validate(InstallServiceOptions)"/>.
        /// </summary>
        /// <param name="opts">The command-line options provided for the update command.</param>
        /// <param name="existing">The stored, decrypted configuration of the service. It is not modified.</param>
        /// <param name="merged">When this method returns, contains the merged configuration if it is valid; otherwise, <see langword="null"/>.</param>
        /// <returns>
        /// A <see cref="CommandResult"/> indicating whether validation passed or detailing the first encountered issue.
        /// </returns>
        public CommandResult ValidateUpdate(UpdateServiceOptions opts, ServiceDto existing, out ServiceDto merged)
        {
            if (opts == null) throw new ArgumentNullException(nameof(opts));
            if (existing == null) throw new ArgumentNullException(nameof(existing));

            merged = null;

            // A row written by an older version has nulls for the settings it did not know, so they are filled in before the
            // merge: a boolean that is null in the row would otherwise count as turned off.
            var stored = ServiceDtoHelper.Clone(existing);
            ServiceDtoHelper.HydrateDefaults(stored);

            // The stored name is kept: a name that differs only in casing would make the service manager
            // uninstall the service and install it again under the new casing.
            if (!TryMapToDto(opts, stored.Name, opts.ProcessPath, stored, out var dto, out var mappingError))
            {
                Logger.Error($"Service update option mapping failed: {mappingError}");
                return CommandResult.Fail(mappingError);
            }

            // A numeric or enumerated option given as an empty string is null here and goes back to its default. HydrateDefaults
            // sets that default, except for the preserved type: while the service state is preserved, it takes a missing one from
            // the startup type, which can be the old preserved type, so that default is set first.
            if (opts.PreservedStartupType != null && dto.PreservedStartupType == null)
            {
                dto.PreservedStartupType = (int)AppConfig.DefaultPreservedStartupType;
            }
            ServiceDtoHelper.HydrateDefaults(dto);

            // While the service state is preserved, HydrateDefaults replaces the startup type with the preserved one, so the
            // option would be ignored without a word
            if (dto.PreserveServiceState == true && !string.IsNullOrWhiteSpace(opts.ServiceStartType))
            {
                var startupTypeError = string.Format(Strings.Msg_UpdateStartupTypeWhilePreserved, stored.Name);
                Logger.Warn($"Service update validation failed for '{stored.Name}': {startupTypeError}");
                return CommandResult.Fail(startupTypeError);
            }

            if (dto.RunAsLocalSystem == true && !string.IsNullOrEmpty(dto.Password))
            {
                var passwordError = string.Format(Strings.Msg_UpdatePasswordWithoutUser, stored.Name);
                Logger.Warn($"Service update validation failed for '{stored.Name}': {passwordError}");
                return CommandResult.Fail(passwordError);
            }

            var result = ValidateDto(dto, stored.Name, "update");
            if (result.IsSuccess) merged = dto;

            return result;
        }

        /// <summary>
        /// Executes the centralized validation rules on a mapped configuration.
        /// </summary>
        /// <param name="dto">The configuration to validate.</param>
        /// <param name="serviceName">The service name, used in the messages.</param>
        /// <param name="commandName">The command that is running ("install" or "update"), used in the log.</param>
        /// <returns>
        /// A <see cref="CommandResult"/> indicating whether validation passed or detailing the first encountered issue.
        /// </returns>
        private CommandResult ValidateDto(ServiceDto dto, string serviceName, string commandName)
        {
            var result = _serviceValidationRules.Validate(dto);

            if (!result.IsValid)
            {
                // CLI reports the first (blocking) error; ValidationResult only contains errors.
                var firstIssue = result.Errors.First();
                Logger.Warn($"Service {commandName} validation failed for '{serviceName}': {firstIssue}");
                return CommandResult.Fail(firstIssue);
            }

            var successMsg = string.Format(Core.Resources.Strings.Msg_ValidationPassed, serviceName);
            Logger.Info(successMsg);

            return CommandResult.Ok(successMsg);
        }

        /// <summary>
        /// Attempts to map raw CLI string options into a structured <see cref="ServiceDto"/>.
        /// This method handles initial type conversion (parsing integers and enums). An option that was not given
        /// (<see langword="null"/>) takes the value of <paramref name="existing"/>.
        /// </summary>
        /// <param name="opts">The source CLI options.</param>
        /// <param name="serviceName">The name of the service.</param>
        /// <param name="processPath">The value of the <c>--path</c> option.</param>
        /// <param name="existing">The configuration the options are applied to: the stored one for an update, an empty one for an install. It is not modified.</param>
        /// <param name="dto">When this method returns, contains the mapped <see cref="ServiceDto"/> if parsing succeeded; otherwise, <see langword="null"/>.</param>
        /// <param name="error">When this method returns, contains an error message if parsing failed; otherwise, <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if all options were successfully parsed and mapped; otherwise, <see langword="false"/>.</returns>
        private bool TryMapToDto(ServiceOptionsBase opts, string serviceName, string processPath, ServiceDto existing, out ServiceDto dto, out string error)
        {
            dto = null;
            string internalError = null;

            // By passing 'internalError' by ref to a static method,
            // the analyzer MUST assume it could be modified.
            var startupType = MapStartupType(opts.ServiceStartType, existing.StartupType, nameof(opts.ServiceStartType), ref internalError,
                ServiceStartType.Automatic, ServiceStartType.AutomaticDelayedStart, ServiceStartType.Manual, ServiceStartType.Disabled);
            var preservedStartupType = MapStartupType(opts.PreservedStartupType, existing.PreservedStartupType, nameof(opts.PreservedStartupType), ref internalError,
                ServiceStartType.Automatic, ServiceStartType.AutomaticDelayedStart);
            var priority = MapEnum<ProcessPriority>(opts.ProcessPriority, existing.Priority, nameof(opts.ProcessPriority), ref internalError);
            var rotationSize = MapInt(opts.RotationSize, existing.RotationSize, nameof(opts.RotationSize), ref internalError);
            var dateRotationType = MapEnum<DateRotationType>(opts.DateRotationType, existing.DateRotationType, nameof(opts.DateRotationType), ref internalError);
            var maxRotations = MapInt(opts.MaxRotations, existing.MaxRotations, nameof(opts.MaxRotations), ref internalError);
            var heartbeatInterval = MapInt(opts.HeartbeatInterval, existing.HeartbeatInterval, nameof(opts.HeartbeatInterval), ref internalError);
            var maxFailedChecks = MapInt(opts.MaxFailedChecks, existing.MaxFailedChecks, nameof(opts.MaxFailedChecks), ref internalError);
            var recoveryAction = MapEnum<RecoveryAction>(opts.RecoveryAction, existing.RecoveryAction, nameof(opts.RecoveryAction), ref internalError);
            var maxRestartAttempts = MapInt(opts.MaxRestartAttempts, existing.MaxRestartAttempts, nameof(opts.MaxRestartAttempts), ref internalError);
            var heartbeatUrlTimeout = MapInt(opts.HeartbeatUrlTimeoutSeconds, existing.HeartbeatUrlTimeoutSeconds, nameof(opts.HeartbeatUrlTimeoutSeconds), ref internalError);
            var preLaunchTimeout = MapInt(opts.PreLaunchTimeout, existing.PreLaunchTimeoutSeconds, nameof(opts.PreLaunchTimeout), ref internalError);
            var preLaunchRetryAttempts = MapInt(opts.PreLaunchRetryAttempts, existing.PreLaunchRetryAttempts, nameof(opts.PreLaunchRetryAttempts), ref internalError);
            var startTimeout = MapInt(opts.StartTimeout, existing.StartTimeout, nameof(opts.StartTimeout), ref internalError);
            var stopTimeout = MapInt(opts.StopTimeout, existing.StopTimeout, nameof(opts.StopTimeout), ref internalError);
            var preStopTimeout = MapInt(opts.PreStopTimeout, existing.PreStopTimeoutSeconds, nameof(opts.PreStopTimeout), ref internalError);

            // Only the update command can turn a setting off
            var update = opts as UpdateServiceOptions;
            var blankClears = update != null;
            var preserveServiceState = MapFlag(opts.PreserveServiceState, nameof(opts.PreserveServiceState), update?.DisablePreserveServiceState == true, nameof(UpdateServiceOptions.DisablePreserveServiceState), existing.PreserveServiceState, ref internalError);
            var enableConsoleUI = MapFlag(opts.EnableConsoleUI, nameof(opts.EnableConsoleUI), update?.DisableConsoleUI == true, nameof(UpdateServiceOptions.DisableConsoleUI), existing.EnableConsoleUI, ref internalError);
            var enableSizeRotation = MapFlag(opts.EnableSizeRotation || opts.EnableRotation, opts.EnableRotation && !opts.EnableSizeRotation ? nameof(opts.EnableRotation) : nameof(opts.EnableSizeRotation), update?.DisableSizeRotation == true, nameof(UpdateServiceOptions.DisableSizeRotation), existing.EnableSizeRotation, ref internalError);
            var enableDateRotation = MapFlag(opts.EnableDateRotation, nameof(opts.EnableDateRotation), update?.DisableDateRotation == true, nameof(UpdateServiceOptions.DisableDateRotation), existing.EnableDateRotation, ref internalError);
            var useLocalTimeForRotation = MapFlag(opts.UseLocalTimeForRotation, nameof(opts.UseLocalTimeForRotation), update?.DisableUseLocalTimeForRotation == true, nameof(UpdateServiceOptions.DisableUseLocalTimeForRotation), existing.UseLocalTimeForRotation, ref internalError);
            var enableHealthMonitoring = MapFlag(opts.EnableHealthMonitoring, nameof(opts.EnableHealthMonitoring), update?.DisableHealth == true, nameof(UpdateServiceOptions.DisableHealth), existing.EnableHealthMonitoring, ref internalError);
            var recoveryOnCleanExit = MapFlag(opts.RecoveryOnCleanExit, nameof(opts.RecoveryOnCleanExit), update?.DisableRecoveryOnCleanExit == true, nameof(UpdateServiceOptions.DisableRecoveryOnCleanExit), existing.RecoveryOnCleanExit, ref internalError);
            var enableHeartbeatUrlFlags = MapFlag(opts.EnableHeartbeatUrlFlags, nameof(opts.EnableHeartbeatUrlFlags), update?.DisableHeartbeatUrlFlags == true, nameof(UpdateServiceOptions.DisableHeartbeatUrlFlags), existing.EnableHeartbeatUrlFlags, ref internalError);
            var allowOverriddenRuntimeVars = MapFlag(opts.AllowOverriddenRuntimeVars, nameof(opts.AllowOverriddenRuntimeVars), update?.DisableAllowOverriddenRuntimeVars == true, nameof(UpdateServiceOptions.DisableAllowOverriddenRuntimeVars), existing.AllowOverriddenRuntimeVars, ref internalError);
            var preLaunchIgnoreFailure = MapFlag(opts.PreLaunchIgnoreFailure, nameof(opts.PreLaunchIgnoreFailure), update?.DisablePreLaunchIgnoreFailure == true, nameof(UpdateServiceOptions.DisablePreLaunchIgnoreFailure), existing.PreLaunchIgnoreFailure, ref internalError);
            var enableDebugLogs = MapFlag(opts.EnableDebugLogs, nameof(opts.EnableDebugLogs), update?.DisableDebug == true, nameof(UpdateServiceOptions.DisableDebug), existing.EnableDebugLogs, ref internalError);
            var preStopLogAsError = MapFlag(opts.PreStopLogAsError, nameof(opts.PreStopLogAsError), update?.DisablePreStopLogAsError == true, nameof(UpdateServiceOptions.DisablePreStopLogAsError), existing.PreStopLogAsError, ref internalError);

            // The analyzer now sees this as reachable code.
            if (internalError != null)
            {
                error = internalError;
                return false;
            }

            // Without --user the stored account is kept. A new account never inherits the password of the previous one.
            var account = existing.UserAccount;
            var runAsLocalSystem = existing.RunAsLocalSystem ?? AppConfig.DefaultRunAsLocalSystem;
            var password = opts.Password ?? existing.Password;
            if (opts.User != null)
            {
                runAsLocalSystem = string.IsNullOrWhiteSpace(opts.User);
                account = runAsLocalSystem ? null : opts.User.Trim();
                if (existing.RunAsLocalSystem != false || !string.Equals(account, existing.UserAccount?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    password = opts.Password;
                }
            }

            dto = new ServiceDto
            {
                Name = serviceName ?? string.Empty,
                DisplayName = MapText(opts.ServiceDisplayName, existing.DisplayName, blankClears) ?? string.Empty,
                Description = MapText(opts.ServiceDescription, existing.Description, blankClears),
                ExecutablePath = processPath ?? existing.ExecutablePath,
                StartupDirectory = MapText(opts.StartupDirectory, existing.StartupDirectory, blankClears),
                Parameters = MapText(opts.ProcessParameters, existing.Parameters, blankClears),
                StartupType = startupType,
                PreserveServiceState = preserveServiceState,
                PreservedStartupType = preservedStartupType,
                Priority = priority,
                CpuAffinity = MapText(opts.CpuAffinity, existing.CpuAffinity, blankClears),
                StdoutPath = MapText(opts.StdoutPath, existing.StdoutPath, blankClears),
                StderrPath = MapText(opts.StderrPath, existing.StderrPath, blankClears),
                EnableConsoleUI = enableConsoleUI,
                EnableSizeRotation = enableSizeRotation,
                RotationSize = rotationSize,
                EnableDateRotation = enableDateRotation,
                DateRotationType = dateRotationType,
                MaxRotations = maxRotations,
                UseLocalTimeForRotation = useLocalTimeForRotation,
                EnableHealthMonitoring = enableHealthMonitoring,
                HeartbeatInterval = heartbeatInterval,
                MaxFailedChecks = maxFailedChecks,
                RecoveryAction = recoveryAction,
                RecoveryOnCleanExit = recoveryOnCleanExit,
                MaxRestartAttempts = maxRestartAttempts,
                HeartbeatUrl = MapText(opts.HeartbeatUrl, existing.HeartbeatUrl, blankClears),
                HeartbeatUrlTimeoutSeconds = heartbeatUrlTimeout,
                EnableHeartbeatUrlFlags = enableHeartbeatUrlFlags,
                FailureProgramPath = MapText(opts.FailureProgramPath, existing.FailureProgramPath, blankClears),
                FailureProgramStartupDirectory = MapText(opts.FailureProgramStartupDir, existing.FailureProgramStartupDirectory, blankClears),
                FailureProgramParameters = MapText(opts.FailureProgramParameters, existing.FailureProgramParameters, blankClears),
                EnvironmentVariables = MapText(opts.EnvironmentVariables, existing.EnvironmentVariables, blankClears),
                AllowOverriddenRuntimeVars = allowOverriddenRuntimeVars,
                ServiceDependencies = MapText(opts.ServiceDependencies, existing.ServiceDependencies, blankClears),
                UserAccount = account,
                Password = password,
                RunAsLocalSystem = runAsLocalSystem,
                PreLaunchExecutablePath = MapText(opts.PreLaunchPath, existing.PreLaunchExecutablePath, blankClears),
                PreLaunchStartupDirectory = MapText(opts.PreLaunchStartupDir, existing.PreLaunchStartupDirectory, blankClears),
                PreLaunchParameters = MapText(opts.PreLaunchParameters, existing.PreLaunchParameters, blankClears),
                PreLaunchEnvironmentVariables = MapText(opts.PreLaunchEnvironmentVariables, existing.PreLaunchEnvironmentVariables, blankClears),
                PreLaunchStdoutPath = MapText(opts.PreLaunchStdoutPath, existing.PreLaunchStdoutPath, blankClears),
                PreLaunchStderrPath = MapText(opts.PreLaunchStderrPath, existing.PreLaunchStderrPath, blankClears),
                PreLaunchTimeoutSeconds = preLaunchTimeout,
                PreLaunchRetryAttempts = preLaunchRetryAttempts,
                PreLaunchIgnoreFailure = preLaunchIgnoreFailure,
                PostLaunchExecutablePath = MapText(opts.PostLaunchPath, existing.PostLaunchExecutablePath, blankClears),
                PostLaunchStartupDirectory = MapText(opts.PostLaunchStartupDir, existing.PostLaunchStartupDirectory, blankClears),
                PostLaunchParameters = MapText(opts.PostLaunchParameters, existing.PostLaunchParameters, blankClears),
                EnableDebugLogs = enableDebugLogs,
                StartTimeout = startTimeout,
                StopTimeout = stopTimeout,
                PreStopExecutablePath = MapText(opts.PreStopPath, existing.PreStopExecutablePath, blankClears),
                PreStopStartupDirectory = MapText(opts.PreStopStartupDir, existing.PreStopStartupDirectory, blankClears),
                PreStopParameters = MapText(opts.PreStopParameters, existing.PreStopParameters, blankClears),
                PreStopTimeoutSeconds = preStopTimeout,
                PreStopLogAsError = preStopLogAsError,
                PostStopExecutablePath = MapText(opts.PostStopPath, existing.PostStopExecutablePath, blankClears),
                PostStopStartupDirectory = MapText(opts.PostStopStartupDir, existing.PostStopStartupDirectory, blankClears),
                PostStopParameters = MapText(opts.PostStopParameters, existing.PostStopParameters, blankClears)
            };

            error = null;
            return true;
        }

        /// <summary>
        /// Resolves a boolean setting from the switch that turns it on, the switch that turns it off and its stored value.
        /// </summary>
        /// <param name="enable">Whether the switch that turns the setting on was given.</param>
        /// <param name="enableName">The name of the property that turns the setting on, used for error reporting.</param>
        /// <param name="disable">Whether the switch that turns the setting off was given.</param>
        /// <param name="disableName">The name of the property that turns the setting off, used for error reporting.</param>
        /// <param name="stored">The stored value, which is kept when neither switch was given.</param>
        /// <param name="error">A reference to an error string. If an error already exists, it is kept. If both switches were given, this reference is updated with a formatted error message.</param>
        /// <returns>The value of the setting.</returns>
        private static bool MapFlag(bool enable, string enableName, bool disable, string disableName, bool? stored, ref string error)
        {
            if (enable && disable && error == null)
            {
                error = string.Format(Strings.Msg_UpdateConflictingFlags, GetOptionName(enableName), GetOptionName(disableName));
            }

            return enable || (stored == true && !disable);
        }

        /// <summary>
        /// Resolves a text setting from its option and its stored value.
        /// </summary>
        /// <param name="val">The option value, or <see langword="null"/> when the option was not given.</param>
        /// <param name="stored">The stored value, which is kept when the option was not given.</param>
        /// <param name="blankClears">Whether a whitespace-only option clears the setting, as an empty one does. Only the update command does this; the password is not a text setting, because spaces can be part of it.</param>
        /// <returns>The value of the setting.</returns>
        private static string MapText(string val, string stored, bool blankClears)
        {
            if (val == null) return stored;

            return blankClears && string.IsNullOrWhiteSpace(val) ? string.Empty : val;
        }

        /// <summary>
        /// Attempts to parse a string value into a nullable integer.
        /// </summary>
        /// <param name="val">The string value to parse, or <see langword="null"/> when the option was not given.</param>
        /// <param name="stored">The stored value, which is kept when the option was not given.</param>
        /// <param name="propertyName">The name of the property being mapped, used for error reporting.</param>
        /// <param name="error">A reference to an error string. If an error already exists, the method returns early. If parsing fails, this reference is updated with a formatted error message.</param>
        /// <returns>The stored value when the option was not given; the parsed integer if successful; otherwise, <see langword="null"/>.</returns>
        private static int? MapInt(string val, int? stored, string propertyName, ref string error)
        {
            if (val == null) return stored;
            if (error != null || string.IsNullOrWhiteSpace(val)) return null;

            int result;
            if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out result)) return result;

            error = string.Format(Strings.Msg_InvalidIntegerFormat, GetOptionName(propertyName), val);
            return null;
        }

        /// <summary>
        /// Attempts to parse a string value into an enumeration of type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The enumeration type. Must be a valid <see cref="Enum"/> value type.</typeparam>
        /// <param name="val">The string value to parse, or <see langword="null"/> when the option was not given.</param>
        /// <param name="stored">The stored value, which is kept when the option was not given.</param>
        /// <param name="propertyName">The name of the property being mapped, used for error reporting.</param>
        /// <param name="error">A reference to an error string. If an error already exists, the method returns early. If parsing fails, this reference is updated with a formatted error message containing valid options.</param>
        /// <returns>The stored value when the option was not given; the integer representation of the enum value if successful; otherwise, <see langword="null"/>.</returns>
        /// <remarks>
        /// This method dynamically accounts for standard enumerations as well as bitmask combinations decorated with
        /// <see cref="FlagsAttribute"/>, ensuring unmapped bits are rejected without breaking composite flag parsing.
        /// </remarks>
        private static int? MapEnum<T>(string val, int? stored, string propertyName, ref string error) where T : struct, Enum
        {
            if (val == null) return stored;
            if (error != null || string.IsNullOrWhiteSpace(val)) return null;

            var enumType = typeof(T);

            if (Enum.TryParse<T>(val, true, out T result))
            {
                // A comma is only meaningful in a [Flags] combination; for any other enum it is a
                // malformed value that Enum.TryParse would otherwise accept. Whether the parsed
                // value itself is valid is ConfigParser's decision, not a third copy of it.
                if ((enumType.IsDefined(typeof(FlagsAttribute), false) || val.IndexOf(',') < 0)
                    && ConfigParser.IsValidEnumValue(result))
                {
                    return Convert.ToInt32(result);
                }
            }

            // Determine formatting nomenclature for the error options list
            string optionsList = enumType.IsDefined(typeof(FlagsAttribute), false)
                ? string.Join(" | ", Enum.GetNames(enumType))
                : string.Join(", ", Enum.GetNames(enumType));

            error = string.Format(Strings.Msg_InvalidEnumValue,
                GetOptionName(propertyName), val, optionsList);
            return null;
        }

        /// <summary>
        /// Attempts to parse the value of a startup type option that accepts only some of the <see cref="ServiceStartType"/> members:
        /// <c>--startupType</c> refuses <see cref="ServiceStartType.Unknown"/> (#8816), and <c>--preservedStartupType</c> takes only the two automatic startup types (#8384).
        /// </summary>
        /// <param name="val">The string value to parse, or <see langword="null"/> when the option was not given.</param>
        /// <param name="stored">The stored value, which is kept when the option was not given.</param>
        /// <param name="propertyName">The name of the property being mapped, used for error reporting.</param>
        /// <param name="error">A reference to an error string. If an error already exists, the method returns early. If the value is not one of <paramref name="acceptedTypes"/>, this reference is updated with a formatted error message listing them.</param>
        /// <param name="acceptedTypes">The startup types the option accepts, in the order the error message lists them.</param>
        /// <returns>The stored value when the option was not given; the integer representation of the startup type if the option accepts it; otherwise, <see langword="null"/>.</returns>
        private static int? MapStartupType(string val, int? stored, string propertyName, ref string error, params ServiceStartType[] acceptedTypes)
        {
            if (val == null) return stored;
            if (error != null || string.IsNullOrWhiteSpace(val)) return null;

            // MapEnum does the parsing (names in any case, defined values only); a member the option does not accept is then
            // refused, and the message lists only the values this option accepts.
            string parseError = null;
            var startupType = MapEnum<ServiceStartType>(val, null, propertyName, ref parseError);

            if (startupType.HasValue && Array.IndexOf(acceptedTypes, (ServiceStartType)startupType.Value) >= 0)
            {
                return startupType;
            }

            error = string.Format(Strings.Msg_InvalidEnumValue,
                GetOptionName(propertyName), val, string.Join(", ", acceptedTypes));
            return null;
        }

        /// <summary>
        /// Retrieves the CLI option name associated with a property using reflection on <see cref="OptionAttribute"/>.
        /// </summary>
        /// <param name="propertyName">The name of the property in <see cref="UpdateServiceOptions"/>, which has every option of <see cref="InstallServiceOptions"/>.</param>
        /// <returns>The CLI flag name (e.g., "--name") or the property name if no attribute is found.</returns>
        private static string GetOptionName(string propertyName)
        {
            var prop = typeof(UpdateServiceOptions).GetProperty(propertyName);
            if (prop == null) return propertyName;

            var attr = Attribute.GetCustomAttribute(prop, typeof(OptionAttribute)) as OptionAttribute;
            return attr != null ? "--" + attr.LongName : propertyName;
        }
    }
}
