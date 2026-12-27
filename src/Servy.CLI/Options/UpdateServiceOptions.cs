using CommandLine;
using System;
using System.Linq;
using System.Reflection;

namespace Servy.CLI.Options
{
    /// <summary>
    /// Command options for <c>update</c> command.
    /// Changes the configuration of an existing service; every option that is omitted keeps its stored value.
    /// </summary>
    /// <remarks>
    /// A text option given as an empty or whitespace-only string clears the stored value, and a numeric or enumerated one goes back to its
    /// default. <c>--path</c> cannot be cleared, and spaces do not clear <c>--password</c>. The boolean options are the switches of
    /// <c>install</c>, which turn a setting on, and a <c>--disable*</c> switch for each of them, which turns it off.
    /// </remarks>
    [Verb("update", HelpText = "Update the configuration of an existing Windows service. Omitted options keep their current value.")]
    public class UpdateServiceOptions : ServiceOptionsBase
    {
        /// <summary>
        /// Gets or sets the service name.
        /// This option is required and specifies the unique name of the service to update.
        /// </summary>
        [Option('n', "name", Required = true, HelpText = "Unique service name to update.")]
        public string ServiceName { get; set; }

        /// <summary>
        /// Gets or sets the path to the executable process to run as service.
        /// Optional.
        /// </summary>
        [Option('p', "path", HelpText = ProcessPathHelpText)]
        public string ProcessPath { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off preserving the service state across system reboots.
        /// </summary>
        [Option("disablePreserveServiceState", HelpText = "Turn off preserving the service state across system reboots. Cannot be combined with --preserveServiceState.")]
        public bool DisablePreserveServiceState { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off the console user interface.
        /// </summary>
        [Option("disableConsoleUI", HelpText = "Turn off the console user interface. Cannot be combined with --enableConsoleUI.")]
        public bool DisableConsoleUI { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off size-based log rotation.
        /// </summary>
        [Option("disableSizeRotation", HelpText = "Turn off size-based log rotation. Cannot be combined with --enableSizeRotation.")]
        public bool DisableSizeRotation { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off date-based log rotation.
        /// </summary>
        [Option("disableDateRotation", HelpText = "Turn off date-based log rotation. Cannot be combined with --enableDateRotation.")]
        public bool DisableDateRotation { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off the use of local server time for log rotation.
        /// </summary>
        [Option("disableUseLocalTimeForRotation", HelpText = "Turn off the use of local server time for log rotation (UTC is used instead). Cannot be combined with --useLocalTimeForRotation.")]
        public bool DisableUseLocalTimeForRotation { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off debug logs.
        /// </summary>
        [Option("disableDebug", HelpText = "Turn off debug logs. Cannot be combined with --debug.")]
        public bool DisableDebug { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off health monitoring.
        /// </summary>
        [Option("disableHealth", HelpText = "Turn off health monitoring. Cannot be combined with --enableHealth.")]
        public bool DisableHealth { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off the recovery action after a successful exit.
        /// </summary>
        [Option("disableRecoveryOnCleanExit", HelpText = "Turn off the recovery action after a successful exit. Cannot be combined with --recoveryOnCleanExit.")]
        public bool DisableRecoveryOnCleanExit { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off the /start and /fail heartbeat URL flags.
        /// </summary>
        [Option("disableHeartbeatUrlFlags", HelpText = "Turn off the /start and /fail heartbeat URL flags. Cannot be combined with --enableHeartbeatUrlFlags.")]
        public bool DisableHeartbeatUrlFlags { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off overriding of protected runtime variables.
        /// </summary>
        [Option("disableAllowOverriddenRuntimeVars", HelpText = "Turn off overriding of protected runtime variables. Cannot be combined with --allowOverriddenRuntimeVars.")]
        public bool DisableAllowOverriddenRuntimeVars { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off ignoring a pre-launch failure.
        /// </summary>
        [Option("disablePreLaunchIgnoreFailure", HelpText = "Turn off ignoring a pre-launch failure. Cannot be combined with --preLaunchIgnoreFailure.")]
        public bool DisablePreLaunchIgnoreFailure { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to turn off logging a pre-stop failure as error.
        /// </summary>
        [Option("disablePreStopLogAsError", HelpText = "Turn off logging a pre-stop failure as error. Cannot be combined with --preStopLogAsError.")]
        public bool DisablePreStopLogAsError { get; set; }

        /// <summary>
        /// Determines whether at least one option that changes the service was given.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when an option other than <c>--name</c> and <c>--quiet</c> was given, an empty string included;
        /// otherwise, <see langword="false"/>.
        /// </returns>
        internal bool HasUpdates()
        {
            return typeof(UpdateServiceOptions).GetProperties()
                .Where(p => p.Name != nameof(ServiceName) && p.Name != nameof(Quiet))
                .Where(p => p.GetCustomAttribute<OptionAttribute>() != null)
                .Select(p => p.GetValue(this))
                .Any(value => value is bool flag ? flag : value != null);
        }
    }
}
