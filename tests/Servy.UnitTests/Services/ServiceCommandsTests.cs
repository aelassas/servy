using Moq;
using Servy.Config;
using Servy.Core.Common;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Core.Validation;
using Servy.Services;
using Servy.Testing;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Validation;
using System.Diagnostics;

namespace Servy.UnitTests.Services
{
    public class ServiceCommandsTests : IDisposable
    {
        private readonly string _wrapperPath = Core.Config.AppConfig.GetServyUIServicePath();
        private bool _createdWrapperFile = false;

        private readonly Mock<IFileDialogService> _dialogServiceMock;
        private readonly Mock<IServiceManager> _serviceManagerMock;
        private readonly Mock<IMessageBoxService> _messageBoxServiceMock;
        private readonly Mock<IServiceConfigurationValidator> _serviceConfigurationValidatorMock;
        private readonly Mock<IXmlServiceValidator> _xmlServiceValidatorMock;
        private readonly Mock<IJsonServiceValidator> _jsonServiceValidatorMock;
        private readonly Mock<IAppConfiguration> _appConfigMock;
        private readonly Mock<ICursorService> _cursorServiceMock;
        private readonly Mock<Func<ServiceDto?>> _modelToServiceDtoMock;
        private readonly Mock<IProcessHelper> _processHelperMock;

        public ServiceCommandsTests()
        {
            _dialogServiceMock = new Mock<IFileDialogService>();
            _serviceManagerMock = new Mock<IServiceManager>();
            _messageBoxServiceMock = new Mock<IMessageBoxService>();
            _serviceConfigurationValidatorMock = new Mock<IServiceConfigurationValidator>();
            _xmlServiceValidatorMock = new Mock<IXmlServiceValidator>();
            _jsonServiceValidatorMock = new Mock<IJsonServiceValidator>();
            _appConfigMock = new Mock<IAppConfiguration>();
            _cursorServiceMock = new Mock<ICursorService>();
            _modelToServiceDtoMock = new Mock<Func<ServiceDto?>>();
            _processHelperMock = new Mock<IProcessHelper>();

            // Default service presence check to false so InstallService tests proceed by default
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(false);

            // Default all service-manager operations to success
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            _serviceManagerMock.Setup(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Every configured path exists unless a test says otherwise, so Install takes its strict validation path (#8464)
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);

            SetupDummyWrapperExe();
        }

        private ServiceCommands CreateSut(Action<ServiceDto>? bindSpy = null)
        {
            return new ServiceCommands(
                modelToServiceDto: _modelToServiceDtoMock.Object,
                bindServiceDtoToModel: bindSpy ?? (dto => { }),
                serviceManager: _serviceManagerMock.Object,
                messageBoxService: _messageBoxServiceMock.Object,
                dialogService: _dialogServiceMock.Object,
                serviceConfigurationValidator: _serviceConfigurationValidatorMock.Object,
                xmlServiceValidator: _xmlServiceValidatorMock.Object,
                jsonServiceValidator: _jsonServiceValidatorMock.Object,
                appConfig: _appConfigMock.Object,
                cursorService: _cursorServiceMock.Object,
                processHelper: _processHelperMock.Object
            );
        }

        /// <summary>
        /// Instantiates an OperationResult with IsSuccess = false and a blank ErrorMessage
        /// via TestReflection on its private constructor.
        /// </summary>
        private static OperationResult CreateBlankFailureOperationResult(string? errorMessage)
        {
            return TestReflection.CreateInstance<OperationResult>(false, errorMessage);
        }

        private void SetupDummyWrapperExe()
        {
            try
            {
                var dir = Path.GetDirectoryName(_wrapperPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                if (!File.Exists(_wrapperPath))
                {
                    File.WriteAllText(_wrapperPath, "dummy-binary-payload");
                    _createdWrapperFile = true; // Track that we actually created it
                }
            }
            catch (Exception ex)
            {
                // Fail loudly: setup failure must be visible, not swallowed
                throw new InvalidOperationException($"Critical: Failed to setup dummy wrapper at {_wrapperPath}", ex);
            }
        }

        #region Constructor Guard Tests

        [Theory]
        [InlineData("modelToServiceDto")]
        [InlineData("bindServiceDtoToModel")]
        [InlineData("serviceManager")]
        [InlineData("messageBoxService")]
        [InlineData("dialogService")]
        [InlineData("serviceConfigurationValidator")]
        [InlineData("xmlServiceValidator")]
        [InlineData("jsonServiceValidator")]
        [InlineData("appConfig")]
        [InlineData("cursorService")]
        [InlineData("processHelper")]
        public void Constructor_NullDependency_ThrowsArgumentNullExceptionNamingThatParameter(string paramName)
        {
            // Arrange
            // Every dependency starts valid; only the one named by the test case is replaced by
            // null, so a missing guard is attributable to exactly one constructor parameter.
            Func<ServiceDto?> modelToServiceDto = _modelToServiceDtoMock.Object;
            Action<ServiceDto> bindServiceDtoToModel = dto => { };
            IServiceManager serviceManager = _serviceManagerMock.Object;
            IMessageBoxService messageBoxService = _messageBoxServiceMock.Object;
            IFileDialogService dialogService = _dialogServiceMock.Object;
            IServiceConfigurationValidator serviceConfigurationValidator = _serviceConfigurationValidatorMock.Object;
            IXmlServiceValidator xmlServiceValidator = _xmlServiceValidatorMock.Object;
            IJsonServiceValidator jsonServiceValidator = _jsonServiceValidatorMock.Object;
            IAppConfiguration appConfig = _appConfigMock.Object;
            ICursorService cursorService = _cursorServiceMock.Object;
            IProcessHelper processHelper = _processHelperMock.Object;

            switch (paramName)
            {
                case "modelToServiceDto": modelToServiceDto = null!; break;
                case "bindServiceDtoToModel": bindServiceDtoToModel = null!; break;
                case "serviceManager": serviceManager = null!; break;
                case "messageBoxService": messageBoxService = null!; break;
                case "dialogService": dialogService = null!; break;
                case "serviceConfigurationValidator": serviceConfigurationValidator = null!; break;
                case "xmlServiceValidator": xmlServiceValidator = null!; break;
                case "jsonServiceValidator": jsonServiceValidator = null!; break;
                case "appConfig": appConfig = null!; break;
                case "cursorService": cursorService = null!; break;
                case "processHelper": processHelper = null!; break;
                default: throw new InvalidOperationException($"Unknown constructor parameter '{paramName}'.");
            }

            // Act + Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new ServiceCommands(
                modelToServiceDto,
                bindServiceDtoToModel,
                serviceManager,
                messageBoxService,
                dialogService,
                serviceConfigurationValidator,
                xmlServiceValidator,
                jsonServiceValidator,
                appConfig,
                cursorService,
                processHelper));

            Assert.Equal(paramName, ex.ParamName);
        }

        #endregion

        #region InstallService Branch and Catch Block Tests

        [Fact]
        public async Task InstallService_MissingWrapperExe_ReturnsFalseAndDisplaysError()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "BrokenWrapperService" };

            // Delete wrapper intentionally to force branch path execution
            var wrapperPath = Core.Config.AppConfig.GetServyUIServicePath();
            var backup = wrapperPath + ".bak";

