using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Validation;
using Servy.UI.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.UI.Validation
{
    /// <summary>
    /// Asks the user whether to import or install a service configuration whose executables or startup directories do not
    /// exist on this machine. Shared by the Servy and Servy Manager applications.
    /// </summary>
    /// <remarks>
    /// The prompts are stateless: each method receives the services it uses and the per-application message box caption,
    /// in the same way as <see cref="ServicePathValidator"/>, so neither application keeps a field for it. Only starting the
    /// service checks the paths (Servy.Service): it does not start until the files exist.
    /// </remarks>
    public static class NonExistentPathPrompt
    {
        /// <summary>
        /// Decides an import whose strict validation failed: when the path-skipping validation passes and the only problem is
        /// executables or startup directories that do not exist on this machine, lists them and asks the user whether to import anyway.
        /// </summary>
        /// <param name="processHelper">The helper whose <see cref="IProcessHelper.ValidatePath(string, bool)"/> decides whether a configured path exists.</param>
        /// <param name="messageBoxService">The service that shows the confirmation prompt.</param>
        /// <param name="caption">The caption of the confirmation prompt, supplied by the hosting application.</param>
        /// <param name="skipped">The result of the validation that does not check whether configured paths exist.</param>
        /// <param name="formatName">The format name ("XML" or "JSON"), used in the log.</param>
        /// <param name="path">The configuration file being imported, used in the log.</param>
        /// <returns>
        /// <c>null</c> when missing paths are not the reason the import failed, so the caller shows the original error;
        /// the validation result when the user chose to import anyway; and a result with a <c>null</c> DTO when the user declined.
        /// </returns>
        public static async Task<(bool IsValid, string ErrorMsg, ServiceDto Dto)?> ConfirmImportAsync(
            IProcessHelper processHelper,
            IMessageBoxService messageBoxService,
            string caption,
            (bool IsValid, string ErrorMsg, ServiceDto Dto) skipped,
            string formatName,
            string path)
        {
            if (!skipped.IsValid || skipped.Dto == null)
                return null;

            var notFound = ServicePathValidator.FindNonExistentPaths(skipped.Dto, processHelper.ValidatePath);
            if (notFound.Count == 0)
                return null;

            var pathList = ServicePathValidator.FormatPathList(notFound);
            var message = string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, pathList);
            if (!await messageBoxService.ShowConfirmAsync(message, caption))
            {
                Logger.Info($"{formatName} import of '{path}' declined: its paths do not exist on this machine.");
                return (false, null, null);
            }

            Logger.Warn($"{formatName} file '{path}' imported with paths that do not exist on this machine:{Environment.NewLine}{pathList}");
            return skipped;
        }

        /// <summary>
        /// Decides an install whose configuration may have executables or startup directories that do not exist on this machine:
        /// checks every other rule first, then lists the missing paths and asks the user whether to install anyway.
        /// </summary>
        /// <param name="processHelper">The helper whose <see cref="IProcessHelper.ValidatePath(string, bool)"/> decides whether a configured path exists.</param>
        /// <param name="serviceConfigurationValidator">The validator that checks the other rules and shows their error.</param>
        /// <param name="messageBoxService">The service that shows the confirmation prompt.</param>
        /// <param name="caption">The caption of the confirmation prompt, supplied by the hosting application.</param>
        /// <param name="dto">The configuration of the service to install.</param>
        /// <param name="wrapperExePath">The service wrapper executable passed to the validation, or <c>null</c> to leave it unchecked.</param>
        /// <param name="confirmPassword">The password confirmation passed to the validation, or <c>null</c> when there is none.</param>
        /// <param name="importMode">Passed to the validation: <c>true</c> does not validate the saved credentials again, as for an import.</param>
        /// <param name="validateWhenAllPathsExist">
        /// <c>true</c> to run the full validation, path checks included, when every configured path exists (the Servy app);
        /// <c>false</c> to validate nothing and ask nothing then (the Servy Manager app).
        /// </param>
        /// <param name="cancellationToken">Cancellation token passed to the validation.</param>
        /// <returns>
        /// <c>true</c> when every configured path exists and the full validation passed or was not requested, or when the other
        /// rules pass and the user chose to install anyway; <c>false</c> when a rule fails (the validator shows the error) or the
        /// user declined.
        /// </returns>
        /// <remarks>
        /// Stdout and stderr paths are not listed: they are log files created when the service starts.
        /// </remarks>
        public static async Task<bool> ConfirmInstallAsync(
            IProcessHelper processHelper,
            IServiceConfigurationValidator serviceConfigurationValidator,
            IMessageBoxService messageBoxService,
            string caption,
            ServiceDto dto,
            string wrapperExePath,
            string confirmPassword,
            bool importMode,
            bool validateWhenAllPathsExist,
            CancellationToken cancellationToken)
        {
            var notFound = ServicePathValidator.FindNonExistentPaths(dto, processHelper.ValidatePath);
            if (notFound.Count == 0)
            {
                return !validateWhenAllPathsExist
                    || await serviceConfigurationValidator.ValidateAsync(dto, wrapperExePath, confirmPassword, importMode, cancellationToken);
            }

            if (!await serviceConfigurationValidator.ValidateAsync(dto, wrapperExePath, confirmPassword, importMode, skipPathExistenceChecks: true, cancellationToken: cancellationToken))
            {
                Logger.Warn($"Install of '{dto.Name}' stopped: its configuration is not valid.");
                return false;
            }

            var pathList = ServicePathValidator.FormatPathList(notFound);
            if (!await messageBoxService.ShowConfirmAsync(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, pathList), caption))
            {
                Logger.Info($"Install of '{dto.Name}' cancelled: its paths do not exist on this machine.");
                return false;
            }

            Logger.Warn($"Installing '{dto.Name}' with paths that do not exist on this machine:{Environment.NewLine}{pathList}");
            return true;
        }
    }
}
