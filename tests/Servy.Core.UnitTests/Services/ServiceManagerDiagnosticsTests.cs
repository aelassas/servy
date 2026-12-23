using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.ServiceDependencies;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System.ComponentModel;
using System.ServiceProcess;

namespace Servy.Core.UnitTests.Services
{
    /// <summary>
    /// Covers the <see cref="ServiceManager"/> arms that a log entry distinguishes: the install
    /// rollback's two failure paths, the startup-type mapper's filtered catch and its catch-all,
    /// the outer catch-all of <see cref="ServiceManager.GetServiceStartupType"/> and both steps of its
    /// delayed auto-start probe, the uninstall's failed stop command and failed start-type reset, and
    /// the two catches of <see cref="ServiceManager.GetServiceStatus"/>. Each returns
    /// the same value as a path beside it, so the log line is what tells them apart and these tests
    /// drive the static <see cref="Logger"/> - hence the sequential logger collection.
    /// </summary>
    [Collection(LoggerCollection.Name)]
    public class ServiceManagerDiagnosticsTests : IDisposable
    {
        /// <summary>
        /// The SCM dependency list of a service configured with no dependencies: every Servy service depends on the
        /// Servy host service.
        /// </summary>
        private static readonly string HostOnlyDependencies = ServiceDependenciesParser.ParseWithRequired(null, AppConfig.ServyHostServiceName);

        private readonly FakeServiceHandles _handles = new FakeServiceHandles();

        #region Install rollback logging

