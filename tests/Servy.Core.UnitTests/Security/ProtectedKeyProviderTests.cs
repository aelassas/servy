using Servy.Core.Resources;
using Servy.Core.Security;
using System;
using System.Text;
using Xunit;

namespace Servy.Core.UnitTests.Security
{
    /// <summary>
    /// Unit tests for the parts of <see cref="ProtectedKeyProvider"/> that decide how a failure is reported: the
    /// <c>MachineGuid</c> entropy source, through a reader passed to <see cref="ProtectedKeyProvider.GetMachineEntropy"/>,
    /// and the filter that keeps the lock-failure message for failures to take the cross-process lock (#8493).
    /// The fallback arm writes through the static logger, which is why these tests join the logger collection.
    /// </summary>
    [Collection(Logging.LoggerCollection.Name)]
    public class ProtectedKeyProviderTests
    {
        private const string RegistryKeyName = @"HKLM\SOFTWARE\Microsoft\Cryptography";

        #region GetMachineEntropy Tests

        [Fact]
        public void GetMachineEntropy_ReaderReturnsGuid_ReturnsItsUtf8Bytes()
        {
            // Arrange
            const string guid = "6f1c2a3b-4d5e-4f60-8a9b-0c1d2e3f4a5b";

            // Act
            var entropy = ProtectedKeyProvider.GetMachineEntropy(() => guid);

            // Assert
            Assert.Equal(Encoding.UTF8.GetBytes(guid), entropy);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GetMachineEntropy_ReaderReturnsMissingOrBlankValue_FallsBackToMachineName(string? value)
        {
            // Arrange
            var expected = Encoding.UTF8.GetBytes(Environment.MachineName);

            // Act
            var entropy = ProtectedKeyProvider.GetMachineEntropy(() => value);

            // Assert
            Assert.Equal(expected, entropy);
        }

        [Fact]
        public void GetMachineEntropy_ReaderThrowsSecurityException_ThrowsInvalidOperationExceptionNamingTheRegistryKey()
        {
            // Arrange
            var denied = new System.Security.SecurityException("Requested registry access is not allowed.");

            // Act
            var exception = Record.Exception(() => ProtectedKeyProvider.GetMachineEntropy(() => throw denied));

            // Assert: no MachineName fallback; the message names the key and the reason, and keeps the cause
            var failure = Assert.IsType<InvalidOperationException>(exception);
            Assert.Equal(string.Format(Strings.Msg_MachineGuidUnreadable, denied.Message), failure.Message);
            Assert.Contains(RegistryKeyName, failure.Message);
            Assert.Contains(denied.Message, failure.Message);
            Assert.Same(denied, failure.InnerException);
            Assert.False(ProtectedKeyProvider.IsLockFailure(failure));
        }

        [Fact]
        public void GetMachineEntropy_ReaderThrowsUnauthorizedAccessException_ThrowsInvalidOperationExceptionNamingTheRegistryKey()
        {
            // Arrange
            var denied = new UnauthorizedAccessException("Access to the registry key is denied.");

            // Act
            var exception = Record.Exception(() => ProtectedKeyProvider.GetMachineEntropy(() => throw denied));

            // Assert
            var failure = Assert.IsType<InvalidOperationException>(exception);
            Assert.Equal(string.Format(Strings.Msg_MachineGuidUnreadable, denied.Message), failure.Message);
            Assert.Contains(RegistryKeyName, failure.Message);
            Assert.Same(denied, failure.InnerException);
        }

        #endregion

        #region IsLockFailure Tests

        [Fact]
        public void IsLockFailure_UnmarkedSecurityException_ReturnsFalse()
        {
            // Arrange
            var notALockFailure = new System.Security.SecurityException("Requested registry access is not allowed.");

            // Act
            var result = ProtectedKeyProvider.IsLockFailure(notALockFailure);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsLockFailure_UnmarkedTimeoutException_ReturnsFalse()
        {
            // Arrange
            var notALockFailure = new TimeoutException("Some other wait timed out.");

            // Act
            var result = ProtectedKeyProvider.IsLockFailure(notALockFailure);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsLockFailure_MarkedSecurityExceptionAndTimeoutException_ReturnTrue()
        {
            // Arrange
            var lockOpenFailure = ProtectedKeyProvider.MarkLockFailure(new System.Security.SecurityException("Could not establish cross-session lock boundary."));
            var lockTimeout = ProtectedKeyProvider.MarkLockFailure(new TimeoutException("Timed out waiting for cross-process lock."));

            // Act
            var openResult = ProtectedKeyProvider.IsLockFailure(lockOpenFailure);
            var timeoutResult = ProtectedKeyProvider.IsLockFailure(lockTimeout);

            // Assert
            Assert.True(openResult);
            Assert.True(timeoutResult);
        }

        [Fact]
        public void IsLockFailure_MarkedExceptionOfAnotherType_ReturnsFalse()
        {
            // Arrange
            var other = ProtectedKeyProvider.MarkLockFailure(new InvalidOperationException("Not a lock exception type."));

            // Act
            var result = ProtectedKeyProvider.IsLockFailure(other);

            // Assert
            Assert.False(result);
        }

        #endregion
    }
}
