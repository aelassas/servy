using Moq;
using Servy.Core.Config;
using Servy.Core.Helpers;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Testing;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using static Servy.Core.Native.NativeMethods;

namespace Servy.Core.UnitTests.Services
{
    /// <summary>
    /// Unit tests for <see cref="ServyHostInstaller"/>: installing the <c>Servy</c> host service, keeping it Automatic and
    /// Local System, starting and stopping it, and adding it to the dependencies of services an earlier version installed.
    /// </summary>
    [Collection(Logging.LoggerCollection.Name)]
    public class ServyHostInstallerTests : TempDirectoryTestBase
    {
        private const uint HostAccess = SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG | SERVICE_START | (uint)SERVICE_QUERY_STATUS;

        private readonly FakeServiceHandles _handles = new FakeServiceHandles();
        private readonly Mock<IWindowsServiceApi> _api = new Mock<IWindowsServiceApi>();
        private readonly Mock<IWin32ErrorProvider> _errors = new Mock<IWin32ErrorProvider>();
        private readonly Mock<IServiceControllerProvider> _controllers = new Mock<IServiceControllerProvider>();
        private readonly Mock<IServiceControllerWrapper> _host = new Mock<IServiceControllerWrapper>();
        private readonly Mock<IServiceHelper> _serviceHelper = new Mock<IServiceHelper>();
        private readonly List<IntPtr> _strings = new List<IntPtr>();
        private readonly string _hostExe;

        private delegate void QueryConfigCallback(SafeServiceHandle handle, IntPtr buffer, int size, out int required);

        public ServyHostInstallerTests()
        {
            _hostExe = Path.Combine(TempDirectory, "Servy.Host.exe");
            File.WriteAllText(_hostExe, "host");
            _controllers.Setup(c => c.GetService(AppConfig.ServyHostServiceName)).Returns(_host.Object);
            _api.Setup(a => a.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny)).Returns(true);
            _api.Setup(a => a.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(true);
        }

        public override void Dispose()
        {
            foreach (var ptr in _strings)
                Marshal.FreeHGlobal(ptr);
            _handles.Dispose();
            base.Dispose();
        }

        private ServyHostInstaller Create() => new ServyHostInstaller(_api.Object, _errors.Object, _controllers.Object, TimeSpan.FromSeconds(2));

        /// <summary>
        /// Formats the install failure the desktop app shows for the Servy host service around the message of the
        /// exception that stopped the install, both taken from the localized resources.
        /// </summary>
        /// <param name="resourceMessage">The resource message of the exception, already formatted.</param>
        /// <returns>The expected <see cref="Servy.Core.Common.OperationResult.ErrorMessage"/>.</returns>
        private static string InstallFailed(string resourceMessage) =>
            string.Format(Strings.Msg_ServyHostInstallFailed, AppConfig.ServyHostServiceName, resourceMessage);

        /// <summary>Makes the host controller report <paramref name="statuses"/> in turn, then the last one forever.</summary>
        private void HostStatuses(params ServiceControllerStatus[] statuses)
        {
            var queue = new Queue<ServiceControllerStatus>(statuses);
            var current = statuses[0];
            _host.Setup(h => h.Refresh()).Callback(() => { if (queue.Count > 0) current = queue.Dequeue(); });
            _host.SetupGet(h => h.Status).Returns(() => current);
        }

        #region Constructor

