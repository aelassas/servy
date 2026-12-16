using Servy.Helpers;
using Servy.Resources;
using Xunit;

namespace Servy.UnitTests.Helpers
{
    public class PasswordPromptValidatorTests
    {
        [Theory]
        [InlineData("", "")]
        [InlineData(null, null)]
        [InlineData("", "secret")]
        [InlineData("secret", "")]
        [InlineData("secret", null)]
        public void Validate_EmptyField_ReturnsTheEmptyFieldMessage(string password, string confirmPassword)
        {
            // Arrange
            var expected = Strings.Msg_PasswordPromptEmpty;

            // Act
            var error = PasswordPromptValidator.Validate(password, confirmPassword);

            // Assert
            Assert.Equal(expected, error);
        }

        [Theory]
        [InlineData("secret", "Secret")]
        [InlineData("secret", "secret ")]
        public void Validate_DifferentFields_ReturnsThePasswordsDontMatchMessage(string password, string confirmPassword)
        {
            // Arrange
            var expected = Core.Resources.Strings.Msg_PasswordsDontMatch;

            // Act
            var error = PasswordPromptValidator.Validate(password, confirmPassword);

            // Assert
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Validate_EqualFields_ReturnsNull()
        {
            // Arrange
            const string password = "p@ss word";

            // Act
            var error = PasswordPromptValidator.Validate(password, password);

            // Assert
            Assert.Null(error);
        }
    }
}
