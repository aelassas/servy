using Servy.Config;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Design;
using Servy.Models;
using Servy.Resources;
using Servy.Services;
using Servy.UI.Commands;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Theming;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using static Servy.Core.Config.AppConfig;

namespace Servy.ViewModels
{
    /// <summary>
    /// ViewModel for the main service management UI.
    /// Implements properties, commands, and logic for configuring and managing Windows services
    /// such as install, uninstall, start, stop, and restart.
    /// </summary>
    public class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        #region Private Fields

        private readonly ServiceConfiguration _config = new ServiceConfiguration();
        private readonly IFileDialogService _dialogService;
        private readonly IMessageBoxService _messageBoxService;
        private readonly IServiceRepository _serviceRepository;
        private readonly IHelpService _helpService;
        private readonly IPasswordPromptService _passwordPromptService;
        private readonly ICurrentUserService _currentUserService;
        private LoadedLogOn? _loadedLogOn;
        private bool _isManagerAppAvailable;
        private readonly IAppConfiguration _appConfig;
        private AppLanguage _language;
        private AppTheme _theme;
        private bool _showInfoDialogs = InfoDialogSettings.DefaultValue;
        private bool _isBusy;
        private bool _disposed;

        #endregion

        #region Events

        /// <summary>
        /// Occurs when a property value changes.
        /// Used for data binding updates.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// Raises the <see cref="PropertyChanged"/> event for the specified property name.
        /// </summary>
        /// <param name="propertyName">Name of the property that changed.</param>
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        #endregion

        #region Properties

        /// <summary>
        /// Service commands.
        /// </summary>
        public IServiceCommands ServiceCommands { get; set; }

        /// <summary>
        /// Indicates whether the ViewModel is currently performing a long-running operation.
        /// </summary>
        public bool IsBusy
        {
            get => _isBusy;
            set => Set(() => _isBusy, v => _isBusy = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether the manager application is available.
        /// </summary>
        public bool IsManagerAppAvailable
        {
            get => _isManagerAppAvailable;
            set => Set(() => _isManagerAppAvailable, v => _isManagerAppAvailable = v, value);
        }

        /// <summary>
        /// Gets or sets the name of the Windows service.
        /// </summary>
        public string? ServiceName
        {
            get => _config.Name;
            set => Set(() => _config.Name, v => _config.Name = v, value);
        }

        /// <summary>
        /// Gets or sets the display name of the Windows service.
        /// </summary>
        public string? ServiceDisplayName
        {
            get => _config.DisplayName;
            set => Set(() => _config.DisplayName, v => _config.DisplayName = v, value);
        }

        /// <summary>
        /// Gets or sets the description of the service.
        /// </summary>
        public string? ServiceDescription
        {
            get => _config.Description;
            set => Set(() => _config.Description, v => _config.Description = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the executable process to be run by the service.
        /// </summary>
        public string? ExecutablePath
        {
            get => _config.ExecutablePath;
            set => Set(() => _config.ExecutablePath, v => _config.ExecutablePath = v, value);
        }

        /// <summary>
        /// Gets or sets the startup directory for the process.
        /// </summary>
        public string? StartupDirectory
        {
            get => _config.StartupDirectory;
            set => Set(() => _config.StartupDirectory, v => _config.StartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets additional command line parameters for the process.
        /// </summary>
        public string? Parameters
        {
            get => _config.Parameters;
            set => Set(() => _config.Parameters, v => _config.Parameters = v, value);
        }

        /// <summary>
        /// Gets or sets the startup type selected for the service.
        /// </summary>
        public ServiceStartType SelectedStartupType
        {
            get => _config.StartupType;
            set => Set(() => _config.StartupType, v => _config.StartupType = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether the service's Windows Startup Type follows its explicit Start, Restart and
        /// Stop actions through Servy, so it comes back after a reboot in the state it was last left in (#8384).
        /// While it is on, <see cref="SelectedStartupType"/> is not used: Start and Restart apply
        /// <see cref="SelectedPreservedStartupType"/>, and Stop sets the startup type to Manual.
        /// </summary>
        public bool PreserveServiceState
        {
            get => _config.PreserveServiceState;
            set => Set(() => _config.PreserveServiceState, v => _config.PreserveServiceState = v, value);
        }

        /// <summary>
        /// Gets or sets the automatic startup type (<see cref="ServiceStartType.Automatic"/> or
        /// <see cref="ServiceStartType.AutomaticDelayedStart"/>) that a Start or Restart through Servy applies while
        /// <see cref="PreserveServiceState"/> is on (#8384).
        /// </summary>
        public ServiceStartType SelectedPreservedStartupType
        {
            get => _config.PreservedStartupType;
            set => Set(() => _config.PreservedStartupType, v => _config.PreservedStartupType = v, value);
        }

        /// <summary>
        /// Gets or sets the process priority selected for the service process.
        /// </summary>
        public ProcessPriority SelectedProcessPriority
        {
            get => _config.Priority;
            set => Set(() => _config.Priority, v => _config.Priority = v, value);
        }

        /// <summary>
        /// Gets or sets the logical CPUs the process may run on (e.g., '0-3,8' or '0xFF00').
        /// </summary>
        public string? CpuAffinity
        {
            get => _config.CpuAffinity;
            set => Set(() => _config.CpuAffinity, v => _config.CpuAffinity = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether to enable the console user interface for the service.
        /// </summary>
        public bool EnableConsoleUI
        {
            get => _config.EnableConsoleUI;
            set => Set(() => _config.EnableConsoleUI, v => _config.EnableConsoleUI = v, value);
        }

        /// <summary>
        /// Gets the list of available startup types for services, wrapped in the centralized generic display adapter.
        /// </summary>
        public List<EnumDisplayItem<ServiceStartType>> StartupTypes { get; } = new List<EnumDisplayItem<ServiceStartType>>
        {
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.Automatic, DisplayName = Strings.StartupType_Automatic },
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.AutomaticDelayedStart, DisplayName = Strings.StartupType_AutomaticDelayedStart },
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.Manual, DisplayName = Strings.StartupType_Manual },
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.Disabled, DisplayName = Strings.StartupType_Disabled },
        };

        /// <summary>
        /// Gets the automatic startup types a service that preserves its state across system reboots can apply when it is
        /// started (#8384), wrapped in the centralized generic display adapter.
        /// </summary>
        public List<EnumDisplayItem<ServiceStartType>> PreservedStartupTypes { get; } = new List<EnumDisplayItem<ServiceStartType>>
        {
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.Automatic, DisplayName = Strings.StartupType_Automatic },
            new EnumDisplayItem<ServiceStartType> { Value = ServiceStartType.AutomaticDelayedStart, DisplayName = Strings.StartupType_AutomaticDelayedStart },
        };

        /// <summary>
        /// Gets the list of available process priority options, wrapped in the centralized generic display adapter.
        /// </summary>
        public List<EnumDisplayItem<ProcessPriority>> ProcessPriorities { get; } = new List<EnumDisplayItem<ProcessPriority>>
        {
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.Idle, DisplayName = Strings.ProcessPriority_Idle },
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.BelowNormal, DisplayName = Strings.ProcessPriority_BelowNormal },
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.Normal, DisplayName = Strings.ProcessPriority_Normal },
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.AboveNormal, DisplayName = Strings.ProcessPriority_AboveNormal },
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.High, DisplayName = Strings.ProcessPriority_High },
            new EnumDisplayItem<ProcessPriority> { Value = ProcessPriority.RealTime, DisplayName = Strings.ProcessPriority_RealTime },
        };

        /// <summary>
        /// Gets or sets the path for standard output redirection.
        /// </summary>
        public string? StdoutPath
        {
            get => _config.StdoutPath;
            set => Set(() => _config.StdoutPath, v => _config.StdoutPath = v, value);
        }

        /// <summary>
        /// Gets or sets the path for standard error redirection.
        /// </summary>
        public string? StderrPath
        {
            get => _config.StderrPath;
            set => Set(() => _config.StderrPath, v => _config.StderrPath = v, value);
        }

        /// <summary>
        /// Gets or sets the start timeout in seconds.
        /// </summary>
        public string? StartTimeout
        {
            get => _config.StartTimeout;
            set => Set(() => _config.StartTimeout, v => _config.StartTimeout = v, value);
        }

