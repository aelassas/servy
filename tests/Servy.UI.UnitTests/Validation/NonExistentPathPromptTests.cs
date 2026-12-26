using Moq;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Resources;
using Servy.Testing;
using Servy.UI.Services;
using Servy.UI.Validation;

namespace Servy.UI.UnitTests.Validation
{
    /// <summary>
    /// Tests for the shared <see cref="NonExistentPathPrompt"/>. Both applications call this one implementation for the
    /// missing-path import and install prompts, so the decision tests live here; each application keeps only the tests
    /// that prove it passes its own arguments.
    /// </summary>
    // LogCapture re-initializes the process-wide static Logger, so every class that uses it runs in one collection
    [Collection("StaticLogger")]
    public class NonExistentPathPromptTests
    {
        private const string Caption = "Test caption";
        private const string NotDeployedExe = @"D:\NotDeployed\app.exe";
        private const string NotDeployedDir = @"D:\NotDeployed";
        private const string WrapperExePath = @"C:\Servy\Servy.Service.exe";

        private readonly Mock<IProcessHelper> _processHelperMock;
        private readonly Mock<IServiceConfigurationValidator> _validatorMock;
        private readonly Mock<IMessageBoxService> _messageBoxServiceMock;

        public NonExistentPathPromptTests()
        {
            _processHelperMock = new Mock<IProcessHelper>();
            _validatorMock = new Mock<IServiceConfigurationValidator>(MockBehavior.Strict);
            _messageBoxServiceMock = new Mock<IMessageBoxService>(MockBehavior.Strict);
        }

