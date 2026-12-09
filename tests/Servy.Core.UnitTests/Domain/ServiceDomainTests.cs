using Moq;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.Services;
using System.ServiceProcess;

namespace Servy.Core.UnitTests.Domain
{
    public class ServiceDomainTests
    {
        private readonly Mock<IServiceManager> _serviceManagerMock;

        public ServiceDomainTests()
        {
            _serviceManagerMock = new Mock<IServiceManager>();
        }

        private Core.Domain.Service CreateService(string name = "TestService")
        {
            return new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = name,
                ExecutablePath = @"C:\path\app.exe"
            };
        }

        #region Start / Stop / Restart

        [Fact]
        public async Task Start_ShouldCallServiceManager()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.StartServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.StartAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify(s => s.StartServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Start_ReturnsFailure_WhenServiceManagerReturnsFalse()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(sm => sm.StartServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("Failed to start service."));

            // Act
            var result = await service.StartAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to start service.", result.ErrorMessage);
            _serviceManagerMock.Verify(sm => sm.StartServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Stop_ShouldCallServiceManager()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.StopServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.StopAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify(s => s.StopServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Stop_ReturnsFailure_WhenServiceManagerReturnsFalse()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(sm => sm.StopServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("Failed to stop service."));

            // Act
            var result = await service.StopAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to stop service.", result.ErrorMessage);
            _serviceManagerMock.Verify(sm => sm.StopServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Restart_ShouldCallServiceManager()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.RestartServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.RestartAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify(s => s.RestartServicePreservingStateAsync("TestService", true, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Restart_ReturnsFailure_WhenServiceManagerReturnsFalse()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(sm => sm.RestartServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure("Failed to restart service."));

            // Act
            var result = await service.RestartAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to restart service.", result.ErrorMessage);
            _serviceManagerMock.Verify(sm => sm.RestartServicePreservingStateAsync("TestService", It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Status and metadata queries

        [Fact]
        public void GetStatus_ShouldReturnNull_WhenServiceNotInstalled()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.GetServiceStatus("TestService", It.IsAny<CancellationToken>()))
                .Returns((ServiceControllerStatus?)null);

            // Act
            var result = service.GetStatus(TestContext.Current.CancellationToken);

            // Assert
            Assert.Null(result);
            _serviceManagerMock.Verify(s => s.GetServiceStatus("TestService", It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(s => s.IsServiceInstalled(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public void GetStatus_ShouldReturnStatus_WhenInstalled()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.GetServiceStatus("TestService", It.IsAny<CancellationToken>()))
                .Returns(ServiceControllerStatus.Running);

            // Act
            var result = service.GetStatus(TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ServiceControllerStatus.Running, result);
            _serviceManagerMock.Verify(s => s.GetServiceStatus("TestService", It.IsAny<CancellationToken>()), Times.Once);
            _serviceManagerMock.Verify(s => s.IsServiceInstalled(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public void IsInstalled_ShouldCallServiceManager()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.IsServiceInstalled("TestService", It.IsAny<CancellationToken>()))
                .Returns(true);

            // Act
            var result = service.IsInstalled(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            _serviceManagerMock.Verify(s => s.IsServiceInstalled("TestService", It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Install / Uninstall

        [Fact]
        public async Task Install_ShouldCallServiceManagerWithCorrectArguments()
        {
            // Arrange
            // Every value below except EnableSizeRotation and EnableHealthMonitoring differs from the
            // default InstallServiceOptions already initialises the matching member to, so dropping any
            // one assignment in Service.InstallAsync leaves the captured option at its default and fails
            // the matching Assert.Equal. A value equal to the default pins nothing: the assertion compares
            // equal values either way. The two false values are pinned with true by
            // Install_ShouldCallServiceManagerWithCorrectArguments_NoWrapperExe instead.
            // DisplayName and StopTimeout are also distinct from Name and HeartbeatInterval, so a crossed
            // assignment between those pairs fails; the booleans are cross-checked one at a time by
            // Install_ForwardsEachBooleanOnItsOwn.
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "TestService",
                DisplayName = "Test Service Display",
                Description = "My Test Service",
                ExecutablePath = "C:\\real.exe",
                StartupDirectory = @"C:\MyApp",
                Parameters = "--arg1",
                StartupType = ServiceStartType.Manual,          // default Automatic
                Priority = ProcessPriority.AboveNormal,         // default Normal
                CpuAffinity = "0-3",
                EnableConsoleUI = true,                         // default false
                StdoutPath = "C:\\stdout.log",
                StderrPath = "C:\\stderr.log",
                EnableSizeRotation = false,
                RotationSize = 3,
                EnableDateRotation = true,                      // default false
                DateRotationType = DateRotationType.Weekly,     // default Daily
                MaxRotations = 5,
                UseLocalTimeForRotation = true,                 // default false
                EnableHealthMonitoring = false,
                HeartbeatInterval = 45,                         // default 30
                MaxFailedChecks = 7,                            // default 3
                HeartbeatUrl = "http://localhost:8080/health",
                HeartbeatUrlTimeoutSeconds = 15,                // default 10
                EnableHeartbeatUrlFlags = true,
                RecoveryAction = RecoveryAction.None,
                RecoveryOnCleanExit = true,                     // default false
                MaxRestartAttempts = 9,                         // default 3
                RunAsLocalSystem = false,
                UserAccount = @".\user",
                Password = "secret",
                PreLaunchExecutablePath = "C:\\pre-launch.exe",
                PreLaunchStartupDirectory = "C:\\preLaunchDir",
                PreLaunchParameters = "--preArg",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "C:\\pre-launch-stdout.log",
                PreLaunchStderrPath = "C:\\pre-launch-stderr.log",
                PreLaunchTimeoutSeconds = 40,                   // default 30
                PreLaunchRetryAttempts = 2,                     // default 0
                PreLaunchIgnoreFailure = true,
                FailureProgramPath = "C:\\failure-program.exe",
                FailureProgramStartupDirectory = "C:\\failureProgramDir",
                FailureProgramParameters = "--failureProgramArg",
                EnvironmentVariables = "env1=val1;",
                AllowOverriddenRuntimeVars = true,
                ServiceDependencies = "SharedService;",
                PostLaunchExecutablePath = "C:\\post-launch.exe",
                PostLaunchStartupDirectory = "C:\\postLaunchDir",
                PostLaunchParameters = "--postArg",
                EnableDebugLogs = true,
                StartTimeout = 60,
                StopTimeout = 50,
                PreStopExecutablePath = "C:\\pre-stop.exe",
                PreStopStartupDirectory = "C:\\preStopDir",
                PreStopParameters = "--preStopArg",
                PreStopTimeoutSeconds = 20,
                PreStopLogAsError = true,
                PostStopExecutablePath = "C:\\post-stop.exe",
                PostStopStartupDirectory = "C:\\postStopDir",
                PostStopParameters = "--postStopArg",
            };

            InstallServiceOptions? captured = null;
            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync("C:\\wrapper", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            Assert.Equal(service.Name, captured!.ServiceName);
            Assert.Equal(service.DisplayName, captured.DisplayName);
            Assert.Equal(service.Description, captured.Description);
            Assert.Equal(service.ExecutablePath, captured.RealExePath);
            Assert.Equal(service.StartupDirectory, captured.StartupDirectory);
            Assert.Equal(service.Parameters, captured.RealArgs);
            Assert.Equal(service.StartupType, captured.StartType);
            Assert.Equal(service.Priority, captured.ProcessPriority);
            Assert.Equal(service.CpuAffinity, captured.CpuAffinity);
            Assert.Equal(service.EnableConsoleUI, captured.EnableConsoleUI);
            Assert.Equal(service.StdoutPath, captured.StdoutPath);
            Assert.Equal(service.StderrPath, captured.StderrPath);
            Assert.Equal(service.EnableSizeRotation, captured.EnableSizeRotation);
            Assert.Equal(AppConfig.ToBytes(Math.Max(1, service.RotationSize)), captured.RotationSizeInBytes);
            Assert.Equal(service.EnableDateRotation, captured.EnableDateRotation);
            Assert.Equal(service.DateRotationType, captured.DateRotationType);
            Assert.Equal(service.MaxRotations, captured.MaxRotations);
            Assert.Equal(service.UseLocalTimeForRotation, captured.UseLocalTimeForRotation);
            Assert.Equal(service.EnableHealthMonitoring, captured.EnableHealthMonitoring);
            Assert.Equal(service.HeartbeatInterval, captured.HeartbeatInterval);
            Assert.Equal(service.MaxFailedChecks, captured.MaxFailedChecks);
            Assert.Equal(service.HeartbeatUrl, captured.HeartbeatUrl);
            Assert.Equal(service.HeartbeatUrlTimeoutSeconds, captured.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(service.EnableHeartbeatUrlFlags, captured.EnableHeartbeatUrlFlags);
            Assert.Equal(service.RecoveryAction, captured.RecoveryAction);
            Assert.Equal(service.RecoveryOnCleanExit, captured.RecoveryOnCleanExit);
            Assert.Equal(service.MaxRestartAttempts, captured.MaxRestartAttempts);
            Assert.Equal(service.UserAccount, captured.Username);
            Assert.Equal(service.Password, captured.Password);
            Assert.Equal(service.PreLaunchExecutablePath, captured.PreLaunchExePath);
            Assert.Equal(service.PreLaunchStartupDirectory, captured.PreLaunchStartupDirectory);
            Assert.Equal(service.PreLaunchParameters, captured.PreLaunchArgs);
            Assert.Equal(service.PreLaunchEnvironmentVariables, captured.PreLaunchEnvironmentVariables);
            Assert.Equal(service.PreLaunchStdoutPath, captured.PreLaunchStdoutPath);
            Assert.Equal(service.PreLaunchStderrPath, captured.PreLaunchStderrPath);
            Assert.Equal(service.PreLaunchTimeoutSeconds, captured.PreLaunchTimeout);
            Assert.Equal(service.PreLaunchRetryAttempts, captured.PreLaunchRetryAttempts);
            Assert.Equal(service.PreLaunchIgnoreFailure, captured.PreLaunchIgnoreFailure);
            Assert.Equal(service.FailureProgramPath, captured.FailureProgramPath);
            Assert.Equal(service.FailureProgramStartupDirectory, captured.FailureProgramStartupDirectory);
            Assert.Equal(service.FailureProgramParameters, captured.FailureProgramExecutableArgs);
            Assert.Equal(service.EnvironmentVariables, captured.EnvironmentVariables);
            Assert.Equal(service.AllowOverriddenRuntimeVars, captured.AllowOverriddenRuntimeVars);
            Assert.Equal(service.ServiceDependencies, captured.ServiceDependencies);
            Assert.Equal(service.PostLaunchExecutablePath, captured.PostLaunchExePath);
            Assert.Equal(service.PostLaunchStartupDirectory, captured.PostLaunchStartupDirectory);
            Assert.Equal(service.PostLaunchParameters, captured.PostLaunchArgs);
            Assert.Equal(service.EnableDebugLogs, captured.EnableDebugLogs);
            Assert.Equal(service.StartTimeout, captured.StartTimeout);
            Assert.Equal(service.StopTimeout, captured.StopTimeout);
            Assert.Equal(service.PreStopExecutablePath, captured.PreStopExePath);
            Assert.Equal(service.PreStopStartupDirectory, captured.PreStopStartupDirectory);
            Assert.Equal(service.PreStopParameters, captured.PreStopArgs);
            Assert.Equal(service.PreStopTimeoutSeconds, captured.PreStopTimeout);
            Assert.Equal(service.PreStopLogAsError, captured.PreStopLogAsError);
            Assert.Equal(service.PostStopExecutablePath, captured.PostStopExePath);
            Assert.Equal(service.PostStopStartupDirectory, captured.PostStopStartupDirectory);
            Assert.Equal(service.PostStopParameters, captured.PostStopArgs);
        }

        private static readonly string[] BooleanOptionNames =
        {
            nameof(Core.Domain.Service.EnableConsoleUI),
            nameof(Core.Domain.Service.EnableSizeRotation),
            nameof(Core.Domain.Service.EnableDateRotation),
            nameof(Core.Domain.Service.UseLocalTimeForRotation),
            nameof(Core.Domain.Service.EnableHealthMonitoring),
            nameof(Core.Domain.Service.EnableHeartbeatUrlFlags),
            nameof(Core.Domain.Service.RecoveryOnCleanExit),
            nameof(Core.Domain.Service.PreLaunchIgnoreFailure),
            nameof(Core.Domain.Service.AllowOverriddenRuntimeVars),
            nameof(Core.Domain.Service.EnableDebugLogs),
            nameof(Core.Domain.Service.PreStopLogAsError),
        };

        [Theory]
        [InlineData(nameof(Core.Domain.Service.EnableConsoleUI))]
        [InlineData(nameof(Core.Domain.Service.EnableSizeRotation))]
        [InlineData(nameof(Core.Domain.Service.EnableDateRotation))]
        [InlineData(nameof(Core.Domain.Service.UseLocalTimeForRotation))]
        [InlineData(nameof(Core.Domain.Service.EnableHealthMonitoring))]
        [InlineData(nameof(Core.Domain.Service.EnableHeartbeatUrlFlags))]
        [InlineData(nameof(Core.Domain.Service.RecoveryOnCleanExit))]
        [InlineData(nameof(Core.Domain.Service.PreLaunchIgnoreFailure))]
        [InlineData(nameof(Core.Domain.Service.AllowOverriddenRuntimeVars))]
        [InlineData(nameof(Core.Domain.Service.EnableDebugLogs))]
        [InlineData(nameof(Core.Domain.Service.PreStopLogAsError))]
        public async Task Install_ForwardsEachBooleanOnItsOwn(string onlyTrue)
        {
            // Arrange
            var service = CreateService();
            foreach (var name in BooleanOptionNames)
            {
                typeof(Core.Domain.Service).GetProperty(name)!.SetValue(service, name == onlyTrue);
            }

            InstallServiceOptions? captured = null;
            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            foreach (var name in BooleanOptionNames)
            {
                var actual = (bool)typeof(InstallServiceOptions).GetProperty(name)!.GetValue(captured)!;
                Assert.True(name == onlyTrue == actual, $"{name} was forwarded as {actual} when only {onlyTrue} was set.");
            }
        }

        [Fact]
        public async Task Install_ForwardsPreserveServiceStateAndThePreservedStartupType()
        {
            // Arrange (#8384)
            var service = CreateService();
            service.PreserveServiceState = true;
            service.PreservedStartupType = ServiceStartType.AutomaticDelayedStart;

            InstallServiceOptions? captured = null;
            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            Assert.True(captured!.PreserveServiceState);
            Assert.Equal(ServiceStartType.AutomaticDelayedStart, captured.PreservedStartupType);
        }

        [Fact]
        public async Task Install_ReturnsFailure_WhenServiceManagerReturnsFailure()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Failed to install service."));

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to install service.", result.ErrorMessage);
            _serviceManagerMock.Verify(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Install_WithWrapperExeDir_HonoursItInDebugAndIgnoresItInRelease()
        {
            // Arrange
            var service = CreateService();
            InstallServiceOptions? captured = null;

            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync(@"C:\customWrapper", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);

#if DEBUG
            Assert.Equal(Path.Combine(@"C:\customWrapper", AppConfig.ServyServiceUIExe), captured!.WrapperExePath);
#else
            Assert.Equal(Path.Combine(AppConfig.ProgramDataPath, AppConfig.ServyServiceUIExe), captured!.WrapperExePath);
#endif
        }

        [Fact]
        public async Task Install_WithRunAsLocalSystem_DoesNotForwardCredentials()
        {
            // Arrange
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "LocalSystemService",
                ExecutablePath = @"C:\real.exe",
                RunAsLocalSystem = true,
                UserAccount = @".\user",
                Password = "secretPassword"
            };

            InstallServiceOptions? captured = null;
            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            Assert.Null(captured!.Username);
            Assert.Null(captured.Password);
        }

        [Fact]
        public async Task Install_ShouldCallServiceManagerWithCorrectArguments_NoWrapperExe()
        {
            // Arrange
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "TestService",
                ExecutablePath = @"C:\real.exe",
                EnableSizeRotation = true,
                RotationSize = 10,
                EnableHealthMonitoring = true,
                RecoveryAction = RecoveryAction.RestartService
            };

            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.Is<InstallServiceOptions>(o =>
                    o.ServiceName == service.Name &&
                    o.EnableSizeRotation == true &&
                    o.RotationSizeInBytes == AppConfig.ToBytes(Math.Max(1, service.RotationSize)) &&
                    o.EnableHealthMonitoring == true &&
                    o.RecoveryAction == service.RecoveryAction &&

                    // Fallback must resolve to the UI wrapper exe, never the CLI variant.
                    !string.IsNullOrWhiteSpace(o.WrapperExePath) &&
                    o.WrapperExePath.Contains(AppConfig.ServyServiceUIExe) &&
                    o.WrapperExePath.IndexOf(".CLI", StringComparison.OrdinalIgnoreCase) == -1
                ), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success())
                .Verifiable();

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify();
        }

        [Fact]
        public async Task Install_WithZeroRotationSize_ClampsToMinimumOneMegabyte()
        {
            // Arrange
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "TestServiceZeroSize",
                ExecutablePath = @"C:\real.exe",
                EnableSizeRotation = true,
                RotationSize = 0, // Lower bounds target value to test the Math.Max floor clamp logic
                EnableHealthMonitoring = true,
                RecoveryAction = RecoveryAction.RestartService
            };

            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.Is<InstallServiceOptions>(o =>
                    o.ServiceName == service.Name &&
                    o.EnableSizeRotation == true &&
                    o.RotationSizeInBytes == AppConfig.ToBytes(Math.Max(1, service.RotationSize)) && // Should compute to 1 MB in bytes
                    o.EnableHealthMonitoring == true &&
                    o.RecoveryAction == service.RecoveryAction
                ), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success())
                .Verifiable();

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify();
        }

        [Fact]
        public async Task Install_ShouldCallServiceManagerWithCorrectArguments_IsCLI()
        {
            // Arrange
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "TestService",
                ExecutablePath = @"C:\real.exe"
            };

            _serviceManagerMock
                 .Setup(s => s.InstallServiceAsync(It.Is<InstallServiceOptions>(o =>
                     o.ServiceName == service.Name &&
                     o.WrapperExePath != null && o.WrapperExePath.Contains(".CLI")
                 ), It.IsAny<CancellationToken>()))
                 .ReturnsAsync(OperationResult.Success())
                 .Verifiable();

            // Act
            var result = await service.InstallAsync(isCLI: true, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify();
        }

        [Fact]
        public async Task Install_ShouldHandleNullStartupDirectoryAndExecutablePath()
        {
            // Arrange
            var service = new Core.Domain.Service(_serviceManagerMock.Object)
            {
                Name = "TestService",
                ExecutablePath = null!,
                StartupDirectory = null
            };

            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.Is<InstallServiceOptions>(o =>
                    o.ServiceName == service.Name &&
                    o.RealExePath == null &&
                    o.StartupDirectory == null &&
                    o.RealArgs == string.Empty
                ), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success())
                .Verifiable();

            // Act
            var result = await service.InstallAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify();
        }

        [Fact]
        public async Task Uninstall_ShouldCallServiceManager()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.UninstallServiceAsync("TestService", It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.UninstallAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify(s => s.UninstallServiceAsync("TestService", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Uninstall_ReturnsFailure_WhenServiceManagerReturnsFailure()
        {
            // Arrange
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.UninstallServiceAsync("TestService", It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Failed to uninstall service."));

            // Act
            var result = await service.UninstallAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to uninstall service.", result.ErrorMessage);
            _serviceManagerMock.Verify(s => s.UninstallServiceAsync("TestService", It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Cancellation token forwarding

        [Fact]
        public async Task StartStopRestartUninstall_ForwardTheCallersToken()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            var service = CreateService();
            _serviceManagerMock.Setup(s => s.StartServicePreservingStateAsync("TestService", true, token)).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(s => s.StopServicePreservingStateAsync("TestService", true, token)).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(s => s.RestartServicePreservingStateAsync("TestService", true, token)).ReturnsAsync(OperationResult.Success());
            _serviceManagerMock.Setup(s => s.UninstallServiceAsync("TestService", token)).ReturnsAsync(OperationResult.Success());

            // Act
            await service.StartAsync(token);
            await service.StopAsync(token);
            await service.RestartAsync(token);
            await service.UninstallAsync(token);

            // Assert - an exact token, not It.IsAny: a hand-over that passes default matches none of these.
            _serviceManagerMock.Verify(s => s.StartServicePreservingStateAsync("TestService", true, token), Times.Once);
            _serviceManagerMock.Verify(s => s.StopServicePreservingStateAsync("TestService", true, token), Times.Once);
            _serviceManagerMock.Verify(s => s.RestartServicePreservingStateAsync("TestService", true, token), Times.Once);
            _serviceManagerMock.Verify(s => s.UninstallServiceAsync("TestService", token), Times.Once);
        }

        [Fact]
        public async Task Install_ForwardsTheCallersToken()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            var service = CreateService();
            _serviceManagerMock
                .Setup(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), token))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await service.InstallAsync(cancellationToken: token);

            // Assert
            Assert.True(result.IsSuccess);
            _serviceManagerMock.Verify(s => s.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), token), Times.Once);
        }

        [Fact]
        public void GetStatusAndIsInstalled_ForwardTheCallersToken()
        {
            // Arrange
            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            var service = CreateService();

            // Act
            service.GetStatus(token);
            service.IsInstalled(token);

            // Assert
            _serviceManagerMock.Verify(s => s.GetServiceStatus("TestService", token), Times.Once);
            _serviceManagerMock.Verify(s => s.IsServiceInstalled("TestService", token), Times.Once);
        }

        #endregion
    }
}
