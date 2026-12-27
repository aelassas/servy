using Servy.CLI.Helpers;
using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.CLI.Validation;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.Mappers;
using Servy.Core.Security;
using Servy.Core.Services;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.CLI.Commands
{
    /// <summary>
    /// Command to change the configuration of an existing service in place.
    /// </summary>
    public class UpdateServiceCommand : BaseCommand
    {
        private readonly IServiceRepository _serviceRepository;
        private readonly IServiceManager _serviceManager;
        private readonly IServiceInstallValidator _validator;

        /// <summary>
        /// Initializes a new instance of the <see cref="UpdateServiceCommand"/> class.
        /// </summary>
        /// <param name="serviceRepository">The repository that holds the stored configuration.</param>
        /// <param name="serviceManager">Service manager to perform service operations.</param>
        /// <param name="validator">Validator that merges the options into the stored configuration.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="serviceRepository"/>, <paramref name="serviceManager"/> or
        /// <paramref name="validator"/> is <c>null</c>.
        /// </exception>
        public UpdateServiceCommand(IServiceRepository serviceRepository, IServiceManager serviceManager, IServiceInstallValidator validator)
        {
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        }

        /// <summary>
        /// Applies the given options to the stored configuration of a service, and to its Windows service settings when the
        /// service is installed.
        /// </summary>
        /// <param name="opts">Update options; an option that was not given keeps its stored value.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success or failure.</returns>
        public async Task<CommandResult> ExecuteAsync(UpdateServiceOptions opts, CancellationToken cancellationToken = default)
        {
            var action = string.Format(Strings.Msg_UpdateServiceAction, opts.ServiceName);
            var suggestion = Strings.Msg_UpdateServiceSuggestion;

            return await ExecuteWithHandlingAsync("update", action, suggestion, async () =>
            {
                if (string.IsNullOrWhiteSpace(opts.ServiceName))
                    return CommandResult.Fail(Core.Resources.Strings.Msg_ServiceNameRequired);

                if (!BypassElevationCheck)
                {
                    SecurityHelper.EnsureAdministrator();
                }

                var existing = await _serviceRepository.GetByNameAsync(opts.ServiceName, decrypt: true, cancellationToken: cancellationToken);
                if (existing == null)
                {
                    var notFound = string.Format(Strings.Msg_UpdateServiceNotFound, opts.ServiceName);
                    Logger.Error(notFound);
                    return CommandResult.Fail(notFound);
                }

                // SECURITY: a row that does not decrypt came back with its secrets cleared (or, for the disabled pre-v2
                // encryption, still encrypted), so saving it would destroy the stored values.
                if (DecryptionFailureMarker.HasDecryptionFailure(existing))
                {
                    var refused = existing.LegacyEncryptionBlocked
                        ? ServiceDecryptionFailedException.ForLegacyEncryption(existing.Name, null, null)
                        : new ServiceDecryptionFailedException(existing.Name, null);
                    Logger.Error(refused.LogMessage);
                    return CommandResult.Fail(refused.Message);
                }

                // SECURITY: Read sensitive values from environment variables first,
                // falling back to command line options to prevent credential leakage.
                ResolveSensitiveOptions(opts);

                if (!opts.HasUpdates())
                {
                    var noChanges = string.Format(Strings.Msg_UpdateNoChanges, existing.Name);
                    Logger.Info(noChanges);
                    return CommandResult.Ok(noChanges);
                }

                var validation = _validator.ValidateUpdate(opts, existing, out var merged);
                if (!validation.IsSuccess)
                    return validation;

                // A configuration that was imported but never installed has no Windows service to change, and
                // updating it must not install one.
                if (!_serviceManager.IsServiceInstalled(existing.Name, cancellationToken))
                {
                    return await UpdateStoredConfigurationAsync(merged, cancellationToken);
                }

                var wrapperExePath = AppConfig.GetServyCLIServicePath();
                if (!File.Exists(wrapperExePath))
                    return CommandResult.Fail(string.Format(Strings.Msg_WrapperNotFound, wrapperExePath));

                string wrapperExeDir = null;
#if DEBUG
                // Debug builds run the wrapper from the build output, as the install command does
                wrapperExeDir = Path.GetDirectoryName(wrapperExePath);
#endif

                // For an installed service the install operation is an in-place update: it applies every Windows service
                // setting (account rights, vault and pipe access included), then saves the row and keeps its runtime state.
                var res = await ServiceDtoMapper.ToDomain(_serviceManager, merged).InstallAsync(wrapperExeDir, isCLI: true, cancellationToken: cancellationToken);
                if (!res.IsSuccess)
                {
                    var reason = string.IsNullOrWhiteSpace(res.ErrorMessage) ? Strings.Msg_UnknownError : res.ErrorMessage;
                    Logger.Error($"update: failed to update service '{existing.Name}': {reason}");
                    return res.ToFailure();
                }

                var successMsg = string.Format(Strings.Msg_UpdateSuccess, existing.Name);
                Logger.Info(successMsg);
                return CommandResult.Ok(successMsg);
            });
        }

        /// <summary>
        /// Saves the merged configuration of a service that is not installed in Windows.
        /// </summary>
        /// <param name="merged">The validated configuration to save.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="CommandResult"/> indicating success.</returns>
        private async Task<CommandResult> UpdateStoredConfigurationAsync(ServiceDto merged, CancellationToken cancellationToken)
        {
            await _serviceRepository.UpsertAsync(
                merged,
                preserveExistingRuntimeState: true,
                preserveExistingCredentials: false,
                cancellationToken: cancellationToken);

            var savedMsg = string.Format(Strings.Msg_UpdateNotInstalledSuccess, merged.Name);
            Logger.Info(savedMsg);
            return CommandResult.Ok(savedMsg);
        }
    }
}
