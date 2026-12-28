using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.CLI.Validation;
using Servy.Core.Common;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.NamedPipes;
using Servy.Core.Native;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Core.UnitTests.Services;
using Servy.Core.Validation;
using Servy.Infrastructure.Data;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using static Servy.Core.Native.NativeMethods;

namespace Servy.CLI.UnitTests.Commands
{
    /// <summary>
    /// The default fixture uses the real <see cref="UpdateServiceCommand"/>, <see cref="ServiceManager"/> and
    /// <see cref="ServiceRepository"/> with mocked validation rules and external dependencies. The tests inspect
    /// the database writes and selected Service Control Manager arguments.
    /// </summary>
    [Collection(ElevationTestCollection.Name)]
    public class UpdateServiceCommandTests : IDisposable
    {
        private const string ServiceName = "UpdatedService";
        private const string StoredAccount = @".\svc-old";
        private const string StoredPassword = "stored-password";

        /// <summary>The SERVY_* variables the command reads; they are unset for each test.</summary>
        private static readonly string[] SecureEnvVarNames =
        {
            AppConfig.PasswordEnvVarName,
            AppConfig.ProcessParametersEnvVarName,
            AppConfig.EnvironmentVariablesEnvVarName,
            AppConfig.FailureProgramParametersEnvVarName,
            AppConfig.PreLaunchParametersEnvVarName,
            AppConfig.PreLaunchEnvironmentVariablesEnvVarName,
            AppConfig.PostLaunchParametersEnvVarName,
            AppConfig.PreStopParametersEnvVarName,
            AppConfig.PostStopParametersEnvVarName,
            AppConfig.HeartbeatUrlEnvVarName,
        };

        /// <summary>The columns the running service writes, which an update must never change.</summary>
        private static readonly string[] RuntimeStateProperties =
        {
            nameof(ServiceDto.Pid),
            nameof(ServiceDto.ActiveStdoutPath),
            nameof(ServiceDto.ActiveStderrPath),
            nameof(ServiceDto.PreviousStopTimeout),
            nameof(ServiceDto.RestartAttempts),
            nameof(ServiceDto.RestartAttemptsUpdatedAtTicks),
        };

        /// <summary>The shape of the description call, for a callback that reads its by-reference argument.</summary>
        /// <param name="handle">The service handle.</param>
        /// <param name="level">The configuration level.</param>
        /// <param name="info">The description.</param>
        private delegate void DescriptionCallback(SafeServiceHandle handle, uint level, ref SERVICE_DESCRIPTION info);

        /// <summary>The shape of the delayed auto-start call, for a callback that reads its by-reference argument.</summary>
        /// <param name="handle">The service handle.</param>
        /// <param name="level">The configuration level.</param>
        /// <param name="info">The delayed auto-start flag.</param>
        private delegate void DelayedStartCallback(SafeServiceHandle handle, uint level, ref SERVICE_DELAYED_AUTO_START_INFO info);

        private readonly FakeServiceHandles _handles = new FakeServiceHandles();
        private readonly Mock<IWindowsServiceApi> _api = new Mock<IWindowsServiceApi>();
        private readonly Mock<IServyExePermissionsHardener> _hardener = new Mock<IServyExePermissionsHardener>();
        private readonly Mock<INamedPipesService> _pipes = new Mock<INamedPipesService>();
        private readonly Mock<IDapperExecutor> _dapper = new Mock<IDapperExecutor>();
        private readonly Mock<ISecureData> _secureData = new Mock<ISecureData>();
        private readonly Mock<IServiceValidationRules> _rules = new Mock<IServiceValidationRules>();
        private readonly Dictionary<string, string?> _savedEnvVars = new Dictionary<string, string?>();
        private readonly List<ServiceDto> _writes = new List<ServiceDto>();
        private readonly List<ScmConfig> _scmConfigs = new List<ScmConfig>();
        private readonly List<string?> _descriptions = new List<string?>();
        private readonly List<bool> _delayedStarts = new List<bool>();
        private readonly List<uint> _preShutdownTimeouts = new List<uint>();
        private readonly ServiceRepository _repository;
        private readonly ServiceManager _serviceManager;
        private readonly UpdateServiceCommand _command;
        private readonly string _wrapperExePath;
        private readonly string? _backupPath;
        private readonly bool _previousBypassElevationCheck;
        private ServiceDto? _stored = CreateStoredService();

