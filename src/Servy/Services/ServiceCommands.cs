using Servy.Config;
using Servy.Core.Common;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Services;
using Servy.Core.Validation;
using Servy.Resources;
using Servy.UI.Localization;
using Servy.UI.Services;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Servy.UI.Validation;
using static Servy.Config.UiAppConfig;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Services
{
    /// <summary>
    /// Concrete implementation of <see cref="IServiceCommands"/> that provides service management commands such as install, uninstall, start, stop, and restart.
    /// </summary>
    public class ServiceCommands : IServiceCommands
    {
        #region Constants

        private const string UnexpectedError = "Unexpected error in service operation.";

        #endregion

        #region Private Fields

        private readonly Func<ServiceDto> _modelToServiceDto;
        private readonly Action<ServiceDto> _bindServiceDtoToModel;
        private readonly IServiceManager _serviceManager;
        private readonly IMessageBoxService _messageBoxService;
        private readonly IServiceConfigurationValidator _serviceConfigurationValidator;
        private readonly IFileDialogService _dialogService;
        private readonly IXmlServiceValidator _xmlServiceValidator;
        private readonly IJsonServiceValidator _jsonServiceValidator;
        private readonly IAppConfiguration _appConfig;
        private readonly ICursorService _cursorService;
        private readonly IProcessHelper _processHelper;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceCommands"/> class.
        /// </summary>
        /// <param name="modelToServiceDto">MainViewModel to ServiceDto mapper.</param>
        /// <param name="bindServiceDtoToModel">Binds a service dto to MainViewModel.</param>
        /// <param name="serviceManager">The service manager responsible for performing service operations.</param>
        /// <param name="messageBoxService">The message box service used to display messages to the user.</param>
        /// <param name="dialogService">File Dialog service.</param>
        /// <param name="serviceConfigurationValidator">Service to validate inputs.</param>
        /// <param name="xmlServiceValidator">XML service validator.</param>
        /// <param name="jsonServiceValidator">JSON service validator.</param>
        /// <param name="appConfig">Application configuration.</param>
        /// <param name="cursorService">Cursor service for managing cursor state during operations.</param>
        /// <param name="processHelper">The process helper used to start processes.</param>
        /// <exception cref="ArgumentNullException">Thrown when any required dependency is <c>null</c>.</exception>
        public ServiceCommands(
            Func<ServiceDto> modelToServiceDto,
            Action<ServiceDto> bindServiceDtoToModel,
            IServiceManager serviceManager,
            IMessageBoxService messageBoxService,
            IFileDialogService dialogService,
            IServiceConfigurationValidator serviceConfigurationValidator,
            IXmlServiceValidator xmlServiceValidator,
            IJsonServiceValidator jsonServiceValidator,
            IAppConfiguration appConfig,
            ICursorService cursorService,
            IProcessHelper processHelper
            )
        {
            _modelToServiceDto = modelToServiceDto ?? throw new ArgumentNullException(nameof(modelToServiceDto));
            _bindServiceDtoToModel = bindServiceDtoToModel ?? throw new ArgumentNullException(nameof(bindServiceDtoToModel));
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _messageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _serviceConfigurationValidator = serviceConfigurationValidator ?? throw new ArgumentNullException(nameof(serviceConfigurationValidator));
            _xmlServiceValidator = xmlServiceValidator ?? throw new ArgumentNullException(nameof(xmlServiceValidator));
            _jsonServiceValidator = jsonServiceValidator ?? throw new ArgumentNullException(nameof(jsonServiceValidator));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _cursorService = cursorService ?? throw new ArgumentNullException(nameof(cursorService));
            _processHelper = processHelper ?? throw new ArgumentNullException(nameof(processHelper));
        }

        #endregion

        #region IServiceCommands Implementation

        /// <inheritdoc />
        public async Task<bool> InstallServiceAsync(
            ServiceDto dto,
            string confirmPassword = null,
            bool runAsLocalSystem = true,
            CancellationToken cancellationToken = default)
        {
            if (dto == null)
            {
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_ValidationError, Caption);
                return false;
            }

            var wrapperExePath = AppConfig.GetServyUIServicePath();

            if (!File.Exists(wrapperExePath))
            {
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_InvalidWrapperExePath, Caption);
                return false;
            }

            // 1. Apply install-specific overrides and masking
            // Ensure Description is not null for OS service registration
            dto.Description = dto.Description ?? string.Empty;

            // Mask credentials if running as LocalSystem
            if (runAsLocalSystem)
            {
                dto.UserAccount = null;
                dto.Password = null;
            }

            // 2. Validate the DTO
            // We pass confirmPassword directly to the validator as it is a UI-only field.
            // Executables or startup directories that do not exist yet (staged provisioning, a cloned VM) are not an
            // error here: every other rule is checked first, then the user is asked whether to install anyway. Only
            // starting the service checks the paths (Servy.Service).
            var notFound = ServicePathValidator.FindNonExistentPaths(dto, _processHelper.ValidatePath);
            if (notFound.Count == 0)
            {
                if (!await _serviceConfigurationValidator.ValidateAsync(dto, wrapperExePath: wrapperExePath, confirmPassword: confirmPassword, cancellationToken: cancellationToken))
                {
                    return false;
                }
            }
            else
            {
                if (!await _serviceConfigurationValidator.ValidateAsync(dto, wrapperExePath, confirmPassword, importMode: false, skipPathExistenceChecks: true, cancellationToken: cancellationToken))
                {
                    return false;
                }

                var pathList = ServicePathValidator.FormatPathList(notFound);
                if (!await _messageBoxService.ShowConfirmAsync(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, pathList), Caption))
                {
                    Logger.Info($"Install of '{dto.Name}' cancelled: its paths do not exist on this machine.");
                    return false;
                }

                Logger.Warn($"Installing '{dto.Name}' with paths that do not exist on this machine:{Environment.NewLine}{pathList}");
            }

            try
            {
                if (_serviceManager.IsServiceInstalled(dto.Name, cancellationToken))
                {
                    var confirmExists = await _messageBoxService.ShowConfirmAsync(string.Format(Strings.Msg_ServiceAlreadyExists, dto.Name), Caption);
                    if (!confirmExists)
                    {
                        return false;
                    }
                }

                _cursorService.SetWaitCursor();

                // 3. Map Install Options strictly from the validated DTO
                // Conversion logic (like MB to Bytes) is handled here just before the service call
                var effectiveSize = dto.RotationSize ?? AppConfig.DefaultRotationSizeMB;
                var rotationSizeValue = effectiveSize > 0 ? AppConfig.ToBytes(effectiveSize) : 0;

                var options = new InstallServiceOptions
                {
                    ServiceName = dto.Name,
                    DisplayName = dto.DisplayName,
                    Description = dto.Description,
                    WrapperExePath = wrapperExePath,
                    RealExePath = dto.ExecutablePath,
                    StartupDirectory = dto.StartupDirectory,
                    RealArgs = dto.Parameters,
                    StartType = (ServiceStartType)(dto.StartupType ?? (int)AppConfig.DefaultStartupType),
                    PreserveServiceState = dto.PreserveServiceState ?? AppConfig.DefaultPreserveServiceState,
                    PreservedStartupType = ServiceDtoHelper.NormalizePreservedStartupType(dto.PreservedStartupType),
                    ProcessPriority = (ProcessPriority)(dto.Priority ?? (int)AppConfig.DefaultProcessPriority),
                    CpuAffinity = dto.CpuAffinity,
                    EnableConsoleUI = dto.EnableConsoleUI ?? AppConfig.DefaultEnableConsoleUI,
                    Username = dto.UserAccount,
                    Password = dto.Password,

                    StdoutPath = dto.StdoutPath,
                    StderrPath = dto.StderrPath,
                    EnableSizeRotation = dto.EnableSizeRotation ?? AppConfig.DefaultEnableSizeRotation,
                    RotationSizeInBytes = rotationSizeValue,
                    MaxRotations = dto.MaxRotations ?? AppConfig.DefaultMaxRotations,
                    EnableDateRotation = dto.EnableDateRotation ?? AppConfig.DefaultEnableDateRotation,
                    DateRotationType = (DateRotationType)(dto.DateRotationType ?? (int)AppConfig.DefaultDateRotationType),
                    UseLocalTimeForRotation = dto.UseLocalTimeForRotation ?? AppConfig.DefaultUseLocalTimeForRotation,

                    EnableHealthMonitoring = dto.EnableHealthMonitoring ?? AppConfig.DefaultEnableHealthMonitoring,
                    HeartbeatInterval = dto.HeartbeatInterval ?? AppConfig.DefaultHeartbeatInterval,
                    MaxFailedChecks = dto.MaxFailedChecks ?? AppConfig.DefaultMaxFailedChecks,
                    RecoveryAction = (RecoveryAction)(dto.RecoveryAction ?? (int)AppConfig.DefaultRecoveryAction),
                    RecoveryOnCleanExit = dto.RecoveryOnCleanExit ?? AppConfig.DefaultRecoveryOnCleanExit,
                    MaxRestartAttempts = dto.MaxRestartAttempts ?? AppConfig.DefaultMaxRestartAttempts,
                    HeartbeatUrl = dto.HeartbeatUrl,
                    HeartbeatUrlTimeoutSeconds = dto.HeartbeatUrlTimeoutSeconds ?? AppConfig.DefaultHeartbeatUrlTimeoutSeconds,
                    EnableHeartbeatUrlFlags = dto.EnableHeartbeatUrlFlags ?? AppConfig.DefaultEnableHeartbeatUrlFlags,

                    EnvironmentVariables = dto.EnvironmentVariables,
                    AllowOverriddenRuntimeVars = dto.AllowOverriddenRuntimeVars ?? AppConfig.DefaultAllowOverriddenRuntimeVars,
                    ServiceDependencies = dto.ServiceDependencies,

                    PreLaunchExePath = dto.PreLaunchExecutablePath,
                    PreLaunchStartupDirectory = dto.PreLaunchStartupDirectory,
                    PreLaunchArgs = dto.PreLaunchParameters,
                    PreLaunchEnvironmentVariables = dto.PreLaunchEnvironmentVariables,
                    PreLaunchStdoutPath = dto.PreLaunchStdoutPath,
                    PreLaunchStderrPath = dto.PreLaunchStderrPath,
                    PreLaunchTimeout = dto.PreLaunchTimeoutSeconds ?? AppConfig.DefaultPreLaunchTimeoutSeconds,
                    PreLaunchRetryAttempts = dto.PreLaunchRetryAttempts ?? AppConfig.DefaultPreLaunchRetryAttempts,
                    PreLaunchIgnoreFailure = dto.PreLaunchIgnoreFailure ?? AppConfig.DefaultPreLaunchIgnoreFailure,

                    FailureProgramPath = dto.FailureProgramPath,
                    FailureProgramStartupDirectory = dto.FailureProgramStartupDirectory,
                    FailureProgramExecutableArgs = dto.FailureProgramParameters,

                    PostLaunchExePath = dto.PostLaunchExecutablePath,
                    PostLaunchStartupDirectory = dto.PostLaunchStartupDirectory,
                    PostLaunchArgs = dto.PostLaunchParameters,

                    StartTimeout = dto.StartTimeout ?? AppConfig.DefaultStartTimeout,
                    StopTimeout = dto.StopTimeout ?? AppConfig.DefaultStopTimeout,

                    PreStopExePath = dto.PreStopExecutablePath,
                    PreStopStartupDirectory = dto.PreStopStartupDirectory,
                    PreStopArgs = dto.PreStopParameters,
                    PreStopTimeout = dto.PreStopTimeoutSeconds ?? AppConfig.DefaultPreStopTimeoutSeconds,
                    PreStopLogAsError = dto.PreStopLogAsError ?? AppConfig.DefaultPreStopLogAsError,

                    PostStopExePath = dto.PostStopExecutablePath,
                    PostStopStartupDirectory = dto.PostStopStartupDirectory,
                    PostStopArgs = dto.PostStopParameters,

                    // Maintain the EnableDebugLogs override from the incoming config
                    EnableDebugLogs = dto.EnableDebugLogs ?? AppConfig.DefaultEnableDebugLogs
                };

                var res = await _serviceManager.InstallServiceAsync(options, cancellationToken);

                if (!res.IsSuccess)
                {
                    var msg = !string.IsNullOrWhiteSpace(res.ErrorMessage) ? res.ErrorMessage : Core.Resources.Strings.Msg_UnexpectedError;
                    Logger.Warn($"InstallService failed: {msg}");
                    await _messageBoxService.ShowErrorAsync(msg, Caption);
                    return false;
                }

                await _messageBoxService.ShowInfoAsync(string.Format(Core.Resources.Strings.Msg_ServiceInstalled, options.ServiceName), Caption);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_AdminRightsRequired, Caption);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error(UnexpectedError, ex);
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, Caption);
                return false;
            }
            finally
            {
                _cursorService.ResetCursor();
            }
        }

        /// <inheritdoc />
        public Task<bool> UninstallServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            ExecuteServiceCommandAsync(
                serviceName,
                (name) => _serviceManager.UninstallServiceAsync(name, cancellationToken),
                string.Format(Strings.Msg_ServiceRemoved, serviceName),
                checkDisabled: false,
                cancellationToken: cancellationToken);

        /// <inheritdoc />
        /// <remarks>
        /// The start goes through <see cref="IServiceManager.StartServicePreservingStateAsync"/>, so a service that preserves
        /// its state across system reboots gets its preserved automatic startup type (#8384). For any other service it is the
        /// plain start.
        /// </remarks>
        public Task<bool> StartServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            ExecuteServiceCommandAsync(
                serviceName,
                (name) => _serviceManager.StartServicePreservingStateAsync(name, logSuccessfulStart: true, cancellationToken: cancellationToken),
                string.Format(Core.Resources.Strings.Msg_ServiceStarted, serviceName),
                checkDisabled: true,
                cancellationToken: cancellationToken);

        /// <inheritdoc />
        /// <remarks>
        /// The stop goes through <see cref="IServiceManager.StopServicePreservingStateAsync"/>, so a service that preserves
        /// its state across system reboots is set to Manual once it has stopped (#8384). For any other service it is the plain
        /// stop.
        /// </remarks>
        public Task<bool> StopServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            ExecuteServiceCommandAsync(
                serviceName,
                (name) => _serviceManager.StopServicePreservingStateAsync(name, logSuccessfulStop: true, cancellationToken: cancellationToken),
                string.Format(Core.Resources.Strings.Msg_ServiceStopped, serviceName),
                checkDisabled: false,
                cancellationToken: cancellationToken);

        /// <inheritdoc />
        /// <remarks>
        /// The restart goes through <see cref="IServiceManager.RestartServicePreservingStateAsync"/>, so a service that
        /// preserves its state across system reboots ends up running with its preserved automatic startup type (#8384). For
        /// any other service it is the plain restart.
        /// </remarks>
        public Task<bool> RestartServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            ExecuteServiceCommandAsync(
                serviceName,
                (name) => _serviceManager.RestartServicePreservingStateAsync(name, logSuccessfulRestart: true, cancellationToken: cancellationToken),
                string.Format(Core.Resources.Strings.Msg_ServiceRestarted, serviceName),
                checkDisabled: true,
                cancellationToken: cancellationToken);

        /// <inheritdoc />
        public Task ExportXmlConfigAsync(string confirmPassword, CancellationToken cancellationToken = default) =>
            ExportConfigAsync(
                confirmPassword,
                () => _dialogService.SaveXml(Strings.SaveFileDialog_XmlTitle),
                ServiceExporter.ExportXml,
                "XML",
                Strings.ExportXml_Success,
                cancellationToken);

        /// <inheritdoc />
        public Task ExportJsonConfigAsync(string confirmPassword, CancellationToken cancellationToken = default) =>
            ExportConfigAsync(
                confirmPassword,
                () => _dialogService.SaveJson(Strings.SaveFileDialog_JsonTitle),
                ServiceExporter.ExportJson,
                "JSON",
                Strings.ExportJson_Success,
                cancellationToken);

        /// <inheritdoc />
        public Task ImportXmlConfigAsync(CancellationToken cancellationToken = default) =>
            ImportConfigAsync(
                _dialogService.OpenXml,
                (content) => { var isValid = _xmlServiceValidator.TryValidate(content, out var err, out var dto); return (isValid, err, dto); },
                (content) => { var isValid = _xmlServiceValidator.TryValidate(content, skipPathExistenceChecks: true, out var err, out var dto); return (isValid, err, dto); },
                "XML",
                Strings.Msg_FailedToLoadXml,
                cancellationToken);

        /// <inheritdoc />
        public Task ImportJsonConfigAsync(CancellationToken cancellationToken = default) =>
            ImportConfigAsync(
                _dialogService.OpenJson,
                (content) => { var isValid = _jsonServiceValidator.TryValidate(content, out var err, out var dto); return (isValid, err, dto); },
                (content) => { var isValid = _jsonServiceValidator.TryValidate(content, skipPathExistenceChecks: true, out var err, out var dto); return (isValid, err, dto); },
                "JSON",
                Strings.Msg_FailedToLoadJson,
                cancellationToken);

        /// <inheritdoc />
        public async Task OpenManagerAsync(CancellationToken cancellationToken = default)
        {
            string managerPath = _appConfig.ManagerAppPublishPath;
            string baseDir = AppFoldersHelper.GetAppDirectory();

            if (string.IsNullOrWhiteSpace(managerPath) || !File.Exists(managerPath))
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_ManagerAppNotFound, Caption);
                return;
            }

