using System.Diagnostics.CodeAnalysis;

namespace Servy.Core.Services
{
    /// <summary>
    /// Defines a contract for validating JSON service configuration strings before they are
    /// persisted to the repository or applied to the system.
    /// </summary>
    public interface IJsonServiceValidator
    {
        /// <summary>
        /// Attempts to validate the provided JSON string against structural, security,
        /// and domain-specific business rules.
        /// </summary>
        /// <param name="json">The raw JSON configuration string to validate.</param>
        /// <param name="errorMessage">When this method returns <c>false</c>, contains a descriptive error message; otherwise, <c>null</c>.</param>
        /// <returns><c>true</c> if the JSON is structurally sound and meets all domain requirements; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// This method performs the deserialization itself rather than preceding it: it parses the
        /// payload with the same hardened settings the import path uses, runs the shared domain
        /// validation rules over the materialised service definition, and then discards it.
        /// It enforces the configured size limit, rejects unsafe or unknown content, and requires
        /// the properties the Windows Service Control Manager needs (such as ExecutablePath).
        /// A caller that validates and then deserializes the same payload parses it twice.
        /// </remarks>
        bool TryValidate(string? json, [NotNullWhen(false)] out string? errorMessage);

        /// <summary>
        /// Attempts to validate the provided JSON string and hands back the definition it parsed.
        /// </summary>
        /// <param name="json">The raw JSON configuration string to validate.</param>
        /// <param name="errorMessage">When this method returns <c>false</c>, contains a descriptive error message; otherwise, <c>null</c>.</param>
        /// <param name="dto">When this method returns <c>true</c>, contains the parsed service definition with
        /// defaults hydrated and the Global Identity Reset on Import applied; otherwise, <c>null</c>.</param>
        /// <returns><c>true</c> if the JSON is valid and meets domain requirements; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// This is the overload the import pipelines use: it performs the single parse of the payload, so a
        /// caller no longer has to hand the same string to a deserializer afterwards.
        /// </remarks>
        bool TryValidate(string? json, out string? errorMessage, out DTOs.ServiceDto? dto);

        /// <summary>
        /// Attempts to validate the provided JSON string like <see cref="TryValidate(string?, out string?, out DTOs.ServiceDto?)"/>,
        /// and can accept executables and startup directories that do not exist on this machine.
        /// </summary>
        /// <param name="json">The raw JSON configuration string to validate.</param>
        /// <param name="skipPathExistenceChecks">
        /// When <c>true</c>, a configured path only has to resolve to an absolute path, so a configuration exported on
        /// another server keeps its paths; an empty required path, a relative path and every other rule are still errors.
        /// When <c>false</c>, this is the same as the overload without the parameter.
        /// </param>
        /// <param name="errorMessage">When this method returns <c>false</c>, contains a descriptive error message; otherwise, <c>null</c>.</param>
        /// <param name="dto">When this method returns <c>true</c>, contains the parsed service definition with
        /// defaults hydrated and the Global Identity Reset on Import applied; otherwise, <c>null</c>.</param>
        /// <returns><c>true</c> if the JSON is valid under the chosen path rule; otherwise, <c>false</c>.</returns>
        bool TryValidate(string? json, bool skipPathExistenceChecks, out string? errorMessage, out DTOs.ServiceDto? dto);
    }
}
