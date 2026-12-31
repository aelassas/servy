using Moq;
using Newtonsoft.Json;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Core.Validation;
using Servy.Manager.Config;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.Testing;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Validation;
using System.Diagnostics;
using Helper = Servy.Core.Helpers.Helper;
using TempFile = Servy.Testing.TempFile;

namespace Servy.Manager.UnitTests.Services
{
    public class ServiceCommandsTests : IDisposable
    {
        private readonly Mock<IServiceManager> _serviceManagerMock;
        private readonly Mock<IServiceRepository> _serviceRepositoryMock;
        private readonly Mock<IMessageBoxService> _messageBoxServiceMock;
        private readonly Mock<IFileDialogService> _fileDialogServiceMock;
        private readonly Mock<IServiceConfigurationValidator> _serviceConfigurationValidatorMock;
        private readonly Mock<IXmlServiceValidator> _xmlServiceValidatorMock;
        private readonly Mock<IJsonServiceValidator> _jsonServiceValidatorMock;
        private readonly Mock<IAppConfiguration> _appConfigMock;
        private readonly Mock<IProcessHelper> _processHelperMock;
        private readonly Mock<IUiDispatcher> _uiDispatcherMock;
        private readonly Mock<ICursorService> _cursorServiceMock;
        private readonly List<ServiceCommands> _created = new List<ServiceCommands>();

        private bool _refreshCalled;
        private string? _removedServiceName;

        public ServiceCommandsTests()
        {
            // Injecting a Mock ServiceManager instead of a real one prevents test hangs
            // and isolates the ServiceCommands logic perfectly.
            _serviceManagerMock = new Mock<IServiceManager>();
            _serviceRepositoryMock = new Mock<IServiceRepository>();
            _messageBoxServiceMock = new Mock<IMessageBoxService>();
            _fileDialogServiceMock = new Mock<IFileDialogService>();
            _serviceConfigurationValidatorMock = new Mock<IServiceConfigurationValidator>();
            _xmlServiceValidatorMock = new Mock<IXmlServiceValidator>();
            _jsonServiceValidatorMock = new Mock<IJsonServiceValidator>();
            _appConfigMock = new Mock<IAppConfiguration>();
            _processHelperMock = new Mock<IProcessHelper>();
            _uiDispatcherMock = new Mock<IUiDispatcher>();
            _cursorServiceMock = new Mock<ICursorService>();

            // Default safe returns for ServiceManager to prevent internal NullRefs
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Configured paths exist unless a test says otherwise, so Install does not ask about missing paths (#8465)
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);
        }

        private ServiceCommands CreateServiceCommands()
        {
            _refreshCalled = false;
            _removedServiceName = null;

            var sut = new ServiceCommands(
                _serviceManagerMock.Object, // Use the Mock!
                _serviceRepositoryMock.Object,
                _messageBoxServiceMock.Object,
                _fileDialogServiceMock.Object,
                name => _removedServiceName = name,
                () =>
                {
                    _refreshCalled = true;
                    return Task.CompletedTask;
                },
                _serviceConfigurationValidatorMock.Object,
                _xmlServiceValidatorMock.Object,
                _jsonServiceValidatorMock.Object,
                _appConfigMock.Object,
                _processHelperMock.Object,
                _uiDispatcherMock.Object,
                _cursorServiceMock.Object
            );
            _created.Add(sut);
            return sut;
        }

        public void Dispose()
        {
            foreach (var sut in _created) sut.Dispose();
        }

        #region Constructor Tests

        /// <summary>
        /// Verifies that passing null for any one of the thirteen constructor dependencies throws an
        /// <see cref="ArgumentNullException"/> whose <see cref="ArgumentException.ParamName"/> names that dependency.
        /// </summary>
        /// <param name="nullIndex">Zero-based position of the constructor argument passed as null.</param>
        /// <param name="expectedParamName">The parameter name the guard must report.</param>
        [Theory]
        [InlineData(0, "serviceManager")]
        [InlineData(1, "serviceRepository")]
        [InlineData(2, "messageBoxService")]
        [InlineData(3, "fileDialogService")]
        [InlineData(4, "removeServiceCallback")]
        [InlineData(5, "refreshCallback")]
        [InlineData(6, "serviceConfigurationValidator")]
        [InlineData(7, "xmlServiceValidator")]
        [InlineData(8, "jsonServiceValidator")]
        [InlineData(9, "appConfig")]
        [InlineData(10, "processHelper")]
        [InlineData(11, "dispatcher")]
        [InlineData(12, "cursorService")]
        public void Constructor_NullDependency_ThrowsArgumentNullExceptionNamingIt(int nullIndex, string expectedParamName)
        {
            // Arrange
            ServiceCommands Build() => new ServiceCommands(
                nullIndex == 0 ? null! : _serviceManagerMock.Object,
                nullIndex == 1 ? null! : _serviceRepositoryMock.Object,
                nullIndex == 2 ? null! : _messageBoxServiceMock.Object,
                nullIndex == 3 ? null! : _fileDialogServiceMock.Object,
                nullIndex == 4 ? null! : (Action<string>)(_ => { }),
                nullIndex == 5 ? null! : (Func<Task>)(() => Task.CompletedTask),
                nullIndex == 6 ? null! : _serviceConfigurationValidatorMock.Object,
                nullIndex == 7 ? null! : _xmlServiceValidatorMock.Object,
                nullIndex == 8 ? null! : _jsonServiceValidatorMock.Object,
                nullIndex == 9 ? null! : _appConfigMock.Object,
                nullIndex == 10 ? null! : _processHelperMock.Object,
                nullIndex == 11 ? null! : _uiDispatcherMock.Object,
                nullIndex == 12 ? null! : _cursorServiceMock.Object);

            // Act
            var ex = Assert.Throws<ArgumentNullException>(Build);

            // Assert
            Assert.Equal(expectedParamName, ex.ParamName);
        }

        #endregion

        #region Import/Export & Config Tests

        [Fact]
        public async Task ImportJsonConfigAsync_ShouldCallRepositoryAndRefresh_WhenValidJson()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            var json = JsonConvert.SerializeObject(dto);

            // A .json path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempFile = new TempFile(".json").Write(json))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(true);

                _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(1);