        /// <summary>
        /// Gets or sets the stop timeout in seconds.
        /// </summary>
        public string? StopTimeout
        {
            get => _config.StopTimeout;
            set => Set(() => _config.StopTimeout, v => _config.StopTimeout = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether size-based log rotation is enabled.
        /// </summary>
        public bool EnableSizeRotation
        {
            get => _config.EnableSizeRotation;
            set
            {
                if (Set(() => _config.EnableSizeRotation, v => _config.EnableSizeRotation = v, value))
                {
                    OnPropertyChanged(nameof(EnableRotation));
                }
            }
        }

        /// <summary>
        /// Gets or sets the log rotation size as a string (in MB).
        /// </summary>
        public string? RotationSize
        {
            get => _config.RotationSize;
            set => Set(() => _config.RotationSize, v => _config.RotationSize = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether date-based log rotation is enabled.
        /// </summary>
        public bool EnableDateRotation
        {
            get => _config.EnableDateRotation;
            set
            {
                if (Set(() => _config.EnableDateRotation, v => _config.EnableDateRotation = v, value))
                {
                    OnPropertyChanged(nameof(EnableRotation));
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether log rotation is enabled.
        /// </summary>
        public bool EnableRotation => EnableSizeRotation || EnableDateRotation;

        /// <summary>
        /// Gets or sets the date rotation type selected for the service.
        /// </summary>
        public DateRotationType SelectedDateRotationType
        {
            get => _config.DateRotationType;
            set => Set(() => _config.DateRotationType, v => _config.DateRotationType = v, value);
        }

        /// <summary>
        /// Gets the list of available date rotation types for services
        /// </summary>
        public List<EnumDisplayItem<DateRotationType>> DateRotationTypes { get; } = new List<EnumDisplayItem<DateRotationType>>
        {
            new EnumDisplayItem<DateRotationType> { Value = DateRotationType.None, DisplayName = Strings.DateRotationType_None },
            new EnumDisplayItem<DateRotationType> { Value = DateRotationType.Daily, DisplayName = Strings.DateRotationType_Daily },
            new EnumDisplayItem<DateRotationType> { Value = DateRotationType.Weekly, DisplayName = Strings.DateRotationType_Weekly },
            new EnumDisplayItem<DateRotationType> { Value = DateRotationType.Monthly, DisplayName = Strings.DateRotationType_Monthly },
        };

        /// <summary>
        /// Gets or sets the maximum number of rotated log files to keep.
        /// </summary>
        public string? MaxRotations
        {
            get => _config.MaxRotations;
            set => Set(() => _config.MaxRotations, v => _config.MaxRotations = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether log rotation should follow the local system time.
        /// </summary>
        /// <value>
        /// <para>When <c>true</c>, logs rotate at local midnight (e.g., 00:00:00 according to the taskbar clock).
        /// This is generally more intuitive for users manually inspecting log files.</para>
        /// <para>When <c>false</c>, logs rotate at UTC midnight. This provides a consistent 24-hour cycle
        /// that is unaffected by Daylight Saving Time transitions.</para>
        /// <para>This property updates the underlying configuration and notifies the UI of the change.</para>
        /// </value>
        public bool UseLocalTimeForRotation
        {
            get => _config.UseLocalTimeForRotation;
            set => Set(() => _config.UseLocalTimeForRotation, v => _config.UseLocalTimeForRotation = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether health monitoring is enabled.
        /// </summary>
        public bool EnableHealthMonitoring
        {
            get => _config.EnableHealthMonitoring;
            set => Set(() => _config.EnableHealthMonitoring, v => _config.EnableHealthMonitoring = v, value);
        }

        /// <summary>
        /// Gets or sets the health check heartbeat interval in seconds.
        /// </summary>
        public string? HeartbeatInterval
        {
            get => _config.HeartbeatInterval;
            set => Set(() => _config.HeartbeatInterval, v => _config.HeartbeatInterval = v, value);
        }

        /// <summary>
        /// Gets or sets the maximum number of failed health checks before taking recovery action.
        /// </summary>
        public string? MaxFailedChecks
        {
            get => _config.MaxFailedChecks;
            set => Set(() => _config.MaxFailedChecks, v => _config.MaxFailedChecks = v, value);
        }

        /// <summary>
        /// Gets or sets the recovery action selected for the service.
        /// </summary>
        public RecoveryAction SelectedRecoveryAction
        {
            get => _config.RecoveryAction;
            set => Set(() => _config.RecoveryAction, v => _config.RecoveryAction = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether to run recovery action even if the process exits successfully.
        /// </summary>
        public bool RecoveryOnCleanExit
        {
            get => _config.RecoveryOnCleanExit;
            set => Set(() => _config.RecoveryOnCleanExit, v => _config.RecoveryOnCleanExit = v, value);
        }

        /// <summary>
        /// Gets the list of available recovery actions.
        /// </summary>
        public List<EnumDisplayItem<RecoveryAction>> RecoveryActions { get; } = new List<EnumDisplayItem<RecoveryAction>>
        {
            new EnumDisplayItem<RecoveryAction> { Value = RecoveryAction.None, DisplayName = Strings.RecoveryAction_None },
            new EnumDisplayItem<RecoveryAction> { Value = RecoveryAction.RestartService, DisplayName = Strings.RecoveryAction_RestartService },
            new EnumDisplayItem<RecoveryAction> { Value = RecoveryAction.RestartProcess, DisplayName = Strings.RecoveryAction_RestartProcess },
            new EnumDisplayItem<RecoveryAction> { Value = RecoveryAction.RestartComputer, DisplayName = Strings.RecoveryAction_RestartComputer },
        };

        /// <summary>
        /// Gets or sets the maximum number of restart attempts.
        /// </summary>
        public string? MaxRestartAttempts
        {
            get => _config.MaxRestartAttempts;
            set => Set(() => _config.MaxRestartAttempts, v => _config.MaxRestartAttempts = v, value);
        }

        /// <summary>
        /// Gets or sets the absolute URL used to send out-of-band diagnostic heartbeat pings (e.g., dead man's switch platforms like healthchecks.io).
        /// </summary>
        public string? HeartbeatUrl
        {
            get => _config.HeartbeatUrl;
            set => Set(() => _config.HeartbeatUrl, v => _config.HeartbeatUrl = v, value);
        }

        /// <summary>
        /// Gets or sets the maximum time in seconds allowed for the heartbeat URL request to complete before it is cancelled.
        /// </summary>
        public string? HeartbeatUrlTimeoutSeconds
        {
            get => _config.HeartbeatUrlTimeoutSeconds;
            set => Set(() => _config.HeartbeatUrlTimeoutSeconds, v => _config.HeartbeatUrlTimeoutSeconds = v, value);
        }

        /// <summary>
        /// Gets or sets a flag indicating whether start/fail status suffixes are appended to the heartbeat URL.
        /// </summary>
        public bool EnableHeartbeatUrlFlags
        {
            get => _config.EnableHeartbeatUrlFlags;
            set => Set(() => _config.EnableHeartbeatUrlFlags, v => _config.EnableHeartbeatUrlFlags = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the program run when the service fails.
        /// </summary>
        public string? FailureProgramExecutablePath
        {
            get => _config.FailureProgramPath;
            set => Set(() => _config.FailureProgramPath, v => _config.FailureProgramPath = v, value);
        }

        /// <summary>
        /// Gets or sets the working directory of the failure program.
        /// </summary>
        public string? FailureProgramStartupDirectory
        {
            get => _config.FailureProgramStartupDirectory;
            set => Set(() => _config.FailureProgramStartupDirectory, v => _config.FailureProgramStartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets the command line parameters passed to the failure program.
        /// </summary>
        public string? FailureProgramParameters
        {
            get => _config.FailureProgramParameters;
            set => Set(() => _config.FailureProgramParameters, v => _config.FailureProgramParameters = v, value);
        }

        /// <summary>
        /// Gets or sets the environment variables for the service, in KEY=VALUE form, one per line or separated by semicolons.
        /// </summary>
        public string? EnvironmentVariables
        {
            get => _config.EnvironmentVariables;
            set => Set(() => _config.EnvironmentVariables, v => _config.EnvironmentVariables = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether to allow overriding of protected runtime variables (e.g., <c>JAVA_HOME</c>, <c>JAVA_OPTS</c>, <c>CATALINA_OPTS</c>) by the service's environment variables.
        /// </summary>
        public bool AllowOverriddenRuntimeVars
        {
            get => _config.AllowOverriddenRuntimeVars;
            set => Set(() => _config.AllowOverriddenRuntimeVars, v => _config.AllowOverriddenRuntimeVars = v, value);
        }

        /// <summary>
        /// Gets or sets the semicolon- or newline-separated list of dependent service names.
        /// </summary>
        public string? ServiceDependencies
        {
            get => _config.ServiceDependencies;
            set => Set(() => _config.ServiceDependencies, v => _config.ServiceDependencies = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether the service runs as LocalSystem.
        /// </summary>
        public bool RunAsLocalSystem
        {
            get => _config.RunAsLocalSystem;
            set => Set(() => _config.RunAsLocalSystem, v => _config.RunAsLocalSystem = v, value);
        }

        /// <summary>
        /// Gets or sets the user account the service logs on as.
        /// </summary>
        public string? UserAccount
        {
            get => _config.UserAccount;
            set => Set(() => _config.UserAccount, v => _config.UserAccount = v, value);
        }

        /// <summary>
        /// Gets or sets the password of the user account the service logs on as.
        /// </summary>
        public string? Password
        {
            get => _config.Password;
            set => Set(() => _config.Password, v => _config.Password = v, value);
        }

        /// <summary>
        /// Gets or sets the confirmation of the user account password.
        /// </summary>
        public string? ConfirmPassword
        {
            get => _config.ConfirmPassword;
            set => Set(() => _config.ConfirmPassword, v => _config.ConfirmPassword = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the executable run before the service process starts.
        /// </summary>
        public string? PreLaunchExecutablePath
        {
            get => _config.PreLaunchExecutablePath;
            set => Set(() => _config.PreLaunchExecutablePath, v => _config.PreLaunchExecutablePath = v, value);
        }

        /// <summary>
        /// Gets or sets the working directory of the pre-launch executable.
        /// </summary>
        public string? PreLaunchStartupDirectory
        {
            get => _config.PreLaunchStartupDirectory;
            set => Set(() => _config.PreLaunchStartupDirectory, v => _config.PreLaunchStartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets the command line parameters passed to the pre-launch executable.
        /// </summary>
        public string? PreLaunchParameters
        {
            get => _config.PreLaunchParameters;
            set => Set(() => _config.PreLaunchParameters, v => _config.PreLaunchParameters = v, value);
        }

        /// <summary>
        /// Gets or sets the environment variables for the pre-launch process, in KEY=VALUE form, one per line or separated by semicolons.
        /// </summary>
        public string? PreLaunchEnvironmentVariables
        {
            get => _config.PreLaunchEnvironmentVariables;
            set => Set(() => _config.PreLaunchEnvironmentVariables, v => _config.PreLaunchEnvironmentVariables = v, value);
        }

        /// <summary>
        /// Gets or sets the path for pre-launch standard output redirection.
        /// </summary>
        public string? PreLaunchStdoutPath
        {
            get => _config.PreLaunchStdoutPath;
            set => Set(() => _config.PreLaunchStdoutPath, v => _config.PreLaunchStdoutPath = v, value);
        }

        /// <summary>
        /// Gets or sets the path for pre-launch standard error redirection.
        /// </summary>
        public string? PreLaunchStderrPath
        {
            get => _config.PreLaunchStderrPath;
            set => Set(() => _config.PreLaunchStderrPath, v => _config.PreLaunchStderrPath = v, value);
        }

        /// <summary>
        /// Gets or sets the pre-launch timeout in seconds.
        /// </summary>
        public string? PreLaunchTimeoutSeconds
        {
            get => _config.PreLaunchTimeoutSeconds;
            set => Set(() => _config.PreLaunchTimeoutSeconds, v => _config.PreLaunchTimeoutSeconds = v, value);
        }

        /// <summary>
        /// Gets or sets the number of retry attempts for the pre-launch process.
        /// </summary>
        public string? PreLaunchRetryAttempts
        {
            get => _config.PreLaunchRetryAttempts;
            set => Set(() => _config.PreLaunchRetryAttempts, v => _config.PreLaunchRetryAttempts = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether to ignore failures of the pre-launch process.
        /// </summary>
        public bool PreLaunchIgnoreFailure
        {
            get => _config.PreLaunchIgnoreFailure;
            set => Set(() => _config.PreLaunchIgnoreFailure, v => _config.PreLaunchIgnoreFailure = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the executable run after the service process starts.
        /// </summary>
        public string? PostLaunchExecutablePath
        {
            get => _config.PostLaunchExecutablePath;
            set => Set(() => _config.PostLaunchExecutablePath, v => _config.PostLaunchExecutablePath = v, value);
        }

        /// <summary>
        /// Gets or sets the working directory of the post-launch executable.
        /// </summary>
        public string? PostLaunchStartupDirectory
        {
            get => _config.PostLaunchStartupDirectory;
            set => Set(() => _config.PostLaunchStartupDirectory, v => _config.PostLaunchStartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets the command line parameters passed to the post-launch executable.
        /// </summary>
        public string? PostLaunchParameters
        {
            get => _config.PostLaunchParameters;
            set => Set(() => _config.PostLaunchParameters, v => _config.PostLaunchParameters = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether debug logs are enabled.
        /// </summary>
        public bool EnableDebugLogs
        {
            get => _config.EnableDebugLogs;
            set => Set(() => _config.EnableDebugLogs, v => _config.EnableDebugLogs = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the executable run before the service process stops.
        /// </summary>
        public string? PreStopExecutablePath
        {
            get => _config.PreStopExecutablePath;
            set => Set(() => _config.PreStopExecutablePath, v => _config.PreStopExecutablePath = v, value);
        }

        /// <summary>
        /// Gets or sets the working directory of the pre-stop executable.
        /// </summary>
        public string? PreStopStartupDirectory
        {
            get => _config.PreStopStartupDirectory;
            set => Set(() => _config.PreStopStartupDirectory, v => _config.PreStopStartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets the command line parameters passed to the pre-stop executable.
        /// </summary>
        public string? PreStopParameters
        {
            get => _config.PreStopParameters;
            set => Set(() => _config.PreStopParameters, v => _config.PreStopParameters = v, value);
        }

        /// <summary>
        /// Gets or sets the pre-stop timeout in seconds.
        /// </summary>
        public string? PreStopTimeoutSeconds
        {
            get => _config.PreStopTimeoutSeconds;
            set => Set(() => _config.PreStopTimeoutSeconds, v => _config.PreStopTimeoutSeconds = v, value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether to log pre-stop failure as error.
        /// </summary>
        public bool PreStopLogAsError
        {
            get => _config.PreStopLogAsError;
            set => Set(() => _config.PreStopLogAsError, v => _config.PreStopLogAsError = v, value);
        }

        /// <summary>
        /// Gets or sets the path to the executable run after the service process stops.
        /// </summary>
        public string? PostStopExecutablePath
        {
            get => _config.PostStopExecutablePath;
            set => Set(() => _config.PostStopExecutablePath, v => _config.PostStopExecutablePath = v, value);
        }

        /// <summary>
        /// Gets or sets the working directory of the post-stop executable.
        /// </summary>
        public string? PostStopStartupDirectory
        {
            get => _config.PostStopStartupDirectory;
            set => Set(() => _config.PostStopStartupDirectory, v => _config.PostStopStartupDirectory = v, value);
        }

        /// <summary>
        /// Gets or sets the command line parameters passed to the post-stop executable.
        /// </summary>
        public string? PostStopParameters
        {
            get => _config.PostStopParameters;
            set => Set(() => _config.PostStopParameters, v => _config.PostStopParameters = v, value);
        }

        #endregion

        #region Commands

        /// <summary>
        /// Command to browse and select the executable process path.
        /// </summary>
        public ICommand BrowseExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the startup directory.
        /// </summary>
        public ICommand BrowseStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to browse and select the standard output file path.
        /// </summary>
        public ICommand BrowseStdoutPathCommand { get; }

        /// <summary>
        /// Command to browse and select the standard error file path.
        /// </summary>
        public ICommand BrowseStderrPathCommand { get; }

        /// <summary>
        /// Command to install the configured service.
        /// </summary>
        public IAsyncCommand InstallCommand { get; }

        /// <summary>
        /// Command to uninstall the service.
        /// </summary>
        public IAsyncCommand UninstallCommand { get; }

        /// <summary>
        /// Command to start the service.
        /// </summary>
        public IAsyncCommand StartCommand { get; }

        /// <summary>
        /// Command to stop the service.
        /// </summary>
        public IAsyncCommand StopCommand { get; }

        /// <summary>
        /// Command to restart the service.
        /// </summary>
        public IAsyncCommand RestartCommand { get; }

        /// <summary>
        /// Command to browse and select the failure program path.
        /// </summary>
        public ICommand BrowseFailureProgramExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the failure program startup directory.
        /// </summary>
        public ICommand BrowseFailureProgramStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-launch executable process path.
        /// </summary>
        public ICommand BrowsePreLaunchExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-launch startup directory.
        /// </summary>
        public ICommand BrowsePreLaunchStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-launch standard output file path.
        /// </summary>
        public ICommand BrowsePreLaunchStdoutPathCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-launch error output file path.
        /// </summary>
        public ICommand BrowsePreLaunchStderrPathCommand { get; }

        /// <summary>
        /// Command to export XML configuration file.
        /// </summary>
        public IAsyncCommand ExportXmlCommand { get; }

        /// <summary>
        /// Command to export JSON configuration file.
        /// </summary>
        public IAsyncCommand ExportJsonCommand { get; }

        /// <summary>
        /// Command to browse and import an XML configuration file.
        /// </summary>
        public IAsyncCommand ImportXmlCommand { get; }

        /// <summary>
        /// Command to browse and import a JSON configuration file.
        /// </summary>
        public IAsyncCommand ImportJsonCommand { get; }

        /// <summary>
        /// Command to open Servy Manager to manage services.
        /// </summary>
        public IAsyncCommand ManagerCommand { get; }

        /// <summary>
        /// Command to open documentation.
        /// </summary>
        public IAsyncCommand OpenDocumentationCommand { get; }

        /// <summary>
        /// Command to open the list of runtime variables wiki page.
        /// </summary>
        public IAsyncCommand OpenRuntimeVariablesLinkCommand { get; }

        /// <summary>
        /// Command to check for updates.
        /// </summary>
        public IAsyncCommand CheckUpdatesCommand { get; }

        /// <summary>
        /// Command to open about dialog.
        /// </summary>
        public IAsyncCommand OpenAboutDialogCommand { get; }

        /// <summary>
        /// Command to switch the display language; the parameter is the <see cref="AppLanguage"/> value.
        /// </summary>
        public IAsyncCommand SetLanguageCommand { get; }

        /// <summary>
        /// Gets whether the language menu follows the Windows display language.
        /// </summary>
        public bool IsSystemLanguageSelected => _language == AppLanguage.System;

        /// <summary>
        /// Gets whether the language menu selects English.
        /// </summary>
        public bool IsEnglishSelected => _language == AppLanguage.English;

        /// <summary>
        /// Gets whether the language menu selects Simplified Chinese.
        /// </summary>
        public bool IsChineseSimplifiedSelected => _language == AppLanguage.ChineseSimplified;

        /// <summary>
        /// Gets whether the language menu selects French.
        /// </summary>
        public bool IsFrenchSelected => _language == AppLanguage.French;

        /// <summary>
        /// Gets whether the language menu selects German.
        /// </summary>
        public bool IsGermanSelected => _language == AppLanguage.German;

        /// <summary>
        /// Gets whether the language menu selects Spanish.
        /// </summary>
        public bool IsSpanishSelected => _language == AppLanguage.Spanish;

        /// <summary>
        /// Gets whether the language menu selects Japanese.
        /// </summary>
        public bool IsJapaneseSelected => _language == AppLanguage.Japanese;

        /// <summary>
        /// Gets whether the language menu selects Italian.
        /// </summary>
        public bool IsItalianSelected => _language == AppLanguage.Italian;

        /// <summary>
        /// Gets whether the language menu selects European Portuguese.
        /// </summary>
        public bool IsPortuguesePortugalSelected => _language == AppLanguage.PortuguesePortugal;

        /// <summary>
        /// Gets whether the language menu selects Brazilian Portuguese.
        /// </summary>
        public bool IsPortugueseBrazilSelected => _language == AppLanguage.PortugueseBrazil;

        /// <summary>
        /// Gets whether the language menu selects Korean.
        /// </summary>
        public bool IsKoreanSelected => _language == AppLanguage.Korean;

        /// <summary>
        /// Gets whether the language menu selects Traditional Chinese.
        /// </summary>
        public bool IsTraditionalChineseSelected => _language == AppLanguage.TraditionalChinese;

        /// <summary>
        /// Gets the language stored in the settings file, read when the view model is created and updated by
        /// <see cref="SetLanguageCommand"/>, which restarts the application to apply it.
        /// </summary>
        public AppLanguage Language => _language;

        /// <summary>
        /// Gets or sets the full path of the settings file the language is stored in.
        /// </summary>
        public string LanguageSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Command to switch the color theme; the parameter is the <see cref="AppTheme"/> value.
        /// </summary>
        public IAsyncCommand SetThemeCommand { get; }

        /// <summary>
        /// Gets whether the theme menu follows the Windows app mode.
        /// </summary>
        public bool IsSystemThemeSelected => _theme == AppTheme.System;

        /// <summary>
        /// Gets whether the theme menu selects the light theme.
        /// </summary>
        public bool IsLightThemeSelected => _theme == AppTheme.Light;

        /// <summary>
        /// Gets whether the theme menu selects the dark theme.
        /// </summary>
        public bool IsDarkThemeSelected => _theme == AppTheme.Dark;

        /// <summary>
        /// Gets the theme stored in the settings file, read when the view model is created and updated by
        /// <see cref="SetThemeCommand"/>, which restarts the application to apply it.
        /// </summary>
        public AppTheme Theme => _theme;

        /// <summary>
        /// Gets or sets the full path of the settings file the theme is stored in.
        /// </summary>
        public string ThemeSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Command of the checkable Settings &gt; Show Info Dialogs menu item: turns the information dialogs shown after
        /// a service state change on or off, for this application and the other one, and restarts the application
        /// once the user confirmed the restart.
        /// </summary>
        public IAsyncCommand ToggleShowInfoDialogsCommand { get; }

        /// <summary>
        /// Gets whether the information dialogs shown after a service state change are on: the
        /// <see cref="InfoDialogSettings.SettingKey"/> setting read when the view model is created, updated by
        /// <see cref="ToggleShowInfoDialogsCommand"/>, which restarts the application to apply it.
        /// </summary>
        public bool ShowInfoDialogs => _showInfoDialogs;

        /// <summary>
        /// Gets or sets the full path of the settings file the <see cref="InfoDialogSettings.SettingKey"/> setting is stored in.
        /// </summary>
        public string InfoDialogSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the action that puts a <see cref="ShowInfoDialogs"/> value into force for the running
        /// application; by default it sets <see cref="InfoDialogSettings.IsEnabled"/>.
        /// </summary>
        public Action<bool> ApplyShowInfoDialogs { get; set; } = value => InfoDialogSettings.IsEnabled = value;

        /// <summary>
        /// Gets or sets the action that restarts the application after the language, the theme or the
        /// <see cref="ShowInfoDialogs"/> setting was changed.
        /// </summary>
        public Action RestartApplication { get; set; } = Servy.UI.Helpers.AppRestarter.Restart;

        /// <summary>
        /// Command to clear the form fields.
        /// </summary>
        public IAsyncCommand ClearFormCommand { get; }

        /// <summary>
        /// Command to browse and select the post-launch executable process path.
        /// </summary>
        public ICommand BrowsePostLaunchExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the post-launch startup directory.
        /// </summary>
        public ICommand BrowsePostLaunchStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-stop executable process path.
        /// </summary>
        public ICommand BrowsePreStopExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the pre-stop startup directory.
        /// </summary>
        public ICommand BrowsePreStopStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to browse and select the post-stop executable process path.
        /// </summary>
        public ICommand BrowsePostStopExecutablePathCommand { get; }

        /// <summary>
        /// Command to browse and select the post-stop startup directory.
        /// </summary>
        public ICommand BrowsePostStopStartupDirectoryCommand { get; }

        /// <summary>
        /// Command to show recovery action help.
        /// </summary>
        public IAsyncCommand ShowRecoveryActionHelpCommand { get; }

        /// <summary>
        /// Command to show help for preserving the service state across system reboots.
        /// </summary>
        public IAsyncCommand ShowPreserveServiceStateHelpCommand { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class with the specified services.
        /// </summary>
        /// <param name="dialogService">Service to open file and folder dialogs.</param>
        /// <param name="serviceCommands">Service commands to manage Windows services.</param>
        /// <param name="messageBoxService">Service to show message dialogs.</param>
        /// <param name="serviceRepository">Service Repository.</param>
        /// <param name="helpService">Help service.</param>
        /// <param name="appConfig">Application configuration.</param>
        /// <param name="passwordPromptService">Service to ask for the log on password when Install finds Confirm Password empty.</param>
        /// <param name="currentUserService">Service to tell whether the service's User Account is the Windows user running Servy.</param>
        public MainViewModel(
            IFileDialogService dialogService,
            IServiceCommands serviceCommands,
            IMessageBoxService messageBoxService,
            IServiceRepository serviceRepository,
            IHelpService helpService,
            IAppConfiguration appConfig,
            IPasswordPromptService passwordPromptService,
            ICurrentUserService currentUserService
            )
        {
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            ServiceCommands = serviceCommands ?? throw new ArgumentNullException(nameof(serviceCommands));
            _messageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _helpService = helpService ?? throw new ArgumentNullException(nameof(helpService));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _passwordPromptService = passwordPromptService ?? throw new ArgumentNullException(nameof(passwordPromptService));
            _currentUserService = currentUserService ?? throw new ArgumentNullException(nameof(currentUserService));

            // Initialize defaults
            ResetToDefaults();

            // Commands
            BrowseExecutablePathCommand = new RelayCommand<object>(_ => BrowseExecutablePath());
            BrowseStartupDirectoryCommand = new RelayCommand<object>(_ => BrowseStartupDirectory());
            BrowseStdoutPathCommand = new RelayCommand<object>(_ => BrowseStdoutPath());
            BrowseStderrPathCommand = new RelayCommand<object>(_ => BrowseStderrPath());

            InstallCommand = new AsyncCommand(InstallServiceAsync, _ => !IsBusy, name: nameof(InstallCommand));
            UninstallCommand = new AsyncCommand(UninstallServiceAsync, _ => !IsBusy, name: nameof(UninstallCommand));
            StartCommand = new AsyncCommand(StartServiceAsync, _ => !IsBusy, name: nameof(StartCommand));
            StopCommand = new AsyncCommand(StopServiceAsync, _ => !IsBusy, name: nameof(StopCommand));
            RestartCommand = new AsyncCommand(RestartServiceAsync, _ => !IsBusy, name: nameof(RestartCommand));

            ManagerCommand = new AsyncCommand(OpenManagerAsync, _ => !IsBusy, name: nameof(ManagerCommand));

            ExportXmlCommand = new AsyncCommand(ExportXmlConfigAsync, _ => !IsBusy, name: nameof(ExportXmlCommand));
            ExportJsonCommand = new AsyncCommand(ExportJsonConfigAsync, _ => !IsBusy, name: nameof(ExportJsonCommand));
            ImportXmlCommand = new AsyncCommand(ImportXmlConfigAsync, _ => !IsBusy, name: nameof(ImportXmlCommand));
            ImportJsonCommand = new AsyncCommand(ImportJsonConfigAsync, _ => !IsBusy, name: nameof(ImportJsonCommand));

            BrowseFailureProgramExecutablePathCommand = new RelayCommand<object>(_ => BrowseFailureProgramExecutablePath());
            BrowseFailureProgramStartupDirectoryCommand = new RelayCommand<object>(_ => BrowseFailureProgramStartupDirectory());

            BrowsePreLaunchExecutablePathCommand = new RelayCommand<object>(_ => BrowsePreLaunchExecutablePath());
            BrowsePreLaunchStartupDirectoryCommand = new RelayCommand<object>(_ => BrowsePreLaunchStartupDirectory());
            BrowsePreLaunchStdoutPathCommand = new RelayCommand<object>(_ => BrowsePreLaunchStdoutPath());
            BrowsePreLaunchStderrPathCommand = new RelayCommand<object>(_ => BrowsePreLaunchStderrPath());

            BrowsePostLaunchExecutablePathCommand = new RelayCommand<object>(_ => BrowsePostLaunchExecutablePath());
            BrowsePostLaunchStartupDirectoryCommand = new RelayCommand<object>(_ => BrowsePostLaunchStartupDirectory());

            BrowsePreStopExecutablePathCommand = new RelayCommand<object>(_ => BrowsePreStopExecutablePath());
            BrowsePreStopStartupDirectoryCommand = new RelayCommand<object>(_ => BrowsePreStopStartupDirectory());

            BrowsePostStopExecutablePathCommand = new RelayCommand<object>(_ => BrowsePostStopExecutablePath());
            BrowsePostStopStartupDirectoryCommand = new RelayCommand<object>(_ => BrowsePostStopStartupDirectory());

            OpenDocumentationCommand = new AsyncCommand(OpenDocumentationAsync, name: nameof(OpenDocumentationCommand));
            OpenRuntimeVariablesLinkCommand = new AsyncCommand(OpenRuntimeVariablesLinkAsync, name: nameof(OpenRuntimeVariablesLinkCommand));
            CheckUpdatesCommand = new AsyncCommand(CheckUpdatesAsync, name: nameof(CheckUpdatesCommand));
            OpenAboutDialogCommand = new AsyncCommand(OpenAboutDialogAsync, name: nameof(OpenAboutDialogCommand));
            SetLanguageCommand = new AsyncCommand(SetLanguageAsync, name: nameof(SetLanguageCommand));
            SetThemeCommand = new AsyncCommand(SetThemeAsync, name: nameof(SetThemeCommand));
            ToggleShowInfoDialogsCommand = new AsyncCommand(ToggleShowInfoDialogsAsync, name: nameof(ToggleShowInfoDialogsCommand));

            ShowRecoveryActionHelpCommand = new AsyncCommand(ShowRecoveryActionHelpAsync, name: nameof(ShowRecoveryActionHelpCommand));
            ShowPreserveServiceStateHelpCommand = new AsyncCommand(ShowPreserveServiceStateHelpAsync, name: nameof(ShowPreserveServiceStateHelpCommand));

            ClearFormCommand = new AsyncCommand(ClearFormAsync, _ => !IsBusy, name: nameof(ClearFormCommand));

            LanguageSettingsPath = System.IO.Path.Combine(AppFoldersHelper.GetAppDirectory(), App.AppSettingsFileName);
            _language = StartupCulture.ReadLanguage(LanguageSettingsPath);
            ThemeSettingsPath = LanguageSettingsPath;
            _theme = ThemeManager.ReadTheme(ThemeSettingsPath);
            InfoDialogSettingsPath = LanguageSettingsPath;
            _showInfoDialogs = InfoDialogSettings.Read(InfoDialogSettingsPath);
            ApplyShowInfoDialogs(_showInfoDialogs);

            IsManagerAppAvailable = _appConfig.IsManagerAppAvailable;
            _appConfig.PropertyChanged += AppConfig_PropertyChanged;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class for design-time data.
        /// </summary>
        public MainViewModel() : this(
            new UI.Design.DesignTimeFileDialogService(),
            new DesignTimeServiceCommands(),
            new UI.Design.DesignTimeMessageBoxService(),
            new UI.Design.DesignTimeServiceRepository(),
            new UI.Design.DesignTimeHelpService(),
            new DesignTimeAppConfig(),
            new DesignTimePasswordPromptService(),
            new CurrentUserService()
            )
        {
            // Intentionally empty: the chained constructor supplies design-time stubs for all dependencies.
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// PropertyChanged event handler to capture dynamically updated settings from the application.
        /// </summary>
        private void AppConfig_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IAppConfiguration.IsManagerAppAvailable) && sender is IAppConfiguration cfg)
            {
                IsManagerAppAvailable = cfg.IsManagerAppAvailable;
            }
        }

        /// <summary>
        /// Resets all fields to their default values.
        /// </summary>
        private void ResetToDefaults()
        {
            ServiceName = string.Empty;
            ServiceDisplayName = string.Empty;
            ServiceDescription = string.Empty;
            ExecutablePath = string.Empty;
            StartupDirectory = string.Empty;
            Parameters = string.Empty;
            SelectedStartupType = DefaultStartupType;
            PreserveServiceState = DefaultPreserveServiceState;
            SelectedPreservedStartupType = DefaultPreservedStartupType;
            SelectedProcessPriority = DefaultProcessPriority;
            CpuAffinity = string.Empty;
            EnableConsoleUI = DefaultEnableConsoleUI;
            EnableSizeRotation = DefaultEnableSizeRotation;
            RotationSize = DefaultRotationSizeMB.ToString();
            MaxRotations = DefaultMaxRotations.ToString();
            EnableDateRotation = DefaultEnableDateRotation;
            SelectedDateRotationType = DefaultDateRotationType;
            StdoutPath = string.Empty;
            StderrPath = string.Empty;
            EnableHealthMonitoring = DefaultEnableHealthMonitoring;
            SelectedRecoveryAction = DefaultRecoveryAction;
            RecoveryOnCleanExit = DefaultRecoveryOnCleanExit;
            UseLocalTimeForRotation = DefaultUseLocalTimeForRotation;
            HeartbeatInterval = DefaultHeartbeatInterval.ToString();
            MaxFailedChecks = DefaultMaxFailedChecks.ToString();
            MaxRestartAttempts = DefaultMaxRestartAttempts.ToString();
            HeartbeatUrl = string.Empty;
            HeartbeatUrlTimeoutSeconds = DefaultHeartbeatUrlTimeoutSeconds.ToString();
            EnableHeartbeatUrlFlags = DefaultEnableHeartbeatUrlFlags;
            FailureProgramExecutablePath = string.Empty;
            FailureProgramStartupDirectory = string.Empty;
            FailureProgramParameters = string.Empty;

            EnvironmentVariables = string.Empty;
            AllowOverriddenRuntimeVars = DefaultAllowOverriddenRuntimeVars;
            ServiceDependencies = string.Empty;

            RunAsLocalSystem = DefaultRunAsLocalSystem;
            UserAccount = string.Empty;
            Password = string.Empty;
            ConfirmPassword = string.Empty;
            _loadedLogOn = null;

            PreLaunchExecutablePath = string.Empty;
            PreLaunchStartupDirectory = string.Empty;
            PreLaunchParameters = string.Empty;
            PreLaunchEnvironmentVariables = string.Empty;
            PreLaunchStdoutPath = string.Empty;
            PreLaunchStderrPath = string.Empty;
            PreLaunchTimeoutSeconds = DefaultPreLaunchTimeoutSeconds.ToString();
            PreLaunchRetryAttempts = DefaultPreLaunchRetryAttempts.ToString();
            PreLaunchIgnoreFailure = DefaultPreLaunchIgnoreFailure;

            PostLaunchExecutablePath = string.Empty;
            PostLaunchStartupDirectory = string.Empty;
            PostLaunchParameters = string.Empty;

            EnableDebugLogs = DefaultEnableDebugLogs;

            StartTimeout = DefaultStartTimeout.ToString();
            StopTimeout = DefaultStopTimeout.ToString();

            // Pre-Stop
            PreStopExecutablePath = string.Empty;
            PreStopStartupDirectory = string.Empty;
            PreStopParameters = string.Empty;
            PreStopTimeoutSeconds = DefaultPreStopTimeoutSeconds.ToString();
            PreStopLogAsError = DefaultPreStopLogAsError;

            // Post-Stop
            PostStopExecutablePath = string.Empty;
            PostStopStartupDirectory = string.Empty;
            PostStopParameters = string.Empty;
        }

        /// <summary>
        /// Compares the current property value with a new value. If they are different, updates
        /// the property and raises the <see cref="PropertyChanged"/> event.
        /// </summary>
        /// <typeparam name="T">The type of the property.</typeparam>
        /// <param name="getValue">A delegate to retrieve the current property value.</param>
        /// <param name="setValue">A delegate to update the property value.</param>
        /// <param name="value">The new value to assign.</param>
        /// <param name="propertyName">The name of the property (automatically populated via CallerMemberName).</param>
        /// <returns>True if the value changed and notification was sent; otherwise false.</returns>
        private bool Set<T>(Func<T> getValue, Action<T> setValue, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(getValue(), value)) return false;

            setValue(value);
            OnPropertyChanged(propertyName);
            return true;
        }

        #endregion

        #region Dialog Command Handlers

        /// <summary>
        /// Executes a file or folder dialog and assigns the resulting path to a property if the selection is valid.
        /// </summary>
        /// <param name="dialogAction">A function that invokes the specific <see cref="IFileDialogService"/> method (e.g., OpenExecutable or OpenFolder).</param>
        /// <param name="propertySetter">An action that assigns the returned string to the target ViewModel property.</param>
        /// <remarks>
        /// This helper encapsulates the common pattern of checking for null or empty strings
        /// before updating configuration properties, ensuring that user cancellation of a dialog
        /// does not overwrite existing valid paths.
        /// </remarks>
        private void BrowseAndAssign(Func<string?> dialogAction, Action<string> propertySetter)
        {
            var result = dialogAction();
            if (!string.IsNullOrEmpty(result)) propertySetter(result);
        }

        /// <summary>
        /// Opens a dialog to browse for an executable file and sets <see cref="ExecutablePath"/>.
        /// </summary>
        private void BrowseExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => ExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a folder and sets <see cref="StartupDirectory"/>.
        /// </summary>
        private void BrowseStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => StartupDirectory = v);

        /// <summary>
        /// Opens a dialog to select a file path for standard output redirection.
        /// </summary>
        private void BrowseStdoutPath() => BrowseAndAssign(() => _dialogService.SaveFile(Strings.Dialog_SelectStdoutFile), v => StdoutPath = v);

        /// <summary>
        /// Opens a dialog to select a file path for standard error redirection.
        /// </summary>
        private void BrowseStderrPath() => BrowseAndAssign(() => _dialogService.SaveFile(Strings.Dialog_SelectStderrFile), v => StderrPath = v);

        /// <summary>
        /// Opens a dialog to browse for a failure program file and sets <see cref="FailureProgramExecutablePath"/>.
        /// </summary>
        private void BrowseFailureProgramExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => FailureProgramExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a folder and sets <see cref="FailureProgramStartupDirectory"/>.
        /// </summary>
        private void BrowseFailureProgramStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => FailureProgramStartupDirectory = v);

        /// <summary>
        /// Opens a dialog to browse for a pre-launch executable file and sets <see cref="PreLaunchExecutablePath"/>.
        /// </summary>
        private void BrowsePreLaunchExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => PreLaunchExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a folder and sets <see cref="PreLaunchStartupDirectory"/>.
        /// </summary>
        private void BrowsePreLaunchStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => PreLaunchStartupDirectory = v);

        /// <summary>
        /// Opens a dialog to select a file path for pre-launch standard output redirection.
        /// </summary>
        private void BrowsePreLaunchStdoutPath() => BrowseAndAssign(() => _dialogService.SaveFile(Strings.Dialog_SelectStdoutFile), v => PreLaunchStdoutPath = v);

        /// <summary>
        /// Opens a dialog to select a file path for pre-launch standard error redirection.
        /// </summary>
        private void BrowsePreLaunchStderrPath() => BrowseAndAssign(() => _dialogService.SaveFile(Strings.Dialog_SelectStderrFile), v => PreLaunchStderrPath = v);

        /// <summary>
        /// Opens a dialog to browse for a post-launch executable file and sets <see cref="PostLaunchExecutablePath"/>.
        /// </summary>
        private void BrowsePostLaunchExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => PostLaunchExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a folder and sets <see cref="PostLaunchStartupDirectory"/>.
        /// </summary>
        private void BrowsePostLaunchStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => PostLaunchStartupDirectory = v);

        /// <summary>
        /// Opens a dialog to browse for a pre-stop executable file and sets <see cref="PreStopExecutablePath"/>.
        /// </summary>
        private void BrowsePreStopExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => PreStopExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a pre-stop folder and sets <see cref="PreStopStartupDirectory"/>.
        /// </summary>
        private void BrowsePreStopStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => PreStopStartupDirectory = v);

        /// <summary>
        /// Opens a dialog to browse for a post-stop executable file and sets <see cref="PostStopExecutablePath"/>.
        /// </summary>
        private void BrowsePostStopExecutablePath() => BrowseAndAssign(() => _dialogService.OpenExecutable(), v => PostStopExecutablePath = v);

        /// <summary>
        /// Opens a dialog to browse for a post-stop folder and sets <see cref="PostStopStartupDirectory"/>.
        /// </summary>
        private void BrowsePostStopStartupDirectory() => BrowseAndAssign(() => _dialogService.OpenFolder(), v => PostStopStartupDirectory = v);

        #endregion

        #region Service Command Handlers

        /// <summary>
        /// Resets the <see cref="IsBusy"/> property to false.
        /// </summary>
        private void ResetIsBusy()
        {
            IsBusy = false;
        }

        /// <summary>
        /// Runs an asynchronous command body with <see cref="IsBusy"/> raised for its duration.
        /// </summary>
        /// <param name="operation">The asynchronous command body to execute.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        private async Task RunBusyAsync(Func<Task> operation)
        {
            try
            {
                IsBusy = true;
                await operation();
            }
            finally
            {
                ResetIsBusy();
            }
        }

        /// <summary>
        /// Snapshots the form data on the UI thread and invokes <see cref="IServiceCommands.InstallServiceAsync"/> on a background thread.
        /// When <see cref="RequiresPasswordPrompt"/> holds, the log on password is asked for first: a confirmed answer
        /// fills <see cref="Password"/> and <see cref="ConfirmPassword"/>, a canceled prompt ends the command without installing.
        /// When <see cref="CanKeepStoredPassword"/> holds instead, neither the prompt nor the password confirmation is
        /// required: the stored password held in <see cref="Password"/> is installed again unchanged.
        /// A successful install clears <see cref="ConfirmPassword"/> and records the installed log on values, so that the
        /// form is treated like a service loaded for editing; a failed install changes neither.
        /// </summary>
        private Task InstallServiceAsync(object? parameter) => RunBusyAsync(async () =>
        {
            var keepStoredPassword = CanKeepStoredPassword();
            if (!keepStoredPassword && RequiresPasswordPrompt())
            {
                var password = await _passwordPromptService.PromptForPasswordAsync(UserAccount!.Trim());
                if (password == null)
                {
                    return;
                }

                Password = password;
                ConfirmPassword = password;
            }

            var dto = ModelToServiceDto();
            var confirmPassword = keepStoredPassword ? Password : ConfirmPassword;
            var runAsLocalSystem = RunAsLocalSystem;
            var success = await Task.Run(() => ServiceCommands.InstallServiceAsync(dto, confirmPassword, runAsLocalSystem));
            if (success)
            {
                ConfirmPassword = string.Empty;

                // From the installed snapshot, not from the form: the fields may have changed while the install ran.
                _loadedLogOn = LoadedLogOn.Create(runAsLocalSystem, dto.Name, dto.UserAccount, dto.Password);
            }
        });

        /// <summary>
        /// Determines whether Install must ask for the log on password instead of failing with a password mismatch:
        /// the service runs as a user account (not LocalSystem), that account needs a password (it is not a built-in,
        /// virtual or IIS AppPool identity, nor a managed service account ending in '$'), <see cref="Password"/> is
        /// filled and <see cref="ConfirmPassword"/> is empty. This is the state the form is left in after a service
        /// is loaded for editing, because <see cref="BindServiceDtoToModel"/> clears <see cref="ConfirmPassword"/>.
        /// </summary>
        /// <returns><c>true</c> if the password prompt must be shown; otherwise, <c>false</c>.</returns>
        private bool RequiresPasswordPrompt()
        {
            if (RunAsLocalSystem || string.IsNullOrWhiteSpace(UserAccount))
            {
                return false;
            }

            var account = UserAccount!.Trim();
            if (ServiceAccounts.IsBuiltInServiceAccount(account) || account.EndsWith("$", StringComparison.Ordinal))
            {
                return false;
            }

            return !string.IsNullOrEmpty(Password) && string.IsNullOrEmpty(ConfirmPassword);
        }

        /// <summary>
        /// Determines whether Install may keep the stored password without asking for it again: the form holds a
        /// service loaded for editing by <see cref="LoadServiceConfigurationAsync"/> or installed successfully by
        /// <see cref="InstallServiceAsync"/> (not a new service that is not installed yet, not an imported
        /// configuration), the service name and the user account are the ones that were loaded or installed, the service
        /// still runs as that user account (not LocalSystem), <see cref="Password"/> still holds the stored password,
        /// <see cref="ConfirmPassword"/> is empty, and <see cref="ICurrentUserService.IsCurrentUser"/> reports the
        /// account as the Windows user running Servy.
        /// </summary>
        /// <returns><c>true</c> if the stored password is kept; otherwise, <c>false</c>.</returns>
        private bool CanKeepStoredPassword()
        {
            var loaded = _loadedLogOn;
            if (loaded == null || RunAsLocalSystem)
            {
                return false;
            }

            if (!string.Equals(ServiceName?.Trim(), loaded.ServiceName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(UserAccount?.Trim(), loaded.UserAccount, StringComparison.Ordinal))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(ConfirmPassword) || !string.Equals(Password ?? string.Empty, loaded.Password, StringComparison.Ordinal))
            {
                return false;
            }

            return _currentUserService.IsCurrentUser(loaded.UserAccount);
        }

        /// <summary>
        /// Calls <see cref="IServiceCommands.UninstallServiceAsync"/> for the current <see cref="ServiceName"/>.
        /// </summary>
        private Task UninstallServiceAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.UninstallServiceAsync(ServiceName)));

        /// <summary>
        /// Calls <see cref="IServiceCommands.StartServiceAsync"/> for the current <see cref="ServiceName"/>.
        /// </summary>
        private Task StartServiceAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.StartServiceAsync(ServiceName)));

        /// <summary>
        /// Calls <see cref="IServiceCommands.StopServiceAsync"/> for the current <see cref="ServiceName"/>.
        /// </summary>
        private Task StopServiceAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.StopServiceAsync(ServiceName)));

        /// <summary>
        /// Calls <see cref="IServiceCommands.RestartServiceAsync"/> for the current <see cref="ServiceName"/>.
        /// </summary>
        private Task RestartServiceAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.RestartServiceAsync(ServiceName)));

        /// <summary>
        /// Calls <see cref="IServiceCommands.OpenManagerAsync"/> to open the Servy Manager application.
        /// </summary>
        private Task OpenManagerAsync(object? parameter) => RunBusyAsync(() => ServiceCommands.OpenManagerAsync());

        #endregion

        #region Form Command Handlers

        /// <summary>
        /// Clears all form fields and resets to default values.
        /// </summary>
        private Task ClearFormAsync(object? parameter) => RunBusyAsync(async () =>
        {
            // Ask for confirmation before clearing everything
            bool confirm = await _messageBoxService.ShowConfirmAsync(Strings.Confirm_ClearAll, UiAppConfig.Caption);

            if (!confirm)
                return;

            // Clear all fields
            ResetToDefaults();
        });

        #endregion

        #region Import/Export Command Handlers

        /// <summary>
        /// Exports the current service configuration to an XML file selected by the user.
        /// </summary>
        private Task ExportXmlConfigAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.ExportXmlConfigAsync(ConfirmPassword)));

        /// <summary>
        /// Exports the current service configuration to a JSON file selected by the user.
        /// </summary>
        private Task ExportJsonConfigAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.ExportJsonConfigAsync(ConfirmPassword)));

        /// <summary>
        /// Opens a file dialog to select an XML configuration file for a service,
        /// validates the XML against the expected <see cref="ServiceDto"/> structure,
        /// and maps the values to the main view model.
        /// Shows an error message if the XML is invalid, deserialization fails, or any exception occurs.
        /// </summary>
        private Task ImportXmlConfigAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.ImportXmlConfigAsync()));

        /// <summary>
        /// Opens a file dialog to select a JSON configuration file for a service,
        /// validates the JSON against the expected <see cref="ServiceDto"/> structure,
        /// and maps the values to the main view model.
        /// Shows an error message if the JSON is invalid, deserialization fails, or any exception occurs.
        /// </summary>
        private Task ImportJsonConfigAsync(object? parameter) => RunBusyAsync(() => Task.Run(() => ServiceCommands.ImportJsonConfigAsync()));

        #endregion

        #region Help/Updates/About Commands

        /// <summary>
        /// Opens the Servy documentation page in the default browser.
        /// </summary>
        private async Task OpenDocumentationAsync(object? parameter)
        {
            await _helpService.OpenDocumentationAsync(UiAppConfig.Caption);
        }

        /// <summary>
        /// Opens the Servy protected runtime variables documentation page in the default browser.
        /// </summary>
        private async Task OpenRuntimeVariablesLinkAsync(object? parameter)
        {
            await ServiceCommands.OpenRuntimeVariablesLinkAsync();
        }

        /// <summary>
        /// Checks for the latest Servy release on GitHub and prompts the user if an update is available.
        /// If a newer version exists, opens the latest release page in the default browser; otherwise shows an informational message.
        /// </summary>
        private async Task CheckUpdatesAsync(object? parameter)
        {
            await _helpService.CheckUpdatesAsync(UiAppConfig.Caption);
        }

        /// <summary>
        /// Displays the "About Servy" dialog with version and copyright information.
        /// </summary>
        private async Task OpenAboutDialogAsync(object? parameter)
        {
            await _helpService.OpenAboutDialogAsync(
                string.Format(Strings.Text_About,
                    Core.Config.AppConfig.Version,
                    Helper.GetBuiltWithFramework(),
                    DateTime.Now.Year),
                UiAppConfig.Caption);
        }

        /// <summary>
        /// Asks the user to confirm the restart, then stores the language chosen in the menu and restarts.
        /// </summary>
        /// <param name="parameter">The <see cref="AppLanguage"/> value of the menu item.</param>
        private async Task SetLanguageAsync(object? parameter)
        {
            var selected = await LanguageSwitcher.ChangeAsync(LanguageSettingsPath, _language, parameter, _messageBoxService, UiAppConfig.Caption, false, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _language = selected;
            OnPropertyChanged(nameof(Language));
            OnPropertyChanged(nameof(IsSystemLanguageSelected));
            OnPropertyChanged(nameof(IsEnglishSelected));
            OnPropertyChanged(nameof(IsChineseSimplifiedSelected));
            OnPropertyChanged(nameof(IsFrenchSelected));
            OnPropertyChanged(nameof(IsGermanSelected));
            OnPropertyChanged(nameof(IsSpanishSelected));
            OnPropertyChanged(nameof(IsJapaneseSelected));
            OnPropertyChanged(nameof(IsItalianSelected));
            OnPropertyChanged(nameof(IsPortuguesePortugalSelected));
            OnPropertyChanged(nameof(IsPortugueseBrazilSelected));
            OnPropertyChanged(nameof(IsKoreanSelected));
            OnPropertyChanged(nameof(IsTraditionalChineseSelected));
        }

        /// <summary>
        /// Asks the user to confirm the restart, then stores the theme chosen in the menu and restarts.
        /// </summary>
        /// <param name="parameter">The <see cref="AppTheme"/> value of the menu item.</param>
        private async Task SetThemeAsync(object? parameter)
        {
            var selected = await ThemeSwitcher.ChangeAsync(ThemeSettingsPath, _theme, parameter, _messageBoxService, UiAppConfig.Caption, false, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _theme = selected;
            OnPropertyChanged(nameof(Theme));
            OnPropertyChanged(nameof(IsSystemThemeSelected));
            OnPropertyChanged(nameof(IsLightThemeSelected));
            OnPropertyChanged(nameof(IsDarkThemeSelected));
        }

        /// <summary>
        /// Asks the user to confirm the restart, then turns the information dialogs shown after a service state change
        /// on or off, stores the choice for both applications and restarts the application. When the user
        /// declines, the stored and the in-force value do not change and the menu item falls back to the stored state.
        /// </summary>
        /// <param name="parameter">Unused.</param>
        private async Task ToggleShowInfoDialogsAsync(object? parameter)
        {
            var selected = await InfoDialogSettings.ChangeAsync(InfoDialogSettingsPath, _showInfoDialogs, !_showInfoDialogs, _messageBoxService, UiAppConfig.Caption, false, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _showInfoDialogs = selected;
            ApplyShowInfoDialogs(selected);
            OnPropertyChanged(nameof(ShowInfoDialogs));
        }

        /// <summary>
        /// Displays a message box with information about recovery actions.
        /// </summary>
        private async Task ShowRecoveryActionHelpAsync(object? parameter)
        {
            await _messageBoxService.ShowInfoAsync(Strings.Info_RecoveryAction, UiAppConfig.Caption);
        }

        /// <summary>
        /// Displays a message box with information about preserving the service state across system reboots.
        /// </summary>
        /// <param name="parameter">The command parameter (unused).</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        private async Task ShowPreserveServiceStateHelpAsync(object? parameter)
        {
            await _messageBoxService.ShowInfoAsync(Strings.Info_PreserveServiceState, UiAppConfig.Caption);
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Load current service configuration based on windows service name.
        /// </summary>
        /// <param name="serviceName">Service Name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task representing the asynchronous load operation.</returns>
        public async Task LoadServiceConfigurationAsync(string? serviceName, CancellationToken cancellationToken = default)
        {
            try
            {
                var dto = await _serviceRepository.GetByNameAsync(serviceName, decrypt: true, cancellationToken);

                if (dto == null)
                {
                    Logger.Warn($"No stored configuration found for service '{serviceName}'");
                    await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption);
                    return;
                }

                BindServiceDtoToModel(dto);
                _loadedLogOn = LoadedLogOn.Create(RunAsLocalSystem, ServiceName, UserAccount, Password);
                Logger.Info($"Loaded configuration for service '{serviceName}'");
            }
            catch (Exception ex)
            {
                Logger.Error($"Error loading configuration for service '{serviceName}'", ex);
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption);
            }
        }

        /// <summary>
        /// Populates the ViewModel's properties from a given <see cref="ServiceDto"/> instance.
        /// </summary>
        /// <param name="dto">The <see cref="ServiceDto"/> object containing the service configuration data to bind.</param>
        /// <remarks>
        /// This method maps all DTO fields to the corresponding ViewModel properties.
        /// Some fields (such as environment variables and dependencies) are transformed into
        /// display-friendly formats using <c>FormatEnvironmentVariables</c> and <c>FormatServiceDependencies</c>.
        ///
        /// For security purposes, only <see cref="Password"/> is restored from the DTO.
        /// <see cref="ConfirmPassword"/> is intentionally cleared so that any subsequent
        /// save action requires the user to re-type and re-confirm the password (on Install,
        /// through the prompt <see cref="RequiresPasswordPrompt"/> opens). The one exception is
        /// Install when <see cref="CanKeepStoredPassword"/> holds: the stored password is installed
        /// again unchanged, without being re-typed.
        /// </remarks>
        public void BindServiceDtoToModel(ServiceDto dto)
        {
            var cloned = ServiceDtoHelper.Clone(dto);
            ServiceDtoHelper.HydrateDefaults(cloned);
            var hydrated = cloned;

            // Only LoadServiceConfigurationAsync and a successful install mark the form as an existing service; an import binds here too.
            _loadedLogOn = null;

            ServiceName = hydrated.Name ?? string.Empty;
            ServiceDisplayName = hydrated.DisplayName ?? string.Empty;
            ServiceDescription = hydrated.Description ?? string.Empty;
            ExecutablePath = hydrated.ExecutablePath ?? string.Empty;
            StartupDirectory = hydrated.StartupDirectory ?? string.Empty;
            Parameters = hydrated.Parameters ?? string.Empty;

            SelectedStartupType = dto.StartupType is int st && st != (int)ServiceStartType.Unknown && Enum.IsDefined(typeof(ServiceStartType), (ServiceStartType)st)
                ? (ServiceStartType)st
                : DefaultStartupType;

            PreserveServiceState = hydrated.PreserveServiceState!.Value;
            SelectedPreservedStartupType = (ServiceStartType)hydrated.PreservedStartupType!.Value;

            SelectedProcessPriority = dto.Priority is int prio && Enum.IsDefined(typeof(ProcessPriority), (ProcessPriority)prio)
                ? (ProcessPriority)prio
                : DefaultProcessPriority;

            CpuAffinity = hydrated.CpuAffinity;
            EnableConsoleUI = hydrated.EnableConsoleUI!.Value;
            StdoutPath = hydrated.StdoutPath ?? string.Empty;
            StderrPath = hydrated.StderrPath ?? string.Empty;
            EnableSizeRotation = hydrated.EnableSizeRotation!.Value;
            RotationSize = hydrated.RotationSize!.Value.ToString();
            EnableDateRotation = hydrated.EnableDateRotation!.Value;

            SelectedDateRotationType = dto.DateRotationType is int drt && Enum.IsDefined(typeof(DateRotationType), (DateRotationType)drt)
                ? (DateRotationType)drt
                : DefaultDateRotationType;

            MaxRotations = hydrated.MaxRotations!.Value.ToString();
            UseLocalTimeForRotation = hydrated.UseLocalTimeForRotation!.Value;
            EnableHealthMonitoring = hydrated.EnableHealthMonitoring!.Value;
            HeartbeatInterval = hydrated.HeartbeatInterval!.Value.ToString();
            MaxFailedChecks = hydrated.MaxFailedChecks!.Value.ToString();

            SelectedRecoveryAction = dto.RecoveryAction is int ra && Enum.IsDefined(typeof(RecoveryAction), (RecoveryAction)ra)
                ? (RecoveryAction)ra
                : DefaultRecoveryAction;

            RecoveryOnCleanExit = hydrated.RecoveryOnCleanExit!.Value;
            MaxRestartAttempts = hydrated.MaxRestartAttempts!.Value.ToString();
            HeartbeatUrl = hydrated.HeartbeatUrl ?? string.Empty;
            HeartbeatUrlTimeoutSeconds = hydrated.HeartbeatUrlTimeoutSeconds!.Value.ToString();
            EnableHeartbeatUrlFlags = hydrated.EnableHeartbeatUrlFlags!.Value;
            FailureProgramExecutablePath = hydrated.FailureProgramPath ?? string.Empty;
            FailureProgramStartupDirectory = hydrated.FailureProgramStartupDirectory ?? string.Empty;
            FailureProgramParameters = hydrated.FailureProgramParameters ?? string.Empty;
            EnvironmentVariables = SafeFormatEnvironmentVariables(hydrated.EnvironmentVariables, nameof(hydrated.EnvironmentVariables), hydrated.Name);
            AllowOverriddenRuntimeVars = hydrated.AllowOverriddenRuntimeVars!.Value;
            ServiceDependencies = StringHelper.FormatServiceDependencies(hydrated.ServiceDependencies);
            RunAsLocalSystem = hydrated.RunAsLocalSystem!.Value;
            UserAccount = hydrated.UserAccount ?? string.Empty;
            Password = hydrated.Password ?? string.Empty;
            ConfirmPassword = string.Empty;
            PreLaunchExecutablePath = hydrated.PreLaunchExecutablePath ?? string.Empty;
            PreLaunchStartupDirectory = hydrated.PreLaunchStartupDirectory ?? string.Empty;
            PreLaunchParameters = hydrated.PreLaunchParameters ?? string.Empty;
            PreLaunchEnvironmentVariables = SafeFormatEnvironmentVariables(hydrated.PreLaunchEnvironmentVariables, nameof(hydrated.PreLaunchEnvironmentVariables), hydrated.Name);
            PreLaunchStdoutPath = hydrated.PreLaunchStdoutPath ?? string.Empty;
            PreLaunchStderrPath = hydrated.PreLaunchStderrPath ?? string.Empty;
            PreLaunchTimeoutSeconds = hydrated.PreLaunchTimeoutSeconds!.Value.ToString();
            PreLaunchRetryAttempts = hydrated.PreLaunchRetryAttempts!.Value.ToString();
            PreLaunchIgnoreFailure = hydrated.PreLaunchIgnoreFailure!.Value;

            PostLaunchExecutablePath = hydrated.PostLaunchExecutablePath ?? string.Empty;
            PostLaunchStartupDirectory = hydrated.PostLaunchStartupDirectory ?? string.Empty;
            PostLaunchParameters = hydrated.PostLaunchParameters ?? string.Empty;

            EnableDebugLogs = hydrated.EnableDebugLogs!.Value;

            StartTimeout = hydrated.StartTimeout!.Value.ToString();
            StopTimeout = hydrated.StopTimeout!.Value.ToString();

            PreStopExecutablePath = hydrated.PreStopExecutablePath ?? string.Empty;
            PreStopStartupDirectory = hydrated.PreStopStartupDirectory ?? string.Empty;
            PreStopParameters = hydrated.PreStopParameters ?? string.Empty;
            PreStopTimeoutSeconds = hydrated.PreStopTimeoutSeconds!.Value.ToString();
            PreStopLogAsError = hydrated.PreStopLogAsError!.Value;

            PostStopExecutablePath = hydrated.PostStopExecutablePath ?? string.Empty;
            PostStopStartupDirectory = hydrated.PostStopStartupDirectory ?? string.Empty;
            PostStopParameters = hydrated.PostStopParameters ?? string.Empty;
        }

        /// <summary>
        /// Safely formats environment variables for display, falling back to the raw unparsed string
        /// if a <see cref="FormatException"/> is encountered.
        /// </summary>
        /// <param name="raw">The raw environment variables string retrieved from the database.</param>
        /// <param name="field">The property or field name being bound, used for diagnostic logging.</param>
        /// <param name="serviceName">The name of the service associated with the environment variables, used for diagnostic logging.</param>
        /// <returns>
        /// A newline-delimited, escaped string of environment variables if parsing succeeds;
        /// otherwise, the raw unparsed string (or <see cref="string.Empty"/> if <paramref name="raw"/> is <see langword="null"/>).
        /// </returns>
        /// <remarks>
        /// This guard ensures that legacy or malformed environment variable records written prior to parser validation
        /// tightening do not throw an unhandled exception during DTO binding, allowing the user interface to populate
        /// completely so an operator can inspect and correct the record.
        /// </remarks>
        private static string SafeFormatEnvironmentVariables(string? raw, string field, string? serviceName)
        {
            try
            {
                return StringHelper.FormatEnvironmentVariables(raw);
            }
            catch (FormatException ex)
            {
                Logger.Warn($"Stored {field} for service '{serviceName}' does not parse under the current rules; showing the raw value so it can be corrected. {ex.Message}");
                return raw ?? string.Empty;
            }
        }

        /// <summary>
        /// Converts the ViewModel's current state into a <see cref="ServiceDto"/> object.
        /// </summary>
        /// <returns>
        /// A new <see cref="ServiceDto"/> instance containing the service configuration values from the ViewModel.
        /// </returns>
        /// <remarks>
        /// This method performs the inverse operation of <see cref="BindServiceDtoToModel(ServiceDto)"/>.
        /// It maps all ViewModel properties back into the DTO, utilizing <see cref="ConfigParser.ParseInt"/>
        /// with a fallback of <c>-1</c>: a malformed numeric input is logged as a warning, and a malformed or empty
        /// one is emitted as <c>-1</c>, which the range checks reject, so no default is applied here.
        /// </remarks>
        public ServiceDto ModelToServiceDto()
        {
            return new ServiceDto
            {
                Name = ServiceName!,
                DisplayName = ServiceDisplayName,
                Description = ServiceDescription,
                ExecutablePath = ExecutablePath!,
                StartupDirectory = StartupDirectory,
                Parameters = Parameters,
                // With PreserveServiceState on, Servy.db keeps the configured automatic variant as the startup type (#8384)
                StartupType = PreserveServiceState ? (int)SelectedPreservedStartupType : (int)SelectedStartupType,
                PreserveServiceState = PreserveServiceState,
                PreservedStartupType = (int)SelectedPreservedStartupType,
                Priority = (int)SelectedProcessPriority,
                CpuAffinity = CpuAffinity,

                // Basic UI and Logging
                EnableConsoleUI = EnableConsoleUI,
                StdoutPath = StdoutPath,
                StderrPath = StderrPath,

                // Log Rotation
                EnableSizeRotation = EnableSizeRotation,
                RotationSize = ConfigParser.ParseInt(RotationSize, -1),
                EnableDateRotation = EnableDateRotation,
                DateRotationType = (int)SelectedDateRotationType,
                MaxRotations = ConfigParser.ParseInt(MaxRotations, -1),
                UseLocalTimeForRotation = UseLocalTimeForRotation,

                // Health Monitoring
                EnableHealthMonitoring = EnableHealthMonitoring,
                HeartbeatInterval = ConfigParser.ParseInt(HeartbeatInterval, -1),
                MaxFailedChecks = ConfigParser.ParseInt(MaxFailedChecks, -1),
                RecoveryAction = (int)SelectedRecoveryAction,
                RecoveryOnCleanExit = RecoveryOnCleanExit,
                MaxRestartAttempts = ConfigParser.ParseInt(MaxRestartAttempts, -1),
                HeartbeatUrl = HeartbeatUrl,
                HeartbeatUrlTimeoutSeconds = ConfigParser.ParseInt(HeartbeatUrlTimeoutSeconds, -1),
                EnableHeartbeatUrlFlags = EnableHeartbeatUrlFlags,

                // Failure Actions
                FailureProgramPath = FailureProgramExecutablePath,
                FailureProgramStartupDirectory = FailureProgramStartupDirectory,
                FailureProgramParameters = FailureProgramParameters,

                // Normalized Strings
                EnvironmentVariables = StringHelper.NormalizeString(EnvironmentVariables),
                AllowOverriddenRuntimeVars = AllowOverriddenRuntimeVars,
                ServiceDependencies = StringHelper.NormalizeString(ServiceDependencies),

                // Credentials
                RunAsLocalSystem = RunAsLocalSystem,
                UserAccount = UserAccount?.Trim(),
                Password = Password,

                // Pre-Launch Configuration
                PreLaunchExecutablePath = PreLaunchExecutablePath,
                PreLaunchStartupDirectory = PreLaunchStartupDirectory,
                PreLaunchParameters = PreLaunchParameters,
                PreLaunchEnvironmentVariables = StringHelper.NormalizeString(PreLaunchEnvironmentVariables),
                PreLaunchStdoutPath = PreLaunchStdoutPath,
                PreLaunchStderrPath = PreLaunchStderrPath,
                PreLaunchTimeoutSeconds = ConfigParser.ParseInt(PreLaunchTimeoutSeconds, -1),
                PreLaunchRetryAttempts = ConfigParser.ParseInt(PreLaunchRetryAttempts, -1),
                PreLaunchIgnoreFailure = PreLaunchIgnoreFailure,

                // Post-Launch Configuration
                PostLaunchExecutablePath = PostLaunchExecutablePath,
                PostLaunchStartupDirectory = PostLaunchStartupDirectory,
                PostLaunchParameters = PostLaunchParameters,

                // Debug and Lifecycle Timeouts
                EnableDebugLogs = EnableDebugLogs,
                StartTimeout = ConfigParser.ParseInt(StartTimeout, -1),
                StopTimeout = ConfigParser.ParseInt(StopTimeout, -1),

                // Pre-Stop Configuration
                PreStopExecutablePath = PreStopExecutablePath,
                PreStopStartupDirectory = PreStopStartupDirectory,
                PreStopParameters = PreStopParameters,
                PreStopTimeoutSeconds = ConfigParser.ParseInt(PreStopTimeoutSeconds, -1),
                PreStopLogAsError = PreStopLogAsError,

                // Post-Stop Configuration
                PostStopExecutablePath = PostStopExecutablePath,
                PostStopStartupDirectory = PostStopStartupDirectory,
                PostStopParameters = PostStopParameters,
            };
        }

        #endregion

        #region IDisposable implementation

        /// <summary>
        /// Public dispose method that clients call.
        /// </summary>
        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Protected virtual dispose method following the standard pattern.
        /// </summary>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            if (disposing)
            {
                _appConfig.PropertyChanged -= AppConfig_PropertyChanged;
            }

            _disposed = true;
        }

        #endregion

        #region Nested Types

        /// <summary>
        /// The log on values of the existing service the form holds, as <see cref="LoadServiceConfigurationAsync"/>
        /// loaded them for editing or as <see cref="InstallServiceAsync"/> last installed them successfully.
        /// </summary>
        private sealed class LoadedLogOn
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="LoadedLogOn"/> class.
            /// </summary>
            /// <param name="serviceName">The trimmed name of the loaded or installed service.</param>
            /// <param name="userAccount">The trimmed user account the service logs on as.</param>
            /// <param name="password">The stored password of the service.</param>
            private LoadedLogOn(string serviceName, string userAccount, string password)
            {
                ServiceName = serviceName;
                UserAccount = userAccount;
                Password = password;
            }

            /// <summary>
            /// Gets the trimmed name of the loaded or installed service.
            /// </summary>
            public string ServiceName { get; }

            /// <summary>
            /// Gets the trimmed user account the service logs on as.
            /// </summary>
            public string UserAccount { get; }

            /// <summary>
            /// Gets the stored password of the service.
            /// </summary>
            public string Password { get; }

            /// <summary>
            /// Creates the log on values to remember for a loaded or installed service.
            /// </summary>
            /// <param name="runAsLocalSystem">Whether the service runs as LocalSystem.</param>
            /// <param name="serviceName">The name of the service.</param>
            /// <param name="userAccount">The user account the service logs on as.</param>
            /// <param name="password">The stored password of the service.</param>
            /// <returns>
            /// The log on values with a trimmed service name and user account, or <c>null</c> when the service runs as
            /// LocalSystem or has no user account.
            /// </returns>
            public static LoadedLogOn? Create(bool runAsLocalSystem, string? serviceName, string? userAccount, string? password)
            {
                return runAsLocalSystem || string.IsNullOrWhiteSpace(userAccount)
                    ? null
                    : new LoadedLogOn(serviceName!.Trim(), userAccount!.Trim(), password ?? string.Empty);
            }
        }

        #endregion
    }
}
