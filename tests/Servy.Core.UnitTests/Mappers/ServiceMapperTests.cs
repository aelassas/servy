using Moq;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Mappers;
using Servy.Core.Services;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Servy.Core.UnitTests.Mappers
{
    public class ServiceMapperTests
    {
        private readonly Mock<IServiceManager> _serviceManagerMock;

        public ServiceMapperTests()
        {
            _serviceManagerMock = new Mock<IServiceManager>();
        }

        [Fact]
        public void ToDomain_WhenDtoIsNull_ThrowsArgumentNullException()
        {
            // Arrange
            ServiceDto nullDto = null;

            // Act & Assert
            var exception = Assert.Throws<ArgumentNullException>(() =>
                ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, nullDto)
            );

            // Verify the parameter name in the exception matches the code
            Assert.Equal("dto", exception.ParamName);
        }

        [Fact]
        public void ToDomain_CoversEveryMappedProperty()
        {
            // Arrange
            // DTO-only persistence fields with no domain counterpart. The restart attempts counter is runtime state
            // only the wrapper reads and writes, through the Servy host. DecryptionFailed is the outcome of one
            // read rather than a stored value: the repository sets it when a sensitive field will not decrypt, and
            // it is neither a column nor part of the configuration (#7348); LegacyEncryptionBlocked qualifies it (#7816).
            var excluded = new[]
            {
                nameof(ServiceDto.Id), nameof(ServiceDto.PreviousStopTimeout),
                nameof(ServiceDto.RestartAttempts), nameof(ServiceDto.RestartAttemptsUpdatedAtTicks),
                nameof(ServiceDto.DecryptionFailed), nameof(ServiceDto.LegacyEncryptionBlocked),
            };

            var domainProperties = typeof(Core.Domain.Service)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToHashSet();

            // Act & Assert
            foreach (var dtoProperty in TestReflection.GetMappedProperties<ServiceDto>(excluded))
            {
                Assert.True(domainProperties.Contains(dtoProperty.Name),
                    $"ServiceDto.{dtoProperty.Name} has no domain counterpart. Add it to ToDomain, " +
                    $"or to the excluded list above if it is deliberately persistence-only.");
            }
        }

        [Theory]
        [InlineData(true, (int)ServiceStartType.AutomaticDelayedStart, ServiceStartType.AutomaticDelayedStart)]
        [InlineData(true, (int)ServiceStartType.Manual, ServiceStartType.Automatic)]
        [InlineData(false, null, ServiceStartType.Automatic)]
        public void ToDomain_MapsPreserveServiceStateAndThePreservedStartupType(bool preserve, int? preservedStartupType, ServiceStartType expected)
        {
            // Arrange (#8384)
            var dto = new ServiceDto { Name = "S", ExecutablePath = @"C:\app.exe", PreserveServiceState = preserve, PreservedStartupType = preservedStartupType };

            // Act
            var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert
            Assert.Equal(preserve, service.PreserveServiceState);
            Assert.Equal(expected, service.PreservedStartupType);
        }

        [Fact]
        public void ToDomain_MapsAllPropertiesCorrectly()
        {
            // Arrange
            var dto = CreateFullyPopulatedDto();

            // Act
            var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert
            Assert.Equal(dto.Name, service.Name);
            Assert.Equal(dto.DisplayName, service.DisplayName);
            Assert.Equal(dto.Description, service.Description);
            Assert.Equal(dto.ExecutablePath, service.ExecutablePath);
            Assert.Equal(dto.StartupDirectory, service.StartupDirectory);
            Assert.Equal(dto.Parameters, service.Parameters);
            Assert.Equal((ServiceStartType)dto.StartupType, service.StartupType);
            Assert.Equal((ProcessPriority)dto.Priority, service.Priority);
            Assert.Equal(dto.CpuAffinity, service.CpuAffinity);
            Assert.Equal(dto.EnableConsoleUI, service.EnableConsoleUI);
            Assert.Equal(dto.StdoutPath, service.StdoutPath);
            Assert.Equal(dto.StderrPath, service.StderrPath);
            Assert.Equal(dto.EnableSizeRotation, service.EnableSizeRotation);
            Assert.Equal(dto.RotationSize, service.RotationSize);
            Assert.Equal(dto.EnableDateRotation, service.EnableDateRotation);
            Assert.Equal((DateRotationType)dto.DateRotationType, service.DateRotationType);
            Assert.Equal(dto.MaxRotations, service.MaxRotations);
            Assert.Equal(dto.UseLocalTimeForRotation, service.UseLocalTimeForRotation);
            Assert.Equal(dto.EnableDebugLogs, service.EnableDebugLogs);
            Assert.Equal(dto.EnableHealthMonitoring, service.EnableHealthMonitoring);
            Assert.Equal(dto.HeartbeatInterval, service.HeartbeatInterval);
            Assert.Equal(dto.MaxFailedChecks, service.MaxFailedChecks);
            Assert.Equal((RecoveryAction)dto.RecoveryAction, service.RecoveryAction);
            Assert.Equal(dto.RecoveryOnCleanExit, service.RecoveryOnCleanExit);
            Assert.Equal(dto.MaxRestartAttempts, service.MaxRestartAttempts);
            Assert.Equal(dto.HeartbeatUrl, service.HeartbeatUrl);
            Assert.Equal(dto.HeartbeatUrlTimeoutSeconds, service.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(dto.EnableHeartbeatUrlFlags, service.EnableHeartbeatUrlFlags);
            Assert.Equal(dto.FailureProgramPath, service.FailureProgramPath);
            Assert.Equal(dto.FailureProgramStartupDirectory, service.FailureProgramStartupDirectory);
            Assert.Equal(dto.FailureProgramParameters, service.FailureProgramParameters);
            Assert.Equal(dto.EnvironmentVariables, service.EnvironmentVariables);
            Assert.Equal(dto.AllowOverriddenRuntimeVars, service.AllowOverriddenRuntimeVars);
            Assert.Equal(dto.ServiceDependencies, service.ServiceDependencies);
            Assert.Equal(dto.RunAsLocalSystem, service.RunAsLocalSystem);
            Assert.Equal(dto.UserAccount, service.UserAccount);
            Assert.Equal(dto.Password, service.Password);
            Assert.Equal(dto.Pid, service.Pid);
            Assert.Equal(dto.ActiveStdoutPath, service.ActiveStdoutPath);
            Assert.Equal(dto.ActiveStderrPath, service.ActiveStderrPath);
            Assert.Equal(dto.PreLaunchExecutablePath, service.PreLaunchExecutablePath);
            Assert.Equal(dto.PreLaunchStartupDirectory, service.PreLaunchStartupDirectory);
            Assert.Equal(dto.PreLaunchParameters, service.PreLaunchParameters);
            Assert.Equal(dto.PreLaunchEnvironmentVariables, service.PreLaunchEnvironmentVariables);
            Assert.Equal(dto.PreLaunchStdoutPath, service.PreLaunchStdoutPath);
            Assert.Equal(dto.PreLaunchStderrPath, service.PreLaunchStderrPath);
            Assert.Equal(dto.PreLaunchTimeoutSeconds, service.PreLaunchTimeoutSeconds);
            Assert.Equal(dto.PreLaunchRetryAttempts, service.PreLaunchRetryAttempts);
            Assert.Equal(dto.PreLaunchIgnoreFailure, service.PreLaunchIgnoreFailure);
            Assert.Equal(dto.PostLaunchExecutablePath, service.PostLaunchExecutablePath);
            Assert.Equal(dto.PostLaunchStartupDirectory, service.PostLaunchStartupDirectory);
            Assert.Equal(dto.PostLaunchParameters, service.PostLaunchParameters);

            Assert.Equal(dto.StartTimeout, service.StartTimeout);
            Assert.Equal(dto.StopTimeout, service.StopTimeout);
            Assert.Equal(dto.PreStopExecutablePath, service.PreStopExecutablePath);
            Assert.Equal(dto.PreStopStartupDirectory, service.PreStopStartupDirectory);
            Assert.Equal(dto.PreStopParameters, service.PreStopParameters);
            Assert.Equal(dto.PreStopTimeoutSeconds, service.PreStopTimeoutSeconds);
            Assert.Equal(dto.PreStopLogAsError, service.PreStopLogAsError);
            Assert.Equal(dto.PostStopExecutablePath, service.PostStopExecutablePath);
            Assert.Equal(dto.PostStopStartupDirectory, service.PostStopStartupDirectory);
            Assert.Equal(dto.PostStopParameters, service.PostStopParameters);
        }

        [Fact]
        public void ToDomain_EachBooleanFlag_ReachesOnlyItsOwnDomainProperty()
        {
            // Arrange: raising one flag at a time makes a flag wired to the wrong source visible, which the
            // fully populated DTO cannot do while most of its flags share the value true
            var flags = typeof(ServiceDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(bool?)
                    && typeof(Core.Domain.Service).GetProperty(p.Name)?.PropertyType == typeof(bool))
                .ToList();
            Assert.True(flags.Count >= 12, $"Expected at least 12 mapped boolean flags, found {flags.Count}.");

            var misrouted = new List<string>();
            foreach (var raised in flags)
            {
                var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\app\service.exe" };
                foreach (var flag in flags)
                {
                    flag.SetValue(dto, flag == raised);
                }

                // Act
                var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

                // Assert (collected, so one failing run names every crossed pair)
                foreach (var flag in flags)
                {
                    var actual = (bool)typeof(Core.Domain.Service).GetProperty(flag.Name).GetValue(service);
                    if (actual != (flag == raised))
                    {
                        misrouted.Add($"With only {raised.Name} raised, Service.{flag.Name} was {actual}.");
                    }
                }
            }

            Assert.True(misrouted.Count == 0, string.Join(" ", misrouted));
        }

        [Fact]
        public void ToDomain_NullRepository_ThrowsArgumentNullException()
        {
            // Arrange
            var dto = new ServiceDto { Name = "MyService", ExecutablePath = @"C:\service.exe" };

            // Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => ServiceDtoMapper.ToDomain(null, dto));
            Assert.Equal("serviceManager", ex.ParamName);
        }

        [Fact]
        public void ToDomain_NullOptionalValues_UsesDefaultFallbacks()
        {
            // Arrange
            // Create a DTO with only the absolute required fields; all nullable fields are null
            var dto = new ServiceDto
            {
                Name = "MinimalService",
                ExecutablePath = @"C:\app\service.exe"
            };

            // Act
            var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert: Verify every fallback branch was hit correctly
            Assert.Equal(AppConfig.DefaultStartupType, service.StartupType);
            Assert.Equal(AppConfig.DefaultProcessPriority, service.Priority);
            Assert.False(service.EnableSizeRotation);
            Assert.Equal(AppConfig.DefaultRotationSizeMB, service.RotationSize);
            Assert.False(service.EnableDateRotation);
            Assert.Equal(AppConfig.DefaultDateRotationType, service.DateRotationType);
            Assert.Equal(AppConfig.DefaultMaxRotations, service.MaxRotations);
            Assert.Equal(AppConfig.DefaultUseLocalTimeForRotation, service.UseLocalTimeForRotation);
            Assert.False(service.EnableHealthMonitoring);
            Assert.Equal(AppConfig.DefaultHeartbeatInterval, service.HeartbeatInterval);
            Assert.Equal(AppConfig.DefaultMaxFailedChecks, service.MaxFailedChecks);
            Assert.Equal(AppConfig.DefaultRecoveryAction, service.RecoveryAction);
            Assert.Equal(AppConfig.DefaultMaxRestartAttempts, service.MaxRestartAttempts);
            Assert.True(service.RunAsLocalSystem);
            Assert.Equal(AppConfig.DefaultPreLaunchTimeoutSeconds, service.PreLaunchTimeoutSeconds);
            Assert.Equal(AppConfig.DefaultPreLaunchRetryAttempts, service.PreLaunchRetryAttempts);
            Assert.False(service.PreLaunchIgnoreFailure);
            Assert.False(service.EnableDebugLogs);
            Assert.Equal(AppConfig.DefaultStartTimeout, service.StartTimeout);
            Assert.Equal(AppConfig.DefaultStopTimeout, service.StopTimeout);
            Assert.Equal(AppConfig.DefaultPreStopTimeoutSeconds, service.PreStopTimeoutSeconds);
            Assert.False(service.PreStopLogAsError);
            Assert.Equal(AppConfig.DefaultEnableConsoleUI, service.EnableConsoleUI);
            Assert.Equal(AppConfig.DefaultRecoveryOnCleanExit, service.RecoveryOnCleanExit);
            Assert.Equal(string.Empty, service.DisplayName);
            Assert.Equal(AppConfig.DefaultHeartbeatUrlTimeoutSeconds, service.HeartbeatUrlTimeoutSeconds);
            Assert.Equal(AppConfig.DefaultEnableHeartbeatUrlFlags, service.EnableHeartbeatUrlFlags);
        }

        [Fact]
        public void ToDomain_OutOfRangeEnumIntegers_FallBackToTheirConfiguredDefaults()
        {
            // Arrange: 999 is not a member of any of the four enums, so ParseEnum must reject it
            var dto = CreateFullyPopulatedDto();
            dto.StartupType = 999;
            dto.Priority = 999;
            dto.DateRotationType = 999;
            dto.RecoveryAction = 999;

            // Act
            var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert: each property holds its configured default, not the raw cast of 999
            Assert.Equal(AppConfig.DefaultStartupType, service.StartupType);
            Assert.Equal(AppConfig.DefaultProcessPriority, service.Priority);
            Assert.Equal(AppConfig.DefaultDateRotationType, service.DateRotationType);
            Assert.Equal(AppConfig.DefaultRecoveryAction, service.RecoveryAction);
        }

        /// <summary>
        /// Verifies that a stored startup type of <see cref="ServiceStartType.Unknown"/> (0) falls back to the configured
        /// default (#8819): the value is a declared enum member, so the range check lets it through, but the Service
        /// Control Manager cannot install a service with it.
        /// </summary>
        [Fact]
        public void ToDomain_UnknownStartupType_FallsBackToTheConfiguredDefault()
        {
            // Arrange
            var dto = CreateFullyPopulatedDto();
            dto.StartupType = (int)ServiceStartType.Unknown;

            // Act
            var service = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert
            Assert.Equal(AppConfig.DefaultStartupType, service.StartupType);
        }

        [Fact]
        public void ToDomain_DoesNotMutateInputDto()
        {
            // Arrange: a fully populated DTO, so an overwrite or a clear is observable. A DTO left
            // at its constructed state makes the assertion below compare null to null, which stays
            // green even when the call to the mapper is deleted.
            var dto = CreateFullyPopulatedDto();

            var writableProperties = typeof(ServiceDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite)
                .ToList();

            var before = writableProperties.ToDictionary(p => p.Name, p => p.GetValue(dto));

            // Act
            _ = ServiceDtoMapper.ToDomain(_serviceManagerMock.Object, dto);

            // Assert: every property still holds exactly the value it held before the mapping
            foreach (var prop in writableProperties)
            {
                Assert.Equal(before[prop.Name], prop.GetValue(dto));
            }
        }

        /// <summary>
        /// Builds a <see cref="ServiceDto"/> with every mapped property populated, each value chosen
        /// so the hydration fallback would not produce it. Shared by the mapping test and the
        /// non-mutation test, which needs a populated DTO for an overwrite to be observable.
        /// <see cref="ServiceDto.PreserveServiceState"/> and <see cref="ServiceDto.PreservedStartupType"/> are left
        /// unset: turning preservation on makes the hydration overwrite <see cref="ServiceDto.StartupType"/>, so
        /// <see cref="ToDomain_MapsPreserveServiceStateAndThePreservedStartupType"/> covers those two on their own.
        /// </summary>
        private static ServiceDto CreateFullyPopulatedDto()
        {
            return new ServiceDto
            {
                Name = "MyService",
                DisplayName = "Custom Friendly Display Name",
                Description = "Test Service",
                ExecutablePath = @"C:\app\service.exe",
                StartupDirectory = @"C:\app",
                Parameters = "-arg1 -arg2",
                StartupType = (int)ServiceStartType.Manual,
                Priority = (int)ProcessPriority.BelowNormal,
                CpuAffinity = "0x1",
                EnableConsoleUI = true,
                StdoutPath = "stdout.log",
                StderrPath = "stderr.log",
                EnableSizeRotation = true,
                RotationSize = 4096,
                EnableDateRotation = true,
                DateRotationType = (int)DateRotationType.Weekly,
                MaxRotations = 5,
                UseLocalTimeForRotation = true,
                EnableDebugLogs = true,
                EnableHealthMonitoring = true,
                HeartbeatInterval = 90,
                MaxFailedChecks = 7,
                RecoveryAction = (int)RecoveryAction.None,
                RecoveryOnCleanExit = true,
                MaxRestartAttempts = 20,
                HeartbeatUrl = "https://hc-ping.com/test-uuid",
                // Must differ from AppConfig.DefaultHeartbeatUrlTimeoutSeconds (10), which
                // Service.HeartbeatUrlTimeoutSeconds carries as its own field initializer: at 10
                // the mapping assertion stays green even with the mapping line removed.
                HeartbeatUrlTimeoutSeconds = 25,
                EnableHeartbeatUrlFlags = true,
                FailureProgramPath = @"C:\apps\failure_prog.exe",
                FailureProgramParameters = "--param1",
                FailureProgramStartupDirectory = @"C:\apps",
                EnvironmentVariables = "KEY1=VALUE1",
                AllowOverriddenRuntimeVars = true,
                ServiceDependencies = "DepA,DepB",
                RunAsLocalSystem = false,
                UserAccount = "User2",
                Password = "TopSecret",
                Pid = 1234,
                ActiveStdoutPath = @"C:\app\active_out.log",
                ActiveStderrPath = @"C:\app\active_err.log",
                PreLaunchExecutablePath = @"C:\prelaunch.exe",
                PreLaunchStartupDirectory = @"C:\prelaunch",
                PreLaunchParameters = "-pre2",
                PreLaunchEnvironmentVariables = "PRE2=VAL2",
                PreLaunchStdoutPath = "pre_stdout.log",
                PreLaunchStderrPath = "pre_stderr.log",
                PreLaunchTimeoutSeconds = 50,
                PreLaunchRetryAttempts = 3,
                PreLaunchIgnoreFailure = true,
                PostLaunchExecutablePath = @"C:\apps\post_launch\post_launch.exe",
                PostLaunchParameters = "--post-param1",
                PostLaunchStartupDirectory = @"C:\apps\post_launch\",
                StartTimeout = 40,
                StopTimeout = 55,
                PreStopExecutablePath = @"C:\prestop.exe",
                PreStopStartupDirectory = @"C:\prestop",
                PreStopParameters = "-pre-stop",
                PreStopTimeoutSeconds = 15,
                PreStopLogAsError = true,
                PostStopExecutablePath = @"C:\poststop.exe",
                PostStopStartupDirectory = @"C:\poststop",
                PostStopParameters = "-post-stop"
            };
        }
    }
}