                ServiceDto? jsonParsedDto = dto;
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out jsonParsedDto)).Returns(true);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()), Times.Once);
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Once);
                _jsonServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.ImportJson_Success, UiAppConfig.Caption), Times.Once);
                Assert.True(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportJsonConfigAsync_ShouldShowDecryptionReason_WhenRepositoryRefusesUndecryptableRow()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            var json = JsonConvert.SerializeObject(dto);
            var refused = new ServiceDecryptionFailedException("MyService", "Password");

            // A .json path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempFile = new TempFile(".json").Write(json))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
                _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(refused);

                ServiceDto? jsonParsedDto = dto;
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out jsonParsedDto)).Returns(true);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(refused.Message, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Servy.Core.Resources.Strings.Msg_UnexpectedError, It.IsAny<string>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportJsonConfigAsync_ShouldShowError_WhenJsonInvalid()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // A .json path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempJsonFile = new TempFile(".json").Write("{ invalid-json }"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempJsonFile.Path);

                string? outErr = "Invalid JSON";
                ServiceDto? jsonParsedDto = null;
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out jsonParsedDto)).Returns(false);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                // Explicit verify constraint ensures that execution actually bypassed the path guard and hit the format validator
                _jsonServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Invalid JSON", UiAppConfig.Caption), Times.Once);

                // The format-validation arm is terminal: the validator's message is the only dialog, so the
                // null-DTO arm below it never adds a second one.
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportXmlConfigAsync_ShouldCallRepositoryAndRefresh_WhenValidXml()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "XmlService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };

            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(ServiceDto));

            // A .xml path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempFile = new TempFile(".xml"))
            {
                using (var writer = new StreamWriter(tempFile.Path))
                {
                    serializer.Serialize(writer, dto);
                }

                _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempFile.Path);

                string? outErr = null;
                ServiceDto? xmlParsedDto = dto;
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out xmlParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

                _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(1);

                // Act
                await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
                _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.ImportXml_Success, UiAppConfig.Caption), Times.Once);
                Assert.True(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportXmlConfigAsync_ShouldShowError_WhenXmlInvalid()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // A .xml path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempXmlFile = new TempFile(".xml").Write("<invalid><xml>"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempXmlFile.Path);

                string? outErr = "Malformed XML";
                ServiceDto? xmlParsedDto = null;
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out xmlParsedDto)).Returns(false);

                // Act
                await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                // Explicit verify constraint ensures that execution actually bypassed the path guard and hit the format validator
                _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Malformed XML", UiAppConfig.Caption), Times.Once);

                // The format-validation arm is terminal: the validator's message is the only dialog, so the
                // null-DTO arm below it never adds a second one.
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ImportConfigAsync_FileDialogCancelled_ReturnsEarlySilently(string? returnedPath)
        {
            // Arrange
            var sut = CreateServiceCommands();
            _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(returnedPath!);

            // Act
            await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

            // Assert
            _jsonServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            Assert.False(_refreshCalled);
        }

        [Fact]
        public async Task ImportConfigAsync_SecurityGuardRejectsPath_DisplaysGuardErrorAndStops()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // A UNC path is refused by ImportGuard before the size check, so no file has to exist on disk
            _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(@"\\MaliciousServer\Share\attack.json");

            // Act
            await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_SecurityUncPathProhibited, UiAppConfig.Caption), Times.Once);

            // Nothing after the guard runs on a refused path
            _jsonServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Never);
            _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(_refreshCalled);
        }

        [Fact]
        public async Task ImportConfigAsync_DeserializationYieldsNull_DisplaysLoadErrorMessage()
        {
            // Arrange
            var sut = CreateServiceCommands();

            using (var tempFile = new TempFile(".json").Write("{}"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                string? outErr = null;
                ServiceDto? jsonParsedDto = null;
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out jsonParsedDto)).Returns(true);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_FailedToLoadJson, UiAppConfig.Caption), Times.Once);
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportConfigAsync_DomainValidationFails_AbortsImportCycle()
        {
            // Arrange
            var sut = CreateServiceCommands();

            using (var tempFile = new TempFile(".json").Write("{}"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                string? outErr = null;
                ServiceDto? jsonParsedDto = new ServiceDto { Name = "InvalidDomain" };
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out jsonParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportConfigAsync_ServiceAlreadyExists_UserConfirms_UpsertsAndRefreshes()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "XmlService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };

            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(ServiceDto));

            using (var tempFile = new TempFile(".xml"))
            {
                using (var writer = new StreamWriter(tempFile.Path))
                {
                    serializer.Serialize(writer, dto);
                }

                _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempFile.Path);

                string? outErr = null;
                ServiceDto? xmlParsedDto = dto;
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out xmlParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(true);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
                _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ImportServiceConfirmation, dto.Name), UiAppConfig.Caption)).ReturnsAsync(true);
                _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);

                // Act
                await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>()), Times.Once);
                _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ImportServiceConfirmation, dto.Name), UiAppConfig.Caption), Times.Once);
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()), Times.Once);
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Once);
                Assert.True(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportConfigAsync_ServiceAlreadyExists_UserDeclines_DoesNotUpsert()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "XmlService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };

            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(ServiceDto));

            using (var tempFile = new TempFile(".xml"))
            {
                using (var writer = new StreamWriter(tempFile.Path))
                {
                    serializer.Serialize(writer, dto);
                }

                _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempFile.Path);

                string? outErr = null;
                ServiceDto? xmlParsedDto = dto;
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out xmlParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
                _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ImportServiceConfirmation, dto.Name), UiAppConfig.Caption)).ReturnsAsync(false);

                // Act
                await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>()), Times.Once);
                _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ImportServiceConfirmation, dto.Name), UiAppConfig.Caption), Times.Once);
                _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ImportConfigAsync_UpsertReturnsZero_DisplaysPersistenceErrorMessage()
        {
            // Arrange
            var sut = CreateServiceCommands();

            using (var tempFile = new TempFile(".json").Write("{}"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                string? outErr = null;
                ServiceDto? jsonParsedDto = new ServiceDto { Name = "FailedUpsert" };
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out outErr, out jsonParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
                _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);

                // Act
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.ImportJson_Error, UiAppConfig.Caption), Times.Once);
                Assert.False(_refreshCalled);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ShouldUseConfiguredPath()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            // Generate a unique target executable path inside the application directory
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);

                // Mock Repository to return a valid domain entity
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });

                ProcessStartInfo? capturedPsi = null;

                // INTERCEPTION SEAM: Capture launch metadata via callback to inspect arguments and prevent actual
                // process creation. The current process is handed back as a non-null Process the SUT can dispose,
                // so this test stays on the successful-launch branch (a null result is the failure branch).
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(() => Process.GetCurrentProcess());

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                _appConfigMock.Verify(c => c.DesktopAppPublishPath, Times.AtLeastOnce);
                Assert.NotNull(capturedPsi);
                Assert.Equal(tempExe.Path, capturedPsi.FileName);
                Assert.True(capturedPsi.UseShellExecute);

                // Argument Validation: Verify the skip-splash flag and quoted service name arguments
                Assert.Equal($"\"{AppConfig.SkipSplashArgument}\" {Helper.Quote(service.Name)}", capturedPsi.Arguments.Trim());

                // The launch succeeded, so no failure dialog was shown
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ForceSoftwareRendering_AppendsRenderingFlagAfterServiceName()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(true);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });

                ProcessStartInfo? capturedPsi = null;

                // A non-null Process keeps this test on the successful-launch branch
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(() => Process.GetCurrentProcess());

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(capturedPsi);
                Assert.Equal(
                    $"\"{AppConfig.SkipSplashArgument}\" {Helper.Quote(service.Name)} {AppConfig.ForceSoftwareRenderingArg}",
                    capturedPsi.Arguments.Trim());

                // The launch succeeded, so no failure dialog was shown
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_LanguageCodeKnown_PassesItToTheDesktopAppAfterTheServiceName()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(true);
                _appConfigMock.Setup(c => c.LanguageCode).Returns("zh-CN");

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });

                ProcessStartInfo? capturedPsi = null;
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(() => Process.GetCurrentProcess());

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(capturedPsi);
                Assert.Equal(
                    $"\"{AppConfig.SkipSplashArgument}\" {Helper.Quote(service.Name)} {AppConfig.ForceSoftwareRenderingArg} {StartupCulture.LanguageArg} zh-CN",
                    capturedPsi.Arguments.Trim());
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_NullServiceParameterAndLanguageCodeKnown_PassesTheLanguageToTheDesktopApp()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write(string.Empty))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);
                _appConfigMock.Setup(c => c.LanguageCode).Returns("en");

                ProcessStartInfo? capturedPsi = null;
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(() => Process.GetCurrentProcess());

                var sut = CreateServiceCommands();

                // Act
                await sut.ConfigureServiceAsync(null, TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(capturedPsi);
                Assert.Equal($"\"{AppConfig.SkipSplashArgument}\" {StartupCulture.LanguageArg} en", capturedPsi.Arguments.Trim());
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        // The "Invalid" arm: a configured path that is not on disk, which is what a stale
        // DesktopAppPublishPath looks like after the desktop app is moved or uninstalled.
        [InlineData(@"C:\definitely\not\here\Servy.exe")]
        public async Task ConfigureServiceAsync_MissingOrInvalidAppPublishPath_ShowsNotFoundError(string configuredPath)
        {
            // Arrange
            var sut = CreateServiceCommands();
            _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(configuredPath);

            // Act
            await sut.ConfigureServiceAsync(new Service { Name = "AnyService" }, TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_DesktopAppNotFound, UiAppConfig.Caption), Times.Once);
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ConfigureServiceAsync_NullServiceParameter_LaunchesAppDirectlyWithoutArguments()
        {
            // Arrange
            // Create an empty tracking file context in the application directory to satisfy the containment guard across build modes
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempTrackingFile = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write(string.Empty))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempTrackingFile.Path);
                _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);

                ProcessStartInfo? capturedPsi = null;

                // INTERCEPTION SEAM: Capture the launch metadata via callback and hand back the current
                // process, a non-null Process the SUT can dispose, without triggering ShellExecute.
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(() => Process.GetCurrentProcess());

                var sut = CreateServiceCommands();

                // Act
                await sut.ConfigureServiceAsync(null, TestContext.Current.CancellationToken);

                // Assert
                // 1. Verify that database checks were bypassed since the target service context parameter was null
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(
                    It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                    Times.Never);

                // 2. HERMETIC VERIFICATION: Positively assert the precise launch state parameters
                Assert.NotNull(capturedPsi);
                Assert.Equal(tempTrackingFile.Path, capturedPsi.FileName);
                Assert.True(capturedPsi.UseShellExecute);

                // 3. ARGUMENT VALIDATION: Ensure only the skip-splash argument is supplied, and no service name payload exists
                Assert.Contains($"\"{AppConfig.SkipSplashArgument}\"", capturedPsi.Arguments);
                Assert.DoesNotContain(AppConfig.ForceSoftwareRenderingArg, capturedPsi.Arguments); // Software rendering turned off in setup

                // Confirm the arguments consist solely of the splash skip payload (and optional whitespace) without any service parameters
                string expectedArgs = $"\"{AppConfig.SkipSplashArgument}\"";
                Assert.Equal(expectedArgs, capturedPsi.Arguments.Trim());

                // 4. The launch succeeded, so no failure dialog was shown
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        /// <summary>
        /// A never-started <see cref="Process"/> that counts explicit disposals.
        /// <see cref="Process"/> overrides <c>Dispose(bool)</c> without calling the base, so <see cref="System.ComponentModel.Component.Disposed"/>
        /// is never raised for it on .NET, even by <see cref="System.ComponentModel.Component.Dispose()"/>,
        /// so overriding <c>Dispose(bool)</c> is the only way to observe it.
        /// </summary>
        private sealed class DisposeCountingProcess : Process
        {
            /// <summary>Gets the number of explicit <see cref="System.ComponentModel.Component.Dispose()"/> calls seen.</summary>
            public int DisposeCount { get; private set; }

            /// <summary>Counts an explicit disposal, then releases the process resources through the base class.</summary>
            /// <param name="disposing"><see langword="true"/> when called from <see cref="System.ComponentModel.Component.Dispose()"/>; <see langword="false"/> from the finalizer.</param>
            protected override void Dispose(bool disposing)
            {
                if (disposing) DisposeCount++;
                base.Dispose(disposing);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ConfigureServiceAsync_ProcessStartsSuccessfully_StartsInTheAppDirectoryAndDisposesTheProcess(bool withService)
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = withService ? new Service { Name = "TestService" } : null;
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            using (var process = new DisposeCountingProcess())
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync("TestService", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = "TestService" });

                ProcessStartInfo? capturedPsi = null;
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => capturedPsi = psi)
                    .Returns(process);

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                // Read inside the using block, so the count excludes the test's own disposal.
                Assert.Equal(1, process.DisposeCount);
                Assert.NotNull(capturedPsi);
                Assert.Equal(baseDir, capturedPsi.WorkingDirectory);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ProcessStartReturnsNull_ShowsLaunchFailedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });

                // A null Process is the launch-failure branch introduced by #5268
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns((Process?)null);

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_DesktopAppLaunchFailed, UiAppConfig.Caption), Times.Once);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_NullServiceParameterAndProcessStartReturnsNull_ShowsLaunchFailedError()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempTrackingFile = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write(string.Empty))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempTrackingFile.Path);
                _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);

                // A null Process is the launch-failure branch of the no-service launch site
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns((Process?)null);

                var sut = CreateServiceCommands();

                // Act
                await sut.ConfigureServiceAsync(null, TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_DesktopAppLaunchFailed, UiAppConfig.Caption), Times.Once);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_WhitespaceServiceName_ShowsInvalidNameError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);

                // Act
                await sut.ConfigureServiceAsync(new Service { Name = " " }, TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_InvalidServiceName, UiAppConfig.Caption), Times.Once);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ServiceNotFoundInDb_ShowsNotFoundError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);

                _serviceRepositoryMock
                    .Setup(r => r.GetByNameAsync("Missing", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((ServiceDto?)null);

                // Act
                await sut.ConfigureServiceAsync(new Service { Name = "Missing" }, TestContext.Current.CancellationToken);

                // Assert
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync("Missing", false, It.IsAny<CancellationToken>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_SuccessfulLaunch_SetsWaitCursorOnceAndResetsItOnceAfterTheLaunch()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });

                var events = new List<string>();
                _cursorServiceMock.Setup(c => c.SetWaitCursor()).Callback(() => events.Add("set"));
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(_ => events.Add("start"))
                    .Returns(() => Process.GetCurrentProcess());
                _cursorServiceMock.Setup(c => c.ResetCursor()).Callback(() => events.Add("reset"));

                // Act
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.Equal(new[] { "set", "start", "reset" }, events);
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ServiceNotFoundInDb_ResetsCursorBeforeTheErrorDialogWithoutTheLaunchDelay()
        {
            // Arrange
            var sut = CreateServiceCommands();
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _serviceRepositoryMock
                    .Setup(r => r.GetByNameAsync("Missing", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((ServiceDto?)null);

                // Captured at the moment the dialog is shown: the cursor must already be back to normal by then
                bool cursorResetWhileDialogOpen = false;
                _messageBoxServiceMock
                    .Setup(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption))
                    .Callback(() => cursorResetWhileDialogOpen = _cursorServiceMock.Invocations.Any(i => i.Method.Name == nameof(ICursorService.ResetCursor)))
                    .Returns(Task.CompletedTask);

                // Act
                var stopwatch = Stopwatch.StartNew();
                await sut.ConfigureServiceAsync(new Service { Name = "Missing" }, TestContext.Current.CancellationToken);
                stopwatch.Stop();

                // Assert
                _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
                Assert.True(stopwatch.ElapsedMilliseconds < AppConfig.DesktopAppLaunchCursorDelayMs,
                    $"A failed launch must not wait for the paint delay, took {stopwatch.ElapsedMilliseconds} ms");
                Assert.True(cursorResetWhileDialogOpen, "The wait cursor must be reset before the error dialog is shown");
            }
        }

        [Fact]
        public async Task ConfigureServiceAsync_ProcessStartReturnsNull_ResetsCursorImmediatelyWithoutTheLaunchDelay()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });
                _processHelperMock.Setup(h => h.Start(It.IsAny<ProcessStartInfo>())).Returns((Process?)null);

                // Act
                var stopwatch = Stopwatch.StartNew();
                await sut.ConfigureServiceAsync(service, TestContext.Current.CancellationToken);
                stopwatch.Stop();

                // Assert
                _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
                Assert.True(stopwatch.ElapsedMilliseconds < AppConfig.DesktopAppLaunchCursorDelayMs,
                    $"A failed launch must not wait for the paint delay, took {stopwatch.ElapsedMilliseconds} ms");
            }
        }

