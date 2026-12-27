using Moq;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.Data;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.NamedPipes;
using Servy.Service.CommandLine;
using Servy.Service.Helpers;
using Servy.Service.ProcessManagement;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using Xunit;
using ServiceHelper = Servy.Service.Helpers.ServiceHelper;

namespace Servy.Service.UnitTests.Helpers
{
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class ServiceHelperTestsCollection
    {
        /// <summary>Collection name; reference this instead of repeating the string literal.</summary>
        public const string Name = "ServiceHelperTests";

        // Enforces strict sequential isolation across the execution suite
    }

    [Collection(ServiceHelperTestsCollection.Name)]
    public class ServiceHelperTests
    {
        private readonly Mock<ICommandLineProvider> _mockCommandLineProvider;
        private readonly Mock<IProcessHelper> _mockProcessHelper;
        private readonly Mock<INamedPipesService> _mockNamedPipesService;
        private readonly ServiceHelper _helper;

        public ServiceHelperTests()
        {
            _mockCommandLineProvider = new Mock<ICommandLineProvider>();
            _mockProcessHelper = new Mock<IProcessHelper>();
            _mockNamedPipesService = new Mock<INamedPipesService>();

            // Default setup to pass validation so we can isolate specific test cases
            _mockProcessHelper.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);