        [Fact]
        public async Task InstallService_ShouldLogManualCleanupWarning_WhenRollbackDeleteServiceReturnsFalse()
        {
            // Arrange
            var mocks = new InstallMocks(this);
            mocks.WindowsServiceApi.Setup(x => x.DeleteService(mocks.ServiceHandle)).Returns(false);
            mocks.Win32ErrorProvider.Setup(x => x.GetLastWin32Error()).Returns(1072);

            // Act
            var capture = await LogCapture.RunAsync(() => mocks.Manager.InstallServiceAsync(mocks.Options, cancellationToken: TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            Assert.False(capture.Result.IsSuccess);
            mocks.WindowsServiceApi.Verify(x => x.DeleteService(mocks.ServiceHandle), Times.Once);

            // A rollback that could not delete the service leaves an SCM orphan, and the only thing
            // standing between that and a silent leak is this line naming the service and the error.
            Assert.Contains($"Rollback failed: DeleteService returned false for '{InstallMocks.ServiceName}'", capture.Log);
            Assert.Contains("Win32 error: 1072", capture.Log);
            Assert.Contains("Manual cleanup may be required", capture.Log);
        }

        [Fact]
        public async Task InstallService_ShouldSwallowAndLog_WhenRollbackDeleteServiceThrows()
        {
            // Arrange
            var mocks = new InstallMocks(this);
            mocks.WindowsServiceApi.Setup(x => x.DeleteService(mocks.ServiceHandle))
                .Throws(new InvalidOperationException("SCM handle already closed"));

            // Act
            var capture = await LogCapture.RunAsync(() => mocks.Manager.InstallServiceAsync(mocks.Options, cancellationToken: TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            // The rollback runs inside a finally: an exception escaping it would replace the install's
            // own failure result with a throw, so swallowing it and logging is the contract.
            Assert.False(capture.Result.IsSuccess);
            Assert.Contains($"Rollback raised an exception for '{InstallMocks.ServiceName}'", capture.Log);
        }

        #endregion

        #region MapStartupType filtered catch and catch-all

        [Theory]
        [InlineData(typeof(InvalidOperationException))]
        [InlineData(typeof(Win32Exception))]
        public async Task GetServiceStartupType_ShouldLogAtDebugAndReturnUnknown_WhenStartTypeThrowsProtectedServiceError(Type exceptionType)
        {
            // Arrange
            const string serviceName = "ProtectedService";

            // The two exception types the filter names are what ServiceController.StartType raises for
            // a service this process cannot open; a type outside the filter falls to the catch-all
            // below it, which logs at Error level and is covered by the next test in this region.
            var thrown = exceptionType == typeof(Win32Exception)
                ? (Exception)new Win32Exception(5)
                : new InvalidOperationException("Access is denied");

            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.Setup(c => c.ServiceName).Returns(serviceName);
            mockController.Setup(c => c.StartType).Throws(thrown);

            var manager = new ServiceManager(
                _ => mockController.Object,
                new Mock<IServiceControllerProvider>().Object,
                new Mock<IWindowsServiceApi>().Object,
                new Mock<IWin32ErrorProvider>().Object,
                new Mock<IServiceRepository>().Object);

            // Act
            var capture = await LogCapture.RunAsync(() =>
                Task.FromResult(manager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken)), LogLevel.Debug);

            // Assert
            Assert.Equal(ServiceStartType.Unknown, capture.Result);

            // Both arms return Unknown, so the level and the wording are the only observable
            // difference: a filter narrowed back to Win32Exception would land in the catch-all.
            Assert.Contains($"Access denied or Win32 error reading StartType for '{serviceName}'", capture.Log);
            Assert.DoesNotContain("Unexpected error mapping startup type", capture.Log);
        }

        [Fact]
        public async Task GetServiceStartupType_ShouldLogErrorAndReturnUnknown_WhenStartTypeThrowsUnexpectedException()
        {
            // Arrange
            // A type outside the filter (InvalidOperationException, Win32Exception) lands in MapStartupType's
            // catch-all. It returns Unknown like its neighbours, so the Error-level line is its only mark,
            // and the three Assert.DoesNotContain guards in this file rely on that text being emitted here.
            const string serviceName = "UnexpectedFailure";

            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.Setup(c => c.ServiceName).Returns(serviceName);
            mockController.Setup(c => c.StartType).Throws(new NullReferenceException("unexpected"));

            var manager = new ServiceManager(
                _ => mockController.Object,
                new Mock<IServiceControllerProvider>().Object,
                new Mock<IWindowsServiceApi>().Object,
                new Mock<IWin32ErrorProvider>().Object,
                new Mock<IServiceRepository>().Object);

            // Act
            var capture = await LogCapture.RunAsync(() =>
                Task.FromResult(manager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken)), LogLevel.Debug);

            // Assert
            Assert.Equal(ServiceStartType.Unknown, capture.Result);

            // The [ERROR] | prefix pins the level as well as the wording; Logger writes
            // "[<timestamp>] [<LEVEL>] | <message>".
            Assert.Contains($"[ERROR] | Unexpected error mapping startup type for '{serviceName}'", capture.Log);
            Assert.DoesNotContain("Access denied or Win32 error reading StartType", capture.Log);
            Assert.DoesNotContain("Error getting service startup type", capture.Log);
        }

        #endregion

        #region GetServiceStartupType outer catch-all

        [Fact]
        public async Task GetServiceStartupType_ShouldLogErrorAndReturnUnknown_WhenControllerFactoryThrows()
        {
            // Arrange
            // Since the StartType switch moved into MapStartupType, a throwing StartType is caught
            // there and never reaches GetServiceStartupType's own catch-all. The controller factory
            // throwing before there is a controller to map is one of the two ways left in.
            const string serviceName = "FactoryFails";

            var manager = new ServiceManager(
                _ => throw new InvalidOperationException("factory failed"),
                new Mock<IServiceControllerProvider>().Object,
                new Mock<IWindowsServiceApi>().Object,
                new Mock<IWin32ErrorProvider>().Object,
                new Mock<IServiceRepository>().Object);

            // Act
            var capture = await LogCapture.RunAsync(() =>
                Task.FromResult(manager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken)), LogLevel.Debug);

            // Assert
            Assert.Equal(ServiceStartType.Unknown, capture.Result);

            // The wording is what separates this arm from MapStartupType's own catch-all, which
            // would have logged "Unexpected error mapping startup type" instead.
            Assert.Contains($"Error getting service startup type for '{serviceName}'", capture.Log);
            Assert.DoesNotContain("Unexpected error mapping startup type", capture.Log);
        }

        [Fact]
        public async Task GetServiceStartupType_ShouldLogErrorAndReturnUnknown_WhenControllerDisposeThrowsAfterMapping()
        {
            // Arrange
            // The other way into the outer catch: the using block's Dispose throws after the start
            // type was already resolved. The return inside the using is abandoned, so the caller sees
            // Unknown rather than the Manual the mapper had produced. Manual is deliberate - it keeps
            // the delayed-auto-start probe (an Automatic-only refinement) out of this path.
            const string serviceName = "DisposeFails";

            var mockController = new Mock<IServiceControllerWrapper>();
            mockController.Setup(c => c.ServiceName).Returns(serviceName);
            mockController.Setup(c => c.StartType).Returns(ServiceStartMode.Manual);
            mockController.Setup(c => c.Dispose()).Throws(new InvalidOperationException("handle already closed"));

            var manager = new ServiceManager(
                _ => mockController.Object,
                new Mock<IServiceControllerProvider>().Object,
                new Mock<IWindowsServiceApi>().Object,
                new Mock<IWin32ErrorProvider>().Object,
                new Mock<IServiceRepository>().Object);

            // Act
            var capture = await LogCapture.RunAsync(() =>
                Task.FromResult(manager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken)), LogLevel.Debug);

            // Assert
            Assert.Equal(ServiceStartType.Unknown, capture.Result);
            Assert.NotEqual(ServiceStartType.Manual, capture.Result);
            Assert.Contains($"Error getting service startup type for '{serviceName}'", capture.Log);
            Assert.DoesNotContain("Unexpected error mapping startup type", capture.Log);
        }

