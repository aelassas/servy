using Moq;
using Servy.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Resources;
using Servy.Services;
using Servy.Testing;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Theming;
using Servy.ViewModels;
using System.ComponentModel;
using System.Windows.Input;
using static Servy.Core.Config.AppConfig;

namespace Servy.UnitTests.ViewModels
{
    public class MainViewModelTests : IDisposable
    {
        private readonly Mock<IFileDialogService> _dialogServiceMock;
        private readonly Mock<IServiceCommands> _serviceCommandsMock;
        private readonly Mock<IMessageBoxService> _messageBoxService;
        private readonly Mock<IServiceRepository> _serviceRepository;
        private readonly Mock<IHelpService> _helpService;
        private readonly Mock<IAppConfiguration> _appConfigMock;
        private readonly Mock<IPasswordPromptService> _passwordPromptService;
        private readonly Mock<ICurrentUserService> _currentUserService;
        private readonly MainViewModel _viewModel;

        public MainViewModelTests()
        {
            _dialogServiceMock = new Mock<IFileDialogService>();
            _serviceCommandsMock = new Mock<IServiceCommands>();
            _messageBoxService = new Mock<IMessageBoxService>();
            _serviceRepository = new Mock<IServiceRepository>();
            _helpService = new Mock<IHelpService>();
            _passwordPromptService = new Mock<IPasswordPromptService>();
            _currentUserService = new Mock<ICurrentUserService>();

            _appConfigMock = new Mock<IAppConfiguration>();
            _appConfigMock.Setup(c => c.IsManagerAppAvailable).Returns(true);

            _viewModel = new MainViewModel(
                _dialogServiceMock.Object,
                _serviceCommandsMock.Object,
                _messageBoxService.Object,
                _serviceRepository.Object,
                _helpService.Object,
                _appConfigMock.Object,
                _passwordPromptService.Object,
                _currentUserService.Object
            );
        }

        public void Dispose()
        {
            _viewModel.Dispose();
        }

        #region Constructor Null-Guard Tests

        [Fact]
        public void Constructor_NullDialogService_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(null!, _serviceCommandsMock.Object, _messageBoxService.Object, _serviceRepository.Object, _helpService.Object, _appConfigMock.Object, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("dialogService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceCommands_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, null!, _messageBoxService.Object, _serviceRepository.Object, _helpService.Object, _appConfigMock.Object, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("serviceCommands", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullMessageBoxService_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, null!, _serviceRepository.Object, _helpService.Object, _appConfigMock.Object, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("messageBoxService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, _messageBoxService.Object, null!, _helpService.Object, _appConfigMock.Object, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("serviceRepository", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullHelpService_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, _messageBoxService.Object, _serviceRepository.Object, null!, _appConfigMock.Object, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("helpService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullAppConfig_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, _messageBoxService.Object, _serviceRepository.Object, _helpService.Object, null!, _passwordPromptService.Object, _currentUserService.Object));

            // Assert
            Assert.Equal("appConfig", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullPasswordPromptService_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, _messageBoxService.Object, _serviceRepository.Object, _helpService.Object, _appConfigMock.Object, null!, _currentUserService.Object));

            // Assert
            Assert.Equal("passwordPromptService", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullCurrentUserService_ThrowsArgumentNullExceptionWithParamName()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new MainViewModel(_dialogServiceMock.Object, _serviceCommandsMock.Object, _messageBoxService.Object, _serviceRepository.Object, _helpService.Object, _appConfigMock.Object, _passwordPromptService.Object, null!));

            // Assert
            Assert.Equal("currentUserService", ex.ParamName);
        }

        #endregion

        #region Design-Time Constructor Tests

        [Fact]
        public void DesignTimeConstructor_UsesDesignTimeStubs()
        {
            // Arrange & Act
            using (var designTimeViewModel = new MainViewModel())
            {
                // Assert
                Assert.False(designTimeViewModel.IsBusy);
                Assert.True(designTimeViewModel.IsManagerAppAvailable);
            }
        }

        #endregion

        #region Core Property Tests

        [Fact]
        public void PropertyChanged_Raised_When_ServiceName_Changed()
        {
            // Arrange
            var raised = false;
            _viewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.ServiceName))
                    raised = true;
            };

            // Act
            _viewModel.ServiceName = "NewService";

            // Assert
            Assert.True(raised);
        }

