using Servy.CLI.Models;
using Servy.CLI.Options;
using Servy.Core.DTOs;

namespace Servy.CLI.Validation
{
    /// <summary>
    /// Handles complex validation for the <c>install</c> and <c>update</c> commands.
    /// </summary>
    /// <remarks>
    /// Note: This is currently the only dedicated validator in the CLI project.
    /// The lifecycle commands (Start, Stop, Restart, Status, Uninstall) validate
    /// inline because they only need a service-name check. Show validates inline too:
    /// its name is optional, and it refuses <c>--search</c> together with a name and
    /// <c>--decrypt</c> without one. Export and Import also
    /// validate inline, but additionally check the configuration file type via
    /// <c>Helper.TryParseFileType</c>; Import takes no service name at all and
    /// delegates path canonicalization, UNC blocking and size limits to
    /// <c>ImportGuard.ValidatePathSecurityAndSize</c>. A dedicated validator is
    /// used here because Install and Update are the only commands whose option set
    /// needs cross-field rules over a mapped <c>ServiceDto</c>.
    /// </remarks>
    public interface IServiceInstallValidator
    {
        /// <summary>
        /// Validates the provided service installation options.
        /// </summary>
        /// <param name="opts">
        /// The <see cref="InstallServiceOptions"/> containing the configuration
        /// (paths, account details, and hooks) for the new service.
        /// </param>
        /// <returns>
        /// A <see cref="CommandResult"/> representing the outcome of the validation.
        /// Returns an <c>Ok</c> result if all paths and configurations are valid;
        /// otherwise, returns a <c>Fail</c> result with a specific error message.
        /// </returns>
        CommandResult Validate(InstallServiceOptions opts);

        /// <summary>
        /// Applies the given options to the stored configuration of a service and validates the merged result with the
        /// rules of <see cref="Validate"/>.
        /// </summary>
        /// <param name="opts">The options to change; one that is <c>null</c> keeps the stored value.</param>
        /// <param name="existing">The stored, decrypted configuration of the service. It is not modified.</param>
        /// <param name="merged">The merged configuration when it is valid; otherwise, <c>null</c>.</param>
        /// <returns>
        /// An <c>Ok</c> result if the merged configuration is valid; otherwise, a <c>Fail</c> result with a specific
        /// error message.
        /// </returns>
        CommandResult ValidateUpdate(UpdateServiceOptions opts, ServiceDto existing, out ServiceDto? merged);
    }
}