        #endregion

        #region Uninstall stop command, GetServiceStatus and delayed auto-start probe logging

        /// <summary>
        /// Builds a manager for the uninstall tests whose stop wait resolves at once because the controller reports Stopped.
        /// </summary>
        /// <param name="api">The Windows service API mock the uninstall runs against.</param>
        /// <param name="lastWin32Error">The code <c>GetLastWin32Error</c> returns.</param>
        /// <returns>The manager under test.</returns>
        private ServiceManager CreateUninstallManager(Mock<IWindowsServiceApi> api, int lastWin32Error)
        {
            var errors = new Mock<IWin32ErrorProvider>();
            errors.Setup(x => x.GetLastWin32Error()).Returns(lastWin32Error);

            // Already Stopped, so the stop wait resolves on its first status read
            var controller = new Mock<IServiceControllerWrapper>();
            controller.Setup(c => c.Status).Returns(ServiceControllerStatus.Stopped);

            // A stored row, so the uninstall does not have to read the service's executable
            var repository = new Mock<IServiceRepository>();
            repository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceDto());

            return new ServiceManager(
                _ => controller.Object,
                new Mock<IServiceControllerProvider>().Object,
                api.Object,
                errors.Object,
                repository.Object);
        }

        /// <summary>
        /// Arranges the API calls an uninstall makes: open, stop command, start-type reset and delete.
        /// </summary>
        /// <param name="serviceName">The service name the uninstall opens.</param>
        /// <param name="stopCommandSucceeds">Whether <c>ControlService(STOP)</c> returns true.</param>
        /// <param name="startTypeResetSucceeds">Whether the pre-delete <c>ChangeServiceConfig</c> returns true.</param>
        /// <returns>The configured API mock.</returns>
        private Mock<IWindowsServiceApi> ArrangeUninstallApi(string serviceName, bool stopCommandSucceeds, bool startTypeResetSucceeds)
        {
            var scmHandle = _handles.Scm(123);
            var serviceHandle = _handles.Service(456);

            var api = new Mock<IWindowsServiceApi>();
            api.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
            api.Setup(x => x.OpenService(scmHandle, serviceName, It.IsAny<uint>())).Returns(serviceHandle);
            api.Setup(x => x.ControlService(serviceHandle, It.IsAny<uint>(), ref It.Ref<NativeMethods.SERVICE_STATUS>.IsAny))
                .Returns(stopCommandSucceeds);
            api.Setup(x => x.ChangeServiceConfig(
                    serviceHandle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(),
                    null, null, IntPtr.Zero, null, null, null, null))
                .Returns(startTypeResetSucceeds);
            api.Setup(x => x.DeleteService(serviceHandle)).Returns(true);
            return api;
        }