#if !DEBUG
            // Security invariant check: re-verify target path is safely contained within application directory
            // (the config-time check in App.xaml.cs runs once at startup and can go stale afterwards).
            // Compiled out in Debug deliberately: App.xaml.cs points a Debug build at
            // AppConfig.ManagerAppPublishReleasePath, the repository's bin/Release publish folder, which is a
            // sibling of the running app directory and would therefore be refused on every launch. This
            // assumes Debug builds are never distributed and the repository checkout is a trusted location.
            if (!PathSecurityGuard.IsSafelyContainedWithinAppDirectory(managerPath, baseDir))
            {
                Logger.Error($"Refusing to launch Manager application: Target path '{managerPath}' is not contained within application directory '{baseDir}'.");
                await _messageBoxService.ShowErrorAsync(Strings.Msg_ManagerAppLaunchFailed, Caption);
                return;
            }
#endif

            var forceFlag = _appConfig.ForceSoftwareRendering ? $" {AppConfig.ForceSoftwareRenderingArg}" : string.Empty;
            // Hand Servy.Manager.exe this application's language, so it opens in the same one even when its settings file is elsewhere
            var langFlag = string.IsNullOrWhiteSpace(_appConfig.LanguageCode) ? string.Empty : $" {StartupCulture.LanguageArg} {_appConfig.LanguageCode}";

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var psi = new ProcessStartInfo
                {
                    FileName = managerPath,
                    UseShellExecute = true,
                    Arguments = $"\"{AppConfig.SkipSplashArgument}\"{forceFlag}{langFlag}", // Pass argument to skip splash screen
                    WorkingDirectory = baseDir
                };

                using (var process = _processHelper.Start(psi))
                {
                    if (process == null)
                    {
                        Logger.Warn($"Failed to start external process {managerPath}.");
                        await _messageBoxService.ShowErrorAsync(Strings.Msg_ManagerAppLaunchFailed, Caption);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_AdminRightsRequired, Caption);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to start Manager app at {managerPath}.", ex);
                await _messageBoxService.ShowErrorAsync(Strings.Msg_ManagerAppLaunchFailed, Caption);
            }
        }

        /// <inheritdoc />
        public Task OpenRuntimeVariablesLinkAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var psi = new ProcessStartInfo
                {
                    FileName = AppConfig.RuntimeVariablesUrl,
                    UseShellExecute = true
                };

                _processHelper.Start(psi)?.Dispose();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to open runtime variables link at '{AppConfig.RuntimeVariablesUrl}'.", ex);
            }

            return Task.CompletedTask;
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Executes a unified service operation, providing a standardized pipeline for validation,
        /// state checking, exception handling, and user feedback.
        /// </summary>
        /// <param name="serviceName">The unique name of the Windows service to be operated on.</param>
        /// <param name="operation">An asynchronous delegate representing the specific service manager
        /// action (e.g., Start, Stop, or Restart).</param>
        /// <param name="successMessage">The localized message string to display in a success dialog
        /// if the operation completes successfully.</param>
        /// <param name="checkDisabled">If <c>true</c>, the method will verify that the service is not
        /// in a 'Disabled' state before attempting the operation. A service that preserves its state across system reboots
        /// skips this check: its Start and Restart apply the preserved automatic startup type before the service is started
        /// (#8384). A service that is not stored, or whose record cannot be read, keeps the check.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests during asynchronous operations.</param>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result is <c>true</c>
        /// if the service operation and all associated UI feedback completed successfully;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// This method centralizes the boilerplate logic for service control, ensuring that
        /// logging and error reporting remain consistent across all management commands.
        /// </remarks>
        private async Task<bool> ExecuteServiceCommandAsync(
            string serviceName,
            Func<string, Task<OperationResult>> operation,
            string successMessage,
            bool checkDisabled,
            CancellationToken cancellationToken)
        {
            try
            {
                if (!await IsServiceNameValidAsync(serviceName)) return false;

                if (!_serviceManager.IsServiceInstalled(serviceName, cancellationToken))
                {
                    await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, Caption);
                    return false;
                }

                if (checkDisabled
                    && _serviceManager.GetServiceStartupType(serviceName, cancellationToken) == ServiceStartType.Disabled
                    && !await _serviceManager.PreservesServiceStateAsync(serviceName, cancellationToken))
                {
                    await _messageBoxService.ShowErrorAsync(Strings.Msg_ServiceDisabledError, Caption);
                    return false;
                }

                _cursorService.SetWaitCursor();

                var res = await operation(serviceName);
                if (res.IsSuccess)
                {
                    await _messageBoxService.ShowInfoAsync(successMessage, Caption);
                    return true;
                }
                else
                {
                    var errorMessage = !string.IsNullOrWhiteSpace(res.ErrorMessage) ? res.ErrorMessage : Core.Resources.Strings.Msg_UnexpectedError;
                    Logger.Warn($"Failed to execute operation on {serviceName}: {errorMessage}");
                    await _messageBoxService.ShowErrorAsync(errorMessage, Caption);
                    return false;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_AdminRightsRequired, Caption);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error(UnexpectedError, ex);
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, Caption);
                return false;
            }
            finally
            {
                _cursorService.ResetCursor();
            }
        }

        /// <summary>
        /// Validates the service name and displays an error dialog if it is invalid.
        /// </summary>
        /// <param name="serviceName">Service name.</param>
        /// <returns>Returns true if valid; otherwise, false.</returns>
        private async Task<bool> IsServiceNameValidAsync(string serviceName)
        {
            var (isValid, errorMsg) = Helper.IsServiceNameValid(serviceName);

            if (!isValid)
            {
                await _messageBoxService.ShowErrorAsync(errorMsg, Caption);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Standardizes the configuration export pipeline, handling path resolution, security validation,
        /// and formatted logging for both XML and JSON outputs.
        /// </summary>
        /// <param name="confirmPassword">The service account password confirmation, forwarded to the configuration validator and checked against the configured password; it does not authorize or unlock the export.</param>
        /// <param name="getFilePath">A delegate that triggers a file save dialog and returns the selected destination path.</param>
        /// <param name="exportAction">A delegate that performs the actual serialization and file writing for the specific format.</param>
        /// <param name="formatName">A display-friendly name of the format (e.g., "XML", "JSON") used for logging and error reporting.</param>
        /// <param name="successMessage">The localized message to display in the UI upon successful completion.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task representing the asynchronous export operation.</returns>
        /// <remarks>
        /// This method ensures that the domain model is mapped to a DTO and strictly validated before any file I/O occurs,
        /// preventing the export of invalid or inconsistent configurations.
        /// </remarks>
        private async Task ExportConfigAsync(
            string confirmPassword,
            Func<string> getFilePath,
            Action<ServiceDto, string> exportAction,
            string formatName,
            string successMessage,
            CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var path = getFilePath();
                if (string.IsNullOrEmpty(path)) return;

                _cursorService.SetWaitCursor();

                var dto = _modelToServiceDto();

                if (!await _serviceConfigurationValidator.ValidateAsync(dto: dto, wrapperExePath: null, confirmPassword: confirmPassword, cancellationToken: cancellationToken))
                    return;

                exportAction(dto, path);

                Logger.Info($"Service configuration exported to {formatName} at: {path}");
                await _messageBoxService.ShowInfoAsync(successMessage, Caption);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_AdminRightsRequired, Caption);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to export service configuration to {formatName}.", ex);
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, Caption);
            }
            finally
            {
                _cursorService.ResetCursor();
            }
        }

        /// <summary>
        /// Standardizes the configuration import pipeline, enforcing security guards, format-specific validation,
        /// and model binding for incoming configuration files.
        /// </summary>
        /// <param name="getFilePath">A delegate that triggers a file open dialog and returns the selected source path.</param>
        /// <param name="validateContent">A delegate that performs raw content validation (e.g., schema or syntax checks)
        /// and returns a tuple indicating success, any associated error message, and the materialized DTO.</param>
        /// <param name="validateContentSkippingPaths">The same validation with the check that configured paths exist left out;
        /// it runs only when <paramref name="validateContent"/> fails, to find out whether paths that do not exist on this
        /// machine are the only reason.</param>
        /// <param name="formatName">A display-friendly name of the format (e.g., "XML", "JSON") used for logging.</param>
        /// <param name="loadErrorMessage">The localized message to display if the file content cannot be mapped to the DTO.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A task representing the asynchronous import operation.</returns>
        /// <remarks>
        /// The import process follows a multi-stage security gate:
        /// 1. Security &amp; Size Check: Prevents large file attacks, UNC bypasses, and path traversal (via <see cref="ImportGuard"/>).
        /// 2. Raw content/syntax validation, which also materializes the DTO.
        /// 3. Logical domain validation (via <see cref="IServiceConfigurationValidator"/>).
        /// Only after passing all gates is the UI model updated.
        /// When the content is valid except for executables or startup directories that do not exist on this machine,
        /// the user is shown those paths and asked whether to import anyway; on yes the form is loaded with the paths as
        /// they are. Gate 3 is not repeated then: the path-skipping validation already applied the same import-mode rules.
        /// Only starting the service checks the paths: it does not start until the files exist.
        /// </remarks>
        private async Task ImportConfigAsync(
            Func<string, string> getFilePath,
            Func<string, (bool IsValid, string ErrorMsg, ServiceDto Dto)> validateContent,
            Func<string, (bool IsValid, string ErrorMsg, ServiceDto Dto)> validateContentSkippingPaths,
            string formatName,
            string loadErrorMessage,
            CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var path = getFilePath(null);
                if (string.IsNullOrEmpty(path)) return;

                _cursorService.SetWaitCursor();

                // Defense-in-depth: Run the security guards FIRST before touching the disk via size validation
                var guardResult = ImportGuard.ValidatePathSecurityAndSize(path, out string content);
                if (!guardResult.IsValid || content == null)
                {
                    await _messageBoxService.ShowErrorAsync(guardResult.ErrorMessage, Caption);
                    return;
                }

                // The validator performs the single parse of the payload and hands the definition back.
                var validation = validateContent(content);
                var pathsConfirmed = false;
                if (!validation.IsValid)
                {
                    // null: missing paths are not the reason, so show the original error; a null DTO: the user declined.
                    var confirmed = await ConfirmImportWithNonExistentPathsAsync(validateContentSkippingPaths(content), formatName, path);
                    if (confirmed == null)
                        await _messageBoxService.ShowErrorAsync(validation.ErrorMsg, Caption);
                    if (confirmed?.Dto == null)
                        return;

                    validation = confirmed.Value;
                    pathsConfirmed = true;
                }

                var dto = validation.Dto;
                if (dto == null)
                {
                    await _messageBoxService.ShowErrorAsync(loadErrorMessage, Caption);
                    return;
                }

                if (!pathsConfirmed && !await _serviceConfigurationValidator.ValidateAsync(dto, importMode: true, cancellationToken: cancellationToken))
                {
                    Logger.Warn($"{formatName} file '{path}' is not valid.");
                    return;
                }

                Logger.Info($"Service configuration imported from {formatName} at: {path}");
                _bindServiceDtoToModel(dto);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                await _messageBoxService.ShowErrorAsync(Strings.Msg_AdminRightsRequired, Caption);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to import service configuration from {formatName}.", ex);
                await _messageBoxService.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, Caption);
            }
            finally
            {
                _cursorService.ResetCursor();
            }
        }

        /// <summary>
        /// Decides an import whose strict validation failed: when the path-skipping validation passes and the only problem is
        /// executables or startup directories that do not exist on this machine, lists them and asks the user whether to import anyway.
        /// </summary>
        /// <param name="skipped">The result of the validation that does not check whether configured paths exist.</param>
        /// <param name="formatName">The format name ("XML" or "JSON"), used in the log.</param>
        /// <param name="path">The configuration file being imported, used in the log.</param>
        /// <returns>
        /// <c>null</c> when missing paths are not the reason the import failed, so the caller shows the original error;
        /// the validation result when the user chose to import anyway; and a result with a <c>null</c> DTO when the user declined.
        /// </returns>
        private async Task<(bool IsValid, string ErrorMsg, ServiceDto Dto)?> ConfirmImportWithNonExistentPathsAsync(
            (bool IsValid, string ErrorMsg, ServiceDto Dto) skipped,
            string formatName,
            string path)
        {
            if (!skipped.IsValid || skipped.Dto == null)
                return null;

            var notFound = ServicePathValidator.FindNonExistentPaths(skipped.Dto, _processHelper.ValidatePath);
            if (notFound.Count == 0)
                return null;

            var pathList = ServicePathValidator.FormatPathList(notFound);
            var message = string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, pathList);
            if (!await _messageBoxService.ShowConfirmAsync(message, Caption))
            {
                Logger.Info($"{formatName} import of '{path}' declined: its paths do not exist on this machine.");
                return (false, null, null);
            }

            Logger.Warn($"{formatName} file '{path}' imported with paths that do not exist on this machine:{Environment.NewLine}{pathList}");
            return skipped;
        }

        #endregion
    }
}
