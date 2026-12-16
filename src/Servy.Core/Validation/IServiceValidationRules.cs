using Servy.Core.DTOs;

namespace Servy.Core.Validation
{
    /// <summary>
    /// Defines the contract for centralized validation logic of service configurations.
    /// This interface ensures that service definitions meet domain requirements,
    /// security constraints, and system-level path accessibility before persistence or deployment.
    /// </summary>
    public interface IServiceValidationRules
    {
        /// <summary>
        /// Validates a <see cref="ServiceDto"/> against domain requirements, path accessibility, and configuration bounds.
        /// </summary>
        /// <param name="dto">The service configuration data transfer object to validate. Can be null.</param>
        /// <param name="wrapperExePath">
        /// Optional absolute path to the service wrapper executable.
        /// If provided, the validator ensures the file exists on the physical disk.
        /// </param>
        /// <param name="confirmPassword">
        /// Optional password confirmation string. If provided as a non-null string (including empty <c>""</c>),
        /// the validator enforces an exact match against <see cref="ServiceDto.Password"/>. Pass <c>null</c>
        /// when invoking from contexts without a confirmation input field (e.g. CLI or background imports).
        /// </param>
        /// <param name="importMode">
        /// When <c>true</c>, skips the credential-validation stage entirely (used by XML/JSON imports,
        /// whose identity is settled by <see cref="Servy.Core.Helpers.ServiceDtoHelper.ApplyDefaultsAndResetIdentity"/>, not here:
        /// the password is cleared, a passwordless account is kept, and so is a local account that can log on with a blank
        /// password on this machine; any other account is reset to LocalSystem).
        /// </param>
        /// <returns>
        /// A <see cref="ValidationResult"/> containing a collection of errors (blocking issues).
        /// All structural validation failures - including string length-limit or boundary violations - are reported
        /// as blocking errors; there is no separate warnings channel.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method performs a multi-stage validation:
        /// </para>
        /// <list type="bullet">
        /// <item>
        /// <description>
        /// <b>Vital Requirements:</b> Checks for a null DTO, missing mandatory fields (Name, ExecutablePath),
        /// the service-name format and the name reserved for the Servy host service. Each of these returns
        /// immediately, so the result carries that error alone and no later stage runs.
        /// </description>
        /// </item>
        /// <item>
        /// <description>
        /// <b>Field Formats:</b> CPU affinity mask, environment variables, pre-launch environment variables
        /// and service dependencies, each delegated to its own validator. Errors from this stage are
        /// collected rather than returned early.
        /// </description>
        /// </item>
        /// <item>
        /// <description>
        /// <b>Path Integrity:</b> Input executables and the optional wrapper path are resolved through the
        /// injected process helper and must exist; output redirection paths (stdout, stderr and their
        /// pre-launch counterparts) are checked for syntactic validity and directory traversal only,
        /// since they need not exist yet.
        /// </description>
        /// </item>
        /// <item>
        /// <description><b>Configuration Bounds:</b> Ensures timeouts, rotation sizes, and health intervals stay within defined application limits.</description>
        /// </item>
        /// <item>
        /// <description>
        /// <b>Credential Security:</b> Validates account identities via native methods and enforces password
        /// matching logic. This stage runs only when <paramref name="importMode"/> is <c>false</c> <b>and</b>
        /// <see cref="ServiceDto.RunAsLocalSystem"/> is not <c>true</c>; a service configured to run as
        /// LocalSystem has no account or password to verify. Note that an unset (<c>null</c>)
        /// <c>RunAsLocalSystem</c> takes the validating branch and will report a missing-username error.
        /// </description>
        /// </item>
        /// </list>
        /// </remarks>
        ValidationResult Validate(ServiceDto? dto, string? wrapperExePath = null, string? confirmPassword = null, bool importMode = false);

        /// <summary>
        /// Validates a <see cref="ServiceDto"/> like <see cref="Validate(ServiceDto?, string?, string?, bool)"/>, and can
        /// leave out the check that the configured executables and startup directories exist.
        /// </summary>
        /// <param name="dto">The service configuration data transfer object to validate. Can be null.</param>
        /// <param name="wrapperExePath">Optional absolute path to the service wrapper executable, which must exist when provided.</param>
        /// <param name="confirmPassword">Optional password confirmation string; see <see cref="Validate(ServiceDto?, string?, string?, bool)"/>.</param>
        /// <param name="importMode">When <c>true</c>, skips the credential-validation stage, as for an XML/JSON import.</param>
        /// <param name="skipPathExistenceChecks">
        /// When <c>true</c>, a path decorated with <see cref="ServicePathAttribute"/> only has to resolve to an absolute
        /// path; it does not have to exist on this machine. This is what an import with the skip-path-validation option
        /// uses, so a configuration exported on another server keeps its paths. A required path that is empty, and a
        /// path that does not resolve (a relative path, for example), are still errors. The optional
        /// <paramref name="wrapperExePath"/> is still checked for existence.
        /// </param>
        /// <returns>A <see cref="ValidationResult"/> containing the blocking errors.</returns>
        ValidationResult Validate(ServiceDto? dto, string? wrapperExePath, string? confirmPassword, bool importMode, bool skipPathExistenceChecks);
    }
}