        [Fact]
        public void Constructor_NullArguments_Throw()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => new ServyHostInstaller(null!, _errors.Object, _controllers.Object));
            Assert.Throws<ArgumentNullException>(() => new ServyHostInstaller(_api.Object, null!, _controllers.Object));
            Assert.Throws<ArgumentNullException>(() => new ServyHostInstaller(_api.Object, _errors.Object, null!));
        }

        #endregion

        #region EnsureInstalledAndRunningAsync

        /// <summary>
        /// Makes the Service Control Manager report the host service as registered with <paramref name="binaryPath"/>,
        /// through the two-pass QueryServiceConfig the installer uses, and accept any reconfiguration.
        /// </summary>
        /// <returns>The handle the installer reconfigures the service through.</returns>
        private SafeServiceHandle RegisteredAs(string binaryPath)
        {
            var queryHandle = _handles.Service(7);
            var existing = _handles.Service(3);
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", SERVICE_QUERY_CONFIG)).Returns(queryHandle);
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", HostAccess)).Returns(existing);
            _api.Setup(a => a.ChangeServiceConfig(existing, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(true);

            int size = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            var path = Marshal.StringToHGlobalUni(binaryPath);
            _strings.Add(path);
            _api.Setup(a => a.QueryServiceConfig(queryHandle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = size))
                .Returns(false);
            _api.Setup(a => a.QueryServiceConfig(queryHandle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) =>
                {
                    required = size;
                    Marshal.StructureToPtr(new QUERY_SERVICE_CONFIG { lpBinaryPathName = path }, p, false);
                }))
                .Returns(true);
            return existing;
        }

        /// <summary>Makes the Service Control Manager report that no service is named Servy.</summary>
        private void NotRegistered()
        {
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", It.IsAny<uint>())).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(Errors.ERROR_SERVICE_DOES_NOT_EXIST);
        }

        /// <summary>Asserts that the Servy service was neither reconfigured, stopped, started nor created.</summary>
        private void AssertNothingTouched()
        {
            _api.Verify(a => a.ChangeServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _api.Verify(a => a.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(),
                It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _host.Verify(h => h.Stop(), Times.Never);
            _host.Verify(h => h.Start(), Times.Never);
            _serviceHelper.Verify(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_NotInstalled_CreatesAnAutomaticLocalSystemServiceAndStartsIt()
        {
            // Arrange
            NotRegistered();
            var created = _handles.Service(2);
            _api.Setup(a => a.CreateService(It.IsAny<SafeScmHandle>(), "Servy", "Servy", HostAccess, (uint)SERVICE_WIN32_OWN_PROCESS, (uint)SERVICE_AUTO_START,
                SERVICE_ERROR_NORMAL, $"\"{_hostExe}\"", null, IntPtr.Zero, null, null, null)).Returns(created);
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            _api.Verify(a => a.CreateService(It.IsAny<SafeScmHandle>(), "Servy", "Servy", HostAccess, (uint)SERVICE_WIN32_OWN_PROCESS, (uint)SERVICE_AUTO_START,
                SERVICE_ERROR_NORMAL, $"\"{_hostExe}\"", null, IntPtr.Zero, null, null, null), Times.Once);
            _api.Verify(a => a.ChangeServiceConfig2(created, (uint)SERVICE_CONFIG_DESCRIPTION, ref It.Ref<SERVICE_DESCRIPTION>.IsAny), Times.Once);
            _host.Verify(h => h.Start(), Times.Once);
            _serviceHelper.Verify(s => s.GetRunningServyServices(), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_InstalledWithTheExpectedPath_SetsAutomaticAndStartsItWhenStopped()
        {
            // Arrange
            var existing = RegisteredAs($"\"{_hostExe}\"");
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending, ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            _api.Verify(a => a.ChangeServiceConfig(existing, SERVICE_NO_CHANGE, (uint)SERVICE_AUTO_START, SERVICE_NO_CHANGE, $"\"{_hostExe}\"",
                null, IntPtr.Zero, null, ServiceAccounts.LocalSystem, null, null), Times.Once);
            _api.Verify(a => a.ChangeServiceConfig2(existing, (uint)SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
                ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny), Times.Once);
            _api.Verify(a => a.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(),
                It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _host.Verify(h => h.Start(), Times.Once);
            _host.Verify(h => h.Stop(), Times.Never);
            _serviceHelper.Verify(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_AlreadyRunningFromTheExpectedPath_TouchesNoService()
        {
            // Arrange
            RegisteredAs($"\"{_hostExe}\"");
            HostStatuses(ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            _host.Verify(h => h.Start(), Times.Never);
            _host.Verify(h => h.Stop(), Times.Never);
            _serviceHelper.Verify(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
            _serviceHelper.Verify(s => s.StartServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_RegisteredWithAnotherPath_StopsTheServicesAndTheHostRepointsItAndStartsThemAgain()
        {
            // Arrange: the other build (net48) registered its own host; one of its services is not run by this build's
            // wrappers but depends on the host, so it is found through its dependency
            var calls = new List<string>();
            var existing = RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(new[]
            {
                Controller("Net48Service", ServiceControllerStatus.Running, "Servy"),
                Controller("Spooler", ServiceControllerStatus.Running, "RPCSS"),
                Controller("UiService", ServiceControllerStatus.Running, "Servy"),
                Controller("StoppedServyService", ServiceControllerStatus.Stopped, "Servy"),
            });

            IEnumerable<string>? stopped = null;
            IEnumerable<string>? started = null;
            _serviceHelper.Setup(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .Callback<IEnumerable<string>, CancellationToken>((names, ct) => { stopped = names.ToList(); calls.Add("stop services"); })
                .Returns(Task.CompletedTask);
            _serviceHelper.Setup(s => s.StartServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .Callback<IEnumerable<string>, CancellationToken>((names, ct) => { started = names.ToList(); calls.Add("start services"); })
                .Returns(Task.CompletedTask);
            _api.Setup(a => a.ChangeServiceConfig(existing, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback(() => calls.Add("repoint"))
                .Returns(true);
            _host.Setup(h => h.Stop()).Callback(() => calls.Add("stop host"));
            _host.Setup(h => h.Start()).Callback(() => calls.Add("start host"));
            HostStatuses(ServiceControllerStatus.Running, ServiceControllerStatus.StopPending, ServiceControllerStatus.Stopped,
                ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Equal(new[] { "stop services", "stop host", "repoint", "start host", "start services" }, calls);
            Assert.Equal(new[] { "UiService", "Net48Service" }, stopped);
            Assert.Equal(stopped, started);
            _api.Verify(a => a.ChangeServiceConfig(existing, SERVICE_NO_CHANGE, (uint)SERVICE_AUTO_START, SERVICE_NO_CHANGE, $"\"{_hostExe}\"",
                null, IntPtr.Zero, null, ServiceAccounts.LocalSystem, null, null), Times.Once);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_CancelledWhileStoppingTheServices_ThrowsAndStillStartsThemAgain()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            _serviceHelper.Setup(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            // Act
            var ex = await Record.ExceptionAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

            // Assert: a cancellation is not turned into a failed result, and the services are not left stopped
            Assert.IsAssignableFrom<OperationCanceledException>(ex);
            _host.Verify(h => h.Stop(), Times.Never);
            _serviceHelper.Verify(s => s.StartServicesAsync(It.Is<IEnumerable<string>>(n => n.Single() == "UiService"), CancellationToken.None), Times.Once);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_HostMove_HandsTheCallersTokenToStopServicesAsync()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.Stopped, ServiceControllerStatus.Running);

            using (var cts = new CancellationTokenSource())
            {
                // Act
                var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, cts.Token);

                // Assert: the caller's own token, not CancellationToken.None and not a new one
                Assert.True(result.IsSuccess, result.ErrorMessage);
                _serviceHelper.Verify(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), cts.Token), Times.Once);
            }
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_CancelledOnceTheServicesAreStopped_DoesNotStopTheHost()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            HostStatuses(ServiceControllerStatus.Running, ServiceControllerStatus.Running, ServiceControllerStatus.Stopped);

            using (var cts = new CancellationTokenSource())
            {
                _serviceHelper.Setup(s => s.StopServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                    .Callback(() => cts.Cancel())
                    .Returns(Task.CompletedTask);

                // Act
                var ex = await Record.ExceptionAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, cts.Token));

                // Assert: the host is left running, and the services are started again
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                _host.Verify(h => h.Stop(), Times.Never);
                _serviceHelper.Verify(s => s.StartServicesAsync(It.Is<IEnumerable<string>>(n => n.Single() == "UiService"), CancellationToken.None), Times.Once);
            }
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_CancelledWhileTheServiceIsReconfigured_DoesNotStartTheHost()
        {
            // Arrange
            var existing = RegisteredAs($"\"{_hostExe}\"");
            HostStatuses(ServiceControllerStatus.Stopped);

            using (var cts = new CancellationTokenSource())
            {
                _api.Setup(a => a.ChangeServiceConfig(existing, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                    .Callback(() => cts.Cancel())
                    .Returns(true);

                // Act
                var ex = await Record.ExceptionAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, cts.Token));

                // Assert
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                _host.Verify(h => h.Start(), Times.Never);
            }
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_AlreadyCancelled_ThrowsWithoutOpeningTheScm()
        {
            using (var cts = new CancellationTokenSource())
            {
                // Arrange
                cts.Cancel();

                // Act
                var ex = await Record.ExceptionAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, cts.Token));

                // Assert
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                _api.Verify(a => a.OpenSCManager(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
            }
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_RestartingTheStoppedServicesThrows_DoesNotEscapeAndTheResultStands()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            _serviceHelper.Setup(s => s.StartServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("restart refused"));
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.Stopped, ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert: the move succeeded, and a failing restart does not replace that result
            Assert.True(result.IsSuccess, result.ErrorMessage);
            _serviceHelper.Verify(s => s.StartServicesAsync(It.IsAny<IEnumerable<string>>(), CancellationToken.None), Times.Once);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_HostFailsToStartFromTheNewPath_StillStartsTheStoppedServices()
        {
            // Arrange
            RegisteredAs("\"C:\\Dev\\Servy\\bin\\Debug\\Servy.Host.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert: the failure is reported, and the services are not left stopped
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(string.Format(Strings.Msg_ServyHostStartTimeout, AppConfig.ServyHostServiceName, 2.0)), result.ErrorMessage);
            _serviceHelper.Verify(s => s.StopServicesAsync(It.Is<IEnumerable<string>>(n => n.Single() == "UiService"), It.IsAny<CancellationToken>()), Times.Once);
            _serviceHelper.Verify(s => s.StartServicesAsync(It.Is<IEnumerable<string>>(n => n.Single() == "UiService"), CancellationToken.None), Times.Once);
        }

        [Theory]
        [InlineData("\"C:\\Apps\\MyApp\\MyApp.exe\" --serve")]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Service.exe\" \"Servy\"")]
        [InlineData("C:\\Tools\\NotServy.Host.exe")]
        public async Task EnsureInstalledAndRunningAsync_NameTakenByAnotherProgram_IsReportedAndLeftUntouched(string commandLine)
        {
            // Arrange: a service an earlier version let a user install under the name, before it was reserved (#7294)
            RegisteredAs(commandLine);
            HostStatuses(ServiceControllerStatus.Running);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Contains(commandLine, result.ErrorMessage);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_ServyHostNameTaken, AppConfig.ServyHostServiceName, commandLine, AppConfig.ServyHostExe), result.ErrorMessage);
            AssertNothingTouched();
            _serviceHelper.Verify(s => s.GetRunningServyServices(), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ExecutableCannotBeRead_FailsAndTouchesNothing()
        {
            // Arrange: the service opens, but its configuration cannot be read, so it cannot be confirmed to be the host
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", SERVICE_QUERY_CONFIG)).Returns(_handles.Service(8));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", HostAccess)).Returns(_handles.Service(3));

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_ServyHostExeUnreadable, AppConfig.ServyHostServiceName), result.ErrorMessage);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_SecondConfigurationReadFails_FailsAndTouchesNothing()
        {
            // Arrange: the first pass reports a size, the second one fails
            var queryHandle = _handles.Service(8);
            int size = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", SERVICE_QUERY_CONFIG)).Returns(queryHandle);
            _api.Setup(a => a.QueryServiceConfig(queryHandle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = size))
                .Returns(false);
            _api.Setup(a => a.QueryServiceConfig(queryHandle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Returns(false);
            _errors.Setup(e => e.GetLastWin32Error()).Returns(122);

            // Act
            var (result, log) = await LogCapture.RunAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ServyHostExeUnreadable, AppConfig.ServyHostServiceName), result.ErrorMessage);
            Assert.Contains("Could not read the 'Servy' service's configuration. Win32 error: 122", log);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_OpenServiceFailsForAnotherReason_FailsAndTouchesNothing()
        {
            // Arrange: access denied is not "not installed"
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", It.IsAny<uint>())).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ScmCannotBeOpened_FailsAndTouchesNothing()
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ScmCannotBeOpenedForTheReconfiguration_FailsAndTouchesNothing()
        {
            // Arrange: ReadRegistration opens the SCM once and finds the host registered; the second open fails
            RegisteredAs($"\"{_hostExe}\"");
            _api.SetupSequence(a => a.OpenSCManager(null, null, It.IsAny<uint>()))
                .Returns(_handles.Scm(1))
                .Returns(_handles.Scm(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(Strings.Msg_ScmOpenFailed), result.ErrorMessage);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_HostServiceCannotBeOpenedForTheReconfiguration_FailsWithoutCreatingIt()
        {
            // Arrange: the SERVICE_QUERY_CONFIG open succeeds (registered as the host); the HostAccess open is refused for a reason other than "does not exist"
            RegisteredAs($"\"{_hostExe}\"");
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", HostAccess)).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(string.Format(Strings.Msg_ServyHostOpenFailed, AppConfig.ServyHostServiceName)), result.ErrorMessage);
            AssertNothingTouched();
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_SetDescriptionFails_LogsAWarningAndStillSucceeds()
        {
            // Arrange: a new install whose description cannot be set
            NotRegistered();
            var created = _handles.Service(2);
            _api.Setup(a => a.CreateService(It.IsAny<SafeScmHandle>(), "Servy", "Servy", HostAccess, (uint)SERVICE_WIN32_OWN_PROCESS, (uint)SERVICE_AUTO_START,
                SERVICE_ERROR_NORMAL, $"\"{_hostExe}\"", null, IntPtr.Zero, null, null, null)).Returns(created);
            _api.Setup(a => a.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DESCRIPTION>.IsAny)).Returns(false);
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            var (result, log) = await LogCapture.RunAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Contains("Could not set the description", log);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ClearingTheDelayedStartFails_LogsAWarningAndStillSucceeds()
        {
            // Arrange: an existing install whose delayed start flag cannot be cleared
            RegisteredAs($"\"{_hostExe}\"");
            _api.Setup(a => a.ChangeServiceConfig2(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), ref It.Ref<SERVICE_DELAYED_AUTO_START_INFO>.IsAny)).Returns(false);
            HostStatuses(ServiceControllerStatus.Running);

            // Act
            var (result, log) = await LogCapture.RunAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Contains("Could not clear the delayed start", log);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ReconfigureRefused_FailsWithoutStarting()
        {
            // Arrange
            var existing = RegisteredAs($"\"{_hostExe}\"");
            _api.Setup(a => a.ChangeServiceConfig(existing, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(false);
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);
            HostStatuses(ServiceControllerStatus.Stopped);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(string.Format(Strings.Msg_ServyHostConfigureFailed, AppConfig.ServyHostServiceName)), result.ErrorMessage);
            _host.Verify(h => h.Start(), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_CreateServiceRefused_FailsWithoutStarting()
        {
            // Arrange
            NotRegistered();
            _api.Setup(a => a.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(),
                It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(() => _handles.Service(0));

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(string.Format(Strings.Msg_ServyHostCreateFailed, AppConfig.ServyHostServiceName)), result.ErrorMessage);
            _host.Verify(h => h.Start(), Times.Never);
        }

        [Theory]
        [InlineData("scm", "Failed to open Service Control Manager.")]
        [InlineData("open", "Failed to open the 'Servy' service.")]
        [InlineData("configure", "Failed to configure the 'Servy' service.")]
        [InlineData("create", "Failed to create the 'Servy' service.")]
        public async Task EnsureInstalledAndRunningAsync_InstallArmRefused_LogsTheEnglishMessageUnderATranslatedUiCulture(string arm, string english)
        {
            // Arrange: each arm is refused in turn; the display text is French, the log text must stay English
            string translated;
            switch (arm)
            {
                case "scm":
                    RegisteredAs($"\"{_hostExe}\"");
                    _api.SetupSequence(a => a.OpenSCManager(null, null, It.IsAny<uint>()))
                        .Returns(_handles.Scm(1))
                        .Returns(_handles.Scm(0));
                    break;
                case "open":
                    RegisteredAs($"\"{_hostExe}\"");
                    _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", HostAccess)).Returns(() => _handles.Service(0));
                    break;
                case "configure":
                    var existing = RegisteredAs($"\"{_hostExe}\"");
                    _api.Setup(a => a.ChangeServiceConfig(existing, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                        It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(false);
                    HostStatuses(ServiceControllerStatus.Stopped);
                    break;
                default:
                    NotRegistered();
                    _api.Setup(a => a.CreateService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>(), It.IsAny<uint>(),
                        It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                        .Returns(() => _handles.Service(0));
                    break;
            }
            if (arm != "create")
                _errors.Setup(e => e.GetLastWin32Error()).Returns(5); // the create arm needs NotRegistered()'s "does not exist" error
            using (new UiCultureScope("fr"))
            {
                switch (arm)
                {
                    case "scm": translated = Strings.Msg_ScmOpenFailed; break;
                    case "open": translated = string.Format(Strings.Msg_ServyHostOpenFailed, AppConfig.ServyHostServiceName); break;
                    case "configure": translated = string.Format(Strings.Msg_ServyHostConfigureFailed, AppConfig.ServyHostServiceName); break;
                    default: translated = string.Format(Strings.Msg_ServyHostCreateFailed, AppConfig.ServyHostServiceName); break;
                }

                // Act
                var (result, log) = await LogCapture.RunAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

                // Assert: the dialog text is French, the log line is the English literal
                Assert.NotEqual(english, translated);
                Assert.False(result.IsSuccess);
                Assert.Contains(translated, result.ErrorMessage);
                Assert.Contains(english, log);
                Assert.DoesNotContain(translated, log);
            }
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ServiceNeverStarts_FailsAfterTheTimeout()
        {
            // Arrange
            RegisteredAs($"\"{_hostExe}\"");
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending);

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(InstallFailed(string.Format(Strings.Msg_ServyHostStartTimeout, AppConfig.ServyHostServiceName, 2.0)), result.ErrorMessage);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_ExecutableMissing_FailsWithoutTouchingTheScm()
        {
            // Arrange
            var absentExe = Path.Combine(TempDirectory, "absent.exe");

            // Act
            var result = await Create().EnsureInstalledAndRunningAsync(absentExe, _serviceHelper.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.IsSuccess);
            // The message shown in the desktop app and Manager error dialogs comes from the localized resources
            Assert.Equal(string.Format(Strings.Msg_ServyHostExeMissing, absentExe, AppConfig.ServyHostServiceName), result.ErrorMessage);
            _api.Verify(a => a.OpenSCManager(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_BlankPath_Throws()
        {
            // Arrange & Act & Assert
            await Assert.ThrowsAsync<ArgumentException>(() => Create().EnsureInstalledAndRunningAsync("  ", _serviceHelper.Object, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_NullServiceHelper_Throws()
        {
            // Arrange & Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => Create().EnsureInstalledAndRunningAsync(_hostExe, null!, TestContext.Current.CancellationToken));
        }

        #endregion

        #region Registration

        private static IServiceControllerWrapper Controller(string name, ServiceControllerStatus status, params string[] dependencies)
        {
            var controller = new Mock<IServiceControllerWrapper>();
            controller.SetupGet(s => s.ServiceName).Returns(name);
            controller.SetupGet(s => s.Status).Returns(status);
            controller.Setup(s => s.GetDependencyNames()).Returns(dependencies);
            return controller.Object;
        }

        [Theory]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe\"", ServyHostServiceState.ServyHost)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"", ServyHostServiceState.ServyHost)]
        [InlineData("C:\\Dev\\bin\\Debug\\SERVY.HOST.EXE", ServyHostServiceState.ServyHost)]
        [InlineData("\"C:\\Apps\\MyApp.exe\"", ServyHostServiceState.Foreign)]
        public void GetState_RegisteredService_IsTheHostOnlyWhenItRunsAServyHostExecutable(string commandLine, ServyHostServiceState expected)
        {
            // Arrange
            RegisteredAs(commandLine);

            // Act
            var state = Create().GetState();

            // Assert
            Assert.Equal(expected, state);
        }

        [Fact]
        public void GetState_NotInstalled_ReturnsNotInstalled()
        {
            // Arrange
            NotRegistered();

            // Act
            var state = Create().GetState();

            // Assert
            Assert.Equal(ServyHostServiceState.NotInstalled, state);
        }

        [Fact]
        public void GetState_ScmCallThrows_ReturnsUnknown()
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Throws(new InvalidOperationException("SCM unavailable"));

            // Act
            var state = Create().GetState();

            // Assert: ServyServicesPause reads the state outside any catch of its own
            Assert.Equal(ServyHostServiceState.Unknown, state);
        }

        [Fact]
        public void ReadRegistration_Installed_ReturnsTheCommandLine()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.exe\"");

            // Act
            var registration = Create().ReadRegistration();

            // Assert
            Assert.Equal((ServyHostServiceState.ServyHost, "\"C:\\ProgramData\\Servy\\Servy.Host.exe\""), registration);
        }

        [Theory]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe\"", true)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\" --debug", true)]
        [InlineData("C:\\ProgramData\\Servy\\servy.host.exe", true)]
        [InlineData("C:\\ProgramData\\Servy\\Servy.Host.exe --debug", true)]
        [InlineData("C:\\ProgramData\\Servy\\Servy.Host.exe.bat", false)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe", false)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Service.exe\" \"Servy\"", false)]
        [InlineData("C:\\Tools\\NotServy.Host.exe", false)]
        public void IsServyHostExecutable_RecognizesBothBuildsOfTheHost(string commandLine, bool expected)
        {
            // Arrange & Act
            var result = ServyHostInstaller.IsServyHostExecutable(commandLine);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe\"", "C:\\ProgramData\\Servy\\Servy.Host.exe", true)]
        [InlineData("C:\\ProgramData\\Servy\\Servy.Host.exe", "C:\\ProgramData\\Servy\\Servy.Host.exe", true)]
        [InlineData("  \"c:\\programdata\\SERVY\\servy.host.EXE\" ", "C:\\ProgramData\\Servy\\Servy.Host.exe", true)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe\" --flag", "C:\\ProgramData\\Servy\\Servy.Host.exe", true)]
        [InlineData("C:\\ProgramData\\Servy\\Servy.Host.exe --flag", "C:\\ProgramData\\Servy\\Servy.Host.exe", true)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"", "C:\\ProgramData\\Servy\\Servy.Host.exe", false)]
        [InlineData("\"C:\\Dev\\bin\\Debug\\Servy.Host.exe\"", "C:\\ProgramData\\Servy\\Servy.Host.exe", false)]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Host.exe", "C:\\ProgramData\\Servy\\Servy.Host.exe", false)]
        public void IsSameExecutable_ComparesTheCommandLinesExecutable(string commandLine, string exePath, bool expected)
        {
            // Arrange & Act
            var result = ServyHostInstaller.IsSameExecutable(commandLine, exePath);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void IsSameExecutable_PathThatCannotBeResolved_IsNotTheSameExecutable()
        {
            // Arrange & Act & Assert
            // An embedded NUL makes Path.GetFullPath throw ArgumentException on every runtime
            Assert.False(ServyHostInstaller.IsSameExecutable("\"C:\\ProgramData\\Servy\\Servy\0Host.exe\"", "C:\\ProgramData\\Servy\\Servy.Host.exe"));
        }

        [Fact]
        public void IsSameExecutable_PathTooLongToResolve_IsNotTheSameExecutable()
        {
            // Arrange
            // 40000 characters exceed the 32767-character limit of Windows on every runtime, so Path.GetFullPath throws PathTooLongException
            var tooLong = "C:\\" + new string('a', 40000) + "\\Servy.Host.exe";

            // Act
            var result = ServyHostInstaller.IsSameExecutable("\"" + tooLong + "\"", "C:\\ProgramData\\Servy\\Servy.Host.exe");

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void GetRunningServyServices_JoinsTheWrapperServicesAndTheRunningDependentsWithoutDuplicates()
        {
            // Arrange
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService", "CliService" });
            _controllers.Setup(c => c.GetServices()).Returns(new[]
            {
                Controller("uiservice", ServiceControllerStatus.Running, "Servy"),
                Controller("Net48Service", ServiceControllerStatus.StartPending, "Tcpip", "servy"),
                Controller("StoppedDependent", ServiceControllerStatus.Stopped, "Servy"),
                Controller("Spooler", ServiceControllerStatus.Running, "RPCSS"),
            });

            // Act
            var names = Create().GetRunningServyServices(_serviceHelper.Object);

            // Assert
            Assert.Equal(new[] { "UiService", "CliService", "Net48Service" }, names);
        }

        [Fact]
        public void GetRunningServyServices_OneServiceRemovedWhileEnumerating_StillFindsTheLaterDependents()
        {
            // Arrange: the first controller's service was deleted after the list was taken
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string>());
            var removed = new Mock<IServiceControllerWrapper>();
            removed.SetupGet(s => s.Status).Throws(new InvalidOperationException("The service does not exist."));
            _controllers.Setup(c => c.GetServices()).Returns(new[]
            {
                removed.Object,
                Controller("Net48Service", ServiceControllerStatus.Running, "Servy"),
            });

            // Act
            var names = Create().GetRunningServyServices(_serviceHelper.Object);

            // Assert: the removed service is skipped on its own, so the dependents after it are not lost
            Assert.Equal(new[] { "Net48Service" }, names);
        }

        [Fact]
        public void GetRunningServyServices_NullServiceHelper_Throws()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => Create().GetRunningServyServices(null!));
            Assert.Equal("serviceHelper", ex.ParamName);
        }

        [Fact]
        public void GetRunningServyServices_ServicesCannotBeListed_KeepsTheWrapperServices()
        {
            // Arrange
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Throws(new InvalidOperationException("SCM unavailable"));

            // Act & Assert
            Assert.Equal(new[] { "UiService" }, Create().GetRunningServyServices(_serviceHelper.Object));
        }

        [Fact]
        public async Task EnsureInstalledAndRunningAsync_RestartingTheStoppedServicesThrows_LogsTheFailureAtError()
        {
            // Arrange
            RegisteredAs("\"C:\\ProgramData\\Servy\\Servy.Host.Net48.exe\"");
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Returns(Array.Empty<IServiceControllerWrapper>());
            _serviceHelper.Setup(s => s.StartServicesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("restart refused"));
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.Stopped, ServiceControllerStatus.Running);

            // Act
            var (result, log) = await LogCapture.RunAsync(() => Create().EnsureInstalledAndRunningAsync(_hostExe, _serviceHelper.Object, TestContext.Current.CancellationToken));

            // Assert: the result is a success, so this line is the only report that the services were left stopped
            Assert.True(result.IsSuccess, result.ErrorMessage);
            Assert.Contains("[ERROR] | Some services failed to restart after moving the 'Servy' service.", log);
            Assert.Contains("restart refused", log);
        }

        [Fact]
        public void GetRunningServyServices_ServicesCannotBeListed_LogsAWarningWithTheReason()
        {
            // Arrange
            _serviceHelper.Setup(s => s.GetRunningServyServices()).Returns(new List<string> { "UiService" });
            _controllers.Setup(c => c.GetServices()).Throws(new InvalidOperationException("SCM unavailable"));

            // Act
            var (names, log) = LogCapture.Run(() => Create().GetRunningServyServices(_serviceHelper.Object));

            // Assert: the list is shorter than it should be, and only this line says so
            Assert.Equal(new[] { "UiService" }, names);
            Assert.Contains("[WARN] | Could not list the services that depend on the 'Servy' service: SCM unavailable", log);
        }

        [Fact]
        public void ReadRegistration_ScmCannotBeOpened_LogsAWarningWithTheWin32Error()
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var (registration, log) = LogCapture.Run(() => Create().ReadRegistration());

            // Assert
            Assert.Equal(ServyHostServiceState.Unknown, registration.State);
            Assert.Contains("[WARN] | Could not open the Service Control Manager to read the 'Servy' service's executable. Win32 error: 5", log);
        }

        [Theory]
        [InlineData(5, true)]
        [InlineData(Errors.ERROR_SERVICE_DOES_NOT_EXIST, false)]
        public void ReadRegistration_ServiceCannotBeOpened_WarnsUnlessTheServiceDoesNotExist(int win32Error, bool warns)
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Returns(() => _handles.Scm(1));
            _api.Setup(a => a.OpenService(It.IsAny<SafeScmHandle>(), "Servy", It.IsAny<uint>())).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(win32Error);

            // Act
            var (registration, log) = LogCapture.Run(() => Create().ReadRegistration());

            // Assert: "not installed" is an expected state and stays out of the log
            Assert.Equal(warns ? ServyHostServiceState.Unknown : ServyHostServiceState.NotInstalled, registration.State);
            Assert.Equal(warns, log.Contains($"[WARN] | Could not open the 'Servy' service to read its executable. Win32 error: {win32Error}"));
            Assert.Equal(warns, log.Contains("Could not open the 'Servy' service"));
        }

        [Fact]
        public void ReadRegistration_ScmCallThrows_LogsAWarningWithTheExceptionMessage()
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, It.IsAny<uint>())).Throws(new InvalidOperationException("SCM unavailable"));

            // Act
            var (registration, log) = LogCapture.Run(() => Create().ReadRegistration());

            // Assert
            Assert.Equal(ServyHostServiceState.Unknown, registration.State);
            Assert.Contains("[WARN] | Could not read the 'Servy' service's executable: SCM unavailable", log);
        }

        #endregion

        #region StopAsync / StartAsync

        [Fact]
        public async Task StopAsync_Running_StopsAndWaitsForStopped()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.Running, ServiceControllerStatus.Running, ServiceControllerStatus.StopPending, ServiceControllerStatus.Stopped);

            // Act
            await Create().StopAsync(TestContext.Current.CancellationToken);

            // Assert
            _host.Verify(h => h.Stop(), Times.Once);
            Assert.Equal(ServiceControllerStatus.Stopped, _host.Object.Status);
        }

        [Fact]
        public async Task StopAsync_AlreadyStopped_DoesNothing()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.Stopped);

            // Act
            await Create().StopAsync(TestContext.Current.CancellationToken);

            // Assert
            _host.Verify(h => h.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopAsync_NotInstalled_ReturnsWithoutStopping()
        {
            // Arrange: on a first install the host is stopped before it exists
            _host.SetupGet(h => h.Status).Throws(new InvalidOperationException("not installed"));

            // Act
            var ex = await Record.ExceptionAsync(() => Create().StopAsync(TestContext.Current.CancellationToken));

            // Assert
            Assert.Null(ex);
            _host.Verify(h => h.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopAsync_StopFailsForAnInstalledService_Propagates()
        {
            // Arrange: the status reads fine, so the service is installed; Stop itself is refused
            HostStatuses(ServiceControllerStatus.Running);
            _host.Setup(h => h.Stop()).Throws(new InvalidOperationException("cannot stop"));

            // Act & Assert
            await Assert.ThrowsAsync<InvalidOperationException>(() => Create().StopAsync(TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task StopAsync_NeverStops_Throws()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.Running);

            // Act
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Create().StopAsync(TestContext.Current.CancellationToken));

            // Assert: the message names the state it waited for, in the display language
            Assert.Equal(string.Format(Strings.Msg_ServyHostStopTimeout, AppConfig.ServyHostServiceName, 2.0), ex.Message);
        }

        [Fact]
        public async Task StopAsync_NeverStops_StoresTheEnglishStopTimeoutForTheLog()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.Running);

            // Act
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Create().StopAsync(TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal("The 'Servy' service did not reach the 'Stopped' state within 2 seconds.", ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public async Task StartAsync_NeverStarts_StoresTheEnglishStartTimeoutForTheLog()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.Stopped, ServiceControllerStatus.StartPending);

            // Act
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Create().StartAsync(TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal("The 'Servy' service did not reach the 'Running' state within 2 seconds.", ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public async Task StartAsync_StopPending_WaitsForStoppedThenStarts()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.StopPending, ServiceControllerStatus.StopPending, ServiceControllerStatus.Stopped,
                ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            await Create().StartAsync(TestContext.Current.CancellationToken);

            // Assert
            _host.Verify(h => h.Start(), Times.Once);
        }

        [Fact]
        public async Task StartAsync_StopPending_StartsOnlyOnceTheServiceIsStopped()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.StopPending, ServiceControllerStatus.StopPending, ServiceControllerStatus.Stopped,
                ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);
            ServiceControllerStatus? statusAtStart = null;
            _host.Setup(h => h.Start()).Callback(() => statusAtStart = _host.Object.Status);

            // Act
            await Create().StartAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ServiceControllerStatus.Stopped, statusAtStart);
        }

        [Fact]
        public async Task StartAsync_StartPending_WaitsWithoutCallingStart()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.StartPending, ServiceControllerStatus.StartPending, ServiceControllerStatus.Running);

            // Act
            await Create().StartAsync(TestContext.Current.CancellationToken);

            // Assert
            _host.Verify(h => h.Start(), Times.Never);
        }

        [Fact]
        public async Task StopAsync_StopPending_WaitsWithoutCallingStop()
        {
            // Arrange
            HostStatuses(ServiceControllerStatus.StopPending, ServiceControllerStatus.StopPending, ServiceControllerStatus.Stopped);

            // Act
            await Create().StopAsync(TestContext.Current.CancellationToken);

            // Assert
            _host.Verify(h => h.Stop(), Times.Never);
            Assert.Equal(ServiceControllerStatus.Stopped, _host.Object.Status);
        }

        [Fact]
        public async Task StopAsync_StartPending_WaitsForRunningBeforeSendingStop()
        {
            // Arrange: the host is still starting; the SCM refuses every control in StartPending with
            // ERROR_SERVICE_CANNOT_ACCEPT_CTRL, which ServiceController raises as InvalidOperationException. The entry
            // read still sees StartPending; the start completes on a later refresh.
            var status = ServiceControllerStatus.StartPending;
            var refreshes = 0;
            _host.SetupGet(h => h.Status).Returns(() => status);
            _host.Setup(h => h.Refresh()).Callback(() =>
            {
                if (++refreshes == 1) return;
                if (status == ServiceControllerStatus.StartPending) status = ServiceControllerStatus.Running;
                else if (status == ServiceControllerStatus.StopPending) status = ServiceControllerStatus.Stopped;
            });
            _host.Setup(h => h.Stop()).Callback(() =>
            {
                if (status != ServiceControllerStatus.Running) throw new InvalidOperationException("cannot accept control");
                status = ServiceControllerStatus.StopPending;
            });

            // Act
            await Create().StopAsync(TestContext.Current.CancellationToken);

            // Assert: Stop is sent once, after the host reached Running, and the host ends stopped
            _host.Verify(h => h.Stop(), Times.Once);
            Assert.Equal(ServiceControllerStatus.Stopped, _host.Object.Status);
        }

        [Fact]
        public async Task StopAsync_StartPendingEndsStopped_ReturnsWithoutSendingStop()
        {
            // Arrange: the host fails during its start and lands on Stopped instead of Running, which ends the wait for
            // Running at once; Stop on a host that is not running is refused by the SCM as well. The timeout is long,
            // so a wait that only ends on Running hangs instead of passing.
            HostStatuses(ServiceControllerStatus.StartPending, ServiceControllerStatus.StartPending, ServiceControllerStatus.Stopped);
            _host.Setup(h => h.Stop()).Throws(new InvalidOperationException("cannot accept control"));
            var installer = new ServyHostInstaller(_api.Object, _errors.Object, _controllers.Object, TimeSpan.FromMinutes(5));

            // Act
            var task = installer.StopAsync(TestContext.Current.CancellationToken);
            var finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            // Assert: the call ends without waiting out the timeout, the host is already where the caller wanted it,
            // and no Stop is sent
            Assert.Same(task, finished);
            Assert.Null(await Record.ExceptionAsync(() => task));
            _host.Verify(h => h.Stop(), Times.Never);
        }

        [Fact]
        public async Task StopAsync_StartPendingTimesOutThenReadsStopped_ReturnsWithoutSendingStop()
        {
            // Arrange: StopAsync's entry read and the wait's first read both see StartPending, the zero timeout ends the
            // wait for Running at its first deadline check, and the re-read in the catch sees Stopped
            HostStatuses(ServiceControllerStatus.StartPending, ServiceControllerStatus.StartPending, ServiceControllerStatus.Stopped);
            _host.Setup(h => h.Stop()).Throws(new InvalidOperationException("cannot accept control"));
            var installer = new ServyHostInstaller(_api.Object, _errors.Object, _controllers.Object, TimeSpan.Zero);

            // Act
            var ex = await Record.ExceptionAsync(() => installer.StopAsync(TestContext.Current.CancellationToken));

            // Assert: the timed-out wait is not reported, because the host is already stopped, and no Stop is sent
            Assert.Null(ex);
            _host.Verify(h => h.Stop(), Times.Never);
        }

        [Fact]
        public async Task StartAsync_HostStopsDuringStart_FailsWithoutWaitingOutTheTimeout()
        {
            // Arrange: the host is stopped, Start() is sent, and the host is Stopped again on every later read. The
            // timeout is long, so a wait that only ends on Running hangs instead of passing.
            HostStatuses(ServiceControllerStatus.Stopped);
            var installer = new ServyHostInstaller(_api.Object, _errors.Object, _controllers.Object, TimeSpan.FromMinutes(5));

            // Act
            var task = installer.StartAsync(TestContext.Current.CancellationToken);
            var finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            // Assert: the call ends at once with the stopped-during-start failure, in the display language with the
            // English text kept for the log, and Start was sent once
            Assert.Same(task, finished);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => task);
            Assert.Equal(string.Format(Strings.Msg_ServyHostStoppedDuringStart, AppConfig.ServyHostServiceName), ex.Message);
            Assert.Equal("The 'Servy' service stopped during its start.", ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
            _host.Verify(h => h.Start(), Times.Once);
        }

        [Fact]
        public async Task StopAsync_StartPendingNeverSettles_ThrowsTheStartTimeoutWithoutSendingStop()
        {
            // Arrange: the host never leaves StartPending, and Stop is refused in that state
            HostStatuses(ServiceControllerStatus.StartPending);
            _host.Setup(h => h.Stop()).Throws(new InvalidOperationException("cannot accept control"));

            // Act
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Create().StopAsync(TestContext.Current.CancellationToken));

            // Assert: the timeout of the wait for Running, not the refusal the Stop command would have produced
            Assert.Equal(string.Format(Strings.Msg_ServyHostStartTimeout, AppConfig.ServyHostServiceName, 2.0), ex.Message);
            _host.Verify(h => h.Stop(), Times.Never);
        }

        [Fact]
        public async Task StartAndStop_Cancelled_Throw()
        {
            using (var cts = new CancellationTokenSource())
            {
                // Arrange
                cts.Cancel();

                // Act & Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().StartAsync(cts.Token));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().StopAsync(cts.Token));
            }
        }


        [Theory]
        [InlineData(false, ServiceControllerStatus.Running)]      // StopAsync, waiting for Stopped
        [InlineData(false, ServiceControllerStatus.StartPending)] // StopAsync, waiting out a pending start
        [InlineData(true, ServiceControllerStatus.StopPending)]   // StartAsync, waiting out a pending stop
        [InlineData(true, ServiceControllerStatus.StartPending)]  // StartAsync, waiting for Running
        public async Task StartAndStop_CancelledAfterTheEntryCheck_EndTheWaitInsteadOfRunningIntoTheTimeout(bool start, ServiceControllerStatus status)
        {
            // Arrange: the token is cancelled when the controller is opened, which is after the entry check, and the
            // service never leaves its status
            HostStatuses(status);

            using (var cts = new CancellationTokenSource())
            {
                _controllers.Setup(c => c.GetService(AppConfig.ServyHostServiceName)).Returns(() => { cts.Cancel(); return _host.Object; });

                // Act
                var ex = await Record.ExceptionAsync(() => start ? Create().StartAsync(cts.Token) : Create().StopAsync(cts.Token));

                // Assert: a cancellation, not the InvalidOperationException of the two-second timeout
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
            }
        }

        #endregion

        #region EnsureServicesDependOnHostAsync

        /// <summary>
        /// Makes the Service Control Manager report <paramref name="dependencies"/> as the raw
        /// <c>lpDependencies</c> of <paramref name="name"/>, through the two-pass <c>QueryServiceConfig</c> the
        /// installer reads them with, and hand out a handle opened for query and reconfiguration.
        /// </summary>
        /// <returns>The handle the installer reconfigures the service through.</returns>
        private SafeServiceHandle DependsOn(SafeScmHandle scm, string name, int handleId, params string[] dependencies)
        {
            var handle = _handles.Service(handleId);
            _api.Setup(a => a.OpenService(scm, name, SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(handle);

            // A MULTI_SZ: each entry null-terminated, the list closed by an empty one. No dependencies at all is a
            // null pointer, which is what the SCM reports for a service that has none.
            var multiSz = IntPtr.Zero;
            if (dependencies.Length > 0)
            {
                multiSz = Marshal.StringToHGlobalUni(string.Join("\0", dependencies) + "\0");
                _strings.Add(multiSz);
            }

            int size = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _api.Setup(a => a.QueryServiceConfig(handle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = size))
                .Returns(false);
            _api.Setup(a => a.QueryServiceConfig(handle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) =>
                {
                    required = size;
                    Marshal.StructureToPtr(new QUERY_SERVICE_CONFIG { lpDependencies = multiSz }, p, false);
                }))
                .Returns(true);
            return handle;
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_ServiceWithoutTheDependency_KeepsItsDependenciesAndAddsTheHost()
        {
            // Arrange
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            var handle = DependsOn(scm, "Legacy", 5, "Tcpip");
            _api.Setup(a => a.ChangeServiceConfig(handle, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                "Tcpip\0Servy\0\0", null, null, null)).Returns(true);

            // Act
            var updated = await Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(1, updated);
            _api.Verify(a => a.ChangeServiceConfig(handle, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                "Tcpip\0Servy\0\0", null, null, null), Times.Once);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_LoadOrderGroupDependency_KeepsTheGroupInsteadOfItsMembers()
        {
            // Arrange: the SCM holds '+TDI;Tcpip', while ServiceController.ServicesDependedOn would report the
            // services currently in the TDI group instead of the group itself
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            var handle = DependsOn(scm, "Legacy", 5, "+TDI", "Tcpip");
            var expanded = new Mock<IServiceControllerWrapper>();
            expanded.Setup(s => s.GetDependencyNames()).Returns(new[] { "Nsi", "Tdx", "Tcpip" });
            _controllers.Setup(c => c.GetService("Legacy")).Returns(expanded.Object);
            _api.Setup(a => a.ChangeServiceConfig(handle, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                "+TDI\0Tcpip\0Servy\0\0", null, null, null)).Returns(true);

            // Act
            var updated = await Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken);

            // Assert: the group reference survives, so "after any member of TDI" does not become "after all of them"
            Assert.Equal(1, updated);
            _api.Verify(a => a.ChangeServiceConfig(handle, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                "+TDI\0Tcpip\0Servy\0\0", null, null, null), Times.Once);
            _controllers.Verify(c => c.GetService("Legacy"), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_DependencyPresentOrNotInstalled_ChangesNothing()
        {
            // Arrange
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            DependsOn(scm, "Current", 5, "servy");
            // A database-only record: the SCM does not know the service
            _api.Setup(a => a.OpenService(scm, "DbOnly", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            // Act: the host itself (padded or not), blank names and a case variant of a name already seen are ignored as well
            var updated = await Create().EnsureServicesDependOnHostAsync(new[] { "Current", "DbOnly", "Servy", " ", "current", " servy " }, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(0, updated);
            _api.Verify(a => a.ChangeServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _api.Verify(a => a.OpenService(scm, "Servy", It.IsAny<uint>()), Times.Never);
            _api.Verify(a => a.OpenService(scm, " servy ", It.IsAny<uint>()), Times.Never);
            _api.Verify(a => a.OpenService(scm, " ", It.IsAny<uint>()), Times.Never);
            _api.Verify(a => a.OpenService(scm, "current", It.IsAny<uint>()), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_ConfigurationUnreadable_IsLoggedAndChangesNothing()
        {
            // Arrange: the first pass reports no size, so the current dependency list cannot be read
            var scm = _handles.Scm(1);
            var handle = _handles.Service(5);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            _api.Setup(a => a.OpenService(scm, "Legacy", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(handle);
            _api.Setup(a => a.QueryServiceConfig(handle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = 0))
                .Returns(false);
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert: nothing is written back, because writing it would clear the dependencies that could not be read
            Assert.Equal(0, updated);
            Assert.Contains("Could not read the configuration of service 'Legacy'", log);
            _api.Verify(a => a.ChangeServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_SecondConfigurationReadRefused_IsLoggedAndChangesNothing()
        {
            // Arrange: the first pass reports a size, the second is refused, so the dependency list was never read
            var scm = _handles.Scm(1);
            var handle = _handles.Service(5);
            int size = Marshal.SizeOf<QUERY_SERVICE_CONFIG>();
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            _api.Setup(a => a.OpenService(scm, "Legacy", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(handle);
            _api.Setup(a => a.QueryServiceConfig(handle, IntPtr.Zero, 0, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = size))
                .Returns(false);
            _api.Setup(a => a.QueryServiceConfig(handle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny))
                .Callback(new QueryConfigCallback((SafeServiceHandle h, IntPtr p, int s, out int required) => required = size))
                .Returns(false);
            _errors.Setup(e => e.GetLastWin32Error()).Returns(122);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert: nothing is written back, and the refusal is logged with its Win32 error
            Assert.Equal(0, updated);
            Assert.Contains("Could not read the configuration of service 'Legacy'", log);
            Assert.Contains("Win32 error: 122", log);
            _api.Verify(a => a.QueryServiceConfig(handle, It.Is<IntPtr>(p => p != IntPtr.Zero), size, out It.Ref<int>.IsAny), Times.Once);
            _api.Verify(a => a.ChangeServiceConfig(It.IsAny<SafeServiceHandle>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_ChangeRefused_IsLoggedAndCountedAsNotUpdated()
        {
            // Arrange
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            var handle = DependsOn(scm, "Legacy", 5);
            _api.Setup(a => a.ChangeServiceConfig(handle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(false);
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal(0, updated);
            Assert.Contains("Could not add the 'Servy' dependency to service 'Legacy'", log);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_InvalidOperationException_IsLoggedLikeEveryOtherFailure()
        {
            // Arrange: a database-only record has been an OpenService failure with ERROR_SERVICE_DOES_NOT_EXIST since
            // 0da1404, so an InvalidOperationException reaching the per-service block is an unexpected state and the
            // service it names did not get the host dependency - the one thing that has to be reported
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            var handle = DependsOn(scm, "Legacy", 5);
            _api.Setup(a => a.ChangeServiceConfig(handle, It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<uint>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IntPtr>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new InvalidOperationException("the service handle is in an unexpected state"));

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal(0, updated);
            Assert.Contains("Could not add the 'Servy' dependency to service 'Legacy'", log);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_ScmCannotBeOpened_LogsAndUpdatesNothing()
        {
            // Arrange
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(() => _handles.Scm(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert: no service is looked at through a handle that never opened
            Assert.Equal(0, updated);
            Assert.Contains("Failed to open the Service Control Manager", log);
            _api.Verify(a => a.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_OpenServiceFailsForAnotherReason_IsLoggedWithItsWin32Error()
        {
            // Arrange: access denied is a service that did not get the dependency, unlike a service that does not exist
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            _api.Setup(a => a.OpenService(scm, "Legacy", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(5);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal(0, updated);
            Assert.Contains("Could not open service 'Legacy'", log);
            Assert.Contains("Win32 error: 5", log);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_ServiceDoesNotExist_IsSkippedWithoutAWarning()
        {
            // Arrange: a database-only record is expected, so it is not worth a warning
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            _api.Setup(a => a.OpenService(scm, "DbOnly", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Returns(() => _handles.Service(0));
            _errors.Setup(e => e.GetLastWin32Error()).Returns(Errors.ERROR_SERVICE_DOES_NOT_EXIST);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "DbOnly" }, TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal(0, updated);
            Assert.DoesNotContain("Could not open service", log);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_OneServiceThrows_IsLoggedAndTheNextOneIsStillUpdated()
        {
            // Arrange
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);
            _api.Setup(a => a.OpenService(scm, "Broken", SERVICE_QUERY_CONFIG | SERVICE_CHANGE_CONFIG)).Throws(new System.ComponentModel.Win32Exception(5));
            var handle = DependsOn(scm, "Legacy", 5);
            _api.Setup(a => a.ChangeServiceConfig(handle, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                It.IsAny<string>(), null, null, null)).Returns(true);

            // Act
            var (updated, log) = await LogCapture.RunAsync(() => Create().EnsureServicesDependOnHostAsync(new[] { "Broken", "Legacy" }, TestContext.Current.CancellationToken));

            // Assert: one bad service does not stop every later service from getting the host dependency
            Assert.Equal(1, updated);
            Assert.Contains("Could not add the 'Servy' dependency to service 'Broken'.", log);
        }

        [Fact]
        public void EnsureServicesDependOnHostAsync_CancelledBeforeTheFirstService_ThrowsWithoutOpeningAny()
        {
            // Arrange
            var scm = _handles.Scm(1);
            _api.Setup(a => a.OpenSCManager(null, null, SC_MANAGER_CONNECT)).Returns(scm);

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var ex = Record.Exception(() => { Create().EnsureServicesDependOnHostAsync(new[] { "Legacy" }, cts.Token); });

                // Assert
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
            }

            _api.Verify(a => a.OpenService(It.IsAny<SafeScmHandle>(), It.IsAny<string>(), It.IsAny<uint>()), Times.Never);
        }

        [Fact]
        public async Task EnsureServicesDependOnHostAsync_NullNames_Throws()
        {
            // Arrange & Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => Create().EnsureServicesDependOnHostAsync(null!, TestContext.Current.CancellationToken));
        }

        #endregion
    }
}
