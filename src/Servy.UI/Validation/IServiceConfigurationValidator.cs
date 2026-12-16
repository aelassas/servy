using Servy.Core.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace Servy.UI.Validation
{
    /// <summary>
    /// Provides functionality to validate service configurations and report the outcome to the user.
    /// Shared by the Servy and Servy Manager applications; the caption of the message box is supplied
    /// by the hosting application when the validator is constructed.
    /// </summary>
    public interface IServiceConfigurationValidator
    {
        /// <summary>
        /// Validates the specified service configuration and displays a message box if validation fails.
        /// </summary>
        /// <param name="dto">The service configuration data to validate.</param>
        /// <param name="wrapperExePath">
        /// Optional absolute path to the service wrapper executable. If provided, the validator ensures
        /// the file exists on disk; when <c>null</c> that check is skipped.
        /// </param>
        /// <param name="confirmPassword">
        /// Optional password confirmation string. If provided as a non-null string (including empty <c>""</c>),
        /// an exact match against the configuration's password is enforced. Pass <c>null</c> from contexts
        /// with no confirmation input field, such as imports.
        /// </param>
        /// <param name="importMode">
        /// When <see langword="true"/>, skips the credential stage (account identity and password matching)
        /// in the shared validation rules. Used for configuration imports, which carry no confirmation input.
        /// </param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <returns>
        /// A task that represents the asynchronous validation operation.
        /// The task result contains <see langword="true"/> if validation passed; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="System.OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled before validation starts.</exception>
        Task<bool> ValidateAsync(ServiceDto dto, string wrapperExePath = null, string confirmPassword = null, bool importMode = false, CancellationToken cancellationToken = default);

        /// <summary>
        /// Validates the specified service configuration like
        /// <see cref="ValidateAsync(ServiceDto, string, string, bool, CancellationToken)"/>, and can leave out the check that
        /// the configured executables and startup directories exist. Displays a message box if validation fails.
        /// </summary>
        /// <param name="dto">The service configuration data to validate.</param>
        /// <param name="wrapperExePath">Optional absolute path to the service wrapper executable, which must exist when provided.</param>
        /// <param name="confirmPassword">Optional password confirmation string; <c>null</c> skips the comparison.</param>
        /// <param name="importMode">When <see langword="true"/>, skips the credential stage in the shared validation rules.</param>
        /// <param name="skipPathExistenceChecks">
        /// When <see langword="true"/>, a configured executable or startup directory only has to be an absolute path, so a
        /// configuration whose files are not deployed yet passes; every other rule still applies. When <see langword="false"/>,
        /// this is the same as the overload without the parameter.
        /// </param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns><see langword="true"/> if validation passed; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled before validation starts.</exception>
        Task<bool> ValidateAsync(ServiceDto dto, string wrapperExePath, string confirmPassword, bool importMode, bool skipPathExistenceChecks, CancellationToken cancellationToken);
    }
}