        /// <summary>
        /// Makes <see cref="IProcessHelper.ValidatePath(string?, bool)"/> report every configured path as existing or as missing.
        /// </summary>
        /// <param name="exists"><c>true</c> when every path exists; <c>false</c> when none does.</param>
        private void PathsExist(bool exists)
            => _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string?>(), It.IsAny<bool>())).Returns(exists);

        /// <summary>
        /// Answers the confirmation prompt with <paramref name="answer"/> and records the message it was shown with.
        /// </summary>
        /// <param name="answer">The user's answer.</param>
        /// <returns>A function that returns the prompt text, or <c>null</c> when the prompt was not shown.</returns>
        private Func<string?> AnswerPrompt(bool answer)
        {
            string? prompt = null;
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption))
                .Callback<string?, string>((message, caption) => prompt = message)
                .ReturnsAsync(answer);
            return () => prompt;
        }

        /// <summary>Creates a configuration whose executable and startup directory are not deployed on this machine.</summary>
        /// <returns>A new configuration with <see cref="NotDeployedExe"/> and <see cref="NotDeployedDir"/>.</returns>
        private static ServiceDto NotDeployedDto()
            => new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };

        /// <summary>The path list the prompts show for <see cref="NotDeployedDto"/>.</summary>
        /// <returns>One line per missing path, as <see cref="Core.Validation.ServicePathValidator.FormatPathList"/> formats it.</returns>
        private static string NotDeployedList()
            => "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;

        #region ConfirmImportAsync

        [Fact]
        public async Task ConfirmImportAsync_PathSkippingValidationFails_ReturnsNullWithoutAsking()
        {
            // Arrange: another rule fails as well, so missing paths are not the reason the import failed
            PathsExist(false);
            var skipped = (false, (string?)"Invalid heartbeat URL", (ServiceDto?)NotDeployedDto());

            // Act
            var result = await NonExistentPathPrompt.ConfirmImportAsync(
                _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "XML", "import.xml");

            // Assert
            Assert.Null(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ConfirmImportAsync_PathSkippingValidationReturnsNoDto_ReturnsNullWithoutAsking()
        {
            // Arrange
            PathsExist(false);
            var skipped = (true, (string?)null, (ServiceDto?)null);

            // Act
            var result = await NonExistentPathPrompt.ConfirmImportAsync(
                _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "JSON", "import.json");

            // Assert
            Assert.Null(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ConfirmImportAsync_NoConfiguredPathIsMissing_ReturnsNullWithoutAsking()
        {
            // Arrange: the path-skipping validation passes and every configured path exists
            PathsExist(true);
            var skipped = (true, (string?)null, (ServiceDto?)NotDeployedDto());

            // Act
            var result = await NonExistentPathPrompt.ConfirmImportAsync(
                _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "XML", "import.xml");

            // Assert
            Assert.Null(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ConfirmImportAsync_PathsDoNotExist_UserConfirms_ReturnsThePathSkippingResult()
        {
            // Arrange
            PathsExist(false);
            var dto = NotDeployedDto();
            var skipped = (true, (string?)null, (ServiceDto?)dto);
            var prompt = AnswerPrompt(true);

            // Act
            var result = await NonExistentPathPrompt.ConfirmImportAsync(
                _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "XML", "import.xml");

            // Assert
            Assert.NotNull(result);
            Assert.True(result!.Value.IsValid);
            Assert.Same(dto, result.Value.Dto);
            Assert.Equal(string.Format(Strings.Msg_ImportPathsNotFoundConfirmation, NotDeployedList()), prompt());
        }

        [Fact]
        public async Task ConfirmImportAsync_PathsDoNotExist_UserDeclines_ReturnsAResultWithoutADto()
        {
            // Arrange
            PathsExist(false);
            var skipped = (true, (string?)null, (ServiceDto?)new ServiceDto { Name = "MovedService", ExecutablePath = NotDeployedExe });
            var prompt = AnswerPrompt(false);

            // Act
            var result = await NonExistentPathPrompt.ConfirmImportAsync(
                _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "JSON", "import.json");

            // Assert
            Assert.NotNull(result);
            Assert.False(result!.Value.IsValid);
            Assert.Null(result.Value.ErrorMsg);
            Assert.Null(result.Value.Dto);
            Assert.Equal(string.Format(Strings.Msg_ImportPathsNotFoundConfirmation, "- executable path: " + NotDeployedExe), prompt());
        }

        #endregion

        #region ConfirmInstallAsync

        [Fact]
        public async Task ConfirmInstallAsync_AllPathsExist_NoValidationRequested_ReturnsTrueWithoutValidatingOrAsking()
        {
            // Arrange: the strict mocks fail the test on any validation or prompt
            PathsExist(true);

            // Act
            var result = await NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, NotDeployedDto(),
                wrapperExePath: null, confirmPassword: null, importMode: true, validateWhenAllPathsExist: false,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _validatorMock.VerifyNoOtherCalls();
            _messageBoxServiceMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConfirmInstallAsync_AllPathsExist_ValidationRequested_ReturnsTheFullValidationWithoutAsking(bool valid)
        {
            // Arrange
            PathsExist(true);
            var dto = NotDeployedDto();
            _validatorMock
                .Setup(v => v.ValidateAsync(dto, WrapperExePath, "secret", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(valid);

            // Act
            var result = await NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, dto,
                WrapperExePath, "secret", importMode: false, validateWhenAllPathsExist: true,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(valid, result);
            _validatorMock.Verify(v => v.ValidateAsync(dto, WrapperExePath, "secret", false, It.IsAny<CancellationToken>()), Times.Once);
            _validatorMock.VerifyNoOtherCalls();
            _messageBoxServiceMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConfirmInstallAsync_PathsDoNotExistAndAnotherRuleFails_ReturnsFalseWithoutAsking(bool validateWhenAllPathsExist)
        {
            // Arrange: the validator (which shows its own error) rejects the configuration for a reason other than the paths
            PathsExist(false);
            var dto = NotDeployedDto();
            _validatorMock
                .Setup(v => v.ValidateAsync(dto, WrapperExePath, "mismatch", true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            // Act
            var result = await NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, dto,
                WrapperExePath, "mismatch", importMode: true, validateWhenAllPathsExist: validateWhenAllPathsExist,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _validatorMock.Verify(v => v.ValidateAsync(dto, WrapperExePath, "mismatch", true, true, It.IsAny<CancellationToken>()), Times.Once);
            _validatorMock.VerifyNoOtherCalls();
            _messageBoxServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ConfirmInstallAsync_PathsDoNotExist_UserConfirms_ReturnsTrue()
        {
            // Arrange
            PathsExist(false);
            var dto = NotDeployedDto();
            _validatorMock
                .Setup(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            var prompt = AnswerPrompt(true);

            // Act
            var result = await NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, dto,
                wrapperExePath: null, confirmPassword: null, importMode: true, validateWhenAllPathsExist: false,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.Equal(string.Format(Strings.Msg_InstallPathsNotFoundConfirmation, NotDeployedList()), prompt());
            _validatorMock.Verify(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()), Times.Once);
            _validatorMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ConfirmInstallAsync_PathsDoNotExist_UserDeclines_ReturnsFalse()
        {
            // Arrange
            PathsExist(false);
            var dto = new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe };
            _validatorMock
                .Setup(v => v.ValidateAsync(dto, WrapperExePath, null, false, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            var prompt = AnswerPrompt(false);

            // Act
            var result = await NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, dto,
                WrapperExePath, confirmPassword: null, importMode: false, validateWhenAllPathsExist: true,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            Assert.Equal(string.Format(Strings.Msg_InstallPathsNotFoundConfirmation, "- executable path: " + NotDeployedExe), prompt());
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption), Times.Once);
        }

        #endregion

        #region Log Lines

        [Theory]
        [InlineData(true, "XML file 'import.xml' imported with paths that do not exist on this machine:")]
        [InlineData(false, "XML import of 'import.xml' declined: its paths do not exist on this machine.")]
        public async Task ConfirmImportAsync_PathsDoNotExist_LogsTheAnswer(bool answer, string expected)
        {
            // Arrange
            PathsExist(false);
            AnswerPrompt(answer);
            var skipped = (true, (string?)null, (ServiceDto?)NotDeployedDto());

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                await NonExistentPathPrompt.ConfirmImportAsync(
                    _processHelperMock.Object, _messageBoxServiceMock.Object, Caption, skipped, "XML", "import.xml");
            });

            // Assert: the accepted import also names each missing path
            Assert.Contains(expected, log);
            Assert.Equal(answer, log.Contains(NotDeployedExe));
        }

        [Theory]
        [InlineData(false, false, "Install of 'StagedService' stopped: its configuration is not valid.")]
        [InlineData(true, false, "Install of 'StagedService' cancelled: its paths do not exist on this machine.")]
        [InlineData(true, true, "Installing 'StagedService' with paths that do not exist on this machine:")]
        public async Task ConfirmInstallAsync_PathsDoNotExist_LogsTheOutcome(bool valid, bool answer, string expected)
        {
            // Arrange
            PathsExist(false);
            AnswerPrompt(answer);
            var dto = NotDeployedDto();
            _validatorMock
                .Setup(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(valid);

            // Act
            var captured = await LogCapture.RunAsync(() => NonExistentPathPrompt.ConfirmInstallAsync(
                _processHelperMock.Object, _validatorMock.Object, _messageBoxServiceMock.Object, Caption, dto,
                wrapperExePath: null, confirmPassword: null, importMode: true, validateWhenAllPathsExist: false,
                TestContext.Current.CancellationToken));

            // Assert: the confirmed install also names each missing path
            Assert.Equal(answer, captured.Result);
            Assert.Contains(expected, captured.Log);
            Assert.Equal(answer, captured.Log.Contains(NotDeployedExe));
        }

        #endregion
    }
}
