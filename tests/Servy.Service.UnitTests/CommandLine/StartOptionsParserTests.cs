using Moq;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.NamedPipes;
using Servy.Service.CommandLine;
using Servy.Service.UnitTests.Helpers;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Xunit;

namespace Servy.Service.UnitTests.CommandLine
{
    [Collection(ServiceHelperTestsCollection.Name)]
    public class StartOptionsParserTests
    {
        private readonly Mock<INamedPipesService> _mockNamedPipesService;
        private readonly Mock<IProcessHelper> _mockProcessHelper;

        public StartOptionsParserTests()
        {
            _mockNamedPipesService = new Mock<INamedPipesService>();
            _mockProcessHelper = new Mock<IProcessHelper>();

            // Setup default lenient path resolution to allow standard setup to pass cleanly
            _mockProcessHelper
                .Setup(p => p.ResolvePath(It.IsAny<string>()))
                .Returns<string>(input => input);
        }

        #region Guard Clause & Argument Exception Tests

        [Fact]
        public void Parse_NullArguments_ThrowsArgumentException()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentException>(() =>
                StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, null));

            Assert.Contains("No arguments provided", ex.Message);
        }

        [Fact]
        public void Parse_EmptyArgumentsArray_ThrowsArgumentException()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentException>(() =>
                StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, new string[0]));

            Assert.Contains("No arguments provided", ex.Message);
        }

        [Fact]
        public void Parse_ArgumentsLengthIsOne_ThrowsArgumentExceptionForEmptyServiceName()
        {
            // Arrange
            // fullArgs[0] is typically the executable name. Missing fullArgs[1] means service name evaluates to string.Empty
            string[] args = { "Servy.Service.exe" };

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() =>
                StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args));

            Assert.Contains("Service name is empty!", ex.Message);
        }

        [Theory]
        [InlineData(" ")]
        [InlineData("\t")]
        public void Parse_WhitespaceServiceName_ThrowsArgumentException(string invalidName)
        {
            // Arrange
            string[] args = { "Servy.Service.exe", invalidName };

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() =>
                StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args));

            Assert.Contains("Service name is empty!", ex.Message);
        }

        [Fact]
        public void Parse_ServiceNotFoundByHost_ThrowsInvalidOperationException()
        {
            // Arrange
            string serviceName = "MissingService";
            string[] args = { "Servy.Service.exe", serviceName };

            // Simply pass null directly.
            // Moq's static typing will resolve this to the Returns(ServiceDto) overload.
            _mockNamedPipesService
                .Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>()))
                .Returns((ServiceDto)null);

            // Act & Assert
            var ex = Assert.Throws<InvalidOperationException>(() =>
                StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args));

            Assert.Contains($"Service {serviceName} was not found by the Servy host service.", ex.Message);
        }

        [Fact]
        public void Parse_ValidServiceName_RequestsServiceDefinitionFromHostExactlyOnce()
        {
            // Arrange
            string serviceName = "SecretsWorker";
            string[] args = { "Servy.Service.exe", serviceName };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(new ServiceDto());

            // Act
            StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            _mockNamedPipesService.Verify(r => r.GetByName(serviceName, It.IsAny<CancellationToken>()), Times.Once);
        }

        #endregion

        #region Happy Path & Fallback Ternary Mapping Tests

        [Fact]
        public void Parse_HostDefinitionWithValues_PopulatesStartOptionsCorrectly()
        {
            // Arrange
            string serviceName = "ProductionWorker";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto
            {
                ExecutablePath = @"C:\App\worker.exe",
                Parameters = @"--config C:\path\ --name \""svc\""",
                StartupDirectory = @"C:\App",
                Priority = 4, // High
                CpuAffinity = "0,1",
                EnableConsoleUI = true,
                StdoutPath = @"C:\Logs\stdout.log",
                StderrPath = @"C:\Logs\stderr.log",
                RotationSize = 50, // 50 MB
                UseLocalTimeForRotation = true,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 15,
                MaxFailedChecks = 4, // deliberately not AppConfig.DefaultMaxFailedChecks (3), so the mapping cannot be replaced by the bare default
                RecoveryAction = 2, // RestartProcess - deliberately not AppConfig.DefaultRecoveryAction (RestartService), so the mapping cannot be replaced by the bare default
                RecoveryOnCleanExit = true, // deliberately not AppConfig.DefaultRecoveryOnCleanExit (false), so the mapping cannot be replaced by the bare default
                AllowOverriddenRuntimeVars = true, // deliberately not AppConfig.DefaultAllowOverriddenRuntimeVars (false)
                MaxRestartAttempts = 5,
                HeartbeatUrl = "https://hc.example.com/ping/abc",
                HeartbeatUrlTimeoutSeconds = 7,
                EnableHeartbeatUrlFlags = true,
                EnvironmentVariables = "ENV=PROD;THEME=DARK",

                // Pre-Launch variants
                PreLaunchExecutablePath = @"C:\App\init.exe",
                PreLaunchStartupDirectory = @"C:\App\init",
                PreLaunchParameters = "--clean",
                PreLaunchEnvironmentVariables = "INIT=TRUE",
                PreLaunchStdoutPath = @"C:\Logs\init_out.log",
                PreLaunchStderrPath = @"C:\Logs\init_err.log",
                PreLaunchTimeoutSeconds = 45,
                PreLaunchRetryAttempts = 2,
                PreLaunchIgnoreFailure = true,

                // Failure actions
                FailureProgramPath = @"C:\App\alert.exe",
                FailureProgramStartupDirectory = @"C:\App\alert",
                FailureProgramParameters = "--notify admin",

                // Post-Launch, Pre-Stop, Post-Stop metadata
                PostLaunchExecutablePath = @"C:\App\post.exe",
                PostLaunchStartupDirectory = @"C:\App\post_dir",
                PostLaunchParameters = "--sync",
                DateRotationType = 1, // Weekly - deliberately not AppConfig.DefaultDateRotationType (Daily), which is also default(DateRotationType)
                EnableSizeRotation = true,
                EnableDateRotation = true,
                EnableDebugLogs = true,
                MaxRotations = 10,
                StartTimeout = 90,
                StopTimeout = 60,
                PreStopExecutablePath = @"C:\App\pre_stop.exe",
                PreStopStartupDirectory = @"C:\App\pre_stop_dir",
                PreStopParameters = "--tag\0end",
                PreStopTimeoutSeconds = 20,
                PreStopLogAsError = true,
                PostStopExecutablePath = @"C:\App\post_stop.exe",
                PostStopStartupDirectory = @"C:\App\post_stop_dir",
                PostStopParameters = "--cleanup"
            };

            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert main mappings
            Assert.Equal(serviceName, result.ServiceName);
            Assert.Equal(@"C:\App\worker.exe", result.ExecutablePath);
            Assert.Equal(@"--config C:\path\ --name \\""svc\\""", result.ExecutableArgs);
            Assert.Equal(@"C:\App", result.StartupDirectory);
            Assert.Equal(ProcessPriorityClass.High, result.Priority);
            Assert.Equal("0,1", result.CpuAffinity);
            Assert.True(result.EnableConsoleUI);

            // Assert Logging
            Assert.Equal(@"C:\Logs\stdout.log", result.StdoutPath);
            Assert.Equal(@"C:\Logs\stderr.log", result.StderrPath);
            Assert.Equal(50 * 1024 * 1024L, result.RotationSizeInBytes); // ToBytes verification
            Assert.True(result.UseLocalTimeForRotation);

            // Assert Health Monitoring & Recovery Actions
            Assert.True(result.EnableHealthMonitoring);
            Assert.Equal(15, result.HeartbeatIntervalInSeconds);
            Assert.Equal(4, result.MaxFailedChecks);
            Assert.Equal(RecoveryAction.RestartProcess, result.RecoveryAction);
            Assert.True(result.RecoveryOnCleanExit);
            Assert.True(result.AllowOverriddenRuntimeVars);
            Assert.Equal(5, result.MaxRestartAttempts);

            // Assert Heartbeat URL properties
            Assert.Equal("https://hc.example.com/ping/abc", result.HeartbeatUrl);
            Assert.Equal(7, result.HeartbeatUrlTimeoutInSeconds);
            Assert.True(result.EnableHeartbeatUrlFlags);

            // Assert Environment Variables
            Assert.NotNull(result.EnvironmentVariables);
            Assert.Equal(2, result.EnvironmentVariables.Count);

            // Assert Pre-Launch block
            Assert.Equal(@"C:\App\init.exe", result.PreLaunchExecutablePath);
            Assert.Equal(@"C:\App\init", result.PreLaunchStartupDirectory);
            Assert.Equal("--clean", result.PreLaunchExecutableArgs);
            Assert.Equal(@"C:\Logs\init_out.log", result.PreLaunchStdoutPath);
            Assert.Equal(@"C:\Logs\init_err.log", result.PreLaunchStderrPath);
            Assert.Equal(45, result.PreLaunchTimeoutInSeconds);
            Assert.Equal(2, result.PreLaunchRetryAttempts);
            Assert.True(result.PreLaunchIgnoreFailure);
            Assert.NotNull(result.PreLaunchEnvironmentVariables);
            Assert.Single(result.PreLaunchEnvironmentVariables);

            // Assert FailureProgram block
            Assert.Equal(@"C:\App\alert.exe", result.FailureProgramPath);
            Assert.Equal(@"C:\App\alert", result.FailureProgramStartupDirectory);
            Assert.Equal("--notify admin", result.FailureProgramExecutableArgs);

            // Assert Post-Launch block
            Assert.Equal(@"C:\App\post.exe", result.PostLaunchExecutablePath);
            Assert.Equal(@"C:\App\post_dir", result.PostLaunchStartupDirectory);
            Assert.Equal("--sync", result.PostLaunchExecutableArgs);

            // Assert Operational Toggles
            Assert.True(result.EnableSizeRotation);
            Assert.True(result.EnableDateRotation);
            Assert.Equal(10, result.MaxRotations);
            Assert.Equal(DateRotationType.Weekly, result.DateRotationType);
            Assert.True(result.EnableDebugLogs);

            // Assert Lifespan Timeouts
            Assert.Equal(90, result.StartTimeoutInSeconds);
            Assert.Equal(60, result.StopTimeoutInSeconds);

            // Assert Pre-Stop block
            Assert.Equal(@"C:\App\pre_stop.exe", result.PreStopExecutablePath);
            Assert.Equal(@"C:\App\pre_stop_dir", result.PreStopStartupDirectory);
            Assert.Equal(@"--tag\0end", result.PreStopExecutableArgs);
            Assert.Equal(20, result.PreStopTimeoutInSeconds);
            Assert.True(result.PreStopLogAsError);

            // Assert Post-Stop block
            Assert.Equal(@"C:\App\post_stop.exe", result.PostStopExecutablePath);
            Assert.Equal(@"C:\App\post_stop_dir", result.PostStopStartupDirectory);
            Assert.Equal("--cleanup", result.PostStopExecutableArgs);
        }

        [Fact]
        public void Parse_HostDefinitionWithNulls_AppliesAppConfigDefaults()
        {
            // Arrange
            string serviceName = "MinimalService";
            string[] args = { "Servy.Service.exe", serviceName };

            // Leaves all fields at their implicit object defaults so the AppConfig fallback paths are exercised
            var sparseDto = new ServiceDto { Priority = null };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(sparseDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert fallbacks are activated correctly using AppConfig thresholds
            Assert.Equal(StartOptionsParser.MapPriority(AppConfig.DefaultProcessPriority), result.Priority);
            Assert.Equal(ProcessPriority.Normal, AppConfig.DefaultProcessPriority);
            Assert.Equal(AppConfig.DefaultEnableConsoleUI, result.EnableConsoleUI);
            Assert.Equal(AppConfig.DefaultUseLocalTimeForRotation, result.UseLocalTimeForRotation);
            Assert.Equal(AppConfig.DefaultEnableHealthMonitoring, result.EnableHealthMonitoring);
            Assert.Equal(AppConfig.DefaultHeartbeatInterval, result.HeartbeatIntervalInSeconds);
            Assert.Equal(AppConfig.DefaultMaxFailedChecks, result.MaxFailedChecks);
            Assert.Equal(AppConfig.DefaultRecoveryOnCleanExit, result.RecoveryOnCleanExit);
            Assert.Equal(AppConfig.DefaultAllowOverriddenRuntimeVars, result.AllowOverriddenRuntimeVars);
            Assert.Equal(AppConfig.DefaultMaxRestartAttempts, result.MaxRestartAttempts);
            Assert.Null(result.HeartbeatUrl);
            Assert.Equal(AppConfig.DefaultHeartbeatUrlTimeoutSeconds, result.HeartbeatUrlTimeoutInSeconds);
            Assert.Equal(AppConfig.DefaultEnableHeartbeatUrlFlags, result.EnableHeartbeatUrlFlags);
            Assert.Equal(AppConfig.DefaultPreLaunchTimeoutSeconds, result.PreLaunchTimeoutInSeconds);
            Assert.Equal(AppConfig.DefaultPreLaunchRetryAttempts, result.PreLaunchRetryAttempts);
            Assert.Equal(AppConfig.DefaultPreLaunchIgnoreFailure, result.PreLaunchIgnoreFailure);
            Assert.Equal(AppConfig.DefaultMaxRotations, result.MaxRotations);
            Assert.Equal(AppConfig.DefaultEnableSizeRotation, result.EnableSizeRotation);
            Assert.Equal(AppConfig.DefaultEnableDateRotation, result.EnableDateRotation);
            Assert.Equal(AppConfig.DefaultEnableDebugLogs, result.EnableDebugLogs);
            Assert.Equal(AppConfig.DefaultStartTimeout, result.StartTimeoutInSeconds);
            Assert.Equal(AppConfig.DefaultStopTimeout, result.StopTimeoutInSeconds);
            Assert.Equal(AppConfig.DefaultPreStopTimeoutSeconds, result.PreStopTimeoutInSeconds);
            Assert.Equal(AppConfig.DefaultPreStopLogAsError, result.PreStopLogAsError);
            Assert.Equal(AppConfig.DefaultDateRotationType, result.DateRotationType);
            Assert.Equal(AppConfig.ToBytes(AppConfig.DefaultRotationSizeMB), result.RotationSizeInBytes);
        }

        private static readonly string[] BooleanFlags =
        {
            nameof(ServiceDto.EnableConsoleUI),
            nameof(ServiceDto.UseLocalTimeForRotation),
            nameof(ServiceDto.EnableHealthMonitoring),
            nameof(ServiceDto.RecoveryOnCleanExit),
            nameof(ServiceDto.EnableHeartbeatUrlFlags),
            nameof(ServiceDto.AllowOverriddenRuntimeVars),
            nameof(ServiceDto.PreLaunchIgnoreFailure),
            nameof(ServiceDto.EnableDebugLogs),
            nameof(ServiceDto.EnableSizeRotation),
            nameof(ServiceDto.EnableDateRotation),
            nameof(ServiceDto.PreStopLogAsError),
            nameof(ServiceDto.PreserveServiceState),
        };

        public static IEnumerable<object[]> BooleanMappings => BooleanFlags.Select(f => new object[] { f });

        [Theory]
        [InlineData(true, (int)ServiceStartType.AutomaticDelayedStart, ServiceStartType.AutomaticDelayedStart)]
        [InlineData(true, (int)ServiceStartType.Manual, ServiceStartType.Automatic)]
        [InlineData(false, (int)ServiceStartType.AutomaticDelayedStart, ServiceStartType.AutomaticDelayedStart)]
        [InlineData(null, null, ServiceStartType.Automatic)]
        public void Parse_PreserveServiceState_MapsTheOptionAndTheNormalizedPreservedType(bool? preserve, int? preservedStartupType, ServiceStartType expected)
        {
            // Arrange (#8384)
            string serviceName = "PreservingService";
            string[] args = { "Servy.Service.exe", serviceName };
            var serviceDto = new ServiceDto { PreserveServiceState = preserve, PreservedStartupType = preservedStartupType };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            Assert.Equal(preserve ?? AppConfig.DefaultPreserveServiceState, result.PreserveServiceState);
            Assert.Equal(expected, result.PreservedStartupType);
        }

        [Theory]
        [MemberData(nameof(BooleanMappings))]
        public void Parse_SingleBooleanSet_MapsThatFlagAndNoOther(string flag)
        {
            // Arrange
            string serviceName = "SingleFlagService";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto();
            typeof(ServiceDto).GetProperty(flag).SetValue(serviceDto, true);
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            // Every default is false, so the flag that was set is the only one that may be true.
            foreach (string name in BooleanFlags)
            {
                bool actual = (bool)typeof(StartOptions).GetProperty(name).GetValue(result);
                Assert.True(actual == (name == flag), $"StartOptions.{name} is {actual} when only ServiceDto.{flag} is set.");
            }
        }

        [Fact]
        public void Parse_ResolvePathReturnsNull_MapsEveryPathToEmptyString()
        {
            // Arrange
            // The production ProcessHelper.ResolvePath returns null for a blank input; the fixture's default
            // identity double never does, so SafeResolvePath's "?? string.Empty" fallback is otherwise unreached.
            string serviceName = "UnsetPathsService";
            string[] args = { "Servy.Service.exe", serviceName };

            _mockProcessHelper
                .Setup(p => p.ResolvePath(It.IsAny<string>()))
                .Returns((string)null);

            _mockNamedPipesService
                .Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>()))
                .Returns(new ServiceDto { Priority = null });

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            Assert.Equal(string.Empty, result.ExecutablePath);
            Assert.Equal(string.Empty, result.StartupDirectory);
            Assert.Equal(string.Empty, result.PreLaunchExecutablePath);
            Assert.Equal(string.Empty, result.PreLaunchStartupDirectory);
            Assert.Equal(string.Empty, result.FailureProgramPath);
            Assert.Equal(string.Empty, result.FailureProgramStartupDirectory);
            Assert.Equal(string.Empty, result.PostLaunchExecutablePath);
            Assert.Equal(string.Empty, result.PostLaunchStartupDirectory);
            Assert.Equal(string.Empty, result.PreStopExecutablePath);
            Assert.Equal(string.Empty, result.PreStopStartupDirectory);
            Assert.Equal(string.Empty, result.PostStopExecutablePath);
            Assert.Equal(string.Empty, result.PostStopStartupDirectory);
        }

        [Fact]
        public void Parse_HealthMonitoringEnabledWithNullRecoveryAction_AppliesAppConfigDefault()
        {
            // Arrange
            // The RecoveryAction fallback sits behind the EnableHealthMonitoring ternary, and
            // DefaultEnableHealthMonitoring is false, so the defaults test above takes the None arm
            // and never reaches ParseEnum. A null value with monitoring on takes its missing-value fallback;
            // Parse_OutOfRangeRecoveryAction_FallsBackToAppConfigDefault takes the out-of-range one.
            string serviceName = "MonitoredService";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto { EnableHealthMonitoring = true, RecoveryAction = null };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            Assert.Equal(AppConfig.DefaultRecoveryAction, result.RecoveryAction);
        }

        [Fact]
        public void Parse_HealthMonitoringDisabled_OverridesRecoveryActionToNone()
        {
            // Arrange
            string serviceName = "NoMonitorService";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto
            {
                EnableHealthMonitoring = false,
                RecoveryAction = 1, // RestartService - Should be completely ignored because monitoring is off
            };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            // Short-circuit conditional block validation
            Assert.False(result.EnableHealthMonitoring);
            Assert.Equal(RecoveryAction.None, result.RecoveryAction);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(-1)]
        public void Parse_OutOfRangeRecoveryAction_FallsBackToAppConfigDefault(int stored)
        {
            // Arrange
            string serviceName = "OutOfRangeRecoveryService";
            string[] args = { "Servy.Service.exe", serviceName };

            // Monitoring is on, otherwise the ternary takes the None arm and ParseEnum is never reached.
            var serviceDto = new ServiceDto { EnableHealthMonitoring = true, RecoveryAction = stored };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            Assert.Equal(AppConfig.DefaultRecoveryAction, result.RecoveryAction);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(-1)]
        public void Parse_OutOfRangeDateRotationType_FallsBackToAppConfigDefault(int stored)
        {
            // Arrange
            string serviceName = "OutOfRangeRotationService";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto { DateRotationType = stored };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Act
            var result = StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args);

            // Assert
            Assert.Equal(AppConfig.DefaultDateRotationType, result.DateRotationType);
        }

        #endregion

        #region Exception Resiliency Filter Validation Blocks

        [Fact]
        public void Parse_MalformedEnvironmentVariables_ReturnsEmptyListInsteadOfThrowing()
        {
            // Arrange
            string serviceName = "CorruptedEnvService";
            string[] args = { "Servy.Service.exe", serviceName };

            var serviceDto = new ServiceDto
            {
                // Passing an invalid environment format (missing variable payload values or malformed structural separators)
                // ensures that the static EnvironmentVariableParser throws a FormatException.
                EnvironmentVariables = "MALFORMED_VARIABLE_WITHOUT_EQUALS_SIGN_OR_VALUE_TOKEN_CONTEXT"
            };
            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);
            // Act
            var (result, log) = LogCapture.Run(() => StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args));

            // Assert
            // The catch (FormatException) block intercepts the parsing failure, outputs an error trace,
            // and returns an empty list, preventing the wrapper orchestration layout from crashing.
            Assert.NotNull(result.EnvironmentVariables);
            Assert.Empty(result.EnvironmentVariables);
            Assert.Contains($"Service '{serviceName}': stored EnvironmentVariables value is malformed and could not be parsed", log);
        }

        [Theory]
        // One row per arm of SafeResolvePath's catch filter. The last three were added by the
        // #2188 fix and were never pinned, so narrowing the filter back to the first two left
        // the suite green while a real Path.GetFullPath failure of those kinds would escape Parse.
        [InlineData(typeof(ArgumentException))]
        [InlineData(typeof(InvalidOperationException))]
        [InlineData(typeof(NotSupportedException))]
        [InlineData(typeof(PathTooLongException))]
        [InlineData(typeof(SecurityException))]
        public void Parse_PathResolutionThrows_FallsBackToRawConfiguredPath(Type exceptionType)
        {
            // Arrange
            string serviceName = "FaultyPathService";
            string[] args = { "Servy.Service.exe", serviceName };
            string brokenPathInput = @"%INVALID_ENV_VAR_TOKEN%\target.exe";

            var serviceDto = new ServiceDto
            {
                ExecutablePath = brokenPathInput
            };

            _mockNamedPipesService.Setup(r => r.GetByName(serviceName, It.IsAny<CancellationToken>())).Returns(serviceDto);

            // Force the injected path utility framework to throw targeted exceptions on matching executions
            _mockProcessHelper
                .Setup(p => p.ResolvePath(brokenPathInput))
                .Throws((Exception)Activator.CreateInstance(exceptionType));

            // Act
            var (result, log) = LogCapture.Run(() => StartOptionsParser.Parse(_mockNamedPipesService.Object, _mockProcessHelper.Object, args));

            // Assert
            // The catch filters handle the problem, log an error diagnostic, and return the raw configuration text string token intact.
            Assert.Equal(brokenPathInput, result.ExecutablePath);
            Assert.Contains($"Service '{serviceName}': stored ExecutablePath location resolution failed or is invalid", log);
        }

        #endregion

        #region ProcessPriority Switch Strategy Matrix

        [Theory]
        [InlineData(ProcessPriority.Idle, ProcessPriorityClass.Idle)]
        [InlineData(ProcessPriority.BelowNormal, ProcessPriorityClass.BelowNormal)]
        [InlineData(ProcessPriority.Normal, ProcessPriorityClass.Normal)]
        [InlineData(ProcessPriority.AboveNormal, ProcessPriorityClass.AboveNormal)]
        [InlineData(ProcessPriority.High, ProcessPriorityClass.High)]
        [InlineData(ProcessPriority.RealTime, ProcessPriorityClass.RealTime)]
        public void MapPriority_ValidEnumStates_ReturnCorrectSystemClass(ProcessPriority input, ProcessPriorityClass expected)
        {
            // Arrange & Act
            var result = StartOptionsParser.MapPriority(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void MapPriority_UndefinedValueCast_ReturnsNormalDefaultClass()
        {
            // Arrange
            // Force an undefined integer allocation state choice cast into the enum container structure
            ProcessPriority corruptedPriority = (ProcessPriority)8888;

            // Act
            var result = StartOptionsParser.MapPriority(corruptedPriority);

            // Assert
            // Standard execution gracefully hits the fallback default condition path and returns Normal
            Assert.Equal(ProcessPriorityClass.Normal, result);
        }

        #endregion
    }
}