        [Fact]
        public void AppConfig_PropertyChanged_Updates_IsManagerAppAvailable_Dynamically()
        {
            // Arrange
            _appConfigMock.Setup(c => c.IsManagerAppAvailable).Returns(false);

            // Act
            _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.IsManagerAppAvailable)));

            // Assert
            Assert.False(_viewModel.IsManagerAppAvailable);
        }

        [Fact]
        public void AppConfig_PropertyChanged_WithUnrelatedProperty_DoesNotUpdate_IsManagerAppAvailable()
        {
            // Arrange
            // Initialize with the mock's default constructor setup value of 'true'
            Assert.True(_viewModel.IsManagerAppAvailable);

            // Setup the configuration mock to return 'false' for the actual target property.
            // If the VM wrongly ignores the property name filter, it will read this new 'false' value.
            _appConfigMock.Setup(c => c.IsManagerAppAvailable).Returns(false);

            // Act
            // Raise property changed on an unrelated configuration key
            _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.ForceSoftwareRendering)));

            // Assert
            // Verifies that the VM ignored the event and did not pull/update the property value to 'false'
            Assert.True(_viewModel.IsManagerAppAvailable, "The view model incorrectly reacted to an unrelated PropertyChanged event.");
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void EnableRotation_ReflectsSizeOrDateRotation(bool enableSize, bool enableDate, bool expected)
        {
            // Arrange & Act
            _viewModel.EnableSizeRotation = enableSize;
            _viewModel.EnableDateRotation = enableDate;

            // Assert
            // EnableRotation is the OR of the two operands; the full truth table pins the operator
            // itself, which no test that only reads the operands can do.
            Assert.Equal(expected, _viewModel.EnableRotation);
        }

        #endregion

        #region Service Action Command Tests

        [Fact]
        public async Task InstallCommand_Calls_InstallService_With_Configuration()
        {
            // Arrange
            ServiceDto? capturedDto = null;
            string? capturedConfirmPassword = null;
            bool? capturedRunAsLocalSystem = null;
            bool wasBusyDuringExecution = false;

            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((dto, confirmPassword, runAsLocalSystem, _) =>
                {
                    capturedDto = dto;
                    capturedConfirmPassword = confirmPassword;
                    capturedRunAsLocalSystem = runAsLocalSystem;
                    wasBusyDuringExecution = _viewModel.IsBusy;
                })
                .ReturnsAsync(true);

            _viewModel.ServiceName = "TestService";
            _viewModel.ServiceDisplayName = "TestServiceDisplayName";
            _viewModel.ServiceDescription = "Desc";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.StartupDirectory = @"C:\app";
            _viewModel.Parameters = "--flag";
            _viewModel.CpuAffinity = "0x1";
            _viewModel.StdoutPath = @"C:\logs\out.log";
            _viewModel.StderrPath = @"C:\logs\err.log";
            _viewModel.EnableSizeRotation = true;
            _viewModel.RotationSize = "12345";
            _viewModel.UseLocalTimeForRotation = true;
            _viewModel.EnableHealthMonitoring = true;
            _viewModel.HeartbeatInterval = "60";
            _viewModel.MaxFailedChecks = "7";
            _viewModel.MaxRestartAttempts = "3";
            _viewModel.HeartbeatUrl = "https://example.com/heartbeat";
            _viewModel.HeartbeatUrlTimeoutSeconds = "10";
            _viewModel.EnableHeartbeatUrlFlags = true;
            _viewModel.SelectedStartupType = ServiceStartType.Manual;
            _viewModel.SelectedProcessPriority = ProcessPriority.High;
            _viewModel.SelectedRecoveryAction = RecoveryAction.RestartService;
            _viewModel.EnvironmentVariables = "var1=val1;var2=val2";
            _viewModel.ServiceDependencies = "MongoDB";
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = @".\username";
            _viewModel.Password = "password";
            _viewModel.ConfirmPassword = "password";

            _viewModel.PreLaunchExecutablePath = @"C:\pre-launch\pre-launch.exe";
            _viewModel.PreLaunchStartupDirectory = @"C:\pre-launch";
            _viewModel.PreLaunchParameters = "--pre-param val1";
            _viewModel.PreLaunchEnvironmentVariables = "pvar1=pval1;";
            _viewModel.PreLaunchStdoutPath = @"C:\logs\pre-launch-stdout.log";
            _viewModel.PreLaunchStderrPath = @"C:\logs\pre-launch-stderr.log";
            _viewModel.PreLaunchTimeoutSeconds = "40";
            _viewModel.PreLaunchRetryAttempts = "4";
            _viewModel.PreLaunchIgnoreFailure = true;

            _viewModel.FailureProgramExecutablePath = @"C:\failureProgram\failureProgram.exe";
            _viewModel.FailureProgramStartupDirectory = @"C:\failureProgramDir";
            _viewModel.FailureProgramParameters = "--failureProgramParam1 val1";

            _viewModel.PostLaunchExecutablePath = @"C:\post-launch\post-launch.exe";
            _viewModel.PostLaunchStartupDirectory = @"C:\post-launch";
            _viewModel.PostLaunchParameters = "--post-param val1";
            _viewModel.MaxRotations = "5";
            _viewModel.EnableDateRotation = true;
            _viewModel.SelectedDateRotationType = DateRotationType.Weekly;

            _viewModel.StartTimeout = "11";
            _viewModel.StopTimeout = "6";

            _viewModel.PreStopExecutablePath = @"C:\pre-stop\pre-stop.exe";
            _viewModel.PreStopStartupDirectory = @"C:\pre-stop";
            _viewModel.PreStopParameters = "--pre-stop-args";
            _viewModel.PreStopTimeoutSeconds = "15";
            _viewModel.PreStopLogAsError = true;

            _viewModel.PostStopExecutablePath = @"C:\post-stop\post-stop.exe";
            _viewModel.PostStopStartupDirectory = @"C:\post-stop";
            _viewModel.PostStopParameters = "--post-stop-args";

            _viewModel.EnableConsoleUI = true;
            _viewModel.EnableDebugLogs = true;
            _viewModel.RecoveryOnCleanExit = true;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            Assert.True(wasBusyDuringExecution, "IsBusy should be true while InstallServiceAsync is running.");
            Assert.False(_viewModel.IsBusy, "IsBusy should be reset to false after execution completes.");

            Assert.NotNull(capturedDto);
            Assert.Equal("TestService", capturedDto.Name);
            Assert.Equal("TestServiceDisplayName", capturedDto.DisplayName);
            Assert.Equal("Desc", capturedDto.Description);
            Assert.Equal(@"C:\app\test.exe", capturedDto.ExecutablePath);
            Assert.Equal(@"C:\app", capturedDto.StartupDirectory);
            Assert.Equal("--flag", capturedDto.Parameters);
            Assert.Equal((int)ServiceStartType.Manual, capturedDto.StartupType);
            Assert.Equal((int)ProcessPriority.High, capturedDto.Priority);
            Assert.Equal("0x1", capturedDto.CpuAffinity);
            Assert.Equal(@"C:\logs\out.log", capturedDto.StdoutPath);
            Assert.Equal(@"C:\logs\err.log", capturedDto.StderrPath);
            Assert.True(capturedDto.EnableSizeRotation);
            Assert.Equal(12345, capturedDto.RotationSize);
            Assert.True(capturedDto.EnableDateRotation);
            Assert.Equal((int)DateRotationType.Weekly, capturedDto.DateRotationType);
            Assert.Equal(5, capturedDto.MaxRotations);
            Assert.True(capturedDto.UseLocalTimeForRotation);
            Assert.True(capturedDto.EnableHealthMonitoring);
            Assert.Equal(60, capturedDto.HeartbeatInterval);
            Assert.Equal(7, capturedDto.MaxFailedChecks);
            Assert.Equal((int)RecoveryAction.RestartService, capturedDto.RecoveryAction);
            Assert.Equal(3, capturedDto.MaxRestartAttempts);
            Assert.Equal("https://example.com/heartbeat", capturedDto.HeartbeatUrl);
            Assert.Equal(10, capturedDto.HeartbeatUrlTimeoutSeconds);
            Assert.True(capturedDto.EnableHeartbeatUrlFlags);
            Assert.Equal(@"C:\failureProgram\failureProgram.exe", capturedDto.FailureProgramPath);
            Assert.Equal(@"C:\failureProgramDir", capturedDto.FailureProgramStartupDirectory);
            Assert.Equal("--failureProgramParam1 val1", capturedDto.FailureProgramParameters);
            Assert.Equal("var1=val1;var2=val2", capturedDto.EnvironmentVariables);
            Assert.Equal("MongoDB", capturedDto.ServiceDependencies);
            Assert.False(capturedRunAsLocalSystem);
            Assert.Equal(@".\username", capturedDto.UserAccount);
            Assert.Equal("password", capturedDto.Password);
            Assert.Equal("password", capturedConfirmPassword);
            Assert.Equal(@"C:\pre-launch\pre-launch.exe", capturedDto.PreLaunchExecutablePath);
            Assert.Equal(@"C:\pre-launch", capturedDto.PreLaunchStartupDirectory);
            Assert.Equal("--pre-param val1", capturedDto.PreLaunchParameters);
            Assert.Equal("pvar1=pval1;", capturedDto.PreLaunchEnvironmentVariables);
            Assert.Equal(@"C:\logs\pre-launch-stdout.log", capturedDto.PreLaunchStdoutPath);
            Assert.Equal(@"C:\logs\pre-launch-stderr.log", capturedDto.PreLaunchStderrPath);
            Assert.Equal(40, capturedDto.PreLaunchTimeoutSeconds);
            Assert.Equal(4, capturedDto.PreLaunchRetryAttempts);
            Assert.True(capturedDto.PreLaunchIgnoreFailure);
            Assert.Equal(@"C:\post-launch\post-launch.exe", capturedDto.PostLaunchExecutablePath);
            Assert.Equal(@"C:\post-launch", capturedDto.PostLaunchStartupDirectory);
            Assert.Equal("--post-param val1", capturedDto.PostLaunchParameters);
            Assert.Equal(11, capturedDto.StartTimeout);
            Assert.Equal(6, capturedDto.StopTimeout);
            Assert.Equal(@"C:\pre-stop\pre-stop.exe", capturedDto.PreStopExecutablePath);
            Assert.Equal(@"C:\pre-stop", capturedDto.PreStopStartupDirectory);
            Assert.Equal("--pre-stop-args", capturedDto.PreStopParameters);
            Assert.Equal(15, capturedDto.PreStopTimeoutSeconds);
            Assert.True(capturedDto.PreStopLogAsError);
            Assert.Equal(@"C:\post-stop\post-stop.exe", capturedDto.PostStopExecutablePath);
            Assert.Equal(@"C:\post-stop", capturedDto.PostStopStartupDirectory);
            Assert.Equal("--post-stop-args", capturedDto.PostStopParameters);
            Assert.True(capturedDto.EnableConsoleUI);
            Assert.True(capturedDto.EnableDebugLogs);
            Assert.True(capturedDto.RecoveryOnCleanExit);

            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(true, "")]
        [InlineData(false, "password")]
        public async Task InstallCommand_ClearsConfirmPassword_OnlyOnSuccess(bool installSucceeds, string expectedConfirmPassword)
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(installSucceeds);

            _viewModel.ServiceName = "TestService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.Password = "password";
            _viewModel.ConfirmPassword = "password";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            Assert.Equal(expectedConfirmPassword, _viewModel.ConfirmPassword);
        }

        [Theory]
        [InlineData(@".\username")]
        [InlineData(@"CONTOSO\jdoe")]
        [InlineData("  jdoe@contoso.com  ")]
        public async Task InstallCommand_PasswordAccountWithEmptyConfirmPassword_PromptsAndInstallsWithTheConfirmedPassword(string userAccount)
        {
            // Arrange
            ServiceDto? capturedDto = null;
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((dto, confirmPassword, _, _) =>
                {
                    capturedDto = dto;
                    capturedConfirmPassword = confirmPassword;
                })
                .ReturnsAsync(false);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync("entered-password");

            _viewModel.ServiceName = "TestService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = userAccount;
            _viewModel.Password = "restored-password";
            _viewModel.ConfirmPassword = string.Empty;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(userAccount.Trim()), Times.Once);
            Assert.NotNull(capturedDto);
            Assert.Equal("entered-password", capturedDto.Password);
            Assert.Equal("entered-password", capturedConfirmPassword);
            Assert.Equal("entered-password", _viewModel.Password);
            Assert.Equal("entered-password", _viewModel.ConfirmPassword);
            Assert.False(_viewModel.IsBusy);
        }

        [Fact]
        public async Task InstallCommand_PasswordPromptCanceled_DoesNotInstallAndKeepsTheForm()
        {
            // Arrange
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);

            _viewModel.ServiceName = "TestService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = @".\username";
            _viewModel.Password = "restored-password";
            _viewModel.ConfirmPassword = string.Empty;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\username"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Equal("restored-password", _viewModel.Password);
            Assert.Equal(string.Empty, _viewModel.ConfirmPassword);
            Assert.False(_viewModel.IsBusy);
        }

        [Theory]
        [InlineData(true, @".\username", "password", "")]
        [InlineData(false, "", "password", "")]
        [InlineData(false, "LocalSystem", "password", "")]
        [InlineData(false, @"NT AUTHORITY\LocalService", "password", "")]
        [InlineData(false, @"NT AUTHORITY\NetworkService", "password", "")]
        [InlineData(false, @"NT SERVICE\MyService", "password", "")]
        [InlineData(false, @"IIS APPPOOL\DefaultAppPool", "password", "")]
        [InlineData(false, @"CONTOSO\gmsa-web$", "password", "")]
        [InlineData(false, @".\username", "", "")]
        [InlineData(false, @".\username", "password", "mistyped")]
        [InlineData(false, @".\username", "password", "password")]
        public async Task InstallCommand_PasswordPromptNotRequired_InstallsWithoutPrompting(bool runAsLocalSystem, string userAccount, string password, string confirmPassword)
        {
            // Arrange
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((_, confirm, _, _) => capturedConfirmPassword = confirm)
                .ReturnsAsync(false);

            _viewModel.ServiceName = "TestService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.RunAsLocalSystem = runAsLocalSystem;
            _viewModel.UserAccount = userAccount;
            _viewModel.Password = password;
            _viewModel.ConfirmPassword = confirmPassword;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(confirmPassword, capturedConfirmPassword);
        }

        [Theory]
        [InlineData(@".\Administrator")]
        [InlineData(@"WS01\Administrator")]
        [InlineData(@".\ADMINISTRATOR")]
        public async Task InstallCommand_EditedServiceRunAsCurrentUserUnchanged_KeepsTheStoredPasswordWithoutPrompting(string userAccount)
        {
            // Arrange
            ServiceDto? capturedDto = null;
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((dto, confirmPassword, _, _) =>
                {
                    capturedDto = dto;
                    capturedConfirmPassword = confirmPassword;
                })
                .ReturnsAsync(false);
            _currentUserService.Setup(c => c.IsCurrentUser(userAccount)).Returns(true);
            await LoadUserAccountServiceAsync(userAccount);
            _viewModel.ServiceDescription = "Edited description";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            _currentUserService.Verify(c => c.IsCurrentUser(userAccount), Times.Once);
            Assert.NotNull(capturedDto);
            Assert.Equal(userAccount, capturedDto.UserAccount);
            Assert.Equal("stored-password", capturedDto.Password);
            Assert.Equal("stored-password", capturedConfirmPassword);
            Assert.False(_viewModel.IsBusy);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceUserAccountChanged_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.UserAccount = @".\Operator";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Operator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceNotRunAsCurrentUser_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(false);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Operator");

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _currentUserService.Verify(c => c.IsCurrentUser(@".\Operator"), Times.Once);
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Operator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallCommand_EditedServicePasswordChanged_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.Password = "new-password";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceConfirmPasswordEntered_KeepsThePasswordMatchCheck()
        {
            // Arrange
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((_, confirm, _, _) => capturedConfirmPassword = confirm)
                .ReturnsAsync(false);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.ConfirmPassword = "mistyped";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            Assert.Equal("mistyped", capturedConfirmPassword);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceRenamed_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.ServiceName = "NewService";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceClearedAndRetyped_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            _messageBoxService.Setup(m => m.ShowConfirmAsync(Strings.Confirm_ClearAll, UiAppConfig.Caption)).ReturnsAsync(true);
            await LoadUserAccountServiceAsync(@".\Administrator");
            await _viewModel.ClearFormCommand.ExecuteAsync(null);
            _viewModel.ServiceName = "EditedService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = @".\Administrator";
            _viewModel.Password = "stored-password";

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceSwitchedToLocalSystem_DoesNotReuseTheStoredPasswordAsConfirmation()
        {
            // Arrange
            string? capturedConfirmPassword = "not-called";
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((_, confirmPassword, _, _) => capturedConfirmPassword = confirmPassword)
                .ReturnsAsync(false);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.RunAsLocalSystem = true;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            Assert.Equal(string.Empty, capturedConfirmPassword);
        }

        [Fact]
        public async Task InstallCommand_ImportedConfigurationRunAsCurrentUser_PromptsForThePassword()
        {
            // Arrange
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.BindServiceDtoToModel(CreateUserAccountServiceDto(@".\Administrator"));

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("NewService", @".\Administrator")]
        [InlineData(" NewService ", @" .\Administrator ")]
        public async Task InstallCommand_InstalledServiceUnchanged_KeepsTheInstalledPasswordWithoutPrompting(string serviceName, string userAccount)
        {
            // Arrange
            ServiceDto? capturedDto = null;
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((dto, confirmPassword, _, _) =>
                {
                    capturedDto = dto;
                    capturedConfirmPassword = confirmPassword;
                })
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(@".\Administrator")).Returns(true);
            FillNewUserAccountService(userAccount);
            _viewModel.ServiceName = serviceName;
            await _viewModel.InstallCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, _viewModel.ConfirmPassword);
            capturedDto = null;
            capturedConfirmPassword = null;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
            Assert.NotNull(capturedDto);
            Assert.Equal(@".\Administrator", capturedDto.UserAccount);
            Assert.Equal("installed-password", capturedDto.Password);
            Assert.Equal("installed-password", capturedConfirmPassword);
            Assert.Equal(string.Empty, _viewModel.ConfirmPassword);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceReinstalledWithNewPassword_KeepsTheNewPasswordWithoutPrompting()
        {
            // Arrange
            ServiceDto? capturedDto = null;
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((dto, confirmPassword, _, _) =>
                {
                    capturedDto = dto;
                    capturedConfirmPassword = confirmPassword;
                })
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.Password = "new-password";
            _viewModel.ConfirmPassword = "new-password";
            await _viewModel.InstallCommand.ExecuteAsync(null);
            capturedDto = null;
            capturedConfirmPassword = null;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            Assert.NotNull(capturedDto);
            Assert.Equal("new-password", capturedDto.Password);
            Assert.Equal("new-password", capturedConfirmPassword);
        }

        [Theory]
        [InlineData("RenamedService", @".\Administrator", "installed-password")]
        [InlineData("NewService", @".\Operator", "installed-password")]
        [InlineData("NewService", @".\Administrator", "changed-password")]
        public async Task InstallCommand_InstalledServiceLogOnChanged_PromptsForThePassword(string serviceName, string userAccount, string password)
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            FillNewUserAccountService(@".\Administrator");
            await _viewModel.InstallCommand.ExecuteAsync(null);
            _viewModel.ServiceName = serviceName;
            _viewModel.UserAccount = userAccount;
            _viewModel.Password = password;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(userAccount), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task InstallCommand_InstalledServiceNotRunAsCurrentUser_PromptsForThePassword()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(false);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            FillNewUserAccountService(@".\Operator");
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _currentUserService.Verify(c => c.IsCurrentUser(@".\Operator"), Times.Once);
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Operator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task InstallCommand_PasswordChangedWhileInstalling_PromptsForThePassword()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback(() => _viewModel.Password = "typed-while-installing")
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            FillNewUserAccountService(@".\Administrator");
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task InstallCommand_NewServiceInstallFailed_PromptsForThePasswordOnRetry()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            FillNewUserAccountService(@".\Administrator");
            await _viewModel.InstallCommand.ExecuteAsync(null);
            _viewModel.ConfirmPassword = string.Empty;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceInstallFailed_StillKeepsTheLoadedPassword()
        {
            // Arrange
            string? capturedConfirmPassword = null;
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, string?, bool, CancellationToken>((_, confirm, _, _) => capturedConfirmPassword = confirm)
                .ReturnsAsync(false);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.Password = "new-password";
            _viewModel.ConfirmPassword = "new-password";
            await _viewModel.InstallCommand.ExecuteAsync(null);
            _viewModel.Password = "stored-password";
            _viewModel.ConfirmPassword = string.Empty;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(It.IsAny<string>()), Times.Never);
            Assert.Equal("stored-password", capturedConfirmPassword);
        }

        [Fact]
        public async Task InstallCommand_EditedServiceInstalledAsLocalSystem_PromptsWhenSwitchedBackToTheUserAccount()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _currentUserService.Setup(c => c.IsCurrentUser(It.IsAny<string?>())).Returns(true);
            _passwordPromptService
                .Setup(p => p.PromptForPasswordAsync(It.IsAny<string>()))
                .ReturnsAsync((string?)null);
            await LoadUserAccountServiceAsync(@".\Administrator");
            _viewModel.RunAsLocalSystem = true;
            await _viewModel.InstallCommand.ExecuteAsync(null);
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = @".\Administrator";
            _viewModel.Password = "stored-password";
            _viewModel.ConfirmPassword = string.Empty;

            // Act
            await _viewModel.InstallCommand.ExecuteAsync(null);

            // Assert
            _passwordPromptService.Verify(p => p.PromptForPasswordAsync(@".\Administrator"), Times.Once);
            _serviceCommandsMock.Verify(s => s.InstallServiceAsync(It.IsAny<ServiceDto>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        /// <summary>
        /// Fills the form with a new service that logs on as <paramref name="userAccount"/> and a confirmed password.
        /// </summary>
        /// <param name="userAccount">The user account the new service logs on as.</param>
        private void FillNewUserAccountService(string userAccount)
        {
            _viewModel.ServiceName = "NewService";
            _viewModel.ExecutablePath = @"C:\app\test.exe";
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = userAccount;
            _viewModel.Password = "installed-password";
            _viewModel.ConfirmPassword = "installed-password";
        }

        /// <summary>
        /// Builds the stored configuration of a service that logs on as <paramref name="userAccount"/> with a stored password.
        /// </summary>
        private static ServiceDto CreateUserAccountServiceDto(string userAccount) => new ServiceDto
        {
            Name = "EditedService",
            ExecutablePath = @"C:\app\test.exe",
            RunAsLocalSystem = false,
            UserAccount = userAccount,
            Password = "stored-password",
        };

        /// <summary>
        /// Loads a service that logs on as <paramref name="userAccount"/> for editing, the way the Manager's Edit action does.
        /// </summary>
        private async Task LoadUserAccountServiceAsync(string userAccount)
        {
            _serviceRepository
                .Setup(r => r.GetByNameAsync("EditedService", true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateUserAccountServiceDto(userAccount));
            await _viewModel.LoadServiceConfigurationAsync("EditedService", TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task StartCommand_ServiceCommandThrows_ResetsIsBusyAndPropagates()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(s => s.StartServiceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("SCM unavailable"));

            _viewModel.ServiceName = "MyService";

            // Act
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _viewModel.StartCommand.ExecuteAsync(null));

            // Assert
            Assert.Equal("SCM unavailable", ex.Message);
            Assert.False(_viewModel.IsBusy, "IsBusy must be reset by RunBusyAsync's finally block.");
            Assert.True(_viewModel.StartCommand.CanExecute(null));
        }

        [Fact]
        public async Task StartCommand_Calls_StartService()
        {
            // Arrange
            _viewModel.ServiceName = "MyService";

            // Act
            await _viewModel.StartCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(s => s.StartServiceAsync("MyService", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task StopCommand_Calls_StopService()
        {
            // Arrange
            _viewModel.ServiceName = "MyService";

            // Act
            await _viewModel.StopCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(s => s.StopServiceAsync("MyService", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RestartCommand_Calls_RestartService()
        {
            // Arrange
            _viewModel.ServiceName = "MyService";

            // Act
            await _viewModel.RestartCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(s => s.RestartServiceAsync("MyService", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task UninstallCommand_Calls_UninstallService()
        {
            // Arrange
            _viewModel.ServiceName = "MyService";

            // Act
            await _viewModel.UninstallCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(s => s.UninstallServiceAsync("MyService", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ManagerCommand_Calls_OpenManager()
        {
            // Arrange & Act
            await _viewModel.ManagerCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(s => s.OpenManagerAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Browse Method Tests

        [Theory]
        [InlineData(nameof(MainViewModel.BrowseExecutablePathCommand), nameof(MainViewModel.ExecutablePath), "C:\\App\\proc.exe", false)]
        [InlineData(nameof(MainViewModel.BrowseStartupDirectoryCommand), nameof(MainViewModel.StartupDirectory), "C:\\AppDir", true)]
        [InlineData(nameof(MainViewModel.BrowseFailureProgramExecutablePathCommand), nameof(MainViewModel.FailureProgramExecutablePath), "C:\\App\\fail.exe", false)]
        [InlineData(nameof(MainViewModel.BrowseFailureProgramStartupDirectoryCommand), nameof(MainViewModel.FailureProgramStartupDirectory), "C:\\FailDir", true)]
        [InlineData(nameof(MainViewModel.BrowsePreLaunchExecutablePathCommand), nameof(MainViewModel.PreLaunchExecutablePath), "C:\\App\\pre.exe", false)]
        [InlineData(nameof(MainViewModel.BrowsePreLaunchStartupDirectoryCommand), nameof(MainViewModel.PreLaunchStartupDirectory), "C:\\PreDir", true)]
        [InlineData(nameof(MainViewModel.BrowsePostLaunchExecutablePathCommand), nameof(MainViewModel.PostLaunchExecutablePath), "C:\\App\\post.exe", false)]
        [InlineData(nameof(MainViewModel.BrowsePostLaunchStartupDirectoryCommand), nameof(MainViewModel.PostLaunchStartupDirectory), "C:\\PostDir", true)]
        [InlineData(nameof(MainViewModel.BrowsePreStopExecutablePathCommand), nameof(MainViewModel.PreStopExecutablePath), "C:\\App\\prestop.exe", false)]
        [InlineData(nameof(MainViewModel.BrowsePreStopStartupDirectoryCommand), nameof(MainViewModel.PreStopStartupDirectory), "C:\\PreStopDir", true)]
        [InlineData(nameof(MainViewModel.BrowsePostStopExecutablePathCommand), nameof(MainViewModel.PostStopExecutablePath), "C:\\App\\poststop.exe", false)]
        [InlineData(nameof(MainViewModel.BrowsePostStopStartupDirectoryCommand), nameof(MainViewModel.PostStopStartupDirectory), "C:\\PostStopDir", true)]
        public void BrowseExecutableAndFolderCommands_Set_CorrectPaths_When_Selected(string commandName, string propertyName, string samplePath, bool isFolder)
        {
            // Arrange
            if (isFolder)
                _dialogServiceMock.Setup(d => d.OpenFolder(It.IsAny<string?>())).Returns(samplePath);
            else
                _dialogServiceMock.Setup(d => d.OpenExecutable(It.IsAny<string?>())).Returns(samplePath);

            var command = (ICommand)typeof(MainViewModel).GetProperty(commandName)!.GetValue(_viewModel)!;
            var property = typeof(MainViewModel).GetProperty(propertyName)!;

            // Act
            command.Execute(null);

            // Assert
            Assert.Equal(samplePath, property.GetValue(_viewModel));
        }

        [Theory]
        [InlineData(nameof(MainViewModel.BrowseStdoutPathCommand), nameof(MainViewModel.StdoutPath), false)]
        [InlineData(nameof(MainViewModel.BrowseStderrPathCommand), nameof(MainViewModel.StderrPath), true)]
        [InlineData(nameof(MainViewModel.BrowsePreLaunchStdoutPathCommand), nameof(MainViewModel.PreLaunchStdoutPath), false)]
        [InlineData(nameof(MainViewModel.BrowsePreLaunchStderrPathCommand), nameof(MainViewModel.PreLaunchStderrPath), true)]
        public void BrowseSaveFileCommands_Set_CorrectPaths_When_Selected(string commandName, string propertyName, bool isStderr)
        {
            // Arrange
            var samplePath = $"C:\\Logs\\{propertyName}.log";
            var expectedTitle = isStderr ? Strings.Dialog_SelectStderrFile : Strings.Dialog_SelectStdoutFile;

            // Only the expected title is set up: the loose mock answers null for any other title,
            // BrowseAndAssign then assigns nothing and the assertion below fails.
            _dialogServiceMock.Setup(d => d.SaveFile(expectedTitle)).Returns(samplePath);

            var command = (ICommand)typeof(MainViewModel).GetProperty(commandName)!.GetValue(_viewModel)!;
            var property = typeof(MainViewModel).GetProperty(propertyName)!;

            // Act
            command.Execute(null);

            // Assert
            Assert.Equal(samplePath, property.GetValue(_viewModel));
            _dialogServiceMock.Verify(d => d.SaveFile(expectedTitle), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void BrowseAndAssign_DoesNotOverwrite_ExistingPath_When_UserCancelsDialog(string? dialogResult)
        {
            // Arrange
            _viewModel.ExecutablePath = "C:\\Existing\\App.exe";
            _dialogServiceMock.Setup(d => d.OpenExecutable(It.IsAny<string?>())).Returns(dialogResult);

            // Act
            _viewModel.BrowseExecutablePathCommand.Execute(null);

            // Assert
            Assert.Equal("C:\\Existing\\App.exe", _viewModel.ExecutablePath);
        }

        #endregion

        #region Form State Management & Clear Form Tests

        [Fact]
        public async Task ClearCommand_Resets_All_Fields_WhenUserConfirms()
        {
            // Arrange
            _viewModel.ServiceName = "TestService";
            _viewModel.ServiceDisplayName = "Display";
            _viewModel.ServiceDescription = "Desc";
            _viewModel.ExecutablePath = "test.exe";
            _viewModel.StartupDirectory = @"C:\App";
            _viewModel.Parameters = "--args";
            _viewModel.SelectedStartupType = ServiceStartType.Disabled;
            _viewModel.PreserveServiceState = !DefaultPreserveServiceState;
            _viewModel.SelectedPreservedStartupType = ServiceStartType.AutomaticDelayedStart;
            _viewModel.SelectedProcessPriority = ProcessPriority.RealTime;
            _viewModel.CpuAffinity = "0x1";
            _viewModel.EnableConsoleUI = !DefaultEnableConsoleUI;
            _viewModel.EnableSizeRotation = !DefaultEnableSizeRotation;
            _viewModel.RotationSize = "999";
            _viewModel.MaxRotations = "888";
            _viewModel.EnableDateRotation = !DefaultEnableDateRotation;
            _viewModel.SelectedDateRotationType = DateRotationType.Monthly;
            _viewModel.StdoutPath = "out.log";
            _viewModel.StderrPath = "err.log";
            _viewModel.EnableHealthMonitoring = !DefaultEnableHealthMonitoring;
            _viewModel.SelectedRecoveryAction = RecoveryAction.RestartComputer;
            _viewModel.RecoveryOnCleanExit = !DefaultRecoveryOnCleanExit;
            _viewModel.UseLocalTimeForRotation = !DefaultUseLocalTimeForRotation;
            _viewModel.HeartbeatInterval = "111";
            _viewModel.MaxFailedChecks = "222";
            _viewModel.MaxRestartAttempts = "333";
            _viewModel.HeartbeatUrl = "https://example.com/heartbeat";
            _viewModel.HeartbeatUrlTimeoutSeconds = "29";
            _viewModel.EnableHeartbeatUrlFlags = !DefaultEnableHeartbeatUrlFlags;
            _viewModel.FailureProgramExecutablePath = "fail.exe";
            _viewModel.FailureProgramStartupDirectory = "fail_dir";
            _viewModel.FailureProgramParameters = "fail_args";
            _viewModel.EnvironmentVariables = "V=1";
            _viewModel.ServiceDependencies = "DepX";
            _viewModel.RunAsLocalSystem = !DefaultRunAsLocalSystem;
            _viewModel.UserAccount = "User";
            _viewModel.Password = "Pass";
            _viewModel.ConfirmPassword = "Pass";
            _viewModel.PreLaunchExecutablePath = "pre.exe";
            _viewModel.PreLaunchStartupDirectory = "pre_dir";
            _viewModel.PreLaunchParameters = "pre_args";
            _viewModel.PreLaunchEnvironmentVariables = "PV=1";
            _viewModel.PreLaunchStdoutPath = "pre_out.log";
            _viewModel.PreLaunchStderrPath = "pre_err.log";
            _viewModel.PreLaunchTimeoutSeconds = "444";
            _viewModel.PreLaunchRetryAttempts = "555";
            _viewModel.PreLaunchIgnoreFailure = !DefaultPreLaunchIgnoreFailure;
            _viewModel.PostLaunchExecutablePath = "post.exe";
            _viewModel.PostLaunchStartupDirectory = "post_dir";
            _viewModel.PostLaunchParameters = "post_args";
            _viewModel.EnableDebugLogs = !DefaultEnableDebugLogs;
            _viewModel.StartTimeout = "666";
            _viewModel.StopTimeout = "777";
            _viewModel.PreStopExecutablePath = "pre_stop.exe";
            _viewModel.PreStopStartupDirectory = "pre_stop_dir";
            _viewModel.PreStopParameters = "pre_stop_args";
            _viewModel.PreStopTimeoutSeconds = "1515";
            _viewModel.PreStopLogAsError = !DefaultPreStopLogAsError;
            _viewModel.AllowOverriddenRuntimeVars = !DefaultAllowOverriddenRuntimeVars;
            _viewModel.PostStopExecutablePath = "post_stop.exe";
            _viewModel.PostStopStartupDirectory = "post_stop_dir";
            _viewModel.PostStopParameters = "post_stop_args";

            _messageBoxService.Setup(ds => ds.ShowConfirmAsync(Strings.Confirm_ClearAll, UiAppConfig.Caption)).ReturnsAsync(true);

            // Act
            await _viewModel.ClearFormCommand.ExecuteAsync(null);

            // Assert
            // Core Identification & Process Fields
            Assert.Equal(string.Empty, _viewModel.ServiceName);
            Assert.Equal(string.Empty, _viewModel.ServiceDisplayName);
            Assert.Equal(string.Empty, _viewModel.ServiceDescription);
            Assert.Equal(string.Empty, _viewModel.ExecutablePath);
            Assert.Equal(string.Empty, _viewModel.StartupDirectory);
            Assert.Equal(string.Empty, _viewModel.Parameters);
            Assert.Equal(DefaultStartupType, _viewModel.SelectedStartupType);
            Assert.Equal(DefaultPreserveServiceState, _viewModel.PreserveServiceState);
            Assert.Equal(DefaultPreservedStartupType, _viewModel.SelectedPreservedStartupType);
            Assert.Equal(DefaultProcessPriority, _viewModel.SelectedProcessPriority);
            Assert.Equal(string.Empty, _viewModel.CpuAffinity);
            Assert.Equal(DefaultEnableConsoleUI, _viewModel.EnableConsoleUI);

            // Rotation and Logs configuration
            Assert.Equal(DefaultEnableSizeRotation, _viewModel.EnableSizeRotation);
            Assert.Equal(DefaultRotationSizeMB.ToString(), _viewModel.RotationSize);
            Assert.Equal(DefaultMaxRotations.ToString(), _viewModel.MaxRotations);
            Assert.Equal(DefaultEnableDateRotation, _viewModel.EnableDateRotation);
            Assert.Equal(DefaultDateRotationType, _viewModel.SelectedDateRotationType);
            Assert.Equal(string.Empty, _viewModel.StdoutPath);
            Assert.Equal(string.Empty, _viewModel.StderrPath);
            Assert.Equal(DefaultUseLocalTimeForRotation, _viewModel.UseLocalTimeForRotation);

            // Health and Recovery
            Assert.Equal(DefaultEnableHealthMonitoring, _viewModel.EnableHealthMonitoring);
            Assert.Equal(DefaultRecoveryAction, _viewModel.SelectedRecoveryAction);
            Assert.Equal(DefaultRecoveryOnCleanExit, _viewModel.RecoveryOnCleanExit);
            Assert.Equal(DefaultHeartbeatInterval.ToString(), _viewModel.HeartbeatInterval);
            Assert.Equal(DefaultMaxFailedChecks.ToString(), _viewModel.MaxFailedChecks);
            Assert.Equal(DefaultMaxRestartAttempts.ToString(), _viewModel.MaxRestartAttempts);
            Assert.Equal(string.Empty, _viewModel.FailureProgramExecutablePath);
            Assert.Equal(string.Empty, _viewModel.FailureProgramStartupDirectory);
            Assert.Equal(string.Empty, _viewModel.FailureProgramParameters);
            Assert.Equal(string.Empty, _viewModel.HeartbeatUrl);
            Assert.Equal(DefaultHeartbeatUrlTimeoutSeconds.ToString(), _viewModel.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(DefaultEnableHeartbeatUrlFlags, _viewModel.EnableHeartbeatUrlFlags);

            // Environment & Dependencies
            Assert.Equal(string.Empty, _viewModel.EnvironmentVariables);
            Assert.Equal(string.Empty, _viewModel.ServiceDependencies);

            // Access Controls / Credentials
            Assert.Equal(DefaultRunAsLocalSystem, _viewModel.RunAsLocalSystem);
            Assert.Equal(string.Empty, _viewModel.UserAccount);
            Assert.Equal(string.Empty, _viewModel.Password);
            Assert.Equal(string.Empty, _viewModel.ConfirmPassword);

            // Pre-Launch Hooks
            Assert.Equal(string.Empty, _viewModel.PreLaunchExecutablePath);
            Assert.Equal(string.Empty, _viewModel.PreLaunchStartupDirectory);
            Assert.Equal(string.Empty, _viewModel.PreLaunchParameters);
            Assert.Equal(string.Empty, _viewModel.PreLaunchEnvironmentVariables);
            Assert.Equal(string.Empty, _viewModel.PreLaunchStdoutPath);
            Assert.Equal(string.Empty, _viewModel.PreLaunchStderrPath);
            Assert.Equal(DefaultPreLaunchTimeoutSeconds.ToString(), _viewModel.PreLaunchTimeoutSeconds);
            Assert.Equal(DefaultPreLaunchRetryAttempts.ToString(), _viewModel.PreLaunchRetryAttempts);
            Assert.Equal(DefaultPreLaunchIgnoreFailure, _viewModel.PreLaunchIgnoreFailure);

            // Post-Launch Hooks
            Assert.Equal(string.Empty, _viewModel.PostLaunchExecutablePath);
            Assert.Equal(string.Empty, _viewModel.PostLaunchStartupDirectory);
            Assert.Equal(string.Empty, _viewModel.PostLaunchParameters);

            // Global Logging & System Lifecycles Timeouts
            Assert.Equal(DefaultEnableDebugLogs, _viewModel.EnableDebugLogs);
            Assert.Equal(DefaultStartTimeout.ToString(), _viewModel.StartTimeout);
            Assert.Equal(DefaultStopTimeout.ToString(), _viewModel.StopTimeout);

            // Pre-Stop Hooks
            Assert.Equal(string.Empty, _viewModel.PreStopExecutablePath);
            Assert.Equal(string.Empty, _viewModel.PreStopStartupDirectory);
            Assert.Equal(string.Empty, _viewModel.PreStopParameters);
            Assert.Equal(DefaultPreStopTimeoutSeconds.ToString(), _viewModel.PreStopTimeoutSeconds);
            Assert.Equal(DefaultPreStopLogAsError, _viewModel.PreStopLogAsError);
            Assert.Equal(DefaultAllowOverriddenRuntimeVars, _viewModel.AllowOverriddenRuntimeVars);

            // Post-Stop Hooks
            Assert.Equal(string.Empty, _viewModel.PostStopExecutablePath);
            Assert.Equal(string.Empty, _viewModel.PostStopStartupDirectory);
            Assert.Equal(string.Empty, _viewModel.PostStopParameters);
        }

        [Fact]
        public async Task ClearCommand_DoesNotReset_WhenUserCancels()
        {
            // Arrange
            _viewModel.ServiceName = "TestService";
            _viewModel.ExecutablePath = "test.exe";
            _viewModel.EnableSizeRotation = true;
            _viewModel.RotationSize = "555";

            _messageBoxService.Setup(ds => ds.ShowConfirmAsync(Strings.Confirm_ClearAll, UiAppConfig.Caption)).ReturnsAsync(false);

            // Act
            await _viewModel.ClearFormCommand.ExecuteAsync(null);

            // Assert values remain unchanged
            Assert.Equal("TestService", _viewModel.ServiceName);
            Assert.Equal("test.exe", _viewModel.ExecutablePath);
            Assert.True(_viewModel.EnableSizeRotation);
            Assert.Equal("555", _viewModel.RotationSize);
        }

        #endregion

        #region Import/Export Configuration Tests

        [Fact]
        public async Task ExportXmlCommand_Calls_ExportXmlConfig_With_ConfirmPassword()
        {
            // Arrange
            _viewModel.ConfirmPassword = "SecretPassword123";

            // Act
            await _viewModel.ExportXmlCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(m => m.ExportXmlConfigAsync("SecretPassword123", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ExportJsonCommand_Calls_ExportJsonConfig_With_ConfirmPassword()
        {
            // Arrange
            _viewModel.ConfirmPassword = "SecretPassword123";

            // Act
            await _viewModel.ExportJsonCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(m => m.ExportJsonConfigAsync("SecretPassword123", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ImportXmlCommand_Calls_ImportXmlConfig()
        {
            // Arrange & Act
            await _viewModel.ImportXmlCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(m => m.ImportXmlConfigAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ImportJsonCommand_Calls_ImportJsonConfig()
        {
            // Arrange & Act
            await _viewModel.ImportJsonCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(m => m.ImportJsonConfigAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Help / Documentation / Updates / About Dialog Tests

        [Fact]
        public async Task OpenDocumentation_Calls_HelpService_With_Caption()
        {
            // Arrange & Act
            await _viewModel.OpenDocumentationCommand.ExecuteAsync(null);

            // Assert
            _helpService.Verify(h => h.OpenDocumentationAsync(UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task CheckUpdatesAsync_Calls_HelpService_With_Caption()
        {
            // Arrange & Act
            await _viewModel.CheckUpdatesCommand.ExecuteAsync(null);

            // Assert
            _helpService.Verify(h => h.CheckUpdatesAsync(UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task OpenAboutDialog_Calls_HelpService_With_FormattedText_And_Caption()
        {
            // Arrange & Act
            await _viewModel.OpenAboutDialogCommand.ExecuteAsync(null);

            // Assert
            _helpService.Verify(h => h.OpenAboutDialogAsync(
                It.Is<string>(text =>
                    text.Contains(Core.Config.AppConfig.Version) &&
                    text.Contains(DateTime.Now.Year.ToString())
                ),
                UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task OpenRuntimeVariablesLink_Calls_ServiceCommands_OpenRuntimeVariablesLinkAsync()
        {
            // Arrange
            _serviceCommandsMock
                .Setup(m => m.OpenRuntimeVariablesLinkAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            // Act
            await _viewModel.OpenRuntimeVariablesLinkCommand.ExecuteAsync(null);

            // Assert
            _serviceCommandsMock.Verify(
                m => m.OpenRuntimeVariablesLinkAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task ShowRecoveryActionHelpAsync_Calls_MessageBoxService()
        {
            // Arrange & Act
            await _viewModel.ShowRecoveryActionHelpCommand.ExecuteAsync(null);

            // Assert
            _messageBoxService.Verify(m => m.ShowInfoAsync(Strings.Info_RecoveryAction, UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region Preserve Service State Tests

        [Fact]
        public void Constructor_PreserveServiceStateIsOffAndThePreservedStartupTypeIsTheAutomaticDefault()
        {
            // Arrange - the view model built by the test constructor

            // Act
            var preserveServiceState = _viewModel.PreserveServiceState;
            var preservedStartupType = _viewModel.SelectedPreservedStartupType;

            // Assert - the preserved type is never the enum's zero value (Unknown), which the selector does not list
            Assert.Equal(DefaultPreserveServiceState, preserveServiceState);
            Assert.Equal(DefaultPreservedStartupType, preservedStartupType);
        }

        [Fact]
        public void PreservedStartupTypes_ListsOnlyTheTwoAutomaticStartupTypes()
        {
            // Arrange - the view model built by the test constructor

            // Act
            var items = _viewModel.PreservedStartupTypes;

            // Assert
            Assert.Equal(new[] { ServiceStartType.Automatic, ServiceStartType.AutomaticDelayedStart }, items.Select(i => i.Value).ToArray());
            Assert.Equal(new[] { Strings.StartupType_Automatic, Strings.StartupType_AutomaticDelayedStart }, items.Select(i => i.DisplayName).ToArray());
        }

        [Fact]
        public void PreserveServiceState_Changed_RaisesPropertyChangedForTheStartupTypeBindings()
        {
            // Arrange - the main Startup Type and the automatic-type selector are enabled from this property in the view
            var raised = new List<string?>();
            _viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            // Act
            _viewModel.PreserveServiceState = !DefaultPreserveServiceState;

            // Assert
            Assert.Equal(!DefaultPreserveServiceState, _viewModel.PreserveServiceState);
            Assert.Contains(nameof(MainViewModel.PreserveServiceState), raised);
        }

        [Fact]
        public async Task ShowPreserveServiceStateHelpCommand_ShowsTheInfoMessage()
        {
            // Arrange - the message box service mock built by the test constructor

            // Act
            await _viewModel.ShowPreserveServiceStateHelpCommand.ExecuteAsync(null);

            // Assert
            _messageBoxService.Verify(m => m.ShowInfoAsync(Strings.Info_PreserveServiceState, UiAppConfig.Caption), Times.Once);
            _messageBoxService.Verify(m => m.ShowInfoAsync(Strings.Info_RecoveryAction, It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public void BindServiceDtoToModel_PreserveServiceStateOn_BindsTheOptionAndThePreservedStartupType()
        {
            // Arrange
            var dto = new ServiceDto
            {
                Name = "PreservedService",
                ExecutablePath = "C:\\proc.exe",
                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                PreserveServiceState = true,
                PreservedStartupType = (int)ServiceStartType.AutomaticDelayedStart,
            };

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert
            Assert.True(_viewModel.PreserveServiceState);
            Assert.Equal(ServiceStartType.AutomaticDelayedStart, _viewModel.SelectedPreservedStartupType);
        }

        [Fact]
        public void BindServiceDtoToModel_PreserveServiceStateOnWithAManualPreservedType_BindsTheAutomaticDefault()
        {
            // Arrange - a file or record carrying Manual as the preserved type is normalized like every other load
            var dto = new ServiceDto
            {
                Name = "PreservedManualService",
                ExecutablePath = "C:\\proc.exe",
                PreserveServiceState = true,
                PreservedStartupType = (int)ServiceStartType.Manual,
            };
            _viewModel.SelectedPreservedStartupType = ServiceStartType.AutomaticDelayedStart;

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert
            Assert.True(_viewModel.PreserveServiceState);
            Assert.Equal(ServiceStartType.Automatic, _viewModel.SelectedPreservedStartupType);
        }

        [Fact]
        public void ModelToServiceDto_PreserveServiceStateOn_MapsTheOptionAndStoresThePreservedTypeAsTheStartupType()
        {
            // Arrange - the main Startup Type is disabled in the view while the option is on, so its value is not used
            _viewModel.SelectedStartupType = ServiceStartType.Manual;
            _viewModel.PreserveServiceState = true;
            _viewModel.SelectedPreservedStartupType = ServiceStartType.AutomaticDelayedStart;

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.True(dto.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, dto.PreservedStartupType);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, dto.StartupType);
        }

        [Fact]
        public void ModelToServiceDto_PreserveServiceStateOff_KeepsTheSelectedStartupType()
        {
            // Arrange
            _viewModel.SelectedStartupType = ServiceStartType.Manual;
            _viewModel.PreserveServiceState = false;
            _viewModel.SelectedPreservedStartupType = ServiceStartType.AutomaticDelayedStart;

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.False(dto.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, dto.PreservedStartupType);
            Assert.Equal((int)ServiceStartType.Manual, dto.StartupType);
        }

        #endregion

        #region Service Configuration Repository & Lifecycles Tests

        [Fact]
        public async Task LoadServiceConfiguration_ValidName_Binds_TargetConfigurationDtoToModel()
        {
            // Arrange
            var sampleDto = new ServiceDto
            {
                Name = "PolledService",
                DisplayName = "Polled Service Display",
                ExecutablePath = "C:\\Polled\\Service.exe",
                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                Priority = (int)ProcessPriority.BelowNormal
            };

            _serviceRepository.Setup(r => r.GetByNameAsync("PolledService", true, It.IsAny<CancellationToken>())).ReturnsAsync(sampleDto);

            // Act
            await _viewModel.LoadServiceConfigurationAsync("PolledService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal("PolledService", _viewModel.ServiceName);
            Assert.Equal("Polled Service Display", _viewModel.ServiceDisplayName);
            Assert.Equal("C:\\Polled\\Service.exe", _viewModel.ExecutablePath);
            Assert.Equal(ServiceStartType.AutomaticDelayedStart, _viewModel.SelectedStartupType);
            Assert.Equal(ProcessPriority.BelowNormal, _viewModel.SelectedProcessPriority);
            _serviceRepository.Verify(r => r.GetByNameAsync("PolledService", true, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task LoadServiceConfiguration_ServiceNotFound_ExitsWithErrorMessage()
        {
            // Arrange
            _viewModel.ServiceName = "KeepThisName";
            _serviceRepository.Setup(r => r.GetByNameAsync("MissingService", true, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto?)null);

            // Act
            await _viewModel.LoadServiceConfigurationAsync("MissingService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal("KeepThisName", _viewModel.ServiceName);
            _messageBoxService.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_ServiceNotFound, UiAppConfig.Caption), Times.Once);
        }

        [Fact]
        public async Task LoadServiceConfiguration_ExceptionBranch_DisplaysErrorMessageBox()
        {
            // Arrange
            _serviceRepository.Setup(r => r.GetByNameAsync("ErrorService", true, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("DB Corrupt"));

            // Act
            await _viewModel.LoadServiceConfigurationAsync("ErrorService", TestContext.Current.CancellationToken);

            // Assert
            _messageBoxService.Verify(m => m.ShowErrorAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption), Times.Once);
        }

        #endregion

        #region DTO Binding and Conversion Mapping Tests

        [Fact]
        public void BindServiceDtoToModel_Populates_All_Properties_Correctly()
        {
            // Arrange
            var dto = new ServiceDto
            {
                Name = "DtoService",
                DisplayName = "Dto Display",
                Description = "Dto Desc",
                ExecutablePath = "C:\\proc.exe",
                StartupDirectory = "C:\\Start",
                Parameters = "--args",
                StartupType = (int)ServiceStartType.Disabled,
                Priority = (int)ProcessPriority.RealTime,
                CpuAffinity = "0x1",
                EnableConsoleUI = true,
                StdoutPath = "out.log",
                StderrPath = "err.log",
                EnableSizeRotation = true,
                RotationSize = 50,
                EnableDateRotation = true,
                DateRotationType = (int)DateRotationType.Monthly,
                MaxRotations = 10,
                UseLocalTimeForRotation = true,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 37,
                MaxFailedChecks = 4,
                RecoveryAction = (int)RecoveryAction.RestartProcess,
                RecoveryOnCleanExit = true,
                MaxRestartAttempts = 5,
                HeartbeatUrl = "https://example.com/heartbeat",
                HeartbeatUrlTimeoutSeconds = 12,
                EnableHeartbeatUrlFlags = true,
                FailureProgramPath = "fail.exe",
                FailureProgramStartupDirectory = "fail_dir",
                FailureProgramParameters = "--fail-args",
                EnvironmentVariables = "A=1;b=2",
                ServiceDependencies = "ServiceA;ServiceB",
                RunAsLocalSystem = false,
                UserAccount = "Admin",
                Password = "ProtectedPassword",
                PreLaunchExecutablePath = "pre.exe",
                PreLaunchStartupDirectory = "pre_dir",
                PreLaunchParameters = "--pre-args",
                PreLaunchEnvironmentVariables = "X=9;Y=10",
                PreLaunchStdoutPath = "pre_out.log",
                PreLaunchStderrPath = "pre_err.log",
                PreLaunchTimeoutSeconds = 15,
                PreLaunchRetryAttempts = 2,
                PreLaunchIgnoreFailure = true,
                PostLaunchExecutablePath = "post.exe",
                PostLaunchStartupDirectory = "post_dir",
                PostLaunchParameters = "--post-args",
                EnableDebugLogs = true,
                StartTimeout = 45,
                StopTimeout = 25,
                PreStopExecutablePath = "pre_stop.exe",
                PreStopStartupDirectory = "pre_stop_dir",
                PreStopParameters = "--pre-stop-args",
                PreStopTimeoutSeconds = 20,
                PreStopLogAsError = true,
                PostStopExecutablePath = "post_stop.exe",
                PostStopStartupDirectory = "post_stop_dir",
                PostStopParameters = "--post-stop-args"
            };

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert
            Assert.Equal(dto.Name, _viewModel.ServiceName);
            Assert.Equal(dto.DisplayName, _viewModel.ServiceDisplayName);
            Assert.Equal(dto.Description, _viewModel.ServiceDescription);
            Assert.Equal(dto.ExecutablePath, _viewModel.ExecutablePath);
            Assert.Equal(dto.StartupDirectory, _viewModel.StartupDirectory);
            Assert.Equal(dto.Parameters, _viewModel.Parameters);
            Assert.Equal(ServiceStartType.Disabled, _viewModel.SelectedStartupType);
            Assert.Equal(ProcessPriority.RealTime, _viewModel.SelectedProcessPriority);
            Assert.Equal(dto.CpuAffinity, _viewModel.CpuAffinity);
            Assert.True(_viewModel.EnableConsoleUI);
            Assert.Equal(dto.StdoutPath, _viewModel.StdoutPath);
            Assert.Equal(dto.StderrPath, _viewModel.StderrPath);
            Assert.True(_viewModel.EnableSizeRotation);
            Assert.Equal("50", _viewModel.RotationSize);
            Assert.True(_viewModel.EnableDateRotation);
            Assert.Equal(DateRotationType.Monthly, _viewModel.SelectedDateRotationType);
            Assert.Equal("10", _viewModel.MaxRotations);
            Assert.True(_viewModel.UseLocalTimeForRotation);
            Assert.True(_viewModel.EnableHealthMonitoring);
            Assert.Equal("37", _viewModel.HeartbeatInterval);
            Assert.Equal("4", _viewModel.MaxFailedChecks);
            Assert.Equal(RecoveryAction.RestartProcess, _viewModel.SelectedRecoveryAction);
            Assert.True(_viewModel.RecoveryOnCleanExit);
            Assert.Equal("5", _viewModel.MaxRestartAttempts);
            Assert.Equal(dto.HeartbeatUrl, _viewModel.HeartbeatUrl);
            Assert.Equal("12", _viewModel.HeartbeatUrlTimeoutSeconds);
            Assert.True(_viewModel.EnableHeartbeatUrlFlags);
            Assert.Equal(dto.FailureProgramPath, _viewModel.FailureProgramExecutablePath);
            Assert.Equal(dto.FailureProgramStartupDirectory, _viewModel.FailureProgramStartupDirectory);
            Assert.Equal(dto.FailureProgramParameters, _viewModel.FailureProgramParameters);
            Assert.Equal(dto.UserAccount, _viewModel.UserAccount);
            Assert.Equal(dto.Password, _viewModel.Password);
            Assert.Equal(string.Empty, _viewModel.ConfirmPassword); // Purposely wiped for safety checks
            Assert.Equal(dto.PreLaunchExecutablePath, _viewModel.PreLaunchExecutablePath);
            Assert.Equal(dto.PreLaunchStartupDirectory, _viewModel.PreLaunchStartupDirectory);
            Assert.Equal(dto.PreLaunchParameters, _viewModel.PreLaunchParameters);
            Assert.Equal(dto.PreLaunchStdoutPath, _viewModel.PreLaunchStdoutPath);
            Assert.Equal(dto.PreLaunchStderrPath, _viewModel.PreLaunchStderrPath);
            Assert.Equal("15", _viewModel.PreLaunchTimeoutSeconds);
            Assert.Equal("2", _viewModel.PreLaunchRetryAttempts);
            Assert.True(_viewModel.PreLaunchIgnoreFailure);
            Assert.Equal(dto.PostLaunchExecutablePath, _viewModel.PostLaunchExecutablePath);
            Assert.Equal(dto.PostLaunchStartupDirectory, _viewModel.PostLaunchStartupDirectory);
            Assert.Equal(dto.PostLaunchParameters, _viewModel.PostLaunchParameters);
            Assert.True(_viewModel.EnableDebugLogs);
            Assert.Equal("45", _viewModel.StartTimeout);
            Assert.Equal("25", _viewModel.StopTimeout);
            Assert.Equal(dto.PreStopExecutablePath, _viewModel.PreStopExecutablePath);
            Assert.Equal(dto.PreStopStartupDirectory, _viewModel.PreStopStartupDirectory);
            Assert.Equal(dto.PreStopParameters, _viewModel.PreStopParameters);
            Assert.Equal("20", _viewModel.PreStopTimeoutSeconds);
            Assert.True(_viewModel.PreStopLogAsError);
            Assert.Equal(dto.PostStopExecutablePath, _viewModel.PostStopExecutablePath);
            Assert.Equal(dto.PostStopStartupDirectory, _viewModel.PostStopStartupDirectory);
            Assert.Equal(dto.PostStopParameters, _viewModel.PostStopParameters);
            // Asserted as literals rather than by calling the same helper the SUT calls, so a change
            // of separator in the helper cannot move both sides of the comparison together.
            Assert.Equal($"A=1{Environment.NewLine}b=2", _viewModel.EnvironmentVariables);
            Assert.Equal($"ServiceA{Environment.NewLine}ServiceB", _viewModel.ServiceDependencies);
            Assert.Equal($"X=9{Environment.NewLine}Y=10", _viewModel.PreLaunchEnvironmentVariables);
            Assert.Equal(dto.RunAsLocalSystem, _viewModel.RunAsLocalSystem);
        }

        [Fact]
        public void BindServiceDtoToModel_NullNullableFields_BindsToHydratedDefaults()
        {
            // Arrange
            var dto = new ServiceDto
            {
                Name = "MinimalService",
                ExecutablePath = "C:\\proc.exe"
            };

            var cloned = ServiceDtoHelper.Clone(dto);
            ServiceDtoHelper.HydrateDefaults(cloned);
            var hydrated = cloned;

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert - Nullable fields populated via HydrateDefaults fall back to defaults
            Assert.Equal(hydrated.EnableConsoleUI!.Value, _viewModel.EnableConsoleUI);
            Assert.Equal(hydrated.RotationSize!.Value.ToString(), _viewModel.RotationSize);
            Assert.Equal(hydrated.MaxRotations!.Value.ToString(), _viewModel.MaxRotations);
            Assert.Equal(hydrated.HeartbeatInterval!.Value.ToString(), _viewModel.HeartbeatInterval);
            Assert.Equal(hydrated.MaxFailedChecks!.Value.ToString(), _viewModel.MaxFailedChecks);
            Assert.Equal(hydrated.MaxRestartAttempts!.Value.ToString(), _viewModel.MaxRestartAttempts);
            Assert.Equal(hydrated.HeartbeatUrlTimeoutSeconds!.Value.ToString(), _viewModel.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(hydrated.PreLaunchTimeoutSeconds!.Value.ToString(), _viewModel.PreLaunchTimeoutSeconds);
            Assert.Equal(hydrated.PreLaunchRetryAttempts!.Value.ToString(), _viewModel.PreLaunchRetryAttempts);
            Assert.Equal(hydrated.StartTimeout!.Value.ToString(), _viewModel.StartTimeout);
            Assert.Equal(hydrated.StopTimeout!.Value.ToString(), _viewModel.StopTimeout);
            Assert.Equal(hydrated.PreStopTimeoutSeconds!.Value.ToString(), _viewModel.PreStopTimeoutSeconds);
            Assert.Equal(hydrated.RunAsLocalSystem!.Value, _viewModel.RunAsLocalSystem);
        }

        [Theory]
        [InlineData((int)ServiceStartType.Unknown)]
        [InlineData(999)]
        public void BindServiceDtoToModel_UndefinedEnumValues_FallBackToDefaults(int startupType)
        {
            // Arrange - every enum int is outside its enum, or is the excluded Unknown (the #6069 shape)
            var dto = new ServiceDto
            {
                Name = "LegacyEnums",
                ExecutablePath = "C:\\proc.exe",
                StartupType = startupType,
                Priority = 999,
                DateRotationType = 999,
                RecoveryAction = 999
            };

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert
            Assert.Equal(DefaultStartupType, _viewModel.SelectedStartupType);
            Assert.Equal(DefaultProcessPriority, _viewModel.SelectedProcessPriority);
            Assert.Equal(DefaultDateRotationType, _viewModel.SelectedDateRotationType);
            Assert.Equal(DefaultRecoveryAction, _viewModel.SelectedRecoveryAction);
        }

        private static readonly string[] BoolFlags =
        {
            nameof(ServiceDto.EnableConsoleUI), nameof(ServiceDto.EnableSizeRotation), nameof(ServiceDto.EnableDateRotation),
            nameof(ServiceDto.UseLocalTimeForRotation), nameof(ServiceDto.EnableHealthMonitoring), nameof(ServiceDto.RecoveryOnCleanExit),
            nameof(ServiceDto.EnableHeartbeatUrlFlags), nameof(ServiceDto.PreLaunchIgnoreFailure), nameof(ServiceDto.EnableDebugLogs),
            nameof(ServiceDto.PreStopLogAsError), nameof(ServiceDto.AllowOverriddenRuntimeVars), nameof(ServiceDto.PreserveServiceState)
        };

        public static IEnumerable<object[]> BoolFlagNames => BoolFlags.Select(flag => new object[] { flag });

        [Theory]
        [MemberData(nameof(BoolFlagNames))]
        public void BindServiceDtoToModel_OneFlagTrue_BindsOnlyThatFlag(string flag)
        {
            // Arrange - every flag explicitly false except the one under test, so a constant or a
            // flag read from another field fails at least one row
            var dto = new ServiceDto { Name = "Flags", ExecutablePath = "C:\\proc.exe" };
            foreach (var name in BoolFlags)
                typeof(ServiceDto).GetProperty(name)!.SetValue(dto, name == flag);

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert - the DTO and view model properties share their names for all twelve flags
            foreach (var name in BoolFlags)
                Assert.Equal(name == flag, (bool)typeof(MainViewModel).GetProperty(name)!.GetValue(_viewModel)!);
        }

        [Fact]
        public void BindServiceDtoToModel_EnvironmentVariablesDoNotParse_FallsBackToRawValueAndCompletesBinding()
        {
            // Arrange - "novalue" carries no unescaped '=', the record shape
            // EnvironmentVariableParser.Parse rejects with a FormatException per its own <exception>
            // doc, so this is the stored value shape #5923 reported reaching BindServiceDtoToModel
            // uncaught.
            var dto = new ServiceDto
            {
                Name = "LegacyService",
                ExecutablePath = "C:\\proc.exe",
                EnvironmentVariables = "novalue",
                UserAccount = "Admin"
            };

            // Act
            _viewModel.BindServiceDtoToModel(dto);

            // Assert - the raw text is shown so an operator can correct it, and binding continues
            // past the failing field instead of leaving the form half-populated.
            Assert.Equal("novalue", _viewModel.EnvironmentVariables);
            Assert.Equal("Admin", _viewModel.UserAccount);
        }

        [Fact]
        public void ModelToServiceDto_Converts_CurrentState_To_Dto_Correctly()
        {
            // Arrange
            _viewModel.ServiceName = "ModelService";
            _viewModel.ServiceDisplayName = "Model Display";
            _viewModel.ServiceDescription = "Model Desc";
            _viewModel.ExecutablePath = "C:\\proc.exe";
            _viewModel.StartupDirectory = "C:\\Dir";
            _viewModel.Parameters = "--run";
            _viewModel.SelectedStartupType = ServiceStartType.Automatic;
            _viewModel.SelectedProcessPriority = ProcessPriority.Normal;
            _viewModel.CpuAffinity = "0x1";
            _viewModel.EnableConsoleUI = false;
            _viewModel.StdoutPath = "stdout.txt";
            _viewModel.StderrPath = "stderr.txt";
            _viewModel.EnableSizeRotation = false;
            _viewModel.RotationSize = "25";
            _viewModel.EnableDateRotation = false;
            _viewModel.SelectedDateRotationType = DateRotationType.Daily;
            _viewModel.MaxRotations = "5";
            _viewModel.UseLocalTimeForRotation = false;
            _viewModel.EnableHealthMonitoring = false;
            _viewModel.HeartbeatInterval = "10";
            _viewModel.MaxFailedChecks = "2";
            _viewModel.SelectedRecoveryAction = RecoveryAction.None;
            _viewModel.RecoveryOnCleanExit = false;
            _viewModel.MaxRestartAttempts = "0";
            _viewModel.HeartbeatUrl = "https://example.com/heartbeat";
            _viewModel.HeartbeatUrlTimeoutSeconds = "12";
            _viewModel.EnableHeartbeatUrlFlags = true;
            _viewModel.FailureProgramExecutablePath = "kill.exe";
            _viewModel.FailureProgramStartupDirectory = "kill_dir";
            _viewModel.FailureProgramParameters = "--now";
            _viewModel.EnvironmentVariables = $"A=1{Environment.NewLine}B=2";
            _viewModel.ServiceDependencies = $"ServiceA{Environment.NewLine}ServiceB";
            _viewModel.RunAsLocalSystem = true;
            _viewModel.UserAccount = "LocalSystem";
            _viewModel.Password = "Pass";
            _viewModel.PreLaunchExecutablePath = "p.exe";
            _viewModel.PreLaunchStartupDirectory = "p_dir";
            _viewModel.PreLaunchParameters = "-p";
            _viewModel.PreLaunchEnvironmentVariables = $"X=9{Environment.NewLine}Y=10";
            _viewModel.PreLaunchStdoutPath = "p.log";
            _viewModel.PreLaunchStderrPath = "p_err.log";
            _viewModel.PreLaunchTimeoutSeconds = "6";
            _viewModel.PreLaunchRetryAttempts = "1";
            _viewModel.PreLaunchIgnoreFailure = false;
            _viewModel.PostLaunchExecutablePath = "po.exe";
            _viewModel.PostLaunchStartupDirectory = "po_dir";
            _viewModel.PostLaunchParameters = "-po";
            _viewModel.EnableDebugLogs = false;
            _viewModel.StartTimeout = "30";
            _viewModel.StopTimeout = "20";
            _viewModel.PreStopExecutablePath = "ps.exe";
            _viewModel.PreStopStartupDirectory = "ps_dir";
            _viewModel.PreStopParameters = "-ps";
            _viewModel.PreStopTimeoutSeconds = "15";
            _viewModel.PreStopLogAsError = false;
            _viewModel.PostStopExecutablePath = "pst.exe";
            _viewModel.PostStopStartupDirectory = "pst_dir";
            _viewModel.PostStopParameters = "-pst";

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.Equal(_viewModel.ServiceName, dto.Name);
            Assert.Equal(_viewModel.ServiceDisplayName, dto.DisplayName);
            Assert.Equal(_viewModel.ServiceDescription, dto.Description);
            Assert.Equal(_viewModel.ExecutablePath, dto.ExecutablePath);
            Assert.Equal(_viewModel.StartupDirectory, dto.StartupDirectory);
            Assert.Equal(_viewModel.Parameters, dto.Parameters);
            Assert.Equal((int)ServiceStartType.Automatic, dto.StartupType);
            Assert.Equal((int)ProcessPriority.Normal, dto.Priority);
            Assert.Equal(_viewModel.CpuAffinity, dto.CpuAffinity);
            Assert.False(dto.EnableConsoleUI);
            Assert.Equal(_viewModel.StdoutPath, dto.StdoutPath);
            Assert.Equal(_viewModel.StderrPath, dto.StderrPath);
            Assert.False(dto.EnableSizeRotation);
            Assert.Equal(25, dto.RotationSize);
            Assert.False(dto.EnableDateRotation);
            Assert.Equal((int)DateRotationType.Daily, dto.DateRotationType);
            Assert.Equal(5, dto.MaxRotations);
            Assert.False(dto.UseLocalTimeForRotation);
            Assert.False(dto.EnableHealthMonitoring);
            Assert.Equal(10, dto.HeartbeatInterval);
            Assert.Equal(2, dto.MaxFailedChecks);
            Assert.Equal((int)RecoveryAction.None, dto.RecoveryAction);
            Assert.False(dto.RecoveryOnCleanExit);
            Assert.Equal(0, dto.MaxRestartAttempts);
            Assert.Equal(_viewModel.HeartbeatUrl, dto.HeartbeatUrl);
            Assert.Equal(12, dto.HeartbeatUrlTimeoutSeconds);
            Assert.True(dto.EnableHeartbeatUrlFlags);
            Assert.Equal(_viewModel.FailureProgramExecutablePath, dto.FailureProgramPath);
            Assert.Equal(_viewModel.FailureProgramStartupDirectory, dto.FailureProgramStartupDirectory);
            Assert.Equal(_viewModel.FailureProgramParameters, dto.FailureProgramParameters);
            Assert.True(dto.RunAsLocalSystem);
            Assert.Equal(_viewModel.UserAccount, dto.UserAccount);
            Assert.Equal(_viewModel.Password, dto.Password);

            // Core Dependency & Environment Variables Mappings
            // Asserted as the semicolon-delimited storage form, not as an echo of the view model,
            // so the NormalizeString conversion itself is what is measured.
            Assert.Equal("A=1;B=2", dto.EnvironmentVariables);
            Assert.Equal("ServiceA;ServiceB", dto.ServiceDependencies);

            // Pre-Launch Life-cycle Assertions
            Assert.Equal(_viewModel.PreLaunchExecutablePath, dto.PreLaunchExecutablePath);
            Assert.Equal(_viewModel.PreLaunchStartupDirectory, dto.PreLaunchStartupDirectory);
            Assert.Equal(_viewModel.PreLaunchParameters, dto.PreLaunchParameters);
            Assert.Equal("X=9;Y=10", dto.PreLaunchEnvironmentVariables);
            Assert.Equal(_viewModel.PreLaunchStdoutPath, dto.PreLaunchStdoutPath);
            Assert.Equal(_viewModel.PreLaunchStderrPath, dto.PreLaunchStderrPath);
            Assert.Equal(6, dto.PreLaunchTimeoutSeconds);
            Assert.Equal(1, dto.PreLaunchRetryAttempts);
            Assert.False(dto.PreLaunchIgnoreFailure);

            // Post-Launch Life-cycle Assertions
            Assert.Equal(_viewModel.PostLaunchExecutablePath, dto.PostLaunchExecutablePath);
            Assert.Equal(_viewModel.PostLaunchStartupDirectory, dto.PostLaunchStartupDirectory);
            Assert.Equal(_viewModel.PostLaunchParameters, dto.PostLaunchParameters);

            Assert.False(dto.EnableDebugLogs);
            Assert.Equal(30, dto.StartTimeout);
            Assert.Equal(20, dto.StopTimeout);

            // Pre-Stop Life-cycle Assertions
            Assert.Equal(_viewModel.PreStopExecutablePath, dto.PreStopExecutablePath);
            Assert.Equal(_viewModel.PreStopStartupDirectory, dto.PreStopStartupDirectory);
            Assert.Equal(_viewModel.PreStopParameters, dto.PreStopParameters);
            Assert.Equal(15, dto.PreStopTimeoutSeconds);
            Assert.False(dto.PreStopLogAsError);

            // Post-Stop Life-cycle Assertions
            Assert.Equal(_viewModel.PostStopExecutablePath, dto.PostStopExecutablePath);
            Assert.Equal(_viewModel.PostStopStartupDirectory, dto.PostStopStartupDirectory);
            Assert.Equal(_viewModel.PostStopParameters, dto.PostStopParameters);
        }

        [Theory]
        [MemberData(nameof(BoolFlagNames))]
        public void ModelToServiceDto_OneFlagTrue_MapsOnlyThatFlag(string flag)
        {
            // Arrange - every flag false except the one under test, so a swapped or constant
            // assignment fails at least one row
            foreach (var name in BoolFlags)
                typeof(MainViewModel).GetProperty(name)!.SetValue(_viewModel, name == flag);

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert - the DTO and view model properties share their names for all twelve flags
            foreach (var name in BoolFlags)
                Assert.Equal(name == flag, (bool)typeof(ServiceDto).GetProperty(name)!.GetValue(dto)!);
        }

        [Fact]
        public void ModelToServiceDto_AllowOverriddenRuntimeVars_IsCopiedToDto()
        {
            // Arrange - the non-default value, so a dropped assignment (null on the DTO) fails
            _viewModel.AllowOverriddenRuntimeVars = !DefaultAllowOverriddenRuntimeVars;

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.Equal(!DefaultAllowOverriddenRuntimeVars, dto.AllowOverriddenRuntimeVars);
        }

        [Fact]
        public void ModelToServiceDto_PaddedUserAccount_IsTrimmed()
        {
            // Arrange
            _viewModel.RunAsLocalSystem = false;
            _viewModel.UserAccount = "  .\\svc-user\t";

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.Equal(".\\svc-user", dto.UserAccount);
        }

        [Fact]
        public void ModelToServiceDto_NullUserAccount_StaysNull()
        {
            // Arrange
            _viewModel.UserAccount = null;

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.Null(dto.UserAccount);
        }

        [Fact]
        public void ModelToServiceDto_WithInvalidNumericInputs_EmitsUnparseableSentinel()
        {
            // Arrange
            _viewModel.RotationSize = "invalid";
            _viewModel.MaxRotations = "abc";
            _viewModel.HeartbeatInterval = "10.5";
            _viewModel.MaxFailedChecks = "not_a_number";
            _viewModel.MaxRestartAttempts = "xyz";
            _viewModel.HeartbeatUrlTimeoutSeconds = "ten";
            _viewModel.PreLaunchTimeoutSeconds = "5s";
            _viewModel.PreLaunchRetryAttempts = "1_0";
            _viewModel.StartTimeout = "3000ms";
            _viewModel.StopTimeout = "2000ms";
            _viewModel.PreStopTimeoutSeconds = "bad_val";

            // Act
            var dto = _viewModel.ModelToServiceDto();

            // Assert
            Assert.Equal(-1, dto.RotationSize);
            Assert.Equal(-1, dto.MaxRotations);
            Assert.Equal(-1, dto.HeartbeatInterval);
            Assert.Equal(-1, dto.MaxFailedChecks);
            Assert.Equal(-1, dto.MaxRestartAttempts);
            Assert.Equal(-1, dto.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(-1, dto.PreLaunchTimeoutSeconds);
            Assert.Equal(-1, dto.PreLaunchRetryAttempts);
            Assert.Equal(-1, dto.StartTimeout);
            Assert.Equal(-1, dto.StopTimeout);
            Assert.Equal(-1, dto.PreStopTimeoutSeconds);
        }

        #endregion

        #region Cleanup / Unhook Event Handler Demolition Tests

        [Fact]
        public void Dispose_Unhooks_AppConfig_PropertyChanged_EventHandler_To_Prevent_Leaks()
        {
            // Arrange
            _appConfigMock.Setup(c => c.IsManagerAppAvailable).Returns(false);

            // Act - Dispose the ViewModel to unhook event bindings
            _viewModel.Dispose();

            // Raise the PropertyChanged event post-dispose
            _appConfigMock.Raise(c => c.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IAppConfiguration.IsManagerAppAvailable)));

            // Assert - The property shouldn't be updated anymore since the handler is safely detached
            Assert.True(_viewModel.IsManagerAppAvailable);
        }

        #endregion
        #region Language Menu Tests

        [Fact]
        public void Constructor_LanguageSettingsPath_PointsAtTheDesktopSettingsFile()
        {
            // Arrange & Act
            var path = _viewModel.LanguageSettingsPath;

            // Assert
            Assert.Equal("appsettings.desktop.json", Path.GetFileName(path));
            Assert.True(Path.IsPathRooted(path));
        }

        [Fact]
        public async Task SetLanguageCommand_UserConfirmsTheRestart_StoresTheLanguageChecksItsMenuItemAndRestarts()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"Language\": \"en\"}");
                _viewModel.LanguageSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(AppLanguage.ChineseSimplified);

                // Assert
                Assert.Equal(AppLanguage.ChineseSimplified, _viewModel.Language);
                Assert.True(_viewModel.IsChineseSimplifiedSelected);
                Assert.False(_viewModel.IsEnglishSelected);
                Assert.False(_viewModel.IsSystemLanguageSelected);
                Assert.Equal(AppLanguage.ChineseSimplified, StartupCulture.ReadLanguage(settingsPath));
                Assert.Contains(nameof(MainViewModel.Language), raised);
                Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);
                Assert.Equal(1, restarts);
                Assert.Equal(AppLanguage.ChineseSimplified, StartupCulture.ReadLanguage(Path.Combine(directory, "appsettings.manager.json")));
                _messageBoxService.Verify(m => m.ShowConfirmAsync(
                    string.Format(global::Servy.UI.Resources.Strings.Msg_LanguageRestartConfirm, LanguageDisplayNames.For(AppLanguage.ChineseSimplified), UiAppConfig.Caption),
                    UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Theory]
        [InlineData(AppLanguage.French)]
        [InlineData(AppLanguage.German)]
        [InlineData(AppLanguage.Spanish)]
        [InlineData(AppLanguage.Japanese)]
        [InlineData(AppLanguage.Italian)]
        [InlineData(AppLanguage.PortuguesePortugal)]
        [InlineData(AppLanguage.PortugueseBrazil)]
        [InlineData(AppLanguage.Korean)]
        [InlineData(AppLanguage.TraditionalChinese)]
        public async Task SetLanguageCommand_UserConfirmsATranslatedLanguage_StoresItAndChecksOnlyItsMenuItem(AppLanguage language)
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"Language\": \"en\"}");
                _viewModel.LanguageSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);
                var expectedItem = "Is" + language + "Selected";

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(language);

                // Assert
                var menu = LanguageMenuState(_viewModel);
                Assert.Equal(language, _viewModel.Language);
                Assert.Equal(new[] { expectedItem }, menu.Where(item => item.Value).Select(item => item.Key));
                Assert.All(menu.Keys, name => Assert.Contains(name, raised));
                Assert.Equal(language, StartupCulture.ReadLanguage(settingsPath));
                Assert.Equal(language, StartupCulture.ReadLanguage(Path.Combine(directory, "appsettings.manager.json")));
                Assert.Equal(1, restarts);
                _messageBoxService.Verify(m => m.ShowConfirmAsync(
                    It.Is<string>(text => text.Contains(LanguageDisplayNames.For(language))),
                    UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetLanguageCommand_UserConfirmsEnglishThenSystem_ChecksOnlyThatMenuItem()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"Language\": \"en\"}");
                _viewModel.LanguageSettingsPath = settingsPath;
                _viewModel.RestartApplication = () => { };
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                // Leave both items first, so each selection below is a real change whatever language the view model started with
                await _viewModel.SetLanguageCommand.ExecuteAsync(AppLanguage.ChineseSimplified);

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(AppLanguage.English);
                var afterEnglish = LanguageMenuState(_viewModel);
                await _viewModel.SetLanguageCommand.ExecuteAsync(AppLanguage.System);
                var afterSystem = LanguageMenuState(_viewModel);

                // Assert
                Assert.Equal(new[] { nameof(MainViewModel.IsEnglishSelected) }, afterEnglish.Where(item => item.Value).Select(item => item.Key));
                Assert.Equal(new[] { nameof(MainViewModel.IsSystemLanguageSelected) }, afterSystem.Where(item => item.Value).Select(item => item.Key));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void Constructor_ThemeSettingsPath_PointsAtTheDesktopSettingsFile()
        {
            // Act
            var path = _viewModel.ThemeSettingsPath;
            var expectedTheme = ThemeManager.ReadTheme(path);

            // Assert
            Assert.Equal("appsettings.desktop.json", Path.GetFileName(path));
            Assert.True(Path.IsPathRooted(path));
            Assert.Equal(expectedTheme, _viewModel.Theme);
        }

        [Fact]
        public async Task SetThemeCommand_UserConfirmsTheRestart_StoresTheThemeChecksItsMenuItemAndRestarts()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyThemeMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"Theme\": \"light\"}");
                _viewModel.ThemeSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.SetThemeCommand.ExecuteAsync(AppTheme.Dark);

                // Assert
                Assert.Equal(AppTheme.Dark, _viewModel.Theme);
                Assert.True(_viewModel.IsDarkThemeSelected);
                Assert.False(_viewModel.IsLightThemeSelected);
                Assert.False(_viewModel.IsSystemThemeSelected);
                Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(settingsPath));
                Assert.Contains(nameof(MainViewModel.Theme), raised);
                Assert.Contains(nameof(MainViewModel.IsSystemThemeSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsLightThemeSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsDarkThemeSelected), raised);
                Assert.Equal(1, restarts);
                Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(Path.Combine(directory, "appsettings.manager.json")));
                _messageBoxService.Verify(m => m.ShowConfirmAsync(
                    string.Format(global::Servy.UI.Resources.Strings.Msg_ThemeRestartConfirm, ThemeSwitcher.DisplayName(AppTheme.Dark), UiAppConfig.Caption),
                    UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetThemeCommand_UserDeclines_KeepsTheThemeRaisesTheMenuStateAndDoesNotRestart()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyThemeMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                _viewModel.ThemeSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                var before = _viewModel.Theme;
                var target = before == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.SetThemeCommand.ExecuteAsync(target);

                // Assert
                Assert.Equal(before, _viewModel.Theme);
                Assert.False(File.Exists(settingsPath));
                Assert.Equal(0, restarts);
                Assert.Contains(nameof(MainViewModel.IsSystemThemeSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsLightThemeSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsDarkThemeSelected), raised);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetThemeCommand_UserConfirmsLightThenSystem_ChecksOnlyThatMenuItem()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyThemeMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"Theme\": \"light\"}");
                _viewModel.ThemeSettingsPath = settingsPath;
                _viewModel.RestartApplication = () => { };
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                // Leave both items first, so each selection below is a real change whatever theme the view model started with
                await _viewModel.SetThemeCommand.ExecuteAsync(AppTheme.Dark);

                // Act
                await _viewModel.SetThemeCommand.ExecuteAsync(AppTheme.Light);
                var afterLight = ThemeMenuState(_viewModel);
                await _viewModel.SetThemeCommand.ExecuteAsync(AppTheme.System);
                var afterSystem = ThemeMenuState(_viewModel);

                // Assert
                Assert.Equal(new[] { nameof(MainViewModel.IsLightThemeSelected) }, afterLight.Where(item => item.Value).Select(item => item.Key));
                Assert.Equal(new[] { nameof(MainViewModel.IsSystemThemeSelected) }, afterSystem.Where(item => item.Value).Select(item => item.Key));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public void Constructor_InfoDialogSettingsPath_PointsAtTheDesktopSettingsFileAndReadsTheStoredValue()
        {
            // Act
            var path = _viewModel.InfoDialogSettingsPath;
            var expected = InfoDialogSettings.Read(path);

            // Assert
            Assert.Equal("appsettings.desktop.json", Path.GetFileName(path));
            Assert.True(Path.IsPathRooted(path));
            Assert.Equal(expected, _viewModel.ShowInfoDialogs);
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_UserConfirmsTheRestart_TurnsThemOffForBothApplicationsAppliesItAndRestarts()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                var managerPath = Path.Combine(directory, "appsettings.manager.json");
                File.WriteAllText(settingsPath, "{\"LogLevel\": \"INFO\"}");
                File.WriteAllText(managerPath, "{\"RefreshIntervalInSeconds\": 7}");
                _viewModel.InfoDialogSettingsPath = settingsPath;
                TestReflection.SetField(_viewModel, "_showInfoDialogs", true);
                var applied = new List<bool>();
                _viewModel.ApplyShowInfoDialogs = value => applied.Add(value);
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                var expectedText = string.Format(global::Servy.UI.Resources.Strings.Msg_ShowInfoDialogsRestartConfirm, UiAppConfig.Caption);
                _messageBoxService.Setup(m => m.ShowConfirmAsync(expectedText, UiAppConfig.Caption)).ReturnsAsync(true);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.ToggleShowInfoDialogsCommand.ExecuteAsync(null);

                // Assert
                Assert.False(_viewModel.ShowInfoDialogs);
                Assert.Equal(new[] { false }, applied);
                Assert.Contains(nameof(MainViewModel.ShowInfoDialogs), raised);
                Assert.False(InfoDialogSettings.Read(settingsPath));
                Assert.False(InfoDialogSettings.Read(managerPath));
                Assert.Contains("\"LogLevel\": \"INFO\"", File.ReadAllText(settingsPath));
                Assert.Contains("\"RefreshIntervalInSeconds\": 7", File.ReadAllText(managerPath));
                Assert.Equal(1, restarts);
                _messageBoxService.Verify(m => m.ShowConfirmAsync(expectedText, UiAppConfig.Caption), Times.Once);
                _messageBoxService.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_DialogsOffAndUserConfirms_TurnsThemBackOnAndRestarts()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{\"ShowInfoDialogs\": \"false\"}");
                _viewModel.InfoDialogSettingsPath = settingsPath;
                TestReflection.SetField(_viewModel, "_showInfoDialogs", false);
                var applied = new List<bool>();
                _viewModel.ApplyShowInfoDialogs = value => applied.Add(value);
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);

                // Act
                await _viewModel.ToggleShowInfoDialogsCommand.ExecuteAsync(null);

                // Assert
                Assert.True(_viewModel.ShowInfoDialogs);
                Assert.Equal(new[] { true }, applied);
                Assert.True(InfoDialogSettings.Read(settingsPath));
                Assert.True(InfoDialogSettings.Read(Path.Combine(directory, "appsettings.manager.json")));
                Assert.Equal(1, restarts);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_UserDeclinesTheRestart_KeepsTheStoredValueAndRevertsTheMenuItem()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                const string content = "{\"ShowInfoDialogs\": true, \"LogLevel\": \"INFO\"}";
                File.WriteAllText(settingsPath, content);
                _viewModel.InfoDialogSettingsPath = settingsPath;
                TestReflection.SetField(_viewModel, "_showInfoDialogs", true);
                var applied = new List<bool>();
                _viewModel.ApplyShowInfoDialogs = value => applied.Add(value);
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.ToggleShowInfoDialogsCommand.ExecuteAsync(null);

                // Assert
                Assert.True(_viewModel.ShowInfoDialogs);
                Assert.DoesNotContain(false, applied);
                Assert.Contains(nameof(MainViewModel.ShowInfoDialogs), raised);
                Assert.Equal(content, File.ReadAllText(settingsPath));
                Assert.False(File.Exists(Path.Combine(directory, "appsettings.manager.json")));
                Assert.Equal(0, restarts);
                _messageBoxService.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
                _messageBoxService.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task ToggleShowInfoDialogsCommand_SettingsFileCannotBeWritten_ShowsTheErrorKeepsTheDialogsOnAndDoesNotRestart()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyInfoDialogsMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                const string content = "{ this is not json";
                File.WriteAllText(settingsPath, content);
                _viewModel.InfoDialogSettingsPath = settingsPath;
                TestReflection.SetField(_viewModel, "_showInfoDialogs", true);
                var applied = new List<bool>();
                _viewModel.ApplyShowInfoDialogs = value => applied.Add(value);
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.ToggleShowInfoDialogsCommand.ExecuteAsync(null);

                // Assert
                Assert.True(_viewModel.ShowInfoDialogs);
                Assert.Equal(new[] { true }, applied);
                Assert.Contains(nameof(MainViewModel.ShowInfoDialogs), raised);
                Assert.Equal(content, File.ReadAllText(settingsPath));
                Assert.Equal(0, restarts);
                _messageBoxService.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ApplyShowInfoDialogs_ProductionSeam_SetsTheProcessWideSetting(bool enabled)
        {
            // Arrange
            var original = InfoDialogSettings.IsEnabled;

            try
            {
                InfoDialogSettings.IsEnabled = !enabled;

                // Act
                _viewModel.ApplyShowInfoDialogs(enabled);

                // Assert
                Assert.Equal(enabled, InfoDialogSettings.IsEnabled);
            }
            finally
            {
                InfoDialogSettings.IsEnabled = original;
            }
        }

        private static Dictionary<string, bool> ThemeMenuState(MainViewModel viewModel)
        {
            return new Dictionary<string, bool>
            {
                { nameof(MainViewModel.IsSystemThemeSelected), viewModel.IsSystemThemeSelected },
                { nameof(MainViewModel.IsLightThemeSelected), viewModel.IsLightThemeSelected },
                { nameof(MainViewModel.IsDarkThemeSelected), viewModel.IsDarkThemeSelected },
            };
        }

        private static Dictionary<string, bool> LanguageMenuState(MainViewModel viewModel)
        {
            return new Dictionary<string, bool>
            {
                { nameof(MainViewModel.IsSystemLanguageSelected), viewModel.IsSystemLanguageSelected },
                { nameof(MainViewModel.IsEnglishSelected), viewModel.IsEnglishSelected },
                { nameof(MainViewModel.IsChineseSimplifiedSelected), viewModel.IsChineseSimplifiedSelected },
                { nameof(MainViewModel.IsFrenchSelected), viewModel.IsFrenchSelected },
                { nameof(MainViewModel.IsGermanSelected), viewModel.IsGermanSelected },
                { nameof(MainViewModel.IsSpanishSelected), viewModel.IsSpanishSelected },
                { nameof(MainViewModel.IsJapaneseSelected), viewModel.IsJapaneseSelected },
                { nameof(MainViewModel.IsItalianSelected), viewModel.IsItalianSelected },
                { nameof(MainViewModel.IsPortuguesePortugalSelected), viewModel.IsPortuguesePortugalSelected },
                { nameof(MainViewModel.IsPortugueseBrazilSelected), viewModel.IsPortugueseBrazilSelected },
                { nameof(MainViewModel.IsKoreanSelected), viewModel.IsKoreanSelected },
                { nameof(MainViewModel.IsTraditionalChineseSelected), viewModel.IsTraditionalChineseSelected },
            };
        }

        [Fact]
        public async Task SetLanguageCommand_UserDeclinesTheRestart_StoresNothingAndDoesNotRestart()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                _viewModel.LanguageSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                var before = _viewModel.Language;
                var target = before == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(target);

                // Assert
                Assert.Equal(before, _viewModel.Language);
                Assert.Empty(Directory.GetFiles(directory));
                Assert.Equal(0, restarts);
                _messageBoxService.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetLanguageCommand_SettingsFileCannotBeWritten_KeepsTheLanguageShowsTheErrorAndDoesNotRestart()
        {
            // Arrange: a settings file that is not valid JSON is refused, not overwritten
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var settingsPath = Path.Combine(directory, "appsettings.desktop.json");
                File.WriteAllText(settingsPath, "{ this is not json");
                _viewModel.LanguageSettingsPath = settingsPath;
                var restarts = 0;
                _viewModel.RestartApplication = () => restarts++;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(true);
                var before = _viewModel.Language;
                var target = before == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(target);

                // Assert
                Assert.Equal(before, _viewModel.Language);
                Assert.Equal("{ this is not json", File.ReadAllText(settingsPath));
                Assert.Equal(0, restarts);
                _messageBoxService.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), UiAppConfig.Caption), Times.Once);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetLanguageCommand_UserDeclinesTheRestart_StillRaisesTheMenuStateSoTheClickedItemIsUnchecked()
        {
            // Arrange
            var directory = Path.Combine(Path.GetTempPath(), "ServyLanguageMenuTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                _viewModel.LanguageSettingsPath = Path.Combine(directory, "appsettings.desktop.json");
                _viewModel.RestartApplication = () => { };
                var target = _viewModel.Language == AppLanguage.English ? AppLanguage.ChineseSimplified : AppLanguage.English;
                _messageBoxService.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), UiAppConfig.Caption)).ReturnsAsync(false);
                var raised = new List<string?>();
                _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

                // Act
                await _viewModel.SetLanguageCommand.ExecuteAsync(target);

                // Assert
                Assert.Contains(nameof(MainViewModel.Language), raised);
                Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
                Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task SetLanguageCommand_AlreadySelectedItemClicked_AsksNothingAndRaisesTheMenuStateToKeepItChecked()
        {
            // Arrange
            var current = _viewModel.Language;
            var restarts = 0;
            _viewModel.RestartApplication = () => restarts++;
            var raised = new List<string?>();
            _viewModel.PropertyChanged += (sender, e) => raised.Add(e.PropertyName);

            // Act
            await _viewModel.SetLanguageCommand.ExecuteAsync(current);

            // Assert
            Assert.Equal(current, _viewModel.Language);
            Assert.Equal(0, restarts);
            _messageBoxService.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            Assert.Contains(nameof(MainViewModel.Language), raised);
            Assert.Contains(nameof(MainViewModel.IsSystemLanguageSelected), raised);
            Assert.Contains(nameof(MainViewModel.IsEnglishSelected), raised);
            Assert.Contains(nameof(MainViewModel.IsChineseSimplifiedSelected), raised);
        }

        #endregion
    }
}
