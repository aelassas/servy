using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Core.Validation;
using Servy.Testing;

namespace Servy.CLI.UnitTests.Commands
{
    [Collection(ElevationTestCollection.Name)]
    public class ImportServiceCommandTests : TempDirectoryTestBase
    {
        private readonly Mock<IServiceRepository> _serviceRepoMock;
        private readonly Mock<IServiceManager> _serviceManager;
        private readonly Mock<IXmlServiceValidator> _xmlValidatorMock;
        private readonly Mock<IJsonServiceValidator> _jsonValidatorMock;
        private readonly Mock<IProcessHelper> _processHelper;
        private readonly ImportServiceCommand _command;

        // Authentic local paths within safe security boundaries
        private readonly string _legalXmlPath;
        private readonly string _legalJsonPath;

        public ImportServiceCommandTests()
        {
            // ImportServiceCommand has run the elevation pre-flight since #5152, so take the
            // test seam explicitly instead of relying on an elevated host or on a sibling
            // class having left the process-global flag set.
            BaseCommand.BypassElevationCheck = true;

            _serviceRepoMock = new Mock<IServiceRepository>();
            _serviceManager = new Mock<IServiceManager>();
            _xmlValidatorMock = new Mock<IXmlServiceValidator>();
            _jsonValidatorMock = new Mock<IJsonServiceValidator>();
            _processHelper = new Mock<IProcessHelper>();

            _command = new ImportServiceCommand(
                _serviceRepoMock.Object,
                _serviceManager.Object,
                _xmlValidatorMock.Object,
                _jsonValidatorMock.Object,
                _processHelper.Object);

            // Establish safe, legal physical file anchors within the isolated temp directory to fulfill ImportGuard invariants
            _legalXmlPath = Path.Combine(TempDirectory, "legal_import.xml");
            _legalJsonPath = Path.Combine(TempDirectory, "legal_import.json");
        }

        public override void Dispose()
        {
            BaseCommand.BypassElevationCheck = false;

            // Wipe physical artifacts and the tracking directory completely to clean up the workspace safely
            base.Dispose();
        }

        #region Constructor Guard Clauses

        [Fact]
        public void Constructor_NullDependencies_ThrowsArgumentNullException()
        {
            // Arrange / Act / Assert
            Assert.Throws<ArgumentNullException>("serviceRepository", () => new ImportServiceCommand(null!,  _serviceManager.Object, _xmlValidatorMock.Object, _jsonValidatorMock.Object, _processHelper.Object));
            Assert.Throws<ArgumentNullException>("xmlServiceValidator", () => new ImportServiceCommand(_serviceRepoMock.Object,  _serviceManager.Object, null!, _jsonValidatorMock.Object, _processHelper.Object));
            Assert.Throws<ArgumentNullException>("jsonServiceValidator", () => new ImportServiceCommand(_serviceRepoMock.Object,  _serviceManager.Object, _xmlValidatorMock.Object, null!, _processHelper.Object));
            Assert.Throws<ArgumentNullException>("serviceManager", () => new ImportServiceCommand(_serviceRepoMock.Object,  null!, _xmlValidatorMock.Object, _jsonValidatorMock.Object, _processHelper.Object));
            Assert.Throws<ArgumentNullException>("processHelper", () => new ImportServiceCommand(_serviceRepoMock.Object,  _serviceManager.Object, _xmlValidatorMock.Object, _jsonValidatorMock.Object, null!));
        }

        #endregion