#if !DEBUG
        [Fact]
        public async Task ConfigureServiceAsync_TargetOutsideAppDirectory_RefusesToLaunch()
        {
            // Arrange
            string outside = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(outside, string.Empty);
            _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(outside);
            var sut = CreateServiceCommands();
            try
            {
                // Act
                await sut.ConfigureServiceAsync(new Service { Name = "TestService" }, TestContext.Current.CancellationToken);

                // Assert
                _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_DesktopAppLaunchFailed, UiAppConfig.Caption), Times.Once);
            }
            finally { File.Delete(outside); }
        }
#endif

        #endregion

        #region Passwordless Account Import (real XML/JSON validators)

        [Theory]
        [InlineData("xml", @"NT SERVICE\PasswordlessService")]
        [InlineData("json", @"NT SERVICE\PasswordlessService")]
        [InlineData("xml", @"NT AUTHORITY\LocalService")]
        [InlineData("json", @"DOMAIN\svc_gmsa$")]
        public async Task ImportConfigAsync_FileNamesPasswordlessAccount_UpsertsTheAccount(string format, string account)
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
        public async Task ImportConfigAsync_FileNamesAccountThatNeedsAPassword_UpsertsTheLocalSystemBaseline(string format)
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
        public async Task ImportConfigAsync_FileNamesBlankPasswordLocalAccount_IsKeptOnlyWhenBlankPasswordsAreAllowed(string format, int policy, bool kept)
        {
            // Arrange: LimitBlankPasswordUse = policy, and the account logs on with a blank password
            const string account = @".\servy_blank_manager";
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
        /// Imports a manifest naming <paramref name="account"/> through Manager's import command wired to the
        /// production XML and JSON validators, and returns the definition handed to the repository.
        /// </summary>
        private async Task<ServiceDto?> ImportWithRealValidatorsAsync(string format, string account)
        {
            const string exePath = @"C:\Windows\System32\notepad.exe";
            var content = format == "xml"
                ? "<ServiceDto><Name>PasswordlessService</Name><ExecutablePath>" + exePath + "</ExecutablePath>" +
                  "<UserAccount>" + account + "</UserAccount><Password>ignored</Password></ServiceDto>"
                : "{\"Name\":\"PasswordlessService\",\"ExecutablePath\":\"" + exePath.Replace(@"\", @"\\") + "\"," +
                  "\"UserAccount\":\"" + account.Replace(@"\", @"\\") + "\",\"Password\":\"ignored\"}";

            _processHelperMock.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);
            var rules = new ServiceValidationRules(_processHelperMock.Object);
            var sut = new ServiceCommands(
                _serviceManagerMock.Object,
                _serviceRepositoryMock.Object,
                _messageBoxServiceMock.Object,
                _fileDialogServiceMock.Object,
                name => _removedServiceName = name,
                () =>
                {
                    _refreshCalled = true;
                    return Task.CompletedTask;
                },
                _serviceConfigurationValidatorMock.Object,
                new XmlServiceValidator(rules),
                new JsonServiceValidator(rules),
                _appConfigMock.Object,
                _processHelperMock.Object,
                _uiDispatcherMock.Object,
                _cursorServiceMock.Object);
            _created.Add(sut);

            ServiceDto? upserted = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceRepositoryMock
                .Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, bool, bool, CancellationToken>((dto, keepState, keepCredentials, token) => upserted = dto)
                .ReturnsAsync(1);

            using (var tempFile = new TempFile("." + format).Write(content))
            {
                if (format == "xml")
                {
                    _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string>())).Returns(tempFile.Path);
                    await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);
                }
                else
                {
                    _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string>())).Returns(tempFile.Path);
                    await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);
                }
            }

            return upserted;
        }

        #endregion

        #region ImportConfigAsync Paths That Do Not Exist (#8462)

        // The prompt's own decisions (declined, another rule fails, nothing missing) are tested once, in
        // Servy.UI.UnitTests NonExistentPathPromptTests; the tests here prove this app passes its own arguments.

        private const string NotDeployedExe = @"D:\NotDeployed\app.exe";
        private const string NotDeployedDir = @"D:\NotDeployed";

        /// <summary>
        /// Imports <paramref name="content"/> through the real XML/JSON validators on a machine where no configured path
        /// exists, answering the missing-paths prompt with <paramref name="confirm"/>.
        /// </summary>
        /// <returns>The DTO handed to the repository (null when nothing was saved) and the prompt text (null when not asked).</returns>
        private async Task<(ServiceDto? Upserted, string? Prompt)> ImportWherePathsDoNotExistAsync(string format, string content, bool confirm)
        {
            _processHelperMock.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _processHelperMock.Setup(ph => ph.ResolvePath(It.IsAny<string>())).Returns((string? path) => path);
            string? prompt = null;
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption))
                .Callback<string?, string>((message, caption) => prompt = message)
                .ReturnsAsync(confirm);

            var rules = new ServiceValidationRules(_processHelperMock.Object);
            var sut = new ServiceCommands(
                _serviceManagerMock.Object,
                _serviceRepositoryMock.Object,
                _messageBoxServiceMock.Object,
                _fileDialogServiceMock.Object,
                name => _removedServiceName = name,
                () =>
                {
                    _refreshCalled = true;
                    return Task.CompletedTask;
                },
                _serviceConfigurationValidatorMock.Object,
                new XmlServiceValidator(rules),
                new JsonServiceValidator(rules),
                _appConfigMock.Object,
                _processHelperMock.Object,
                _uiDispatcherMock.Object,
                _cursorServiceMock.Object);
            _created.Add(sut);

            ServiceDto? upserted = null;
            _serviceRepositoryMock
                .Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, bool, bool, CancellationToken>((dto, keepState, keepCredentials, token) => upserted = dto)
                .ReturnsAsync(1);

            using (var tempFile = new TempFile("." + format).Write(content))
            {
                if (format == "xml")
                {
                    _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string>())).Returns(tempFile.Path);
                    await sut.ImportXmlConfigAsync(TestContext.Current.CancellationToken);
                }
                else
                {
                    _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string>())).Returns(tempFile.Path);
                    await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);
                }
            }

            return (upserted, prompt);
        }

        [Fact]
        public async Task ImportXmlConfig_PathsDoNotExist_UserConfirms_SavesThePathsAsTheyAre()
        {
            // Arrange
            var content = "<ServiceDto><Name>MovedService</Name><ExecutablePath>" + NotDeployedExe + "</ExecutablePath>" +
                          "<StartupDirectory>" + NotDeployedDir + "</StartupDirectory></ServiceDto>";

            // Act
            var (upserted, prompt) = await ImportWherePathsDoNotExistAsync("xml", content, confirm: true);

            // Assert
            var expectedList = "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, expectedList), prompt);
            Assert.NotNull(upserted);
            Assert.Equal(NotDeployedExe, upserted!.ExecutablePath);
            Assert.Equal(NotDeployedDir, upserted.StartupDirectory);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.ImportXml_Success, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ImportJsonConfig_PathsDoNotExist_UserConfirms_SavesThePathsAsTheyAre()
        {
            // Arrange
            var content = "{\"Name\":\"MovedService\",\"ExecutablePath\":\"" + NotDeployedExe.Replace(@"\", @"\\") + "\"," +
                          "\"StartupDirectory\":\"" + NotDeployedDir.Replace(@"\", @"\\") + "\"}";

            // Act
            var (upserted, prompt) = await ImportWherePathsDoNotExistAsync("json", content, confirm: true);

            // Assert
            var expectedList = "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, expectedList), prompt);
            Assert.NotNull(upserted);
            Assert.Equal(NotDeployedExe, upserted.ExecutablePath);
            Assert.Equal(NotDeployedDir, upserted.StartupDirectory);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.ImportJson_Success, UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region InstallServiceAsync Paths That Do Not Exist (#8465)

        // The prompt's own decisions (declined, another rule fails, nothing missing) are tested once, in
        // Servy.UI.UnitTests NonExistentPathPromptTests; the tests here prove this app passes its own arguments.

        /// <summary>
        /// Arranges an installable service named <paramref name="name"/> whose saved configuration is <paramref name="dto"/>:
        /// not installed yet, and found in the repository.
        /// </summary>
        /// <param name="name">The name of the service row.</param>
        /// <param name="dto">The saved configuration the repository returns for the service.</param>
        /// <returns>The service row to pass to <see cref="ServiceCommands.InstallServiceAsync(Service?, CancellationToken)"/>.</returns>
        private Service ArrangeInstallableService(string name, ServiceDto dto)
        {
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(name, true, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
            return new Service { Name = name };
        }

        /// <summary>
        /// Runs <paramref name="body"/> with the Debug wrapper folder that <see cref="ServiceCommands.InstallServiceAsync(Service?, CancellationToken)"/>
        /// requires in a Debug build, creating it first when it does not exist and deleting it afterwards when this method created it.
        /// </summary>
        /// <param name="body">The act and assert steps of the test.</param>
        /// <returns>A task that completes when <paramref name="body"/> has completed and the folder has been cleaned up.</returns>
        private static async Task WithDebugWrapperFolderAsync(Func<Task> body)
        {
            string? debugDir = null;
            bool directoryCreatedByTest = false;
#if DEBUG
            debugDir = Path.GetFullPath(AppConfig.ServyServiceManagerDebugFolder);
            try
            {
                if (!Directory.Exists(debugDir))
                {
                    Directory.CreateDirectory(debugDir);
                    directoryCreatedByTest = true;
                }
            }
            catch { /* Ignore creation errors if running in restricted environments */ }
#endif
            try
            {
                await body();
            }
            finally
            {
                if (directoryCreatedByTest && !string.IsNullOrEmpty(debugDir) && Directory.Exists(debugDir))
                {
                    try
                    {
                        Directory.Delete(debugDir, recursive: true);
                    }
                    catch { /* Prevent teardown exceptions from hiding primary assertion faults */ }
                }
            }
        }

        [Fact]
        public async Task InstallServiceAsync_PathsDoNotExist_UserConfirms_InstallsWithThePathsAsTheyAre()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };
            var service = ArrangeInstallableService(dto.Name, dto);
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            string? prompt = null;
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption))
                .Callback<string?, string>((message, caption) => prompt = message)
                .ReturnsAsync(true);
            InstallServiceOptions? installed = null;
            _serviceManagerMock
                .Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((options, token) => installed = options)
                .ReturnsAsync(OperationResult.Success());

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result);
                var expectedList = "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;
                Assert.Equal(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, expectedList), prompt);
                Assert.NotNull(installed);
                Assert.Equal(NotDeployedExe, installed!.RealExePath);
                Assert.Equal(NotDeployedDir, installed.StartupDirectory);
                Assert.True(service.IsInstalled);
            });
        }

        [Fact]
        public async Task InstallServiceAsync_PathsDoNotExist_UserDeclines_DoesNotInstall()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "DeclinedService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };
            var service = ArrangeInstallableService(dto.Name, dto);
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption))
                .ReturnsAsync(false);

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.False(result);
                Assert.False(service.IsInstalled);
                _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
            });
        }

        /// <summary>
        /// Install must hand the caller's token to its repository lookup and, when configured paths do not exist,
        /// to the path-skipping validation, not <c>default</c> (residual of #8076).
        /// </summary>
        [Fact]
        public async Task InstallServiceAsync_PathsDoNotExist_ForwardsTheCallersTokenToTheLookupAndTheValidation()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "TokenService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };
            var service = ArrangeInstallableService(dto.Name, dto);
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, null, null, true, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption))
                .ReturnsAsync(true);
            _serviceManagerMock
                .Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // A token of its own, so a hand-over that passes default matches nothing.
            using (var cts = new CancellationTokenSource())
            {
                var token = cts.Token;

                await WithDebugWrapperFolderAsync(async () =>
                {
                    // Act
                    var result = await sut.InstallServiceAsync(service, token);

                    // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
                    Assert.True(result);
                    _serviceRepositoryMock.Verify(r => r.GetByNameAsync(dto.Name, true, token), Times.Once);
                    _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(dto, null, null, true, true, token), Times.Once);
                });
            }
        }

        [Fact]
        public async Task InstallServiceAsync_AllPathsExist_InstallsWithoutAskingOrValidating()
        {
            // Arrange: the fixture's ValidatePath reports every configured path as existing
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "DeployedService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };
            var service = ArrangeInstallableService(dto.Name, dto);

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result);
                _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.Is<InstallServiceOptions>(o => o.ServiceName == dto.Name), It.IsAny<CancellationToken>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                _serviceConfigurationValidatorMock.Verify(
                    v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                    Times.Never);
                _serviceConfigurationValidatorMock.Verify(
                    v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                    Times.Never);
            });
        }

        #endregion

        #region Lifecycle Methods Tests

        [Fact]
        public async Task StartServiceAsync_ShouldCallServiceManager()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            // 1. Must mock repository so GetServiceDomain succeeds
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });

            // 2. Mock state to allow start
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);

            // Act
            var result = await sut.StartServiceAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);

            // On success the wrapper flips the UI model's status to match the verb
            Assert.Equal(ServiceStatus.Running, service.Status);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Core.Resources.Strings.Msg_ServiceStarted, service.Name), UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task StartServiceAsync_ServiceIsDisabled_ReturnsFalseAndDisplaysDisabledError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "DisabledService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(result);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ShowInfoDialogs_ProductionSeam_FollowsTheProcessWideSetting(bool enabled)
        {
            // Arrange
            var original = InfoDialogSettings.IsEnabled;
            var showInfoDialogs = TestReflection.GetField<Func<bool>>(CreateServiceCommands(), "_showInfoDialogs");

            try
            {
                InfoDialogSettings.IsEnabled = enabled;

                // Act
                var shown = showInfoDialogs();

                // Assert
                Assert.Equal(enabled, shown);
            }
            finally
            {
                InfoDialogSettings.IsEnabled = original;
            }
        }

        [Fact]
        public async Task StartServiceAsync_InfoDialogsTurnedOff_StartsWithoutTheInfoDialog()
        {
            // Arrange
            var sut = CreateServiceCommands();
            TestReflection.SetField(sut, "_showInfoDialogs", (Func<bool>)(() => false));
            var service = new Service { Name = "QuietStartService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.Equal(ServiceStatus.Running, service.Status);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StartServiceAsync_InfoDialogsTurnedOffAndServiceDisabled_StillShowsTheError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            TestReflection.SetField(sut, "_showInfoDialogs", (Func<bool>)(() => false));
            var service = new Service { Name = "QuietDisabledService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StopServiceAsync_ServiceIsDisabled_StillStopsWithoutDisabledError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "DisabledButRunning" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.StopServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StopServiceAsync_ShouldCallServiceManager()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });

            // Act
            var result = await sut.StopServiceAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);

            // On success the wrapper flips the UI model's status to match the verb
            Assert.Equal(ServiceStatus.Stopped, service.Status);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Core.Resources.Strings.Msg_ServiceStopped, service.Name), UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task RestartServiceAsync_ShouldCallServiceManager()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });

            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Automatic);

            // Act
            var result = await sut.RestartServiceAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);

            // On success the wrapper flips the UI model's status to match the verb
            Assert.Equal(ServiceStatus.Running, service.Status);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Core.Resources.Strings.Msg_ServiceRestarted, service.Name), UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task RestartServiceAsync_ServiceIsDisabled_AbortsWithDisabledError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "DisabledService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.RestartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
        }

        /// <summary>
        /// A service with PreserveServiceState on skips the Disabled pre-check on Start: its start applies the preserved
        /// automatic startup type before the service is started, so a Disabled SCM startup type must not refuse it (#8384).
        /// </summary>
        [Fact]
        public async Task StartServiceAsync_PreserveServiceStateOnAndScmDisabled_SkipsDisabledPreCheckAndStarts()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "PreservedDisabled" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, PreserveServiceState = true });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(m => m.GetServiceStartupType(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, It.IsAny<string>()), Times.Never);
        }

        /// <summary>
        /// A service with PreserveServiceState on skips the Disabled pre-check on Restart: its start phase applies the
        /// preserved automatic startup type before the service is started, so a Disabled SCM startup type must not refuse
        /// it (#8384).
        /// </summary>
        [Fact]
        public async Task RestartServiceAsync_PreserveServiceStateOnAndScmDisabled_SkipsDisabledPreCheckAndRestarts()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "PreservedDisabled" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, PreserveServiceState = true });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.RestartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(m => m.GetServiceStartupType(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceDisabledError, It.IsAny<string>()), Times.Never);
        }

        /// <summary>
        /// The bulk Start, Stop and Restart of the main window call these commands with <c>showMessageBox: false</c>. Each
        /// one goes through the matching PreserveServiceState helper of <see cref="IServiceManager"/>, never through the plain
        /// operation, so the bulk actions follow the same startup-type transitions as the single ones (#8384).
        /// </summary>
        [Fact]
        public async Task LifecycleCommands_BulkCallShape_RouteThroughPreservingStateHelpers()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "BulkPreserved" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, PreserveServiceState = true });
            // No startup type is arranged: with PreserveServiceState on, Start and Restart skip the Disabled pre-check,
            // and Stop never runs it (checkDisabled: false).

            // Act
            var started = await sut.StartServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);
            var stopped = await sut.StopServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);
            var restarted = await sut.RestartServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(started);
            Assert.True(stopped);
            Assert.True(restarted);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(m => m.StartServiceAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.StopServiceAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.RestartServiceAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteServiceCommandAsync_NullOrWhitespaceServiceInput_ReturnsFalseImmediately()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Act & Assert Flow Branch Lookups
            Assert.False(await sut.StartServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.StartServiceAsync(new Service { Name = "" }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.StartServiceAsync(new Service { Name = "  " }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.StopServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.StopServiceAsync(new Service { Name = "" }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.StopServiceAsync(new Service { Name = "  " }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.RestartServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.RestartServiceAsync(new Service { Name = "" }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.RestartServiceAsync(new Service { Name = "  " }, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ExecuteServiceCommandAsync_ServiceNotFoundInRepository_ReturnsFalseAndShowsNotFoundError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "MissingRepoService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommandAsync_OperationReturnsFailureWithCustomMessage_DisplaysMessage()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "FailingOpService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Custom Core Critical Crash Error Context"));

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Custom Core Critical Crash Error Context", UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task StartServiceAsync_ShowMessageBoxFalse_SuccessShowsNoDialog()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "BulkStart" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.Equal(ServiceStatus.Running, service.Status);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task StartServiceAsync_ShowMessageBoxFalse_FailureShowsNoDialogButReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "BulkStartFails" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("boom"));

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        /// <summary>
        /// Start, Stop, Restart and Uninstall (plus their shared repository lookup and the disabled pre-check)
        /// must hand the caller's token to the collaborators, not <c>default</c>.
        /// </summary>
        [Fact]
        public async Task LifecycleCommands_ForwardTheCallersToken()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;

            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);

            // Act
            await sut.StartServiceAsync(service, showMessageBox: false, cancellationToken: token);
            await sut.StopServiceAsync(service, showMessageBox: false, cancellationToken: token);
            await sut.RestartServiceAsync(service, showMessageBox: false, cancellationToken: token);
            await sut.UninstallServiceAsync(service, token);

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), token), Times.Once);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(service.Name, It.IsAny<bool>(), token), Times.Once);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(service.Name, It.IsAny<bool>(), token), Times.Once);
            _serviceManagerMock.Verify(m => m.UninstallServiceAsync(service.Name, token), Times.Once);

            // The pre-checks: one repository lookup per command, one startup-type read for Start and Restart
            // (Stop passes checkDisabled: false).
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, true, token), Times.Exactly(4));
            _serviceManagerMock.Verify(m => m.GetServiceStartupType(service.Name, token), Times.Exactly(2));
        }

        /// <summary>
        /// Search must hand the caller's token to the repository, not <c>default</c> (the non-lifecycle half of #8076).
        /// </summary>
        [Fact]
        public async Task SearchServicesAsync_ForwardsTheCallersTokenToTheRepository()
        {
            // Arrange
            var sut = CreateServiceCommands();
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _serviceRepositoryMock.Setup(r => r.SearchAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ServiceDto>());

            // Act
            await sut.SearchServicesAsync("x", calculatePerf: false, token);

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceRepositoryMock.Verify(r => r.SearchAsync("x", false, token), Times.Once);
        }

        /// <summary>
        /// Configure must hand the caller's token to the repository lookup, not <c>default</c> (the non-lifecycle half of #8076).
        /// </summary>
        [Fact]
        public async Task ConfigureServiceAsync_ForwardsTheCallersTokenToTheRepository()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            string baseDir = AppFoldersHelper.GetAppDirectory();

            using (var tempExe = new TempFile(baseDir, $"test_desktop_{Guid.NewGuid():N}.exe").Write("dummy"))
            {
                _appConfigMock.Setup(c => c.DesktopAppPublishPath).Returns(tempExe.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ServiceDto { Name = service.Name });
                _processHelperMock.Setup(h => h.Start(It.IsAny<ProcessStartInfo>())).Returns(() => Process.GetCurrentProcess());

                // Act
                await sut.ConfigureServiceAsync(service, token);

                // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, false, token), Times.Once);
            }
        }

        /// <summary>
        /// Remove must hand the caller's token to the existence lookup, the delete and the vault revocation,
        /// not <c>default</c> (the non-lifecycle half of #8076).
        /// </summary>
        [Fact]
        public async Task RemoveServiceAsync_ForwardsTheCallersTokenToTheCollaborators()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            var record = new ServiceDto { Name = service.Name, RunAsLocalSystem = false, UserAccount = @".\svc-account" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(record);
            _serviceRepositoryMock.Setup(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(1);

            // Act
            await sut.RemoveServiceAsync(service, token);

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, false, token), Times.Once);
            _serviceRepositoryMock.Verify(r => r.DeleteAsync(service.Name, token), Times.Once);
            _serviceManagerMock.Verify(m => m.RevokeVaultAccessIfUnusedAsync(record, token), Times.Once);
        }

        /// <summary>
        /// Export must hand the caller's token to the decrypting repository lookup, not <c>default</c>
        /// (the non-lifecycle half of #8076).
        /// </summary>
        [Fact]
        public async Task ExportServiceToXmlAsync_ForwardsTheCallersTokenToTheRepository()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            var record = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(record);

            using (var targetPath = new TempFile("_export_test.xml"))
            {
                _fileDialogServiceMock.Setup(f => f.SaveXml(It.IsAny<string>())).Returns(targetPath.Path);

                // Act
                await sut.ExportServiceToXmlAsync(service, token);
            }

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, true, token), Times.Once);
        }

        /// <summary>
        /// The JSON twin of the export token test: <c>ExportServiceToJsonAsync</c> is its own hand-over
        /// to the shared helper, so the XML pin does not cover it.
        /// </summary>
        [Fact]
        public async Task ExportServiceToJsonAsync_ForwardsTheCallersTokenToTheRepository()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            var record = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(record);

            using (var targetPath = new TempFile("_export_test.json"))
            {
                _fileDialogServiceMock.Setup(f => f.SaveJson(It.IsAny<string>())).Returns(targetPath.Path);

                // Act
                await sut.ExportServiceToJsonAsync(service, token);
            }

            // Assert - an exact token, not It.IsAny: ExportServiceToJsonAsync hands it to ExportServiceConfigAsync.
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, true, token), Times.Once);
        }

        /// <summary>
        /// Import must hand the caller's token to the validator, the existence lookup and the upsert,
        /// not <c>default</c> (the non-lifecycle half of #8076).
        /// </summary>
        [Fact]
        public async Task ImportJsonConfigAsync_ForwardsTheCallersTokenToTheCollaborators()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
            _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            ServiceDto? jsonParsedDto = dto;
            _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out jsonParsedDto)).Returns(true);

            using (var tempFile = new TempFile(".json").Write(JsonConvert.SerializeObject(dto)))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);

                // Act
                await sut.ImportJsonConfigAsync(token);
            }

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, token), Times.Once);
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(dto.Name, false, token), Times.Once);
            _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, token), Times.Once);
        }

        /// <summary>
        /// The XML twin of the import token test: <c>ImportXmlConfigAsync</c> is its own hand-over
        /// to the shared helper, so the JSON pin does not cover it.
        /// </summary>
        [Fact]
        public async Task ImportXmlConfigAsync_ForwardsTheCallersTokenToTheCollaborators()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(dto);
            _serviceRepositoryMock.Setup(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, It.IsAny<CancellationToken>())).ReturnsAsync(1);
            ServiceDto? xmlParsedDto = dto;
            _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out xmlParsedDto)).Returns(true);

            using (var tempFile = new TempFile(".xml").Write("<ServiceDto />"))
            {
                _fileDialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempFile.Path);

                // Act
                await sut.ImportXmlConfigAsync(token);
            }

            // Assert - an exact token, not It.IsAny: ImportXmlConfigAsync hands it to ImportConfigAsync.
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), true, token), Times.Once);
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(dto.Name, false, token), Times.Once);
            _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), true, true, token), Times.Once);
        }

        [Fact]
        public async Task InstallServiceAsync_ShouldCallServiceManager()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            // 1. Bypass Service Exists check
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);

            // 2. Provide Domain Object
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, ExecutablePath = "C:\\test.exe" });

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result, "InstallServiceAsync returned false. The Directory.Exists validation likely failed.");
                // Exact token, not It.IsAny: the install and its pre-check must receive the caller's token.
                var token = TestContext.Current.CancellationToken;
                _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.Is<InstallServiceOptions>(o => o.ServiceName == service.Name), token), Times.Once);
                _serviceManagerMock.Verify(m => m.IsServiceInstalled(service.Name, token), Times.Once);

                // The success tail: the UI model is flipped and the user is told
                Assert.True(service.IsInstalled);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Core.Resources.Strings.Msg_ServiceInstalled, service.Name), UiAppConfig.Caption), Times.Once);
            });
        }

        [Fact]
        public async Task InstallServiceAsync_InfoDialogsTurnedOff_InstallsWithoutTheInfoDialog()
        {
            // Arrange
            var sut = CreateServiceCommands();
            TestReflection.SetField(sut, "_showInfoDialogs", (Func<bool>)(() => false));
            var service = new Service { Name = "QuietInstallService" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, ExecutablePath = "C:\\test.exe" });

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result);
                Assert.True(service.IsInstalled);
                _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.Is<InstallServiceOptions>(o => o.ServiceName == service.Name), It.IsAny<CancellationToken>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            });
        }

        [Fact]
        public async Task InstallServiceAsync_NullOrWhitespaceServiceInput_ReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Act & Assert
            Assert.False(await sut.InstallServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.InstallServiceAsync(new Service { Name = string.Empty }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.InstallServiceAsync(new Service { Name = "  " }, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task InstallServiceAsync_ServiceAlreadyInstalledButUserCancelsOverwrite_ReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "AlreadyHereService" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(true);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ServiceAlreadyExists, service.Name), UiAppConfig.Caption)).ReturnsAsync(false);

            // Act
            var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ServiceAlreadyExists, service.Name), UiAppConfig.Caption), Times.Once);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallServiceAsync_ServiceAlreadyInstalledAndUserConfirmsOverwrite_ProceedsWithInstall()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "AlreadyHereService" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(true);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ServiceAlreadyExists, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, ExecutablePath = "C:\\test.exe" });

            await WithDebugWrapperFolderAsync(async () =>
            {
                // Act
                var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.True(result, "InstallServiceAsync returned false. The Directory.Exists validation likely failed.");
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(string.Format(Strings.Msg_ServiceAlreadyExists, service.Name), UiAppConfig.Caption), Times.Once);
                _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.Is<InstallServiceOptions>(o => o.ServiceName == service.Name), It.IsAny<CancellationToken>()), Times.Once);
            });
        }

        [Fact]
        public async Task InstallServiceAsync_ServiceNotFoundInDb_ShowsNotFoundErrorAndReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "MissingInstallDbRecord" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task InstallServiceAsync_ManagerInstallFailsWithCustomMessage_DisplaysMessageAndReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "FailingInstallation" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name, ExecutablePath = "C:\\fail.exe" });
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("Access Denied Error Code 5"));

            // Act
            var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Access Denied Error Code 5", UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallServiceAsync_ShouldCallServiceManager()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            // 1. Auto-Confirm prompt
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

            // 2. Provide Domain Object
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });

            // Act
            var result = await sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.UninstallServiceAsync(service.Name, It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(service.Name, _removedServiceName); // Verifies the UI callback was invoked
        }

        [Fact]
        public async Task UninstallServiceAsync_NullOrWhitespaceServiceInput_ReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Act & Assert
            Assert.False(await sut.UninstallServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.UninstallServiceAsync(new Service { Name = "\t" }, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task UninstallServiceAsync_ConfirmationDeniedByUser_ReturnsFalseEarly()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "SaveMeService" };
            var prompt = string.Format(Strings.Msg_UninstallServiceConfirm, service.Name);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(prompt, UiAppConfig.Caption)).ReturnsAsync(false);

            // Act
            var result = await sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(prompt, UiAppConfig.Caption), Times.Once);
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task UninstallServiceAsync_ServiceMissingFromDbLookup_ShowsNotFoundError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "GhostService" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_UninstallServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallServiceAsync_ManagerUninstallReturnsFailure_DisplaysErrorMessage()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "UnstoppableService" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_UninstallServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("Service is marked for deletion hook lockout"));

            // Act
            var result = await sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Service is marked for deletion hook lockout", UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task RemoveServiceAsync_ShouldCallRepositoryDelete()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });

            _serviceRepositoryMock.Setup(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(1);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceRepositoryMock.Verify(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(service.Name, _removedServiceName);
        }

        [Fact]
        public async Task RemoveServiceAsync_ServiceUnderCustomAccount_RevokesItsVaultAccessAfterTheDelete()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };
            var record = new ServiceDto { Name = service.Name, RunAsLocalSystem = false, UserAccount = @".\svc-account" };
            var order = new List<string>();

            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(record);
            _serviceRepositoryMock.Setup(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("delete")).ReturnsAsync(1);
            _serviceManagerMock.Setup(m => m.RevokeVaultAccessIfUnusedAsync(It.IsAny<ServiceDto?>(), It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("revoke")).Returns(Task.CompletedTask);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.RevokeVaultAccessIfUnusedAsync(record, It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(new[] { "delete", "revoke" }, order);
        }

        [Fact]
        public async Task RemoveServiceAsync_RepositoryDeleteReturnsZeroRows_RevokesNothing()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "TestService" };

            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name, RunAsLocalSystem = false, UserAccount = @".\svc-account" });
            _serviceRepositoryMock.Setup(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(0);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _serviceManagerMock.Verify(m => m.RevokeVaultAccessIfUnusedAsync(It.IsAny<ServiceDto?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task RemoveServiceAsync_NullOrWhitespaceServiceInput_ReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Act & Assert
            Assert.False(await sut.RemoveServiceAsync(null, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.RemoveServiceAsync(new Service { Name = string.Empty }, cancellationToken: TestContext.Current.CancellationToken));
            Assert.False(await sut.RemoveServiceAsync(new Service { Name = "\t" }, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task RemoveServiceAsync_UserAbortsConfirmation_ReturnsFalse()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "ProtectedRecord" };
            var prompt = string.Format(Strings.Msg_RemoveServiceConfirm, service.Name);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(prompt, UiAppConfig.Caption)).ReturnsAsync(false);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(prompt, UiAppConfig.Caption), Times.Once);
            _serviceRepositoryMock.Verify(r => r.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task RemoveServiceAsync_ServiceNotFoundInRepositoryLookup_DisplaysNotFoundError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "GhostRepoRecord" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_RemoveServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task RemoveServiceAsync_RepositoryDeleteReturnsZeroRows_DisplaysUnexpectedErrorBox()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "LockedRowService" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_RemoveServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceRepositoryMock.Setup(r => r.DeleteAsync(service.Name, It.IsAny<CancellationToken>())).ReturnsAsync(0);

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region CopyPidAsync Tests

        [Fact]
        public async Task CopyPidAsync_NullPid_ReturnsImmediatelyWithoutInvokingDispatcher()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "NoPidService", Pid = null };

            // Act
            await sut.CopyPidAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _uiDispatcherMock.Verify(d => d.InvokeAsync(It.IsAny<Func<bool>>()), Times.Never);
        }

        [Fact]
        public async Task CopyPidAsync_SuccessfulClipboardAccess_ShowsMessage()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "HealthyService", Pid = 4321 };

            // Simulate immediate STA UI Thread Clipboard execution success
            _uiDispatcherMock.Setup(d => d.InvokeAsync(It.IsAny<Func<bool>>()))
                .ReturnsAsync(true);

            // Act
            await sut.CopyPidAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _uiDispatcherMock.Verify(d => d.InvokeAsync(It.IsAny<Func<bool>>()), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Strings.Msg_PidCopied, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task CopyPidAsync_DispatcherReturnsFalseEveryAttempt_RetriesThenShowsError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "LockedClipboardService", Pid = 9999 };

            // Simulate alternative process holding a Win32 clipboard handle block (returns false up to maximum retry cap)
            _uiDispatcherMock.Setup(d => d.InvokeAsync(It.IsAny<Func<bool>>()))
                .ReturnsAsync(false);

            // Act
            await sut.CopyPidAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            // Verifies that the internal retry loop honored AppConfig.ClipboardComMaxRetries
            _uiDispatcherMock.Verify(d => d.InvokeAsync(It.IsAny<Func<bool>>()), Times.Exactly(AppConfig.ClipboardComMaxRetries));
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_PidCopyFailed, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task CopyPidAsync_UnexpectedCrashInsideDispatcher_CatchesExceptionAndShowsGenericError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CrashingClipboardService", Pid = 8888 };

            _uiDispatcherMock.Setup(d => d.InvokeAsync(It.IsAny<Func<bool>>()))
                .ThrowsAsync(new InvalidOperationException("Fatal thread context exception"));

            // Act
            await sut.CopyPidAsync(service, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region ExportServiceConfigAsync Tests (XML & JSON Formats)

        [Fact]
        public async Task ExportServiceToXmlAsync_ValidPathAndDto_DisplaysSuccess()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "XmlExportService" };

            // Generate a guaranteed unique filename without creating a zero-byte file on disk
            using (var targetPath = new TempFile("_export_test.xml"))
            {
                var sampleDto = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe" };

                _fileDialogServiceMock.Setup(f => f.SaveXml(Strings.SaveFileDialog_XmlTitle))
                    .Returns(targetPath.Path);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(sampleDto);

                // Act
                await sut.ExportServiceToXmlAsync(service, TestContext.Current.CancellationToken);

                // Assert
                var written = File.ReadAllText(targetPath.Path);
                Assert.Contains("<Name>XmlExportService</Name>", written);
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.ExportXml_Success, service.Name), UiAppConfig.Caption), Times.Once);
            }
        }

        [Fact]
        public async Task ExportServiceToJsonAsync_ValidPathAndDto_DisplaysSuccess()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "JsonExportService" };

            // Generate a guaranteed unique filename without creating a zero-byte file on disk
            using (var targetPath = new TempFile("_export_test.json"))
            {
                var sampleDto = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe" };

                _fileDialogServiceMock.Setup(f => f.SaveJson(Strings.SaveFileDialog_JsonTitle))
                    .Returns(targetPath.Path);

                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(sampleDto);

                // Act
                await sut.ExportServiceToJsonAsync(service, TestContext.Current.CancellationToken);

                // Assert
                var written = File.ReadAllText(targetPath.Path);
                Assert.Contains("\"Name\": \"JsonExportService\"", written);
                _serviceRepositoryMock.Verify(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.ExportJson_Success, service.Name), UiAppConfig.Caption), Times.Once);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ExportServiceToJsonAsync_FileDialogCancelled_ReturnsEarlyWithoutQueryingRepository(string? returnedPath)
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "JsonCancelledService" };

            // User clicks "Cancel" on the native Save File Dialog returning null or empty string
            _fileDialogServiceMock.Setup(f => f.SaveJson(Strings.SaveFileDialog_JsonTitle))
                .Returns(returnedPath!);

            // Act
            await sut.ExportServiceToJsonAsync(service, TestContext.Current.CancellationToken);

            // Assert
            _serviceRepositoryMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ExportServiceToXmlAsync_ServiceNotFoundInRepository_ShowsNotFoundError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "MissingService" };
            _fileDialogServiceMock.Setup(f => f.SaveXml(It.IsAny<string>())).Returns(@"C:\out.xml");

            // The service is absent from the database.
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // Act
            await sut.ExportServiceToXmlAsync(service, TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task ExportServiceConfigAsync_RowDoesNotDecrypt_RefusesTheExportWithAnError(string format)
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "UndecryptableService" };

            // Generate a guaranteed unique filename without creating a zero-byte file on disk
            using (var targetPath = new TempFile("_export_test." + format))
            {
                // What a decrypting read returns for a row with a field the current key cannot decrypt
                var unreadableDto = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe", DecryptionFailed = true };

                _fileDialogServiceMock.Setup(f => f.SaveXml(It.IsAny<string>())).Returns(targetPath.Path);
                _fileDialogServiceMock.Setup(f => f.SaveJson(It.IsAny<string>())).Returns(targetPath.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(unreadableDto);

                // Act
                if (format == "xml")
                    await sut.ExportServiceToXmlAsync(service, TestContext.Current.CancellationToken);
                else
                    await sut.ExportServiceToJsonAsync(service, TestContext.Current.CancellationToken);

                // Assert
                Assert.False(File.Exists(targetPath.Path));
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(string.Format(Core.Resources.Strings.Msg_ExportDecryptionFailed, service.Name), UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task ExportServiceConfigAsync_RowRefusedByTheLegacyEncryptionPolicy_RefusesTheExportNamingTheLegacyEncryption(string format)
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "LegacyService" };

            // Generate a guaranteed unique filename without creating a zero-byte file on disk
            using (var targetPath = new TempFile("_export_test." + format))
            {
                // What a decrypting read returns for a row with a field that still uses the pre-v2 encryption (#7816)
                var legacyDto = new ServiceDto { Name = service.Name, ExecutablePath = "test.exe", DecryptionFailed = true, LegacyEncryptionBlocked = true };

                _fileDialogServiceMock.Setup(f => f.SaveXml(It.IsAny<string>())).Returns(targetPath.Path);
                _fileDialogServiceMock.Setup(f => f.SaveJson(It.IsAny<string>())).Returns(targetPath.Path);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(legacyDto);

                // Act
                if (format == "xml")
                    await sut.ExportServiceToXmlAsync(service, TestContext.Current.CancellationToken);
                else
                    await sut.ExportServiceToJsonAsync(service, TestContext.Current.CancellationToken);

                // Assert: the policy refusal is reported as such, not as a key file to restore
                Assert.False(File.Exists(targetPath.Path));
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(string.Format(Core.Resources.Strings.Msg_ExportLegacyEncryptionBlocked, service.Name), UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(string.Format(Core.Resources.Strings.Msg_ExportDecryptionFailed, service.Name), It.IsAny<string>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
        }

        [Fact]
        public async Task ExportServiceToJsonAsync_RepositoryThrowsException_HandlesExceptionGracefully()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "FaultyDbService" };
            _fileDialogServiceMock.Setup(f => f.SaveJson(It.IsAny<string>())).Returns(@"C:\out.json");

            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new System.Data.DataException("SQLite lock corruption detected"));

            // Act
            await sut.ExportServiceToJsonAsync(service, TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExportServiceConfigAsync_NullServiceArgument_ShowsNothing()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Act
            await sut.ExportServiceToXmlAsync(null, TestContext.Current.CancellationToken);
            await sut.ExportServiceToJsonAsync(null, TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.VerifyNoOtherCalls();
            _fileDialogServiceMock.VerifyNoOtherCalls();
            _serviceRepositoryMock.VerifyNoOtherCalls();
        }

        #endregion

        #region SearchServicesAsync Tests

        [Fact]
        public async Task SearchServicesAsync_NullSearchText_ConvertsToEmptyStringForRepository()
        {
            // Arrange
            var sut = CreateServiceCommands();
            _serviceRepositoryMock.Setup(r => r.SearchAsync(string.Empty, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ServiceDto>());

            // Act
            var result = await sut.SearchServicesAsync(null, calculatePerf: false, TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(result);
            _serviceRepositoryMock.Verify(r => r.SearchAsync(string.Empty, false, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SearchServicesAsync_ContainsMalformedOrOrphanedRecords_FiltersOutNullMappedModels()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Populate DTO array: one valid service record and one malformed/orphaned record with an empty name
            var mockDtos = new List<ServiceDto>
            {
                new ServiceDto
                {
                    Name = "ValidServyService",
                    ExecutablePath = "C:\\Servy\\servy.exe"
                },
                new ServiceDto
                {
                    Name = string.Empty, // Triggers ToModelAsync to evaluate service.Name as empty and return null cleanly
                    ExecutablePath = "C:\\Servy\\malformed.exe"
                }
            };

            _serviceRepositoryMock.Setup(r => r.SearchAsync("Servy", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(mockDtos);

            _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(true);

            // Act
            var result = await sut.SearchServicesAsync("Servy", calculatePerf: false, TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(result);
            // Verifies the null model produced by the malformed/orphaned DTO was filtered out safely (Regression protection for #797)
            Assert.Single(result);
            Assert.Equal("ValidServyService", result[0].Name);

            _serviceRepositoryMock.Verify(r => r.SearchAsync("Servy", false, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SearchServicesAsync_CalculatePerfTrue_ForwardsParameterToMappingPipeline()
        {
            // Arrange
            var sut = CreateServiceCommands();

            // Provide a running service record containing an active system Process PID identifier
            var mockDtos = new List<ServiceDto>
            {
                new ServiceDto
                {
                    Name = "PerfMonitoredService",
                    ExecutablePath = "C:\\Servy\\servy.exe",
                    Pid = 4321
                }
            };

            _serviceRepositoryMock.Setup(r => r.SearchAsync("Perf", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(mockDtos);

            _appConfigMock.Setup(c => c.IsDesktopAppAvailable).Returns(true);

            // Stub process helper tree metrics call for process ID 4321
            var expectedMetrics = new ProcessMetrics(12.5, 2048576);
            _processHelperMock.Setup(p => p.GetProcessTreeMetrics(4321)).Returns(expectedMetrics);

            // Act
            var result = await sut.SearchServicesAsync("Perf", calculatePerf: true, TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(result);
            Assert.Single(result);
            Assert.Equal(12.5, result[0].CpuUsage);

            // Verifies that the internal process helper was actively invoked during performance evaluations (calculatePerf parameter pinned)
            _processHelperMock.Verify(p => p.GetProcessTreeMetrics(4321), Times.Once);
            _serviceRepositoryMock.Verify(r => r.SearchAsync("Perf", false, It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region OperationCanceledException Propagation Tests

        // One test per distinct catch (OperationCanceledException) arm in ServiceCommands. Each arm only
        // exists to keep the generic catch below it from turning a cancellation into an Error log and an
        // "Unexpected error" dialog, so every test asserts the propagation AND that no such dialog appeared.

        [Fact]
        public async Task ConfigureServiceAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            _appConfigMock.Setup(c => c.DesktopAppPublishPath).Throws(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.ConfigureServiceAsync(new Service { Name = "CancelledService" }, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        // Mirror image of the test above, from the same seam: a non-cancellation exception must fall through to
        // the generic catch, be swallowed and reported through the "Unexpected error" dialog. Without it, the
        // propagation assertions above would still pass if the cancellation arm were widened to catch everything.
        [Fact]
        public async Task ConfigureServiceAsync_UnexpectedException_ShowsUnexpectedErrorAndDoesNotPropagate()
        {
            // Arrange
            var sut = CreateServiceCommands();
            _appConfigMock.Setup(c => c.DesktopAppPublishPath).Throws(new InvalidOperationException("Boom!"));

            // Act
            await sut.ConfigureServiceAsync(new Service { Name = "FaultyService" }, TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task InstallServiceAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledInstall" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.InstallServiceAsync(service, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task InstallServiceAsync_UnexpectedException_ShowsUnexpectedErrorAndReturnsFalse()
        {
            // Arrange - same seam as the cancellation test above, so the pair tells the two arms apart
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CrashingInstallService" };
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>())).Returns(false);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("DB unavailable"));

            // Act
            var result = await sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallServiceAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledUninstall" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_UninstallServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task UninstallServiceAsync_UnexpectedException_ShowsUnexpectedErrorAndReturnsFalse()
        {
            // Arrange - same seam as the cancellation test above, so the pair tells the two arms apart
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CrashingUninstallService" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_UninstallServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("DB unavailable"));

            // Act
            var result = await sut.UninstallServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task RemoveServiceAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledRemove" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_RemoveServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task RemoveServiceAsync_UnexpectedException_ShowsUnexpectedErrorAndReturnsFalse()
        {
            // Arrange - same seam as the cancellation test above, so the pair tells the two arms apart
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CrashingRemoveService" };
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Strings.Msg_RemoveServiceConfirm, service.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, false, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("DB unavailable"));

            // Act
            var result = await sut.RemoveServiceAsync(service, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task CopyPidAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledCopyPid", Pid = 1234 };
            _uiDispatcherMock.Setup(d => d.InvokeAsync(It.IsAny<Func<bool>>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.CopyPidAsync(service, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task ExecuteServiceCommandAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledLifecycle" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task ExecuteServiceCommandAsync_UnexpectedException_ShowsUnexpectedErrorAndReturnsFalse()
        {
            // Arrange - same seam as the cancellation test above, so the pair tells the two arms apart.
            // Start/Stop/Restart all funnel through ExecuteServiceCommandAsync, so one case covers the arm.
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CrashingLifecycleService" };
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("DB unavailable"));

            // Act
            var result = await sut.StartServiceAsync(service, showMessageBox: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExportServiceConfigAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "CancelledExport" };
            _fileDialogServiceMock.Setup(f => f.SaveXml(It.IsAny<string>())).Returns(@"C:\out.xml");
            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.ExportServiceToXmlAsync(service, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
        }

        [Fact]
        public async Task ImportConfigAsync_OperationCancelled_PropagatesInsteadOfShowingUnexpectedError()
        {
            // Arrange
            var sut = CreateServiceCommands();

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert - the pipeline opens with ThrowIfCancellationRequested
                await Assert.ThrowsAsync<OperationCanceledException>(() => sut.ImportJsonConfigAsync(cts.Token));
            }

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
            _fileDialogServiceMock.Verify(d => d.OpenJson(It.IsAny<string?>()), Times.Never);
        }

        [Fact]
        public async Task ImportConfigAsync_UnexpectedException_ShowsUnexpectedErrorAndDoesNotPropagate()
        {
            // Arrange - drive the pipeline as far as the pre-upsert existence check, then throw from it
            var sut = CreateServiceCommands();
            var dto = new ServiceDto { Name = "CrashingImportService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            var json = JsonConvert.SerializeObject(dto);

            // A .json path the SUT's path-security guard accepts; nothing lands on disk until it is written
            using (var tempFile = new TempFile(".json").Write(json))
            {
                _fileDialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(tempFile.Path);
                ServiceDto? jsonParsedDto = dto;
                _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out jsonParsedDto)).Returns(true);
                _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
                _serviceRepositoryMock.Setup(r => r.GetByNameAsync(dto.Name, false, It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new InvalidOperationException("DB unavailable"));

                // Act - the generic catch swallows it, so no exception leaves the call
                await sut.ImportJsonConfigAsync(TestContext.Current.CancellationToken);
            }

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _serviceRepositoryMock.Verify(r => r.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(_refreshCalled);
        }

        #endregion

        #region Dispose Tests

        [Fact]
        public async Task Dispose_CalledMultipleTimes_DoesNotThrow()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "LockingService" };

            _serviceRepositoryMock.Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = service.Name });
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(service.Name, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Manual);

            // Run one command so ExecuteLockedAsync allocates a SemaphoreSlim in _serviceLocks.
            await sut.StartServiceAsync(service, showMessageBox: false, cancellationToken: TestContext.Current.CancellationToken);

            // Act - Dispose the first time
            sut.Dispose();

            // Act - Dispose a second time to challenge the atomic Interlocked flag
            var doubleDisposeException = Record.Exception(() => sut.Dispose());

            // Assert
            Assert.Null(doubleDisposeException); // Second dispose should be a clean early return
        }

        [Fact]
        public async Task InstallServiceAsync_AfterDispose_ThrowsObjectDisposedException()
        {
            // Arrange
            var sut = CreateServiceCommands();
            sut.Dispose();

            // Act & Assert
            // ExecuteLockedAsync's entry guard rejects the call before any work starts, so the command
            // never runs and no fresh semaphore is added to the dictionary Dispose() has just cleared.
            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => sut.InstallServiceAsync(new Service { Name = "AfterDispose" }, TestContext.Current.CancellationToken));
            _serviceManagerMock.Verify(m => m.IsServiceInstalled(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallServiceAsync_DisposedWhileInFlight_DoesNotSurfaceObjectDisposedException()
        {
            // Arrange
            var sut = CreateServiceCommands();
            var service = new Service { Name = "InFlightService" };

            using (var entered = new ManualResetEventSlim(false))
            using (var gate = new ManualResetEventSlim(false))
            {
                // Hold the command inside the per-service lock until the test opens the gate.
                _serviceManagerMock
                    .Setup(m => m.IsServiceInstalled(service.Name, It.IsAny<CancellationToken>()))
                    .Returns(() =>
                    {
                        entered.Set();
                        gate.Wait(TestTimeouts.CiGenerous);
                        return false;
                    });

                // No repository row, so once the gate opens the command takes the short
                // "service not found" path and returns false deterministically.
                _serviceRepositoryMock
                    .Setup(r => r.GetByNameAsync(service.Name, true, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((ServiceDto?)null);

                var install = sut.InstallServiceAsync(service, TestContext.Current.CancellationToken);
                Assert.True(entered.Wait(TestTimeouts.CiGenerous, TestContext.Current.CancellationToken), "the install never reached IsServiceInstalled");

                // Act - dispose while the action still holds the per-service semaphore, then let it finish
                sut.Dispose();
                gate.Set();
                var inFlightException = await Record.ExceptionAsync(() => install);

                // Assert
                // The finally's Release() runs against a semaphore Dispose() has already disposed;
                // its ObjectDisposedException must not reach the caller after the work has finished.
                Assert.Null(inFlightException);
                Assert.False(await install);
            }
        }

        #endregion
    }
}