        [Theory]
        [InlineData(Errors.ERROR_SERVICE_NOT_ACTIVE, "[INFO] | Service 'ServiceName' is already stopped; skipping stop command.", "ControlService(STOP)")]
        [InlineData(5, "[WARN] | ControlService(STOP) for 'ServiceName' returned false. Win32 error: 5. Proceeding to wait loop.", "is already stopped")]
        public async Task UninstallService_ShouldLogTheFailedStopCommandByItsWin32Code(int controlError, string expectedLine, string otherArm)
        {
            // Arrange
            const string serviceName = "ServiceName";
            var api = ArrangeUninstallApi(serviceName, stopCommandSucceeds: false, startTypeResetSucceeds: true);
            var manager = CreateUninstallManager(api, controlError);

            // Act
            var capture = await LogCapture.RunAsync(() => manager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            // Both arms go on to the stop wait and the delete, so the uninstall succeeds either way and
            // the line is the only thing that tells "already stopped" from a stop command that failed.
            Assert.True(capture.Result.IsSuccess);
            Assert.Contains(expectedLine, capture.Log);
            Assert.DoesNotContain(otherArm, capture.Log);
        }

        [Fact]
        public async Task UninstallService_ShouldWarnAndStillDelete_WhenTheStartTypeResetFails()
        {
            // Arrange
            const string serviceName = "ServiceName";
            var api = ArrangeUninstallApi(serviceName, stopCommandSucceeds: true, startTypeResetSucceeds: false);
            var manager = CreateUninstallManager(api, 5);

            // Act
            var capture = await LogCapture.RunAsync(() => manager.UninstallServiceAsync(serviceName, TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            Assert.True(capture.Result.IsSuccess);
            api.Verify(x => x.DeleteService(It.IsAny<SafeServiceHandle>()), Times.Once);
            Assert.Contains($"[WARN] | Failed to standardize start type before uninstall for '{serviceName}': Win32 Error 5", capture.Log);
        }

        [Fact]
        public void GetServiceStatus_ShouldLogAtDebug_WhenTheServiceIsMissing()
        {
            // Arrange
            const string serviceName = "Ghost";
            var controller = new Mock<IServiceControllerWrapper>();
            controller.Setup(c => c.Status).Throws(new InvalidOperationException("Service 'Ghost' was not found on computer '.'."));
            var manager = CreateStatusManager(controller);

            // Act
            var capture = LogCapture.Run(() => manager.GetServiceStatus(serviceName, TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            // Both catch arms return null, so the level and the wording are the only observable difference.
            Assert.Null(capture.Result);
            Assert.Contains($"[DEBUG] | Service '{serviceName}' was not found or was removed during status retrieval: Service 'Ghost' was not found on computer '.'.", capture.Log);
            Assert.DoesNotContain("Unexpected error retrieving status", capture.Log);
        }

        [Fact]
        public void GetServiceStatus_ShouldLogAtError_WhenTheFailureIsUnexpected()
        {
            // Arrange
            const string serviceName = "Ghost";
            var controller = new Mock<IServiceControllerWrapper>();
            controller.Setup(c => c.Status).Throws(new InvalidCastException("Boom!"));
            var manager = CreateStatusManager(controller);

            // Act
            var capture = LogCapture.Run(() => manager.GetServiceStatus(serviceName, TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            Assert.Null(capture.Result);
            Assert.Contains($"[ERROR] | Unexpected error retrieving status for service '{serviceName}'.", capture.Log);
            Assert.DoesNotContain("was not found or was removed during status retrieval", capture.Log);
        }

        /// <summary>
        /// Builds a manager whose service controller is the given mock, for the <c>GetServiceStatus</c> tests.
        /// </summary>
        /// <param name="controller">The controller wrapper mock the factory returns.</param>
        /// <returns>The manager under test.</returns>
        private static ServiceManager CreateStatusManager(Mock<IServiceControllerWrapper> controller)
        {
            return new ServiceManager(
                _ => controller.Object,
                new Mock<IServiceControllerProvider>().Object,
                new Mock<IWindowsServiceApi>().Object,
                new Mock<IWin32ErrorProvider>().Object,
                new Mock<IServiceRepository>().Object);
        }

        [Theory]
        [InlineData(false, "[DEBUG] | Could not open 'TestService' to check delayed auto-start (Win32 5); reporting Automatic.", "Delayed auto-start probe failed")]
        [InlineData(true, "[DEBUG] | Delayed auto-start probe failed for 'TestService'; reporting Automatic.", "Could not open")]
        public void GetServiceStartupType_ShouldLogWhichStepOfTheDelayedAutoStartProbeFailed(bool serviceOpens, string expectedLine, string otherArm)
        {
            // Arrange
            const string serviceName = "TestService";
            var controller = new Mock<IServiceControllerWrapper>();
            controller.Setup(c => c.ServiceName).Returns(serviceName);
            controller.Setup(c => c.StartType).Returns(ServiceStartMode.Automatic);

            // The delayed auto-start query is left unconfigured, so it returns false whenever it is reached
            var api = new Mock<IWindowsServiceApi>();
            api.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(_handles.Scm(1));
            api.Setup(x => x.OpenService(It.IsAny<SafeScmHandle>(), serviceName, NativeMethods.SERVICE_QUERY_CONFIG))
                .Returns(_handles.Service(serviceOpens ? 2 : 0));

            var errors = new Mock<IWin32ErrorProvider>();
            errors.Setup(x => x.GetLastWin32Error()).Returns(5);

            var manager = new ServiceManager(
                _ => controller.Object,
                new Mock<IServiceControllerProvider>().Object,
                api.Object,
                errors.Object,
                new Mock<IServiceRepository>().Object);

            // Act
            var capture = LogCapture.Run(() => manager.GetServiceStartupType(serviceName, TestContext.Current.CancellationToken), LogLevel.Debug);

            // Assert
            // Both steps keep the Automatic that MapStartupType resolved, so the line is what names the step.
            Assert.Equal(ServiceStartType.Automatic, capture.Result);
            Assert.Contains(expectedLine, capture.Log);
            Assert.DoesNotContain(otherArm, capture.Log);
        }

        #endregion

        #region Test Helpers

        /// <summary>
        /// The smallest install arrangement that reaches the rollback: the service is created, then
        /// the pre-shutdown configuration fails, so the finally block has an SCM entry to delete.
        /// </summary>
        private sealed class InstallMocks
        {
            public const string ServiceName = "TestService";

            public InstallMocks(ServiceManagerDiagnosticsTests owner)
            {
                var scmHandle = owner._handles.Scm();
                ServiceHandle = owner._handles.Service();

                WindowsServiceApi = new Mock<IWindowsServiceApi>();
                Win32ErrorProvider = new Mock<IWin32ErrorProvider>();

                WindowsServiceApi.Setup(x => x.OpenSCManager(null, null, It.IsAny<uint>())).Returns(scmHandle);
                WindowsServiceApi.Setup(x => x.CreateService(
                        scmHandle,
                        ServiceName,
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
                    .Returns(ServiceHandle);
                WindowsServiceApi.Setup(x => x.OpenService(scmHandle, ServiceName, It.IsAny<uint>())).Returns(ServiceHandle);

                // The pre-shutdown configuration is what fails, which is what sets needsRollback
                WindowsServiceApi.Setup(x => x.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<IntPtr>()))
                    .Returns(false);

                Manager = new ServiceManager(
                    _ => new Mock<IServiceControllerWrapper>().Object,
                    new Mock<IServiceControllerProvider>().Object,
                    WindowsServiceApi.Object,
                    Win32ErrorProvider.Object,
                    new Mock<IServiceRepository>().Object);

                Options = new InstallServiceOptions
                {
                    ServiceName = ServiceName,
                    Description = string.Empty,
                    WrapperExePath = "wrapper.exe",
                    RealExePath = "real.exe",
                    StartType = ServiceStartType.Automatic,
                    ProcessPriority = ProcessPriority.Normal
                };
            }

            public Mock<IWindowsServiceApi> WindowsServiceApi { get; }

            public Mock<IWin32ErrorProvider> Win32ErrorProvider { get; }

            public SafeServiceHandle ServiceHandle { get; }

            public ServiceManager Manager { get; }

            public InstallServiceOptions Options { get; }
        }

        public void Dispose()
        {
            _handles.Dispose();
        }

        #endregion
    }
}