        #region ExecuteAsync Base Route & Guard Checks

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task ExecuteAsync_PathIsNullOrWhiteSpace_ReturnsFail(string? invalidPath)
        {
            // Arrange
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = invalidPath! };

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Strings.Msg_PathRequired, result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_ImportGuardFails_PathViolatesSecurityExtension_ReturnsFail()
        {
            // Arrange
            string badExtensionPath = Path.Combine(TempDirectory, "corrupt.txt");
            File.WriteAllText(badExtensionPath, "<ServiceDto/>");

            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = badExtensionPath };

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains(".txt", result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_UnsupportedConfigFileType_ReturnsUnsupportedFileTypeMessage()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<ServiceDto><Name>Test</Name></ServiceDto>");

            // "ini" is not a member of ConfigFileType, so TryParseFileType rejects it up-front and ExecuteAsync returns Msg_UnsupportedFileType.
            var opts = new ImportServiceOptions { ConfigFileType = "ini", Path = _legalXmlPath };

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UnsupportedFileType, "ini"), result.Message);
        }

        #endregion

        #region Format-Specific Tracks (ProcessXmlAsync / ProcessJsonAsync)

        [Fact]
        public async Task ExecuteAsync_XmlFormatTrack_ValidPayload_ReturnsOk()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            var xmlContent = "<ServiceDto><Name>XmlService</Name></ServiceDto>";
            File.WriteAllText(_legalXmlPath, xmlContent);

            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = false };

            var dto = new ServiceDto { Name = "XmlService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportSuccessNoInstall, "XML"), result.Message);

            // Exact token, not It.IsAny: an upsert that passes default matches nothing.
            _serviceRepoMock.Verify(r => r.UpsertAsync(dto, true, true, TestContext.Current.CancellationToken), Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_JsonFormatTrack_ValidPayload_ReturnsOk()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\cmd.exe";
            var jsonContent = "{\"Name\":\"JsonService\"}";
            File.WriteAllText(_legalJsonPath, jsonContent);

            var opts = new ImportServiceOptions { ConfigFileType = "json", Path = _legalJsonPath, InstallService = false };

            var dto = new ServiceDto { Name = "JsonService", ExecutablePath = realPath };
            MockJsonValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportSuccessNoInstall, "JSON"), result.Message);

            // Exact token, not It.IsAny: an upsert that passes default matches nothing.
            _serviceRepoMock.Verify(r => r.UpsertAsync(dto, true, true, TestContext.Current.CancellationToken), Times.Once);
        }

        #endregion

        #region ExecuteAsync Internal Validation Branches

        [Fact]
        public async Task ExecuteAsync_FormatValidationFails_ReturnsInvalidFormatResult()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<Malformed XML>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath };

            MockXmlValidator(false, "Missing close root tag definition context");

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportFormatInvalid, "XML", "Missing close root tag definition context"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_JsonFormatValidationFails_ReturnsInvalidFormatResult()
        {
            // Arrange
            File.WriteAllText(_legalJsonPath, "{ \"Name\": ");
            var opts = new ImportServiceOptions { ConfigFileType = "json", Path = _legalJsonPath };

            MockJsonValidator(false, "Unexpected end of JSON input");

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            // The JSON twin of the XML case above: it pins the formatName argument
            // ProcessJsonAsync supplies and puts MockJsonValidator's errorMsg to work.
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportFormatInvalid, "JSON", "Unexpected end of JSON input"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_ValidatorReturnsNullDto_ReturnsDeserializationFailure()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<ServiceDto />");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath };

            MockXmlValidator(true, dto: null);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Strings.Msg_ImportDeserializationFailure, result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_JsonValidatorReturnsNullDto_ReturnsDeserializationFailure()
        {
            // Arrange
            File.WriteAllText(_legalJsonPath, "{}");
            var opts = new ImportServiceOptions { ConfigFileType = "json", Path = _legalJsonPath };

            MockJsonValidator(true, dto: null);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Strings.Msg_ImportDeserializationFailure, result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_RepositoryUpsertReturnsZero_ReturnsRepoFailure()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto></ServiceDto>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = false };

            var dto = new ServiceDto { Name = "TestService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(0);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportRepoFailure, "XML"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_JsonRepositoryUpsertReturnsZero_ReturnsRepoFailure()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\cmd.exe";
            File.WriteAllText(_legalJsonPath, "{}");
            var opts = new ImportServiceOptions { ConfigFileType = "json", Path = _legalJsonPath, InstallService = false };

            var dto = new ServiceDto { Name = "TestService", ExecutablePath = realPath };
            MockJsonValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(0);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportRepoFailure, "JSON"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_RepositoryThrows_ReturnsHandledExceptionMessage()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto></ServiceDto>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = false };

            var dto = new ServiceDto { Name = "ThrowingService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock
                .Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("boom"));

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // Only the ExecuteWithHandlingAsync catch path formats the action and the suggestion into the
            // message, so asserting both pins the two arguments ExecuteAsync builds for the base wrapper.
            Assert.Equal(
                string.Format(Strings.Msg_CommandFailedTemplate, string.Format(Strings.Msg_ImportServiceAction, _legalXmlPath), "boom")
                    + Environment.NewLine
                    + string.Format(Strings.Msg_SuggestionTemplate, Strings.Msg_ImportServiceSuggestion),
                result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_StoredRowCannotBeDecrypted_ReturnsTheRefusalMessageAndDoesNotInstall()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto></ServiceDto>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = true };

            var dto = new ServiceDto { Name = "PoisonedService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            var refusal = new ServiceDecryptionFailedException("PoisonedService", "Password");
            _serviceRepoMock
                .Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(refusal);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            // The refusal's own message, not the generic command-failed template, and no install attempt.
            Assert.False(result.IsSuccess);
            Assert.Equal(refusal.Message, result.Message);
            _serviceRepoMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        #endregion

        #region ExecuteAsync Property Reflection Invariants

        [Fact]
        public async Task ExecuteAsync_EmptyRequiredPathProperty_ReturnsExecutablePathSpecificFailure()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath };

            var dto = new ServiceDto { Name = "TestService", ExecutablePath = string.Empty };
            MockXmlValidator(true, dto: dto);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InvalidExecutablePath, string.Empty), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_InvalidExecutablePath_ReturnsPathSpecificFailure()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath };

            var dto = new ServiceDto { Name = "TestService", ExecutablePath = @"Z:\Missing\Dir\Engine.exe" };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(p => p.ValidatePath(@"Z:\Missing\Dir\Engine.exe", It.IsAny<bool>())).Returns(false);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InvalidExecutablePath, @"Z:\Missing\Dir\Engine.exe"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_InvalidStartupDirectory_ReturnsPropertySpecificFailure()
        {
            // Arrange
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath };

            // The executable path is valid, but a secondary path property (StartupDirectory) is not, so the
            // violation resolves to that property's own [ServicePath] error resource, not to Msg_InvalidPath.
            var dto = new ServiceDto { Name = "TestService", ExecutablePath = @"C:\Windows\notepad.exe", StartupDirectory = @"Y:\Invalid\Folder" };
            MockXmlValidator(true, dto: dto);

            _processHelper.Setup(p => p.ValidatePath(@"C:\Windows\notepad.exe", true)).Returns(true);
            _processHelper.Setup(p => p.ValidatePath(@"Y:\Invalid\Folder", false)).Returns(false);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Core.Resources.Strings.Msg_InvalidStartupDirectory, result.Message);
        }

        #endregion

        #region ExecuteAsync Workflow Installation Boundaries

        [Fact]
        public async Task ExecuteAsync_ServiceLookupFailsAfterImport_ReturnsLookupFailure()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = true };

            var dto = new ServiceDto { Name = "GhostService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("GhostService", true, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportInstallLookupFailure, "GhostService"), result.Message);
        }

        [Fact]
        public async Task ExecuteAsync_InstallationDomainSucceeds_ReturnsSuccessMessage()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = true };

            var dto = new ServiceDto { Name = "OperationalService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("OperationalService", true, It.IsAny<CancellationToken>())).ReturnsAsync(dto);

            Core.Services.InstallServiceOptions? captured = null;
            _serviceManager
                .Setup(m => m.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<Core.Services.InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportInstallSuccess, "XML", "OperationalService"), result.Message);

            // The import installs with the CLI wrapper, not the desktop app's.
            Assert.NotNull(captured);
            Assert.Equal("OperationalService", captured!.ServiceName);
            Assert.Equal(realPath, captured.RealExePath);
            Assert.Equal(AppConfig.ServyServiceCLIExe, Path.GetFileName(captured.WrapperExePath));

            // Exact token, not It.IsAny: each hand-over that passes default matches nothing.
            var token = TestContext.Current.CancellationToken;
            _serviceRepoMock.Verify(r => r.UpsertAsync(dto, true, true, token), Times.Once);
            _serviceRepoMock.Verify(r => r.GetByNameAsync("OperationalService", true, token), Times.Once);
            _serviceManager.Verify(m => m.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), token), Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_JsonImportWithInstall_HandsTheCallerTokenToTheInstall()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalJsonPath, "{}");
            var opts = new ImportServiceOptions { ConfigFileType = "json", Path = _legalJsonPath, InstallService = true };

            var dto = new ServiceDto { Name = "JsonInstallService", ExecutablePath = realPath };
            MockJsonValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("JsonInstallService", true, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
            _serviceManager
                .Setup(m => m.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());
            var token = TestContext.Current.CancellationToken;

            // Act
            var result = await _command.ExecuteAsync(opts, token);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ImportInstallSuccess, "JSON", "JsonInstallService"), result.Message);

            // Exact token, not It.IsAny: ProcessJsonAsync hands the token to the install step at line 169,
            // separately from its upsert lambda, and a hand-over that passes default matches nothing.
            _serviceRepoMock.Verify(r => r.GetByNameAsync("JsonInstallService", true, token), Times.Once);
            _serviceManager.Verify(m => m.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), token), Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_InstallationDomainFails_ReturnsDomainErrorMessage()
        {
            // Arrange
            var realPath = @"C:\Windows\System32\notepad.exe";
            File.WriteAllText(_legalXmlPath, "<ServiceDto/>");
            var opts = new ImportServiceOptions { ConfigFileType = "xml", Path = _legalXmlPath, InstallService = true };

            var dto = new ServiceDto { Name = "FailInstallService", ExecutablePath = realPath };
            MockXmlValidator(true, dto: dto);
            _processHelper.Setup(ph => ph.ValidatePath(realPath, true)).Returns(true);
            _serviceRepoMock.Setup(r => r.UpsertAsync(dto, true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("FailInstallService", true, It.IsAny<CancellationToken>())).ReturnsAsync(dto);

            var domainError = "Critical Win32 error: SCM database lock timeout reached.";
            _serviceManager.Setup(m => m.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                           .ReturnsAsync(OperationResult.Failure(domainError));

            // Act
            var result = await _command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(domainError, result.Message);
        }

        #endregion

        #region Passwordless Account Import (real XML/JSON validators)

        [Theory]
        [InlineData("xml", @"NT SERVICE\PasswordlessService")]
        [InlineData("json", @"NT SERVICE\PasswordlessService")]
        [InlineData("xml", @"NT AUTHORITY\NetworkService")]
        [InlineData("json", @"DOMAIN\svc_gmsa$")]
        public async Task ExecuteAsync_FileNamesPasswordlessAccount_UpsertsTheAccount(string format, string account)
        {
            // Arrange & Act
            var upserted = await ImportWithRealValidatorsAsync(format, account);

            // Assert
            Assert.NotNull(upserted);
            Assert.False(upserted.RunAsLocalSystem);
            Assert.Equal(account, upserted.UserAccount);
            Assert.Null(upserted.Password);
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task ExecuteAsync_FileNamesAccountThatNeedsAPassword_UpsertsTheLocalSystemBaseline(string format)
        {
            // Arrange & Act
            var upserted = await ImportWithRealValidatorsAsync(format, @"DOMAIN\User");

            // Assert
            Assert.NotNull(upserted);
            Assert.True(upserted.RunAsLocalSystem);
            Assert.Null(upserted.UserAccount);
            Assert.Null(upserted.Password);
        }

        [Theory]
        [InlineData("xml", 0, true)]
        [InlineData("json", 0, true)]
        [InlineData("xml", 1, false)]
        [InlineData("json", 1, false)]
        public async Task ExecuteAsync_FileNamesBlankPasswordLocalAccount_IsKeptOnlyWhenBlankPasswordsAreAllowed(string format, int policy, bool kept)
        {
            // Arrange: LimitBlankPasswordUse = policy, and the account logs on with a blank password
            const string account = @".\servy_blank_cli";
            ServiceDto? upserted;

            // Act
            using (new BlankPasswordProbe(policy, account))
            {
                upserted = await ImportWithRealValidatorsAsync(format, account);
            }

            // Assert
            Assert.NotNull(upserted);
            Assert.Equal(!kept, upserted.RunAsLocalSystem);
            Assert.Equal(kept ? account : null, upserted.UserAccount);
            Assert.Null(upserted.Password);
        }

        /// <summary>
        /// Imports a manifest naming <paramref name="account"/> through a command wired to the production
        /// XML and JSON validators, and returns the definition handed to the repository.
        /// </summary>
        private async Task<ServiceDto?> ImportWithRealValidatorsAsync(string format, string account)
        {
            const string exePath = @"C:\Windows\System32\notepad.exe";
            var path = format == "xml" ? _legalXmlPath : _legalJsonPath;
            var content = format == "xml"
                ? "<ServiceDto><Name>PasswordlessService</Name><ExecutablePath>" + exePath + "</ExecutablePath>" +
                  "<UserAccount>" + account + "</UserAccount><Password>ignored</Password></ServiceDto>"
                : "{\"Name\":\"PasswordlessService\",\"ExecutablePath\":\"" + exePath.Replace(@"\", @"\\") + "\"," +
                  "\"UserAccount\":\"" + account.Replace(@"\", @"\\") + "\",\"Password\":\"ignored\"}";
            File.WriteAllText(path, content);

            _processHelper.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);
            var rules = new ServiceValidationRules(_processHelper.Object);
            var command = new ImportServiceCommand(
                _serviceRepoMock.Object,
                _serviceManager.Object,
                new XmlServiceValidator(rules),
                new JsonServiceValidator(rules),
                _processHelper.Object);

            ServiceDto? upserted = null;
            _serviceRepoMock
                .Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, bool, bool, CancellationToken>((dto, keepState, keepCredentials, token) => upserted = dto)
                .ReturnsAsync(1);

            var opts = new ImportServiceOptions { ConfigFileType = format, Path = path, InstallService = false };

            var result = await command.ExecuteAsync(opts, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, result.Message);
            return upserted;
        }

        #endregion

        #region Test Initialization Mocking Helpers

        private void MockXmlValidator(bool isValid, string? errorMsg = null, ServiceDto? dto = null)
        {
            string? dummy = errorMsg;
            ServiceDto? parsed = dto;
            _xmlValidatorMock
                .Setup(v => v.TryValidate(It.IsAny<string>(), out dummy, out parsed))
                .Returns(isValid);
        }

        private void MockJsonValidator(bool isValid, string? errorMsg = null, ServiceDto? dto = null)
        {
            string? dummy = errorMsg;
            ServiceDto? parsed = dto;
            _jsonValidatorMock
                .Setup(v => v.TryValidate(It.IsAny<string>(), out dummy, out parsed))
                .Returns(isValid);
        }

        #endregion
    }
}