        /// <summary>
        /// Arranges one stored service that is also installed in the Service Control Manager.
        /// </summary>
        public UpdateServiceCommandTests()
        {
            // The database: reads return a copy of the stored row, and every write is recorded
            _dapper.Setup(x => x.QuerySingleOrDefaultAsync<ServiceDto?>(It.IsAny<string>(), It.IsAny<object>(), null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _stored == null ? null : ServiceDtoHelper.Clone(_stored));
            _dapper.Setup(x => x.ExecuteScalarAsync<int>(It.IsAny<string>(), It.IsAny<object>(), null, It.IsAny<CancellationToken>()))
                .Callback((string sql, object? row, System.Data.IDbTransaction? transaction, CancellationToken token) => _writes.Add((ServiceDto)row!))
                .ReturnsAsync(1);
            _secureData.Setup(x => x.Encrypt(It.IsAny<string>())).Returns((string text) => text);
            _secureData.Setup(x => x.Decrypt(It.IsAny<string>())).Returns((string text) => text);
            _repository = new ServiceRepository(_dapper.Object, _secureData.Object, new Mock<IXmlServiceSerializer>().Object, new Mock<IJsonServiceSerializer>().Object);

            // The service exists by default. Record the settings the assertions below inspect.
            ServiceManagerInstallArrange.ScmAvailable(_api, _handles);
            ServiceManagerInstallArrange.ServiceAlreadyExists(_api, _handles, ServiceName);
            _api.Setup(x => x.ChangeServiceConfig(
                    It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback((SafeServiceHandle handle, uint type, uint start, uint error, string? path, string? group, IntPtr tag, string? dependencies, string? account, string? password, string? displayName) =>
                    _scmConfigs.Add(new ScmConfig(start, dependencies, account, password, displayName)))
                .Returns(true);
            _api.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny))
                .Callback(new DescriptionCallback((SafeServiceHandle handle, uint level, ref SERVICE_DESCRIPTION info) => _descriptions.Add(Marshal.PtrToStringUni(info.lpDescription))))
                .Returns(true);
            _api.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny))
                .Callback(new DelayedStartCallback((SafeServiceHandle handle, uint level, ref SERVICE_DELAYED_AUTO_START_INFO info) => _delayedStarts.Add(info.fDelayedAutostart)))
                .Returns(true);
            _api.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.Is<uint>(level => level == SERVICE_CONFIG_PRESHUTDOWN_INFO), It.IsAny<IntPtr>()))
                .Callback((SafeServiceHandle handle, uint level, IntPtr info) => _preShutdownTimeouts.Add(Marshal.PtrToStructure<SERVICE_PRE_SHUTDOWN_INFO>(info).dwPreshutdownTimeout))
                .Returns(true);
            _hardener.Setup(x => x.HardenServiceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IServiceRepository>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _hardener.Setup(x => x.RevokeIfUnusedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IServiceRepository>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            _pipes.Setup(x => x.RefreshPipeAccessAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var controller = new Mock<IServiceControllerWrapper>();
            controller.Setup(x => x.Status).Returns(ServiceControllerStatus.Running);
            _serviceManager = new ServiceManager(
                name => controller.Object,
                new Mock<IServiceControllerProvider>().Object,
                _api.Object,
                new Mock<IWin32ErrorProvider>().Object,
                _repository,
                _hardener.Object,
                _pipes.Object);

            // The rules accept everything by default: the real ones log on with the account's password
            _rules.Setup(x => x.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult());
            _command = new UpdateServiceCommand(_repository, _serviceManager, new ServiceInstallValidator(_rules.Object));

            // A stand-in for the service wrapper; a real one is put back on dispose
            _wrapperExePath = AppConfig.GetServyCLIServicePath();
            Directory.CreateDirectory(Path.GetDirectoryName(_wrapperExePath)!);
            if (File.Exists(_wrapperExePath))
            {
                _backupPath = Path.Combine(Path.GetTempPath(), $"Servy_Backup_CLI_{Guid.NewGuid():N}.bak");
                File.Copy(_wrapperExePath, _backupPath, overwrite: true);
            }

            File.WriteAllText(_wrapperExePath, "dummy content");

            // Process-wide state changes last: if the setup above throws, Dispose never runs to undo them
            _previousBypassElevationCheck = BaseCommand.BypassElevationCheck;
            BaseCommand.BypassElevationCheck = true;

            foreach (var name in SecureEnvVarNames)
            {
                _savedEnvVars[name] = Environment.GetEnvironmentVariable(name);
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        #region Constructor

        /// <summary>
        /// Checks that a missing repository is refused.
        /// </summary>
        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange
            var validator = new Mock<IServiceInstallValidator>();

            // Act
            Action act = () => new UpdateServiceCommand(null!, _serviceManager, validator.Object);

            // Assert
            Assert.Throws<ArgumentNullException>("serviceRepository", act);
        }

        /// <summary>
        /// Checks that a missing service manager is refused.
        /// </summary>
        [Fact]
        public void Constructor_NullServiceManager_ThrowsArgumentNullException()
        {
            // Arrange
            var validator = new Mock<IServiceInstallValidator>();

            // Act
            Action act = () => new UpdateServiceCommand(_repository, null!, validator.Object);

            // Assert
            Assert.Throws<ArgumentNullException>("serviceManager", act);
        }

        /// <summary>
        /// Checks that a missing validator is refused.
        /// </summary>
        [Fact]
        public void Constructor_NullValidator_ThrowsArgumentNullException()
        {
            // Arrange
            var repository = _repository;

            // Act
            Action act = () => new UpdateServiceCommand(repository, _serviceManager, null!);

            // Assert
            Assert.Throws<ArgumentNullException>("validator", act);
        }

        #endregion

        #region Refusals

        /// <summary>
        /// Checks that a blank service name is refused before anything is read.
        /// </summary>
        [Fact]
        public async Task Execute_BlankServiceName_ReturnsServiceNameRequired()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = " ", ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Core.Resources.Strings.Msg_ServiceNameRequired, result.Message);
            _dapper.VerifyNoOtherCalls();
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks that a name with no record in the database is reported and changes nothing.
        /// </summary>
        [Fact]
        public async Task Execute_ServiceNotStored_ReturnsDoesNotExist()
        {
            // Arrange
            _stored = null;
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal((int)CliExitCode.Error, result.ExitCode);
            Assert.Equal($"The specified service '{ServiceName}' does not exist.", result.Message);
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks that a record that does not decrypt, or that uses the disabled legacy encryption, is refused by the command
        /// itself, before the options are even validated, so its stored secrets are never replaced.
        /// </summary>
        /// <param name="legacy">Whether the record is refused for its legacy encryption instead of a corrupt value.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Execute_StoredRowDoesNotDecrypt_RefusesTheUpdate(bool legacy)
        {
            // Arrange
            _secureData.Setup(x => x.Decrypt(It.IsAny<string>())).Throws(legacy
                ? new SecureDataLegacyBlockedException("legacy")
                : (Exception)new InvalidOperationException("corrupt"));
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };
            var expected = legacy
                ? ServiceDecryptionFailedException.ForLegacyEncryption(ServiceName, null, null)
                : new ServiceDecryptionFailedException(ServiceName, null);

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal((int)CliExitCode.Error, result.ExitCode);
            Assert.Equal(expected.Message, result.Message);
            _rules.Verify(x => x.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks that an update without any option succeeds, says so and changes nothing.
        /// </summary>
        [Fact]
        public async Task Execute_NoOptions_ReportsNoChangesAndTouchesNothing()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, Quiet = true };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UpdateNoChanges, ServiceName), result.Message);
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks that the merged configuration is what the rules validate, and that a violation stops the update.
        /// </summary>
        [Fact]
        public async Task Execute_MergedConfigurationInvalid_ReturnsTheErrorAndChangesNothing()
        {
            // Arrange
            // The stored pre-stop path only conflicts with the given timeout in the merged configuration
            _rules.Setup(x => x.Validate(
                    It.Is<ServiceDto>(dto => dto.PreStopExecutablePath == @"C:\stored\prestop.exe" && dto.PreStopTimeoutSeconds == 40),
                    null, null, false))
                .Returns(CreateInvalidResult("merged configuration refused"));
            var options = new UpdateServiceOptions { ServiceName = ServiceName, PreStopTimeout = "40" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal((int)CliExitCode.Error, result.ExitCode);
            Assert.Equal("merged configuration refused", result.Message);
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks the real validation rules on the merged configuration: a value out of range, malformed text and a path that
        /// does not exist are refused, and nothing is changed.
        /// </summary>
        /// <param name="propertyName">The option to set.</param>
        /// <param name="value">The value to give it.</param>
        /// <param name="valid">Whether the merged configuration is valid.</param>
        [Theory]
        [InlineData(nameof(UpdateServiceOptions.StopTimeout), "30", true)]
        [InlineData(nameof(UpdateServiceOptions.StopTimeout), "0", false)]
        [InlineData(nameof(UpdateServiceOptions.PreStopTimeout), "-1", false)]
        [InlineData(nameof(UpdateServiceOptions.RotationSize), "0", false)]
        [InlineData(nameof(UpdateServiceOptions.MaxRotations), "-1", false)]
        [InlineData(nameof(UpdateServiceOptions.PreLaunchRetryAttempts), "-1", false)]
        [InlineData(nameof(UpdateServiceOptions.EnvironmentVariables), "NoEqualsSign", false)]
        [InlineData(nameof(UpdateServiceOptions.ServiceDependencies), "bad/name", false)]
        [InlineData(nameof(UpdateServiceOptions.StartupDirectory), @"C:\missing", false)]
        [InlineData(nameof(UpdateServiceOptions.ProcessPath), "", false)]
        [InlineData(nameof(UpdateServiceOptions.StopTimeout), "abc", false)]
        [InlineData(nameof(UpdateServiceOptions.User), @".\svc-new", false)]
        public async Task Execute_RealValidationRules_RefuseAnInvalidMergedConfiguration(string propertyName, string value, bool valid)
        {
            // Arrange
            _stored = new ServiceDto { Name = ServiceName, ExecutablePath = @"C:\stored\app.exe", RunAsLocalSystem = true };
            var processHelper = new Mock<IProcessHelper>();
            processHelper.Setup(x => x.ValidatePath(It.IsAny<string>(), It.IsAny<bool>())).Returns((string path, bool isFile) => path.StartsWith(@"C:\stored\", StringComparison.Ordinal));
            var command = new UpdateServiceCommand(_repository, _serviceManager, new ServiceInstallValidator(new ServiceValidationRules(processHelper.Object)));
            var options = new UpdateServiceOptions { ServiceName = ServiceName };
            typeof(UpdateServiceOptions).GetProperty(propertyName)!.SetValue(options, value);

            // Act
            var result = await command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(valid, result.IsSuccess);
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
            if (valid)
            {
                Assert.Single(_writes);
            }
            else
            {
                AssertNothingChanged();
            }
        }

        /// <summary>
        /// Checks that an installed service is not changed when the service wrapper is missing.
        /// </summary>
        [Fact]
        public async Task Execute_WrapperMissing_ReturnsFailure()
        {
            // Arrange
            File.Delete(_wrapperExePath);
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_WrapperNotFound, _wrapperExePath), result.Message);
            AssertNothingChanged();
        }

        /// <summary>
        /// Checks that a failure of the Service Control Manager is returned and the record is left as it was.
        /// </summary>
        [Fact]
        public async Task Execute_ServiceControlManagerRefuses_ReturnsFailureWithoutWritingTheRow()
        {
            // Arrange
            _api.Setup(x => x.ChangeServiceConfig(
                    It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(false);
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Empty(_writes);
        }

        #endregion

        #region Merge

        /// <summary>
        /// Checks that an update writes the given option and keeps every other column, the password and the runtime state
        /// included.
        /// </summary>
        [Fact]
        public async Task Execute_OneOption_KeepsEveryOtherStoredValue()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New description" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(new[] { nameof(ServiceDto.Description) }, ChangedProperties(Assert.Single(_writes)));
            Assert.Equal("New description", _writes[0].Description);
        }

        /// <summary>
        /// Checks that the columns the running service writes survive an update, for an installed service and for one that is
        /// only stored.
        /// </summary>
        /// <param name="installed">Whether the service is installed in Windows.</param>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Execute_ServiceHasRuntimeState_PreservesIt(bool installed)
        {
            // Arrange
            if (!installed) _api.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo>());
            var options = new UpdateServiceOptions { ServiceName = ServiceName, StopTimeout = "44" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            foreach (var name in RuntimeStateProperties)
            {
                var property = typeof(ServiceDto).GetProperty(name)!;
                Assert.NotNull(property.GetValue(_stored));
                Assert.Equal(property.GetValue(_stored), property.GetValue(written));
            }
        }

        /// <summary>
        /// Checks that each <c>--disable*</c> switch turns its own setting off and changes nothing else.
        /// </summary>
        /// <param name="optionName">The switch to set.</param>
        /// <param name="columnName">The setting it turns off.</param>
        [Theory]
        [InlineData(nameof(UpdateServiceOptions.DisablePreserveServiceState), nameof(ServiceDto.PreserveServiceState))]
        [InlineData(nameof(UpdateServiceOptions.DisableConsoleUI), nameof(ServiceDto.EnableConsoleUI))]
        [InlineData(nameof(UpdateServiceOptions.DisableSizeRotation), nameof(ServiceDto.EnableSizeRotation))]
        [InlineData(nameof(UpdateServiceOptions.DisableDateRotation), nameof(ServiceDto.EnableDateRotation))]
        [InlineData(nameof(UpdateServiceOptions.DisableUseLocalTimeForRotation), nameof(ServiceDto.UseLocalTimeForRotation))]
        [InlineData(nameof(UpdateServiceOptions.DisableDebug), nameof(ServiceDto.EnableDebugLogs))]
        [InlineData(nameof(UpdateServiceOptions.DisableHealth), nameof(ServiceDto.EnableHealthMonitoring))]
        [InlineData(nameof(UpdateServiceOptions.DisableRecoveryOnCleanExit), nameof(ServiceDto.RecoveryOnCleanExit))]
        [InlineData(nameof(UpdateServiceOptions.DisableHeartbeatUrlFlags), nameof(ServiceDto.EnableHeartbeatUrlFlags))]
        [InlineData(nameof(UpdateServiceOptions.DisableAllowOverriddenRuntimeVars), nameof(ServiceDto.AllowOverriddenRuntimeVars))]
        [InlineData(nameof(UpdateServiceOptions.DisablePreLaunchIgnoreFailure), nameof(ServiceDto.PreLaunchIgnoreFailure))]
        [InlineData(nameof(UpdateServiceOptions.DisablePreStopLogAsError), nameof(ServiceDto.PreStopLogAsError))]
        public async Task Execute_DisableSwitch_TurnsOnlyItsOwnSettingOff(string optionName, string columnName)
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName };
            typeof(UpdateServiceOptions).GetProperty(optionName)!.SetValue(options, true);

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { columnName }, ChangedProperties(written));
            Assert.Equal(false, typeof(ServiceDto).GetProperty(columnName)!.GetValue(written));
        }

        /// <summary>
        /// Checks that an enable switch turns its own setting on when the stored value is off, and changes nothing else.
        /// </summary>
        /// <param name="optionName">The switch to set.</param>
        /// <param name="columnName">The setting it turns on.</param>
        [Theory]
        [InlineData(nameof(UpdateServiceOptions.EnableDebugLogs), nameof(ServiceDto.EnableDebugLogs))]
        [InlineData(nameof(UpdateServiceOptions.EnableConsoleUI), nameof(ServiceDto.EnableConsoleUI))]
        public async Task Execute_EnableSwitch_TurnsOnlyItsOwnSettingOn(string optionName, string columnName)
        {
            // Arrange
            var column = typeof(ServiceDto).GetProperty(columnName)!;
            column.SetValue(_stored!, false);
            var options = new UpdateServiceOptions { ServiceName = ServiceName };
            typeof(UpdateServiceOptions).GetProperty(optionName)!.SetValue(options, true);

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { columnName }, ChangedProperties(written));
            Assert.Equal(true, column.GetValue(written));
        }

        /// <summary>
        /// The text options an update can clear, each with its column and once per blank value.
        /// </summary>
        /// <returns>The option name, the column name and the blank value.</returns>
        public static TheoryData<string, string, string> ClearableTextOptions()
        {
            var options = new[]
            {
                new[] { nameof(UpdateServiceOptions.ServiceDisplayName), nameof(ServiceDto.DisplayName) },
                new[] { nameof(UpdateServiceOptions.ServiceDescription), nameof(ServiceDto.Description) },
                new[] { nameof(UpdateServiceOptions.StartupDirectory), nameof(ServiceDto.StartupDirectory) },
                new[] { nameof(UpdateServiceOptions.ProcessParameters), nameof(ServiceDto.Parameters) },
                new[] { nameof(UpdateServiceOptions.CpuAffinity), nameof(ServiceDto.CpuAffinity) },
                new[] { nameof(UpdateServiceOptions.StdoutPath), nameof(ServiceDto.StdoutPath) },
                new[] { nameof(UpdateServiceOptions.StderrPath), nameof(ServiceDto.StderrPath) },
                new[] { nameof(UpdateServiceOptions.HeartbeatUrl), nameof(ServiceDto.HeartbeatUrl) },
                new[] { nameof(UpdateServiceOptions.FailureProgramPath), nameof(ServiceDto.FailureProgramPath) },
                new[] { nameof(UpdateServiceOptions.FailureProgramStartupDir), nameof(ServiceDto.FailureProgramStartupDirectory) },
                new[] { nameof(UpdateServiceOptions.FailureProgramParameters), nameof(ServiceDto.FailureProgramParameters) },
                new[] { nameof(UpdateServiceOptions.EnvironmentVariables), nameof(ServiceDto.EnvironmentVariables) },
                new[] { nameof(UpdateServiceOptions.ServiceDependencies), nameof(ServiceDto.ServiceDependencies) },
                new[] { nameof(UpdateServiceOptions.PreLaunchPath), nameof(ServiceDto.PreLaunchExecutablePath) },
                new[] { nameof(UpdateServiceOptions.PreLaunchStartupDir), nameof(ServiceDto.PreLaunchStartupDirectory) },
                new[] { nameof(UpdateServiceOptions.PreLaunchParameters), nameof(ServiceDto.PreLaunchParameters) },
                new[] { nameof(UpdateServiceOptions.PreLaunchEnvironmentVariables), nameof(ServiceDto.PreLaunchEnvironmentVariables) },
                new[] { nameof(UpdateServiceOptions.PreLaunchStdoutPath), nameof(ServiceDto.PreLaunchStdoutPath) },
                new[] { nameof(UpdateServiceOptions.PreLaunchStderrPath), nameof(ServiceDto.PreLaunchStderrPath) },
                new[] { nameof(UpdateServiceOptions.PostLaunchPath), nameof(ServiceDto.PostLaunchExecutablePath) },
                new[] { nameof(UpdateServiceOptions.PostLaunchStartupDir), nameof(ServiceDto.PostLaunchStartupDirectory) },
                new[] { nameof(UpdateServiceOptions.PostLaunchParameters), nameof(ServiceDto.PostLaunchParameters) },
                new[] { nameof(UpdateServiceOptions.PreStopPath), nameof(ServiceDto.PreStopExecutablePath) },
                new[] { nameof(UpdateServiceOptions.PreStopStartupDir), nameof(ServiceDto.PreStopStartupDirectory) },
                new[] { nameof(UpdateServiceOptions.PreStopParameters), nameof(ServiceDto.PreStopParameters) },
                new[] { nameof(UpdateServiceOptions.PostStopPath), nameof(ServiceDto.PostStopExecutablePath) },
                new[] { nameof(UpdateServiceOptions.PostStopStartupDir), nameof(ServiceDto.PostStopStartupDirectory) },
                new[] { nameof(UpdateServiceOptions.PostStopParameters), nameof(ServiceDto.PostStopParameters) },
            };

            var data = new TheoryData<string, string, string>();
            foreach (var option in options)
            {
                data.Add(option[0], option[1], string.Empty);
                data.Add(option[0], option[1], "   ");
            }

            return data;
        }

        /// <summary>
        /// Checks that an empty or whitespace-only string clears its own setting and nothing else.
        /// </summary>
        /// <param name="optionName">The option to clear.</param>
        /// <param name="columnName">The column that must be blank afterwards.</param>
        /// <param name="blank">The value of the option.</param>
        [Theory]
        [MemberData(nameof(ClearableTextOptions))]
        public async Task Execute_BlankString_ClearsOnlyItsOwnSetting(string optionName, string columnName, string blank)
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName };
            typeof(UpdateServiceOptions).GetProperty(optionName)!.SetValue(options, blank);

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { columnName }, ChangedProperties(written));
            Assert.True(string.IsNullOrEmpty((string?)typeof(ServiceDto).GetProperty(columnName)!.GetValue(written)));
        }

        /// <summary>
        /// Checks that a blank environment variable does not stop an empty option from clearing the setting.
        /// <c>Update-ServyService</c> relies on this to hide a variable of the session.
        /// </summary>
        [Fact]
        public async Task Execute_BlankEnvironmentVariable_LetsTheEmptyOptionClearTheSetting()
        {
            // Arrange
            Environment.SetEnvironmentVariable(AppConfig.ProcessParametersEnvVarName, "   ");
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ProcessParameters = string.Empty };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { nameof(ServiceDto.Parameters) }, ChangedProperties(written));
            Assert.True(string.IsNullOrEmpty(written.Parameters));
        }

        /// <summary>
        /// Checks that a password of spaces is saved as it was given: spaces can be part of a password.
        /// </summary>
        [Fact]
        public async Task Execute_WhitespacePassword_IsNotCleared()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, Password = "   " };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal("   ", written.Password);
        }

        /// <summary>
        /// Checks that a sensitive value in its environment variable wins over the command-line option.
        /// </summary>
        /// <param name="envVarName">The environment variable.</param>
        /// <param name="optionName">The option it replaces.</param>
        /// <param name="columnName">The column the value ends up in.</param>
        [Theory]
        [InlineData(AppConfig.PasswordEnvVarName, nameof(UpdateServiceOptions.Password), nameof(ServiceDto.Password))]
        [InlineData(AppConfig.ProcessParametersEnvVarName, nameof(UpdateServiceOptions.ProcessParameters), nameof(ServiceDto.Parameters))]
        [InlineData(AppConfig.EnvironmentVariablesEnvVarName, nameof(UpdateServiceOptions.EnvironmentVariables), nameof(ServiceDto.EnvironmentVariables))]
        [InlineData(AppConfig.FailureProgramParametersEnvVarName, nameof(UpdateServiceOptions.FailureProgramParameters), nameof(ServiceDto.FailureProgramParameters))]
        [InlineData(AppConfig.PreLaunchParametersEnvVarName, nameof(UpdateServiceOptions.PreLaunchParameters), nameof(ServiceDto.PreLaunchParameters))]
        [InlineData(AppConfig.PreLaunchEnvironmentVariablesEnvVarName, nameof(UpdateServiceOptions.PreLaunchEnvironmentVariables), nameof(ServiceDto.PreLaunchEnvironmentVariables))]
        [InlineData(AppConfig.PostLaunchParametersEnvVarName, nameof(UpdateServiceOptions.PostLaunchParameters), nameof(ServiceDto.PostLaunchParameters))]
        [InlineData(AppConfig.PreStopParametersEnvVarName, nameof(UpdateServiceOptions.PreStopParameters), nameof(ServiceDto.PreStopParameters))]
        [InlineData(AppConfig.PostStopParametersEnvVarName, nameof(UpdateServiceOptions.PostStopParameters), nameof(ServiceDto.PostStopParameters))]
        [InlineData(AppConfig.HeartbeatUrlEnvVarName, nameof(UpdateServiceOptions.HeartbeatUrl), nameof(ServiceDto.HeartbeatUrl))]
        public async Task Execute_SensitiveEnvironmentVariable_WinsOverTheOption(string envVarName, string optionName, string columnName)
        {
            // Arrange
            Environment.SetEnvironmentVariable(envVarName, "V=from-environment");
            var options = new UpdateServiceOptions { ServiceName = ServiceName };
            typeof(UpdateServiceOptions).GetProperty(optionName)!.SetValue(options, "V=from-command-line");

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { columnName }, ChangedProperties(written));
            Assert.Equal("V=from-environment", typeof(ServiceDto).GetProperty(columnName)!.GetValue(written));
        }

        /// <summary>
        /// Checks that a name in another casing updates the service under its stored name instead of installing it again.
        /// </summary>
        [Fact]
        public async Task Execute_NameInAnotherCasing_KeepsTheStoredName()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName.ToUpperInvariant(), ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(ServiceName, Assert.Single(_writes).Name);
            _api.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Never);
        }

        #endregion

        #region Service Control Manager

        /// <summary>
        /// Checks that the success message asks for the restart that process and runtime changes need.
        /// </summary>
        [Fact]
        public async Task Execute_Success_AsksForARestart()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ProcessParameters = "--new" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(string.Format(Strings.Msg_UpdateSuccess, ServiceName), result.Message);
            Assert.Contains("Restart the service", result.Message);
        }

        /// <summary>
        /// Checks that the display name, the description, the startup type and the dependencies reach the Service Control
        /// Manager at once, and that the other settings are passed on unchanged.
        /// </summary>
        [Fact]
        public async Task Execute_WindowsServiceSettings_AreAppliedToTheServiceControlManager()
        {
            // Arrange
            _stored!.PreserveServiceState = false;
            var options = new UpdateServiceOptions
            {
                ServiceName = ServiceName,
                ServiceDisplayName = "New display name",
                ServiceDescription = "New description",
                ServiceStartType = nameof(ServiceStartType.Manual),
                ServiceDependencies = "NewDependency",
            };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var config = Assert.Single(_scmConfigs);
            Assert.Equal("New display name", config.DisplayName);
            Assert.Equal((uint)SERVICE_DEMAND_START, config.StartType);
            Assert.Equal($"NewDependency\0{AppConfig.ServyHostServiceName}\0\0", config.Dependencies);
            Assert.Equal(StoredAccount, config.Account);
            Assert.Equal(StoredPassword, config.Password);
            Assert.Equal(new[] { "New description" }, _descriptions);
            Assert.Equal(new[] { false }, _delayedStarts);
        }

        /// <summary>
        /// Checks that turning on the preserved service state applies the preserved startup type to the running service.
        /// </summary>
        [Fact]
        public async Task Execute_PreserveServiceStateTurnedOn_AppliesThePreservedStartupType()
        {
            // Arrange
            _stored!.PreserveServiceState = false;
            _stored!.StartupType = (int)ServiceStartType.Manual;
            _stored!.PreservedStartupType = (int)ServiceStartType.Automatic;
            var options = new UpdateServiceOptions
            {
                ServiceName = ServiceName,
                PreserveServiceState = true,
                PreservedStartupType = nameof(ServiceStartType.AutomaticDelayedStart),
            };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal((uint)SERVICE_AUTO_START, Assert.Single(_scmConfigs).StartType);
            Assert.Equal(new[] { true }, _delayedStarts);
        }

        /// <summary>
        /// Checks that a stop timeout, a pre-stop timeout and the removal of the pre-stop program each change the time Windows
        /// waits for the service at shutdown.
        /// </summary>
        /// <param name="stopTimeout">The new stop timeout, or <see langword="null"/> to keep the stored 100 seconds.</param>
        /// <param name="preStopTimeout">The new pre-stop timeout, or <see langword="null"/> to keep the stored 21 seconds.</param>
        /// <param name="preStopPath">The new pre-stop program, or <see langword="null"/> to keep the stored one.</param>
        /// <param name="expectedSeconds">The stop timeout and the pre-stop timeout, without the buffer Servy adds.</param>
        [Theory]
        [InlineData("200", null, null, 221)]
        [InlineData(null, "50", null, 150)]
        [InlineData(null, null, "", 100)]
        public async Task Execute_StopSettings_UpdateThePreShutdownTimeout(string? stopTimeout, string? preStopTimeout, string? preStopPath, int expectedSeconds)
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, StopTimeout = stopTimeout, PreStopTimeout = preStopTimeout, PreStopPath = preStopPath };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal((uint)(expectedSeconds + AppConfig.ScmTimeoutBufferSeconds) * 1000, Assert.Single(_preShutdownTimeouts));
        }

        /// <summary>
        /// Checks that a new account gets the logon right, the control rights, the vault access and the pipe access, and that the
        /// previous account loses its rights.
        /// </summary>
        [Fact]
        public async Task Execute_AccountChanged_MovesTheRightsToTheNewAccount()
        {
            // Arrange
            const string NewAccount = @".\svc-new";
            var options = new UpdateServiceOptions { ServiceName = ServiceName, User = NewAccount, Password = "new-password" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var config = Assert.Single(_scmConfigs);
            Assert.Equal(NewAccount, config.Account);
            Assert.Equal("new-password", config.Password);
            Assert.Equal(new[] { nameof(ServiceDto.UserAccount), nameof(ServiceDto.Password) }, ChangedProperties(Assert.Single(_writes)).OrderByDescending(name => name));
            _api.Verify(x => x.EnsureLogOnAsServiceRight(NewAccount), Times.Once);
            _api.Verify(x => x.GrantServiceControlRights(It.IsAny<SafeServiceHandle>(), NewAccount), Times.Once);
            _api.Verify(x => x.RevokeServiceControlRights(It.IsAny<SafeServiceHandle>(), StoredAccount), Times.Once);
            _hardener.Verify(x => x.HardenServiceAsync(ServiceName, NewAccount, _repository, It.IsAny<CancellationToken>()), Times.Once);
            _hardener.Verify(x => x.RevokeIfUnusedAsync(StoredAccount, ServiceName, _repository, It.IsAny<CancellationToken>()), Times.Once);
            _pipes.Verify(x => x.RefreshPipeAccessAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        }

        /// <summary>
        /// Checks that an empty account moves the service to Local System and removes the stored password.
        /// </summary>
        [Fact]
        public async Task Execute_EmptyUser_MovesTheServiceToLocalSystem()
        {
            // Arrange
            var options = new UpdateServiceOptions { ServiceName = ServiceName, User = string.Empty };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var config = Assert.Single(_scmConfigs);
            Assert.Equal(ServiceAccounts.LocalSystem, config.Account);
            Assert.Null(config.Password);
            var written = Assert.Single(_writes);
            Assert.True(written.RunAsLocalSystem);
            Assert.True(string.IsNullOrEmpty(written.UserAccount));
            Assert.True(string.IsNullOrEmpty(written.Password));
        }

        /// <summary>
        /// Checks that a stored service that is not installed in Windows is only updated in the database.
        /// </summary>
        [Fact]
        public async Task Execute_ServiceNotInstalled_UpdatesTheRowAndInstallsNothing()
        {
            // Arrange
            _api.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo>());
            var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(string.Format(Strings.Msg_UpdateNotInstalledSuccess, ServiceName), result.Message);
            Assert.Equal(new[] { nameof(ServiceDto.Description) }, ChangedProperties(Assert.Single(_writes)));
            _api.Verify(x => x.OpenSCManager(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
            Assert.Empty(_scmConfigs);
        }

        #endregion

        /// <summary>
        /// Checks that a sensitive value given only through its environment variable counts as an update.
        /// <c>Update-ServyService</c> passes every sensitive parameter this way, so no option is set.
        /// </summary>
        [Fact]
        public async Task Execute_SensitiveValueOnlyInItsEnvironmentVariable_IsAnUpdate()
        {
            // Arrange
            Environment.SetEnvironmentVariable(AppConfig.ProcessParametersEnvVarName, "--from-environment");
            var options = new UpdateServiceOptions { ServiceName = ServiceName };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(new[] { nameof(ServiceDto.Parameters) }, ChangedProperties(written));
            Assert.Equal("--from-environment", written.Parameters);
        }

        /// <summary>
        /// Checks that new credentials are written for a service that is only stored, instead of the stored ones being kept.
        /// </summary>
        [Fact]
        public async Task Execute_ServiceNotInstalled_WritesTheNewCredentials()
        {
            // Arrange
            _api.Setup(x => x.GetServices()).Returns(new List<WindowsServiceInfo>());
            var options = new UpdateServiceOptions { ServiceName = ServiceName, User = @".\svc-new", Password = "new-password" };

            // Act
            var result = await _command.ExecuteAsync(options, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.Message);
            var written = Assert.Single(_writes);
            Assert.Equal(@".\svc-new", written.UserAccount);
            Assert.Equal("new-password", written.Password);
        }

        /// <summary>
        /// Checks that the caller's token reaches the database and the service manager, whether the service is installed or
        /// only stored, that an installed service gets the wrapper of the CLI, and that a failure keeps its message.
        /// </summary>
        /// <param name="installed">Whether the service is installed in Windows.</param>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Execute_CallerToken_ReachesTheDatabaseAndTheServiceManager(bool installed)
        {
            // Arrange
            using (var cts = new CancellationTokenSource())
            {
                var token = cts.Token;
                Core.Services.InstallServiceOptions? installOptions = null;
                var manager = new Mock<IServiceManager>();
                manager.Setup(x => x.IsServiceInstalled(ServiceName, token)).Returns(installed);
                manager.Setup(x => x.InstallServiceAsync(It.IsAny<Core.Services.InstallServiceOptions>(), token))
                    .Callback((Core.Services.InstallServiceOptions given, CancellationToken _) => installOptions = given)
                    .ReturnsAsync(OperationResult.Failure("the service manager refused"));
                var command = new UpdateServiceCommand(_repository, manager.Object, new ServiceInstallValidator(_rules.Object));
                var options = new UpdateServiceOptions { ServiceName = ServiceName, ServiceDescription = "New" };

                // Act
                var result = await command.ExecuteAsync(options, token);

                // Assert
                manager.Verify(x => x.IsServiceInstalled(ServiceName, token), Times.Once);
                _dapper.Verify(x => x.QuerySingleOrDefaultAsync<ServiceDto?>(It.IsAny<string>(), It.IsAny<object>(), null, It.Is<CancellationToken>(t => t != token)), Times.Never);
                _dapper.Verify(x => x.ExecuteScalarAsync<int>(It.IsAny<string>(), It.IsAny<object>(), null, token), installed ? Times.Never() : Times.Once());
                Assert.Equal(!installed, result.IsSuccess);
                if (installed)
                {
                    Assert.Equal("the service manager refused", result.Message);
                    Assert.Equal(AppConfig.ServyServiceCLIExe, Path.GetFileName(installOptions!.WrapperExePath));
                }
            }
        }

        /// <summary>
        /// Restores the service wrapper, the environment variables and the elevation check.
        /// </summary>
        public void Dispose()
        {
            _handles.Dispose();

            try
            {
                File.Delete(_wrapperExePath);
                if (_backupPath != null)
                {
                    File.Copy(_backupPath, _wrapperExePath, overwrite: true);
                    File.Delete(_backupPath);
                }
            }
            catch
            {
                // A failed cleanup must not hide the result of the test
            }

            foreach (var saved in _savedEnvVars)
            {
                Environment.SetEnvironmentVariable(saved.Key, saved.Value);
            }

            BaseCommand.BypassElevationCheck = _previousBypassElevationCheck;
        }

        /// <summary>
        /// Creates the stored record: every column has a value that differs from its default, and every setting is on.
        /// </summary>
        /// <returns>The record.</returns>
        private static ServiceDto CreateStoredService()
        {
            return new ServiceDto
            {
                Id = 1,
                Name = ServiceName,
                DisplayName = "Stored display name",
                Description = "Stored description",
                ExecutablePath = @"C:\stored\app.exe",
                StartupDirectory = @"C:\stored\start",
                Parameters = "--stored",
                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                PreserveServiceState = true,
                PreservedStartupType = (int)ServiceStartType.AutomaticDelayedStart,
                Priority = (int)ProcessPriority.High,
                CpuAffinity = "0-1",
                StartTimeout = 19,
                StopTimeout = 100,
                EnableConsoleUI = true,
                StdoutPath = @"C:\stored\out.log",
                StderrPath = @"C:\stored\err.log",
                EnableSizeRotation = true,
                RotationSize = 11,
                EnableDateRotation = true,
                DateRotationType = (int)DateRotationType.Weekly,
                MaxRotations = 12,
                UseLocalTimeForRotation = true,
                EnableDebugLogs = true,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 13,
                MaxFailedChecks = 14,
                RecoveryAction = (int)RecoveryAction.RestartProcess,
                RecoveryOnCleanExit = true,
                MaxRestartAttempts = 15,
                HeartbeatUrl = "https://example.com/stored",
                HeartbeatUrlTimeoutSeconds = 16,
                EnableHeartbeatUrlFlags = true,
                FailureProgramPath = @"C:\stored\fail.exe",
                FailureProgramStartupDirectory = @"C:\stored\fail",
                FailureProgramParameters = "--stored-fail",
                EnvironmentVariables = "A=stored",
                AllowOverriddenRuntimeVars = true,
                ServiceDependencies = "StoredDependency",
                RunAsLocalSystem = false,
                UserAccount = StoredAccount,
                Password = StoredPassword,
                PreLaunchExecutablePath = @"C:\stored\prelaunch.exe",
                PreLaunchStartupDirectory = @"C:\stored\prelaunch",
                PreLaunchParameters = "--stored-prelaunch",
                PreLaunchEnvironmentVariables = "B=stored",
                PreLaunchStdoutPath = @"C:\stored\prelaunch-out.log",
                PreLaunchStderrPath = @"C:\stored\prelaunch-err.log",
                PreLaunchTimeoutSeconds = 17,
                PreLaunchRetryAttempts = 18,
                PreLaunchIgnoreFailure = true,
                PostLaunchExecutablePath = @"C:\stored\postlaunch.exe",
                PostLaunchStartupDirectory = @"C:\stored\postlaunch",
                PostLaunchParameters = "--stored-postlaunch",
                PreStopExecutablePath = @"C:\stored\prestop.exe",
                PreStopStartupDirectory = @"C:\stored\prestop",
                PreStopParameters = "--stored-prestop",
                PreStopTimeoutSeconds = 21,
                PreStopLogAsError = true,
                PostStopExecutablePath = @"C:\stored\poststop.exe",
                PostStopStartupDirectory = @"C:\stored\poststop",
                PostStopParameters = "--stored-poststop",
                Pid = 4321,
                PreviousStopTimeout = 70,
                ActiveStdoutPath = @"C:\stored\active-out.log",
                ActiveStderrPath = @"C:\stored\active-err.log",
                RestartAttempts = 3,
                RestartAttemptsUpdatedAtTicks = 638000000000000000,
            };
        }

        /// <summary>
        /// Creates a validation result with one error.
        /// </summary>
        /// <param name="error">The error.</param>
        /// <returns>The result.</returns>
        private static ValidationResult CreateInvalidResult(string error)
        {
            var result = new ValidationResult();
            result.Errors.Add(error);
            return result;
        }

        /// <summary>
        /// Lists the columns of a written record that differ from the stored one; a null text and an empty one are equal.
        /// </summary>
        /// <param name="written">The written record.</param>
        /// <returns>The names of the changed columns, without the row's id.</returns>
        private string[] ChangedProperties(ServiceDto written)
        {
            return typeof(ServiceDto).GetProperties()
                .Where(p => p.Name != nameof(ServiceDto.Id))
                .Where(p => !Equals(Normalize(p.GetValue(_stored)), Normalize(p.GetValue(written))))
                .Select(p => p.Name)
                .ToArray();
        }

        /// <summary>
        /// Maps an empty text to <see langword="null"/>.
        /// </summary>
        /// <param name="value">The value of a column.</param>
        /// <returns>The value, or <see langword="null"/> for an empty text.</returns>
        private static object? Normalize(object? value) => value is string text && text.Length == 0 ? null : value;

        /// <summary>
        /// Asserts that neither the database nor the Service Control Manager was changed.
        /// </summary>
        private void AssertNothingChanged()
        {
            Assert.Empty(_writes);
            Assert.Empty(_scmConfigs);
            Assert.Empty(_descriptions);
            Assert.Empty(_delayedStarts);
            Assert.Empty(_preShutdownTimeouts);
            _api.Verify(x => x.OpenSCManager(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
            _api.Verify(x => x.EnsureLogOnAsServiceRight(It.IsAny<string>()), Times.Never);
        }

        /// <summary>
        /// The settings one <c>ChangeServiceConfig</c> call passed to the Service Control Manager.
        /// </summary>
        private sealed class ScmConfig
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="ScmConfig"/> class.
            /// </summary>
            /// <param name="startType">The native startup type.</param>
            /// <param name="dependencies">The dependencies, separated and ended by null characters.</param>
            /// <param name="account">The service account.</param>
            /// <param name="password">The password of the account.</param>
            /// <param name="displayName">The display name.</param>
            public ScmConfig(uint startType, string? dependencies, string? account, string? password, string? displayName)
            {
                StartType = startType;
                Dependencies = dependencies;
                Account = account;
                Password = password;
                DisplayName = displayName;
            }

            /// <summary>Gets the native startup type.</summary>
            public uint StartType { get; }

            /// <summary>Gets the dependencies, separated and ended by null characters.</summary>
            public string? Dependencies { get; }

            /// <summary>Gets the service account.</summary>
            public string? Account { get; }

            /// <summary>Gets the password of the account.</summary>
            public string? Password { get; }

            /// <summary>Gets the display name.</summary>
            public string? DisplayName { get; }
        }
    }
}
