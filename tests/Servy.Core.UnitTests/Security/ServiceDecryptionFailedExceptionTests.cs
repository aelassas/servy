using Servy.Core.Resources;
using Servy.Core.Security;
using Xunit;

namespace Servy.Core.UnitTests.Security
{
    public class ServiceDecryptionFailedExceptionTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("Password")]
        public void Constructor_Message_ComesFromTheLocalizedResources(string fieldName)
        {
            // Arrange
            var field = fieldName == null
                ? Strings.Msg_ServiceDecryptionAnyField
                : string.Format(Strings.Msg_ServiceDecryptionNamedField, fieldName);
            var expected = string.Format(Strings.Msg_ServiceDecryptionFailed, "MyService", field);

            // Act
            var ex = new ServiceDecryptionFailedException("MyService", fieldName);

            // Assert
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(expected, ex.Message);
            Assert.Contains("aes_key.dat", ex.Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Password")]
        public void ForLegacyEncryption_Message_ComesFromTheLocalizedResources(string fieldName)
        {
            // Arrange
            var field = fieldName == null
                ? Strings.Msg_ServiceDecryptionAnyField
                : string.Format(Strings.Msg_ServiceDecryptionNamedField, fieldName);
            var expected = string.Format(Strings.Msg_ServiceDecryptionLegacyBlocked, "MyService", field);

            // Act
            var ex = ServiceDecryptionFailedException.ForLegacyEncryption("MyService", fieldName, null);

            // Assert
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(expected, ex.Message);
            Assert.True(ex.IsLegacyEncryption);
        }

        [Fact]
        public void Constructor_LogMessage_IsTheEnglishText()
        {
            // Arrange
            const string expected = "The configuration of service 'MyService' was not saved: the sensitive field 'Password' cannot be decrypted " +
                "with the current encryption key (aes_key.dat). The database row was left unchanged. If the key file is corrupt or was " +
                "replaced, copy Servy.db back to the machine that has the original aes_key.dat and export the configuration from there.";

            // Act
            var ex = new ServiceDecryptionFailedException("MyService", "Password");

            // Assert
            // The log stays in English whatever the UI language is
            Assert.Equal(expected, ex.LogMessage);
        }

        [Fact]
        public void ForLegacyEncryption_LogMessage_IsTheEnglishText()
        {
            // Arrange
            const string expected = "The configuration of service 'MyService' was not saved: at least one sensitive field uses the pre-v2 " +
                "encryption of an older Servy version, which this version refuses to decrypt. The encryption key (aes_key.dat) is not " +
                "involved, and the database row was left unchanged. To upgrade the service, export its configuration with a " +
                "v1-compatible version of Servy, remove the service here, then import the exported file.";

            // Act
            var ex = ServiceDecryptionFailedException.ForLegacyEncryption("MyService", null, null);

            // Assert
            // The log stays in English whatever the UI language is
            Assert.Equal(expected, ex.LogMessage);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Constructor_LogMessage_UnknownField_SaysAtLeastOneSensitiveField(string fieldName)
        {
            // Arrange
            const string expected = "The configuration of service 'MyService' was not saved: at least one sensitive field cannot be decrypted " +
                "with the current encryption key (aes_key.dat). The database row was left unchanged. If the key file is corrupt or was " +
                "replaced, copy Servy.db back to the machine that has the original aes_key.dat and export the configuration from there.";
            var expectedMessage = string.Format(Strings.Msg_ServiceDecryptionFailed, "MyService", Strings.Msg_ServiceDecryptionAnyField);

            // Act
            var ex = new ServiceDecryptionFailedException("MyService", fieldName);

            // Assert
            // A null, empty or blank field name is an unknown field, in the log and in the message shown to the user
            Assert.Equal(expected, ex.LogMessage);
            Assert.Equal(expectedMessage, ex.Message);
        }

        [Fact]
        public void ForLegacyEncryption_LogMessage_NamedField_NamesTheField()
        {
            // Arrange
            const string expected = "The configuration of service 'MyService' was not saved: the sensitive field 'Password' uses the pre-v2 " +
                "encryption of an older Servy version, which this version refuses to decrypt. The encryption key (aes_key.dat) is not " +
                "involved, and the database row was left unchanged. To upgrade the service, export its configuration with a " +
                "v1-compatible version of Servy, remove the service here, then import the exported file.";

            // Act
            var ex = ServiceDecryptionFailedException.ForLegacyEncryption("MyService", "Password", null);

            // Assert
            Assert.Equal(expected, ex.LogMessage);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void ForLegacyEncryption_LogMessage_BlankField_SaysAtLeastOneSensitiveField(string fieldName)
        {
            // Arrange
            const string expected = "The configuration of service 'MyService' was not saved: at least one sensitive field uses the pre-v2 " +
                "encryption of an older Servy version, which this version refuses to decrypt. The encryption key (aes_key.dat) is not " +
                "involved, and the database row was left unchanged. To upgrade the service, export its configuration with a " +
                "v1-compatible version of Servy, remove the service here, then import the exported file.";
            var expectedMessage = string.Format(Strings.Msg_ServiceDecryptionLegacyBlocked, "MyService", Strings.Msg_ServiceDecryptionAnyField);

            // Act
            var ex = ServiceDecryptionFailedException.ForLegacyEncryption("MyService", fieldName, null);

            // Assert
            // A blank field name is an unknown field, in the log and in the message shown to the user
            Assert.Equal(expected, ex.LogMessage);
            Assert.Equal(expectedMessage, ex.Message);
        }
    }
}
