using Servy.CLI.Helpers;
using Servy.CLI.Models;
using Servy.CLI.Resources;
using Servy.Core.Common;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Core.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Base class for CLI commands providing centralized exception handling for command execution.
    /// </summary>
    public abstract class BaseCommand
    {
        /// <summary>
        /// Test Seam: Enables unit tests to bypass non-mockable static OS environment checks deterministically.
        /// </summary>
        internal static bool BypassElevationCheck = false;

        /// <summary>
        /// Creates a pre-check delegate that verifies if a specific service is in a 'Disabled' state before proceeding with a command.
        /// </summary>
        /// <remarks>
        /// A service whose stored record has <see cref="ServiceDto.PreserveServiceState"/> on passes the check even when it is
        /// 'Disabled': its Start and Restart apply the preserved automatic startup type before the service is started (#8384).
        /// The stored record is read only for a 'Disabled' service. A service that is not stored, or whose record cannot be
        /// read, keeps the check.
        /// </remarks>
        /// <param name="serviceManager">The <see cref="IServiceManager"/> instance used to query current service startup configuration.</param>
        /// <param name="serviceRepository">The <see cref="IServiceRepository"/> used to read whether the stored service preserves its state across system reboots.</param>
        /// <param name="serviceName">The unique name of the service to inspect.</param>
        /// <returns>
        /// A delegate that, when executed, returns a failed <see cref="CommandResult"/> if the service is disabled and does not
        /// preserve its state across system reboots; otherwise, returns <c>null</c> to signal the check passed.
        /// </returns>
        protected Func<CancellationToken, Task<CommandResult>> NotDisabledPreCheck(IServiceManager serviceManager, IServiceRepository serviceRepository, string serviceName) =>
            async token =>
            {
                var startupType = serviceManager.GetServiceStartupType(serviceName, cancellationToken: token);
                if (startupType != ServiceStartType.Disabled) return null;

                return await PreservesServiceStateAsync(serviceRepository, serviceName, token)
                    ? null
                    : CommandResult.Fail(Strings.Msg_ServiceDisabledError);
            };

        /// <summary>
        /// Reads whether the stored service has <see cref="ServiceDto.PreserveServiceState"/> on (#8384).
        /// </summary>
        /// <param name="serviceRepository">The repository holding the stored service.</param>
        /// <param name="serviceName">The name of the service to look up.</param>
        /// <param name="cancellationToken">A token that cancels the repository read.</param>
        /// <returns>
        /// <c>true</c> when the stored service has the option on; <c>false</c> when it is off, when the service is not stored,
        /// or when the record cannot be read (logged as a warning).
        /// </returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
        private static async Task<bool> PreservesServiceStateAsync(IServiceRepository serviceRepository, string serviceName, CancellationToken cancellationToken)
        {
            try
            {
                var service = await serviceRepository.GetByNameAsync(serviceName, decrypt: false, cancellationToken);
                return service?.PreserveServiceState == true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not read whether service '{serviceName}' preserves its state across reboots; keeping the Disabled check.", ex);
                return false;
            }
        }

        /// <summary>
        /// Resolves the invariant status token of a service: the SCM value, then
        /// <see cref="ServiceStatus.Unknown"/> for an installed service whose status cannot be read, then
        /// <see cref="ServiceStatus.NotInstalled"/>.
        /// </summary>
        /// <remarks>
        /// The single fallback ladder shared by the <c>status</c> and <c>show</c> verbs, so both print the
        /// same machine-readable token for the same service. The token is never localized.
        /// </remarks>
        /// <param name="serviceManager">The <see cref="IServiceManager"/> used to query the service.</param>
        /// <param name="serviceName">The service name to query.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>The status token.</returns>
        protected static string ResolveStatusToken(IServiceManager serviceManager, string serviceName, CancellationToken cancellationToken)
        {
            var status = serviceManager.GetServiceStatus(serviceName, cancellationToken: cancellationToken);

            return status?.ToString()
                ?? (serviceManager.IsServiceInstalled(serviceName, cancellationToken)
                        ? nameof(ServiceStatus.Unknown)
                        : nameof(ServiceStatus.NotInstalled));
        }

        /// <summary>
        /// Executes a synchronous command action with common error handling: <see cref="OperationCanceledException"/>
        /// is translated to a clean cancellation result, and all other exceptions are routed through <see cref="HandleException"/>.
        /// </summary>
        /// <param name="commandName">The name of the command executing (e.g., "install", "start"), used in the cancellation message and in the administrator-privileges-required message.</param>
        /// <param name="action">Human-readable description of the attempted operation, used in error messages.</param>
        /// <param name="suggestion">Actionable advice for the user if the command fails.</param>
        /// <param name="task">The synchronous command logic to execute.</param>
        /// <returns>A <see cref="CommandResult"/> representing success or failure of the command.</returns>
        protected CommandResult ExecuteWithHandling(string commandName, string action, string suggestion, Func<CommandResult> task)
        {
            try
            {
                return task();
            }
            catch (OperationCanceledException)
            {
                return CommandResult.Fail(string.Format(Strings.Msg_CommandCancelled, commandName));
            }
            catch (Exception ex)
            {
                return HandleException(ex, commandName, action, suggestion);
            }
        }

        /// <summary>
        /// Executes an asynchronous command action with common error handling: <see cref="OperationCanceledException"/>
        /// is translated to a clean cancellation result, and all other exceptions are routed through <see cref="HandleException"/>.
        /// </summary>
        /// <param name="commandName">The name of the command executing (e.g., "install", "start"), used in the cancellation message and in the administrator-privileges-required message.</param>
        /// <param name="action">Human-readable description of the attempted operation, used in error messages.</param>
        /// <param name="suggestion">Actionable advice for the user if the command fails.</param>
        /// <param name="task">The asynchronous command logic to execute.</param>
        /// <returns>A <see cref="Task{CommandResult}"/> representing success or failure of the command.</returns>
        protected async Task<CommandResult> ExecuteWithHandlingAsync(string commandName, string action, string suggestion, Func<Task<CommandResult>> task)
        {
            try
            {
                return await task();
            }
            catch (OperationCanceledException)
            {
                return CommandResult.Fail(string.Format(Strings.Msg_CommandCancelled, commandName));
            }
            catch (Exception ex)
            {
                return HandleException(ex, commandName, action, suggestion);
            }
        }

        /// <summary>
        /// Centralizes shared service management pre-flight validation, installation assertions, and operation logging.
        /// </summary>
        /// <param name="commandName">The name of the command executing (e.g., "start", "uninstall"), used in the cancellation message, the administrator-privileges-required message, and as the prefix of the post-success-sync warning and the failure log line.</param>
        /// <param name="action">Human-readable description of the attempted operation, used in error messages.</param>
        /// <param name="suggestion">Remediation suggestion provided to the user on failure.</param>
        /// <param name="serviceName">The name of the target Windows service.</param>
        /// <param name="serviceManager">The service manager instance used to manage Windows services.</param>
        /// <param name="operation">The delegate wrapping the actual asynchronous service operation.</param>
        /// <param name="successMessageFormatter">Function used to format the success message string.</param>
        /// <param name="preCheck">Optional asynchronous delegate performing pre-flight checks before the main operation runs; a non-<c>null</c> result ends the command with it.</param>
        /// <param name="onSuccess">Optional asynchronous callback executed after a successful operation to synchronize repository state (e.g. DB upsert). Failures are caught and logged as a warning without failing the command.</param>
        /// <param name="skipInstalledCheck">Optional flag to bypass the <see cref="IServiceManager.IsServiceInstalled"/> pre-flight check, allowing operations (like uninstall) to clean up orphan database records when the SCM service is gone.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A task returning a <see cref="CommandResult"/> representing the operation outcome.</returns>
        protected async Task<CommandResult> ExecuteServiceOperationAsync(
            string commandName,
            string action,
            string suggestion,
            string serviceName,
            IServiceManager serviceManager,
            Func<CancellationToken, Task<OperationResult>> operation,
            Func<string, string> successMessageFormatter,
            Func<CancellationToken, Task<CommandResult>> preCheck = null,
            Func<CancellationToken, Task> onSuccess = null,
            bool skipInstalledCheck = false,
            CancellationToken cancellationToken = default)
        {
            return await ExecuteWithHandlingAsync(commandName, action, suggestion, async () =>
            {
                if (string.IsNullOrWhiteSpace(serviceName))
                    return CommandResult.Fail(Core.Resources.Strings.Msg_ServiceNameRequired);

                if (!BypassElevationCheck)
                {
                    SecurityHelper.EnsureAdministrator();
                }

                if (!skipInstalledCheck)
                {
                    var exists = serviceManager.IsServiceInstalled(serviceName, cancellationToken: cancellationToken);
                    if (!exists)
                    {
                        return CommandResult.Fail(Core.Resources.Strings.Msg_ServiceNotFound);
                    }
                }

                if (preCheck != null)
                {
                    var checkResult = await preCheck(cancellationToken);
                    if (checkResult != null) return checkResult;
                }

                var res = await operation(cancellationToken);
                if (res.IsSuccess)
                {
                    if (onSuccess != null)
                    {
                        try
                        {
                            await onSuccess(cancellationToken);
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn(string.Format(Strings.Msg_PostSuccessSyncFailed, commandName, serviceName, ex.Message));
                        }
                    }

                    var successMsg = successMessageFormatter(serviceName);
                    Logger.Info(successMsg);
                    return CommandResult.Ok(successMsg);
                }
                else
                {
                    var reason = string.IsNullOrWhiteSpace(res.ErrorMessage) ? Strings.Msg_UnknownError : res.ErrorMessage;
                    Logger.Error(string.Format(Strings.Msg_ServiceOperationFailed, commandName, action, reason));
                    return res.ToFailure();
                }
            });
        }

        /// <summary>
        /// Centralizes exception logging and CommandResult formatting for both synchronous and asynchronous command executions.
        /// </summary>
        /// <param name="ex">The thrown exception to process.</param>
        /// <param name="commandName">The name of the command executing, used to format the administrator-privileges-required message.</param>
        /// <param name="action">Human-readable description of the attempted operation, used in error messages.</param>
        /// <param name="suggestion">Actionable remediation suggestion provided to the user upon command failure.</param>
        /// <returns>A <see cref="CommandResult"/> detailing the failure.</returns>
        private CommandResult HandleException(Exception ex, string commandName, string action, string suggestion)
        {
            if (ex is UnauthorizedAccessException)
            {
                Logger.Error(string.Format(Strings.Msg_LogFailedUnauthorized, action), ex);

                var errorMessage = string.Format(Strings.Msg_AdminPrivilegesRequired, commandName);
                return CommandResult.Fail(errorMessage);
            }
            else
            {
                Logger.Error(string.Format(Strings.Msg_LogFailed, action), ex);

                var errorMessage = string.Format(Strings.Msg_CommandFailedTemplate, action, ex.Message);

                if (!string.IsNullOrEmpty(suggestion))
                {
                    var localizedSuggestion = string.Format(Strings.Msg_SuggestionTemplate, suggestion);
                    errorMessage += $"{Environment.NewLine}{localizedSuggestion}";
                }

                return CommandResult.Fail(errorMessage);
            }
        }
    }
}
