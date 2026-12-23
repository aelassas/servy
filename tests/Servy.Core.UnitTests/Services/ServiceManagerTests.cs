using Moq;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.ServiceDependencies;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Core.UnitTests.Services
{
    [Collection(LoggerCollection.Name)] // the install failures are asserted through the static Logger
    public class ServiceManagerTests : IDisposable
    {
        /// <summary>
        /// The SCM dependency list of a service configured with no dependencies: every Servy service depends on the
        /// Servy host service.
        /// </summary>
        private static readonly string HostOnlyDependencies = ServiceDependenciesParser.ParseWithRequired(null, AppConfig.ServyHostServiceName);

        private readonly Mock<IServiceControllerWrapper> _mockController;
        private readonly Mock<IServiceControllerProvider> _mockServiceControllerProvider;
        private readonly Mock<IWindowsServiceApi> _mockWindowsServiceApi;
        private readonly Mock<IWin32ErrorProvider> _mockWin32ErrorProvider;
        private readonly Mock<IServiceRepository> _mockServiceRepository;
        private readonly FakeServiceHandles _handles = new FakeServiceHandles();
        private ServiceManager _serviceManager;

        public ServiceManagerTests()
        {
            _mockController = new Mock<IServiceControllerWrapper>();
            _mockServiceControllerProvider = new Mock<IServiceControllerProvider>();
            _mockWindowsServiceApi = new Mock<IWindowsServiceApi>();
            _mockWin32ErrorProvider = new Mock<IWin32ErrorProvider>();
            _mockServiceRepository = new Mock<IServiceRepository>();

            _serviceManager = new ServiceManager(_ =>
            _mockController.Object,
            _mockServiceControllerProvider.Object,
            _mockWindowsServiceApi.Object,
            _mockWin32ErrorProvider.Object,
            _mockServiceRepository.Object
            );
        }

        [Fact]
        public void Constructor_NullControllerFactory_ThrowsArgumentNullException()
        {
            // Arrange
            // The other four dependencies come from the fixture mocks.

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => new ServiceManager(
                null!,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object));

            // Assert
            Assert.Equal("controllerFactory", exception.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceControllerProvider_ThrowsArgumentNullException()
        {
            // Arrange
            // The other four dependencies come from the fixture mocks.

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => new ServiceManager(
                _ => _mockController.Object,
                null!,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object));

            // Assert
            Assert.Equal("serviceControllerProvider", exception.ParamName);
        }

        [Fact]
        public void Constructor_NullWindowsServiceApi_ThrowsArgumentNullException()
        {
            // Arrange
            // The other four dependencies come from the fixture mocks.

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => new ServiceManager(
                _ => _mockController.Object,
                _mockServiceControllerProvider.Object,
                null!,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object));

            // Assert
            Assert.Equal("windowsServiceApi", exception.ParamName);
        }

        [Fact]
        public void Constructor_NullWin32ErrorProvider_ThrowsArgumentNullException()
        {
            // Arrange
            // The other four dependencies come from the fixture mocks.

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => new ServiceManager(
                _ => _mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                null!,
                _mockServiceRepository.Object));

            // Assert
            Assert.Equal("win32ErrorProvider", exception.ParamName);
        }

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange
            // The other four dependencies come from the fixture mocks.

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => new ServiceManager(
                _ => _mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                null!));

            // Assert
            Assert.Equal("serviceRepository", exception.ParamName);
        }

        [Fact]
        public async Task InstallService_OptionsNull_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
                _serviceManager.InstallServiceAsync(null!, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("options", exception.ParamName);
        }

        [Theory]
        [InlineData("", "C:\\Apps\\ServyWrapper.exe", "C:\\Apps\\RealApp.exe")] // Missing ServiceName
        [InlineData("TestService", "", "C:\\Apps\\RealApp.exe")]                // Missing WrapperExePath
        [InlineData("TestService", "C:\\Apps\\ServyWrapper.exe", "")]           // Missing RealExePath
        public async Task InstallService_Throws_ArgumentException(string serviceName, string wrapperExePath, string realExePath)
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                WrapperExePath = wrapperExePath,
                RealExePath = realExePath
            };

            // Act & Assert
            // No native SCManager, mock handles, or 13-argument CreateService mock arrangements
            // are configured here because validation constraints fail and exit before hitting any OS boundaries.
            await Assert.ThrowsAsync<ArgumentException>(() =>
                _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task InstallService_OptionalFieldsOmitted_Succeeds()
        {
            // Arrange
            string serviceName = "TestService";
            string wrapperExePath = @"C:\Apps\Wrapper.exe";
            string realExePath = @"C:\Apps\App.exe";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto
                {
                    Name = serviceName,
                    Description = "desc",
                    ExecutablePath = realExePath,
                    Pid = 123,
                    RunAsLocalSystem = true,
                    UserAccount = null
                });

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               It.IsAny<uint>(),
               It.IsAny<IntPtr>()
               ))
               .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                WrapperExePath = wrapperExePath,
                RealExePath = realExePath,
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchTimeout = 30
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockServiceRepository.Verify(x => x.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        [Fact]
        public async Task InstallService_Returns_Failure_On_Unexpected_Exception()
        {
            // Arrange
            string serviceName = "TestService";
            string wrapperExePath = @"C:\Apps\Wrapper.exe";
            string realExePath = @"C:\Apps\App.exe";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            // Mock an exact name match to bypass the Unicode layout hardening block safely
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto
                {
                    Name = serviceName,
                    Description = "desc",
                    ExecutablePath = realExePath,
                    Pid = 123,
                    RunAsLocalSystem = true,
                    UserAccount = null
                });

            // Standardize signatures with It.IsAny to ensure parameter position shifts don't bypass invocation expectations
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                It.IsAny<string>(),
                It.IsAny<string>(),
                null))
                .Throws(new Exception("Boom!"));

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                WrapperExePath = wrapperExePath,
                RealExePath = realExePath,
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchTimeout = 30
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, "Boom!"), result.ErrorMessage);
        }

        [Fact]
        public async Task InstallService_ReturnsFailure_WhenOpenSCManagerFails()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var invalidScmHandle = new SafeScmHandle(); // IsInvalid = true automatically
            var serviceName = "TestService";

            var options = CreateDefaultInstallOptions(serviceName);

            // Mock database retrieval to bypass update layout mode
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // Force OpenSCManager to return our invalid handle
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(invalidScmHandle);

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(5); // ERROR_ACCESS_DENIED

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, Strings.Msg_ScmOpenFailed), result.ErrorMessage);
            Assert.Contains($"Win32Exception: Failed to open Service Control Manager.", log);
        }

        [Fact]
        public async Task InstallService_ReturnsFailure_WhenCreateServiceFails()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var validScmHandle = _handles.Scm(123);
            var invalidServiceHandle = new SafeServiceHandle(); // IsInvalid = true automatically
            var serviceName = "TestService";

            var options = CreateDefaultInstallOptions(serviceName);

            // Mock database retrieval to bypass update layout mode
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // OpenSCManager succeeds
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(validScmHandle);

            // CreateService fails, returning our invalid handle reference
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                validScmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                It.IsAny<string>(),
                null,
                null))
                .Returns(invalidServiceHandle);

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(5); // ERROR_ACCESS_DENIED

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallCreateServiceFailed, serviceName, 5)), result.ErrorMessage);
            Assert.Contains($"Win32Exception: Failed to create service '{serviceName}'. Win32 error: 5", log);
        }

        private static InstallServiceOptions CreateDefaultInstallOptions(string serviceName)
        {
            return new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                Username = @".\username",
                Password = "password",
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true
            };
        }

        /// <summary>
        /// Builds an <see cref="InstallServiceOptions"/> where every property mapped onto <see cref="ServiceDto"/>
        /// holds a distinct, recognisable value. Distinct values are what make the mapping assertions catch a
        /// crossed pair: identical placeholders would pass even if two adjacent assignments were swapped.
        /// Booleans alternate for the same reason.
        /// </summary>
        private static InstallServiceOptions CreateFullyPopulatedInstallOptions(string serviceName)
        {
            return new InstallServiceOptions
            {
                ServiceName = serviceName,
                DisplayName = "display-name-value",
                Description = "description-value",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real-exe-path.exe",
                StartupDirectory = "startup-directory-value",
                RealArgs = "real-args-value",
                StartType = ServiceStartType.Manual,
                ProcessPriority = ProcessPriority.BelowNormal,
                CpuAffinity = "0,1",
                EnableConsoleUI = true,
                StdoutPath = "stdout-path.log",
                StderrPath = "stderr-path.log",
                EnableSizeRotation = false,
                RotationSizeInBytes = 7 * AppConfig.BytesInMegabyte,
                EnableDateRotation = true,
                DateRotationType = DateRotationType.Weekly,
                MaxRotations = 11,
                UseLocalTimeForRotation = false,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 12,
                MaxFailedChecks = 13,
                RecoveryAction = RecoveryAction.RestartProcess,
                RecoveryOnCleanExit = false,
                MaxRestartAttempts = 14,
                HeartbeatUrl = "https://example.test/heartbeat",
                HeartbeatUrlTimeoutSeconds = 15,
                EnableHeartbeatUrlFlags = true,
                FailureProgramPath = "failure-program-path.exe",
                FailureProgramStartupDirectory = "failure-program-startup-directory",
                FailureProgramExecutableArgs = "failure-program-args-value",
                EnvironmentVariables = "envVar1=envVal1;envVar2=envVal2;",
                AllowOverriddenRuntimeVars = true,
                ServiceDependencies = "DependencyA;DependencyB",
                Username = @".\username-value",
                Password = "password-value",
                PreLaunchExePath = "pre-launch-exe-path.exe",
                PreLaunchStartupDirectory = "pre-launch-startup-directory",
                PreLaunchArgs = "pre-launch-args-value",
                PreLaunchEnvironmentVariables = "preVar1=preVal1;",
                PreLaunchStdoutPath = "pre-launch-stdout-path.log",
                PreLaunchStderrPath = "pre-launch-stderr-path.log",
                PreLaunchTimeout = 16,
                PreLaunchRetryAttempts = 17,
                PreLaunchIgnoreFailure = false,
                PostLaunchExePath = "post-launch-exe-path.exe",
                PostLaunchStartupDirectory = "post-launch-startup-directory",
                PostLaunchArgs = "post-launch-args-value",
                EnableDebugLogs = true,
                StartTimeout = 18,
                StopTimeout = 19,
                PreStopExePath = "pre-stop-exe-path.exe",
                PreStopStartupDirectory = "pre-stop-startup-directory",
                PreStopArgs = "pre-stop-args-value",
                PreStopTimeout = 20,
                PreStopLogAsError = false,
                PostStopExePath = "post-stop-exe-path.exe",
                PostStopStartupDirectory = "post-stop-startup-directory",
                PostStopArgs = "post-stop-args-value",
            };
        }

        /// <summary>
        /// Replaces the manager's clock and poll delay with a virtual clock that advances by the requested
        /// delay on every poll, so a WaitForStatusAsync budget is walked in full without spending wall-clock.
        /// Returns the poll count.
        /// </summary>
        private static Func<int> UseVirtualClock(ServiceManager manager)
        {
            var polls = 0;
            var now = DateTimeOffset.UtcNow;
            manager.UtcNow = () => now;
            manager.DelayAsync = (ms, _) => { polls++; now = now.AddMilliseconds(ms); return Task.CompletedTask; };
            return () => polls;
        }

        /// <summary>
        /// Replaces the manager's clock and poll delay with a virtual clock whose delay cancels
        /// <paramref name="cts"/> on the first poll and then honours the token it was handed, the way
        /// <see cref="Task.Delay(int, CancellationToken)"/> does. A token that never reaches the delay lets the
        /// virtual clock run the loop to its deadline, so the stand-in cannot hang. Returns the poll count.
        /// </summary>
        private static Func<int> UseClockCancelledOnFirstPoll(ServiceManager manager, CancellationTokenSource cts)
        {
            var polls = 0;
            var now = DateTimeOffset.UtcNow;
            manager.UtcNow = () => now;
            manager.DelayAsync = (ms, token) =>
            {
                polls++;
                cts.Cancel();
                token.ThrowIfCancellationRequested();
                now = now.AddMilliseconds(ms);
                return Task.CompletedTask;
            };
            return () => polls;
        }

        /// <summary>
        /// Arranges the native and repository mocks for a successful installation of a service that does not yet
        /// exist, and captures the <see cref="ServiceDto"/> handed to <see cref="IServiceRepository.UpsertAsync"/>.
        /// </summary>
        private Func<ServiceDto?> ArrangeSuccessfulInstallAndCaptureDto()
        {
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                It.IsAny<SafeScmHandle>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IntPtr>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                It.IsAny<SafeServiceHandle>(),
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                It.IsAny<SafeServiceHandle>(),
                It.IsAny<uint>(),
                It.IsAny<IntPtr>()))
                .Returns(true);

            ServiceDto? captured = null;
            _mockServiceRepository.Setup(x => x.UpsertAsync(
                    It.IsAny<ServiceDto>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<CancellationToken>()))
                .Callback<ServiceDto, bool, bool, CancellationToken>((dto, _, _, _) => captured = dto)
                .ReturnsAsync(1);

            return () => captured;
        }

        [Fact]
        public async Task InstallService_PersistsEveryMappedOption_OntoTheServiceDto()
        {
            // Arrange
            var serviceName = "MappingService";
            var capturedDto = ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions(serviceName);

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert - the install itself has to have reached the persistence hop, or the field assertions below
            // would be comparing a DTO that was never built.
            Assert.True(result.IsSuccess);
            var dto = capturedDto();
            Assert.NotNull(dto);

            // Assert - one row per assignment in ServiceManager.InstallServiceAsync's ServiceDto initialiser.
            // The *ExePath / *ExecutablePath, *Args / *Parameters and *Timeout / *TimeoutSeconds families are the
            // ones the compiler cannot check, so each member is pinned to its own value.
            Assert.Equal(serviceName, dto!.Name);
            Assert.Equal("display-name-value", dto.DisplayName);
            Assert.Equal("description-value", dto.Description);
            Assert.Equal("real-exe-path.exe", dto.ExecutablePath);
            Assert.Equal("startup-directory-value", dto.StartupDirectory);
            Assert.Equal("real-args-value", dto.Parameters);
            Assert.Equal((int)ServiceStartType.Manual, dto.StartupType);
            Assert.Equal((int)ProcessPriority.BelowNormal, dto.Priority);
            Assert.Equal("0,1", dto.CpuAffinity);
            Assert.True(dto.EnableConsoleUI);
            Assert.Equal("stdout-path.log", dto.StdoutPath);
            Assert.Equal("stderr-path.log", dto.StderrPath);
            Assert.False(dto.EnableSizeRotation);
            Assert.Equal(7, dto.RotationSize);
            Assert.True(dto.EnableDateRotation);
            Assert.Equal((int)DateRotationType.Weekly, dto.DateRotationType);
            Assert.Equal(11, dto.MaxRotations);
            Assert.False(dto.UseLocalTimeForRotation);
            Assert.True(dto.EnableHealthMonitoring);
            Assert.Equal(12, dto.HeartbeatInterval);
            Assert.Equal(13, dto.MaxFailedChecks);
            Assert.Equal((int)RecoveryAction.RestartProcess, dto.RecoveryAction);
            Assert.False(dto.RecoveryOnCleanExit);
            Assert.Equal(14, dto.MaxRestartAttempts);
            Assert.Equal("https://example.test/heartbeat", dto.HeartbeatUrl);
            Assert.Equal(15, dto.HeartbeatUrlTimeoutSeconds);
            Assert.True(dto.EnableHeartbeatUrlFlags);
            Assert.Equal("failure-program-path.exe", dto.FailureProgramPath);
            Assert.Equal("failure-program-startup-directory", dto.FailureProgramStartupDirectory);
            Assert.Equal("failure-program-args-value", dto.FailureProgramParameters);
            Assert.Equal("envVar1=envVal1;envVar2=envVal2;", dto.EnvironmentVariables);
            Assert.True(dto.AllowOverriddenRuntimeVars);
            Assert.Equal("DependencyA;DependencyB", dto.ServiceDependencies);
            Assert.False(dto.RunAsLocalSystem);
            Assert.Equal(@".\username-value", dto.UserAccount);
            Assert.Equal("password-value", dto.Password);
            Assert.Equal("pre-launch-exe-path.exe", dto.PreLaunchExecutablePath);
            Assert.Equal("pre-launch-startup-directory", dto.PreLaunchStartupDirectory);
            Assert.Equal("pre-launch-args-value", dto.PreLaunchParameters);
            Assert.Equal("preVar1=preVal1;", dto.PreLaunchEnvironmentVariables);
            Assert.Equal("pre-launch-stdout-path.log", dto.PreLaunchStdoutPath);
            Assert.Equal("pre-launch-stderr-path.log", dto.PreLaunchStderrPath);
            Assert.Equal(16, dto.PreLaunchTimeoutSeconds);
            Assert.Equal(17, dto.PreLaunchRetryAttempts);
            Assert.False(dto.PreLaunchIgnoreFailure);
            Assert.Equal("post-launch-exe-path.exe", dto.PostLaunchExecutablePath);
            Assert.Equal("post-launch-startup-directory", dto.PostLaunchStartupDirectory);
            Assert.Equal("post-launch-args-value", dto.PostLaunchParameters);
            Assert.True(dto.EnableDebugLogs);
            Assert.Equal(18, dto.StartTimeout);
            Assert.Equal(19, dto.StopTimeout);
            Assert.Equal("pre-stop-exe-path.exe", dto.PreStopExecutablePath);
            Assert.Equal("pre-stop-startup-directory", dto.PreStopStartupDirectory);
            Assert.Equal("pre-stop-args-value", dto.PreStopParameters);
            Assert.Equal(20, dto.PreStopTimeoutSeconds);
            Assert.False(dto.PreStopLogAsError);
            Assert.Equal("post-stop-exe-path.exe", dto.PostStopExecutablePath);
            Assert.Equal("post-stop-startup-directory", dto.PostStopStartupDirectory);
            Assert.Equal("post-stop-args-value", dto.PostStopParameters);

            // Assert - the preserve-service-state pair (#8384): off and the automatic default unless the options say otherwise
            Assert.False(dto.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.Automatic, dto.PreservedStartupType);
        }

        [Theory]
        [InlineData(0L, 0)]                        // Nothing configured rounds to zero megabytes
        [InlineData(1_048_575L, 0)]                // One byte short of a megabyte truncates to zero, it does not round up
        [InlineData(3_145_728L, 3)]                // Exactly three megabytes
        [InlineData(3_670_016L, 3)]                // Three and a half megabytes truncates towards zero
        public async Task InstallService_ConvertsRotationSizeToWholeTruncatedMegabytes(long rotationSizeInBytes, int expectedRotationSize)
        {
            // Arrange
            var capturedDto = ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("RotationService");
            options.RotationSizeInBytes = rotationSizeInBytes;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert - the persisted column is megabytes, so the byte-valued option crosses a unit boundary here
            Assert.True(result.IsSuccess);
            Assert.Equal(expectedRotationSize, capturedDto()!.RotationSize);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task InstallService_BlankUsername_PersistsRunAsLocalSystem(string? username)
        {
            // Arrange - one source property feeds two DTO fields, and only one of them is a copy
            var capturedDto = ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("LocalSystemService");
            options.Username = username;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            var dto = capturedDto();
            Assert.NotNull(dto);
            Assert.True(dto!.RunAsLocalSystem);
            Assert.Equal(username, dto.UserAccount);
        }

        [Fact]
        public async Task InstallService_NonBlankUsername_PersistsTheAccountAndClearsRunAsLocalSystem()
        {
            // Arrange - the falsifying half of the pair above
            var capturedDto = ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("AccountService");
            options.Username = @".\svc-account";

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            var dto = capturedDto();
            Assert.NotNull(dto);
            Assert.False(dto!.RunAsLocalSystem);
            Assert.Equal(@".\svc-account", dto.UserAccount);
        }

        [Fact]
        public async Task InstallService_CreatesService_AndSetsDescription_WhenServiceDoesNotExist()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var serviceName = "TestService";
            var description = "Test Description";

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.CreateService(
                    It.IsAny<SafeScmHandle>(), // Loose matching to bypass disposed state checks
                    serviceName,
                    serviceName,
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<string>(),
                    null,
                    IntPtr.Zero,
                    HostOnlyDependencies,
                    ServiceAccounts.LocalSystem,
                    null))
                .Returns(() => serviceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(
                    It.IsAny<SafeServiceHandle>(), // Loose matching
                    It.IsAny<uint>(),
                    ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(
                   It.IsAny<SafeServiceHandle>(), // Loose matching
                   It.IsAny<uint>(),
                   It.IsAny<IntPtr>()
                   ))
                .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                EnableSizeRotation = true,
                RotationSizeInBytes = 1024 * 1024,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 30,
                MaxFailedChecks = 3,
                MaxRestartAttempts = 1,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true,
                FailureProgramPath = @"C:\Apps\App\app.exe",
                FailureProgramStartupDirectory = @"C:\Apps\App",
                FailureProgramExecutableArgs = "--arg1 val1",
                PostLaunchExePath = @"C:\Apps\App\app.exe",
                PostLaunchStartupDirectory = @"C:\Apps\App",
                PostLaunchArgs = "--arg1 val1"
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            _mockWindowsServiceApi.Verify(x => x.OpenSCManager(null, null, It.IsAny<uint>()), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.CreateService(It.IsAny<SafeScmHandle>(), serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny), Times.Once);

            // Verify cleanup via SafeHandle state rather than the API mock
            Assert.True(serviceHandle.IsClosed, "Service handle was not disposed.");
            Assert.True(scmHandle.IsClosed, "SCM handle was not disposed.");
        }

        [Theory]
        [InlineData(ServiceStartType.Automatic)]
        [InlineData(ServiceStartType.AutomaticDelayedStart)]
        public async Task InstallService_CallsUpdateServiceConfig_WhenServiceExistsError(ServiceStartType startType)
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "Test Description";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(true);
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>())).Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = startType,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true,
                DisplayName = serviceName
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(serviceHandle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null, It.IsAny<string>()), Times.Once);

            // BUNDLED SCENARIO: ChangeServiceConfig2 is invoked exactly Times.Once in both scenarios
            // because the existing update configuration loop explicitly sets fDelayedAutostart to false
            // for standard Automatic configurations to clear down stale state drift.
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Once);
        }

        [Fact]
        public async Task InstallService_DisabledStartType_MapsToScmDisabled_Succeeds()
        {
            // Arrange
            ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("DisabledStartTypeService");
            options.StartType = ServiceStartType.Disabled;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert - Disabled is the one mapped start type with no other test behind it, and it must
            // reach the SCM unchanged rather than being coerced to Automatic like AutomaticDelayedStart is.
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.CreateService(
                It.IsAny<SafeScmHandle>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                (uint)ServiceStartType.Disabled,
                It.IsAny<uint>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IntPtr>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>()), Times.Once);
        }

        [Theory]
        [InlineData(ServiceStartType.Unknown, "could not be determined")]
        [InlineData((ServiceStartType)99, "Undefined service start type value: 99")]
        public async Task InstallService_UnmappableStartType_ReturnsFailure(ServiceStartType startType, string expectedMessageFragment)
        {
            // Arrange
            ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("UnmappableStartTypeService");
            options.StartType = startType;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert - ToScmStartType throws inside InstallServiceAsync's own try, so an unmappable
            // start type surfaces as a failed OperationResult rather than an escaping exception.
            Assert.False(result.IsSuccess);
            Assert.Contains(expectedMessageFragment, result.ErrorMessage);
        }

        [Fact]
        public async Task InstallService_CallsUpdateServiceConfig2_WhenServiceExistsError()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "Test Description";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(false);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>())).Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);

            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(serviceHandle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null, It.IsAny<string>()), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>()), Times.Once);
        }

        [Fact]
        public async Task InstallService_UpdateExistingService_ReopenForConfigFails_ReturnsFailure()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            uint expectedAccess = SERVICE_CHANGE_CONFIG | SERVICE_READ_CONTROL | SERVICE_WRITE_DAC;

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices())
                .Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            // UpdateServiceConfig opens the service with CHANGE_CONFIG | QUERY_CONFIG and succeeds.
            var updateHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_CONFIG))
                .Returns(updateHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                updateHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                updateHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // ...but the reopen for the pre-shutdown and delayed-auto-start updates, which asks for
            // SERVICE_CHANGE_CONFIG, SERVICE_READ_CONTROL, and SERVICE_WRITE_DAC, fails.
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, expectedAccess))
                .Returns(_handles.Service(0));

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(5);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
            };

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            // The reopen failure surfaces as a failed OperationResult and never reaches the
            // delayed-auto-start update that follows it.
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallOpenServiceForUpdateFailed, serviceName, 5)), result.ErrorMessage);
            Assert.Contains($"Win32Exception: Failed to open service '{serviceName}' for configuration update. Error code: 5", log);
            _mockWindowsServiceApi.Verify(x => x.OpenService(scmHandle, serviceName, expectedAccess), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Never);
        }

        [Fact]
        public async Task InstallService_UpdateExistingService_PreShutdownFails_ReturnsFailure()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices())
                .Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            // UpdateServiceConfig opens the service with CHANGE_CONFIG | QUERY_CONFIG and succeeds.
            var updateHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_CONFIG))
                .Returns(updateHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                updateHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                updateHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // The reopen, which asks for SERVICE_READ_CONTROL and SERVICE_WRITE_DAC as well so that
            // GrantServiceControlRights can edit the service DACL, succeeds this time...
            var reopenHandle = _handles.Service(789);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_READ_CONTROL | SERVICE_WRITE_DAC))
                .Returns(reopenHandle);

            // ...but the pre-shutdown deadline update on the reopened handle fails.
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), It.IsAny<IntPtr>()))
                .Returns(false);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
            };

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            // UpdateServiceConfig has already committed to the SCM, so the failure must be reported
            // rather than swallowed, and the delayed-auto-start update must not run.
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallPreShutdownStateDrift, serviceName)), result.ErrorMessage);
            Assert.Contains($"InvalidOperationException: CRITICAL STATE DRIFT: Failed to update pre-shutdown timeout for existing service '{serviceName}'. Core properties were modified but advanced configurations failed. The Servy database remains un-updated. Run re-installation immediately to prevent shutdown data corruption.", log);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), It.IsAny<IntPtr>()), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Never);
        }

        [Fact]
        public async Task InstallService_UpdateExistingService_DelayedAutoStartFails_ReturnsFailure()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices())
                .Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            // UpdateServiceConfig opens the service with CHANGE_CONFIG | QUERY_CONFIG and succeeds.
            var updateHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_CONFIG))
                .Returns(updateHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                updateHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                updateHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // The reopen, which asks for SERVICE_READ_CONTROL and SERVICE_WRITE_DAC as well so that
            // GrantServiceControlRights can edit the service DACL, succeeds this time...
            var reopenHandle = _handles.Service(789);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_READ_CONTROL | SERVICE_WRITE_DAC))
                .Returns(reopenHandle);

            // ...the pre-shutdown deadline update on the reopened handle succeeds...
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), It.IsAny<IntPtr>()))
                .Returns(true);

            // ...but the delayed auto-start update that follows it fails.
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny))
                .Returns(false);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
            };

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            // UpdateServiceConfig and the pre-shutdown update have already committed to the SCM, so the
            // failure is reported with the state-drift message from the resources.
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallDelayedAutoStartStateDrift, serviceName)), result.ErrorMessage);
            Assert.Contains($"InvalidOperationException: CRITICAL STATE DRIFT: Failed to set delayed auto-start for existing service '{serviceName}'. SCM configuration is now in an inconsistent state and database synchronization was aborted. Please re-run the full installer context to repair.", log);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Once);
        }

        [Fact]
        public async Task InstallService_NewService_OpensWithDaclRightsAndGrantsTheLogOnAccountControl()
        {
            // Arrange
            // f2247267 added SERVICE_READ_CONTROL | SERVICE_WRITE_DAC to the create access mask, so that the
            // DACL grant that follows on the same handle can read and rewrite the security descriptor. The
            // grant receives the trimmed log-on account, not options.Username verbatim.
            ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("AccountService");
            options.Username = @"  .\svc-account  ";
            const uint daclRights = SERVICE_READ_CONTROL | SERVICE_WRITE_DAC;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            // The install has to have reached the grant, or the verifications below would pass vacuously.
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.CreateService(
                It.IsAny<SafeScmHandle>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.Is<uint>(access => (access & daclRights) == daclRights),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IntPtr>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>()), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.GrantServiceControlRights(It.IsAny<SafeServiceHandle>(), @".\svc-account"), Times.Once);
        }

        [Fact]
        public async Task InstallService_NewService_WithoutUsername_GrantsLocalSystemControl()
        {
            // Arrange
            // A blank username defaults the log-on account to LocalSystem, and the grant has to receive that
            // default rather than the blank string it was derived from.
            ArrangeSuccessfulInstallAndCaptureDto();
            var options = CreateFullyPopulatedInstallOptions("DefaultAccountService");
            options.Username = "   ";
            options.Password = null;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.GrantServiceControlRights(It.IsAny<SafeServiceHandle>(), ServiceAccounts.LocalSystem), Times.Once);
        }

        [Fact]
        public async Task InstallService_UpdateExistingService_GrantsTheLogOnAccountControlOnTheReopenedHandle()
        {
            // Arrange
            // The update path has its own copy of the grant, on the handle reopened with SERVICE_READ_CONTROL
            // and SERVICE_WRITE_DAC. The grant runs before the pre-shutdown deadline update, so the known
            // arrangement in which that update fails is enough to observe it.
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices())
                .Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            var updateHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_CONFIG))
                .Returns(updateHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                updateHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                updateHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            var reopenHandle = _handles.Service(789);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_READ_CONTROL | SERVICE_WRITE_DAC))
                .Returns(reopenHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(reopenHandle, It.IsAny<uint>(), It.IsAny<IntPtr>()))
                .Returns(false);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            // The reopen happened, so the grant below is observed on a handle the update path really opened.
            _mockWindowsServiceApi.Verify(x => x.OpenService(scmHandle, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_READ_CONTROL | SERVICE_WRITE_DAC), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.GrantServiceControlRights(reopenHandle, ServiceAccounts.LocalSystem), Times.Once);

            // The pre-shutdown update that follows the grant still fails, which is what this arrangement pins
            // elsewhere; asserting it here keeps the test honest about the path it actually walked.
            Assert.False(result.IsSuccess);
        }

        [Fact]
        public async Task InstallService_RequestPreShutdownTimeout()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "";
            var gMSA = @"TEST\gMSA$";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                gMSA,
                null))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // Capture the marshalled pre-shutdown deadline; the pointer is only valid for the
            // duration of the call, so it has to be read inside the callback
            uint capturedTimeoutMs = 0;
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               SERVICE_CONFIG_PRESHUTDOWN_INFO,
               It.IsAny<IntPtr>()))
               .Callback((SafeServiceHandle handle, uint infoLevel, IntPtr info) =>
                   capturedTimeoutMs = Marshal.PtrToStructure<SERVICE_PRE_SHUTDOWN_INFO>(info).dwPreshutdownTimeout)
               .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.AutomaticDelayedStart,
                ProcessPriority = ProcessPriority.Normal,
                Username = gMSA,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true,
                PreStopExePath = @"C:\Apps\pre-stop.exe"
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, gMSA, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), SERVICE_CONFIG_PRESHUTDOWN_INFO, It.IsAny<IntPtr>()), Times.Once);

            // The deadline the SCM is given must include the pre-stop hook, since PreStopExePath is set
            var expectedTimeoutMs = (uint)ServiceHelper.CalculateStopTimeout(
                options.StopTimeout,
                null,
                options.PreStopTimeout,
                floorOverride: AppConfig.ScmStopTimeoutFloorSeconds) * AppConfig.MillisecondsPerSecond;

            Assert.Equal(expectedTimeoutMs, capturedTimeoutMs);
        }

        [Theory]
        [InlineData(120, null, @"C:\Apps\pre-stop.exe", 120, 20)] // configured stop timeout above the 60 s floor
        [InlineData(19, 200, @"C:\Apps\pre-stop.exe", 200, 20)]   // recorded stop duration outlasts floor and configured value
        [InlineData(120, null, null, 120, 0)]                      // no pre-stop hook: PreStopTimeout must not count
        public async Task InstallService_PreShutdownDeadline_UsesStopTimeoutPreviousStopAndPreStopHook(
            int stopTimeout, int? previousStopTimeout, string? preStopExePath, int expectedBaselineSeconds, int expectedPreStopSeconds)
        {
            // Arrange
            const string serviceName = "DeadlineService";
            ArrangeSuccessfulInstallAndCaptureDto();

            // The stored row carries the stop duration the wrapper recorded for the running service
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName, RunAsLocalSystem = true, PreviousStopTimeout = previousStopTimeout });

            // The pointer is only valid during the call, so the struct is read inside the callback
            uint capturedTimeoutMs = 0;
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                    It.IsAny<SafeServiceHandle>(),
                    SERVICE_CONFIG_PRESHUTDOWN_INFO,
                    It.IsAny<IntPtr>()))
                .Callback((SafeServiceHandle handle, uint infoLevel, IntPtr info) =>
                    capturedTimeoutMs = Marshal.PtrToStructure<SERVICE_PRE_SHUTDOWN_INFO>(info).dwPreshutdownTimeout)
                .Returns(true);

            var options = CreateFullyPopulatedInstallOptions(serviceName);
            options.Username = null;
            options.Password = null;
            options.StopTimeout = stopTimeout;
            options.PreStopExePath = preStopExePath;
            options.PreStopTimeout = 20;

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            var expectedSeconds = expectedBaselineSeconds + AppConfig.ScmTimeoutBufferSeconds + expectedPreStopSeconds;
            Assert.Equal((uint)expectedSeconds * AppConfig.MillisecondsPerSecond, capturedTimeoutMs);
        }

        [Fact]
        public async Task InstallService_UpdatePath_RegistersPreShutdownDeadlineFromRecordedStopDuration()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            // CreateService returns an invalid handle and the service is listed: the existing-service update path runs
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(_handles.Service(0));

            _mockWindowsServiceApi.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo> { new WindowsServiceInfo { ServiceName = serviceName } });

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(true);
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>())).Returns(true);

            // The stored row carries the stop duration the wrapper recorded for the running service
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName, RunAsLocalSystem = true, PreviousStopTimeout = 200 });

            // The pointer is only valid during the call, so the struct is read inside the callback
            uint capturedTimeoutMs = 0;
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                    serviceHandle,
                    SERVICE_CONFIG_PRESHUTDOWN_INFO,
                    It.IsAny<IntPtr>()))
                .Callback((SafeServiceHandle handle, uint infoLevel, IntPtr info) =>
                    capturedTimeoutMs = Marshal.PtrToStructure<SERVICE_PRE_SHUTDOWN_INFO>(info).dwPreshutdownTimeout)
                .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                DisplayName = serviceName,
                Description = "Test Description",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.Automatic,
                ProcessPriority = ProcessPriority.Normal,
                StopTimeout = 19,
                PreStopExePath = null
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(serviceHandle, SERVICE_CONFIG_PRESHUTDOWN_INFO, It.IsAny<IntPtr>()), Times.Once);

            // 200 s recorded stop duration + 15 s SCM buffer + no pre-stop hook, in milliseconds
            Assert.Equal(215_000u, capturedTimeoutMs);
        }

        [Fact]
        public async Task InstallService_RequestPreShutdownTimeout_Error()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(false);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               It.IsAny<uint>(),
               It.IsAny<IntPtr>()
               ))
               .Returns(false);

            // The service is already registered in the SCM when pre-shutdown configuration fails,
            // so the rollback has to delete it again
            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.AutomaticDelayedStart,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchIgnoreFailure = true
            };

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallPreShutdownRollback, serviceName)), result.ErrorMessage);
            Assert.Contains($"InvalidOperationException: Failed to enable pre-shutdown for service '{serviceName}' during installation. Rolling back creation.", log);

            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, ServiceAccounts.LocalSystem, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>()), Times.Once);

            // The created service must not be left behind as an SCM orphan
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        [Fact]
        public async Task InstallService_DelayedAutoStart()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "Test Description";
            var gMSA = @"TEST\gMSA$";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                gMSA,
                null))
                .Returns(serviceHandle);

            // Setup OpenService for UpdateServiceConfig

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               It.IsAny<uint>(),
               ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
               .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                It.IsAny<SafeServiceHandle>(),
                It.IsAny<uint>(),
                It.IsAny<IntPtr>()
                ))
                .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.AutomaticDelayedStart,
                ProcessPriority = ProcessPriority.Normal,
                Username = gMSA
            };

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, serviceName, serviceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, HostOnlyDependencies, gMSA, null), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Once);
        }

        [Fact]
        public async Task InstallService_DelayedAutoStart_Error()
        {
            // Arrange
            using var french = new UiCultureScope("fr"); // the dialog text is French, the log text must stay English
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "Test Description";

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            var serviceHandle = _handles.Service(456);
            _mockWindowsServiceApi.Setup(x => x.CreateService(
                scmHandle,
                serviceName,
                It.IsAny<string>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null))
                .Returns(serviceHandle);

            // Setup OpenService for UpdateServiceConfig
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            // Simulate failure when setting delayed auto-start
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny))
                .Returns(false);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               It.IsAny<uint>(),
               ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
               .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
               It.IsAny<SafeServiceHandle>(),
               It.IsAny<uint>(),
               It.IsAny<IntPtr>()
               ))
               .Returns(true);

            // The service is already registered in the SCM when delayed auto-start configuration
            // fails, so the rollback has to delete it again
            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(true);

            var options = new InstallServiceOptions
            {
                ServiceName = serviceName,
                Description = description,
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe",
                StartupDirectory = "workingDir",
                RealArgs = "args",
                StartType = ServiceStartType.AutomaticDelayedStart,
                ProcessPriority = ProcessPriority.Normal,
                PreLaunchExePath = "pre-launch.exe",
                PreLaunchStartupDirectory = "preLaunchDir",
                PreLaunchArgs = "preLaunchArgs",
                PreLaunchEnvironmentVariables = "var1=val1;var2=val2;",
                PreLaunchStdoutPath = "pre-launch-stdout.log",
                PreLaunchStderrPath = "pre-launch-stderr.log",
                PreLaunchTimeout = 30,
                PreLaunchRetryAttempts = 0,
                PreLaunchIgnoreFailure = true
            };

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.InstallServiceAsync(options, cancellationToken: TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, serviceName, string.Format(Strings.Msg_InstallDelayedAutoStartRollback, serviceName)), result.ErrorMessage);
            Assert.Contains($"InvalidOperationException: Failed to set delayed auto-start for service '{serviceName}' during installation. Rolling back creation.", log);

            _mockWindowsServiceApi.Verify(x => x.CreateService(
                scmHandle,
                serviceName,
                serviceName,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                null,
                IntPtr.Zero,
                HostOnlyDependencies,
                ServiceAccounts.LocalSystem,
                null), Times.Once);

            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(
                It.IsAny<SafeServiceHandle>(),
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Once);

            // The created service must not be left behind as an SCM orphan
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        #region InstallService Async Unicode Case-Variance and Recovery Tests

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_SuccessfullyPurgesLegacyVariant()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ", // Target casing layout
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto
            {
                Name = "serviceä", // Distinct Ordinal variant existing in DB
                Description = "Legacy Service Description String Layout"
            };

            // Only the first value is consumed: the pre-install check in InstallServiceAsync is the only read with
            // decrypt: true. UninstallServiceAsync reads "serviceä" with decrypt: false, set up below, and the post-uninstall
            // lookup in InstallServiceAsync reads "serviceÄ" with decrypt: false, so it gets Moq's default null.
            _mockServiceRepository
                .SetupSequence(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord)   // The pre-install check
                .ReturnsAsync(legacyDbRecord)   // Never reached
                .ReturnsAsync((ServiceDto?)null); // Never reached

            // The record UninstallServiceAsync reads for the legacy variant
            _mockServiceRepository
                .Setup(x => x.GetByNameAsync("serviceä", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            // Simulate that the Windows SCM currently registers the lowercase variant name
            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

            // Setup handles and dependencies needed to let UninstallServiceAsync pass cleanly
            var scmHandle = _handles.Scm(123);
            var legacyServiceHandle = _handles.Service(456);
            var targetServiceHandle = _handles.Service(789);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(scmHandle, "serviceä", It.IsAny<uint>()))
                .Returns(legacyServiceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.DeleteService(legacyServiceHandle))
                .Returns(true);

            // Setup mock targets for installing the new capitalized layout record
            _mockWindowsServiceApi
                .Setup(x => x.CreateService(scmHandle, options.ServiceName, options.ServiceName, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null))
                .Returns(targetServiceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(targetServiceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>()))
                .Returns(true);

            // Mock IServiceControllerWrapper for quick stopping transition loops inside UninstallServiceAsync
            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.SetupGet(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            // Verify that DeleteService was programmatically forced onto the lower-case legacy variant string name
            _mockWindowsServiceApi.Verify(x => x.OpenService(scmHandle, "serviceä", It.IsAny<uint>()), Times.Once);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(legacyServiceHandle), Times.Once);

            // Verify that OpenSCManager / CreateService proceeded forward for the target string casing configuration
            _mockWindowsServiceApi.Verify(x => x.CreateService(scmHandle, "serviceÄ", "serviceÄ", It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null), Times.Once);
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_NotInstalledInScm_DeletesStaleDbRowDirectly()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ", // Target casing layout
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto
            {
                Name = "serviceä", // Stale, differently-cased DB record
                Description = "Stale Legacy Service Description"
            };

            // The initial check in InstallServiceAsync returns the existing stale DB record with different casing. It is
            // the only read with decrypt: true; the post-delete lookup reads with decrypt: false and gets Moq's default null.
            _mockServiceRepository
                .SetupSequence(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord)
                .ReturnsAsync((ServiceDto?)null);

            // Simulate SCM returning no matching services (OS side is already gone / not installed)
            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(Array.Empty<WindowsServiceInfo>());

            // Setup SCM handles for creating the service with the new target casing
            var scmHandle = _handles.Scm(123);
            var targetServiceHandle = _handles.Service(789);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.CreateService(
                    scmHandle,
                    options.ServiceName,
                    options.ServiceName,
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<uint>(),
                    It.IsAny<string>(),
                    null,
                    IntPtr.Zero,
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    null))
                .Returns(targetServiceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(targetServiceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi
                .Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>()))
                .Returns(true);

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                // Act
                var result = await _serviceManager.InstallServiceAsync(options, cts.Token);

                // Assert
                Assert.True(result.IsSuccess);

                // Verify the target branch execution: _serviceRepository.DeleteAsync was called for the stale DB record name ("serviceä")
                _mockServiceRepository.Verify(
                    x => x.DeleteAsync("serviceä", cts.Token),
                    Times.Once);

                // Verify UninstallServiceAsync was NOT invoked via SCM OpenService calls
                _mockWindowsServiceApi.Verify(
                    x => x.OpenService(It.IsAny<SafeScmHandle>(), "serviceä", It.IsAny<uint>()),
                    Times.Never);

                // Verify CreateService and UpsertAsync were executed for the new cased name ("serviceÄ")
                _mockWindowsServiceApi.Verify(
                    x => x.CreateService(
                        scmHandle,
                        "serviceÄ",
                        "serviceÄ",
                        It.IsAny<uint>(),
                        It.IsAny<uint>(),
                        It.IsAny<uint>(),
                        It.IsAny<uint>(),
                        It.IsAny<string>(),
                        null,
                        IntPtr.Zero,
                        It.IsAny<string>(),
                        It.IsAny<string>(),
                        null),
                    Times.Once);

                _mockServiceRepository.Verify(
                    x => x.UpsertAsync(
                        It.Is<ServiceDto>(d => d.Name == "serviceÄ"),
                        false,
                        false,
                        cts.Token),
                    Times.Once);
            }
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_StaleRowDeleteThrows_ReturnsFailure()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            _mockServiceRepository
                .Setup(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "serviceä" });

            // OS side already gone -> the else branch
            _mockWindowsServiceApi.Setup(x => x.GetServices()).Returns(Array.Empty<WindowsServiceInfo>());

            _mockServiceRepository
                .Setup(x => x.DeleteAsync("serviceä", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Database is locked."));

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains("Database is locked.", result.ErrorMessage);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_StaleCasingVariantRowDropFailed, "serviceä", "Database is locked."), result.ErrorMessage);

            // The install must not have proceeded past the failed cleanup.
            _mockWindowsServiceApi.Verify(x => x.CreateService(
                It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(),
                It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null), Times.Never);
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_StaleRowDeleteCancelled_Rethrows()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            _mockServiceRepository
                .Setup(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "serviceä" });

            using (var cts = new CancellationTokenSource())
            {
                // OS side already gone -> the else branch. Cancelling from the installed-check
                // callback leaves the token live for InstallServiceAsync's own entry guard and
                // cancelled by the time the else branch observes it; cancelling before the call
                // would be intercepted at the top of InstallServiceAsync and the casing-variant
                // cleanup would never run at all.
                _mockWindowsServiceApi
                    .Setup(x => x.GetServices())
                    .Callback(() => cts.Cancel())
                    .Returns(Array.Empty<WindowsServiceInfo>());

                _mockServiceRepository
                    .Setup(x => x.DeleteAsync("serviceä", It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new OperationCanceledException(cts.Token));

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    _serviceManager.InstallServiceAsync(options, cts.Token));

                Assert.True(cts.IsCancellationRequested);

                // The rethrow must not be converted into a failure result by the sibling catch.
                _mockServiceRepository.Verify(
                    x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                    Times.Never);
            }
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_UninstallCancelled_Rethrows()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            _mockServiceRepository
                .Setup(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "serviceä" });

            using (var cts = new CancellationTokenSource())
            {
                // OS side still registered -> the if branch, where UninstallServiceAsync observes
                // the cancelled token and rethrows.
                _mockWindowsServiceApi
                    .Setup(x => x.GetServices())
                    .Callback(() => cts.Cancel())
                    .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    _serviceManager.InstallServiceAsync(options, cts.Token));

                Assert.True(cts.IsCancellationRequested);

                // The rethrow must not be converted into a failure result by the sibling catch below it.
                _mockServiceRepository.Verify(
                    x => x.UpsertAsync(It.IsAny<ServiceDto>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                    Times.Never);
            }
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_UninstallFails_ReturnsOperationFailure()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto { Name = "serviceä" };

            _mockServiceRepository
                .Setup(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            // The record UninstallServiceAsync reads for the legacy variant
            _mockServiceRepository
                .Setup(x => x.GetByNameAsync("serviceä", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

            var scmHandle = _handles.Scm(123);
            var legacyServiceHandle = _handles.Service(456);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(scmHandle, "serviceä", It.IsAny<uint>()))
                .Returns(legacyServiceHandle);

            // Force DeleteService to fail, simulating locked file assets or SCM driver blocks
            _mockWindowsServiceApi
                .Setup(x => x.DeleteService(legacyServiceHandle))
                .Returns(false);

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(1072); // ERROR_SERVICE_MARKED_FOR_DELETE

            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.SetupGet(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            var deleteFailure = string.Format(Strings.Msg_UninstallDeleteServiceFailed, "serviceä", 1072);
            Assert.Equal(string.Format(Strings.Msg_LegacyCasingVariantUnregisterFailed, "serviceä", deleteFailure), result.ErrorMessage);

            // Verify execution short-circuited and never reached target creation phase
            _mockWindowsServiceApi.Verify(x => x.CreateService(It.IsAny<SafeScmHandle>(), "serviceÄ", It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null), Times.Never);
        }

        [Fact]
        public async Task InstallService_UnicodeCasingVariance_UninstallReturnsFailure_PropagatesUnregisterError()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto { Name = "serviceä" };

            _mockServiceRepository
                .Setup(x => x.GetByNameAsync(options.ServiceName, true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

            // Force OpenSCManager to trigger a severe structural exception during step evaluations
            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Throws(new InvalidOperationException("Fatal SCM Memory Corruption."));

            // Act
            var result = await _serviceManager.InstallServiceAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The unregister failure wraps the uninstall failure; both come from the localized resources
            var uninstallFailure = string.Format(Strings.Msg_UninstallServiceFailed, "serviceä", "Fatal SCM Memory Corruption.");
            Assert.Equal(string.Format(Strings.Msg_LegacyCasingVariantUnregisterFailed, "serviceä", uninstallFailure), result.ErrorMessage);
        }

        [Fact]
        public async Task InstallService_UserCancellationDuringCreation_TriggersDatabaseRecovery()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto { Name = "serviceä", Description = "Recoverable Metadata Payload" };

            // Only the first value is consumed: the pre-install check in InstallServiceAsync is the only read with
            // decrypt: true. The read inside UninstallServiceAsync uses decrypt: false, set up below.
            _mockServiceRepository
                .SetupSequence(x => x.GetByNameAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord)  // The pre-install check
                .ReturnsAsync(legacyDbRecord)  // Never reached
                .ReturnsAsync((ServiceDto?)null); // Never reached

            // The record UninstallServiceAsync reads for the legacy variant
            _mockServiceRepository
                .Setup(x => x.GetByNameAsync("serviceä", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

            var scmHandle = _handles.Scm(123);
            var legacyServiceHandle = _handles.Service(456);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(scmHandle, "serviceä", It.IsAny<uint>()))
                .Returns(legacyServiceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.DeleteService(legacyServiceHandle))
                .Returns(true);

            // Mock IServiceControllerWrapper for quick stopping transition loops inside UninstallServiceAsync
            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.SetupGet(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            // Allow OpenSCManager to pass cleanly so uninstallation completes.
            // Trip the cancellation token inside CreateService to simulate a user cancel mid-installation phase.
            using (var cts = new CancellationTokenSource())
            {
                _mockWindowsServiceApi
                    .Setup(x => x.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null))
                    .Callback(() => cts.Cancel())
                    .Throws(new OperationCanceledException(cts.Token));

                // Act & Assert
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    _serviceManager.InstallServiceAsync(options, cts.Token));

                // Verify recovery logic executed: legacyDroppedFromDb was true, meaning UpsertAsync was called to restore backup
                _mockServiceRepository.Verify(x => x.UpsertAsync(
                    It.Is<ServiceDto>(d => d.Name == "serviceä" && d.Description == "Recoverable Metadata Payload"),
                    false,
                    false,
                    It.IsAny<CancellationToken>()), Times.Once);
            }
        }

        [Fact]
        public async Task InstallService_UnexpectedException_DatabaseRecoveryThrows_ReturnsFailureResultWithoutPanic()
        {
            // Arrange
            var options = new InstallServiceOptions
            {
                ServiceName = "serviceÄ",
                WrapperExePath = "wrapper.exe",
                RealExePath = "real.exe"
            };

            var legacyDbRecord = new ServiceDto
            {
                Name = "serviceä",
                Description = "Backup Payload Bound for Catastrophic Recovery Failure"
            };

            // Only the first value is consumed: the pre-install check in InstallServiceAsync is the only read with
            // decrypt: true. The read inside UninstallServiceAsync uses decrypt: false, set up below.
            _mockServiceRepository
                .SetupSequence(x => x.GetByNameAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord)  // The pre-install check
                .ReturnsAsync(legacyDbRecord)  // Never reached
                .ReturnsAsync((ServiceDto?)null); // Never reached

            // CRITICAL: Force the recovery restoration pass to fail catastrophically
            _mockServiceRepository
                .Setup(x => x.UpsertAsync(It.IsAny<ServiceDto>(), false, false, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Database disk image is corrupt or file descriptor leaked."));

            // The record UninstallServiceAsync reads for the legacy variant
            _mockServiceRepository
                .Setup(x => x.GetByNameAsync("serviceä", false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legacyDbRecord);

            _mockWindowsServiceApi
                .Setup(x => x.GetServices())
                .Returns(new[] { new WindowsServiceInfo { ServiceName = "serviceä" } });

            var scmHandle = _handles.Scm(123);
            var legacyServiceHandle = _handles.Service(456);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(scmHandle, "serviceä", It.IsAny<uint>()))
                .Returns(legacyServiceHandle);

            _mockWindowsServiceApi
                .Setup(x => x.DeleteService(legacyServiceHandle))
                .Returns(true);

            // Mock IServiceControllerWrapper to complete uninstallation loop evaluations immediately
            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.SetupGet(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            // Force an unexpected native engine exception inside CreateService to route into the catch-all block
            _mockWindowsServiceApi
                .Setup(x => x.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), null, IntPtr.Zero, It.IsAny<string>(), It.IsAny<string>(), null))
                .Throws(new Exception("SCM structural allocation failure."));

            // Act
            // Execute the action inside Record.ExceptionAsync EXACTLY ONCE and capture the direct output payload object ref
            OperationResult? result = null;
            var exception = await Record.ExceptionAsync(async () =>
            {
                result = await _serviceManager.InstallServiceAsync(options, TestContext.Current.CancellationToken);
            });

            // Assert
            // 1. Verify that the runtime completely suppressed the database recovery exception (returns null)
            Assert.Null(exception);

            // 2. Verify that the result object is populated and contains the wrapped operational failure information
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallServiceFailed, options.ServiceName, "SCM structural allocation failure."), result.ErrorMessage);

            // 3. Verify that the database recovery pipeline made exactly one isolated recovery push attempt
            _mockServiceRepository.Verify(x => x.UpsertAsync(
                It.Is<ServiceDto>(d => d.Name == "serviceä" && d.Description == "Backup Payload Bound for Catastrophic Recovery Failure"),
                false,
                false,
                It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        [Fact]
        public void UpdateServiceConfig_Succeeds_WhenServiceIsOpenedAndConfigChanged()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var serviceName = "TestService";
            var description = "Updated Description";
            var binPath = "binaryPath";

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                It.IsAny<string>()))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // Act & Assert
            // A null display name must be coerced to the service name, not forwarded as NULL:
            // NULL is Win32 for "leave the current value unchanged", which would preserve a stale
            // display name instead of resetting it.
            _serviceManager.UpdateServiceConfig(
                scmHandle,
                serviceName,
                description,
                binPath,
                ServiceStartType.Automatic,
                null,
                null,
                null,
                null
            );

            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                serviceName),
                Times.Once);

            // An explicit display name that differs from the service name must be forwarded unchanged.
            var displayName = "My Display Name";

            _serviceManager.UpdateServiceConfig(
                scmHandle,
                serviceName,
                description,
                binPath,
                ServiceStartType.Automatic,
                null,
                null,
                null,
                displayName
            );

            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                displayName),
                Times.Once);

            // The guard is IsNullOrWhiteSpace, not IsNullOrEmpty, so a blank display name is coerced too.
            _serviceManager.UpdateServiceConfig(
                scmHandle,
                serviceName,
                description,
                binPath,
                ServiceStartType.Automatic,
                null,
                null,
                null,
                "   "
            );

            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                serviceName),
                Times.Exactly(2));
        }

        [Fact]
        public void UpdateServiceConfig_Throws_WhenOpenServiceFails()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceName = "TestService";
            var description = "Updated Description";
            var binPath = "binaryPath";

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(_handles.Service(0));

            // Act
            var exception = Assert.Throws<Win32Exception>(() =>
                _serviceManager.UpdateServiceConfig(
                    scmHandle,
                    serviceName,
                    description,
                    binPath,
                    ServiceStartType.Automatic,
                    null,
                    null,
                    null,
                    null
                    )
            );

            // Assert
            Assert.Equal(Strings.Msg_InstallOpenExistingServiceFailed, exception.Message);
            Assert.Equal("Failed to open existing service.", exception.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public void UpdateServiceConfig_Throws_WhenChangeServiceConfigFails()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var serviceName = "TestService";
            var description = "Updated Description";
            var binPath = "binaryPath";

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            // The SUT coerces a null displayName to the service name before calling, so the last
            // argument is matched on that coerced value rather than on null.
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                serviceName))
                .Returns(false);

            // Act
            var exception = Assert.Throws<Win32Exception>(() =>
                _serviceManager.UpdateServiceConfig(
                    scmHandle,
                    serviceName,
                    description,
                    binPath,
                    ServiceStartType.Automatic,
                    null,
                    null,
                    null,
                    null
                    )
            );

            // Assert
            // The message comes from the resources, and the log keeps the English text
            Assert.Equal(Strings.Msg_InstallUpdateServiceConfigFailed, exception.Message);
            Assert.Equal("Failed to update service config.", exception.Data[NativeMethodsHelpers.LogMessageDataKey]);

            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                binPath,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                serviceName), Times.Once);
        }
        [Fact]
        public void SetServiceDescription_AlwaysCallsChangeServiceConfig2_EvenWhenDescriptionIsNullOrEmpty()
        {
            // Arrange
            var serviceHandle = _handles.Service(456);

            // The underlying Windows API should be called unconditionally to allow passing
            // empty or null pointers down to clean or reset stale description registry settings.
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(true);

            // Act
            _serviceManager.SetServiceDescription(serviceHandle, null);
            _serviceManager.SetServiceDescription(serviceHandle, "");

            // Assert
            // Pin the contract: verify exactly two distinct structural calls were marshaled downstream
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig2(
                serviceHandle,
                It.IsAny<uint>(),
                ref It.Ref<SERVICE_DESCRIPTION>.IsAny),
                Times.Exactly(2));
        }

        [Fact]
        public void SetServiceDescription_Throws_WhenChangeServiceConfig2Fails()
        {
            // Arrange
            var serviceHandle = _handles.Service(456);
            var description = "desc";

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig2(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Returns(false);

            // Act
            var exception = Assert.Throws<Win32Exception>(() => _serviceManager.SetServiceDescription(serviceHandle, description));

            // Assert
            Assert.Equal(Strings.Msg_InstallSetDescriptionFailed, exception.Message);
            Assert.Equal("Failed to set service description.", exception.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public async Task UninstallService_ReturnsFalse_WhenOpenSCManagerFails()
        {
            // Arrange
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(_handles.Scm(0));

            // Act
            var result = await _serviceManager.UninstallServiceAsync("ServiceName", TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Strings.Msg_ScmOpenFailed, result.ErrorMessage);
        }

        [Fact]
        public async Task UninstallServiceAsync_WhenOpenServiceThrowsException_ReturnsFailureResult()
        {
            // Arrange
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(_handles.Scm(2));

            _mockWindowsServiceApi.Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Throws(new Win32Exception("Boom!"));

            // Act
            var result = await _serviceManager.UninstallServiceAsync("ServiceName", TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Contains("Boom!", result.ErrorMessage);
        }

        [Fact]
        public async Task UninstallService_ReturnsFalse_WhenOpenServiceFails()
        {
            // Arrange
            var scmHandle = _handles.Scm(123);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "ServiceName", It.IsAny<uint>()))
                .Returns(_handles.Service(0));

            // A code other than ERROR_SERVICE_DOES_NOT_EXIST must not reach the orphan repair below
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(5); // ERROR_ACCESS_DENIED

            // Act
            var result = await _serviceManager.UninstallServiceAsync("ServiceName", TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UninstallOpenServiceFailed, "ServiceName", 5), result.ErrorMessage);
            _mockServiceRepository.Verify(r => r.DeleteAsync("ServiceName", It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task UninstallService_ScmEntryMissing_DbRowExists_DeletesRowAndSucceeds()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(_handles.Service(0));

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockServiceRepository.Setup(x => x.DeleteAsync(serviceName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockServiceRepository.Verify(r => r.DeleteAsync(serviceName, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task UninstallService_ScmEntryMissing_NoDbRow_ReturnsDoesNotExistFailure()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(_handles.Service(0));

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ServiceNotFoundDetailed, serviceName), result.ErrorMessage);
            _mockServiceRepository.Verify(r => r.DeleteAsync(serviceName, It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task UninstallService_ReturnsFalse_WhenDeleteServiceFails()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(false);

            // Mock IServiceControllerWrapper to simulate service stopping quickly
            var mockController = new Mock<IServiceControllerWrapper>();

            var statusSequence = new Queue<ServiceControllerStatus>(new[]
            {
                ServiceControllerStatus.Running,
                ServiceControllerStatus.Stopped
            });

            mockController.Setup(c => c.Refresh())
                .Callback(() =>
                {
                    if (statusSequence.Count > 1) // keep Stopped as last state
                        statusSequence.Dequeue();
                });

            mockController.Setup(c => c.Status)
                .Returns(() => statusSequence.Peek());

            // Setup the factory to return this mock controller
            _serviceManager = new ServiceManager(
                svcName => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
                );

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
        }

        [Fact]
        public async Task UninstallService_StopsAndDeletesServiceSuccessfully()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(true);

            // Mock IServiceControllerWrapper to simulate service stopping quickly
            var mockController = new Mock<IServiceControllerWrapper>();

            var statusSequence = new Queue<ServiceControllerStatus>(new[]
            {
                ServiceControllerStatus.Running,
                ServiceControllerStatus.Stopped
            });

            mockController.Setup(c => c.Refresh())
                .Callback(() =>
                {
                    if (statusSequence.Count > 1) // keep Stopped as last state
                        statusSequence.Dequeue();
                });

            mockController.Setup(c => c.Status)
                .Returns(() => statusSequence.Peek());

            // Setup the factory to return this mock controller
            _serviceManager = new ServiceManager(
                svcName => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
                );

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            // Running -> Stopped resolves on the pre-loop Refresh, so the wait loop never iterates.
            // The first Status read is the check for a start in progress.
            mockController.Verify(c => c.Refresh(), Times.Once);
            mockController.Verify(c => c.Status, Times.Exactly(2));
        }

        [Fact]
        public async Task UninstallService_Succeeds_WhenServiceIsAlreadyStopped()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
                .Returns(true);

            // The service is already stopped, so the stop command fails with ERROR_SERVICE_NOT_ACTIVE.
            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(false);

            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error())
                .Returns(Errors.ERROR_SERVICE_NOT_ACTIVE);

            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(true);

            // Already 'Stopped', so the wait loop resolves on the pre-loop Refresh
            var mockController = new Mock<IServiceControllerWrapper>();

            mockController.Setup(c => c.Refresh());

            mockController.Setup(c => c.Status)
                .Returns(ServiceControllerStatus.Stopped);

            // Setup the factory to return this mock controller
            _serviceManager = new ServiceManager(
                svcName => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
                );

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            // The already-stopped case is the expected one: the failed stop command must not abort the uninstall.
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        [Fact]
        public async Task UninstallService_StopsAndDeletesServiceSuccessfully_WithPolling()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(
                serviceHandle,
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(true);

            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle))
                .Returns(true);

            // Mock the IServiceControllerWrapper to simulate service stopping over time
            var mockController = new Mock<IServiceControllerWrapper>();

            // Initial status is Running (or any other non-Stopped)
            var statusSequence = new Queue<ServiceControllerStatus>(new[]
            {
                ServiceControllerStatus.Running,
                ServiceControllerStatus.Paused,
                ServiceControllerStatus.Stopped
            });

            // On Refresh(), dequeue one status if available
            mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (statusSequence.Count > 0)
                    statusSequence.Dequeue();
            });

            // Status returns current status or Stopped if none left
            mockController.Setup(c => c.Status)
                .Returns(() => statusSequence.Count > 0 ? statusSequence.Peek() : ServiceControllerStatus.Stopped);

            // Setup the factory to return the mock controller
            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            // Three states means the wait loop must iterate once past the pre-loop Refresh,
            // which is the only thing that distinguishes this test from its plain sibling.
            // The first Status read is the check for a start in progress.
            mockController.Verify(sc => sc.Refresh(), Times.Exactly(2));
            mockController.Verify(sc => sc.Status, Times.Exactly(3));
        }

        [Fact]
        public async Task UninstallService_ReturnsFailureAndSkipsDelete_WhenServiceDoesNotStopWithinTimeout()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(true);

            // The service never reaches Stopped, so the wait loop runs to the end of its budget.
            // The database row sets no stop timeout, so the budget is CalculateStopTimeout(null, null, 0), i.e. the
            // 5s floor plus the 15s SCM buffer, polled every 500 ms. The clock and the delay are
            // both substituted below, so the loop still walks the whole budget one poll interval
            // at a time and still leaves through the same timeout arm, in milliseconds of
            // wall-clock instead of the ~20s this test used to spend waiting for real time.
            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.Setup(c => c.Refresh());
            mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            UseVirtualClock(_serviceManager);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            var expectedTimeout = ServiceHelper.CalculateStopTimeout(null, null, ServiceHelper.ResolvePreStopTimeout(null));
            Assert.Equal(string.Format(Strings.Msg_UninstallStopTimeout, serviceName, expectedTimeout), result.ErrorMessage);

            // The abort-before-delete guarantee this branch exists for: the SCM start type must
            // stay untouched and the service must not be deleted while it is still stopping.
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(
                It.IsAny<SafeServiceHandle>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<uint>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IntPtr>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>()), Times.Never);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
        }

        [Fact]
        public async Task UninstallService_StartPending_WaitsForRunningBeforeSendingStop()
        {
            // Arrange: the service is still starting; the SCM refuses every control until it is Running
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var status = ServiceControllerStatus.StartPending;
            var statusAtStop = new List<ServiceControllerStatus>();

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (status == ServiceControllerStatus.StartPending) status = ServiceControllerStatus.Running;
            });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);
            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(() =>
                {
                    statusAtStop.Add(status);
                    if (status != ServiceControllerStatus.Running) return false;
                    status = ServiceControllerStatus.Stopped;
                    return true;
                });
            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle)).Returns(true);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert: the stop is sent once, after the service reached Running, and the service is deleted
            Assert.True(result.IsSuccess);
            Assert.Equal(new[] { ServiceControllerStatus.Running }, statusAtStop);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        [Fact]
        public async Task UninstallService_StartPendingNeverSettles_ReturnsTheStopTimeoutMessageWithoutSendingStop()
        {
            // Arrange: the service never leaves StartPending, so the wait for Running runs to the end of the
            // stop budget; the virtual clock walks that budget without spending real time
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var expectedTimeout = ServiceHelper.CalculateStopTimeout(null, null, 0);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert: the timeout message, with neither the stop nor the delete sent
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UninstallStopTimeout, serviceName, expectedTimeout), result.ErrorMessage);
            _mockWindowsServiceApi.Verify(x => x.ControlService(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny), Times.Never);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
        }

        [Fact]
        public async Task UninstallService_StartPendingEndsStopped_DeletesWithoutWaitingOutTheStopBudget()
        {
            // Arrange: the service fails during its start and is Stopped by the first refresh; Stopped is a state it
            // cannot leave by itself, so the wait for Running must end there instead of walking the stop budget
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);
            var status = ServiceControllerStatus.StartPending;

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            var polls = UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() => status = ServiceControllerStatus.Stopped);
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);
            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny)).Returns(false);
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(Errors.ERROR_SERVICE_NOT_ACTIVE);
            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle)).Returns(true);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert: deleted without a single poll delay, so the stop budget was never walked
            Assert.True(result.IsSuccess);
            Assert.Equal(0, polls());
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        [Fact]
        public async Task UninstallService_CancelledDuringThePoll_RethrowsAndSkipsDelete()
        {
            // Arrange
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(scmHandle);

            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>()))
                .Returns(serviceHandle);

            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny))
                .Returns(true);

            // The service never reaches Stopped, so the wait loop reaches its poll delay, where the
            // cancelling stand-in below ends it.
            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.Setup(c => c.Refresh());
            mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            _serviceManager = new ServiceManager(
                name => mockController.Object,
                _mockServiceControllerProvider.Object,
                _mockWindowsServiceApi.Object,
                _mockWin32ErrorProvider.Object,
                _mockServiceRepository.Object
            );

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.UninstallServiceAsync(serviceName, cts.Token));

                // Assert: the cancellation ends the stop wait on the first poll, before anything is deleted
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockWindowsServiceApi.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
            }
        }

        [Fact]
        public async Task UninstallService_CancelledWhileWaitingOutAStartInProgress_RethrowsWithoutSendingStop()
        {
            // Arrange: the service never leaves StartPending, so the uninstall waits for Running before sending the stop
            var serviceName = "ServiceName";
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.UninstallServiceAsync(serviceName, cts.Token));

                // Assert: the cancellation ends the pre-stop wait on the first poll; neither the stop nor the delete is sent
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockWindowsServiceApi.Verify(x => x.ControlService(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny), Times.Never);
                _mockWindowsServiceApi.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
            }
        }

        /// <summary>
        /// Arranges an installed, stopped service without a Servy record. Its stop, start-type change and delete all succeed.
        /// </summary>
        /// <param name="serviceName">The name of the service.</param>
        /// <returns>The handle the service is opened with.</returns>
        private SafeServiceHandle ArrangeUninstallWithoutRecord(string serviceName)
        {
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            _mockServiceRepository.Setup(x => x.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ServiceDto?)null);
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);
            _mockWindowsServiceApi.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny)).Returns(true);
            _mockWindowsServiceApi.Setup(x => x.ChangeServiceConfig(serviceHandle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(),
                null, null, IntPtr.Zero, null, null, null, null)).Returns(true);
            _mockWindowsServiceApi.Setup(x => x.DeleteService(serviceHandle)).Returns(true);

            return serviceHandle;
        }

        /// <summary>
        /// Arranges the command line the Service Control Manager reports for a service, through the two-pass query.
        /// </summary>
        /// <param name="serviceHandle">The handle the service is opened with.</param>
        /// <param name="commandLine">The command line the service is registered with.</param>
        private void ArrangeServiceCommandLine(SafeServiceHandle serviceHandle, string commandLine)
        {
            // As the SCM does, the string is placed in the same buffer, right behind the structure
            int structSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            var text = (commandLine + "\0").ToCharArray();
            int totalSize = structSize + text.Length * sizeof(char);

            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(serviceHandle, It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    bytesNeeded = totalSize;
                    if (buf == IntPtr.Zero)
                        return false; // Win32 size-probe behavior

                    var textPtr = IntPtr.Add(buf, structSize);
                    Marshal.StructureToPtr(new QUERY_SERVICE_CONFIG { lpBinaryPathName = textPtr }, buf, false);
                    Marshal.Copy(text, 0, textPtr, text.Length);
                    return true;
                }));
        }

        /// <summary>
        /// Verifies that an uninstall sent no stop, no start-type change and no delete, and removed no record.
        /// </summary>
        private void VerifyServiceLeftUntouched()
        {
            _mockWindowsServiceApi.Verify(x => x.ControlService(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_STATUS>.IsAny), Times.Never);
            _mockWindowsServiceApi.Verify(x => x.ChangeServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
            _mockServiceRepository.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData(@"C:\Windows\System32\spoolsv.exe")]
        [InlineData(@"""C:\Tools\Other.exe"" ""C:\ProgramData\Servy\Servy.Service.exe""")] // a wrapper as an argument only
        [InlineData("")]
        public async Task UninstallService_ForeignServiceWithoutRecord_IsLeftUntouched(string commandLine)
        {
            // Arrange
            var serviceName = "Spooler";
            var serviceHandle = ArrangeUninstallWithoutRecord(serviceName);
            ArrangeServiceCommandLine(serviceHandle, commandLine);

            // Act
            var (result, log) = await LogCapture.RunAsync(() => _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ServiceNotInRepository, serviceName), result.ErrorMessage);
            Assert.Contains($"Service '{serviceName}' has no Servy record and does not run a Servy wrapper. It is left untouched.", log);
            VerifyServiceLeftUntouched();
        }

        [Theory]
        [InlineData(@"""C:\ProgramData\Servy\" + AppConfig.ServyServiceUIFileName + @".exe"" ""MyService""")]
        [InlineData(@"C:\ProgramData\Servy\" + AppConfig.ServyServiceCLIFileName + ".exe MyService")]
        [InlineData(@"""C:/Program Files/Servy/" + AppConfig.ServyServiceCLIFileName + @".EXE"" ""MyService""")]
        public async Task UninstallService_LostRecordOfAServyWrapper_StillRemovesTheService(string commandLine)
        {
            // Arrange
            var serviceName = "MyService";
            var serviceHandle = ArrangeUninstallWithoutRecord(serviceName);
            ArrangeServiceCommandLine(serviceHandle, commandLine);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);

            // Without SERVICE_QUERY_CONFIG on the handle the SCM refuses to report the executable
            _mockWindowsServiceApi.Verify(x => x.OpenService(It.IsAny<SafeScmHandle>(), serviceName,
                It.Is<uint>(access => (access & SERVICE_QUERY_CONFIG) != 0)), Times.Once);
        }

        [Theory]
        [InlineData(AppConfig.OtherBuildServiceUIExe)]
        [InlineData(AppConfig.OtherBuildServiceCLIExe)]
        public async Task UninstallService_LostRecordOfTheOtherBuildsWrapper_IsRemovedToo(string wrapperExe)
        {
            // Arrange
            var serviceName = "MyService";
            var serviceHandle = ArrangeUninstallWithoutRecord(serviceName);
            ArrangeServiceCommandLine(serviceHandle, $@"""C:\ProgramData\Servy\{wrapperExe}"" ""{serviceName}""");

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockWindowsServiceApi.Verify(x => x.DeleteService(serviceHandle), Times.Once);
        }

        [Fact]
        public async Task UninstallService_UnreadableConfigurationWithoutRecord_FailsAndDeletesNothing()
        {
            // Arrange: the size probe of the configuration query is denied, so the executable stays unknown
            var serviceName = "MyService";
            const int accessDenied = 5;
            ArrangeUninstallWithoutRecord(serviceName);
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(accessDenied);

            // Act
            var result = await _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UninstallServiceFailed, serviceName, new Win32Exception(accessDenied).Message), result.ErrorMessage);
            VerifyServiceLeftUntouched();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task UninstallService_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => _serviceManager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public async Task StartService_ShouldReturnTrue_WhenAlreadyRunning()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Start(), Times.Never);
        }

        [Fact]
        public async Task StartService_HandsTheCallersTokenToTheRepositoryLookup()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                // Act
                var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: cts.Token);

                // Assert: a token that neither default nor CancellationToken.None equals
                Assert.True(result.IsSuccess);
                _mockServiceRepository.Verify(r => r.GetByNameAsync("TestService", false, cts.Token), Times.Once);
            }
        }

        [Theory]
        [InlineData(null, 5)]                          // no pre-launch hook configured
        [InlineData(@"C:\Apps\pre-launch.exe", null)]  // pre-launch hook configured
        public async Task StartService_ShouldStartAndPollUntilRunning(string? preLaunchExecutablePath, int? startTimeout)
        {
            // Arrange
            var serviceName = "TestService";

            // We simulate the progression:
            // 1. Initial check (Stopped), then Start moves the service to StartPending
            // 2. First refresh, before the loop (still StartPending) -> one poll
            // 3. Second refresh, inside the loop (Running) -> Loop exits
            var status = ServiceControllerStatus.Stopped;
            var refreshes = 0;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Start()).Callback(() => status = ServiceControllerStatus.StartPending);
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (++refreshes == 2) status = ServiceControllerStatus.Running;
            });

            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto
                {
                    Name = serviceName,
                    StartTimeout = startTimeout,
                    PreLaunchExecutablePath = preLaunchExecutablePath
                });

            // Act
            var result = await _serviceManager.StartServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            // Verify the native Start command was issued
            _mockController.Verify(c => c.Start(), Times.Once);

            // One Refresh before the loop, one inside it - the progression above pins the count
            _mockController.Verify(c => c.Refresh(), Times.Exactly(2));
        }

        [Fact]
        public async Task StartService_ShouldReturnFalse_WhenServiceNotInDB()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(null as ServiceDto);

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            _mockController.Verify(c => c.Start(), Times.Never);
        }

        [Fact]
        public async Task StartService_ServiceNotInDB_ReturnsTheNotInRepositoryResourceMessage()
        {
            // Arrange
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(null as ServiceDto);

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the message shown in the desktop app comes from the localized resources
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ServiceNotInRepository, "TestService"), result.ErrorMessage);
        }

        [Fact]
        public async Task StartService_ControllerThrows_ReturnsTheStartFailedResourceMessage()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Throws(new InvalidOperationException("Boom!"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService", StartTimeout = 10 });

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the message shown in the desktop app comes from the localized resources
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_StartServiceFailed, "TestService", "Boom!"), result.ErrorMessage);
        }

        [Fact]
        public async Task RestartService_StopFails_ReturnsTheRestartFailedResourceMessageWrappingTheStopMessage()
        {
            // Arrange: the stop half fails because the service is not in the repository
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(null as ServiceDto);
            var stopMessage = string.Format(Strings.Msg_ServiceNotInRepository, "TestService");

            // Act
            var result = await _serviceManager.RestartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the message shown in the desktop app comes from the localized resources
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_RestartServiceFailed, "TestService", stopMessage), result.ErrorMessage);
            _mockController.Verify(c => c.Start(), Times.Never);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task StartService_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => _serviceManager.StartServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public async Task StartService_ShouldReturnFailure_WhenServiceNeverReachesRunning()
        {
            // Arrange
            var serviceName = "TestService";

            // The service accepts Start but never leaves StartPending, so the wait loop runs to the
            // end of its budget. With no StartTimeout configured that budget is
            // CalculateStartTimeout(null, 0, 0) - the start floor plus the SCM buffer - polled every
            // 500 ms. Substituting the clock and the delay keeps every one of those polls and the
            // same timeout arm while spending no real time on them; this test used to wait 45s.
            var expectedTimeout = ServiceHelper.CalculateStartTimeout(null, 0, 0);

            UseVirtualClock(_serviceManager);

            // Stopped when the method looks, StartPending once Start has been sent
            var status = ServiceControllerStatus.Stopped;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Start()).Callback(() => status = ServiceControllerStatus.StartPending);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            // Act
            var result = await _serviceManager.StartServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_StartServiceTimeout, serviceName, expectedTimeout), result.ErrorMessage);

            // The command was issued: the failure is the deadline expiring, not a skipped Start
            _mockController.Verify(c => c.Start(), Times.Once);
        }

        [Fact]
        public async Task StartService_StoppedDuringStart_ReturnsTheStartFailedMessageWithoutWaitingOutTheStartBudget()
        {
            // Arrange: Start is accepted and the service is StartPending at the first refresh, then fails during its
            // start and is Stopped at the second; Stopped is a state it cannot leave by itself, so the wait for
            // Running must end there instead of walking the start budget and reporting a timeout
            var serviceName = "TestService";
            var status = ServiceControllerStatus.Stopped;
            var refreshes = 0;

            var polls = UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Start()).Callback(() => status = ServiceControllerStatus.StartPending);
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (++refreshes >= 2) status = ServiceControllerStatus.Stopped;
            });
            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            // Act
            var result = await _serviceManager.StartServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the start-failed message with the localized reason, not the timeout message
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_StartServiceFailed, serviceName, Strings.Msg_ServiceStoppedDuringStart), result.ErrorMessage);

            // One poll delay, the one between the two refreshes, so the start budget was never walked
            Assert.Equal(1, polls());
            _mockController.Verify(c => c.Start(), Times.Once);
        }

        [Fact]
        public async Task StartService_ShouldRethrow_WhenTokenIsAlreadyCancelled()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                // The cancellation arm rethrows; the generic catch below it would have converted the
                // cancellation into a Failure result instead.
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    _serviceManager.StartServiceAsync("TestService", cancellationToken: cts.Token));
            }
        }

        [Fact]
        public async Task StartService_CancelledDuringThePoll_Rethrows()
        {
            // Arrange: Stopped when the method looks, StartPending once Start has been sent
            var status = ServiceControllerStatus.Stopped;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Start()).Callback(() => status = ServiceControllerStatus.StartPending);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.StartServiceAsync("TestService", cancellationToken: cts.Token));

                // Assert: the cancellation ends the wait on the first poll instead of running to the timeout
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockController.Verify(c => c.Start(), Times.Once);
            }
        }

        [Fact]
        public async Task StartService_CancelledWhileWaitingOutAStopInProgress_Rethrows()
        {
            // Arrange: the service never leaves StopPending, so Start waits for Stopped before sending Start
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StopPending);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.StartServiceAsync("TestService", cancellationToken: cts.Token));

                // Assert: the cancellation ends the pre-start wait on the first poll, and Start is never sent
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockController.Verify(c => c.Start(), Times.Never);
            }
        }

        [Fact]
        public async Task StartService_AlreadyStartPending_JoinsTheStartWithoutSendingStart()
        {
            // Arrange: the service is already starting; the SCM refuses a second Start with
            // ERROR_SERVICE_ALREADY_RUNNING, which ServiceController raises as InvalidOperationException
            var status = ServiceControllerStatus.StartPending;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() => status = ServiceControllerStatus.Running);
            _mockController.Setup(c => c.Start()).Throws(new InvalidOperationException("already running"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the start in progress is waited out to Running and no second Start is sent
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Start(), Times.Never);
        }

        [Fact]
        public async Task StartService_StopPending_WaitsForStoppedBeforeSendingStart()
        {
            // Arrange: the service is still stopping; the SCM refuses Start until it has stopped
            var status = ServiceControllerStatus.StopPending;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (status == ServiceControllerStatus.StopPending) status = ServiceControllerStatus.Stopped;
            });
            _mockController.Setup(c => c.Start()).Callback(() =>
            {
                if (status != ServiceControllerStatus.Stopped) throw new InvalidOperationException("already running");
                status = ServiceControllerStatus.Running;
            });
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: Start is sent once, after the service reached Stopped
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Start(), Times.Once);
        }

        [Fact]
        public async Task StartService_StopPendingNeverSettles_ReturnsTheStartTimeoutMessageWithoutSendingStart()
        {
            // Arrange: the service never leaves StopPending, so the wait for Stopped runs to the end of the
            // start budget; the virtual clock walks that budget without spending real time
            var serviceName = "TestService";
            var expectedTimeout = ServiceHelper.CalculateStartTimeout(null, 0, 0);

            UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StopPending);
            _mockController.Setup(c => c.Start()).Throws(new InvalidOperationException("already running"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            // Act
            var result = await _serviceManager.StartServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the timeout message, not the Start failure the refused command would have produced
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_StartServiceTimeout, serviceName, expectedTimeout), result.ErrorMessage);
            _mockController.Verify(c => c.Start(), Times.Never);
        }

        [Fact]
        public async Task StopService_ShouldReturnTrue_WhenAlreadyStopped()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopService_HandsTheCallersTokenToTheRepositoryLookup()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                // Act
                var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: cts.Token);

                // Assert: a token that neither default nor CancellationToken.None equals
                Assert.True(result.IsSuccess);
                _mockServiceRepository.Verify(r => r.GetByNameAsync("TestService", false, cts.Token), Times.Once);
            }
        }

        [Fact]
        public async Task StopService_ShouldReturnFalse_WhenServiceNotFoundInDB()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(null as ServiceDto);

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            _mockController.Verify(c => c.Stop(), Times.Never);
        }

        [Theory]
        [InlineData(null, 5)]                       // no pre-stop hook configured
        [InlineData(@"C:\Apps\pre-stop.exe", null)] // pre-stop hook configured
        public async Task StopService_ShouldStopAndPollUntilStopped(string? preStopExecutablePath, int? stopTimeout)
        {
            // Arrange
            var serviceName = "TestService";

            // We want the status to be Running the first time it's checked,
            // then Stopped the next time to satisfy the loop.
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running) // Initial check before sc.Stop()
                .Returns(ServiceControllerStatus.Running) // First poll in the while loop
                .Returns(ServiceControllerStatus.Stopped); // Second poll (loop exits)

            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto
                {
                    Name = serviceName,
                    StopTimeout = stopTimeout,
                    PreStopExecutablePath = preStopExecutablePath
                });

            // Act
            var result = await _serviceManager.StopServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            // Verify sc.Stop() was called
            _mockController.Verify(c => c.Stop(), Times.Once);

            // One Refresh before the loop, one inside it - the status sequence above pins the count
            _mockController.Verify(c => c.Refresh(), Times.Exactly(2));
        }

        [Fact]
        public async Task StopService_AlreadyStopPending_JoinsTheStopWithoutSendingStop()
        {
            // Arrange: the service is already stopping; the SCM refuses a second Stop with
            // ERROR_SERVICE_CANNOT_ACCEPT_CTRL, which ServiceController raises as InvalidOperationException
            var status = ServiceControllerStatus.StopPending;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() => status = ServiceControllerStatus.Stopped);
            _mockController.Setup(c => c.Stop()).Throws(new InvalidOperationException("cannot accept control"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the stop in progress is waited out to Stopped and no second Stop is sent
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopService_StartPending_WaitsForRunningBeforeSendingStop()
        {
            // Arrange: the service is still starting; the SCM refuses every control in StartPending with
            // ERROR_SERVICE_CANNOT_ACCEPT_CTRL, which ServiceController raises as InvalidOperationException
            var status = ServiceControllerStatus.StartPending;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (status == ServiceControllerStatus.StartPending) status = ServiceControllerStatus.Running;
                else if (status == ServiceControllerStatus.StopPending) status = ServiceControllerStatus.Stopped;
            });
            _mockController.Setup(c => c.Stop()).Callback(() =>
            {
                if (status != ServiceControllerStatus.Running) throw new InvalidOperationException("cannot accept control");
                status = ServiceControllerStatus.StopPending;
            });
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: Stop is sent once, after the service reached Running
            Assert.True(result.IsSuccess);
            _mockController.Verify(c => c.Stop(), Times.Once);
        }

        [Fact]
        public async Task StopService_StartPendingNeverSettles_ReturnsTheStopTimeoutMessageWithoutSendingStop()
        {
            // Arrange: the service never leaves StartPending, so the wait for Running runs to the end of the
            // stop budget; the virtual clock walks that budget without spending real time
            var serviceName = "TestService";
            var expectedTimeout = ServiceHelper.CalculateStopTimeout(null, null, 0);

            UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);
            _mockController.Setup(c => c.Stop()).Throws(new InvalidOperationException("cannot accept control"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            // Act
            var result = await _serviceManager.StopServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the timeout message, not the Stop failure the refused command would have produced
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_StopServiceTimeout, serviceName, expectedTimeout), result.ErrorMessage);
            _mockController.Verify(c => c.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopService_StartPendingEndsStopped_ReturnsWithoutWaitingOutTheStopBudget()
        {
            // Arrange: the service fails during its start and is Stopped by the first refresh; Stopped is a state it
            // cannot leave by itself, so the wait for Running must end there instead of walking the stop budget
            var status = ServiceControllerStatus.StartPending;

            var polls = UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Refresh()).Callback(() => status = ServiceControllerStatus.Stopped);
            _mockController.Setup(c => c.Stop()).Throws(new InvalidOperationException("cannot accept control"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: success without a single poll delay, so the stop budget was never walked
            Assert.True(result.IsSuccess);
            Assert.Equal(0, polls());
            _mockController.Verify(c => c.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopService_ControllerThrows_ReturnsTheStopFailedResourceMessage()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Throws(new InvalidOperationException("Boom!"));
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService", StopTimeout = 10 });

            // Act
            var result = await _serviceManager.StopServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert: the message shown in the desktop app comes from the localized resources
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_StopServiceFailed, "TestService", "Boom!"), result.ErrorMessage);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task StopService_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => _serviceManager.StopServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public async Task StopService_ShouldReturnFailure_WhenServiceNeverStops()
        {
            // Arrange
            var serviceName = "TestService";

            // The service accepts Stop but stays Running, so the wait loop runs to the end of its
            // budget - CalculateStopTimeout(null, null, 0), the stop floor plus the SCM buffer -
            // polled every 500 ms. Clock and delay are substituted as in the start-timeout sibling
            // above, so the arm is still reached through every poll but without the ~20s wait.
            var expectedTimeout = ServiceHelper.CalculateStopTimeout(null, null, 0);

            UseVirtualClock(_serviceManager);

            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = serviceName });

            // Act
            var result = await _serviceManager.StopServiceAsync(serviceName, cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_StopServiceTimeout, serviceName, expectedTimeout), result.ErrorMessage);

            // The command was issued: the failure is the deadline expiring, not a skipped Stop
            _mockController.Verify(c => c.Stop(), Times.Once);
        }

        [Fact]
        public async Task StopService_ShouldRethrow_WhenTokenIsAlreadyCancelled()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                // The cancellation arm rethrows; the generic catch below it would have converted the
                // cancellation into a Failure result instead.
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    _serviceManager.StopServiceAsync("TestService", cancellationToken: cts.Token));
            }
        }

        [Fact]
        public async Task StopService_CancelledDuringThePoll_Rethrows()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.StopServiceAsync("TestService", cancellationToken: cts.Token));

                // Assert: the cancellation ends the wait on the first poll instead of running to the timeout
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockController.Verify(c => c.Stop(), Times.Once);
            }
        }

        [Fact]
        public async Task StopService_CancelledWhileWaitingOutAStartInProgress_Rethrows()
        {
            // Arrange: the service never leaves StartPending, so Stop waits for Running before sending Stop
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.StartPending);
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var polls = UseClockCancelledOnFirstPoll(_serviceManager, cts);

                // Act
                var ex = await Record.ExceptionAsync(() =>
                    _serviceManager.StopServiceAsync("TestService", cancellationToken: cts.Token));

                // Assert: the cancellation ends the pre-stop wait on the first poll, and Stop is never sent
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(1, polls());
                _mockController.Verify(c => c.Stop(), Times.Never);
            }
        }

        [Fact]
        public async Task RestartService_ShouldStopAndStart_AndRefreshStatus()
        {
            // Arrange
            // Each phase: the entry check sees the settled state (Running, then Stopped), the command moves the
            // service to its pending state, the refresh before the loop still sees it pending (enter loop),
            // and the refresh inside the loop sees it settled (exit loop)
            var status = ServiceControllerStatus.Running;
            var phaseRefreshes = 0;
            _mockController.Setup(c => c.Status).Returns(() => status);
            _mockController.Setup(c => c.Stop()).Callback(() => { status = ServiceControllerStatus.StopPending; phaseRefreshes = 0; });
            _mockController.Setup(c => c.Start()).Callback(() => { status = ServiceControllerStatus.StartPending; phaseRefreshes = 0; });
            _mockController.Setup(c => c.Refresh()).Callback(() =>
            {
                if (++phaseRefreshes == 2)
                    status = status == ServiceControllerStatus.StopPending ? ServiceControllerStatus.Stopped : ServiceControllerStatus.Running;
            });

            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Act
            var result = await _serviceManager.RestartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);

            _mockController.Verify(c => c.Stop(), Times.Once);
            _mockController.Verify(c => c.Start(), Times.Once);

            // Each phase (stop, start) refreshes twice (once pre-loop, once in loop body) -> exactly 4 refreshes
            _mockController.Verify(c => c.Refresh(), Times.Exactly(4));
        }

        [Fact]
        public async Task RestartService_ShouldReturnFalse_WhenStopServiceFails()
        {
            // Arrange
            // Provide a valid service instance lookup from the repository to prevent early lookup exit
            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Service is Running so RestartService proceeds to stop it
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            // Simulate Stop() throwing, which should trigger the catch and return false
            _mockController.Setup(c => c.Stop()).Throws(new Exception("Boom!"));

            // Act
            var result = await _serviceManager.RestartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);

            // Explicitly check that the propagated message originated from the thrown exception,
            // proving that execution successfully targeted the live sc.Stop() intercept wrapper rather than data validation.
            Assert.Contains("Boom!", result.ErrorMessage);
        }

        [Fact]
        public async Task RestartService_ShouldReturnFalse_WhenStartServiceFails()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
               .Returns(ServiceControllerStatus.Running) // 1. Stop Entry
               .Returns(ServiceControllerStatus.Stopped) // 2. Stop Loop Exit
               .Returns(ServiceControllerStatus.Stopped); // 3. Start Entry (Triggers the Start() call)

            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            // Entry check sees "Stopped", so Start() is reached and throws
            _mockController.Setup(c => c.Start()).Throws(new Exception("Boom!"));

            // Act
            var result = await _serviceManager.RestartServiceAsync("TestService", cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            var startMessage = string.Format(Strings.Msg_StartServiceFailed, "TestService", "Boom!");
            Assert.Equal(string.Format(Strings.Msg_RestartServiceFailed, "TestService", startMessage), result.ErrorMessage);

            // Verify that we actually tried to start it before it blew up
            _mockController.Verify(c => c.Start(), Times.Once);
        }

        [Fact]
        public async Task RestartService_HandsTheCallersTokenToTheStopAndTheStartPhase()
        {
            // Arrange
            _mockController.SetupSequence(c => c.Status)
                .Returns(ServiceControllerStatus.Running)  // Stop entry check (proceed to stop)
                .Returns(ServiceControllerStatus.Stopped)  // Stop wait: already stopped, no poll
                .Returns(ServiceControllerStatus.Stopped)  // Start entry check (proceed to start)
                .Returns(ServiceControllerStatus.Running); // Start wait: already running, no poll

            _mockServiceRepository.Setup(r => r.GetByNameAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto { Name = "TestService" });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                // Act
                var result = await _serviceManager.RestartServiceAsync("TestService", cancellationToken: cts.Token);

                // Assert: a token that neither default nor CancellationToken.None equals reaches both phases,
                // each of which looks the service up once with the token it was given
                Assert.True(result.IsSuccess);
                _mockServiceRepository.Verify(r => r.GetByNameAsync("TestService", false, cts.Token), Times.Exactly(2));
            }
        }

        [Fact]
        public void GetServiceStatus_ShouldReturnRunning()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Returns(ServiceControllerStatus.Running);

            // Act
            var result = _serviceManager.GetServiceStatus("TestService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ServiceControllerStatus.Running, result);
        }

        [Fact]
        public void GetServiceStatus_ServiceRemovedMidFlight_ReturnsNull()
        {
            // Arrange
            _mockController.Setup(c => c.Status).Throws<InvalidOperationException>();

            // Act
            var result = _serviceManager.GetServiceStatus("TestService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void GetServiceStatus_UnexpectedError_ReturnsNull()
        {
            // Arrange
            // InvalidCastException is used so the assertion provably exercises the general catch
            // clause and not the InvalidOperationException one above it.
            _mockController.Setup(c => c.Status).Throws(new InvalidCastException("Boom!"));

            // Act
            var result = _serviceManager.GetServiceStatus("TestService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Null(result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GetServiceStatus_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = Assert.Throws<ArgumentException>(() => _serviceManager.GetServiceStatus(serviceName, TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public void IsServiceInstalled_ReturnsTrue_WhenServiceExists()
        {
            // Arrange
            _mockWindowsServiceApi.Setup(p => p.GetServices())
                 .Returns(new[]
                 {
                    new WindowsServiceInfo { ServiceName = "MyService", DisplayName = "My Service" }
                 });

            // Act & Assert
            Assert.True(_serviceManager.IsServiceInstalled("MyService", TestContext.Current.CancellationToken));
        }

        [Fact]
        public void IsServiceInstalled_ReturnsFalse_WhenServiceMissing()
        {
            // Arrange
            _mockWindowsServiceApi.Setup(p => p.GetServices()).Returns(Array.Empty<WindowsServiceInfo>());

            // Act & Assert
            Assert.False(_serviceManager.IsServiceInstalled("MyService", TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void IsServiceInstalled_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = Assert.Throws<ArgumentException>(() => _serviceManager.IsServiceInstalled(serviceName, TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        #region GetServiceStartupType

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GetServiceStartupType_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = Assert.Throws<ArgumentException>(() => _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public void GetServiceStartupType_ShouldThrowOperationCanceledException_WhenTokenIsCancelled()
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                Assert.Throws<OperationCanceledException>(() =>
                    _serviceManager.GetServiceStartupType("AnyService", cts.Token));
            }
        }

        [Theory]
        [InlineData(ServiceStartMode.Automatic, false, ServiceStartType.Automatic)]
        [InlineData(ServiceStartMode.Automatic, true, ServiceStartType.AutomaticDelayedStart)]
        [InlineData(ServiceStartMode.Manual, false, ServiceStartType.Manual)]
        [InlineData(ServiceStartMode.Disabled, false, ServiceStartType.Disabled)]
        [InlineData(ServiceStartMode.Boot, false, ServiceStartType.Unknown)]   // driver, no Servy equivalent
        [InlineData(ServiceStartMode.System, false, ServiceStartType.Unknown)] // driver, no Servy equivalent
        [InlineData((ServiceStartMode)999, false, ServiceStartType.Unknown)]   // Covers 'default'
        public void GetServiceStartupType_ShouldReturnCorrectType_ForAllModes(
            ServiceStartMode nativeMode,
            bool isDelayed,
            ServiceStartType expected)
        {
            // Arrange
            const string serviceName = "TestService";

            // Create the handles to be injected
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);

            // 1. Setup the Mock Controller StartType
            _mockController.Setup(c => c.StartType).Returns(nativeMode);

            // 2. Setup Native API for the "Automatic" branch
            if (nativeMode == ServiceStartMode.Automatic)
            {
                _mockWindowsServiceApi
                    .Setup(api => api.OpenSCManager(null, null, It.IsAny<uint>()))
                    .Returns(() => scmHandle); // Use factory lambda

                _mockWindowsServiceApi
                    .Setup(api => api.OpenService(It.IsAny<SafeScmHandle>(), serviceName, It.IsAny<uint>()))
                    .Returns(() => svcHandle); // Use factory lambda and loose matching

                _mockWindowsServiceApi
                    .Setup(api => api.QueryServiceConfig2(
                        It.IsAny<SafeServiceHandle>(), // Loose matching
                        SERVICE_CONFIG_DELAYED_AUTO_START_INFO, // SERVICE_CONFIG_DELAYED_AUTO_START_INFO
                        ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny,
                        It.IsAny<int>(),
                        out It.Ref<int>.IsAny))
                        .Returns(new QueryConfig2DelayedStartDelegate((SafeServiceHandle h, uint lvl, ref SERVICE_DELAYED_AUTO_START_INFO info, int sz, ref int req) =>
                        {
                            info.fDelayedAutostart = isDelayed;
                            return true;
                        }));
            }

            // Act
            var result = _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(expected, result);

            // Verify cleanup only happens if we entered the native block
            if (nativeMode == ServiceStartMode.Automatic)
            {
                // Verify the handle state itself, since SafeHandle.Dispose() bypasses the mock
                Assert.True(svcHandle.IsClosed, "Service handle was not disposed.");
                Assert.True(scmHandle.IsClosed, "SCM handle was not disposed.");
            }
        }

        [Fact]
        public void GetServiceStartupType_ShouldReturnAutomatic_WhenQueryServiceConfig2Fails()
        {
            // Arrange
            const string serviceName = "TestService";
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);

            // Setup the controller to return Automatic
            _mockController.Setup(c => c.StartType).Returns(ServiceStartMode.Automatic);

            // Setup native handles to succeed using factory lambdas
            _mockWindowsServiceApi
                .Setup(api => api.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => scmHandle);

            _mockWindowsServiceApi
                .Setup(api => api.OpenService(It.IsAny<SafeScmHandle>(), serviceName, It.IsAny<uint>()))
                .Returns(() => svcHandle);

            // THE KEY: Setup QueryServiceConfig2 to return false (ok = false)
            _mockWindowsServiceApi
                .Setup(api => api.QueryServiceConfig2(
                    It.IsAny<SafeServiceHandle>(),
                    SERVICE_CONFIG_DELAYED_AUTO_START_INFO, // SERVICE_CONFIG_DELAYED_AUTO_START_INFO
                    ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny,
                    It.IsAny<int>(),
                    out It.Ref<int>.IsAny))
                .Returns(false);

            // Act
            var result = _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken);

            // Assert
            // It should remain 'Automatic' because the check for 'Delayed' failed
            Assert.Equal(ServiceStartType.Automatic, result);

            // Verify handles are still cleaned up even on P/Invoke failure
            // We check IsClosed because SafeHandle.Dispose() triggers native cleanup
            // that bypasses the Moq interface.
            Assert.True(svcHandle.IsClosed, "Service handle was not disposed.");
            Assert.True(scmHandle.IsClosed, "SCM handle was not disposed.");
        }

        [Fact]
        public void GetServiceStartupType_ShouldReturnAutomatic_WhenExceptionOccurs()
        {
            // Arrange
            _mockController.Setup(c => c.StartType).Returns(ServiceStartMode.Automatic);
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>()))
                    .Throws(new Exception("Native Failure"));

            // Act
            var result = _serviceManager.GetServiceStartupType("AnyService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ServiceStartType.Automatic, result);
        }

        [Fact]
        public void GetServiceStartupType_ShouldFallbackToAutomatic_WhenOpenSCManagerFails()
        {
            // Arrange
            string serviceName = "EventLog";

            // 1. MUST setup the controller mock to return Automatic
            // so the code enters the P/Invoke block you want to test.
            _mockController.Setup(x => x.StartType).Returns(ServiceStartMode.Automatic);

            // 2. Simulate the Native API failure (e.g., Access Denied)
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                    .Returns(_handles.Scm(0));

            // Act
            var result = _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken);

            // Assert
            // It should stay 'Automatic' because the P/Invoke to check for 'Delayed' failed.
            Assert.Equal(ServiceStartType.Automatic, result);

            // Verify we actually tried to open the manager
            _mockWindowsServiceApi.Verify(x => x.OpenSCManager(null, null, It.IsAny<uint>()), Times.Once);
        }

        [Fact]
        public void GetServiceStartupType_ShouldReturnUnknown_WhenStartTypeThrowsUnexpectedException()
        {
            // Arrange
            string serviceName = "FaultyService";
            var expectedException = new Exception("Access Denied");

            // Force the mock to throw when StartType is accessed
            _mockController.Setup(c => c.StartType).Throws(expectedException);

            // Act
            var result = _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ServiceStartType.Unknown, result);
        }

        [Fact]
        public void GetServiceStartupType_ShouldFallbackToAutomatic_WhenOpenServiceFails()
        {
            // Arrange
            const string serviceName = "EventLog";

            _mockController.Setup(x => x.StartType).Returns(ServiceStartMode.Automatic);

            // OpenSCManager succeeds here, unlike the OpenSCManager-fails sibling test...
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(_handles.Scm(1));

            // ...but the OpenService call of the delayed-auto-start probe itself fails.
            _mockWindowsServiceApi.Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), serviceName, SERVICE_QUERY_CONFIG))
                .Returns(_handles.Service(0));

            // Act
            var result = _serviceManager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken);

            // Assert
            // The invalid service handle is a log-only path: the start type MapStartupType already
            // resolved is kept, and nothing throws.
            Assert.Equal(ServiceStartType.Automatic, result);
            _mockWindowsServiceApi.Verify(x => x.OpenService(It.IsAny<SafeScmHandle>(), serviceName, SERVICE_QUERY_CONFIG), Times.Once);
        }

        #endregion

        #region GetAllServices

        [Fact]
        public void GetAllServices_ShouldThrowWin32Exception_WhenSCManagerFailsToOpen()
        {
            // Arrange
            // Branch: scmHandle == IntPtr.Zero
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(_handles.Scm(0));

            // Act & Assert
            Assert.Throws<Win32Exception>(() => _serviceManager.GetAllServices(TestContext.Current.CancellationToken));
        }

        [Fact]
        public void GetAllServices_ShouldReturnEmpty_WhenNoServicesFound()
        {
            // Arrange
            // Branch: Parallel.ForEach with empty list
            _mockServiceControllerProvider.Setup(x => x.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(_handles.Scm(1));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(result);
        }

        [Theory]
        [InlineData(ServiceControllerStatus.Running, ServiceStatus.Running)]
        [InlineData(ServiceControllerStatus.Stopped, ServiceStatus.Stopped)]
        [InlineData(ServiceControllerStatus.Paused, ServiceStatus.Paused)]
        [InlineData(ServiceControllerStatus.StartPending, ServiceStatus.StartPending)]
        [InlineData(ServiceControllerStatus.StopPending, ServiceStatus.StopPending)]
        [InlineData(ServiceControllerStatus.PausePending, ServiceStatus.PausePending)]
        [InlineData(ServiceControllerStatus.ContinuePending, ServiceStatus.ContinuePending)]
        [InlineData((ServiceControllerStatus)999, ServiceStatus.None)] // Covers 'default'
        public void GetAllServices_ShouldMapAllStatuses(ServiceControllerStatus native, ServiceStatus expected)
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.Status).Returns(native);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            // Use a factory for the return and loose matching for downstream calls
            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // A valid service handle lets the row reach the native queries. The status asserted below does not depend
            // on it: MapStatus runs before PopulateNativeDetails, which turns a null handle into the access-denied sentinel
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Returns(() => _handles.Service(2));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(expected, result[0].Status);
        }

        [Fact]
        public void GetAllServices_SeveralServices_ReturnsThemSortedByNameWithDisplayNamesAndDisposesEveryWrapper()
        {
            // Arrange
            // Neither this order nor its reverse is sorted, so a missing OrderBy cannot pass by accident
            // on the single-threaded path.
            var wrappers = new[] { "Mike", "Zulu", "Alpha" }.Select(name =>
            {
                var wrapper = new Mock<IServiceControllerWrapper>();
                wrapper.Setup(s => s.ServiceName).Returns(name);
                wrapper.Setup(s => s.DisplayName).Returns(name + " display");
                wrapper.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
                wrapper.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);
                return wrapper;
            }).ToList();

            _mockServiceControllerProvider.Setup(p => p.GetServices())
                .Returns(wrappers.Select(w => w.Object).ToArray());

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Returns(() => _handles.Service(2));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(new[] { "Alpha", "Mike", "Zulu" }, result.Select(s => s.Name));
            Assert.Equal(new[] { "Alpha display", "Mike display", "Zulu display" }, result.Select(s => s.DisplayName));
            foreach (var wrapper in wrappers)
            {
                wrapper.Verify(s => s.Dispose(), Times.Once);
            }
        }

        [Fact]
        public void GetAllServices_ShouldFallbackToUnknown_WhenStartTypeThrows()
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            // Simulate "Access Denied" by throwing inside the property getter
            mockSvc.Setup(s => s.StartType).Throws(new Exception("Access Denied"));

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            // 1. Use factory lambda for SCM handle
            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // 2. Mock OpenService with a valid handle. A null one would not throw: PopulateNativeDetails turns it into
            // the access-denied sentinel, and the start type asserted below is mapped before that call
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Returns(() => _handles.Service(2));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // Verify it hit the catch block and fell back to Unknown (as per the implementation logic)
            Assert.Equal(ServiceStartType.Unknown, result[0].StartupType);
        }

        [Fact]
        public void GetAllServices_ShouldSetAccessDeniedSentinel_WhenNativeOpenServiceFails()
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // The native OpenService call inside PopulateNativeDetails fails: invalid handle.
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Returns(() => _handles.Service(0));

            // ERROR_ACCESS_DENIED, the code the branch reads for its diagnostic log line.
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(5);

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // The service still lands in the list, but carries the sentinel instead of a blank
            // description, and none of the details the closed handle could not supply.
            Assert.Equal(Strings.Msg_DetailsUnavailableAccessDenied, result[0].Description);
            Assert.True(result[0].DetailsUnavailable);
            Assert.Empty(result[0].LogOnAs);
            Assert.Equal(ServiceStartType.Manual, result[0].StartupType);
            _mockWin32ErrorProvider.Verify(x => x.GetLastWin32Error(), Times.Once);
        }

        [Fact]
        public void GetAllServices_ShouldSetTimedOutSentinel_WhenNativeQueryIsCancelled()
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // The per-service linked token fires between two native calls in production; throwing it from
            // the first native call reaches the same catch without waiting out PopulateNativeDetailsTimeoutMs.
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Throws(new OperationCanceledException());

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // The service still lands in the list, carrying the timeout sentinel rather than the
            // generic fault one, and none of the details the cancelled query could not supply.
            Assert.Single(result);
            Assert.Equal(Strings.Msg_DetailsUnavailableTimedOut, result[0].Description);
            Assert.True(result[0].DetailsUnavailable);
            Assert.Empty(result[0].LogOnAs);
        }

        [Fact]
        public void GetAllServices_ShouldSetFaultSentinel_WhenServiceNameIsBlank()
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("   ");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // PopulateNativeDetails rejects the blank name before opening anything; the generic arm keeps the row.
            Assert.Single(result);
            Assert.Equal(string.Format(Strings.Msg_DetailsUnavailableFaulted, nameof(ArgumentException)), result[0].Description);
            Assert.True(result[0].DetailsUnavailable);
            _mockWindowsServiceApi.Verify(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
        }

        [Fact]
        public void GetAllServices_ShouldSetFaultSentinel_WhenQueryServiceConfigSecondPassFails()
        {
            // Arrange
            var svcHandle = _handles.Service(1);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), "TestSvc", It.IsAny<uint>()))
                .Returns(svcHandle);

            // Pass 1 (size probe) succeeds with a positive size; pass 2 (fill) fails, which is the untested arm.
            const int size = 256;
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig(svcHandle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigOut((SafeServiceHandle h, IntPtr p, int s, out int req) => req = size))
                .Returns(false);
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig(svcHandle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigOut((SafeServiceHandle h, IntPtr p, int s, out int req) => req = size))
                .Returns(false);

            // ERROR_ACCESS_DENIED, the code the second pass reads before it throws.
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(5);

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // GetServiceUser's Win32Exception escapes PopulateNativeDetails and lands in the generic arm.
            Assert.Single(result);
            Assert.Equal(string.Format(Strings.Msg_DetailsUnavailableFaulted, nameof(Win32Exception)), result[0].Description);
            Assert.True(result[0].DetailsUnavailable);
            Assert.Empty(result[0].LogOnAs);
        }

        [Fact]
        public void GetAllServices_ShouldSetFaultSentinel_WhenQueryServiceConfigSizeProbeFails()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Automatic);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "TestSvc", It.IsAny<uint>())).Returns(svcHandle);

            // The size probe of QueryServiceConfig reports 0 bytes, which is a failed query.
            int zero = 0;
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig(svcHandle, IntPtr.Zero, 0, out zero)).Returns(false);

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // A size probe that reports no size is a failed query: the row keeps the mapped start type
            // and carries the fault placeholder, and the later queries are not attempted.
            Assert.Single(result);
            Assert.Equal(string.Format(Strings.Msg_DetailsUnavailableFaulted, nameof(Win32Exception)), result[0].Description);
            Assert.True(result[0].DetailsUnavailable);
            Assert.Equal(ServiceStartType.Automatic, result[0].StartupType);
            Assert.Empty(result[0].LogOnAs);
            _mockWindowsServiceApi.Verify(x => x.QueryServiceConfig2(svcHandle, SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny, It.IsAny<int>(), out It.Ref<int>.IsAny), Times.Never);
        }

        [Fact]
        public void GetAllServices_ShouldKeepAutomatic_WhenDelayedAutoStartFlagIsFalse()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Automatic); // Required to enter delayed check

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "TestSvc", It.IsAny<uint>())).Returns(svcHandle);

            // Dual-pass QueryServiceConfig simulation: the size probe succeeds, the fill returns a struct of null string pointers
            int configStructSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = configStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    Marshal.StructureToPtr(new QUERY_SERVICE_CONFIG(), buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // Dual-pass QueryServiceConfig2 simulation for the description, null string pointer
            int descStructSize = Marshal.SizeOf<SERVICE_DESCRIPTION>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig2(It.IsAny<SafeServiceHandle>(), SERVICE_CONFIG_DESCRIPTION, It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2Delegate((SafeServiceHandle h, uint dwInfoLevel, IntPtr buf, int size, ref int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = descStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    Marshal.StructureToPtr(new SERVICE_DESCRIPTION { lpDescription = IntPtr.Zero }, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // The delayed-start query succeeds and answers "not delayed"
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig2(svcHandle, SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
                    ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny, It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2DelayedStartDelegate((SafeServiceHandle h, uint lvl, ref SERVICE_DELAYED_AUTO_START_INFO info, int sz, ref int req) =>
                {
                    info.fDelayedAutostart = false;
                    return true;
                }));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // The query was made and answered "not delayed": Automatic stays, and the details are complete.
            Assert.Single(result);
            Assert.Equal(ServiceStartType.Automatic, result[0].StartupType);
            Assert.False(result[0].DetailsUnavailable);
            Assert.Equal(ServiceAccounts.LocalSystem, result[0].LogOnAs);
            _mockWindowsServiceApi.Verify(x => x.QueryServiceConfig2(svcHandle, SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny, It.IsAny<int>(), out It.Ref<int>.IsAny), Times.Once);
        }

        [Theory]
        [InlineData(ServiceStartMode.Manual, ServiceStartType.Manual)]
        [InlineData(ServiceStartMode.Disabled, ServiceStartType.Disabled)]
        public void GetAllServices_ShouldMapManualAndDisabledStartTypes(ServiceStartMode native, ServiceStartType expected)
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(native); // Hits the switch cases

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            // 1. Loose matching and factory return for SCM
            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => _handles.Scm(1));

            // 2. Mock OpenService with a valid handle. A null one would not throw: PopulateNativeDetails turns it into
            // the access-denied sentinel, and the start type asserted below is mapped before that call
            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()))
                .Returns(() => _handles.Service(2));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(expected, result[0].StartupType);
        }

        [Fact]
        public void GetAllServices_ShouldSuccessfullyRetrieveServiceUser()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "TestSvc", It.IsAny<uint>())).Returns(svcHandle);

            // Setup QueryServiceConfig size thresholds
            int structSize = Marshal.SizeOf(typeof(QUERY_SERVICE_CONFIG));
            string expectedUser = "NT AUTHORITY\\NetworkService";

            // Calculate a safe continuous buffer block size (Structure size + String length + null terminator margin)
            int size = structSize + ((expectedUser.Length + 1) * Marshal.SystemDefaultCharSize);

            // First call: Get the required size payload
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig(svcHandle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigOut((SafeServiceHandle h, IntPtr p, int s, out int req) => req = size))
                .Returns(false);

            // Second call: Fill the structure and append string data within the caller-provided memory block
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig(svcHandle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigOut((SafeServiceHandle h, IntPtr p, int s, out int req) =>
                {
                    req = size;

                    // Calculate target offset directly inside the tail block to avoid allocating an external HGlobal leak
                    IntPtr stringTargetPtr = IntPtr.Add(p, structSize);

                    // Write character buffer directly inside the contiguous native structure payload block
                    if (Marshal.SystemDefaultCharSize == 1)
                    {
                        byte[] ansiBytes = System.Text.Encoding.Default.GetBytes(expectedUser + "\0");
                        Marshal.Copy(ansiBytes, 0, stringTargetPtr, ansiBytes.Length);
                    }
                    else
                    {
                        char[] unicodeChars = (expectedUser + "\0").ToCharArray();
                        Marshal.Copy(unicodeChars, 0, stringTargetPtr, unicodeChars.Length);
                    }

                    // Map native structure fields back to the internal continuous buffer address space pointers
                    var config = new QUERY_SERVICE_CONFIG { lpServiceStartName = stringTargetPtr };
                    Marshal.StructureToPtr(config, p, false);
                }))
                .Returns(true);

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Single(result);
            Assert.Equal(expectedUser, result[0].LogOnAs);
        }

        [Fact]
        public void GetAllServices_ShouldSetDelayedAutoStart_WhenFlagIsTrue()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Automatic); // Required to enter delayed check

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "TestSvc", It.IsAny<uint>())).Returns(svcHandle);

            // Robust simulation of the dual-pass QueryServiceConfig pattern
            int configStructSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = configStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    // Zero out the structure memory block so it doesn't contain garbage unmanaged pointers
                    var zeroedConfig = new QUERY_SERVICE_CONFIG
                    {
                        lpServiceStartName = IntPtr.Zero,
                        lpBinaryPathName = IntPtr.Zero,
                        lpDependencies = IntPtr.Zero,
                        lpDisplayName = IntPtr.Zero,
                        lpLoadOrderGroup = IntPtr.Zero
                    };

                    Marshal.StructureToPtr(zeroedConfig, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // Robust simulation of the dual-pass QueryServiceConfig2 pattern for descriptions
            int descStructSize = Marshal.SizeOf<SERVICE_DESCRIPTION>();
            _mockWindowsServiceApi.
                Setup(x => x.QueryServiceConfig2(It.IsAny<SafeServiceHandle>(), SERVICE_CONFIG_DESCRIPTION, It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2Delegate((SafeServiceHandle h, uint dwInfoLevel, IntPtr buf, int size, ref int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = descStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    var zeroedDesc = new SERVICE_DESCRIPTION
                    {
                        lpDescription = IntPtr.Zero // Explicitly safe null string pointer
                    };

                    Marshal.StructureToPtr(zeroedDesc, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // Mock QueryServiceConfig2 for Delayed Auto-Start Info
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig2(
                svcHandle,
                SERVICE_CONFIG_DELAYED_AUTO_START_INFO, // SERVICE_CONFIG_DELAYED_AUTO_START_INFO
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny,
                It.IsAny<int>(),
                out It.Ref<int>.IsAny))
                 .Returns(new QueryConfig2DelayedStartDelegate((SafeServiceHandle h, uint lvl, ref SERVICE_DELAYED_AUTO_START_INFO info, int sz, ref int req) =>
                 {
                     req = Marshal.SizeOf<SERVICE_DELAYED_AUTO_START_INFO>();
                     info.fDelayedAutostart = true;
                     return true; // ok = true
                 }));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Single(result);
            Assert.Equal(ServiceStartType.AutomaticDelayedStart, result[0].StartupType);
        }

        [Fact]
        public void GetAllServices_ShouldSetFaultSentinel_WhenDelayedAutoStartQueryFails()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestSvc");
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Automatic); // Required to enter delayed check

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "TestSvc", It.IsAny<uint>())).Returns(svcHandle);

            // Both string queries succeed, so the delayed auto-start query is the only one that fails
            int configStructSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = configStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    var zeroedConfig = new QUERY_SERVICE_CONFIG
                    {
                        lpServiceStartName = IntPtr.Zero,
                        lpBinaryPathName = IntPtr.Zero,
                        lpDependencies = IntPtr.Zero,
                        lpDisplayName = IntPtr.Zero,
                        lpLoadOrderGroup = IntPtr.Zero
                    };

                    Marshal.StructureToPtr(zeroedConfig, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            int descStructSize = Marshal.SizeOf<SERVICE_DESCRIPTION>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig2(It.IsAny<SafeServiceHandle>(), SERVICE_CONFIG_DESCRIPTION, It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2Delegate((SafeServiceHandle h, uint dwInfoLevel, IntPtr buf, int size, ref int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = descStructSize;
                        return false; // Win32 size-probe behavior
                    }

                    var zeroedDesc = new SERVICE_DESCRIPTION
                    {
                        lpDescription = IntPtr.Zero
                    };

                    Marshal.StructureToPtr(zeroedDesc, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // The delayed auto-start query fails: "could not determine" must not read as "not delayed"
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig2(
                svcHandle,
                SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny,
                It.IsAny<int>(),
                out It.Ref<int>.IsAny))
                .Returns(false);

            // ERROR_ACCESS_DENIED, the code IsDelayedStart reads before it throws.
            _mockWin32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(5);

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            // IsDelayedStart's Win32Exception escapes PopulateNativeDetails and lands in the generic arm.
            Assert.Single(result);
            Assert.True(result[0].DetailsUnavailable);
            Assert.Equal(string.Format(Strings.Msg_DetailsUnavailableFaulted, nameof(Win32Exception)), result[0].Description);
            Assert.Equal(ServiceStartType.Automatic, result[0].StartupType);
        }

        [Fact]
        public void GetAllServices_ShouldRetrieveServiceDescription_WhenBufferIsAllocated()
        {
            // Arrange
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("TestServiceWithDescription");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });

            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);

            _mockWindowsServiceApi
                .Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(() => scmHandle);

            _mockWindowsServiceApi
                .Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), "TestServiceWithDescription", It.IsAny<uint>()))
                .Returns(() => svcHandle);

            const string expectedDescription = "This is a mocked service description.";
            int structSize = Marshal.SizeOf(typeof(SERVICE_DESCRIPTION));
            // Calculate exact space needed for the layout structure plus the null-terminated unicode string array
            int totalNeeded = structSize + ((expectedDescription.Length + 1) * 2);

            // Prevent QueryServiceConfig pass 1 from throwing an AccessViolationException
            int configStructSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = configStructSize;
                        return false; // Real Win32 size-probe behavior
                    }

                    var zeroedConfig = new QUERY_SERVICE_CONFIG
                    {
                        lpServiceStartName = IntPtr.Zero,
                        lpBinaryPathName = IntPtr.Zero,
                        lpDependencies = IntPtr.Zero,
                        lpDisplayName = IntPtr.Zero,
                        lpLoadOrderGroup = IntPtr.Zero
                    };

                    Marshal.StructureToPtr(zeroedConfig, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            // Mock QueryServiceConfig2 (Level 1: Description)
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig2(
                It.IsAny<SafeServiceHandle>(),
                SERVICE_CONFIG_DESCRIPTION,
                It.IsAny<IntPtr>(),
                It.IsAny<int>(),
                out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2Delegate((SafeServiceHandle h, uint lvl, IntPtr buf, int size, ref int req) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        req = totalNeeded;
                        return false; // Real Win32 size-probe behavior
                    }

                    // Safe contiguous unmanaged writing without leaking AllocHGlobal blocks
                    // Append the actual string array payload directly after the structure boundary block
                    IntPtr stringTargetPtr = IntPtr.Add(buf, structSize);
                    Marshal.Copy(expectedDescription.ToCharArray(), 0, stringTargetPtr, expectedDescription.Length);
                    // Add the null terminator character manually at the end of the target span
                    Marshal.WriteInt16(IntPtr.Add(stringTargetPtr, expectedDescription.Length * 2), 0);

                    var descStruct = new SERVICE_DESCRIPTION
                    {
                        lpDescription = stringTargetPtr // Points safely inside the allocated 'buf' block
                    };

                    Marshal.StructureToPtr(descStruct, buf, false);
                    req = size;
                    return true;
                }));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Single(result);
            Assert.Equal(expectedDescription, result[0].Description);

            // Verify cleanup
            Assert.True(svcHandle.IsClosed, "Service handle was not disposed.");
            Assert.True(scmHandle.IsClosed, "SCM handle was not disposed.");
        }

        [Fact]
        public void GetAllServices_ShouldHandleNullDescriptionPointer_ByReturningEmptyString()
        {
            // Arrange
            var scmHandle = _handles.Scm(1);
            var svcHandle = _handles.Service(2);
            var mockSvc = new Mock<IServiceControllerWrapper>();
            mockSvc.Setup(s => s.ServiceName).Returns("NoDescService");
            mockSvc.Setup(s => s.Status).Returns(ServiceControllerStatus.Running);
            mockSvc.Setup(s => s.StartType).Returns(ServiceStartMode.Manual);

            _mockServiceControllerProvider.Setup(p => p.GetServices()).Returns(new[] { mockSvc.Object });
            _mockWindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            _mockWindowsServiceApi.Setup(x => x.OpenService(scmHandle, "NoDescService", It.IsAny<uint>())).Returns(svcHandle);

            // Robust simulation of the dual-pass QueryServiceConfig pattern
            int configStructSize = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _mockWindowsServiceApi
                .Setup(x => x.QueryServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<IntPtr>(), It.IsAny<int>(), out It.Ref<int>.IsAny))
                .Returns(new QueryConfigDelegate((SafeServiceHandle h, IntPtr buf, int size, out int bytesNeeded) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        bytesNeeded = configStructSize;
                        return false; // Win32 behavior: return false on size probes
                    }

                    // Zero out the structure memory block so it doesn't contain garbage unmanaged data pointers
                    var zeroedConfig = new QUERY_SERVICE_CONFIG
                    {
                        lpServiceStartName = IntPtr.Zero, // Explicitly safe null string pointer
                        lpBinaryPathName = IntPtr.Zero,
                        lpDependencies = IntPtr.Zero,
                        lpDisplayName = IntPtr.Zero,
                        lpLoadOrderGroup = IntPtr.Zero
                    };

                    Marshal.StructureToPtr(zeroedConfig, buf, false);
                    bytesNeeded = size;
                    return true;
                }));

            int structSize = Marshal.SizeOf(typeof(SERVICE_DESCRIPTION));

            // Mock QueryServiceConfig2 to return a structure with a NULL pointer for lpDescription
            _mockWindowsServiceApi.Setup(x => x.QueryServiceConfig2(
                svcHandle,
                SERVICE_CONFIG_DESCRIPTION,
                It.IsAny<IntPtr>(),
                It.IsAny<int>(),
                out It.Ref<int>.IsAny))
                .Returns(new QueryConfig2Delegate((SafeServiceHandle h, uint lvl, IntPtr buf, int size, ref int req) =>
                {
                    if (buf == IntPtr.Zero)
                    {
                        req = structSize;
                        return false;
                    }

                    var descStruct = new SERVICE_DESCRIPTION
                    {
                        lpDescription = IntPtr.Zero // Triggers the '?? string.Empty' branch
                    };

                    Marshal.StructureToPtr(descStruct, buf, false);
                    req = size;
                    return true;
                }));

            // Act
            var result = _serviceManager.GetAllServices(TestContext.Current.CancellationToken);

            // Assert
            Assert.Single(result);
            Assert.Equal(string.Empty, result[0].Description);
            Assert.NotNull(result[0].Description);
        }

        private delegate bool QueryConfigDelegate(
            SafeServiceHandle h,
            IntPtr buf,
            int size,
            out int bytesNeeded);

        private delegate bool QueryConfig2DelayedStartDelegate(
            SafeServiceHandle hService,
            uint dwInfoLevel,
            ref SERVICE_DELAYED_AUTO_START_INFO lpBuffer,
            int cbBufSize,
            ref int pcbBytesNeeded);

        // Delegate required for Moq to handle 'ref int' in QueryServiceConfig2
        private delegate bool QueryConfig2Delegate(SafeServiceHandle hService, uint dwInfoLevel, IntPtr lpBuffer, int cbBufSize, ref int pcbBytesNeeded);

        // Delegate needed for Moq to handle 'out' parameters in Callback
        private delegate void QueryConfigOut(SafeServiceHandle handle, IntPtr buffer, int size, out int required);

        #endregion

        #region GetDependencies

        [Fact]
        public void GetDependencies_ShouldReturnDependencies()
        {
            // Arrange
            var deps = new ServiceDependencyNode("ServiceName", "ServiceDisplayName");

            _mockController
                .Setup(c => c.GetDependencies(It.IsAny<CancellationToken>()))
                .Returns(deps);

            _mockWindowsServiceApi.Setup(p => p.GetServices())
                 .Returns(new[]
                 {
                    new WindowsServiceInfo { ServiceName = "TestService", DisplayName = "TestServiceDisplayName" }
                 });

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                // Act
                var result = _serviceManager.GetDependencies("TestService", cts.Token);

                // Assert
                Assert.NotNull(result);
                Assert.Equal(deps, result);

                // The caller's token, not a default one, reaches the SCM walk
                _mockController.Verify(c => c.GetDependencies(cts.Token), Times.Once);
            }
        }

        [Fact]
        public void GetDependencies_ShouldReturnNull()
        {
            // Arrange
            _mockWindowsServiceApi.Setup(p => p.GetServices())
                 .Returns(Array.Empty<WindowsServiceInfo>());

            // Act
            var result = _serviceManager.GetDependencies("TestService", TestContext.Current.CancellationToken);

            // Assert
            Assert.Null(result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GetDependencies_InvalidServiceName_ShouldThrowArgumentException(string? serviceName)
        {
            // Arrange, Act & Assert
            var exception = Assert.Throws<ArgumentException>(() => _serviceManager.GetDependencies(serviceName, TestContext.Current.CancellationToken));
            Assert.Equal("serviceName", exception.ParamName);
        }

        [Fact]
        public void GetDependencies_ControllerThrows_ShouldPropagateException()
        {
            // Arrange
            _mockController
                .Setup(c => c.GetDependencies(It.IsAny<CancellationToken>()))
                .Throws(new InvalidOperationException("Boom!"));

            _mockWindowsServiceApi.Setup(p => p.GetServices())
                 .Returns(new[]
                 {
                    new WindowsServiceInfo { ServiceName = "TestService", DisplayName = "TestServiceDisplayName" }
                 });

            // Act & Assert
            Assert.Throws<InvalidOperationException>(() => _serviceManager.GetDependencies("TestService", TestContext.Current.CancellationToken));

            _mockController.Verify(c => c.GetDependencies(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public void GetDependencies_ShouldDisposeController()
        {
            // Arrange
            _mockController
                .Setup(c => c.GetDependencies(It.IsAny<CancellationToken>()))
                .Returns(new ServiceDependencyNode("S", "D"));

            _mockWindowsServiceApi.Setup(p => p.GetServices())
                 .Returns(new[]
                 {
                    new WindowsServiceInfo { ServiceName = "TestService", DisplayName = "TestServiceDisplayName" }
                 });

            // Act
            _serviceManager.GetDependencies("TestService", TestContext.Current.CancellationToken);

            // Assert
            _mockController.Verify(c => c.Dispose(), Times.Once);
        }

        #endregion

        #region IDisposable Execution

        public void Dispose()
        {
            _handles.Dispose();
        }

        #endregion
    }
}