            _helper = new ServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object);
        }

        private class TestableServiceHelper : ServiceHelper
        {
            private readonly Queue<bool> _waitForExitResults = new Queue<bool>();

            public int RestarterExeMaxWaitMsOverride { get; set; } = 300000;
            public int RestarterKillGracePeriodMsOverride { get; set; } = 5000;
            public bool KillCalled { get; private set; }
            public bool ShouldKillThrow { get; set; }
            public List<int> WaitBudgetsMs { get; } = new List<int>();

            public TestableServiceHelper(ICommandLineProvider commandLineProvider, IProcessHelper processHelper)
                : base(commandLineProvider, processHelper)
            {
            }

            public void QueueWaitForExitResult(bool result)
            {
                _waitForExitResults.Enqueue(result);
            }

            protected override int GetRestarterExeMaxWaitMs()
                => RestarterExeMaxWaitMsOverride;

            protected override int GetRestarterKillGracePeriodMs()
                => RestarterKillGracePeriodMsOverride;

            protected override bool WaitForProcessExit(Process process, int milliseconds)
            {
                WaitBudgetsMs.Add(milliseconds);

                if (_waitForExitResults.Count > 0)
                {
                    return _waitForExitResults.Dequeue();
                }

                return true;
            }

            protected override void KillProcess(Process process)
            {
                KillCalled = true;
                if (ShouldKillThrow)
                {
                    throw new InvalidOperationException("No process is associated with this object.");
                }
            }
        }

        #region Initialization Verification Tests

        [Fact]
        public void Constructor_NullCommandLineProvider_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>("commandLineProvider", () => new ServiceHelper(null, _mockProcessHelper.Object));
        }

        [Fact]
        public void Constructor_NullProcessHelper_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>("processHelper", () => new ServiceHelper(_mockCommandLineProvider.Object, null));
        }

        #endregion

        #region LogStartupArguments Tests (Public & Sensitive Data Masking)

        [Fact]
        public void LogStartupArguments_LogsPublicData()
        {
            // Arrange
            var options = new StartOptions
            {
                ServiceName = "TestService",
                ExecutablePath = "C:\\test.exe",
                EnableDebugLogs = false
            };

            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.LogStartupArguments(options, mockLog.Object);

            // Assert
            // The public dump is a report, so the title is its own argument and the composed
            // sections arrive in the body rather than flattened into one Info message.
            mockLog.Verify(l => l.Report(LogLevel.Info, It.Is<string>(t =>
                t.IndexOf("Startup Parameters", StringComparison.OrdinalIgnoreCase) >= 0), It.IsAny<string>()),
                Times.Once);

            mockLog.Verify(l => l.Report(LogLevel.Info, It.IsAny<string>(), It.Is<string>(b => b.Contains("serviceName: TestService"))), Times.Once);
        }

        [Fact]
        public void LogStartupArguments_LogsPreserveServiceStateNextToTheOtherStartupOptions()
        {
            // Arrange (#8384)
            var options = new StartOptions
            {
                ServiceName = "TestService",
                ExecutablePath = "C:\\test.exe",
                EnableConsoleUI = false,
                PreserveServiceState = true,
                PreservedStartupType = ServiceStartType.AutomaticDelayedStart,
            };
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.LogStartupArguments(options, mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Report(LogLevel.Info, It.IsAny<string>(), It.Is<string>(b =>
                b.Contains("- enableConsoleUI: False\n- preserveServiceState: True\n- preservedStartupType: AutomaticDelayedStart\n"))), Times.Once);
        }

        [Fact]
        public void LogStartupArguments_HeartbeatUrlWithCredentials_LogsMaskedUrlAndNoSecrets()
        {
            // Arrange
            var options = new StartOptions
            {
                ServiceName = "TestService",
                ExecutablePath = "C:\\test.exe",
                EnableDebugLogs = false,
                HeartbeatUrl = "https://hbUser:hbPassw0rd@hc-ping.com/12345678-abcd-ef01-2345?token=QueryTokenSecret"
            };

            var bodies = new List<string>();
            var mockLog = new Mock<IServyLogger>();
            mockLog
                .Setup(l => l.Report(It.IsAny<LogLevel>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<LogLevel, string, string>((level, title, body) => bodies.Add(body));

            // Act
            _helper.LogStartupArguments(options, mockLog.Object);

            // Assert
            string dump = string.Join(Environment.NewLine, bodies);
            Assert.Contains("- heartbeatUrl: https://hc-ping.com/12345... [MASKED]", dump);
            Assert.DoesNotContain("hbUser", dump);
            Assert.DoesNotContain("hbPassw0rd", dump);
            Assert.DoesNotContain("12345678-abcd", dump);
            Assert.DoesNotContain("QueryTokenSecret", dump);
        }

        [Fact]
        public void LogStartupArguments_NullOptions_LogsError()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => _helper.LogStartupArguments(null, mockLog.Object));
        }

        [Fact]
        public void LogStartupArguments_EnableDebugLogsTrue_LogsMaskedSensitiveDataToTextLog()
        {
            // Arrange
            var mockEventLog = new Mock<IServyLogger>();

            var options = new StartOptions
            {
                ServiceName = "SecureService",
                EnableDebugLogs = true,
                ExecutableArgs = "--password=SuperSecretPassword --api_key DB12345 --port 8080",
                FailureProgramExecutableArgs = "/token:SecretToken123 /normalArg test",
                EnvironmentVariables = new List<EnvironmentVariable>
                {
                    new EnvironmentVariable { Name = "DB_PASSWORD", Value = "SqlPass123" },
                    new EnvironmentVariable { Name = "AZURE_CREDENTIALS", Value = "{\"clientSecret\":\"SecretAzureKey\"}" },
                    new EnvironmentVariable { Name = "NORMAL_ENV", Value = "PublicValue" }
                },
                PreLaunchExecutableArgs = "connect --jwt=TokenVal",
                PreLaunchEnvironmentVariables = new List<EnvironmentVariable>
                {
                    new EnvironmentVariable { Name = "AUTH_TOKEN", Value = "JwtSecret" }
                },
                PostLaunchExecutableArgs = "--session \"Active Session Id\"",
                PreStopExecutableArgs = "stop --cert-thumbprint abcde123",
                PostStopExecutableArgs = "cleanup --pat SecretPatToken"
            };

            // Capture public parameters logged through the IServyLogger interface. The public dump
            // is emitted as a report, so title and body are captured as the one entry they compose.
            var publicLoggedEntries = new List<string>();
            mockEventLog
                .Setup(l => l.Report(It.IsAny<LogLevel>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<LogLevel, string, string>((_, title, body) => publicLoggedEntries.Add(title + Environment.NewLine + body));

            // Act
            // LogCapture routes the static Logger into a private temp directory (the logDirectory
            // seam from #5459) so the test never creates or re-ACLs the product's own logs directory.
            string textLogOutput = LogCapture.Run(() => _helper.LogStartupArguments(options, mockEventLog.Object));

            // Assert
            string publicLogOutput = string.Join(Environment.NewLine, publicLoggedEntries);
            string combinedLogOutput = publicLogOutput + Environment.NewLine + textLogOutput;

            // 0. The dump actually happened on the channels under test
            Assert.NotEmpty(publicLoggedEntries);
            Assert.Contains("Startup Parameters", publicLogOutput, StringComparison.OrdinalIgnoreCase);
            Assert.NotEmpty(textLogOutput);
            Assert.Contains("Startup Parameters - SENSITIVE DATA", textLogOutput, StringComparison.OrdinalIgnoreCase);

            // 1. SECURITY TRACE CHECKS: Explicitly confirm no raw secret values were leaked anywhere
            Assert.DoesNotContain("SuperSecretPassword", combinedLogOutput);
            Assert.DoesNotContain("DB12345", combinedLogOutput);
            Assert.DoesNotContain("SecretToken123", combinedLogOutput);
            Assert.DoesNotContain("SqlPass123", combinedLogOutput);
            Assert.DoesNotContain("SecretAzureKey", combinedLogOutput);
            Assert.DoesNotContain("TokenVal", combinedLogOutput);
            Assert.DoesNotContain("JwtSecret", combinedLogOutput);
            Assert.DoesNotContain("Active Session Id", combinedLogOutput);
            Assert.DoesNotContain("abcde123", combinedLogOutput);
            Assert.DoesNotContain("SecretPatToken", combinedLogOutput);

            // 2. Sensitive values were emitted in masked form in the local text log
            Assert.Contains("********", textLogOutput);
            Assert.Contains("--password=********", textLogOutput);
            Assert.Contains("DB_PASSWORD", textLogOutput); // key kept for diagnosability
            Assert.Contains("AZURE_CREDENTIALS=********", textLogOutput);

            // 3. Confirm separation: Sensitive log section is present in text log, but NOT sent to the event logger interface
            Assert.DoesNotContain("SENSITIVE DATA", publicLogOutput);

            // 4. Non-sensitive data is untouched and present
            Assert.Contains("PublicValue", textLogOutput);
            Assert.Contains("--port 8080", textLogOutput);
            Assert.Contains("/normalArg test", textLogOutput);
        }

        [Theory]
        [InlineData("HTTPS_PROXY", "http://corp%5Cbob:s3cr3t@proxy:8080", "http://********@proxy:8080")]
        [InlineData("REDIS_URLS", "redis://:s3cr3t@c1:6379/0,redis://:s3cr3t@c2:6379/0", "redis://********@c1:6379/0,redis://********@c2:6379/0")]
        [InlineData("JAVA_OPTS", "-Dhttp.proxyPassword=s3cr3t -Xmx1g", "-Dhttp.proxyPassword=******** -Xmx1g")]
        [InlineData("APP_DB", "Server=x;User Id=sa;Password=s3cr3t", "Server=x;User Id=sa;Password=********")]
        [InlineData("APP_ARGS", "--token s3cr3t --verbose", "--token ******** --verbose")]
        [InlineData("TS_AUTHKEY", "s3cr3t", "********")]
        public void LogStartupArguments_EnvironmentVariableValueWithSecret_LogsMaskedValue(string name, string value, string expected)
        {
            // Arrange
            var mockEventLog = new Mock<IServyLogger>();
            var options = new StartOptions
            {
                ServiceName = "SecureService",
                EnableDebugLogs = true,
                EnvironmentVariables = new List<EnvironmentVariable>
                {
                    new EnvironmentVariable { Name = name, Value = value }
                }
            };

            // Act
            string textLogOutput = LogCapture.Run(() => _helper.LogStartupArguments(options, mockEventLog.Object));

            // Assert
            Assert.Contains($"{name}={expected}", textLogOutput);
            Assert.DoesNotContain("s3cr3t", textLogOutput);
        }

        [Fact]
        public void LogStartupArguments_EveryOptionSet_LogsEachPublicValueUnderItsOwnLabel()
        {
            // Arrange
            // Every text and number differs from its default and from its neighbours, so a swapped or dropped line cannot
            // pass. LogStartupArguments_OneFlagSet_LogsOnlyThatFlagAsTrue covers the flags.
            var options = CreateDistinctOptions();
            string body = null;
            var mockLog = new Mock<IServyLogger>();
            mockLog
                .Setup(l => l.Report(LogLevel.Info, It.IsAny<string>(), It.IsAny<string>()))
                .Callback<LogLevel, string, string>((level, title, b) => body = b);

            // Act
            _helper.LogStartupArguments(options, mockLog.Object);

            // Assert
            var expected = new[]
            {
                "- serviceName: Svc", "- realExePath: exe-main", "- startupDirectory: dir-main", "- priority: High", "- cpuAffinity: 0-3",
                "- startTimeoutInSeconds: 11", "- stopTimeoutInSeconds: 12",
                "- stdoutFilePath: out-main", "- stderrFilePath: err-main", "- rotationSizeInBytes: 13", "- maxRotations: 14",
                "- heartbeatInterval: 15", "- maxFailedChecks: 16", "- recoveryAction: RestartComputer", "- maxRestartAttempts: 17",
                "- heartbeatUrlTimeoutSeconds: 18", "- failureProgramPath: exe-failure", "- failureProgramStartupDirectory: dir-failure",
                "- preLaunchExecutablePath: exe-prelaunch", "- preLaunchStartupDirectory: dir-prelaunch",
                "- preLaunchStdoutPath: out-prelaunch", "- preLaunchStderrPath: err-prelaunch",
                "- preLaunchTimeout: 19", "- preLaunchRetryAttempts: 20",
                "- postLaunchExecutablePath: exe-postlaunch", "- postLaunchStartupDirectory: dir-postlaunch",
                "- preStopExecutablePath: exe-prestop", "- preStopStartupDirectory: dir-prestop", "- preStopTimeout: 21",
                "- postStopExecutablePath: exe-poststop", "- postStopStartupDirectory: dir-poststop",
            };
            var lines = body.Split('\n');
            Assert.All(expected, line => Assert.Contains(line, lines));
        }

        [Theory]
        [InlineData(nameof(StartOptions.EnableConsoleUI), "enableConsoleUI")]
        [InlineData(nameof(StartOptions.PreserveServiceState), "preserveServiceState")]
        [InlineData(nameof(StartOptions.EnableSizeRotation), "enableSizeRotation")]
        [InlineData(nameof(StartOptions.EnableDateRotation), "enableDateRotation")]
        [InlineData(nameof(StartOptions.UseLocalTimeForRotation), "useLocalTimeForRotation")]
        [InlineData(nameof(StartOptions.EnableDebugLogs), "enableDebugLogs")]
        [InlineData(nameof(StartOptions.EnableHealthMonitoring), "enableHealthMonitoring")]
        [InlineData(nameof(StartOptions.RecoveryOnCleanExit), "recoveryOnCleanExit")]
        [InlineData(nameof(StartOptions.EnableHeartbeatUrlFlags), "enableHeartbeatUrlFlags")]
        [InlineData(nameof(StartOptions.AllowOverriddenRuntimeVars), "allowOverriddenRuntimeVars")]
        [InlineData(nameof(StartOptions.PreLaunchIgnoreFailure), "preLaunchIgnoreFailure")]
        [InlineData(nameof(StartOptions.PreStopLogAsError), "preStopLogAsError")]
        public void LogStartupArguments_OneFlagSet_LogsOnlyThatFlagAsTrue(string property, string label)
        {
            // Arrange
            // Start from every flag off, so the one line that reads True must belong to the flag under test.
            var options = CreateDistinctOptions();
            foreach (var flag in typeof(StartOptions).GetProperties().Where(p => p.PropertyType == typeof(bool)))
            {
                flag.SetValue(options, flag.Name == property);
            }
            string body = null;
            var mockLog = new Mock<IServyLogger>();
            mockLog
                .Setup(l => l.Report(LogLevel.Info, It.IsAny<string>(), It.IsAny<string>()))
                .Callback<LogLevel, string, string>((level, title, b) => body = b);

            // Act
            // The debug flag also writes the sensitive report through the static Logger, which LogCapture redirects.
            LogCapture.Run(() => _helper.LogStartupArguments(options, mockLog.Object));

            // Assert
            var trueLines = body.Split('\n').Where(line => line.EndsWith(": True", StringComparison.Ordinal));
            Assert.Equal(new[] { $"- {label}: True" }, trueLines);
        }

        [Fact]
        public void LogStartupArguments_DateRotationType_LogsTheConfiguredType()
        {
            // Arrange
            var options = CreateDistinctOptions();
            options.DateRotationType = DateRotationType.Weekly; // not the default
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.LogStartupArguments(options, mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Report(LogLevel.Info, It.IsAny<string>(), It.Is<string>(b => b.Contains("- dateRotationType: Weekly\n"))), Times.Once);
        }

        [Fact]
        public void LogStartupArguments_EnableDebugLogsTrue_LogsEachSensitiveValueUnderItsOwnLabel()
        {
            // Arrange
            var options = CreateDistinctOptions();
            options.EnableDebugLogs = true;

            // Act
            string log = LogCapture.Run(() => _helper.LogStartupArguments(options, new Mock<IServyLogger>().Object));

            // Assert
            // Each line of the file starts with a timestamp and the level: "[...] [INFO] | text".
            var lines = log.Split('\n').Select(line => line.TrimEnd()).ToArray();
            var expected = new[]
            {
                "- realArgs: args-main", "- failureProgramArgs: args-failure", "- environmentVariables: A=1; B=2",
                "- preLaunchExecutableArgs: args-prelaunch", "- preLaunchEnvironmentVariables: None",
                "- postLaunchExecutableArgs: args-postlaunch", "- preStopExecutableArgs: args-prestop", "- postStopExecutableArgs: args-poststop",
            };
            Assert.All(expected, text => Assert.Contains(lines, line => line.EndsWith("| " + text, StringComparison.Ordinal)));
        }

        #endregion

        #region EnsureValidStartupDirectory Tests

        [Fact]
        public void EnsureValidStartupDirectory_ValidDirectory_RemainsUnchanged()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();
            string validDir = Path.GetTempPath();
            var options = new StartOptions { StartupDirectory = validDir };

            // Act
            _helper.EnsureValidStartupDirectory(options, mockLog.Object);

            // Assert
            Assert.Equal(validDir, options.StartupDirectory);
            mockLog.Verify(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public void EnsureValidStartupDirectory_FallbacksToExecutableDirectory_IfInvalid()
        {
            // Arrange
            var options = new StartOptions
            {
                StartupDirectory = "C:\\InvalidPath_That_Does_Not_Exist",
                ExecutablePath = "C:\\Windows\\System32\\notepad.exe"
            };
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.EnsureValidStartupDirectory(options, mockLog.Object);

            // Assert
            Assert.Equal(Path.GetDirectoryName(options.ExecutablePath), options.StartupDirectory);
            mockLog.Verify(l => l.Warn(It.Is<string>(s => s.Contains("Falling back to")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void EnsureValidStartupDirectory_InvalidDirectoryAndEmptyExePath_FallsBackToSystem32()
        {
            // Arrange
            var options = new StartOptions { StartupDirectory = " ", ExecutablePath = null };
            string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.EnsureValidStartupDirectory(options, mockLog.Object);

            // Assert
            Assert.Equal(system32, options.StartupDirectory);
        }

        [Fact]
        public void EnsureValidStartupDirectory_ExecutableWithoutAFolder_FallsBackToSystem32AndNamesTheEmptyValue()
        {
            // Arrange
            // Path.GetDirectoryName returns an empty string, not null, for a bare file name.
            var options = new StartOptions { StartupDirectory = " ", ExecutablePath = "app.exe" };
            string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.EnsureValidStartupDirectory(options, mockLog.Object);

            // Assert
            Assert.Equal(system32, options.StartupDirectory);
            mockLog.Verify(l => l.Warn(
                $"Working directory '[Empty]' is invalid or inaccessible. Falling back to '{system32}'.",
                It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void EnsureValidStartupDirectory_MissingDirectory_NamesItInTheWarning()
        {
            // Arrange
            string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string fallback = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
            var options = new StartOptions { StartupDirectory = missing, ExecutablePath = Path.Combine(fallback, "app.exe") };
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.EnsureValidStartupDirectory(options, mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Warn(
                $"Working directory '{missing}' is invalid or inaccessible. Falling back to '{fallback}'.",
                It.IsAny<Exception>()), Times.Once);
        }

        #endregion

        #region ICommandLineProvider & Options Parsing Tests

        [Fact]
        public void GetArgs_ReturnsArgsFromProvider()
        {
            // Arrange
            var expectedArgs = new[] { "arg1", "arg2" };
            _mockCommandLineProvider.Setup(p => p.GetArgs()).Returns(expectedArgs);

            // Act
            var result = _helper.GetArgs();

            // Assert
            Assert.Equal(expectedArgs, result);
        }

        [Fact]
        public void ParseOptions_EmptyArgs_ThrowsArgumentExceptionFromParser()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentException>(() => _helper.ParseOptions(_mockNamedPipesService.Object, new string[0]));
        }

        [Fact]
        public void ParseOptions_WithAServiceName_ReadsThatServiceFromTheHost()
        {
            // Arrange
            _mockNamedPipesService
                .Setup(p => p.GetByName("MyService", It.IsAny<CancellationToken>()))
                .Returns(new Servy.Core.DTOs.ServiceDto { Name = "MyService", CpuAffinity = "0-3" });

            // Act
            var options = _helper.ParseOptions(_mockNamedPipesService.Object, new[] { "Servy.Service.exe", "MyService" });

            // Assert
            Assert.Equal("MyService", options.ServiceName);
            Assert.Equal("0-3", options.CpuAffinity);
        }

        #endregion

        #region ValidateAndLog Tests

        [Fact]
        public void ValidateAndLog_NullOptions_ThrowsArgumentNullException()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => _helper.ValidateAndLog(null, mockLog.Object));
        }

        [Fact]
        public void ValidateAndLog_AllPathsValid_ReturnsTrue_NoErrorsLogged()
        {
            // Arrange
            var options = new StartOptions
            {
                ServiceName = "TestService",
                ExecutablePath = @"C:\app\exe.exe",
                FailureProgramPath = @"C:\app\failure.exe",
                PreLaunchExecutablePath = @"C:\app\pre.exe",
                PostLaunchExecutablePath = @"C:\app\post.exe"
            };

            var mockLog = new Mock<IServyLogger>();

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.True(result);
            mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public void ValidateAndLog_ExecutablePath_NullOrWhitespace_ReturnsFalse_LogsError()
        {
            // Arrange
            var options = new StartOptions { ServiceName = "TestService", ExecutablePath = " " };
            var mockLog = new Mock<IServyLogger>();

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.False(result);
            mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("not provided")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void ValidateAndLog_ServiceName_Empty_ReturnsFalse_LogsError()
        {
            // Arrange
            var options = new StartOptions { ServiceName = "", ExecutablePath = "C:\\test.exe" };
            var mockLog = new Mock<IServyLogger>();

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.False(result);
            mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("Service name empty")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void ValidateAndLog_ExecutablePath_Invalid_ReturnsFalse_LogsError()
        {
            // Arrange
            var options = new StartOptions
            {
                ServiceName = "TestService",
                ExecutablePath = @"C:\Nonexistent\fake.exe"
            };

            var mockLog = new Mock<IServyLogger>();

            _mockProcessHelper.Setup(ph => ph.ValidatePath(options.ExecutablePath, It.IsAny<bool>())).Returns(false);

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.False(result);
            mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("is invalid")), It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void ValidateAndLog_LogsTheStartupArgumentsBeforeAFailedValidation()
        {
            // Arrange
            // An invalid configuration is the case the dump is needed for.
            var options = new StartOptions { ServiceName = "TestService", ExecutablePath = " " };
            var mockLog = new Mock<IServyLogger>();

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.False(result);
            mockLog.Verify(l => l.Report(LogLevel.Info, "[Startup Parameters]", It.Is<string>(b => b.Contains("- serviceName: TestService\n"))), Times.Once);
        }

        [Theory]
        [InlineData(null, "Executable path not provided.")]
        [InlineData(@"C:\Nonexistent\fake.exe", @"Executable path C:\Nonexistent\fake.exe is invalid.")]
        public void ValidateAndLog_PathViolation_NamesTheFieldAndTheValue(string executablePath, string expected)
        {
            // Arrange
            var options = new StartOptions { ServiceName = "TestService", ExecutablePath = executablePath };
            var mockLog = new Mock<IServyLogger>();
            _mockProcessHelper.Setup(ph => ph.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns(false);

            // Act
            var result = _helper.ValidateAndLog(options, mockLog.Object);

            // Assert
            Assert.False(result);
            mockLog.Verify(l => l.Error(expected, It.IsAny<Exception>()), Times.Once);
        }

        #endregion

        #region RestartProcess Tests

        [Fact]
        public void RestartProcess_NullStartAction_ThrowsArgumentNullException()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => _helper.RestartProcess(
                null, null, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, cancellationToken: CancellationToken.None));
        }

        [Fact]
        public void RestartProcess_ProcessActive_StopsParentAndDescendantsThenRestarts()
        {
            // Arrange
            var startTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.StartTime).Returns(startTime);
            mockProcess.Setup(p => p.HasExited).Returns(false);

            var mockLog = new Mock<IServyLogger>();
            var environment = new List<EnvironmentVariable> { new EnvironmentVariable { Name = "K", Value = "V" } };

            using (var cancellation = new CancellationTokenSource())
            {
                (string Exe, string Args, string Dir, List<EnvironmentVariable> Env, bool Allow, CancellationToken Token)? seen = null;
                StartProcessCallback startAction =
                    (exe, args, dir, env, allowOverriddenRuntimeVars, ct) =>
                    {
                        seen = (exe, args, dir, env, allowOverriddenRuntimeVars, ct);
                        return true;
                    };

                // Act
                // allowOverriddenRuntimeVars is true, deliberately not its default, so it cannot be replaced by a literal false
                _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", environment, true, mockLog.Object, 1000, cancellation.Token);

                // Assert
                mockProcess.Verify(p => p.Stop(1000), Times.Once);
                mockProcess.Verify(p => p.StopDescendants(1234, startTime, 1000), Times.Once);
                mockProcess.Verify(p => p.Dispose(), Times.Once);

                Assert.NotNull(seen);
                Assert.Equal("exe", seen.Value.Exe);
                Assert.Equal("args", seen.Value.Args);
                Assert.Equal("dir", seen.Value.Dir);
                Assert.Same(environment, seen.Value.Env);
                Assert.True(seen.Value.Allow);
                Assert.Equal(cancellation.Token, seen.Value.Token);
                mockLog.Verify(l => l.Info("Process restarted.", It.IsAny<Exception>()), Times.Once);
            }
        }

        [Fact]
        public void RestartProcess_ProcessActive_StopsAndSweepsTheOldProcessBeforeTheNewOneStarts()
        {
            // Arrange
            var calls = new List<string>();
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.HasExited).Returns(false);
            mockProcess.Setup(p => p.Stop(It.IsAny<int>())).Callback(() => calls.Add("stop"));
            mockProcess.Setup(p => p.StopDescendants(It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<int>())).Callback(() => calls.Add("sweep"));
            StartProcessCallback startAction = (exe, args, dir, env, allowOverriddenRuntimeVars, ct) =>
            {
                calls.Add("start");
                return true;
            };

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, new Mock<IServyLogger>().Object, 1000, CancellationToken.None);

            // Assert
            Assert.Equal(new[] { "stop", "sweep", "start" }, calls);
        }

        [Fact]
        public void RestartProcess_ProcessInfoAccessThrows_CatchesErrorAndContinuesStopSequence()
        {
            // Arrange
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Throws(new InvalidOperationException("Process already killed externally."));
            mockProcess.Setup(p => p.HasExited).Returns(true);

            var mockLog = new Mock<IServyLogger>();
            bool startActionInvoked = false;
            StartProcessCallback startAction =
                (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => startActionInvoked = true;

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            mockLog.Verify(l => l.Warn(It.Is<string>(s => s.Contains("error while getting process PID")), It.IsAny<Exception>()), Times.Once);
            // The parent is gone, so it is not stopped again, but its descendants are still swept,
            // with the unknown lineage passed through as it stands
            mockProcess.Verify(p => p.Stop(It.IsAny<int>()), Times.Never);
            mockProcess.Verify(p => p.StopDescendants(0, DateTime.MinValue, 1000), Times.Once);
            mockProcess.Verify(p => p.Dispose(), Times.Once);
            Assert.True(startActionInvoked);
        }

        [Fact]
        public void RestartProcess_ProcessAlreadyExited_SkipsStopButStillSweepsDescendants()
        {
            // Arrange
            var startTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.StartTime).Returns(startTime);
            mockProcess.Setup(p => p.HasExited).Returns(true);

            var mockLog = new Mock<IServyLogger>();
            StartProcessCallback startAction = (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => true;

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            mockProcess.Verify(p => p.Stop(It.IsAny<int>()), Times.Never);
            mockProcess.Verify(p => p.StopDescendants(1234, startTime, 1000), Times.Once);
        }

        [Fact]
        public void RestartProcess_ProcessStopThrows_CatchesErrorAndRestartsAnyway()
        {
            // Arrange
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.HasExited).Returns(false);
            mockProcess.Setup(p => p.Stop(It.IsAny<int>())).Throws(new UnauthorizedAccessException("Access Denied"));

            var mockLog = new Mock<IServyLogger>();
            bool startActionInvoked = false;
            StartProcessCallback startAction =
                (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => startActionInvoked = true;

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("proceeding with launch anyway")), It.IsAny<UnauthorizedAccessException>()), Times.Once);
            mockProcess.Verify(p => p.Dispose(), Times.Once);
            Assert.True(startActionInvoked);
        }

        [Fact]
        public void RestartProcess_StopDescendantsThrows_LogsWarningAndRestartsAnyway()
        {
            // Arrange
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.StartTime).Returns(DateTime.Now);
            mockProcess.Setup(p => p.HasExited).Returns(false);
            mockProcess.Setup(p => p.StopDescendants(It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<int>()))
                .Throws(new InvalidOperationException("Snapshot failed"));

            var mockLog = new Mock<IServyLogger>();
            bool startActionInvoked = false;
            StartProcessCallback startAction =
                (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => startActionInvoked = true;

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            // Stop() itself succeeds here; only the descendant sweep fails, which is the inner of the
            // two nested "log and keep going" catches.
            mockProcess.Verify(p => p.Stop(1000), Times.Once);
            mockLog.Verify(l => l.Warn(It.Is<string>(s => s.Contains("descendant cleanup failed")), It.IsAny<Exception>()), Times.Once);
            mockProcess.Verify(p => p.Dispose(), Times.Once);
            Assert.True(startActionInvoked);
            mockLog.Verify(l => l.Info("Process restarted.", It.IsAny<Exception>()), Times.Once);
        }

        [Fact]
        public void RestartProcess_StartActionThrows_LogsErrorAndStillDisposesProcess()
        {
            // Arrange
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.StartTime).Returns(DateTime.Now);
            mockProcess.Setup(p => p.HasExited).Returns(false);

            var mockLog = new Mock<IServyLogger>();
            StartProcessCallback startAction =
                (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => { throw new InvalidOperationException("Launch failed"); };

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            // The whole stop sequence succeeds here and only the relaunch throws, so the exception
            // reaches the method's outer catch - the one arm the sibling tests above never enter,
            // because each of their exceptions is swallowed by one of the two inner catches first.
            // The message is matched by prefix because this branch interpolates the resolved path.
            mockProcess.Verify(p => p.Stop(1000), Times.Once);
            mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("Failed to restart process")), It.IsAny<InvalidOperationException>()), Times.Once);
            mockProcess.Verify(p => p.Dispose(), Times.Once);
        }

        [Fact]
        public void RestartProcess_StartActionSkipsTheLaunch_DoesNotLogProcessRestarted()
        {
            // Arrange
            var mockProcess = new Mock<IProcessWrapper>();
            mockProcess.Setup(p => p.Id).Returns(1234);
            mockProcess.Setup(p => p.StartTime).Returns(DateTime.Now);
            mockProcess.Setup(p => p.HasExited).Returns(false);

            var mockLog = new Mock<IServyLogger>();
            bool startActionInvoked = false;
            StartProcessCallback startAction =
                (exe, args, dir, env, allowOverriddenRuntimeVars, ct) =>
                {
                    // The callback declines the launch, as the service's relaunch does once a stop has begun
                    startActionInvoked = true;
                    return false;
                };

            // Act
            _helper.RestartProcess(mockProcess.Object, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None);

            // Assert
            // The old process is still stopped and disposed, but no new one exists, so the success line
            // would be false
            Assert.True(startActionInvoked);
            mockProcess.Verify(p => p.Stop(1000), Times.Once);
            mockProcess.Verify(p => p.Dispose(), Times.Once);
            mockLog.Verify(l => l.Info("Process restarted.", It.IsAny<Exception>()), Times.Never);
            mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public void RestartProcess_NoOldProcess_StartsTheNewOneWithoutAWarning()
        {
            // Arrange
            // The service passes null when it no longer holds a child process.
            var mockLog = new Mock<IServyLogger>();
            bool started = false;
            StartProcessCallback startAction = (exe, args, dir, env, allowOverriddenRuntimeVars, ct) => started = true;

            // Act
            var exception = Record.Exception(() => _helper.RestartProcess(
                null, startAction, "exe", "args", "dir", new List<EnvironmentVariable>(), false, mockLog.Object, 1000, CancellationToken.None));

            // Assert
            Assert.Null(exception);
            Assert.True(started);
            mockLog.Verify(l => l.Info("Process restarted.", It.IsAny<Exception>()), Times.Once);
            mockLog.Verify(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        #endregion

        #region RestartService Tests

        [Fact]
        public void RestartService_RestarterFailsToStart_LogsErrorAndAborts()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            using (new PlaceholderRestarter())
            {
                // Mock the process helper to return null. This guarantees we bypass the multi-minute
                // constant timeout loop and safely test the start failure pathway without deleting production binaries.
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns((Process)null);

                // Act
                _helper.RestartService("TestServiceToRecovery", mockLog.Object);

                // Assert
                // Verify that the start failure branch executed cleanly and surfaced the corresponding error profile
                mockLog.Verify(l => l.Error("Failed to start Servy.Restarter.Net48.exe.", It.IsAny<Exception>()), Times.Once);
            }
        }

        [Theory]
        [InlineData("My Service", "My Service")]
        [InlineData("My:Service", "My%3AService")]
        public void RestartService_PassesTheServiceNameAndItsOwnLogFolder(string serviceName, string expectedFolderName)
        {
            // Arrange: the restarter runs under the service account, which can only write logs\services\<ServiceName>\
            var mockLog = new Mock<IServyLogger>();
            ProcessStartInfo started = null;

            using (new PlaceholderRestarter())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => started = psi)
                    .Returns((Process)null);

                // Act
                _helper.RestartService(serviceName, mockLog.Object);

                // Assert: the restarter logs in the same encoded folder the wrapper logs in
                var expectedFolder = Path.Combine(AppConfig.ServiceLogsFolderPath, expectedFolderName);
                Assert.NotNull(started);
                Assert.Equal($"\"{serviceName}\" \"{expectedFolder}\"", started.Arguments);
                Assert.Equal(expectedFolder, Servy.Service.Service.GetLogDirectory(new[] { "Servy.Service.exe", serviceName }));
                Assert.False(started.UseShellExecute);
            }
        }

        [Fact]
        public void RestartService_RestarterExeMissing_LogsErrorAndAborts()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            var dir = GetTargetRestarterDirectory();

            var restarterPath = Path.Combine(dir, "Servy.Restarter.Net48.exe");

            // Move a real restarter out of the way rather than deleting it; the sibling test above
            // creates a placeholder at this very path, so the missing-file guard is only reachable
            // while nothing is there.
            var backupPath = restarterPath + ".missing-branch.bak";
            var moved = false;
            if (File.Exists(restarterPath))
            {
                if (File.Exists(backupPath)) File.Delete(backupPath);
                File.Move(restarterPath, backupPath);
                moved = true;
            }

            try
            {
                // Act
                _helper.RestartService("TestServiceMissingRestarter", mockLog.Object);

                // Assert
                // The guard returns before the ProcessStartInfo is built, so the start-failure
                // branch one line below it - the only branch the sibling test drives - is never reached.
                mockLog.Verify(l => l.Error("Servy.Restarter.Net48.exe not found.", It.IsAny<Exception>()), Times.Once);
                _mockProcessHelper.Verify(h => h.Start(It.IsAny<ProcessStartInfo>()), Times.Never);
            }
            finally
            {
                // Restore the artifact this test displaced, whatever the assertions did
                if (moved)
                {
                    if (File.Exists(restarterPath)) File.Delete(restarterPath);
                    File.Move(backupPath, restarterPath);
                }
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void RestartService_RestarterExits_LogsTheExitCodeAtTheMatchingLevel(int exitCode)
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // RUNTIME BOUNDARY: a real, ALREADY EXITED Process, so WaitForExit returns true
            // immediately and ExitCode reads back the value we asked for - the multi-minute
            // RestarterExeMaxWaitMs loop is never entered.
            using (new PlaceholderRestarter())
            using (var exitedProcess = new Process())
            {
                exitedProcess.StartInfo = new ProcessStartInfo
                {
                    FileName = TestProcessStarter.CmdPath,
                    Arguments = $"/c exit {exitCode}",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                exitedProcess.Start();
                exitedProcess.WaitForExit(5000);

                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(exitedProcess);

                // Act
                _helper.RestartService("TestServiceExitCode" + exitCode, mockLog.Object);

                // Assert
                if (exitCode == 0)
                {
                    mockLog.Verify(l => l.Info("Servy.Restarter.Net48.exe exited with code 0.", It.IsAny<Exception>()), Times.Once);
                    mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
                }
                else
                {
                    mockLog.Verify(l => l.Error($"Servy.Restarter.Net48.exe exited with non-zero code {exitCode}; the service restart likely failed.", It.IsAny<Exception>()), Times.Once);
                }
            }
        }

        [Fact]
        public void RestartService_StartThrows_LogsErrorAndDoesNotPropagate()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            using (new PlaceholderRestarter())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Throws(new System.ComponentModel.Win32Exception(5, "Access is denied"));

                // Act
                var ex = Record.Exception(() => _helper.RestartService("TestServiceStartThrows", mockLog.Object));

                // Assert
                // The launch failure is swallowed and logged; RestartService never propagates.
                Assert.Null(ex);
                mockLog.Verify(l => l.Error("Failed to launch restarter.", It.IsAny<Exception>()), Times.Once);
            }
        }

        [Fact]
        public void RestartService_StartsTheRestarterByItsFullPathWithoutAWindow()
        {
            // Arrange
            ProcessStartInfo started = null;

            using (new PlaceholderRestarter())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Callback<ProcessStartInfo>(psi => started = psi)
                    .Returns((Process)null);

                // Act
                _helper.RestartService("TestService", new Mock<IServyLogger>().Object);
            }

            // Assert
            Assert.Equal(AppConfig.GetServyRestarterPath(), started.FileName);
            Assert.True(started.CreateNoWindow);
        }

        #endregion

        #region RestartService Timeout & Kill Branch Tests

        [Fact]
        public void RestartService_RestarterTimesOut_KillsOrphanedProcessAndLogsError()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();
            var testableHelper = new TestableServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object)
            {
                RestarterExeMaxWaitMsOverride = 10,
                RestarterKillGracePeriodMsOverride = 10
            };

            // Queue 1st WaitForExit (RestarterExeMaxWaitMs) -> false (timeout)
            // Queue 2nd WaitForExit (RestarterKillGracePeriodMs) -> true (cleanup complete)
            testableHelper.QueueWaitForExitResult(false);
            testableHelper.QueueWaitForExitResult(true);

            using (new PlaceholderRestarter())
            using (var dummyProcess = new Process())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(dummyProcess);

                // Act
                testableHelper.RestartService("TestServiceTimeout", mockLog.Object);

                // Assert
                mockLog.Verify(l => l.Error(It.Is<string>(m => m.Contains("timed out after")), It.IsAny<Exception>()), Times.Once);
                Assert.True(testableHelper.KillCalled, "Orphaned restarter process should have been killed.");
            }
        }

        [Fact]
        public void RestartService_RestarterTimesOut_KillGracePeriodExceeded_LogsWarning()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();
            var testableHelper = new TestableServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object)
            {
                RestarterExeMaxWaitMsOverride = 10,
                RestarterKillGracePeriodMsOverride = 10
            };

            // Queue 1st WaitForExit (RestarterExeMaxWaitMs) -> false (timeout)
            // Queue 2nd WaitForExit (RestarterKillGracePeriodMs) -> false (cleanup delayed)
            testableHelper.QueueWaitForExitResult(false);
            testableHelper.QueueWaitForExitResult(false);

            using (new PlaceholderRestarter())
            using (var dummyProcess = new Process())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(dummyProcess);

                // Act
                testableHelper.RestartService("TestServiceKillWaitTimeout", mockLog.Object);

                // Assert
                mockLog.Verify(l => l.Error(It.Is<string>(m => m.Contains("timed out after")), It.IsAny<Exception>()), Times.Once);
                mockLog.Verify(l => l.Warn(It.Is<string>(m => m.Contains("kernel cleanup is taking longer than")), It.IsAny<Exception>()), Times.Once);
                Assert.True(testableHelper.KillCalled, "Orphaned restarter process should have been killed.");
            }
        }

        [Fact]
        public void RestartService_RestarterTimesOut_WaitsTheMaxWaitFirstThenTheKillGracePeriod()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();
            var testableHelper = new TestableServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object)
            {
                RestarterExeMaxWaitMsOverride = 120000,     // 2 minutes
                RestarterKillGracePeriodMsOverride = 7000   // 7 seconds
            };
            testableHelper.QueueWaitForExitResult(false);
            testableHelper.QueueWaitForExitResult(false);

            using (new PlaceholderRestarter())
            using (var dummyProcess = new Process())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(dummyProcess);

                // Act
                testableHelper.RestartService("TestServiceBudgets", mockLog.Object);

                // Assert
                Assert.Equal(new[] { 120000, 7000 }, testableHelper.WaitBudgetsMs);
                mockLog.Verify(l => l.Error(
                    "Servy.Restarter.Net48.exe timed out after 2 minutes. Forcing termination to prevent orphan conflicts.",
                    It.IsAny<Exception>()), Times.Once);
                mockLog.Verify(l => l.Warn(
                    "Restarter killed, but kernel cleanup is taking longer than 7 seconds.",
                    It.IsAny<Exception>()), Times.Once);

                // The timeout path returns after the kill: the timeout line is the only Error, and the
                // exit-code lines below the timeout block are never reached.
                mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Once);
                mockLog.Verify(l => l.Info(It.Is<string>(m => m.Contains("exited with code")), It.IsAny<Exception>()), Times.Never);
            }
        }

        [Fact]
        public void RestartService_RestarterTimesOut_KillThrowsException_LogsError()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();
            var testableHelper = new TestableServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object)
            {
                RestarterExeMaxWaitMsOverride = 10,
                ShouldKillThrow = true
            };

            // Queue 1st WaitForExit -> false (timeout), KillProcess will throw exception
            testableHelper.QueueWaitForExitResult(false);

            using (new PlaceholderRestarter())
            using (var dummyProcess = new Process())
            {
                _mockProcessHelper
                    .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                    .Returns(dummyProcess);

                // Act
                testableHelper.RestartService("TestServiceKillException", mockLog.Object);

                // Assert
                mockLog.Verify(l => l.Error(It.Is<string>(m => m.Contains("timed out after")), It.IsAny<Exception>()), Times.Once);
                mockLog.Verify(l => l.Error(It.Is<string>(m => m.Contains("Failed to kill orphaned restarter")), It.IsAny<Exception>()), Times.Once);
                Assert.True(testableHelper.KillCalled, "Orphaned restarter KillProcess should have been called.");
            }
        }

        /// <summary>
        /// Reads the four restarter seams without overriding them.
        /// </summary>
        private sealed class DefaultSeamServiceHelper : ServiceHelper
        {
            /// <summary>Creates the helper with the given dependencies.</summary>
            /// <param name="commandLineProvider">The command line provider.</param>
            /// <param name="processHelper">The process helper.</param>
            public DefaultSeamServiceHelper(ICommandLineProvider commandLineProvider, IProcessHelper processHelper)
                : base(commandLineProvider, processHelper)
            {
            }

            /// <summary>Gets the default time to wait for the restarter to exit, in milliseconds.</summary>
            public int MaxWaitMs => GetRestarterExeMaxWaitMs();

            /// <summary>Gets the default time to wait after the restarter is killed, in milliseconds.</summary>
            public int KillGracePeriodMs => GetRestarterKillGracePeriodMs();

            /// <summary>Calls the default wait for a process to exit.</summary>
            /// <param name="process">The process.</param>
            /// <param name="milliseconds">The longest time to wait, in milliseconds.</param>
            /// <returns><see langword="true"/> when the process exited in time; otherwise, <see langword="false"/>.</returns>
            public bool Wait(Process process, int milliseconds) => WaitForProcessExit(process, milliseconds);

            /// <summary>Calls the default kill of a process.</summary>
            /// <param name="process">The process.</param>
            public void Kill(Process process) => KillProcess(process);
        }

        [Fact]
        public void RestartService_DefaultWaitBudgets_AreTheConfiguredConstants()
        {
            // Arrange
            var helper = new DefaultSeamServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object);

            // Act
            int maxWaitMs = helper.MaxWaitMs;
            int killGracePeriodMs = helper.KillGracePeriodMs;

            // Assert
            Assert.Equal(AppConfig.RestarterExeMaxWaitMs, maxWaitMs);
            Assert.Equal(AppConfig.RestarterKillGracePeriodMs, killGracePeriodMs);
        }

        [Fact]
        public void RestartService_DefaultWait_ReportsAProcessThatIsStillRunning()
        {
            // Arrange
            var helper = new DefaultSeamServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object);
            using (var running = Process.GetCurrentProcess()) // no child process is needed
            {
                // Act
                bool exited = helper.Wait(running, 50);

                // Assert
                Assert.False(exited);
            }
        }

        [Fact]
        public void RestartService_DefaultKill_CallsKillOnTheProcess()
        {
            // Arrange
            var helper = new DefaultSeamServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object);
            using (var unstarted = new Process())
            {
                // Act
                // Process.Kill refuses an instance that was never started, so the exception proves the call without killing anything.
                var exception = Record.Exception(() => helper.Kill(unstarted));

                // Assert
                Assert.IsType<InvalidOperationException>(exception);
            }
        }

        #endregion

        #region RestartComputer Tests

        [Fact]
        public void RestartComputer_Success_StartsProcessWithCorrectArguments()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // RUNTIME BOUNDARY: This is a concrete Process component instance rather than a Moq proxy.
            // We encapsulate it in a using declaration to guarantee localized test runner disposal.
            using (var dummyProcess = new Process())
            {
                _mockProcessHelper
                    .Setup(p => p.Start(It.Is<ProcessStartInfo>(psi =>
                        psi.FileName.Contains("shutdown.exe") &&
                        psi.Arguments == "/r /t 0 /f" &&
                        psi.CreateNoWindow == true &&
                        psi.UseShellExecute == false)))
                    .Returns(dummyProcess);

                // Act
                _helper.RestartComputer(mockLog.Object);

                // Assert
                _mockProcessHelper.Verify(p => p.Start(It.Is<ProcessStartInfo>(psi =>
                    psi.FileName.Contains("shutdown.exe") &&
                    psi.Arguments == "/r /t 0 /f" &&
                    psi.CreateNoWindow && !psi.UseShellExecute)), Times.Once);
                mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            }
        }

        [Fact]
        public void RestartComputer_HelperThrowsException_LogsErrorCorrectly()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            _mockProcessHelper
                .Setup(p => p.Start(It.IsAny<ProcessStartInfo>()))
                .Throws(new System.ComponentModel.Win32Exception(2, "The system cannot find the file specified"));

            // Act
            _helper.RestartComputer(mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Error(
                It.Is<string>(s => s.Contains("Failed to restart computer")),
                It.IsAny<Exception>()),
                Times.Once);
        }

        [Fact]
        public void RestartComputer_ProcessStartReturnsNull_LogsError()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // Same shape as the RestartService null-return test in the RestartService Tests region: shutdown.exe never
            // starts, so the using block binds null and the guard inside it is the only thing that
            // can report the failure - no exception is thrown, so the catch below it stays out of it.
            _mockProcessHelper
                .Setup(p => p.Start(It.IsAny<ProcessStartInfo>()))
                .Returns((Process)null);

            // Act
            _helper.RestartComputer(mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Error(
                It.Is<string>(s => s.Contains("no process was started")),
                null),
                Times.Once);
        }

        [Fact]
        public void RestartComputer_StartsShutdownFromTheSystemDirectory()
        {
            // Arrange
            // A bare "shutdown.exe" would be searched for in the application folder and the current directory first.
            ProcessStartInfo started = null;
            _mockProcessHelper
                .Setup(h => h.Start(It.IsAny<ProcessStartInfo>()))
                .Callback<ProcessStartInfo>(psi => started = psi)
                .Returns((Process)null);

            // Act
            _helper.RestartComputer(new Mock<IServyLogger>().Object);

            // Assert
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), started.FileName);
        }

        #endregion

        #region RequestAdditionalTime Tests

        private class DummyService : ServiceBase { }

        /// <summary>
        /// Replaces the SCM call of <see cref="ServiceHelper.RequestAdditionalTimeCore"/>, which only
        /// succeeds for a service actually running under the SCM, so the success path and the
        /// last-resort catch become reachable from a unit test.
        /// </summary>
        private class SeamServiceHelper : ServiceHelper
        {
            private readonly Exception _throwOnCore;

            public SeamServiceHelper(ICommandLineProvider commandLineProvider, IProcessHelper processHelper, Exception throwOnCore = null)
                : base(commandLineProvider, processHelper)
            {
                _throwOnCore = throwOnCore;
            }

            public int? RequestedMilliseconds { get; private set; }

            protected override void RequestAdditionalTimeCore(ServiceBase service, int milliseconds)
            {
                RequestedMilliseconds = milliseconds;
                if (_throwOnCore != null) throw _throwOnCore;
            }
        }

        [Fact]
        public void RequestAdditionalTime_CoreSucceeds_LogsRequestedMilliseconds()
        {
            // Arrange
            var helper = new SeamServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object);

            using (var service = new DummyService())
            {
                var mockLog = new Mock<IServyLogger>();

                // Act
                helper.RequestAdditionalTime(service, 5000, mockLog.Object);

                // Assert
                Assert.Equal(5000, helper.RequestedMilliseconds);
                mockLog.Verify(l => l.Debug(It.Is<string>(s => s.Contains("Requested additional 5000 ms")), It.IsAny<Exception>()), Times.Once);
                mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            }
        }

        [Fact]
        public void RequestAdditionalTime_CoreThrowsNonInvalidOperation_LogsErrorAndDoesNotPropagate()
        {
            // Arrange - the last-resort catch, which exists so SCM signalling never crashes the service.
            // The type must not derive from InvalidOperationException or the arm above swallows it
            // silently, which rules out ObjectDisposedException; a Win32Exception is what a failing
            // SCM call actually surfaces.
            var thrown = new System.ComponentModel.Win32Exception(5, "Access is denied");
            var helper = new SeamServiceHelper(_mockCommandLineProvider.Object, _mockProcessHelper.Object, thrown);

            using (var service = new DummyService())
            {
                var mockLog = new Mock<IServyLogger>();

                // Act
                var exception = Record.Exception(() => helper.RequestAdditionalTime(service, 5000, mockLog.Object));

                // Assert
                Assert.Null(exception);
                mockLog.Verify(l => l.Error(It.Is<string>(s => s.Contains("RequestAdditionalTime failed")), thrown), Times.Once);
                mockLog.Verify(l => l.Debug(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            }
        }

        [Fact]
        public void RequestAdditionalTime_UnstartedService_SwallowsInvalidOperationException()
        {
            // Arrange
            using (var service = new DummyService())
            {
                var mockLog = new Mock<IServyLogger>();

                // Act
                var exception = Record.Exception(() => _helper.RequestAdditionalTime(service, 5000, mockLog.Object));

                // Assert
                Assert.Null(exception);
                mockLog.Verify(l => l.Debug(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
                mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            }
        }

        [Fact]
        public void RequestAdditionalTime_NullService_ReturnsEarly()
        {
            // Arrange
            var mockLog = new Mock<IServyLogger>();

            // Act
            _helper.RequestAdditionalTime(null, 5000, mockLog.Object);

            // Assert
            mockLog.Verify(l => l.Debug(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
            mockLog.Verify(l => l.Error(It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        #endregion

        #region MaskRawArguments Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void MaskRawArguments_NullOrWhitespace_ReturnsOriginalValue(string input)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Fact]
        public void MaskRawArguments_NoSensitivePatterns_ReturnsOriginalValue()
        {
            // Arrange
            string input = "myapp.exe --port 8080 --host localhost";

            // Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Theory]
        [InlineData("PASSWORD_HASH=hunter2", "PASSWORD_HASH=********")]
        [InlineData("SECRET_DATA=sensitive_payload", "SECRET_DATA=********")]
        [InlineData("PASSWORD_ENC: encrypted_blob", "PASSWORD_ENC: ********")]
        [InlineData("myapp.exe --password_hash secret_value", "myapp.exe --password_hash ********")]
        public void MaskRawArguments_WithCompositeUnderscoreSuffix_SuccessfullyMasksSecret(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("MY_PASSWORD=hunter2", "MY_PASSWORD=********")]
        [InlineData("MY_PASSWORD_HASH=hunter2", "MY_PASSWORD_HASH=********")]
        public void MaskRawArguments_WithPrefixAndSuffixModifiers_PreservesKeyContextAndMasksValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PGPASSWORD=abc", "PGPASSWORD=********")]
        [InlineData("DBPASSWORD=hunter2", "DBPASSWORD=********")]
        [InlineData("SMTPPASSWORD=s3cr3t", "SMTPPASSWORD=********")]
        [InlineData("APITOKEN=abc123", "APITOKEN=********")]
        [InlineData("GITHUBTOKEN=ghp_xxx", "GITHUBTOKEN=********")]
        [InlineData("AWSSECRET=zz", "AWSSECRET=********")]
        [InlineData("myapp.exe --apikey KKK", "myapp.exe --apikey ********")]
        public void MaskRawArguments_PrefixWithoutSeparator_SuccessfullyMasksSecret(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("COMPAT=1", "COMPAT=1")]
        [InlineData("CONCERT=tonight", "CONCERT=tonight")]
        [InlineData("ARKANSAS=little_rock", "ARKANSAS=little_rock")]
        [InlineData("SECRETARY=john_doe", "SECRETARY=john_doe")]
        [InlineData("SECRETSAUCE=recipe", "SECRETSAUCE=recipe")]
        [InlineData("SECRETARY2=john", "SECRETARY2=john")]
        public void MaskRawArguments_ShortKeyFalsePositiveGuards_PreservesNonSensitiveInput(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("AZURE_CREDENTIALS=my_azure_secret_json", "AZURE_CREDENTIALS=********")]
        [InlineData("CREDENTIALS=sensitive_blob", "CREDENTIALS=********")]
        [InlineData("SECRETS=top_secret_val", "SECRETS=********")]
        [InlineData("DOCKER_SECRETS=token_val", "DOCKER_SECRETS=********")]
        [InlineData("TOKENS=bearer_123", "TOKENS=********")]
        [InlineData("GITHUB_TOKENS=ghp_abc", "GITHUB_TOKENS=********")]
        [InlineData("PASSWORDS=secret123", "PASSWORDS=********")]
        [InlineData("CERTIFICATES=cert_data", "CERTIFICATES=********")]
        [InlineData("COOKIES=session_cookie_val", "COOKIES=********")]
        [InlineData("myapp.exe --secrets=secret_payload", "myapp.exe --secrets=********")]
        [InlineData("SECRETS_FILE=/etc/x", "SECRETS_FILE=********")]
        [InlineData("TOKENS_PATH=/x", "TOKENS_PATH=********")]
        [InlineData("DB_PASSWORDS_ENC=xx", "DB_PASSWORDS_ENC=********")]
        [InlineData("myapp.exe --api_keys_file secret.json", "myapp.exe --api_keys_file ********")]
        public void MaskRawArguments_PluralKeywords_SuccessfullyMasksSecrets(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PASSWORD1=hunter2", "PASSWORD1=********")]
        [InlineData("DB_PASSWORD2=hunter2", "DB_PASSWORD2=********")]
        [InlineData("SECRET2024=abc", "SECRET2024=********")]
        [InlineData("myapp.exe --db-token2 abc123", "myapp.exe --db-token2 ********")]
        [InlineData("TOKEN2=bearer_123", "TOKEN2=********")]
        public void MaskRawArguments_KeywordFollowedByDigits_SuccessfullyMasksSecrets(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("API_KEY: my-secret-token", "API_KEY: ********")]
        [InlineData("API_KEY/my-secret-token", "API_KEY/********")]
        [InlineData("DATABASE_PASSWORD=secret", "DATABASE_PASSWORD=********")]
        public void MaskRawArguments_BranchA_ExplicitSeparators_MasksCorrectly(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("myapp.exe --password mysecret", "myapp.exe --password ********")]
        [InlineData("CONNSTR my server address password", "CONNSTR ********")]
        public void MaskRawArguments_BranchB_SpaceSeparators_MasksCorrectly(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PASSWORD=\"secret value with spaces\"", "PASSWORD=********")]
        [InlineData("PASSWORD='secret value with spaces'", "PASSWORD=********")]
        public void MaskRawArguments_WithQuotedValues_MasksWholeQuotedString(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void MaskRawArguments_WithSubsequentCliFlags_StopsConsumingAtNextFlag()
        {
            // Arrange
            string input = "myapp.exe --password mysecret --verbose";
            string expected = "myapp.exe --password ******** --verbose";

            // Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        // Branch B (space separator): quoted values and the flag-stop lookahead
        [InlineData("myapp.exe --password \"my secret\" --verbose", "myapp.exe --password ******** --verbose")]
        [InlineData("myapp.exe --password 'my secret' --verbose", "myapp.exe --password ******** --verbose")]
        [InlineData("myapp.exe --password --verbose", "myapp.exe --password --verbose")]
        [InlineData("myapp.exe --password /verbose", "myapp.exe --password /verbose")]
        [InlineData("myapp.exe --password my secret /verbose", "myapp.exe --password ******** /verbose")]
        // Branch A (explicit separator): a multi-word value stops at the next flag
        [InlineData("PASSWORD=my secret --verbose", "PASSWORD=******** --verbose")]
        [InlineData("PASSWORD=my secret /verbose", "PASSWORD=******** /verbose")]
        public void MaskRawArguments_QuotedValuesAndFlagStops_MaskOnlyTheValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PASSWORD=it's-secret", "PASSWORD=********")]
        [InlineData("PASSWORD=ab\"cd\"ef", "PASSWORD=********")]
        [InlineData("myapp.exe --password \"abc def", "myapp.exe --password ********")]
        [InlineData("myapp.exe --password \"my\\\"secret\" --verbose", "myapp.exe --password ******** --verbose")]
        [InlineData("myapp.exe --password \"my\\\" -secret\" --verbose", "myapp.exe --password ******** --verbose")]
        [InlineData("--config {\"password\":\"hunter2\",\"user\":\"bob\"}", "--config {\"password\":********,\"user\":\"bob\"}")]
        [InlineData("--config \"{\\\"password\\\":\\\"hunter2\\\"}\" --verbose", "--config \"{\\\"password\\\":******** --verbose")]
        [InlineData("{\"pin\": 1234, \"password\": \"-abc\"}", "{\"pin\": ********")]
        [InlineData("PASSWORD=it's, token= -abc", "PASSWORD=********")]
        public void MaskRawArguments_QuoteInsideOrAroundTheValue_MasksTheWholeValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PASSWORD=it's-secret --user o'neil", "PASSWORD=******** --user o'neil")]
        [InlineData("\"--password=abc def\" --name \"x y\"", "\"--password=******** --name \"x y\"")]
        [InlineData("--password \"dir\\\\\" --user \"bob\"", "--password ******** --user \"bob\"")]
        [InlineData("\"--password=abc\" \"--name=x y\"", "\"--password=******** \"--name=x y\"")]
        public void MaskRawArguments_QuoteInsideTheValue_DoesNotSwallowTheNextFlag(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("myapp.exe --api-key abc123 --verbose", "myapp.exe --api-key ******** --verbose")]
        [InlineData("myapp.exe --api-key=abc123", "myapp.exe --api-key=********")]
        [InlineData("myapp.exe --access-key abc123", "myapp.exe --access-key ********")]
        [InlineData("myapp.exe --private-key=abc123", "myapp.exe --private-key=********")]
        [InlineData("X-Api-Key: abc123", "X-Api-Key: ********")]
        [InlineData("myapp.exe --token-value abc123", "myapp.exe --token-value ********")]
        [InlineData("{\"pin\": 1234, \"api-key\": \"-abc\"}", "{\"pin\": ********")]
        [InlineData("{\"pin\": 1234, \"token-value\": \"-abc\"}", "{\"pin\": ********")]
        [InlineData("ACCOUNT_KEY=abc123", "ACCOUNT_KEY=********")]
        [InlineData("AZURE_STORAGE_CONNECTION_STRING=abc123", "AZURE_STORAGE_CONNECTION_STRING=********")]
        [InlineData("myapp.exe --connection-string \"Server=x;Pwd=y\" --verbose", "myapp.exe --connection-string ******** --verbose")]
        [InlineData("CONN_STR=abc123", "CONN_STR=********")]
        public void MaskRawArguments_KeyWithHyphensOrSeparatedCompound_MasksTheValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("myapp.exe --foreign-key id --sort-key name")]
        [InlineData("myapp.exe --compat-mode on")]
        [InlineData("myapp.exe --password --user-name bob")]
        public void MaskRawArguments_HyphenatedNonSecretKey_IsUnchanged(string input)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Fact]
        public void MaskRawArguments_LongRunOfHyphenatedKeywords_DoesNotTimeOut()
        {
            // Arrange
            string input = string.Concat(Enumerable.Repeat("PASSWORD-", 1800));

            // Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result); // The regex timeout would replace the whole text
        }

        [Theory]
        [InlineData("PASSWORD-", 30000, "", "")]
        [InlineData("api_", 30000, "", "")]
        [InlineData("PASSWORD-", 30000, "FILE=abc123 --verbose", "FILE=******** --verbose")]
        [InlineData("order-", 5000, "password=abc123 --verbose", "password=******** --verbose")]
        public void MaskRawArguments_VeryLongRunOfJoinedWords_MasksOnlyTheValue(string word, int count, string end, string expectedEnd)
        {
            // Arrange
            // 30000 keywords: a pattern that tries the run again from every keyword cannot finish before the timeout
            string run = string.Concat(Enumerable.Repeat(word, count));

            // Act
            var result = ServiceHelper.MaskRawArguments(run + end);

            // Assert
            Assert.Equal(run + expectedEnd, result);
        }

        [Theory]
        [InlineData("myapp.exe --privateKey abc123 --verbose", "myapp.exe --privateKey ******** --verbose")]
        [InlineData("{\"encryptionKey\":\"abc123\",\"user\":\"bob\"}", "{\"encryptionKey\":********,\"user\":\"bob\"}")]
        [InlineData("MASTERKEY=abc123", "MASTERKEY=********")]
        [InlineData("jwtSigningKey=abc123", "jwtSigningKey=********")]
        [InlineData("SSHKEY=abc123", "SSHKEY=********")]
        [InlineData("webhookUrl=https://hooks.example.com/abc123", "webhookUrl=********")]
        [InlineData("myapp.exe --secretKey abc123 --verbose", "myapp.exe --secretKey ******** --verbose")]
        [InlineData("{\"secretKey\":\"abc123\",\"user\":\"bob\"}", "{\"secretKey\":********,\"user\":\"bob\"}")]
        [InlineData("STRIPE_SECRETKEY=abc123", "STRIPE_SECRETKEY=********")]
        [InlineData("TS_AUTHKEY=abc123", "TS_AUTHKEY=********")]
        [InlineData("authKey: abc123", "authKey: ********")]
        [InlineData("{\"sessionKey\":\"abc123\",\"user\":\"bob\"}", "{\"sessionKey\":********,\"user\":\"bob\"}")]
        [InlineData("myapp.exe --jwtKey abc123 --verbose", "myapp.exe --jwtKey ******** --verbose")]
        [InlineData("APP_JWTKEY=abc123", "APP_JWTKEY=********")]
        [InlineData("SASKEY=abc123", "SASKEY=********")]
        public void MaskRawArguments_CompoundWithoutSeparator_MasksTheValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("foreignKey=id primaryKey=id")]
        [InlineData("--sortKey name")]
        [InlineData("--ssh-keygen id")]
        public void MaskRawArguments_OtherCamelCaseKey_IsUnchanged(string input)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Theory]
        [InlineData("DB_PASS=abc123", "DB_PASS=********")]
        [InlineData("myapp.exe --pass abc123 --verbose", "myapp.exe --pass ******** --verbose")]
        [InlineData("MYSQL_PASSWD=abc123", "MYSQL_PASSWD=********")]
        [InlineData("PASSCODE=abc123", "PASSCODE=********")]
        [InlineData("Authorization: Basic dXNlcjpwYXNz", "Authorization: ********")]
        [InlineData("ENCRYPTION_KEY=abc123", "ENCRYPTION_KEY=********")]
        [InlineData("myapp.exe --master-key abc123", "myapp.exe --master-key ********")]
        [InlineData("SIGNING_KEY=abc123", "SIGNING_KEY=********")]
        public void MaskRawArguments_CommonCredentialName_MasksTheValue(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("BYPASS=1 COMPASS=2")]
        [InlineData("AUTHORIZED=yes")]
        [InlineData("FOREIGN_KEY=id")]
        public void MaskRawArguments_NameThatOnlyContainsAKeyword_IsUnchanged(string input)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Theory]
        [InlineData("azcopy copy . https://acct.blob.core.windows.net/c?sv=2022-11-02&sp=rw&sig=AbC123%3D --recursive", "azcopy copy . https://acct.blob.core.windows.net/c?sv=2022-11-02&sp=rw&sig=******** --recursive")]
        [InlineData("https://acct.blob.core.windows.net/c?sig=AbC123%3D", "https://acct.blob.core.windows.net/c?sig=********")]
        public void MaskRawArguments_SasUrlSignature_MasksTheValue(string input, string expected)
        {
            // Arrange
            var arguments = input;

            // Act
            var result = ServiceHelper.MaskRawArguments(arguments);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("--signal=TERM --sigterm-timeout 5")]
        [InlineData("--design=flat --config=a.json")]
        public void MaskRawArguments_WordContainingSig_IsUnchanged(string input)
        {
            // Arrange
            var arguments = input;

            // Act
            var result = ServiceHelper.MaskRawArguments(arguments);

            // Assert
            Assert.Equal(arguments, result);
        }

        [Theory]
        [InlineData("--db postgres://bob:s3cr3t@db:5432/app --port 80", "--db postgres://********@db:5432/app --port 80")]
        [InlineData("REDIS_URL=redis://:s3cr3t@cache:6379/0", "REDIS_URL=redis://********@cache:6379/0")]
        [InlineData("curl -xhttp://bob:s3cr3t@proxy:8080", "curl -xhttp://********@proxy:8080")]
        [InlineData("--proxy http://bob:p@ss@proxy:8080", "--proxy http://********@proxy:8080")]
        [InlineData("--proxy http://bob:it's@proxy:8080", "--proxy http://********@proxy:8080")]
        [InlineData("--hosts amqp://bob:s1@h1,amqp://eve:s2@h2", "--hosts amqp://********@h1,amqp://********@h2")]
        [InlineData("MONGO_URI=mongodb://bob:s3cr3t@m1:27017,m2:27017/app", "MONGO_URI=mongodb://********@m1:27017,m2:27017/app")]
        [InlineData("--db jdbc:sqlserver://db:1433;user=sa;password=p@ss", "--db jdbc:sqlserver://db:1433;user=sa;password=********")]
        [InlineData("DATABASE_URL=postgres://bob:s3cr3t@db/app", "DATABASE_URL=********")]
        public void MaskRawArguments_UrlWithCredentials_MasksOnlyTheUserInfo(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("--url https://host:80/a@b?x=c@d")]
        [InlineData("{\"url\":\"https://host:80\",\"mail\":\"bob@example.com\"}")]
        [InlineData("--mail bob@example.com")]
        public void MaskRawArguments_AtSignOutsideTheUserInfo_IsUnchanged(string input)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result);
        }

        [Theory]
        [InlineData("{\"password\":\"my secret\"} started", "{\"password\":********} started")]
        [InlineData("[PASSWORD=\"my secret\"] started", "[PASSWORD=********] started")]
        [InlineData("Server=db;Password=\"my secret\";Encrypt=true", "Server=db;Password=********;Encrypt=true")]
        public void MaskRawArguments_QuotedValueBeforeADelimiter_KeepsWhatFollows(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("PASSWORD = -abc123", "PASSWORD = ********")]
        [InlineData("{'password':'hunter2','user':'bob'}", "{'password':********,'user':'bob'}")]
        [InlineData("{'pin': 1234, 'token': '-abc'}", "{'pin': ********")]
        [InlineData("PASSWORD=it's, token \"-abc\"", "PASSWORD=********")]
        [InlineData("PASSWORD=it's, token '-abc'", "PASSWORD=********")]
        [InlineData("myapp.exe --password abc '--name=x y'", "myapp.exe --password ******** '--name=x y'")]
        [InlineData("--url https://host?mail=bob:x@example.com", "--url https://host?mail=bob:x@example.com")]
        [InlineData("--url https://host#a:b@c", "--url https://host#a:b@c")]
        public void MaskRawArguments_SingleQuotesSpacesAndUrlEnds_MaskOnlyTheSecret(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void MaskRawArguments_LongRunOfUrlStarts_DoesNotTimeOut()
        {
            // Arrange
            string start = string.Concat(Enumerable.Repeat("a://b:", 15000));

            // Act
            var result = ServiceHelper.MaskRawArguments(start + "c@h");

            // Assert
            Assert.Equal(start.Substring(0, start.Length - 2) + "********@h", result); // The regex timeout would replace the whole text
        }

        [Fact]
        public void MaskRawArguments_FalsePositiveBoundaryExemption_DoesNotMaskNonSensitiveExtensions()
        {
            // Arrange
            string input = "PASSWORDLESS login attempt";

            // Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(input, result); // Should remain completely untouched
        }

        [Theory]
        [InlineData("--db-password=hunter2 dump.sql", "--db-password=********")]
        [InlineData("PASSWORD hunter2 dump.sql", "PASSWORD ********")]
        [InlineData("PASSPHRASE=correct horse battery staple", "PASSPHRASE=********")]
        [InlineData("API_KEY my-secret-token extra_arg1 extra_arg2", "API_KEY ********")]
        public void MaskRawArguments_UnquotedMultiWordWithTrailingPositionalArgs_RedactsEntireValueWithoutLeakingFirstToken(string input, string expected)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskRawArguments(input);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion

        #region MaskUrl Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void MaskUrl_NullOrWhitespaceInput_ShouldReturnEmptyString(string inputUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal(string.Empty, result);
        }

        [Theory]
        [InlineData("not-a-valid-url")]
        [InlineData("/relative/path/only")]
        public void MaskUrl_NonAbsoluteInput_ShouldReturnInvalidUrlString(string inputUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal("[INVALID URL]", result);
        }

        [Theory]
        [InlineData("https://hc-ping.com/12345678-abcd", "https://hc-ping.com/12345... [MASKED]")]
        [InlineData("http://internal-webhook/secretkeyhere", "http://internal-webhook/secre... [MASKED]")]
        [InlineData("https://api.test.org/abcdef", "https://api.test.org/abcde... [MASKED]")] // "/abcdef" length is 7 -> first 5 characters after the slash are kept
        public void MaskUrl_WhenLocalPathLengthIsGreaterThanSix_ShouldPreserveHostAndFivePathCharacters(string inputUrl, string expectedUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal(expectedUrl, result);
        }

        [Theory]
        [InlineData("https://hc-ping.com", "https://hc-ping.com/... [MASKED]")]        // LocalPath is '/' (Length = 1)
        [InlineData("https://hc-ping.com/", "https://hc-ping.com/... [MASKED]")]       // LocalPath is '/' (Length = 1)
        [InlineData("http://my-host/123", "http://my-host/... [MASKED]")]             // LocalPath is '/123' (Length = 4)
        [InlineData("https://api.switch.io/abcd", "https://api.switch.io/... [MASKED]")] // LocalPath is '/abcd' (Length = 5)
        [InlineData("https://api.switch.io/abcde", "https://api.switch.io/... [MASKED]")] // LocalPath is '/abcde' (Length = 6)
        public void MaskUrl_WhenLocalPathLengthIsSixOrLess_ShouldMaskPathCompletelyAfterHost(string inputUrl, string expectedUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal(expectedUrl, result);
        }

        [Theory]
        [InlineData("https://admin:secretPass123@hc-ping.com/12345678-abcd", "https://hc-ping.com/12345... [MASKED]")]
        [InlineData("http://user:password@internal-webhook/secretkeyhere", "http://internal-webhook/secre... [MASKED]")]
        [InlineData("https://token-string@api.test.org/abcdef", "https://api.test.org/abcde... [MASKED]")]
        public void MaskUrl_WithEmbeddedUserInfoCredentials_ShouldStripCredentialsEntirely(string inputUrl, string expectedUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal(expectedUrl, result);
        }

        [Theory]
        [InlineData("https://hc-ping.com/12345678-abcd?token=sensitive_api_key&user=akram", "https://hc-ping.com/12345... [MASKED]")]
        [InlineData("http://internal-webhook/secretkeyhere?auth=bearer_token", "http://internal-webhook/secre... [MASKED]")]
        [InlineData("https://api.test.org/abcde?key=12345", "https://api.test.org/... [MASKED]")] // Path '/abcde' is length 6, query stripped
        public void MaskUrl_WithQueryStringParameters_ShouldStripQueryParametersEntirely(string inputUrl, string expectedUrl)
        {
            // Arrange & Act
            var result = ServiceHelper.MaskUrl(inputUrl);

            // Assert
            Assert.Equal(expectedUrl, result);
        }

        #endregion

        #region Helpers

        private static string GetTargetRestarterDirectory()
        {
            // ROBUSTNESS: ask the SUT's own resolver where the restarter is expected rather than
            // re-deriving the DEBUG/RELEASE split here. These tests drive RestartService's error
            // branches, not its path resolution, so the fixture belongs wherever the code looks;
            // AppConfig.GetServyRestarterPath is asserted on its own in Servy.Core.UnitTests.
            return Path.GetDirectoryName(AppConfig.GetServyRestarterPath());
        }

        /// <summary>
        /// Puts a placeholder Servy.Restarter.Net48.exe where RestartService looks for it, but only when
        /// nothing is there already, and removes it on dispose only in that case - a real build
        /// artifact is never overwritten or deleted (#3111, #4910).
        /// </summary>
        private sealed class PlaceholderRestarter : IDisposable
        {
            private readonly string _path;
            private readonly bool _created;

            public PlaceholderRestarter()
            {
                var dir = GetTargetRestarterDirectory();
                _path = Path.Combine(dir, "Servy.Restarter.Net48.exe");

                if (!File.Exists(_path))
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_path, "Temporary Test Placeholder");
                    _created = true;
                }
            }

            public void Dispose()
            {
                if (_created && File.Exists(_path))
                {
                    try { File.Delete(_path); } catch { /* Ignore file locks */ }
                }
            }
        }

        /// <summary>Creates options in which every text and number is unique, so a line that shows another option is visible.</summary>
        /// <returns>The options.</returns>
        private static StartOptions CreateDistinctOptions() => new StartOptions
        {
            ServiceName = "Svc",
            ExecutablePath = "exe-main",
            ExecutableArgs = "args-main",
            StartupDirectory = "dir-main",
            Priority = ProcessPriorityClass.High,
            CpuAffinity = "0-3",
            StartTimeoutInSeconds = 11,
            StopTimeoutInSeconds = 12,
            StdoutPath = "out-main",
            StderrPath = "err-main",
            RotationSizeInBytes = 13,
            MaxRotations = 14,
            HeartbeatIntervalInSeconds = 15,
            MaxFailedChecks = 16,
            RecoveryAction = RecoveryAction.RestartComputer,
            MaxRestartAttempts = 17,
            HeartbeatUrlTimeoutInSeconds = 18,
            FailureProgramPath = "exe-failure",
            FailureProgramStartupDirectory = "dir-failure",
            FailureProgramExecutableArgs = "args-failure",
            EnvironmentVariables = new List<EnvironmentVariable>
            {
                new EnvironmentVariable { Name = "A", Value = "1" },
                new EnvironmentVariable { Name = "B", Value = "2" },
            },
            PreLaunchExecutablePath = "exe-prelaunch",
            PreLaunchStartupDirectory = "dir-prelaunch",
            PreLaunchExecutableArgs = "args-prelaunch",
            PreLaunchStdoutPath = "out-prelaunch",
            PreLaunchStderrPath = "err-prelaunch",
            PreLaunchTimeoutInSeconds = 19,
            PreLaunchRetryAttempts = 20,
            PostLaunchExecutablePath = "exe-postlaunch",
            PostLaunchStartupDirectory = "dir-postlaunch",
            PostLaunchExecutableArgs = "args-postlaunch",
            PreStopExecutablePath = "exe-prestop",
            PreStopStartupDirectory = "dir-prestop",
            PreStopExecutableArgs = "args-prestop",
            PreStopTimeoutInSeconds = 21,
            PostStopExecutablePath = "exe-poststop",
            PostStopStartupDirectory = "dir-poststop",
            PostStopExecutableArgs = "args-poststop",
        };

        #endregion
    }
}
