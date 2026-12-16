using Moq;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Resources;
using Servy.Core.UnitTests.Helpers;
using Servy.Core.UnitTests.Logging;
using Servy.Core.Validation;
using Servy.Testing;
using System.Globalization;

namespace Servy.Core.UnitTests.Validation
{
    [Collection(LoggerCollection.Name)]
    public class ServiceValidationRulesTests
    {
        private readonly Mock<IProcessHelper> _processHelperMock;
        private readonly ServiceValidationRules _sut;

        public ServiceValidationRulesTests()
        {
            _processHelperMock = new Mock<IProcessHelper>();

            // Setup the mock to simulate ValidatePath logic.
            // It returns true for typical valid paths and false for the intentionally bad ones used in these tests.
            _processHelperMock.Setup(p => p.ValidatePath(It.IsAny<string?>(), It.IsAny<bool>()))
                .Returns((string? path, bool isFile) =>
                {
                    if (string.IsNullOrWhiteSpace(path)) return false;
                    if (path.Contains("invalid") || path.Contains("bad")) return false;
                    return true;
                });

            _sut = new ServiceValidationRules(_processHelperMock.Object);
        }

        [Fact]
        public void Constructor_NullProcessHelper_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new ServiceValidationRules(null!));
            Assert.Equal("processHelper", ex.ParamName);
        }

        [Fact]
        public void Validate_NullDto_ReturnsError()
        {
            // Arrange & Act
            var result = _sut.Validate(null);

            // Assert
            Assert.Contains(Strings.Msg_ValidationError, result.Errors);
        }

        [Theory]
        [InlineData("", "C:\\path.exe", nameof(Strings.Msg_ServiceNameRequired))]
        [InlineData(null, "C:\\path.exe", nameof(Strings.Msg_ServiceNameRequired))]
        [InlineData("   ", "C:\\path.exe", nameof(Strings.Msg_ServiceNameRequired))]
        [InlineData("Name", "", nameof(Strings.Msg_ExecutablePathRequired))]
        [InlineData("Name", null, nameof(Strings.Msg_ExecutablePathRequired))]
        [InlineData("Name", "   ", nameof(Strings.Msg_ExecutablePathRequired))]
        public void Validate_MissingVitalFields_ReturnsSpecificValidationErrorAndStopsValidation(string? name, string? path, string expectedResourceKey)
        {
            // Arrange
            var dto = new ServiceDto { Name = name!, ExecutablePath = path! };

            // Resolve the expected error string dynamically from resources based on the key
            var expectedError = typeof(Strings)
                .GetProperty(expectedResourceKey, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                ?.GetValue(null) as string;

            Assert.NotNull(expectedError);

            // Act
            var result = _sut.Validate(dto);

            // Assert: the guard returns immediately, so this is the only error reported
            Assert.Single(result.Errors);
            Assert.Contains(expectedError, result.Errors);
        }

        [Fact]
        public void Validate_InvalidServiceName_ReturnsErrorAndStopsValidation()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.Name = "invalid/service/name";

            // Also set other invalid fields to ensure validation stops early
            dto.Description = new string('C', AppConfig.MaxDescriptionLength + 1);

            var (_, expectedErrorMsg) = Core.Helpers.Helper.IsServiceNameValid(dto.Name);

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Single(result.Errors);
            Assert.Contains(expectedErrorMsg, result.Errors);
        }

        [Theory]
        [InlineData("Servy")]
        [InlineData("servy")]
        [InlineData("SERVY")]
        public void Validate_NameReservedForTheServyHost_ReturnsOnlyTheReservedNameError(string name)
        {
            // Arrange: install and import both run these rules; the Servy host service (Servy.Host.exe) owns the name
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.Name = name;
            dto.Description = new string('C', AppConfig.MaxDescriptionLength + 1);

            // Act
            var result = _sut.Validate(dto, importMode: true);

            // Assert: the guard returns immediately
            Assert.Equal(new[] { string.Format(Strings.Msg_ServiceNameReservedForServyHost, name) }, result.Errors);
        }

        [Theory]
        [InlineData("ServyApp")]
        [InlineData("My Servy")]
        [InlineData("Servy.Host")]
        public void Validate_NameThatOnlyContainsServy_IsNotReserved(string name)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.Name = name;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.DoesNotContain(string.Format(Strings.Msg_ServiceNameReservedForServyHost, name), result.Errors);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Validate_InvalidCpuAffinity_ReturnsError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.CpuAffinity = "invalid_affinity_spec";

            AffinityHelper.ValidateAffinity(dto.CpuAffinity, out string? expectedErrorMessage);
            Assert.NotNull(expectedErrorMessage);

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(expectedErrorMessage, result.Errors);
        }

        [Fact]
        public void Validate_ExceedingDisplayNameLength_ReturnsError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.DisplayName = new string('C', AppConfig.MaxDisplayNameLength + 1);

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Single(result.Errors);
            Assert.Contains(string.Format(Strings.Msg_DisplayNameLengthReached, AppConfig.MaxDisplayNameLength), result.Errors);
        }

        [Fact]
        public void Validate_ExceedingDescriptionLength_ReturnsError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.Description = new string('C', AppConfig.MaxDescriptionLength + 1);

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Single(result.Errors);
            Assert.Contains(string.Format(Strings.Msg_DescriptionLengthReached, AppConfig.MaxDescriptionLength), result.Errors);
        }

        [Theory]
        [InlineData(nameof(ServiceDto.Parameters), nameof(Strings.Label_Parameters))]
        [InlineData(nameof(ServiceDto.PreLaunchParameters), nameof(Strings.Label_PreLaunchParameters))]
        [InlineData(nameof(ServiceDto.PostLaunchParameters), nameof(Strings.Label_PostLaunchParameters))]
        [InlineData(nameof(ServiceDto.PreStopParameters), nameof(Strings.Label_PreStopParameters))]
        [InlineData(nameof(ServiceDto.PostStopParameters), nameof(Strings.Label_PostStopParameters))]
        [InlineData(nameof(ServiceDto.FailureProgramParameters), nameof(Strings.Label_FailureProgramParameters))]
        public void Validate_ExceedingParametersLength_ReturnsErrorForField(string propertyName, string resourceLabelKey)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            var oversizedValue = new string('C', AppConfig.MaxArgumentLength + 1);

            // Set value via property reflection
            typeof(ServiceDto)
                .GetProperty(propertyName)
                ?.SetValue(dto, oversizedValue);

            // Get static property value from resource class
            var expectedLabel = typeof(Strings)
                .GetProperty(resourceLabelKey, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                ?.GetValue(null) as string;

            Assert.NotNull(expectedLabel);

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Single(result.Errors);
            Assert.Contains(string.Format(Strings.Msg_ArgumentsLengthReachedForField, expectedLabel, AppConfig.MaxArgumentLength), result.Errors);
        }

        [Fact]
        public void Validate_LengthsExactlyAtTheirCaps_ReturnsValid()
        {
            // Arrange: every capped text field at exactly its limit
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.DisplayName = new string('C', AppConfig.MaxDisplayNameLength);
            dto.Description = new string('C', AppConfig.MaxDescriptionLength);
            var atCap = new string('C', AppConfig.MaxArgumentLength);
            dto.Parameters = atCap;
            dto.PreLaunchParameters = atCap;
            dto.PostLaunchParameters = atCap;
            dto.PreStopParameters = atCap;
            dto.PostStopParameters = atCap;
            dto.FailureProgramParameters = atCap;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.True(result.IsValid, string.Join(", ", result.Errors));
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Validate_InvalidPaths_ReturnsErrors()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.ExecutablePath = "invalid|path";
            dto.StartupDirectory = "invalid:dir";
            dto.StdoutPath = "invalid>out";
            dto.StderrPath = "invalid>err";

            string invalidWrapper = @"C:\invalid\wrapper.exe";   // matched by the ctor stub's "invalid" rule

            // Act
            var result = _sut.Validate(dto, invalidWrapper);

            // Assert
            Assert.Contains(Strings.Msg_InvalidPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidWrapperExePath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidStartupDirectory, result.Errors);
            Assert.Contains(Strings.Msg_InvalidStdoutPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidStderrPath, result.Errors);
        }

        [Fact]
        public void Validate_ReflectedServicePath_WhenErrorResourceKeyIsProvided_ResolvesLocalizedResourceError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.StartupDirectory = "invalid|dir";

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(Strings.Msg_InvalidStartupDirectory, result.Errors);
        }

        [Fact]
        public void Validate_InvalidTimeoutsAndRotation_ReturnsErrors()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.StartTimeout = AppConfig.MinStartTimeout - 1;
            dto.StopTimeout = AppConfig.MaxStopTimeout + 1;
            dto.RotationSize = AppConfig.MinRotationSize - 1;
            dto.MaxRotations = AppConfig.MaxMaxRotations + 1;
            dto.HeartbeatUrlTimeoutSeconds = AppConfig.MaxHeartbeatUrlTimeoutSeconds + 1;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(string.Format(Strings.Msg_InvalidStartTimeout, AppConfig.MinStartTimeout, AppConfig.MaxStartTimeout), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidStopTimeout, AppConfig.MinStopTimeout, AppConfig.MaxStopTimeout), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidRotationSize, AppConfig.MinRotationSize, AppConfig.MaxRotationSize), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidMaxRotations, AppConfig.MinMaxRotations, AppConfig.MaxMaxRotations), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidHeartbeatUrlTimeout, AppConfig.MinHeartbeatUrlTimeoutSeconds, AppConfig.MaxHeartbeatUrlTimeoutSeconds), result.Errors);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [InlineData(null)]
        public void Validate_HealthMonitoringRanges_OutOfBounds_ReturnsErrors_RegardlessOfMonitoringFlag(bool? enableMonitoringState)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();

            // UNCONDITIONAL BOUNDS: Explicitly check various flag states to pin down
            // the invariant range validation contract of the core validation engine.
            dto.EnableHealthMonitoring = enableMonitoringState;

            dto.HeartbeatInterval = AppConfig.MinHeartbeatInterval - 1;
            dto.MaxFailedChecks = AppConfig.MaxMaxFailedChecks + 1;
            dto.MaxRestartAttempts = AppConfig.MinMaxRestartAttempts - 1;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(string.Format(Strings.Msg_InvalidHeartbeatInterval, AppConfig.MinHeartbeatInterval, AppConfig.MaxHeartbeatInterval), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidMaxFailedChecks, AppConfig.MinMaxFailedChecks, AppConfig.MaxMaxFailedChecks), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidMaxRestartAttempts, AppConfig.MinMaxRestartAttempts, AppConfig.MaxMaxRestartAttempts), result.Errors);
        }

        [Fact]
        public void Validate_Credentials_PasswordsMismatch_ReturnsError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "Admin";
            dto.Password = "Secret123";

            // Act
            var result = _sut.Validate(dto, confirmPassword: "WrongPassword");

            // Assert
            Assert.Contains(Strings.Msg_PasswordsDontMatch, result.Errors);
        }

        [Fact]
        public void Validate_Credentials_PasswordsDifferOnlyByCase_ReturnsOnlyTheMismatchError()
        {
            // Arrange
            // An account shape that makes ValidateCredentials throw, so a logon check that runs
            // after the mismatch would add a second error.
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Secret123";

            // Act
            var result = _sut.Validate(dto, confirmPassword: "SECRET123");

            // Assert
            // The ordinal comparison reports the mismatch, and the else arm skips the logon check.
            Assert.Equal(new[] { Strings.Msg_PasswordsDontMatch }, result.Errors);
        }

        [Fact]
        public void Validate_Credentials_RunAsLocalSystemNotSet_StillValidatesTheAccount()
        {
            // Arrange: null is not LocalSystem, so the account is checked
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = null;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Password123!";

            // Act
            var result = _sut.Validate(dto, confirmPassword: "Password123!");

            // Assert
            Assert.Single(result.Errors);
            Assert.Equal(Strings.Msg_CredentialInvalidUsernameFormat, result.Errors[0]);
        }

        [Fact]
        public void Validate_Credentials_NullPasswordWithEmptyConfirmation_IsNotAMismatch()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = null;

            // Act
            var result = _sut.Validate(dto, confirmPassword: string.Empty);

            // Assert: the comparison passed, so the account check ran and is the only error
            Assert.DoesNotContain(Strings.Msg_PasswordsDontMatch, result.Errors);
            Assert.Single(result.Errors);
            Assert.Equal(Strings.Msg_CredentialInvalidUsernameFormat, result.Errors[0]);
        }

        [Fact]
        public void Validate_Credentials_PasswordSetWithEmptyConfirmation_ReturnsOnlyTheMismatchError()
        {
            // Arrange
            // A typed password and a blank Confirm box (the desktop app passes "" for an untouched field).
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Secret123";

            // Act
            var result = _sut.Validate(dto, confirmPassword: string.Empty);

            // Assert
            // "" is compared, not skipped (#4400), so the mismatch is the only error and the logon check does not run.
            Assert.Equal(new[] { Strings.Msg_PasswordsDontMatch }, result.Errors);
        }

        [Fact]
        public void Validate_Credentials_NoConfirmationField_SkipsTheCompareAndValidatesTheAccount()
        {
            // Arrange
            // The CLI install path: a user account and password, and no confirmation field (confirmPassword left null).
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Secret123";

            // Act
            var result = _sut.Validate(dto);

            // Assert
            // null means "no confirmation field": no mismatch is reported and the account check is what runs.
            Assert.DoesNotContain(Strings.Msg_PasswordsDontMatch, result.Errors);
            Assert.Single(result.Errors);
            Assert.Equal(Strings.Msg_CredentialInvalidUsernameFormat, result.Errors[0]);
        }

        [Fact]
        public void Validate_Credentials_NativeValidationFailure_SurfacesExceptionMessageInResult()
        {
            // Arrange: Configure non-LocalSystem credentials with an invalid account string format
            // to force NativeMethodsHelpers.ValidateCredentials to throw an ArgumentException.
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Password123!";

            // Act: Pass matching confirmPassword to bypass password mismatch check and execute ValidateCredentials
            var result = _sut.Validate(dto, confirmPassword: "Password123!");

            // Assert: Verify the exception message thrown by NativeMethodsHelpers.ValidateCredentials
            // was caught by the catch block and surfaced in result.Errors.
            Assert.False(result.IsValid);
            Assert.Single(result.Errors);
            Assert.Equal(Strings.Msg_CredentialInvalidUsernameFormat, result.Errors[0]);
        }

        [Fact]
        public void Validate_InvalidEnvVarsAndDependencies_ReturnsErrors()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.EnvironmentVariables = "INVALID_VAR"; // Missing '=' -> Triggers Strings.Msg_EnvironmentVariableMissingEquals
            dto.ServiceDependencies = "MissingDep?"; // '?' is illegal -> Triggers Strings.Msg_InvalidServiceDependencyName

            // Act
            var result = _sut.Validate(dto);

            // Assert
            // 1. Verify environment variable syntax validation error
            Assert.Contains(string.Format(Strings.Msg_EnvironmentVariableMissingEquals, 1), result.Errors);

            // 2. Verify service dependency regex character validation error
            Assert.Contains(string.Format(Strings.Msg_InvalidServiceDependencyName, "MissingDep?"), result.Errors);
        }

        [Fact]
        public void Validate_PreLaunch_InvalidSettings_ReturnsErrors()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.PreLaunchExecutablePath = "invalid|path";
            dto.PreLaunchStartupDirectory = "invalid|dir";
            dto.PreLaunchEnvironmentVariables = "INVALID_VAR"; // Missing '=' -> Triggers Strings.Msg_EnvironmentVariableMissingEquals
            dto.PreLaunchTimeoutSeconds = AppConfig.MaxPreLaunchTimeoutSeconds + 1;
            dto.PreLaunchRetryAttempts = AppConfig.MinPreLaunchRetryAttempts - 1;
            dto.PreLaunchStdoutPath = "invalid>out";
            dto.PreLaunchStderrPath = "invalid>err";

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(Strings.Msg_InvalidPreLaunchPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPreLaunchStartupDirectory, result.Errors);
            Assert.Contains(string.Format(Strings.Msg_EnvironmentVariableMissingEquals, 1), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidPreLaunchTimeout, AppConfig.MinPreLaunchTimeoutSeconds, AppConfig.MaxPreLaunchTimeoutSeconds), result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidPreLaunchRetryAttempts, AppConfig.MinPreLaunchRetryAttempts, AppConfig.MaxPreLaunchRetryAttempts), result.Errors);
            Assert.Contains(Strings.Msg_InvalidPreLaunchStdoutPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPreLaunchStderrPath, result.Errors);
        }

        [Fact]
        public void Validate_Hooks_InvalidPaths_ReturnsErrors()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.FailureProgramPath = "bad|path";
            dto.FailureProgramStartupDirectory = "bad|dir";
            dto.PostLaunchExecutablePath = "bad|path";
            dto.PostLaunchStartupDirectory = "bad|dir";
            dto.PreStopExecutablePath = "bad|path";
            dto.PreStopStartupDirectory = "bad|dir";
            dto.PreStopTimeoutSeconds = AppConfig.MaxPreStopTimeoutSeconds + 1;
            dto.PostStopExecutablePath = "bad|path";
            dto.PostStopStartupDirectory = "bad|dir";

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.Contains(Strings.Msg_InvalidFailureProgramPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidFailureProgramStartupDirectory, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPostLaunchPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPostLaunchStartupDirectory, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPreStopPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPreStopStartupDirectory, result.Errors);
            Assert.Contains(string.Format(Strings.Msg_InvalidPreStopTimeout, AppConfig.MinPreStopTimeoutSeconds, AppConfig.MaxPreStopTimeoutSeconds), result.Errors);
            Assert.Contains(Strings.Msg_InvalidPostStopPath, result.Errors);
            Assert.Contains(Strings.Msg_InvalidPostStopStartupDirectory, result.Errors);
        }

        [Theory]
        [InlineData("not-a-url")]
        [InlineData("C:\\local\\path\\instead\\of\\web\\url")]
        [InlineData("ftp://hc-ping.com/your-uuid")]
        [InlineData("mailto:alert@hc-ping.com")]
        [InlineData("http://")]
        public void Validate_InvalidHeartbeatUrlFormat_ReturnsValidationError(string malformedUrl)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.HeartbeatUrl = malformedUrl;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.False(result.IsValid);
            Assert.Contains(Strings.Msg_InvalidHeartbeatUrl, result.Errors);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Validate_HeartbeatUrl_NullOrWhitespace_IsConsideredOptionalAndValid(string? omittedUrl)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.HeartbeatUrl = omittedUrl;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.True(result.IsValid);
            Assert.DoesNotContain(Strings.Msg_InvalidHeartbeatUrl, result.Errors);
        }

        [Theory]
        [InlineData("http://hc-ping.com/your-uuid")]
        [InlineData("https://hc-ping.com/your-uuid")]
        [InlineData("https://127.0.0.1:8080/ping")]
        [InlineData("https://localhost/health?service=servy")]
        public void Validate_WellFormedAbsoluteWebHeartbeatUrl_ReturnsValid(string validUrl)
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.HeartbeatUrl = validUrl;

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Validate_PerfectDto_ReturnsValid()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();

            // Act
            var result = _sut.Validate(dto);

            // Assert
            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Validate_ImportMode_SkipsCredentialValidation()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "Admin";
            dto.Password = "Secret123";

            // Act
            var result = _sut.Validate(dto, confirmPassword: "WrongPassword", importMode: true);

            // Assert
            Assert.DoesNotContain(Strings.Msg_PasswordsDontMatch, result.Errors);
        }

        [Fact]
        public void Validate_Credentials_NativeValidationFailure_LogsTheEnglishMessage()
        {
            // Arrange: the account shape that makes NativeMethodsHelpers.ValidateCredentials throw
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Password123!";
            var english = Strings.ResourceManager.GetString(nameof(Strings.Msg_CredentialInvalidUsernameFormat), CultureInfo.InvariantCulture);

            // Act
            var (result, log) = LogCapture.Run(() => _sut.Validate(dto, confirmPassword: "Password123!"));

            // Assert: the dialog gets the display-language message, the log line the English text
            Assert.Equal(new[] { Strings.Msg_CredentialInvalidUsernameFormat }, result.Errors);
            Assert.Contains($"Credential validation failed | Exception: ArgumentException: {english}", log);
        }

        [Fact]
        public void Validate_ImportMode_SkipsNativeCredentialValidation()
        {
            // Arrange: the account shape that Validate_Credentials_NativeValidationFailure_SurfacesExceptionMessageInResult
            // proves drives NativeMethodsHelpers.ValidateCredentials to throw.
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.RunAsLocalSystem = false;
            dto.UserAccount = "InvalidAccountFormatWithoutPrefix";
            dto.Password = "Password123!";

            // Act: confirmPassword is left null, which is what every production import path passes
            // (ServiceDtoImportValidator and both ServiceConfigurationValidator call sites). With it null
            // the password comparison is inert, so ValidateCredentials is the only thing importMode suppresses.
            var result = _sut.Validate(dto, importMode: true);

            // Assert: no logon round trip was attempted, so no credential error surfaced.
            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void Validate_TimeoutsAndRotation_ExactMinAndMaxBoundaries_ReturnsValid()
        {
            // Arrange: Create two DTOs, one with all timeout and rotation values set to their minimum inclusive bounds,
            // and one set to their maximum inclusive bounds.
            var minDto = ServiceDtoFactory.CreateValidValidationBase();
            minDto.StartTimeout = AppConfig.MinStartTimeout;
            minDto.StopTimeout = AppConfig.MinStopTimeout;
            minDto.RotationSize = AppConfig.MinRotationSize;
            minDto.MaxRotations = AppConfig.MinMaxRotations;
            minDto.HeartbeatUrlTimeoutSeconds = AppConfig.MinHeartbeatUrlTimeoutSeconds;

            var maxDto = ServiceDtoFactory.CreateValidValidationBase();
            maxDto.StartTimeout = AppConfig.MaxStartTimeout;
            maxDto.StopTimeout = AppConfig.MaxStopTimeout;
            maxDto.RotationSize = AppConfig.MaxRotationSize;
            maxDto.MaxRotations = AppConfig.MaxMaxRotations;
            maxDto.HeartbeatUrlTimeoutSeconds = AppConfig.MaxHeartbeatUrlTimeoutSeconds;

            // Act
            var minResult = _sut.Validate(minDto);
            var maxResult = _sut.Validate(maxDto);

            // Assert
            Assert.True(minResult.IsValid, $"Validation failed for inclusive minimum boundary values: {string.Join(", ", minResult.Errors)}");
            Assert.Empty(minResult.Errors);

            Assert.True(maxResult.IsValid, $"Validation failed for inclusive maximum boundary values: {string.Join(", ", maxResult.Errors)}");
            Assert.Empty(maxResult.Errors);
        }

        [Fact]
        public void Validate_HealthAndLifecycleTimeouts_ExactMinAndMaxBoundaries_ReturnsValid()
        {
            // Arrange: Test inclusive min/max bounds for health monitoring and lifecycle hook timeouts/retries
            var minDto = ServiceDtoFactory.CreateValidValidationBase();
            minDto.HeartbeatInterval = AppConfig.MinHeartbeatInterval;
            minDto.MaxFailedChecks = AppConfig.MinMaxFailedChecks;
            minDto.MaxRestartAttempts = AppConfig.MinMaxRestartAttempts;
            minDto.PreLaunchTimeoutSeconds = AppConfig.MinPreLaunchTimeoutSeconds;
            minDto.PreLaunchRetryAttempts = AppConfig.MinPreLaunchRetryAttempts;
            minDto.PreStopTimeoutSeconds = AppConfig.MinPreStopTimeoutSeconds;

            var maxDto = ServiceDtoFactory.CreateValidValidationBase();
            maxDto.HeartbeatInterval = AppConfig.MaxHeartbeatInterval;
            maxDto.MaxFailedChecks = AppConfig.MaxMaxFailedChecks;
            maxDto.MaxRestartAttempts = AppConfig.MaxMaxRestartAttempts;
            maxDto.PreLaunchTimeoutSeconds = AppConfig.MaxPreLaunchTimeoutSeconds;
            maxDto.PreLaunchRetryAttempts = AppConfig.MaxPreLaunchRetryAttempts;
            maxDto.PreStopTimeoutSeconds = AppConfig.MaxPreStopTimeoutSeconds;

            // Act
            var minResult = _sut.Validate(minDto);
            var maxResult = _sut.Validate(maxDto);

            // Assert
            Assert.True(minResult.IsValid, $"Validation failed for inclusive minimum health/lifecycle boundary values: {string.Join(", ", minResult.Errors)}");
            Assert.Empty(minResult.Errors);

            Assert.True(maxResult.IsValid, $"Validation failed for inclusive maximum health/lifecycle boundary values: {string.Join(", ", maxResult.Errors)}");
            Assert.Empty(maxResult.Errors);
        }

        [Fact]
        public void Validate_SkipPathExistenceChecks_PathsThatDoNotExist_ReturnsValidAndAsksNothingAboutExistence()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.ExecutablePath = "D:\\NotDeployed\\invalid-app.exe";
            dto.StartupDirectory = "D:\\NotDeployed\\invalid-dir";
            _processHelperMock.Setup(p => p.ResolvePath(It.IsAny<string?>())).Returns((string? path) => path);

            // Act
            var strict = _sut.Validate(dto, wrapperExePath: null, confirmPassword: null, importMode: true, skipPathExistenceChecks: false);
            _processHelperMock.Invocations.Clear();
            var skipped = _sut.Validate(dto, wrapperExePath: null, confirmPassword: null, importMode: true, skipPathExistenceChecks: true);

            // Assert
            Assert.Contains(Strings.Msg_InvalidPath, strict.Errors);
            Assert.Contains(Strings.Msg_InvalidStartupDirectory, strict.Errors);
            Assert.True(skipped.IsValid, string.Join(", ", skipped.Errors));
            _processHelperMock.Verify(p => p.ValidatePath(It.IsAny<string?>(), It.IsAny<bool>()), Times.Never);
            _processHelperMock.Verify(p => p.ResolvePath(dto.ExecutablePath), Times.Once);
            _processHelperMock.Verify(p => p.ResolvePath(dto.StartupDirectory), Times.Once);
        }

        [Fact]
        public void Validate_SkipPathExistenceChecks_PathThatDoesNotResolve_StillReturnsItsError()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.ExecutablePath = "relative\\app.exe";
            _processHelperMock.Setup(p => p.ResolvePath(It.IsAny<string?>())).Returns((string? path) => path);
            _processHelperMock.Setup(p => p.ResolvePath("relative\\app.exe")).Throws(new InvalidOperationException("relative"));

            // Act
            var result = _sut.Validate(dto, wrapperExePath: null, confirmPassword: null, importMode: true, skipPathExistenceChecks: true);

            // Assert
            Assert.Equal(new[] { Strings.Msg_InvalidPath }, result.Errors);
        }

        [Fact]
        public void Validate_FourArgumentOverload_ChecksThatPathsExist()
        {
            // Arrange
            var dto = ServiceDtoFactory.CreateValidValidationBase();
            dto.ExecutablePath = "D:\\NotDeployed\\invalid-app.exe";

            // Act
            var result = _sut.Validate(dto, importMode: true);

            // Assert
            Assert.Equal(new[] { Strings.Msg_InvalidPath }, result.Errors);
            _processHelperMock.Verify(p => p.ResolvePath(It.IsAny<string?>()), Times.Never);
        }
    }
}
