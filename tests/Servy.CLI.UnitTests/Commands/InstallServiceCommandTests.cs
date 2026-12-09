using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Models;
using Servy.CLI.Resources;
using Servy.CLI.Validation;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.Services;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.CLI.UnitTests.Commands
{
    [Collection(ElevationTestCollection.Name)]
    public class InstallServiceCommandTests : IDisposable
    {
        private readonly Mock<IServiceManager> _mockServiceManager;
        private readonly Mock<IServiceInstallValidator> _mockValidator;
        private readonly InstallServiceCommand _command;
        private readonly string _wrapperExePath;
        private readonly string _backupPath;

        public InstallServiceCommandTests()
        {
            BaseCommand.BypassElevationCheck = true;

            _mockServiceManager = new Mock<IServiceManager>();
            _mockValidator = new Mock<IServiceInstallValidator>();
            _command = new InstallServiceCommand(_mockServiceManager.Object, _mockValidator.Object);

            // Create a dummy Servy.Service.CLI.exe for the tests
            _wrapperExePath = AppConfig.GetServyCLIServicePath();
            Directory.CreateDirectory(Path.GetDirectoryName(_wrapperExePath));

            // RELEASE BUILD SAFETY GUARD: If a live installation binary already occupies the target directory,
            // squirrel it away safely inside a temporary backup file profile to prevent clobbering.
            if (File.Exists(_wrapperExePath))
            {
                _backupPath = Path.Combine(Path.GetTempPath(), $"Servy_Backup_CLI_{Guid.NewGuid():N}.bak");
                File.Copy(_wrapperExePath, _backupPath, overwrite: true);
            }

            File.WriteAllText(_wrapperExePath, "dummy content");
        }

        [Fact]
        public void Constructor_NullServiceManager_ThrowsArgumentNullException()
        {
            // Arrange
            IServiceManager nullManager = null;

            // Act & Assert
            Assert.Throws<ArgumentNullException>("serviceManager", () => new InstallServiceCommand(nullManager, _mockValidator.Object));
        }

        [Fact]
        public void Constructor_NullValidator_ThrowsArgumentNullException()
        {
            // Arrange
            IServiceInstallValidator nullValidator = null;

            // Act & Assert
            Assert.Throws<ArgumentNullException>("validator", () => new InstallServiceCommand(_mockServiceManager.Object, nullValidator));
        }

        [Fact]
        public async Task Execute_ValidOptions_ReturnsSuccess()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await _command.ExecuteAsync(options, cts.Token);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_InstallSuccess, options.ServiceName), result.Message);

            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            _mockServiceManager.Verify(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), cts.Token), Times.Once);

            cts.Dispose();
        }

        [Fact]
        public async Task Execute_ValidationFails_ReturnsFailure()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions();
            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Fail("Validation error."));

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Validation error.", result.Message);
        }

        [Fact]
        public async Task Execute_MissingWrapperExecutable_ReturnsFailure()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            // Validation passes, guiding the runtime flow straight down into the wrapper file check block
            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            // Interrupt-Driven Modification: Safely delete the dummy fixture file to emulate a clean missing binary state
            if (File.Exists(_wrapperExePath))
            {
                File.Delete(_wrapperExePath);
            }

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_WrapperNotFound, _wrapperExePath), result.Message);
        }

        [Fact]
        public async Task Execute_ServiceManagerFails_ReturnsFailure()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Failure("Failed to install service."));

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("Failed to install service.", result.Message);
        }

        [Fact]
        public async Task Execute_UnauthorizedAccessException_ReturnsFailure()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Throws<UnauthorizedAccessException>();

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            // Assert the resource rather than the first two English words of its value, and pin
            // the {0} verb argument the substring form left unchecked.
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_AdminPrivilegesRequired, "install"), result.Message);
        }

        [Fact]
        public async Task Execute_GenericException_ReturnsFailure()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Throws(new InvalidOperationException("boom"));

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(
                string.Format(Strings.Msg_CommandFailedTemplate, string.Format(Strings.Msg_InstallServiceAction, options.ServiceName), "boom")
                    + Environment.NewLine
                    + string.Format(Strings.Msg_SuggestionTemplate, Strings.Msg_InstallServiceSuggestion),
                result.Message);
        }

        [Fact]
        public async Task Execute_OneBooleanOptionSet_SetsOnlyItsOwnInstallServiceOptionsFlag()
        {
            // Arrange
            // One flag at a time: a cross-wired boolean lights up the wrong InstallServiceOptions property. A cross-wire between two
            // booleans is otherwise invisible. Every flag starts false because all the AppConfig defaults are false.
            var flags = new (string Name, Action<CLI.Options.InstallServiceOptions> Set, Func<InstallServiceOptions, bool> Get)[]
            {
                (nameof(InstallServiceOptions.EnableConsoleUI), o => o.EnableConsoleUI = true, c => c.EnableConsoleUI),
                (nameof(InstallServiceOptions.EnableSizeRotation), o => o.EnableSizeRotation = true, c => c.EnableSizeRotation),
                (nameof(InstallServiceOptions.EnableDateRotation), o => o.EnableDateRotation = true, c => c.EnableDateRotation),
                (nameof(InstallServiceOptions.UseLocalTimeForRotation), o => o.UseLocalTimeForRotation = true, c => c.UseLocalTimeForRotation),
                (nameof(InstallServiceOptions.EnableDebugLogs), o => o.EnableDebugLogs = true, c => c.EnableDebugLogs),
                (nameof(InstallServiceOptions.EnableHealthMonitoring), o => o.EnableHealthMonitoring = true, c => c.EnableHealthMonitoring),
                (nameof(InstallServiceOptions.RecoveryOnCleanExit), o => o.RecoveryOnCleanExit = true, c => c.RecoveryOnCleanExit),
                (nameof(InstallServiceOptions.EnableHeartbeatUrlFlags), o => o.EnableHeartbeatUrlFlags = true, c => c.EnableHeartbeatUrlFlags),
                (nameof(InstallServiceOptions.AllowOverriddenRuntimeVars), o => o.AllowOverriddenRuntimeVars = true, c => c.AllowOverriddenRuntimeVars),
                (nameof(InstallServiceOptions.PreLaunchIgnoreFailure), o => o.PreLaunchIgnoreFailure = true, c => c.PreLaunchIgnoreFailure),
                (nameof(InstallServiceOptions.PreStopLogAsError), o => o.PreStopLogAsError = true, c => c.PreStopLogAsError),
                (nameof(InstallServiceOptions.PreserveServiceState), o => o.PreserveServiceState = true, c => c.PreserveServiceState),
            };

            InstallServiceOptions captured = null;

            _mockValidator
                .Setup(v => v.Validate(It.IsAny<CLI.Options.InstallServiceOptions>()))
                .Returns(CommandResult.Ok(""));

            _mockServiceManager
                .Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            foreach (var flag in flags)
            {
                var options = new CLI.Options.InstallServiceOptions
                {
                    ServiceName = "FlagService",
                    ProcessPath = "C:\\path\\to\\app.exe"
                };
                flag.Set(options);
                captured = null;

                // Act
                var result = await _command.ExecuteAsync(options, CancellationToken.None);

                // Assert
                Assert.True(result.IsSuccess);
                Assert.NotNull(captured);
                var lit = flags.Where(f => f.Get(captured)).Select(f => f.Name).ToArray();
                Assert.Equal(new[] { flag.Name }, lit);
            }
        }

        [Fact]
        public async Task Execute_OptionalOptionsOmitted_FallsBackToTheAppConfigDefaults()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "DefaultsService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            InstallServiceOptions captured = null;

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);

            Assert.Equal(AppConfig.DefaultStartupType, captured.StartType);
            Assert.Equal(AppConfig.DefaultPreserveServiceState, captured.PreserveServiceState);
            Assert.Equal(AppConfig.DefaultPreservedStartupType, captured.PreservedStartupType);
            Assert.Equal(AppConfig.DefaultProcessPriority, captured.ProcessPriority);
            Assert.Equal(AppConfig.DefaultDateRotationType, captured.DateRotationType);
            Assert.Equal(AppConfig.DefaultRecoveryAction, captured.RecoveryAction);

            Assert.Equal(AppConfig.ToBytes(AppConfig.DefaultRotationSizeMB), captured.RotationSizeInBytes);
            Assert.Equal(AppConfig.DefaultMaxRotations, captured.MaxRotations);
            Assert.Equal(AppConfig.DefaultHeartbeatInterval, captured.HeartbeatInterval);
            Assert.Equal(AppConfig.DefaultMaxFailedChecks, captured.MaxFailedChecks);
            Assert.Equal(AppConfig.DefaultMaxRestartAttempts, captured.MaxRestartAttempts);
            Assert.Equal(AppConfig.DefaultHeartbeatUrlTimeoutSeconds, captured.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(AppConfig.DefaultPreLaunchTimeoutSeconds, captured.PreLaunchTimeout);
            Assert.Equal(AppConfig.DefaultPreLaunchRetryAttempts, captured.PreLaunchRetryAttempts);
            Assert.Equal(AppConfig.DefaultStartTimeout, captured.StartTimeout);
            Assert.Equal(AppConfig.DefaultStopTimeout, captured.StopTimeout);
            Assert.Equal(AppConfig.DefaultPreStopTimeoutSeconds, captured.PreStopTimeout);

            Assert.Equal(string.Empty, captured.Description);
            Assert.Equal(string.Empty, captured.StartupDirectory);
            Assert.Equal(string.Empty, captured.RealArgs);
        }

        [Theory]
        [InlineData("Automatic", ServiceStartType.Automatic)]
        [InlineData("AutomaticDelayedStart", ServiceStartType.AutomaticDelayedStart)]
        [InlineData("automaticdelayedstart", ServiceStartType.AutomaticDelayedStart)]
        public async Task Execute_PreserveServiceStateOptionsSet_AreMappedOntoInstallServiceOptions(string preservedStartupType, ServiceStartType expected)
        {
            // Arrange
            // --preserveServiceState and --preservedStartupType (#8384) reach the service manager, which decides the SCM
            // startup type from them. ServiceStartType is Manual so the preserved type cannot be read from it by mistake.
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "PreservedService",
                ProcessPath = "C:\\path\\to\\app.exe",
                ServiceStartType = "Manual",
                PreserveServiceState = true,
                PreservedStartupType = preservedStartupType
            };

            InstallServiceOptions captured = null;

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            Assert.True(captured.PreserveServiceState);
            Assert.Equal(expected, captured.PreservedStartupType);
            Assert.Equal(ServiceStartType.Manual, captured.StartType);
        }

        [Fact]
        public async Task Execute_PreserveServiceStateOptionsOmitted_FallBackToTheAppConfigDefaults()
        {
            // Arrange
            // Without the two options (#8384) the option is off and the preserved startup type is the AppConfig default,
            // Automatic, so an install that does not ask for the feature behaves as before.
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "DefaultsService",
                ProcessPath = "C:\\path\\to\\app.exe"
            };

            InstallServiceOptions captured = null;

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));

            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .Callback<InstallServiceOptions, CancellationToken>((o, _) => captured = o)
                .ReturnsAsync(OperationResult.Success());

            // Act
            var result = await _command.ExecuteAsync(options, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(captured);
            Assert.False(captured.PreserveServiceState);
            Assert.Equal(ServiceStartType.Automatic, captured.PreservedStartupType);
        }

        [Fact]
        public async Task Execute_HeartbeatUrlEnvVarSet_OverridesCommandLineOption()
        {
            // Arrange
            var options = new CLI.Options.InstallServiceOptions
            {
                ServiceName = "TestService",
                ProcessPath = "C:\\path\\to\\app.exe",
                HeartbeatUrl = "from-command-line"
            };

            var savedHeartbeatUrl = Environment.GetEnvironmentVariable(AppConfig.HeartbeatUrlEnvVarName);
            Environment.SetEnvironmentVariable(AppConfig.HeartbeatUrlEnvVarName, "from-environment");

            _mockValidator.Setup(v => v.Validate(options)).Returns(CommandResult.Ok(""));
            _mockServiceManager.Setup(sm => sm.InstallServiceAsync(It.IsAny<InstallServiceOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(OperationResult.Success());

            try
            {
                // Act
                var result = await _command.ExecuteAsync(options, CancellationToken.None);

                // Assert
                Assert.True(result.IsSuccess);
                Assert.Equal("from-environment", options.HeartbeatUrl);
            }
            finally
            {
                Environment.SetEnvironmentVariable(AppConfig.HeartbeatUrlEnvVarName, savedHeartbeatUrl);
            }
        }

        public void Dispose()
        {
            // Clean up the dummy file
            if (File.Exists(_wrapperExePath))
            {
                try
                {
                    File.Delete(_wrapperExePath);
                }
                catch
                {
                    // Prevent disposal failures from masking core runtime assertions
                }
            }

            // RELEASE BUILD SAFETY GUARD: Restore original, verified production binary
            // if a backup transaction was initialized during the arrangement phase.
            if (!string.IsNullOrEmpty(_backupPath) && File.Exists(_backupPath))
            {
                try
                {
                    File.Copy(_backupPath, _wrapperExePath, overwrite: true);
                    File.Delete(_backupPath);
                }
                catch
                {
                    // Best-effort recovery catch
                }
            }

            // Resets process-wide static state altered during test execution.
            BaseCommand.BypassElevationCheck = false;
        }
    }
}