            try
            {
                if (File.Exists(wrapperPath)) File.Move(wrapperPath, backup);

                // Act
                var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.False(result);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_InvalidWrapperExePath, UiAppConfig.Caption), Times.Once);
                // The missing-wrapper arm is terminal: the validator never runs.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }
            finally
            {
                if (File.Exists(backup))
                {
                    if (File.Exists(wrapperPath)) File.Delete(wrapperPath);
                    File.Move(backup, wrapperPath);
                }
                else
                {
                    SetupDummyWrapperExe();
                }
            }
        }

        [Fact]
        public async Task InstallService_DtoNullFallback_ReturnsFalse()
        {
            // Arrange
            var sut = CreateSut();

            // Act
            var result = await sut.InstallServiceAsync(null!, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ValidationError, UiAppConfig.Caption), Times.Once);
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallService_RunAsLocalSystem_MasksUserAccountAndCredentials()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "LocalSysService", UserAccount = "OldUser", Password = "OldPassword" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, _wrapperPath, "abc", false, It.IsAny<CancellationToken>())).ReturnsAsync(true);

            // Act
            var result = await sut.InstallServiceAsync(dto, confirmPassword: "abc", runAsLocalSystem: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            // True only when the validator received the confirmation: an unmatched setup returns false.
            Assert.True(result);
            Assert.Null(dto.UserAccount);
            Assert.Null(dto.Password);
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(dto, _wrapperPath, "abc", false, TestContext.Current.CancellationToken), Times.Once);
        }

        [Fact]
        public async Task InstallService_RunAsCustomAccount_ForwardsUserAccountAndPassword()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "CustomAccountService", UserAccount = @"DOMAIN\svc", Password = "s3cret" };

            InstallServiceOptions? captured = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, runAsLocalSystem: false, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.NotNull(captured);
            Assert.Equal(@"DOMAIN\svc", captured.Username);
            Assert.Equal("s3cret", captured.Password);
            Assert.Equal(@"DOMAIN\svc", dto.UserAccount);
            Assert.Equal("s3cret", dto.Password);
        }

        [Fact]
        public async Task InstallService_ValidationError_ReturnsFalseWithoutInstalling()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "InvalidService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallService_ValidConfiguration_ReturnsTrueAndDisplaysSuccess()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "ValidInstallService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, _wrapperPath, null, false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceInstalled, dto.Name), UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
            // The constructor defaults every verb to Success, so only a Verify can tell which token the SUT forwarded.
            _serviceManagerMock.Verify(m => m.IsServiceInstalled(dto.Name, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), TestContext.Current.CancellationToken), Times.Once);
            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(dto, _wrapperPath, null, false, TestContext.Current.CancellationToken), Times.Once);
        }

        [Fact]
        public async Task InstallService_ServiceExists_UserAbortsOverwrite_ReturnsFalse()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "ExistingService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.IsServiceInstalled("ExistingService", It.IsAny<CancellationToken>())).Returns(true);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Resources.Strings.Msg_ServiceAlreadyExists, dto.Name), UiAppConfig.Caption)).ReturnsAsync(false);

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallService_ServiceExists_UserConfirmsOverwrite_ProceedsWithInstall()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "ExistingServiceToOverwrite" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.IsServiceInstalled("ExistingServiceToOverwrite", It.IsAny<CancellationToken>())).Returns(true);
            _messageBoxServiceMock.Setup(m => m.ShowConfirmAsync(string.Format(Resources.Strings.Msg_ServiceAlreadyExists, dto.Name), UiAppConfig.Caption)).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.Is<InstallServiceOptions>(o => o.ServiceName == "ExistingServiceToOverwrite"), It.IsAny<CancellationToken>()), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceInstalled, dto.Name), UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task InstallService_ManagerReturnsFailure_DisplaysErrorMessageBox()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "FailingInstallation" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Access Denied OS Driver Error"));

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Access Denied OS Driver Error", UiAppConfig.Caption), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public async Task InstallService_ManagerFailsWithoutMessage_DisplaysUnexpectedErrorFallback(string? blankMessage)
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "SilentInstallFailureService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateBlankFailureOperationResult(blankMessage));

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task InstallService_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "SecureService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new UnauthorizedAccessException());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task InstallService_GeneralException_DisplaysUnexpectedErrorAndReturnsFalse()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "CrashingService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new Exception("Fatal Kernel Loop"));

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task InstallService_ValidConfiguration_MapsEveryDtoFieldOntoInstallServiceOptions()
        {
            // Arrange
            // Every property carries a distinct value, and every boolean and enum differs from its
            // AppConfig default, so both a transposition between same-typed fields and a dropped
            // assignment (which would leave the option at its default) are detectable.
            var sut = CreateSut();
            var dto = new ServiceDto
            {
                Name = "MappedService",
                DisplayName = "Mapped Service Display",
                Description = "Mapped service description",
                ExecutablePath = @"C:\mapped\main.exe",
                StartupDirectory = @"C:\mapped\main-dir",
                Parameters = "--main-args",
                StartupType = (int)ServiceStartType.Manual,
                PreserveServiceState = true,
                PreservedStartupType = (int)ServiceStartType.AutomaticDelayedStart,
                Priority = (int)ProcessPriority.High,
                CpuAffinity = "3",
                EnableConsoleUI = true,
                UserAccount = @"MAPPED\user",
                Password = "mapped-password",

                StdoutPath = @"C:\mapped\out.log",
                StderrPath = @"C:\mapped\err.log",
                EnableSizeRotation = true,
                RotationSize = 7,
                MaxRotations = 11,
                EnableDateRotation = true,
                DateRotationType = (int)Core.Enums.DateRotationType.Weekly,
                UseLocalTimeForRotation = true,

                EnableHealthMonitoring = true,
                HeartbeatInterval = 41,
                MaxFailedChecks = 43,
                RecoveryAction = (int)Core.Enums.RecoveryAction.RestartComputer,
                RecoveryOnCleanExit = true,
                MaxRestartAttempts = 47,
                HeartbeatUrl = "https://mapped.example/heartbeat",
                HeartbeatUrlTimeoutSeconds = 53,
                EnableHeartbeatUrlFlags = true,

                EnvironmentVariables = "MAPPED_ENV=1",
                ServiceDependencies = "MappedDependency",

                PreLaunchExecutablePath = @"C:\mapped\prelaunch.exe",
                PreLaunchStartupDirectory = @"C:\mapped\prelaunch-dir",
                PreLaunchParameters = "--prelaunch-args",
                PreLaunchEnvironmentVariables = "MAPPED_PRELAUNCH_ENV=1",
                PreLaunchStdoutPath = @"C:\mapped\prelaunch-out.log",
                PreLaunchStderrPath = @"C:\mapped\prelaunch-err.log",
                PreLaunchTimeoutSeconds = 59,
                PreLaunchRetryAttempts = 61,
                PreLaunchIgnoreFailure = true,

                FailureProgramPath = @"C:\mapped\failure.exe",
                FailureProgramStartupDirectory = @"C:\mapped\failure-dir",
                FailureProgramParameters = "--failure-args",

                PostLaunchExecutablePath = @"C:\mapped\postlaunch.exe",
                PostLaunchStartupDirectory = @"C:\mapped\postlaunch-dir",
                PostLaunchParameters = "--postlaunch-args",

                StartTimeout = 67,
                StopTimeout = 71,

                PreStopExecutablePath = @"C:\mapped\prestop.exe",
                PreStopStartupDirectory = @"C:\mapped\prestop-dir",
                PreStopParameters = "--prestop-args",
                PreStopTimeoutSeconds = 73,
                PreStopLogAsError = true,

                PostStopExecutablePath = @"C:\mapped\poststop.exe",
                PostStopStartupDirectory = @"C:\mapped\poststop-dir",
                PostStopParameters = "--poststop-args",
                EnableDebugLogs = true,
                AllowOverriddenRuntimeVars = true
            };

            InstallServiceOptions? captured = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.NotNull(captured);

            Assert.Equal(dto.Name, captured.ServiceName);
            Assert.Equal(dto.DisplayName, captured.DisplayName);
            Assert.Equal(dto.Description, captured.Description);
            Assert.Equal(Core.Config.AppConfig.GetServyUIServicePath(), captured.WrapperExePath);
            Assert.Equal(dto.ExecutablePath, captured.RealExePath);
            Assert.Equal(dto.StartupDirectory, captured.StartupDirectory);
            Assert.Equal(dto.Parameters, captured.RealArgs);
            Assert.Equal(ServiceStartType.Manual, captured.StartType);
            Assert.True(captured.PreserveServiceState);
            Assert.Equal(ServiceStartType.AutomaticDelayedStart, captured.PreservedStartupType);
            Assert.Equal(ProcessPriority.High, captured.ProcessPriority);
            Assert.Equal(dto.CpuAffinity, captured.CpuAffinity);
            Assert.Equal(dto.EnableConsoleUI, captured.EnableConsoleUI);
            Assert.Equal(dto.UserAccount, captured.Username);
            Assert.Equal(dto.Password, captured.Password);

            Assert.Equal(dto.StdoutPath, captured.StdoutPath);
            Assert.Equal(dto.StderrPath, captured.StderrPath);
            Assert.Equal(dto.EnableSizeRotation, captured.EnableSizeRotation);
            Assert.Equal(Core.Config.AppConfig.ToBytes(dto.RotationSize!.Value), captured.RotationSizeInBytes);
            Assert.Equal(dto.MaxRotations, captured.MaxRotations);
            Assert.Equal(dto.EnableDateRotation, captured.EnableDateRotation);
            Assert.Equal(Core.Enums.DateRotationType.Weekly, captured.DateRotationType);
            Assert.Equal(dto.UseLocalTimeForRotation, captured.UseLocalTimeForRotation);

            Assert.Equal(dto.EnableHealthMonitoring, captured.EnableHealthMonitoring);
            Assert.Equal(dto.HeartbeatInterval, captured.HeartbeatInterval);
            Assert.Equal(dto.MaxFailedChecks, captured.MaxFailedChecks);
            Assert.Equal(Core.Enums.RecoveryAction.RestartComputer, captured.RecoveryAction);
            Assert.Equal(dto.RecoveryOnCleanExit, captured.RecoveryOnCleanExit);
            Assert.Equal(dto.MaxRestartAttempts, captured.MaxRestartAttempts);
            Assert.Equal(dto.HeartbeatUrl, captured.HeartbeatUrl);
            Assert.Equal(dto.HeartbeatUrlTimeoutSeconds, captured.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(dto.EnableHeartbeatUrlFlags, captured.EnableHeartbeatUrlFlags);

            Assert.Equal(dto.EnvironmentVariables, captured.EnvironmentVariables);
            Assert.Equal(dto.ServiceDependencies, captured.ServiceDependencies);

            Assert.Equal(dto.PreLaunchExecutablePath, captured.PreLaunchExePath);
            Assert.Equal(dto.PreLaunchStartupDirectory, captured.PreLaunchStartupDirectory);
            Assert.Equal(dto.PreLaunchParameters, captured.PreLaunchArgs);
            Assert.Equal(dto.PreLaunchEnvironmentVariables, captured.PreLaunchEnvironmentVariables);
            Assert.Equal(dto.PreLaunchStdoutPath, captured.PreLaunchStdoutPath);
            Assert.Equal(dto.PreLaunchStderrPath, captured.PreLaunchStderrPath);
            Assert.Equal(dto.PreLaunchTimeoutSeconds, captured.PreLaunchTimeout);
            Assert.Equal(dto.PreLaunchRetryAttempts, captured.PreLaunchRetryAttempts);
            Assert.Equal(dto.PreLaunchIgnoreFailure, captured.PreLaunchIgnoreFailure);

            Assert.Equal(dto.FailureProgramPath, captured.FailureProgramPath);
            Assert.Equal(dto.FailureProgramStartupDirectory, captured.FailureProgramStartupDirectory);
            Assert.Equal(dto.FailureProgramParameters, captured.FailureProgramExecutableArgs);

            Assert.Equal(dto.PostLaunchExecutablePath, captured.PostLaunchExePath);
            Assert.Equal(dto.PostLaunchStartupDirectory, captured.PostLaunchStartupDirectory);
            Assert.Equal(dto.PostLaunchParameters, captured.PostLaunchArgs);

            Assert.Equal(dto.StartTimeout, captured.StartTimeout);
            Assert.Equal(dto.StopTimeout, captured.StopTimeout);

            Assert.Equal(dto.PreStopExecutablePath, captured.PreStopExePath);
            Assert.Equal(dto.PreStopStartupDirectory, captured.PreStopStartupDirectory);
            Assert.Equal(dto.PreStopParameters, captured.PreStopArgs);
            Assert.Equal(dto.PreStopTimeoutSeconds, captured.PreStopTimeout);
            Assert.Equal(dto.PreStopLogAsError, captured.PreStopLogAsError);

            Assert.Equal(dto.PostStopExecutablePath, captured.PostStopExePath);
            Assert.Equal(dto.PostStopStartupDirectory, captured.PostStopStartupDirectory);
            Assert.Equal(dto.PostStopParameters, captured.PostStopArgs);

            Assert.Equal(dto.EnableDebugLogs, captured.EnableDebugLogs);
            Assert.Equal(dto.AllowOverriddenRuntimeVars, captured.AllowOverriddenRuntimeVars);
        }

        [Theory]
        [InlineData(ServiceStartType.Manual)]
        [InlineData(ServiceStartType.Disabled)]
        public async Task InstallService_PreservedStartupTypeNotAutomatic_MapsTheAutomaticDefault(ServiceStartType preservedStartupType)
        {
            // Arrange
            // The preserved startup type is the one Start and Restart apply (#8384): only Automatic and
            // AutomaticDelayedStart are accepted, so any other value must reach the install options as Automatic.
            var sut = CreateSut();
            var dto = new ServiceDto
            {
                Name = "PreservedTypeService",
                PreserveServiceState = true,
                PreservedStartupType = (int)preservedStartupType,
            };

            InstallServiceOptions? captured = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.NotNull(captured);
            Assert.True(captured.PreserveServiceState);
            Assert.Equal(ServiceStartType.Automatic, captured.PreservedStartupType);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public async Task InstallService_RotationSizeNotPositive_MapsRotationSizeInBytesToZero(int rotationSize)
        {
            // Arrange
            // RotationSizeInBytes defaults to ToBytes(DefaultRotationSizeMB), so asserting 0 also
            // rules out the option simply being left at its default.
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "NoRotationService", RotationSize = rotationSize };

            InstallServiceOptions? captured = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.NotNull(captured);
            Assert.Equal(0L, captured.RotationSizeInBytes);
        }

        [Fact]
        public async Task InstallService_DtoLeavesOptionalFieldsNull_MapsTheAppConfigDefaults()
        {
            // Arrange
            // A DTO carrying only a name takes the right side of every "?? AppConfig.Default*" fallback.
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "DefaultsService" };

            InstallServiceOptions? captured = null;
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.NotNull(captured);

            Assert.Equal(string.Empty, captured.Description);
            Assert.Equal(Core.Config.AppConfig.ToBytes(Core.Config.AppConfig.DefaultRotationSizeMB), captured.RotationSizeInBytes);
            Assert.Equal(Core.Config.AppConfig.DefaultStartupType, captured.StartType);
            Assert.Equal(Core.Config.AppConfig.DefaultPreserveServiceState, captured.PreserveServiceState);
            Assert.Equal(Core.Config.AppConfig.DefaultPreservedStartupType, captured.PreservedStartupType);
            Assert.Equal(Core.Config.AppConfig.DefaultProcessPriority, captured.ProcessPriority);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableConsoleUI, captured.EnableConsoleUI);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableSizeRotation, captured.EnableSizeRotation);
            Assert.Equal(Core.Config.AppConfig.DefaultMaxRotations, captured.MaxRotations);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableDateRotation, captured.EnableDateRotation);
            Assert.Equal(Core.Config.AppConfig.DefaultDateRotationType, captured.DateRotationType);
            Assert.Equal(Core.Config.AppConfig.DefaultUseLocalTimeForRotation, captured.UseLocalTimeForRotation);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableHealthMonitoring, captured.EnableHealthMonitoring);
            Assert.Equal(Core.Config.AppConfig.DefaultHeartbeatInterval, captured.HeartbeatInterval);
            Assert.Equal(Core.Config.AppConfig.DefaultMaxFailedChecks, captured.MaxFailedChecks);
            Assert.Equal(Core.Config.AppConfig.DefaultRecoveryAction, captured.RecoveryAction);
            Assert.Equal(Core.Config.AppConfig.DefaultRecoveryOnCleanExit, captured.RecoveryOnCleanExit);
            Assert.Equal(Core.Config.AppConfig.DefaultMaxRestartAttempts, captured.MaxRestartAttempts);
            Assert.Equal(Core.Config.AppConfig.DefaultHeartbeatUrlTimeoutSeconds, captured.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableHeartbeatUrlFlags, captured.EnableHeartbeatUrlFlags);
            Assert.Equal(Core.Config.AppConfig.DefaultAllowOverriddenRuntimeVars, captured.AllowOverriddenRuntimeVars);
            Assert.Equal(Core.Config.AppConfig.DefaultPreLaunchTimeoutSeconds, captured.PreLaunchTimeout);
            Assert.Equal(Core.Config.AppConfig.DefaultPreLaunchRetryAttempts, captured.PreLaunchRetryAttempts);
            Assert.Equal(Core.Config.AppConfig.DefaultPreLaunchIgnoreFailure, captured.PreLaunchIgnoreFailure);
            Assert.Equal(Core.Config.AppConfig.DefaultStartTimeout, captured.StartTimeout);
            Assert.Equal(Core.Config.AppConfig.DefaultStopTimeout, captured.StopTimeout);
            Assert.Equal(Core.Config.AppConfig.DefaultPreStopTimeoutSeconds, captured.PreStopTimeout);
            Assert.Equal(Core.Config.AppConfig.DefaultPreStopLogAsError, captured.PreStopLogAsError);
            Assert.Equal(Core.Config.AppConfig.DefaultEnableDebugLogs, captured.EnableDebugLogs);
        }

        #endregion

        #region OpenManager Method and Exceptions Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("C:\\NonExistent\\Manager.exe")]
        public async Task OpenManager_PathInvalidOrMissing(string? path)
        {
            // Arrange
            var sut = CreateSut();
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(path);

            // Act
            await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ManagerAppNotFound, UiAppConfig.Caption), Times.Once);
            // The not-found arm is terminal: one dialog, and no process is started.
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
        }

        [Fact]
        public async Task OpenManager_ProcessStartThrowsUnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            ProcessStartInfo? captured = null;
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);
            _processHelperMock
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Callback<ProcessStartInfo>(psi => captured = psi)
                .Throws(new UnauthorizedAccessException("Access denied when starting process"));

            var sut = CreateSut();

            try
            {
                // Act
                await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(captured);
                Assert.Equal(tempTrackingFile, captured.FileName);
                Assert.True(captured.UseShellExecute);
                Assert.Equal($"\"{Core.Config.AppConfig.SkipSplashArgument}\"", captured.Arguments);

                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(
                    Resources.Strings.Msg_AdminRightsRequired,
                    UiAppConfig.Caption),
                    Times.Once);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        [Fact]
        public async Task OpenManager_ProcessStartThrowsException_DisplaysLaunchFailedError()
        {
            // Arrange
            // Create a real temp .exe under the directory OpenManagerAsync's containment guard compares against,
            // so the File.Exists gate and the guard both pass.
            string tempTrackingFile = Path.Combine(AppFoldersHelper.GetAppDirectory(), $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            ProcessStartInfo? captured = null;
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(true);

            // MOCK INDEPENDENT EXCEPTION SEAM: Force the process helper to throw an explicit error natively,
            // bypassing any real operating system ShellExecute tracking side effects.
            _processHelperMock
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Callback<ProcessStartInfo>(psi => captured = psi)
                .Throws(new System.ComponentModel.Win32Exception(5, "Access denied simulation")); // 5 = ERROR_ACCESS_DENIED

            var sut = CreateSut();

            try
            {
                // Act
                await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(captured);
                Assert.Equal(tempTrackingFile, captured.FileName);
                Assert.True(captured.UseShellExecute);
                Assert.Equal($"\"{Core.Config.AppConfig.SkipSplashArgument}\" {Core.Config.AppConfig.ForceSoftwareRenderingArg}", captured.Arguments);

                // Verify that the UI correctly intercepts the failure and displays the targeted error message text
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(
                    Resources.Strings.Msg_ManagerAppLaunchFailed,
                    UiAppConfig.Caption),
                    Times.Once);
            }
            finally
            {
                // Clean up the tracking file context safely
                if (File.Exists(tempTrackingFile))
                {
                    File.Delete(tempTrackingFile);
                }
            }
        }

        [Fact]
        public async Task OpenManager_ProcessStartReturnsNull_DisplaysLaunchFailedError()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);
            _processHelperMock.Setup(h => h.Start(It.IsAny<ProcessStartInfo>())).Returns((Process?)null);

            var sut = CreateSut();

            try
            {
                // Act
                await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert: unlike a browser hand-off, a null process here means the Manager app
                // did not launch and must be reported to the user
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(
                    Resources.Strings.Msg_ManagerAppLaunchFailed,
                    UiAppConfig.Caption),
                    Times.Once);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        [Fact]
        public async Task OpenManager_ProcessStartsSuccessfully_DisplaysNoError()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);

            var sut = CreateSut();

            try
            {
                using (var currentProcess = Process.GetCurrentProcess())
                {
                    _processHelperMock.Setup(h => h.Start(It.IsAny<ProcessStartInfo>())).Returns(currentProcess);

                    // Act
                    await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);
                }

                // Assert
                _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        [Fact]
        public async Task OpenManager_LanguageCodeKnown_PassesItToTheManager()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            ProcessStartInfo? captured = null;
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(true);
            _appConfigMock.Setup(c => c.LanguageCode).Returns("zh-CN");

            var sut = CreateSut();

            try
            {
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => captured = psi)
                    .Returns(() => Process.GetCurrentProcess());

                // Act
                await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.NotNull(captured);
                Assert.Equal(
                    $"\"{Core.Config.AppConfig.SkipSplashArgument}\" {Core.Config.AppConfig.ForceSoftwareRenderingArg} {StartupCulture.LanguageArg} zh-CN",
                    captured.Arguments);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        [Fact]
        public async Task OpenManager_ProcessStartsSuccessfully_StartsInTheAppDirectoryAndDisposesTheProcess()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            ProcessStartInfo? captured = null;
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _appConfigMock.Setup(c => c.ForceSoftwareRendering).Returns(false);

            var sut = CreateSut();

            try
            {
                using (var process = new DisposeCountingProcess())
                {
                    _processHelperMock
                        .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                        .Callback<ProcessStartInfo>(psi => captured = psi)
                        .Returns(process);

                    // Act
                    await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                    // Assert
                    // Read inside the using block, so the count excludes the test's own disposal.
                    Assert.Equal(1, process.DisposeCount);
                }

                Assert.NotNull(captured);
                Assert.Equal(baseDir, captured.WorkingDirectory);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        #endregion

        #region ExecuteServiceCommandAsync Unified Pipeline Tests

        [Fact]
        public async Task ExecuteServiceCommand_ServiceNotInstalled_ReturnsFalseAndDisplaysError()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "MissingControlService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(false);

            // Act
            var result = await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommand_CheckDisabledActive_ServiceIsDisabled_ReturnsFalseAndDisplaysError()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "DisabledService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act - StartService sets checkDisabled to true
            var result = await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommand_ManagerOperationFails_DisplaysReturnedErrorMessage()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "FailingStateService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Service is deadlocked. Control failed."));

            // Act - StopService leaves checkDisabled as false
            var result = await sut.StopServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Service is deadlocked. Control failed.", UiAppConfig.Caption), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public async Task ExecuteServiceCommand_ManagerFailsWithoutMessage_DisplaysUnexpectedErrorFallback(string? blankMessage)
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "SilentControlFailureService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateBlankFailureOperationResult(blankMessage));

            // Act
            var result = await sut.StopServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommand_UnauthorizedAccess_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "ProtectedControlService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new UnauthorizedAccessException());

            // Act
            var result = await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommand_GeneralException_DisplaysUnexpectedError()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "ExceptionControlService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("RPC Server Unavailable"));

            // Act
            var result = await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        #endregion

        #region Start & Stop Success Path Tests

        [Fact]
        public async Task StartService_SuccessfulExecution_DisplaysInfoAndReturnsTrue()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "StartableService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Automatic);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceStarted, serviceName), UiAppConfig.Caption), Times.Once);
            // The constructor defaults every verb to Success, so only a Verify can tell which verb, flag and token the SUT forwarded.
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(serviceName, true, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.IsServiceInstalled(serviceName, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken), Times.Once);
            // The stored record is read only for a Disabled service (#8384).
            _serviceManagerMock.Verify(m => m.PreservesServiceStateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task StopService_SuccessfulExecution_DisplaysInfoAndReturnsTrue()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "StoppableService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.StopServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceStopped, serviceName), UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
            // The constructor defaults every verb to Success, so only a Verify can tell which verb, flag and token the SUT forwarded.
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(serviceName, true, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task StopService_ServiceDisabled_StillStopsWithoutDisabledError()
        {
            // Arrange
            // A service whose startup type is Disabled can still be running - Disabled governs
            // starting, not stopping - which is why StopService passes checkDisabled: false.
            var sut = CreateSut();
            var serviceName = "DisabledButRunningService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);
            _serviceManagerMock.Setup(m => m.StopServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.StopServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceStopped, serviceName), UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallService_ServiceDisabled_StillUninstallsWithoutDisabledError()
        {
            // Arrange
            // A Disabled service can still be removed - Disabled governs starting, not removal - which is
            // why UninstallService passes checkDisabled: false.
            var sut = CreateSut();
            var serviceName = "DisabledInstalledService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Never);
            _serviceManagerMock.Verify(m => m.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken), Times.Once);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Resources.Strings.Msg_ServiceRemoved, serviceName), UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region IsServiceNameValid Conditional Branch Tests

        [Theory]
        [InlineData(null, nameof(Strings.Msg_ValidationError))]
        [InlineData("", nameof(Strings.Msg_ValidationError))]
        [InlineData("    ", nameof(Strings.Msg_ValidationError))]
        [InlineData("Invalid/Name\\WithSpecialChars", nameof(Strings.Msg_InvalidServiceName))]
        public async Task IsServiceNameValid_InvalidScenarios_ReturnsFalseAndDisplaysError(string? serviceName, string expectedResourceKey)
        {
            // Arrange
            var sut = CreateSut();
            var expected = Strings.ResourceManager.GetString(expectedResourceKey)!;

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(expected, UiAppConfig.Caption), Times.Once);
            // The name guard is terminal: one dialog, and the SCM is never asked about an invalid name.
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _serviceManagerMock.Verify(m => m.IsServiceInstalled(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        #endregion

        #region ExportConfigAsync Format Conditional Branch and Catch Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ExportConfig_UserCancelsFileDialog_ExitsEarlyWithoutProcessing(string? returnedPath)
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.SaveXml(It.IsAny<string>())).Returns(returnedPath!);

            // Act
            await sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _modelToServiceDtoMock.Verify(m => m(), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ExportConfig_ValidationError_AbortsExportFileWriting()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            _dialogServiceMock.Setup(d => d.SaveXml(It.IsAny<string>())).Returns(path);

            var dto = new ServiceDto { Name = "BadExport" };
            _modelToServiceDtoMock.Setup(m => m()).Returns(dto);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, null, "password", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

            // Act
            await sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(File.Exists(path));
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ExportXmlConfig_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            _dialogServiceMock.Setup(d => d.SaveXml(It.IsAny<string>())).Returns(path);

            _modelToServiceDtoMock.Setup(m => m()).Throws(new UnauthorizedAccessException());

            // Act
            await sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExportConfig_ModelExtractionThrows_ShowsUnexpectedError()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            _dialogServiceMock.Setup(d => d.SaveXml(It.IsAny<string>())).Returns(path);

            // The model-to-DTO mapper throws, so the general catch is reached before any serializer runs
            _modelToServiceDtoMock.Setup(m => m()).Throws(new IOException("Disk Full / Access Denied"));

            // Act
            await sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExportXmlConfig_ValidModel_WritesXmlAndDisplaysXmlSuccess()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "XmlExportService", ExecutablePath = @"C:\Windows\System32\cmd.exe" };
            using (var target = new TempFile(".xml"))
            {
                _dialogServiceMock.Setup(d => d.SaveXml(Resources.Strings.SaveFileDialog_XmlTitle)).Returns(target.Path);
                _modelToServiceDtoMock.Setup(m => m()).Returns(dto);
                _serviceConfigurationValidatorMock
                    .Setup(v => v.ValidateAsync(dto, null, "password", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);

                // Act
                await sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                var written = File.ReadAllText(target.Path);
                Assert.Contains("<Name>XmlExportService</Name>", written);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Resources.Strings.ExportXml_Success, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Resources.Strings.ExportJson_Success, It.IsAny<string>()), Times.Never);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
                // Exact token, not It.IsAny: ExportConfigAsync must hand the caller's token to the validator.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(dto, null, "password", false, TestContext.Current.CancellationToken), Times.Once);
            }
        }

        [Fact]
        public async Task ExportJsonConfig_ValidModel_WritesJsonAndDisplaysJsonSuccess()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "JsonExportService", ExecutablePath = @"C:\Windows\System32\cmd.exe" };
            using (var target = new TempFile(".json"))
            {
                _dialogServiceMock.Setup(d => d.SaveJson(Resources.Strings.SaveFileDialog_JsonTitle)).Returns(target.Path);
                _modelToServiceDtoMock.Setup(m => m()).Returns(dto);
                _serviceConfigurationValidatorMock
                    .Setup(v => v.ValidateAsync(dto, null, "password", false, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);

                // Act
                await sut.ExportJsonConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                var written = File.ReadAllText(target.Path);
                Assert.Contains("\"Name\": \"JsonExportService\"", written);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Resources.Strings.ExportJson_Success, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(Resources.Strings.ExportXml_Success, It.IsAny<string>()), Times.Never);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
                // Exact token, not It.IsAny: ExportJsonConfigAsync hands the caller's token to ExportConfigAsync
                // separately from its XML twin, and a hand-over that passes default matches nothing.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(dto, null, "password", false, TestContext.Current.CancellationToken), Times.Once);
            }
        }

        #endregion

        #region ImportConfigAsync Security Gates and Catch Block Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ImportConfig_UserCancelsFileDialog_ExitsEarly(string? returnedPath)
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(returnedPath!);

            // Act
            await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Never);

            // The cancel guard returns before the wait cursor and before the path guard can show an "invalid path" dialog
            _cursorServiceMock.Verify(c => c.SetWaitCursor(), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ImportConfig_SecurityGuardFails_DisplaysGuardErrorMessageAndStops()
        {
            // Arrange
            bool bindCalled = false;
            var sut = CreateSut(dto => { bindCalled = true; });
            // Trigger UNC path block criteria explicitly
            var uncPath = @"\\MaliciousServer\Share\attack.xml";
            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(uncPath);

            // Act
            await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_SecurityUncPathProhibited, UiAppConfig.Caption), Times.Once);

            // The refusal arm is terminal: exactly one dialog, and neither format validation, domain
            // validation nor binding ever runs on a refused path.
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Never);
            _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(bindCalled);
        }

        [Fact]
        public async Task ImportConfig_ContentValidationFails_DisplaysSyntaxErrorReason()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            File.WriteAllText(path, "{ invalid json structure }");
            _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(path);

            string? errorOut = "Missing closing brace delimiter.";
            ServiceDto? jsonParsedDto = null;
            _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out errorOut, out jsonParsedDto)).Returns(false);

            try
            {
                // Act
                await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Missing closing brace delimiter.", UiAppConfig.Caption), Times.Once);

                // The format-validation arm is terminal: the validator's message is the only dialog, so the
                // null-DTO arm below it never adds a second one.
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportConfig_ValidatorYieldsNoDto_DisplaysLoadErrorMessageAndStops()
        {
            // Arrange
            bool bindCalled = false;
            var sut = CreateSut(dto => { bindCalled = true; });
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            File.WriteAllText(path, "<service />");
            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(path);

            string? errorOut = null;
            ServiceDto? xmlParsedDto = null;
            _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out errorOut, out xmlParsedDto)).Returns(true);

            try
            {
                // Act
                await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_FailedToLoadXml, UiAppConfig.Caption), Times.Once);

                // The null-DTO arm is terminal: domain validation and binding never run.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(bindCalled);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportJsonConfig_ValidatorYieldsNoDto_DisplaysJsonLoadErrorMessageAndStops()
        {
            // Arrange
            bool bindCalled = false;
            var sut = CreateSut(dto => { bindCalled = true; });
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            File.WriteAllText(path, "{}");
            _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(path);

            string? errorOut = null;
            ServiceDto? jsonParsedDto = null;
            _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out errorOut, out jsonParsedDto)).Returns(true);

            try
            {
                // Act
                await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_FailedToLoadJson, UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_FailedToLoadXml, It.IsAny<string>()), Times.Never);

                // The null-DTO arm is terminal: domain validation and binding never run.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.False(bindCalled);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportConfig_DomainValidationFails_AbortsBinding()
        {
            // Arrange
            var sampleDto = new ServiceDto { Name = "InvalidDomainImport" };
            bool bindCalled = false;
            var sut = CreateSut(spy => { bindCalled = true; });

            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            File.WriteAllText(path, "{}");
            _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(path);

            string? errorOut = null;
            ServiceDto? jsonParsedDto = sampleDto;
            _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out errorOut, out jsonParsedDto)).Returns(true);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(sampleDto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

            try
            {
                // Act
                await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.False(bindCalled);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportXmlConfig_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Throws(new UnauthorizedAccessException("Access denied"));

            // Act
            await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ImportConfig_GeneralException_DisplaysUnexpectedError()
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Throws(new IOException("Hardware File Lock Denied"));

            // Act
            await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        #endregion

        #region UninstallService Branch and Catch Block Tests

        [Fact]
        public async Task UninstallService_ServiceNotInstalled_ReturnsFalseAndDisplaysError()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "MissingUninstallService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>()))
                .Returns(false);

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
            _serviceManagerMock.Verify(m => m.UninstallServiceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task UninstallService_ManagerReturnsFailure_ReturnsFalseAndDisplaysErrorMessage()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "StuckService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Service marked for deletion."));

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Service marked for deletion.", UiAppConfig.Caption), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public async Task UninstallService_ManagerFailsWithoutMessage_DisplaysUnexpectedErrorFallback(string? blankMessage)
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "SilentFailureService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateBlankFailureOperationResult(blankMessage));

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallService_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "SecureSystemService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new UnauthorizedAccessException());

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task UninstallService_GeneralException_DisplaysUnexpectedErrorAndReturnsFalse()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "CrashingUninstallService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new Exception("WMI Registry Failure"));

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task UninstallService_SuccessfulRemoval_DisplaysSuccessMessageBoxAndReturnsTrue()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "ValidInstalledService";

            // 1. Pass the IsServiceNameValid gate implicitly by using a standard name string
            // 2. Force UninstallServiceAsync to return a successful operational track result
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);

            // Verify that the success info dialog box line was executed with the expected arguments
            _messageBoxServiceMock.Verify(m =>
                m.ShowInfoAsync(string.Format(Resources.Strings.Msg_ServiceRemoved, serviceName), UiAppConfig.Caption),
                Times.Once);

            // The constructor defaults every verb to Success, so only a Verify can tell which token the SUT forwarded.
            _serviceManagerMock.Verify(m => m.IsServiceInstalled(serviceName, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken), Times.Once);
        }

        #endregion

        #region RestartService Branch and Catch Block Tests

        [Fact]
        public async Task RestartService_SuccessfulExecution_DisplaysInfoAndReturnsTrue()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "HealthyService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Automatic);
            _serviceManagerMock.Setup(m => m.RestartServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await sut.RestartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(string.Format(Strings.Msg_ServiceRestarted, serviceName), UiAppConfig.Caption), Times.Once);
            // The constructor defaults every verb to Success, so only a Verify can tell which verb, flag and token the SUT forwarded.
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(serviceName, true, TestContext.Current.CancellationToken), Times.Once);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.StopServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            // The stored record is read only for a Disabled service (#8384).
            _serviceManagerMock.Verify(m => m.PreservesServiceStateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task RestartService_ServiceDisabled_AbortsWithDisabledError()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "DisabledRestartService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);

            // Act
            var result = await sut.RestartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task StartOrRestart_DisabledServiceThatPreservesItsState_SkipsTheDisabledPreCheck(bool restart)
        {
            // Arrange
            // A service with PreserveServiceState on gets its preserved automatic startup type applied before it is started,
            // so a Disabled one is not refused (#8384, point 3), as in Servy Manager.
            var sut = CreateSut();
            var serviceName = "PreservedDisabledService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);
            _serviceManagerMock
                .Setup(m => m.PreservesServiceStateAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            // Act
            var result = restart
                ? await sut.RestartServiceAsync(serviceName, TestContext.Current.CancellationToken)
                : await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Never);
            // The Disabled pre-check asks the service manager, with the caller's token (#8394).
            _serviceManagerMock.Verify(m => m.PreservesServiceStateAsync(serviceName, TestContext.Current.CancellationToken), Times.Once);
            if (restart)
                _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(serviceName, true, TestContext.Current.CancellationToken), Times.Once);
            else
                _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(serviceName, true, TestContext.Current.CancellationToken), Times.Once);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task StartOrRestart_DisabledServiceWithPreserveServiceStateOff_AbortsWithDisabledError(bool restart)
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "PlainDisabledService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);
            _serviceManagerMock
                .Setup(m => m.PreservesServiceStateAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            // Act
            var result = restart
                ? await sut.RestartServiceAsync(serviceName, TestContext.Current.CancellationToken)
                : await sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Once);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task StartOrRestart_DisabledService_RepositoryReadCanceled_PropagatesInsteadOfShowingDisabledError(bool restart)
        {
            // Arrange
            // A cancellation from IServiceManager.PreservesServiceStateAsync inside the Disabled pre-check must propagate, not be turned into the
            // Disabled error. The repository read and its "keep the check" warning path now live in ServiceManager (#8394), mocked away here.
            var sut = CreateSut();
            var serviceName = "CancelledPreCheckService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Disabled);
            _serviceManagerMock
                .Setup(m => m.PreservesServiceStateAsync(serviceName, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act
            Func<Task> act = restart
                ? () => sut.RestartServiceAsync(serviceName, TestContext.Current.CancellationToken)
                : () => sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            await Assert.ThrowsAsync<OperationCanceledException>(act);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ServiceDisabledError, UiAppConfig.Caption), Times.Never);
            _serviceManagerMock.Verify(m => m.StartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceManagerMock.Verify(m => m.RestartServicePreservingStateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        #endregion

        #region ExportJsonConfig Branch and Catch Block Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ExportJsonConfig_UserCancelsFileDialog_ExitsEarlyWithoutProcessing(string? returnedPath)
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.SaveJson(It.IsAny<string>())).Returns(returnedPath!);

            // Act
            await sut.ExportJsonConfigAsync("secretPassword", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _modelToServiceDtoMock.Verify(m => m(), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ExportJsonConfig_ValidationError_AbortsExportFileWriting()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            _dialogServiceMock.Setup(d => d.SaveJson(It.IsAny<string>())).Returns(path);

            var dto = new ServiceDto { Name = "BadJsonExport" };
            _modelToServiceDtoMock.Setup(m => m()).Returns(dto);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, null, "secretPassword", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

            // Act
            await sut.ExportJsonConfigAsync("secretPassword", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(File.Exists(path));
            _messageBoxServiceMock.Verify(m => m.ShowInfoAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ExportJsonConfig_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            _dialogServiceMock.Setup(d => d.SaveJson(It.IsAny<string>())).Returns(path);

            _modelToServiceDtoMock.Setup(m => m()).Throws(new UnauthorizedAccessException());

            // Act
            await sut.ExportJsonConfigAsync("secretPassword", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExportJsonConfig_ModelExtractionThrows_ShowsUnexpectedError()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            _dialogServiceMock.Setup(d => d.SaveJson(It.IsAny<string>())).Returns(path);

            // Force evaluation down the catch lane by breaking dependencies on data extraction execution
            _modelToServiceDtoMock.Setup(m => m()).Throws(new InvalidOperationException("Boom!"));

            // Act
            await sut.ExportJsonConfigAsync("secretPassword", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        #endregion

        #region ExportConfigAsync Delegate Invocation Tests

        [Fact]
        public async Task ExportConfigAsync_ValidModel_ExecutesExportActionDelegate()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");

            var dto = new ServiceDto { Name = "DelegateTestService" };
            _modelToServiceDtoMock.Setup(m => m()).Returns(dto);

            _serviceConfigurationValidatorMock.Setup(d => d.ValidateAsync(
                It.IsAny<ServiceDto>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            bool delegateWasInvoked = false;
            ServiceDto? capturedDto = null;
            string? capturedPath = null;

            // Define an explicit action spy to pass into the system pipeline
            Action<ServiceDto?, string> spyExportAction = (passedDto, passedPath) =>
            {
                delegateWasInvoked = true;
                capturedDto = passedDto;
                capturedPath = passedPath;
            };

            // Act
            var task = (Task)TestReflection.InvokeNonPublic(sut, "ExportConfigAsync", new object?[]
            {
                "password",
                new Func<string?>(() => path),
                spyExportAction,
                "JSON",
                "Success",
                TestContext.Current.CancellationToken,
            })!;

            await task;

            // Assert
            Assert.True(delegateWasInvoked, "The exportAction delegate parameter was never executed.");
            Assert.Equal(dto, capturedDto);
            Assert.Equal(path, capturedPath);
        }

        #endregion

        #region ImportConfigAsync Target Binding Tests

        [Fact]
        public async Task ImportXmlConfig_AllGatesPassed_InvokesBindServiceDtoToModel()
        {
            // Arrange
            var expectedDto = new ServiceDto { Name = "XmlBindService", ExecutablePath = @"C:\Windows\System32\cmd.exe" };

            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            File.WriteAllText(path, "<service></service>"); // Setup local physical file context to satisfy Guard

            _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(path);

            string? validationError = null;
            ServiceDto? xmlParsedDto = expectedDto;
            _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out validationError, out xmlParsedDto)).Returns(true);

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(expectedDto, null, null, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            bool bindActionWasExecuted = false;
            ServiceDto? boundDtoResult = null;

            // Instantiating the SUT with our tracking verification callback action stub
            var sut = CreateSut(dto =>
            {
                bindActionWasExecuted = true;
                boundDtoResult = dto;
            });

            try
            {
                // Act
                await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.True(bindActionWasExecuted, "The _bindServiceDtoToModel(dto) logic line was not executed.");
                Assert.NotNull(boundDtoResult);
                Assert.Equal("XmlBindService", boundDtoResult.Name);
                // Exact token, not It.IsAny: ImportConfigAsync must hand the caller's token to the validator.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(expectedDto, null, null, true, TestContext.Current.CancellationToken), Times.Once);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportJsonConfig_AllGatesPassed_InvokesBindServiceDtoToModel()
        {
            // Arrange
            var expectedDto = new ServiceDto { Name = "JsonBindService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };

            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
            File.WriteAllText(path, "{}"); // Setup local physical file context to satisfy Guard

            _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Returns(path);

            string? validationError = null;
            ServiceDto? jsonParsedDto = expectedDto;
            _jsonServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out validationError, out jsonParsedDto)).Returns(true);

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(expectedDto, null, null, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            bool bindActionWasExecuted = false;
            ServiceDto? boundDtoResult = null;

            var sut = CreateSut(dto =>
            {
                bindActionWasExecuted = true;
                boundDtoResult = dto;
            });

            try
            {
                // Act
                await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                Assert.True(bindActionWasExecuted, "The _bindServiceDtoToModel(dto) logic line was not executed.");
                Assert.NotNull(boundDtoResult);
                Assert.Equal("JsonBindService", boundDtoResult.Name);
                // Exact token, not It.IsAny: ImportJsonConfigAsync hands the caller's token to ImportConfigAsync.
                _serviceConfigurationValidatorMock.Verify(v => v.ValidateAsync(expectedDto, null, null, true, TestContext.Current.CancellationToken), Times.Once);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task ImportJsonConfig_UnauthorizedAccessException_DisplaysAdminRightsRequired()
        {
            // Arrange
            var sut = CreateSut();
            _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string?>())).Throws(new UnauthorizedAccessException("Access denied"));

            // Act
            await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_AdminRightsRequired, UiAppConfig.Caption), Times.Once);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Theory]
        [InlineData("xml", @"NT SERVICE\PasswordlessService")]
        [InlineData("json", @"NT SERVICE\PasswordlessService")]
        [InlineData("xml", @"NT AUTHORITY\NetworkService")]
        [InlineData("json", @"DOMAIN\svc_gmsa$")]
        public async Task ImportConfigAsync_FileNamesPasswordlessAccount_BindsTheAccount(string format, string account)
        {
            // Arrange & Act
            var bound = await ImportWithRealValidatorsAsync(format, account);

            // Assert
            Assert.NotNull(bound);
            Assert.False(bound.RunAsLocalSystem);
            Assert.Equal(account, bound.UserAccount);
            Assert.Null(bound.Password);
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task ImportConfigAsync_FileNamesAccountThatNeedsAPassword_BindsTheLocalSystemBaseline(string format)
        {
            // Arrange & Act
            var bound = await ImportWithRealValidatorsAsync(format, @"DOMAIN\User");

            // Assert
            Assert.NotNull(bound);
            Assert.True(bound.RunAsLocalSystem);
            Assert.Null(bound.UserAccount);
            Assert.Null(bound.Password);
        }

        [Theory]
        [InlineData("xml", 0, true)]
        [InlineData("json", 0, true)]
        [InlineData("xml", 1, false)]
        [InlineData("json", 1, false)]
        public async Task ImportConfigAsync_FileNamesBlankPasswordLocalAccount_IsKeptOnlyWhenBlankPasswordsAreAllowed(string format, int policy, bool kept)
        {
            // Arrange: LimitBlankPasswordUse = policy, and the account logs on with a blank password
            const string account = @".\servy_blank_desktop";
            ServiceDto? bound;

            // Act
            using (new BlankPasswordProbe(policy, account))
            {
                bound = await ImportWithRealValidatorsAsync(format, account);
            }

            // Assert
            Assert.NotNull(bound);
            Assert.Equal(!kept, bound.RunAsLocalSystem);
            Assert.Equal(kept ? account : null, bound.UserAccount);
            Assert.Null(bound.Password);
        }

        /// <summary>
        /// Imports a manifest naming <paramref name="account"/> through the desktop app's import command wired
        /// to the production XML and JSON validators, and returns the definition bound to the form.
        /// </summary>
        private async Task<ServiceDto?> ImportWithRealValidatorsAsync(string format, string account)
        {
            const string exePath = @"C:\Windows\System32\notepad.exe";
            var content = format == "xml"
                ? "<ServiceDto><Name>PasswordlessService</Name><ExecutablePath>" + exePath + "</ExecutablePath>" +
                  "<UserAccount>" + account + "</UserAccount><Password>ignored</Password></ServiceDto>"
                : "{\"Name\":\"PasswordlessService\",\"ExecutablePath\":\"" + exePath.Replace(@"\", @"\\") + "\"," +
                  "\"UserAccount\":\"" + account.Replace(@"\", @"\\") + "\",\"Password\":\"ignored\"}";

            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + "." + format);
            File.WriteAllText(path, content);

            _processHelperMock.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            ServiceDto? bound = null;
            var rules = new ServiceValidationRules(_processHelperMock.Object);
            var sut = new ServiceCommands(
                modelToServiceDto: _modelToServiceDtoMock.Object,
                bindServiceDtoToModel: dto => bound = dto,
                serviceManager: _serviceManagerMock.Object,
                messageBoxService: _messageBoxServiceMock.Object,
                dialogService: _dialogServiceMock.Object,
                serviceConfigurationValidator: _serviceConfigurationValidatorMock.Object,
                xmlServiceValidator: new XmlServiceValidator(rules),
                jsonServiceValidator: new JsonServiceValidator(rules),
                appConfig: _appConfigMock.Object,
                cursorService: _cursorServiceMock.Object,
                processHelper: _processHelperMock.Object
            );

            try
            {
                if (format == "xml")
                {
                    _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string>())).Returns(path);
                    await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);
                }
                else
                {
                    _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string>())).Returns(path);
                    await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }

            return bound;
        }

        #endregion

        #region ImportConfigAsync Paths That Do Not Exist (#8462)

        private const string NotDeployedExe = @"D:\NotDeployed\app.exe";
        private const string NotDeployedDir = @"D:\NotDeployed";

        /// <summary>
        /// Imports <paramref name="content"/> through the real XML/JSON validators on a machine where no configured path
        /// exists, answering the missing-paths prompt with <paramref name="confirm"/>.
        /// </summary>
        /// <returns>The DTO bound to the form (null when nothing was bound) and the prompt text (null when not asked).</returns>
        private async Task<(ServiceDto? Bound, string? Prompt)> ImportWherePathsDoNotExistAsync(string format, string content, bool confirm)
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + "." + format);
            File.WriteAllText(path, content);

            _processHelperMock.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _processHelperMock.Setup(ph => ph.ResolvePath(It.IsAny<string>())).Returns((string? p) => p);
            string? prompt = null;
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption))
                .Callback<string?, string>((message, caption) => prompt = message)
                .ReturnsAsync(confirm);

            ServiceDto? bound = null;
            var rules = new ServiceValidationRules(_processHelperMock.Object);
            var sut = new ServiceCommands(
                modelToServiceDto: _modelToServiceDtoMock.Object,
                bindServiceDtoToModel: dto => bound = dto,
                serviceManager: _serviceManagerMock.Object,
                messageBoxService: _messageBoxServiceMock.Object,
                dialogService: _dialogServiceMock.Object,
                serviceConfigurationValidator: _serviceConfigurationValidatorMock.Object,
                xmlServiceValidator: new XmlServiceValidator(rules),
                jsonServiceValidator: new JsonServiceValidator(rules),
                appConfig: _appConfigMock.Object,
                cursorService: _cursorServiceMock.Object,
                processHelper: _processHelperMock.Object
            );

            try
            {
                if (format == "xml")
                {
                    _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string>())).Returns(path);
                    await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);
                }
                else
                {
                    _dialogServiceMock.Setup(d => d.OpenJson(It.IsAny<string>())).Returns(path);
                    await sut.ImportJsonConfigAsync(cancellationToken: TestContext.Current.CancellationToken);
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }

            return (bound, prompt);
        }

        [Fact]
        public async Task ImportXmlConfig_PathsDoNotExist_UserConfirms_LoadsThePathsAsTheyAre()
        {
            // Arrange
            var content = "<ServiceDto><Name>MovedService</Name><ExecutablePath>" + NotDeployedExe + "</ExecutablePath>" +
                          "<StartupDirectory>" + NotDeployedDir + "</StartupDirectory></ServiceDto>";

            // Act
            var (bound, prompt) = await ImportWherePathsDoNotExistAsync("xml", content, confirm: true);

            // Assert
            var expectedList = "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, expectedList), prompt);
            Assert.NotNull(bound);
            Assert.Equal(NotDeployedExe, bound!.ExecutablePath);
            Assert.Equal(NotDeployedDir, bound.StartupDirectory);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ImportJsonConfig_PathsDoNotExist_UserDeclines_LoadsNothingAndShowsNoError()
        {
            // Arrange
            var content = "{\"Name\":\"MovedService\",\"ExecutablePath\":\"" + NotDeployedExe.Replace(@"\", @"\\") + "\"}";

            // Act
            var (bound, prompt) = await ImportWherePathsDoNotExistAsync("json", content, confirm: false);

            // Assert
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ImportPathsNotFoundConfirmation, "- executable path: " + NotDeployedExe), prompt);
            Assert.Null(bound);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ImportXmlConfig_PathsDoNotExistAndAnotherRuleFails_ShowsTheErrorWithoutAsking()
        {
            // Arrange: the heartbeat URL is not absolute, so the configuration is invalid whatever the paths
            var content = "<ServiceDto><Name>MovedService</Name><ExecutablePath>" + NotDeployedExe + "</ExecutablePath>" +
                          "<HeartbeatUrl>not-a-url</HeartbeatUrl></ServiceDto>";

            // Act
            var (bound, prompt) = await ImportWherePathsDoNotExistAsync("xml", content, confirm: true);

            // Assert
            Assert.Null(prompt);
            Assert.Null(bound);
            _messageBoxServiceMock.Verify(
                m => m.ShowErrorAsync(It.Is<string>(s => s.Contains(Core.Resources.Strings.Msg_InvalidHeartbeatUrl)), UiAppConfig.Caption),
                Times.Once);
        }

        [Fact]
        public async Task ImportXmlConfig_StrictFailsButNoConfiguredPathIsMissing_ShowsTheOriginalErrorWithoutAsking()
        {
            // Arrange: the path-skipping validation passes and every configured path exists, so nothing is missing
            bool bindCalled = false;
            var sut = CreateSut(dto => { bindCalled = true; });
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);

            using (var tempXmlFile = new TempFile(".xml").Write("<ServiceDto />"))
            {
                _dialogServiceMock.Setup(d => d.OpenXml(It.IsAny<string?>())).Returns(tempXmlFile.Path);

                string? strictError = "Strict validation error";
                ServiceDto? strictDto = null;
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), out strictError, out strictDto)).Returns(false);

                string? skipError = null;
                ServiceDto? skipDto = new ServiceDto { Name = "S", ExecutablePath = @"C:\Apps\app.exe", StartupDirectory = @"C:\Apps" };
                _xmlServiceValidatorMock.Setup(v => v.TryValidate(It.IsAny<string>(), true, out skipError, out skipDto)).Returns(true);

                // Act
                await sut.ImportXmlConfigAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                _xmlServiceValidatorMock.Verify(v => v.TryValidate(It.IsAny<string>(), true, out It.Ref<string?>.IsAny, out It.Ref<ServiceDto?>.IsAny), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync("Strict validation error", UiAppConfig.Caption), Times.Once);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Once);
                Assert.False(bindCalled);
            }
        }

        #endregion

        #region InstallServiceAsync Paths That Do Not Exist (#8464)

        [Fact]
        public async Task InstallService_PathsDoNotExist_UserConfirms_InstallsWithThePathsAsTheyAre()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe, StartupDirectory = NotDeployedDir };
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, _wrapperPath, null, false, true, It.IsAny<CancellationToken>()))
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

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            var expectedList = "- executable path: " + NotDeployedExe + Environment.NewLine + "- startup directory: " + NotDeployedDir;
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, expectedList), prompt);
            Assert.NotNull(installed);
            Assert.Equal(NotDeployedExe, installed!.RealExePath);
            Assert.Equal(NotDeployedDir, installed.StartupDirectory);
            _serviceConfigurationValidatorMock.Verify(
                v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task InstallService_PathsDoNotExist_UserDeclines_DoesNotInstall()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe };
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, _wrapperPath, null, false, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _messageBoxServiceMock
                .Setup(m => m.ShowConfirmAsync(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, "- executable path: " + NotDeployedExe), UiAppConfig.Caption))
                .ReturnsAsync(false);

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(
                m => m.ShowConfirmAsync(string.Format(Core.Resources.Strings.Msg_InstallPathsNotFoundConfirmation, "- executable path: " + NotDeployedExe), UiAppConfig.Caption),
                Times.Once);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task InstallService_PathsDoNotExistAndAnotherRuleFails_ShowsTheErrorWithoutAsking()
        {
            // Arrange: the validator (which shows its own error) rejects the form for a reason other than the paths
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "StagedService", ExecutablePath = NotDeployedExe };
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, _wrapperPath, "mismatch", false, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            // Act
            var result = await sut.InstallServiceAsync(dto, confirmPassword: "mismatch", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _serviceManagerMock.Verify(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallService_AllPathsExist_UsesTheStrictValidationAndDoesNotAsk()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "DeployedService", ExecutablePath = @"C:\Windows\System32\notepad.exe" };
            _serviceConfigurationValidatorMock
                .Setup(v => v.ValidateAsync(dto, _wrapperPath, null, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            // Act
            var result = await sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _messageBoxServiceMock.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _serviceConfigurationValidatorMock.Verify(
                v => v.ValidateAsync(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        #endregion

        #region OpenRuntimeVariablesLinkAsync Tests

        [Fact]
        public async Task OpenRuntimeVariablesLink_LaunchesBrowserWithCorrectUrl()
        {
            // Arrange
            ProcessStartInfo? capturedPsi = null;
            _processHelperMock
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Callback<ProcessStartInfo>(psi => capturedPsi = psi);

            var sut = CreateSut();

            // Act
            await sut.OpenRuntimeVariablesLinkAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
            Assert.NotNull(capturedPsi);
            Assert.Equal("https://github.com/aelassas/servy/wiki/Environment-Variables#protected-variables", capturedPsi.FileName);
            Assert.True(capturedPsi.UseShellExecute);
        }

        [Fact]
        public async Task OpenRuntimeVariablesLink_ProcessReturned_DisposesIt()
        {
            // Arrange
            using (var process = new DisposeCountingProcess())
            {
                _processHelperMock
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(process);

                var sut = CreateSut();

                // Act
                await sut.OpenRuntimeVariablesLinkAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                // Read inside the using block, so the count excludes the test's own disposal.
                Assert.Equal(1, process.DisposeCount);
            }
        }

        /// <summary>
        /// A never-started <see cref="Process"/> that counts explicit disposals.
        /// <see cref="Process.Disposed"/> is not raised by <see cref="Process.Dispose()"/> on .NET,
        /// so overriding <c>Dispose(bool)</c> is the only way to observe it.
        /// </summary>
        private sealed class DisposeCountingProcess : Process
        {
            /// <summary>Gets the number of explicit <see cref="Process.Dispose()"/> calls seen.</summary>
            public int DisposeCount { get; private set; }

            /// <summary>Counts an explicit disposal, then releases the process resources through the base class.</summary>
            /// <param name="disposing"><see langword="true"/> when called from <see cref="Process.Dispose()"/>; <see langword="false"/> from the finalizer.</param>
            protected override void Dispose(bool disposing)
            {
                if (disposing) DisposeCount++;
                base.Dispose(disposing);
            }
        }

        [Fact]
        public async Task OpenRuntimeVariablesLink_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                var sut = CreateSut();

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(
                    () => sut.OpenRuntimeVariablesLinkAsync(cancellationToken: cts.Token));

                _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
            }
        }

        [Fact]
        public async Task OpenRuntimeVariablesLink_ProcessStartThrowsException_CatchesAndLogsWithoutRethrowing()
        {
            // Arrange
            _processHelperMock
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Throws(new InvalidOperationException("Failed to open browser shell."));

            var sut = CreateSut();

            // Act
            var log = await LogCapture.RunAsync(
                () => sut.OpenRuntimeVariablesLinkAsync(cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            // Completing without an exception is the "does not rethrow" half; the log text is the "logs" half.
            _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Once);
            Assert.Contains("Failed to open runtime variables link", log);
            Assert.Contains("Failed to open browser shell.", log);
        }

        #endregion

        #region OperationCanceledException Propagation Tests

        [Fact]
        public async Task InstallService_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            var sut = CreateSut();
            var dto = new ServiceDto { Name = "CancelledInstallService" };

            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _serviceManagerMock.Setup(m => m.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.InstallServiceAsync(dto, cancellationToken: TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task UninstallService_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "CancelledUninstallService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.UninstallServiceAsync(serviceName, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExecuteServiceCommand_StartService_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            var sut = CreateSut();
            var serviceName = "CancelledStartService";
            _serviceManagerMock.Setup(m => m.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            _serviceManagerMock.Setup(m => m.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(ServiceStartType.Automatic);
            _serviceManagerMock.Setup(m => m.StartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.StartServiceAsync(serviceName, TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task OpenManager_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            string baseDir = AppFoldersHelper.GetAppDirectory();
            string tempTrackingFile = Path.Combine(baseDir, $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);

            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);
            _processHelperMock
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Throws(new OperationCanceledException());

            var sut = CreateSut();

            try
            {
                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(
                    () => sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken));

                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ManagerAppLaunchFailed, UiAppConfig.Caption), Times.Never);
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

        [Fact]
        public async Task OpenManager_TokenAlreadyCancelled_ThrowsBeforeStartingTheProcess()
        {
            // Arrange
            // A real file under the app directory, so the File.Exists gate and the Release containment guard both pass
            // and the token check is the only thing left that can stop the launch.
            string tempTrackingFile = Path.Combine(AppFoldersHelper.GetAppDirectory(), $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(tempTrackingFile, string.Empty);
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(tempTrackingFile);

            var sut = CreateSut();

            try
            {
                using (var cts = new CancellationTokenSource())
                {
                    cts.Cancel();

                    // Act & Assert
                    await Assert.ThrowsAsync<OperationCanceledException>(
                        () => sut.OpenManagerAsync(cancellationToken: cts.Token));

                    _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
                    _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
                }
            }
            finally
            {
                if (File.Exists(tempTrackingFile))
                {
                    try { File.Delete(tempTrackingFile); } catch { /* fail-silent */ }
                }
            }
        }

#if !DEBUG
        [Fact]
        public async Task OpenManager_TargetOutsideAppDirectory_RefusesToLaunch()
        {
            // Arrange
            string outside = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(outside, string.Empty);
            _appConfigMock.Setup(c => c.ManagerAppPublishPath).Returns(outside);
            var sut = CreateSut();
            try
            {
                // Act
                await sut.OpenManagerAsync(cancellationToken: TestContext.Current.CancellationToken);

                // Assert
                _processHelperMock.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Resources.Strings.Msg_ManagerAppLaunchFailed, UiAppConfig.Caption), Times.Once);
            }
            finally { File.Delete(outside); }
        }
#endif

        [Fact]
        public async Task ExportConfig_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            var sut = CreateSut();
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
            _dialogServiceMock.Setup(d => d.SaveXml(It.IsAny<string>())).Returns(path);

            var dto = new ServiceDto { Name = "CancelledExport" };
            _modelToServiceDtoMock.Setup(m => m()).Returns(dto);
            _serviceConfigurationValidatorMock.Setup(v => v.ValidateAsync(dto, null, "password", It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act & Assert
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => sut.ExportXmlConfigAsync("password", cancellationToken: TestContext.Current.CancellationToken));

            _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
            _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExportConfig_TokenAlreadyCancelled_ThrowsBeforeOpeningTheSaveDialog()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var sut = CreateSut();

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(
                    () => sut.ExportXmlConfigAsync("password", cancellationToken: cts.Token));

                _dialogServiceMock.Verify(d => d.SaveXml(It.IsAny<string>()), Times.Never);
                _modelToServiceDtoMock.Verify(m => m(), Times.Never);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
            }
        }

        [Fact]
        public async Task ImportConfig_OperationCanceled_PropagatesInsteadOfMasking()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var sut = CreateSut();

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(
                    () => sut.ImportXmlConfigAsync(cancellationToken: cts.Token));

                _messageBoxServiceMock.Verify(m => m.ShowErrorAsync(Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Never);
                _cursorServiceMock.Verify(c => c.ResetCursor(), Times.Once);
            }
        }

        #endregion

        #region Dispose implementation

        public void Dispose()
        {
            if (_createdWrapperFile && File.Exists(_wrapperPath))
            {
                try { File.Delete(_wrapperPath); }
                catch { /* Best effort cleanup */ }
            }
        }

        #endregion
    }
}
