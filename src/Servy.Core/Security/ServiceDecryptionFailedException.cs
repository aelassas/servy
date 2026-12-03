using Servy.Core.Resources;

namespace Servy.Core.Security
{
    /// <summary>
    /// Thrown when a service's configuration would be written although at least one of its sensitive fields cannot be
    /// decrypted with the current encryption key, so the write would replace the stored ciphertext with blanks. Also thrown
    /// when such a service is exported, because the file would be written without its parameters and environment variables.
    /// </summary>
    /// <remarks>
    /// A field that cannot be decrypted is usually the sign of a corrupt or replaced <c>aes_key.dat</c>, or of a database
    /// copied from another machine. The row is left exactly as it is, so the database can be copied back to the machine
    /// that has the right key and the configuration exported from there. A field refused because it still uses the
    /// pre-v2 encryption of an older Servy version is not a key problem: <see cref="ForLegacyEncryption"/> builds the
    /// refusal for that case, with a message that says so and names the upgrade route that works.
    /// </remarks>
    public class ServiceDecryptionFailedException : InvalidOperationException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceDecryptionFailedException"/> class.
        /// </summary>
        /// <param name="serviceName">The service whose row cannot be decrypted.</param>
        /// <param name="fieldName">The first sensitive field that failed to decrypt, or <see langword="null"/> when unknown.</param>
        /// <param name="innerException">The decryption failure, or <see langword="null"/>.</param>
        public ServiceDecryptionFailedException(string? serviceName, string? fieldName, Exception? innerException = null)
            : base(BuildLocalizedMessage(serviceName, fieldName), innerException)
        {
            ServiceName = serviceName;
            FieldName = fieldName;
            LogMessage = BuildMessage(serviceName, fieldName);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceDecryptionFailedException"/> class with a message already built.
        /// </summary>
        /// <param name="serviceName">The service whose row cannot be decrypted.</param>
        /// <param name="fieldName">The first sensitive field that failed to decrypt, or <see langword="null"/> when unknown.</param>
        /// <param name="message">The message shown to the user.</param>
        /// <param name="logMessage">The same message in English, written to the log.</param>
        /// <param name="innerException">The decryption failure, or <see langword="null"/>.</param>
        /// <param name="isLegacyEncryption">Whether the refusal is the policy refusal of the pre-v2 encryption.</param>
        private ServiceDecryptionFailedException(string? serviceName, string? fieldName, string message, string logMessage, Exception? innerException, bool isLegacyEncryption)
            : base(message, innerException)
        {
            ServiceName = serviceName;
            FieldName = fieldName;
            LogMessage = logMessage;
            IsLegacyEncryption = isLegacyEncryption;
        }

        /// <summary>
        /// Creates the refusal for a service whose stored row has a sensitive field that still uses the pre-v2 encryption of
        /// an older Servy version, which this version refuses to decrypt by policy.
        /// </summary>
        /// <param name="serviceName">The service whose row holds the pre-v2 ciphertext.</param>
        /// <param name="fieldName">The first sensitive field refused by the policy, or <see langword="null"/> when unknown.</param>
        /// <param name="innerException">
        /// The policy refusal, or <see langword="null"/> when the refusal comes from a row the read path already flagged
        /// with <see cref="DTOs.ServiceDto.LegacyEncryptionBlocked"/>.
        /// </param>
        /// <returns>
        /// The exception, whose <see cref="IsLegacyEncryption"/> is <see langword="true"/> and whose message says that the encryption key is not involved and that the service must be removed
        /// before the file exported with a v1-compatible version of Servy is imported.
        /// </returns>
        /// <remarks>
        /// The payload was never examined, so naming <c>aes_key.dat</c> as the cause, as <see cref="BuildMessage"/> does,
        /// would send the user looking for another machine's key file. The row is left as it is: removing the service
        /// deletes it, and importing the exported file then writes the configuration with the current encryption.
        /// </remarks>
        public static ServiceDecryptionFailedException ForLegacyEncryption(string? serviceName, string? fieldName, SecureDataLegacyBlockedException? innerException)
            => new ServiceDecryptionFailedException(serviceName, fieldName, BuildLocalizedLegacyMessage(serviceName, fieldName),
                BuildLegacyMessage(serviceName, fieldName), innerException, isLegacyEncryption: true);

        /// <summary>
        /// Gets the service whose row cannot be decrypted.
        /// </summary>
        public string? ServiceName { get; }

        /// <summary>
        /// Gets the first sensitive field that failed to decrypt, or <see langword="null"/> when unknown.
        /// </summary>
        public string? FieldName { get; }

        /// <summary>
        /// Gets the message in English, for the log.
        /// </summary>
        /// <remarks>
        /// <see cref="Exception.Message"/> is shown to the user and comes from the localized resources, in the UI language of
        /// the desktop app or the Manager. The log stays in English whatever that language is, so a caller that logs the
        /// refusal writes this text instead.
        /// </remarks>
        public string LogMessage { get; }

        /// <summary>
        /// Gets whether the refusal is the policy refusal of the pre-v2 encryption of an older Servy version, built by
        /// <see cref="ForLegacyEncryption"/>, rather than a field that does not decrypt with the current key.
        /// </summary>
        /// <remarks>
        /// A caller that shows a message of its own, such as an export, reads this to name the upgrade route instead of
        /// <c>aes_key.dat</c>.
        /// </remarks>
        public bool IsLegacyEncryption { get; }

        /// <summary>
        /// Builds the message shown to the user, from the localized resources.
        /// </summary>
        /// <param name="serviceName">The service name.</param>
        /// <param name="fieldName">The field name, or <see langword="null"/>.</param>
        /// <returns>The message.</returns>
        private static string BuildLocalizedMessage(string? serviceName, string? fieldName)
            => string.Format(Strings.Msg_ServiceDecryptionFailed, serviceName, BuildLocalizedField(fieldName));

        /// <summary>
        /// Builds the message shown to the user when a sensitive field uses the disabled pre-v2 encryption, from the localized
        /// resources.
        /// </summary>
        /// <param name="serviceName">The service name.</param>
        /// <param name="fieldName">The field name, or <see langword="null"/>.</param>
        /// <returns>The message.</returns>
        private static string BuildLocalizedLegacyMessage(string? serviceName, string? fieldName)
            => string.Format(Strings.Msg_ServiceDecryptionLegacyBlocked, serviceName, BuildLocalizedField(fieldName));

        /// <summary>
        /// Builds the localized phrase that names the refused field in the messages shown to the user.
        /// </summary>
        /// <param name="fieldName">The field name, or <see langword="null"/>.</param>
        /// <returns>The phrase for the named field, or the phrase for an unknown field.</returns>
        private static string BuildLocalizedField(string? fieldName)
            => string.IsNullOrWhiteSpace(fieldName)
                ? Strings.Msg_ServiceDecryptionAnyField
                : string.Format(Strings.Msg_ServiceDecryptionNamedField, fieldName);

        /// <summary>
        /// Builds the English message written to the log.
        /// </summary>
        /// <param name="serviceName">The service name.</param>
        /// <param name="fieldName">The field name, or <see langword="null"/>.</param>
        /// <returns>The message.</returns>
        private static string BuildMessage(string? serviceName, string? fieldName)
        {
            var field = string.IsNullOrWhiteSpace(fieldName) ? "at least one sensitive field" : $"the sensitive field '{fieldName}'";
            return $"The configuration of service '{serviceName}' was not saved: {field} cannot be decrypted with the current " +
                   "encryption key (aes_key.dat). The database row was left unchanged. If the key file is corrupt or was replaced, " +
                   "copy Servy.db back to the machine that has the original aes_key.dat and export the configuration from there.";
        }

        /// <summary>
        /// Builds the English message written to the log when a sensitive field uses the disabled pre-v2 encryption.
        /// </summary>
        /// <param name="serviceName">The service name.</param>
        /// <param name="fieldName">The field name, or <see langword="null"/>.</param>
        /// <returns>The message.</returns>
        private static string BuildLegacyMessage(string? serviceName, string? fieldName)
        {
            var field = string.IsNullOrWhiteSpace(fieldName) ? "at least one sensitive field" : $"the sensitive field '{fieldName}'";
            return $"The configuration of service '{serviceName}' was not saved: {field} uses the pre-v2 encryption of an older " +
                   "Servy version, which this version refuses to decrypt. The encryption key (aes_key.dat) is not involved, and the " +
                   "database row was left unchanged. To upgrade the service, export its configuration with a v1-compatible version " +
                   "of Servy, remove the service here, then import the exported file.";
        }
    }
}
