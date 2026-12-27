using Moq;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.CLI.Validation;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Validation;
using Servy.Testing;
using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Servy.CLI.UnitTests.Validation
{
    public class ServiceInstallValidatorTests
    {
        private readonly Mock<IServiceValidationRules> _rulesMock;
        private readonly ServiceInstallValidator _validator;

        public ServiceInstallValidatorTests()
        {
            _rulesMock = new Mock<IServiceValidationRules>();
            _validator = new ServiceInstallValidator(_rulesMock.Object);
        }

        #region Constructor Tests

        [Fact]
        public void Constructor_NullRules_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new ServiceInstallValidator(null));
            Assert.Equal("serviceValidationRules", ex.ParamName);
        }

        #endregion

        #region Validate Null Options

        [Fact]
        public void Validate_NullOptions()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>(() => _validator.Validate(null));
        }

        #endregion

        #region TryMapToDto Parsing Error Short-Circuit Tests

        [Fact]
        public void Validate_InvalidEnum_ReturnsEarlyMappingFailureResult()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.ServiceStartType = "CorruptEnumValue"; // Not a ServiceStartType name

            // The full message: option flag, offending value, and the four values the option accepts, in the order of its
            // help text. Unknown is a ServiceStartType member but not a valid option, so it is not listed (#8816).
            var expectedError = string.Format(Strings.Msg_InvalidEnumValue, "--startupType", "CorruptEnumValue", "Automatic, AutomaticDelayedStart, Manual, Disabled");

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(expectedError, result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Theory]
        [InlineData("Unknown")]
        [InlineData("unknown")]
        [InlineData("0")]
        public void Validate_StartupTypeUnknown_ReturnsEarlyMappingFailureResult(string startupType)
        {
            // Arrange
            // Unknown is a defined ServiceStartType member ("0" is its value), so a plain enum parse would accept it and the
            // install would fail later in the Service Control Manager call (#8816).
            var opts = CreateValidOptions();
            opts.ServiceStartType = startupType;

            var expectedError = string.Format(Strings.Msg_InvalidEnumValue, "--startupType", startupType, "Automatic, AutomaticDelayedStart, Manual, Disabled");

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(expectedError, result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Theory]
        [InlineData("AutomaticDelayedStart", ServiceStartType.AutomaticDelayedStart)]
        [InlineData("Disabled", ServiceStartType.Disabled)]
        public void Validate_StartupTypeAccepted_IsMappedOntoTheDto(string startupType, ServiceStartType expected)
        {
            // Arrange
            // The accepted values are an explicit list (#8816), so a value missing from it would be refused. Automatic and
            // Manual are covered by the other tests of this class.
            var opts = CreateValidOptions();
            opts.ServiceStartType = startupType;

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto => dto.StartupType == (int)expected),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Theory]
        [InlineData("Manual")]
        [InlineData("Disabled")]
        [InlineData("disabled")]
        [InlineData("Unknown")]
        [InlineData("3")]
        [InlineData("Sometimes")]
        public void Validate_PreservedStartupTypeNotAnAutomaticType_ReturnsEarlyMappingFailureResult(string preservedStartupType)
        {
            // Arrange
            // --preservedStartupType accepts only the two automatic startup types (#8384). Manual, Disabled and Unknown are
            // valid ServiceStartType names ("3" is Manual's value), so a plain enum parse would accept them; the message lists
            // only the two values the option takes.
            var opts = CreateValidOptions();
            opts.PreserveServiceState = true;
            opts.PreservedStartupType = preservedStartupType;

            var expectedError = string.Format(Strings.Msg_InvalidEnumValue, "--preservedStartupType", preservedStartupType, "Automatic, AutomaticDelayedStart");

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(expectedError, result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public void Validate_InvalidIntegerFormat_ReturnsEarlyMappingFailureResult()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.RotationSize = "NotAnInteger"; // Triggers MapInt error branch

            var expectedError = string.Format(Strings.Msg_InvalidIntegerFormat, "--rotationSize", "NotAnInteger");

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(expectedError, result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public void Validate_MultipleFailures_ShortCircuitsAtFirstError()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.ServiceStartType = "CorruptValue1"; // First mapping call
            opts.RotationSize = "CorruptValue2";     // Subsequent mapping call

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            // Must complain about the first encountered failure and skip computing the next one
            Assert.Contains("--startupType", result.Message);
            Assert.DoesNotContain("--rotationSize", result.Message);
        }

        [Fact]
        public void Validate_TwoInvalidEnums_ReportsOnlyTheFirst()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.ServiceStartType = "CorruptValue1"; // First enum mapping call
            opts.RecoveryAction = "CorruptValue2";   // Last enum mapping call

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains("--startupType", result.Message);
            Assert.DoesNotContain("--recoveryAction", result.Message);
        }

        [Fact]
        public void Validate_InvalidStartupTypeAndInvalidPreservedStartupType_ReportsOnlyTheFirst()
        {
            // Arrange
            // MapStartupType parses with its own local error, so its "error != null" guard is the only thing that
            // keeps the earlier --startupType error (#8384).
            var opts = CreateValidOptions();
            opts.ServiceStartType = "CorruptValue1"; // First MapStartupType call
            opts.PreserveServiceState = true;
            opts.PreservedStartupType = "Manual";    // Would fail on its own: not an automatic type

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains("--startupType", result.Message);
            Assert.DoesNotContain("--preservedStartupType", result.Message);
        }

        [Theory]
        [InlineData("RestartService, RestartProcess")]
        [InlineData("RestartService, RestartComputer")]
        public void Validate_CommaSeparatedNonFlagsEnum_ReturnsEarlyMappingFailureResult(string commaSeparatedInput)
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.RecoveryAction = commaSeparatedInput; // Non-[Flags] enum input containing comma

            // Act
            // Verifies that comma-separated values for non-Flags enums are rejected during option mapping
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains("--recoveryAction", result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public void Validate_InvalidRecoveryAction_ListsTheValidOptions()
        {
            // Arrange
            // RecoveryAction carries no [Flags], so MapEnum lists its names separated by commas.
            var opts = CreateValidOptions();
            opts.RecoveryAction = "RestartServce";

            var expectedList = string.Join(", ", Enum.GetNames(typeof(RecoveryAction)));
            var expectedError = string.Format(Strings.Msg_InvalidEnumValue, "--recoveryAction", "RestartServce", expectedList);

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(expectedError, result.Message);
            _rulesMock.Verify(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void Validate_EmptyOrWhitespaceNullableInputs_AreMappedAsNullWithoutErrors(string unparsedInput)
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.RotationSize = unparsedInput;
            opts.ProcessPriority = unparsedInput;

            var validationResult = new ValidationResult { };
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(validationResult);

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto =>
                dto.RotationSize == null &&
                dto.Priority == null),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void Validate_BlankPreservedStartupType_IsMappedAsNullWithoutError(string blank)
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.PreserveServiceState = true;
            opts.PreservedStartupType = blank;

            var validationResult = new ValidationResult { };
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(validationResult);

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto =>
                dto.PreserveServiceState == true &&
                dto.PreservedStartupType == null),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        #endregion

        #region Domain Centralized Validation Rule Tests

        [Fact]
        public void Validate_SharedValidationRulesFail_ReturnsPrioritizedFirstIssue()
        {
            // Arrange
            var opts = CreateValidOptions();
            var validationResult = new ValidationResult { };
            validationResult.Errors.Add("First Core Error Rule Violation");
            validationResult.Errors.Add("Second Core Error");
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(validationResult);

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("First Core Error Rule Violation", result.Message);
        }

        [Fact]
        public void Validate_AllChecksPass_ReturnsOkResult()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.ServiceName = "ServyEngine";
            opts.EnableRotation = true; // Branches into logic: `opts.EnableSizeRotation || opts.EnableRotation`

            var validationResult = new ValidationResult { };
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(validationResult);

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Contains("ServyEngine", result.Message);

            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto =>
                dto.Name == "ServyEngine" &&
                dto.EnableSizeRotation == true),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Fact]
        public void Validate_PaddedUser_MapsTheTrimmedAccountWithItsPasswordAndNotAsLocalSystem()
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.User = "  .\\svc-user\t";
            opts.Password = "secret";

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto =>
                dto.UserAccount == ".\\svc-user" &&
                dto.Password == "secret" &&
                dto.RunAsLocalSystem == false),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Theory]
        [InlineData("manual")]
        [InlineData("MANUAL")]
        public void Validate_EnumValueInAnotherCase_IsMappedLikeTheDeclaredName(string startupType)
        {
            // Arrange
            // Manual differs from the fixture's Automatic, so a value that is silently dropped cannot pass.
            var opts = CreateValidOptions();
            opts.ServiceStartType = startupType;

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto => dto.StartupType == (int)ServiceStartType.Manual),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Validate_NoUser_MapsRunAsLocalSystem(string user)
        {
            // Arrange
            var opts = CreateValidOptions();
            opts.User = user;

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto => dto.RunAsLocalSystem == true),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Fact]
        public void Validate_EveryOptionSet_MapsEachOptionToItsOwnDtoProperty()
        {
            // Arrange
            // Every string and number is unique, so a cross-wired assignment cannot pass. User and Password are pinned by the
            // two tests above.
            var opts = new InstallServiceOptions
            {
                ServiceName = "Svc",
                ServiceDisplayName = "Svc Display",
                ServiceDescription = "Svc Description",
                ProcessPath = @"C:\App\app.exe",
                StartupDirectory = @"C:\App\start",
                ProcessParameters = "--run",
                ServiceStartType = "Manual",
                PreserveServiceState = true,
                PreservedStartupType = "AutomaticDelayedStart",
                ProcessPriority = "High",
                CpuAffinity = "0-1",
                StdoutPath = @"C:\Logs\out.log",
                StderrPath = @"C:\Logs\err.log",
                EnableConsoleUI = true,
                EnableSizeRotation = true,
                RotationSize = "11",
                EnableDateRotation = true,
                DateRotationType = "Weekly",
                MaxRotations = "12",
                UseLocalTimeForRotation = true,
                EnableHealthMonitoring = true,
                HeartbeatInterval = "13",
                MaxFailedChecks = "14",
                RecoveryAction = "RestartService",
                RecoveryOnCleanExit = true,
                MaxRestartAttempts = "15",
                HeartbeatUrl = "https://example.com/hb",
                HeartbeatUrlTimeoutSeconds = "16",
                EnableHeartbeatUrlFlags = true,
                FailureProgramPath = @"C:\App\fail.exe",
                FailureProgramStartupDir = @"C:\App\fail",
                FailureProgramParameters = "--fail",
                EnvironmentVariables = "A=1",
                AllowOverriddenRuntimeVars = true,
                ServiceDependencies = "Dep1",
                PreLaunchPath = @"C:\App\pre.exe",
                PreLaunchStartupDir = @"C:\App\pre",
                PreLaunchParameters = "--pre",
                PreLaunchEnvironmentVariables = "B=2",
                PreLaunchStdoutPath = @"C:\Logs\pre-out.log",
                PreLaunchStderrPath = @"C:\Logs\pre-err.log",
                PreLaunchTimeout = "17",
                PreLaunchRetryAttempts = "18",
                PreLaunchIgnoreFailure = true,
                PostLaunchPath = @"C:\App\post.exe",
                PostLaunchStartupDir = @"C:\App\post",
                PostLaunchParameters = "--post",
                EnableDebugLogs = true,
                StartTimeout = "19",
                StopTimeout = "20",
                PreStopPath = @"C:\App\prestop.exe",
                PreStopStartupDir = @"C:\App\prestop",
                PreStopParameters = "--prestop",
                PreStopTimeout = "21",
                PreStopLogAsError = true,
                PostStopPath = @"C:\App\poststop.exe",
                PostStopStartupDir = @"C:\App\poststop",
                PostStopParameters = "--poststop",
            };

            ServiceDto dto = null;
            _rulesMock
                .Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<ServiceDto, string, string, bool>((d, wrapperPath, confirmPassword, importMode) => dto = d)
                .Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotNull(dto);
            var mapped = dto;
            Assert.Equal("Svc", mapped.Name);
            Assert.Equal("Svc Display", mapped.DisplayName);
            Assert.Equal("Svc Description", mapped.Description);
            Assert.Equal(@"C:\App\app.exe", mapped.ExecutablePath);
            Assert.Equal(@"C:\App\start", mapped.StartupDirectory);
            Assert.Equal("--run", mapped.Parameters);
            Assert.Equal((int)ServiceStartType.Manual, mapped.StartupType);
            Assert.True(mapped.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.AutomaticDelayedStart, mapped.PreservedStartupType);
            Assert.Equal((int)ProcessPriority.High, mapped.Priority);
            Assert.Equal("0-1", mapped.CpuAffinity);
            Assert.Equal(@"C:\Logs\out.log", mapped.StdoutPath);
            Assert.Equal(@"C:\Logs\err.log", mapped.StderrPath);
            Assert.True(mapped.EnableConsoleUI);
            Assert.True(mapped.EnableSizeRotation);
            Assert.Equal(11, mapped.RotationSize);
            Assert.True(mapped.EnableDateRotation);
            Assert.Equal((int)DateRotationType.Weekly, mapped.DateRotationType);
            Assert.Equal(12, mapped.MaxRotations);
            Assert.True(mapped.UseLocalTimeForRotation);
            Assert.True(mapped.EnableHealthMonitoring);
            Assert.Equal(13, mapped.HeartbeatInterval);
            Assert.Equal(14, mapped.MaxFailedChecks);
            Assert.Equal((int)RecoveryAction.RestartService, mapped.RecoveryAction);
            Assert.True(mapped.RecoveryOnCleanExit);
            Assert.Equal(15, mapped.MaxRestartAttempts);
            Assert.Equal("https://example.com/hb", mapped.HeartbeatUrl);
            Assert.Equal(16, mapped.HeartbeatUrlTimeoutSeconds);
            Assert.True(mapped.EnableHeartbeatUrlFlags);
            Assert.Equal(@"C:\App\fail.exe", mapped.FailureProgramPath);
            Assert.Equal(@"C:\App\fail", mapped.FailureProgramStartupDirectory);
            Assert.Equal("--fail", mapped.FailureProgramParameters);
            Assert.Equal("A=1", mapped.EnvironmentVariables);
            Assert.True(mapped.AllowOverriddenRuntimeVars);
            Assert.Equal("Dep1", mapped.ServiceDependencies);
            Assert.Equal(@"C:\App\pre.exe", mapped.PreLaunchExecutablePath);
            Assert.Equal(@"C:\App\pre", mapped.PreLaunchStartupDirectory);
            Assert.Equal("--pre", mapped.PreLaunchParameters);
            Assert.Equal("B=2", mapped.PreLaunchEnvironmentVariables);
            Assert.Equal(@"C:\Logs\pre-out.log", mapped.PreLaunchStdoutPath);
            Assert.Equal(@"C:\Logs\pre-err.log", mapped.PreLaunchStderrPath);
            Assert.Equal(17, mapped.PreLaunchTimeoutSeconds);
            Assert.Equal(18, mapped.PreLaunchRetryAttempts);
            Assert.True(mapped.PreLaunchIgnoreFailure);
            Assert.Equal(@"C:\App\post.exe", mapped.PostLaunchExecutablePath);
            Assert.Equal(@"C:\App\post", mapped.PostLaunchStartupDirectory);
            Assert.Equal("--post", mapped.PostLaunchParameters);
            Assert.True(mapped.EnableDebugLogs);
            Assert.Equal(19, mapped.StartTimeout);
            Assert.Equal(20, mapped.StopTimeout);
            Assert.Equal(@"C:\App\prestop.exe", mapped.PreStopExecutablePath);
            Assert.Equal(@"C:\App\prestop", mapped.PreStopStartupDirectory);
            Assert.Equal("--prestop", mapped.PreStopParameters);
            Assert.Equal(21, mapped.PreStopTimeoutSeconds);
            Assert.True(mapped.PreStopLogAsError);
            Assert.Equal(@"C:\App\poststop.exe", mapped.PostStopExecutablePath);
            Assert.Equal(@"C:\App\poststop", mapped.PostStopStartupDirectory);
            Assert.Equal("--poststop", mapped.PostStopParameters);
        }

        [Fact]
        public void Validate_OneBooleanOptionSet_SetsOnlyItsOwnDtoFlag()
        {
            // Arrange
            // One flag at a time: a cross-wired boolean lights up the wrong DTO property. A cross-wire between two
            // booleans is otherwise invisible. RunAsLocalSystem is derived from User and pinned by Validate_NoUser_MapsRunAsLocalSystem,
            // so it is not in the table. CreateValidOptions sets no boolean, so every flag starts false.
            var flags = new (string Name, Action<InstallServiceOptions> Set, Func<ServiceDto, bool?> Get)[]
            {
                (nameof(ServiceDto.EnableConsoleUI), o => o.EnableConsoleUI = true, d => d.EnableConsoleUI),
                (nameof(ServiceDto.EnableSizeRotation), o => o.EnableSizeRotation = true, d => d.EnableSizeRotation),
                (nameof(ServiceDto.EnableDateRotation), o => o.EnableDateRotation = true, d => d.EnableDateRotation),
                (nameof(ServiceDto.UseLocalTimeForRotation), o => o.UseLocalTimeForRotation = true, d => d.UseLocalTimeForRotation),
                (nameof(ServiceDto.EnableHealthMonitoring), o => o.EnableHealthMonitoring = true, d => d.EnableHealthMonitoring),
                (nameof(ServiceDto.RecoveryOnCleanExit), o => o.RecoveryOnCleanExit = true, d => d.RecoveryOnCleanExit),
                (nameof(ServiceDto.EnableHeartbeatUrlFlags), o => o.EnableHeartbeatUrlFlags = true, d => d.EnableHeartbeatUrlFlags),
                (nameof(ServiceDto.PreLaunchIgnoreFailure), o => o.PreLaunchIgnoreFailure = true, d => d.PreLaunchIgnoreFailure),
                (nameof(ServiceDto.EnableDebugLogs), o => o.EnableDebugLogs = true, d => d.EnableDebugLogs),
                (nameof(ServiceDto.PreStopLogAsError), o => o.PreStopLogAsError = true, d => d.PreStopLogAsError),
                (nameof(ServiceDto.AllowOverriddenRuntimeVars), o => o.AllowOverriddenRuntimeVars = true, d => d.AllowOverriddenRuntimeVars),
                (nameof(ServiceDto.PreserveServiceState), o => o.PreserveServiceState = true, d => d.PreserveServiceState),
            };

            ServiceDto dto = null;
            _rulesMock
                .Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<ServiceDto, string, string, bool>((d, wrapperPath, confirmPassword, importMode) => dto = d)
                .Returns(new ValidationResult { });

            foreach (var flag in flags)
            {
                var opts = CreateValidOptions();
                flag.Set(opts);
                dto = null;

                // Act
                var result = _validator.Validate(opts);

                // Assert
                Assert.True(result.IsSuccess);
                Assert.NotNull(dto);
                var lit = flags.Where(f => f.Get(dto) == true).Select(f => f.Name).ToArray();
                Assert.Equal(new[] { flag.Name }, lit);
            }
        }

        [Theory]
        [InlineData("Automatic", ServiceStartType.Automatic)]
        [InlineData("AutomaticDelayedStart", ServiceStartType.AutomaticDelayedStart)]
        [InlineData("automaticdelayedstart", ServiceStartType.AutomaticDelayedStart)]
        public void Validate_PreservedStartupTypeAutomaticVariant_IsMappedWithTheOptionOntoTheDto(string preservedStartupType, ServiceStartType expected)
        {
            // Arrange
            // The two automatic startup types are accepted in any case (#8384) and reach the DTO with the option flag.
            var opts = CreateValidOptions();
            opts.PreserveServiceState = true;
            opts.PreservedStartupType = preservedStartupType;

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto => dto.PreserveServiceState == true && dto.PreservedStartupType == (int)expected),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        [Fact]
        public void Validate_PreserveServiceStateOptionsOmitted_MapsTheOptionOffWithNoPreservedType()
        {
            // Arrange
            // Without the two options (#8384) the DTO carries the option off and no preserved type, so the install keeps its
            // defaults.
            var opts = CreateValidOptions();

            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult { });

            // Act
            var result = _validator.Validate(opts);

            // Assert
            Assert.True(result.IsSuccess);
            _rulesMock.Verify(r => r.Validate(It.Is<ServiceDto>(dto => dto.PreserveServiceState == false && dto.PreservedStartupType == null),
                null,    // wrapperExePath - the CLI supplies none, so no ValidatePath check is added
                null,    // confirmPassword - the CLI deliberately opts out of the confirm-password check
                false),  // importMode - must stay false or credential validation is skipped
                Times.Once);
        }

        #endregion

        #region Reflection & Fallback Lookups Tests

        [Fact]
        public void Validate_InvalidEnum_IncludesOptionFlagInMessage()
        {
            // Arrange
            var opts = CreateValidOptions();
            // ServiceStartType is a real [Option("startupType")] property, so GetOptionName
            // resolves it through the attribute path and the message carries the long name.
            // The prop == null fallback is covered separately by
            // GetOptionName_NonExistentPropertyName_ReturnsProvidedStringFallback below.
            opts.ServiceStartType = "Invalid";

            // Act
            var result = _validator.Validate(opts);

            // Assert
            // Verifies the reflection helper checks 'typeof(InstallServiceOptions).GetProperty(propertyName)'
            // and appends option flags properly if present.
            Assert.Contains("--startupType", result.Message);
        }

        [Fact]
        public void GetOptionName_NonExistentPropertyName_ReturnsProvidedStringFallback()
        {
            // Arrange
            // Since GetOptionName is private, we invoke it securely via reflection helper to test
            // the early loop boundary: `if (prop == null) return propertyName;`
            const string propertyName = "GhostPropertyThatDoesNotExist";

            // Act
            var output = TestReflection.InvokeNonPublicStatic(typeof(ServiceInstallValidator), "GetOptionName", propertyName) as string;

            // Assert
            Assert.Equal(propertyName, output);
        }

        [Fact]
        public void MapEnum_FlagsEnum_CombinedValidValue_ReturnsCombinedInt()
        {
            // Arrange
            // No enum MapEnum is called with carries [Flags] today, so the bitmask arm of MapEnum is only
            // reachable with a [Flags] type declared here. MapEnum is a private generic method,
            // which TestReflection.InvokeNonPublicStatic cannot call (it would invoke the open
            // generic definition), so the generic method is closed explicitly first.
            var method = typeof(ServiceInstallValidator).GetMethod("MapEnum", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);
            var closed = method.MakeGenericMethod(typeof(TestOnlyFlagsEnum));

            // args[3] is the 'ref string error' parameter; Invoke writes it back into the array.
            var args = new object[4];
            args[0] = "A, B";
            args[2] = "SomeProp";

            // Act
            var result = closed.Invoke(null, args);

            // Assert
            // A (1) | B (2): every bit maps to a declared name, so ToString() stays textual and
            // differs from the underlying "3" - the branch returns the combined value.
            Assert.Equal(3, Assert.IsType<int>(result));
            Assert.Null(args[3]);
        }

        [Fact]
        public void MapEnum_FlagsEnum_UnmappedBits_ReturnsNullWithPipeSeparatedOptions()
        {
            // Arrange
            var method = typeof(ServiceInstallValidator).GetMethod("MapEnum", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);
            var closed = method.MakeGenericMethod(typeof(TestOnlyFlagsEnum));

            var args = new object[4];
            args[0] = "A, 8"; // bit 8 is neither A nor B
            args[2] = "SomeProp";

            // Act
            var result = closed.Invoke(null, args);

            // Assert
            // ToString() falls back to the raw "9", which equals the underlying value, so the
            // unmapped bit is rejected and the options list is pipe-joined for a [Flags] enum.
            Assert.Null(result);
            Assert.Contains("A | B", (string)args[3]);
        }

        /// <summary>
        /// Test-only [Flags] enumeration. The production enums MapEnum is called with
        /// (ServiceStartType, ProcessPriority, DateRotationType, RecoveryAction) are all
        /// non-[Flags], so nothing else in the repository drives the bitmask arm.
        /// </summary>
        [Flags]
        private enum TestOnlyFlagsEnum
        {
            None = 0,
            A = 1,
            B = 2
        }

        #endregion

        #region Update Merge

        /// <summary>
        /// Checks that the options and the stored record of an update are both required.
        /// </summary>
        [Fact]
        public void ValidateUpdate_NullArguments_ThrowsArgumentNullException()
        {
            // Arrange
            var options = new UpdateServiceOptions();
            var existing = new ServiceDto();

            // Act
            Action withoutOptions = () => _validator.ValidateUpdate(null, existing, out _);
            Action withoutExisting = () => _validator.ValidateUpdate(options, null, out _);

            // Assert
            Assert.Throws<ArgumentNullException>("opts", withoutOptions);
            Assert.Throws<ArgumentNullException>("existing", withoutExisting);
        }

        /// <summary>
        /// Checks that turning a setting on and off in one command is refused with the names of both switches.
        /// </summary>
        /// <param name="enableProperty">The property of the switch that turns the setting on.</param>
        /// <param name="disableProperty">The property of the switch that turns it off.</param>
        /// <param name="enableSwitch">The switch that turns the setting on.</param>
        /// <param name="disableSwitch">The switch that turns it off.</param>
        [Theory]
        [InlineData(nameof(UpdateServiceOptions.PreserveServiceState), nameof(UpdateServiceOptions.DisablePreserveServiceState), "--preserveServiceState", "--disablePreserveServiceState")]
        [InlineData(nameof(UpdateServiceOptions.EnableConsoleUI), nameof(UpdateServiceOptions.DisableConsoleUI), "--enableConsoleUI", "--disableConsoleUI")]
        [InlineData(nameof(UpdateServiceOptions.EnableRotation), nameof(UpdateServiceOptions.DisableSizeRotation), "--enableRotation", "--disableSizeRotation")]
        [InlineData(nameof(UpdateServiceOptions.EnableSizeRotation), nameof(UpdateServiceOptions.DisableSizeRotation), "--enableSizeRotation", "--disableSizeRotation")]
        [InlineData(nameof(UpdateServiceOptions.EnableDateRotation), nameof(UpdateServiceOptions.DisableDateRotation), "--enableDateRotation", "--disableDateRotation")]
        [InlineData(nameof(UpdateServiceOptions.UseLocalTimeForRotation), nameof(UpdateServiceOptions.DisableUseLocalTimeForRotation), "--useLocalTimeForRotation", "--disableUseLocalTimeForRotation")]
        [InlineData(nameof(UpdateServiceOptions.EnableDebugLogs), nameof(UpdateServiceOptions.DisableDebug), "--debug", "--disableDebug")]
        [InlineData(nameof(UpdateServiceOptions.EnableHealthMonitoring), nameof(UpdateServiceOptions.DisableHealth), "--enableHealth", "--disableHealth")]
        [InlineData(nameof(UpdateServiceOptions.RecoveryOnCleanExit), nameof(UpdateServiceOptions.DisableRecoveryOnCleanExit), "--recoveryOnCleanExit", "--disableRecoveryOnCleanExit")]
        [InlineData(nameof(UpdateServiceOptions.EnableHeartbeatUrlFlags), nameof(UpdateServiceOptions.DisableHeartbeatUrlFlags), "--enableHeartbeatUrlFlags", "--disableHeartbeatUrlFlags")]
        [InlineData(nameof(UpdateServiceOptions.AllowOverriddenRuntimeVars), nameof(UpdateServiceOptions.DisableAllowOverriddenRuntimeVars), "--allowOverriddenRuntimeVars", "--disableAllowOverriddenRuntimeVars")]
        [InlineData(nameof(UpdateServiceOptions.PreLaunchIgnoreFailure), nameof(UpdateServiceOptions.DisablePreLaunchIgnoreFailure), "--preLaunchIgnoreFailure", "--disablePreLaunchIgnoreFailure")]
        [InlineData(nameof(UpdateServiceOptions.PreStopLogAsError), nameof(UpdateServiceOptions.DisablePreStopLogAsError), "--preStopLogAsError", "--disablePreStopLogAsError")]
        public void ValidateUpdate_BothSwitchesOfASetting_AreRefused(string enableProperty, string disableProperty, string enableSwitch, string disableSwitch)
        {
            // Arrange
            var options = new UpdateServiceOptions();
            typeof(UpdateServiceOptions).GetProperty(enableProperty).SetValue(options, true);
            typeof(UpdateServiceOptions).GetProperty(disableProperty).SetValue(options, true);

            // Act
            var result = _validator.ValidateUpdate(options, new ServiceDto { Name = "Svc" }, out var merged);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UpdateConflictingFlags, enableSwitch, disableSwitch), result.Message);
            Assert.Null(merged);
        }

        /// <summary>
        /// Checks that an empty numeric or enumerated option goes back to its default, and that the stored record itself is
        /// not modified by the merge.
        /// </summary>
        [Fact]
        public void ValidateUpdate_EmptyNumberAndEnum_GoBackToTheirDefaults()
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", StopTimeout = 99, StartTimeout = 98, Priority = (int)ProcessPriority.High };
            var options = new UpdateServiceOptions { StopTimeout = "", ProcessPriority = "" };

            // Act
            var result = _validator.ValidateUpdate(options, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(AppConfig.DefaultStopTimeout, merged.StopTimeout);
            Assert.Equal((int)AppConfig.DefaultProcessPriority, merged.Priority);
            Assert.Equal(98, merged.StartTimeout);
            Assert.Equal(99, existing.StopTimeout);
            Assert.Null(existing.EnableHealthMonitoring);
        }

        /// <summary>
        /// Checks that an empty preserved startup type goes back to its default, also while the service state is preserved.
        /// </summary>
        /// <param name="storedPreserve">Whether the stored service preserves its state.</param>
        /// <param name="blank">The given preserved startup type.</param>
        [Theory]
        [InlineData(true, "")]
        [InlineData(true, "   ")]
        [InlineData(false, "")]
        public void ValidateUpdate_EmptyPreservedStartupType_GoesBackToItsDefault(bool storedPreserve, string blank)
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto
            {
                Name = "Svc",
                ExecutablePath = "app.exe",
                PreserveServiceState = storedPreserve,
                StartupType = (int)ServiceStartType.AutomaticDelayedStart,
                PreservedStartupType = (int)ServiceStartType.AutomaticDelayedStart
            };

            // Act
            var result = _validator.ValidateUpdate(new UpdateServiceOptions { PreservedStartupType = blank }, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal((int)AppConfig.DefaultPreservedStartupType, merged.PreservedStartupType);
        }

        /// <summary>
        /// Checks which account and password the merged configuration has when only one of the two is given, so a new account
        /// never gets the password of the previous one.
        /// </summary>
        /// <param name="storedUser">The stored account, or <see langword="null"/> for Local System.</param>
        /// <param name="user">The given account, or <see langword="null"/> when it is not given.</param>
        /// <param name="password">The given password, or <see langword="null"/> when it is not given.</param>
        /// <param name="expectedUser">The account of the merged configuration.</param>
        /// <param name="expectedPassword">The password of the merged configuration.</param>
        [Theory]
        [InlineData(@".\old", null, null, @".\old", "stored")]
        [InlineData(@".\old", null, "new", @".\old", "new")]
        [InlineData(@".\old", @" .\OLD ", null, @".\OLD", "stored")]
        [InlineData(@".\old", @".\new", null, @".\new", null)]
        [InlineData(@".\old", @".\new", "new", @".\new", "new")]
        [InlineData(@".\old", "", null, null, null)]
        [InlineData(null, @".\new", null, @".\new", null)]
        [InlineData(null, @".\new", "new", @".\new", "new")]
        public void ValidateUpdate_AccountOptions_PairTheAccountWithItsOwnPassword(string storedUser, string user, string password, string expectedUser, string expectedPassword)
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", RunAsLocalSystem = storedUser == null, UserAccount = storedUser, Password = storedUser == null ? null : "stored" };
            var options = new UpdateServiceOptions { User = user, Password = password };

            // Act
            var result = _validator.ValidateUpdate(options, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(expectedUser, merged.UserAccount);
            Assert.Equal(expectedPassword, merged.Password);
            Assert.Equal(expectedUser == null, merged.RunAsLocalSystem);
        }

        /// <summary>
        /// Checks that a password for a service that runs, or will run, under Local System is refused instead of being ignored.
        /// </summary>
        /// <param name="storedUser">The stored account, or <see langword="null"/> for Local System.</param>
        /// <param name="user">The given account, or <see langword="null"/> when it is not given.</param>
        [Theory]
        [InlineData(null, null)]
        [InlineData(@".\old", "")]
        public void ValidateUpdate_PasswordForLocalSystem_IsRefused(string storedUser, string user)
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", RunAsLocalSystem = storedUser == null, UserAccount = storedUser };
            var options = new UpdateServiceOptions { User = user, Password = "new" };

            // Act
            var result = _validator.ValidateUpdate(options, existing, out var merged);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UpdatePasswordWithoutUser, "Svc"), result.Message);
            Assert.Null(merged);
        }

        /// <summary>
        /// Checks that a startup type is refused instead of being ignored when the service preserves its state across system
        /// reboots, whether that setting is stored or turned on by the same command.
        /// </summary>
        /// <param name="storedPreserve">Whether the stored service preserves its state.</param>
        /// <param name="preserve">Whether the command turns the setting on.</param>
        /// <param name="startupType">The given startup type.</param>
        [Theory]
        [InlineData(true, false, "Disabled")]
        [InlineData(true, false, "Manual")]
        [InlineData(false, true, "Disabled")]
        public void ValidateUpdate_StartupTypeWhileStateIsPreserved_IsRefused(bool storedPreserve, bool preserve, string startupType)
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", PreserveServiceState = storedPreserve };
            var options = new UpdateServiceOptions { PreserveServiceState = preserve, ServiceStartType = startupType };

            // Act
            var result = _validator.ValidateUpdate(options, existing, out var merged);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UpdateStartupTypeWhilePreserved, "Svc"), result.Message);
            Assert.Null(merged);
        }

        /// <summary>
        /// Checks that a startup type is applied when the same command turns off preserving the service state.
        /// </summary>
        [Fact]
        public void ValidateUpdate_StartupTypeWithPreservedStateTurnedOff_IsApplied()
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", PreserveServiceState = true };
            var options = new UpdateServiceOptions { DisablePreserveServiceState = true, ServiceStartType = nameof(ServiceStartType.Disabled) };

            // Act
            var result = _validator.ValidateUpdate(options, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.False(merged.PreserveServiceState);
            Assert.Equal((int)ServiceStartType.Disabled, merged.StartupType);
        }

        /// <summary>
        /// Checks that a merged configuration that breaks a rule is not handed to the caller.
        /// </summary>
        [Fact]
        public void ValidateUpdate_RuleBroken_ReturnsNoMergedConfiguration()
        {
            // Arrange
            var invalid = new ValidationResult();
            invalid.Errors.Add("refused");
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(invalid);
            var options = new UpdateServiceOptions { ServiceDescription = "New" };

            // Act
            var result = _validator.ValidateUpdate(options, new ServiceDto { Name = "Svc", ExecutablePath = "app.exe" }, out var merged);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal("refused", result.Message);
            Assert.Null(merged);
        }

        /// <summary>
        /// Checks that a password of spaces is refused under Local System too: spaces can be part of a password.
        /// </summary>
        [Fact]
        public void ValidateUpdate_WhitespacePasswordForLocalSystem_IsRefused()
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", RunAsLocalSystem = true };

            // Act
            var result = _validator.ValidateUpdate(new UpdateServiceOptions { Password = "   " }, existing, out var merged);

            // Assert
            Assert.Equal(string.Format(Strings.Msg_UpdatePasswordWithoutUser, "Svc"), result.Message);
            Assert.Null(merged);
        }

        /// <summary>
        /// Checks that a blank startup type, which asks for the default, is not refused while the service state is preserved.
        /// </summary>
        /// <param name="blank">The given startup type.</param>
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void ValidateUpdate_BlankStartupTypeWhileStateIsPreserved_IsAccepted(string blank)
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", PreserveServiceState = true };

            // Act
            var result = _validator.ValidateUpdate(new UpdateServiceOptions { ServiceStartType = blank }, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.True(merged.PreserveServiceState);
        }

        /// <summary>
        /// Checks that the first pair of conflicting switches is the one that is reported.
        /// </summary>
        [Fact]
        public void ValidateUpdate_TwoConflicts_ReportsTheFirst()
        {
            // Arrange
            var options = new UpdateServiceOptions { EnableConsoleUI = true, DisableConsoleUI = true, EnableDebugLogs = true, DisableDebug = true };

            // Act
            var result = _validator.ValidateUpdate(options, new ServiceDto { Name = "Svc" }, out _);

            // Assert
            Assert.Equal(string.Format(Strings.Msg_UpdateConflictingFlags, "--enableConsoleUI", "--disableConsoleUI"), result.Message);
        }

        /// <summary>
        /// Checks that a password left in the record of a Local System service is not reused when an account is given, even if
        /// the record still names that account.
        /// </summary>
        [Fact]
        public void ValidateUpdate_AccountLeftInALocalSystemRecord_DoesNotReuseItsPassword()
        {
            // Arrange
            AcceptEveryConfiguration();
            var existing = new ServiceDto { Name = "Svc", ExecutablePath = "app.exe", RunAsLocalSystem = true, UserAccount = @".\old", Password = "stale" };

            // Act
            var result = _validator.ValidateUpdate(new UpdateServiceOptions { User = @".\old" }, existing, out var merged);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Null(merged.Password);
        }

        /// <summary>
        /// Checks that <c>install</c> passes a text option of spaces on as it was given; only <c>update</c> clears it.
        /// </summary>
        [Fact]
        public void Validate_WhitespaceText_IsPassedOnAsGiven()
        {
            // Arrange
            ServiceDto validated = null;
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback((ServiceDto dto, string a, string b, bool c) => validated = dto)
                .Returns(new ValidationResult());
            var options = CreateValidOptions();
            options.ProcessParameters = "   ";

            // Act
            _validator.Validate(options);

            // Assert
            Assert.Equal("   ", validated.Parameters);
        }

        /// <summary>
        /// Makes the validation rules accept every configuration.
        /// </summary>
        private void AcceptEveryConfiguration()
        {
            _rulesMock.Setup(r => r.Validate(It.IsAny<ServiceDto>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(new ValidationResult());
        }

        #endregion

        #region Helper Generation Utilities

        private InstallServiceOptions CreateValidOptions()
        {
            return new InstallServiceOptions
            {
                ServiceName = "TestService",
                ServiceDisplayName = "Test Display Name",
                ServiceDescription = "Test Description",
                ProcessPath = @"C:\App\service.exe",
                StartupDirectory = @"C:\App",
                ProcessParameters = "--run",
                ServiceStartType = "Automatic",
                ProcessPriority = "Normal",
                RotationSize = "1048576",
                DateRotationType = "Daily",
                MaxRotations = "5",
                HeartbeatInterval = "30",
                MaxFailedChecks = "3",
                RecoveryAction = "RestartProcess",
                MaxRestartAttempts = "3",
                PreLaunchTimeout = "60",
                PreLaunchRetryAttempts = "2",
                StartTimeout = "15",
                StopTimeout = "15",
                PreStopTimeout = "10"
            };
        }

        #endregion
    }
}
