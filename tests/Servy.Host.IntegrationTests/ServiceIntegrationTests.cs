using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.NamedPipes;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Infrastructure.Data;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Host.IntegrationTests
{
    /// <summary>
    /// Runs the Servy host's named pipe listener for real - the production server instances with the host's DACL, a
    /// SQLite <see cref="ServiceRepository"/>, and the production <see cref="NamedPipesService"/> client - inside the test
    /// process, which plays both the host and the service whose process is asking.
    /// </summary>
    /// <remarks>
    /// Connecting to a pipe that carries the host's DACL requires Local System or an elevated administrator, so every
    /// test is skipped when the run is not elevated (CI runners are). The caller identification is wrapped to report a
    /// non-administrator by default, so the PID-based authorization is what decides, as it does for a service account.
    /// </remarks>
    public class ServiceIntegrationTests : IDisposable
    {
        private const string NotElevatedSkipReason = "Connecting to the host's pipe requires an elevated process.";
        private const string ServiceName = "IntegrationService";

        private readonly bool _isElevated = SecurityHelper.IsAdministrator();
        private readonly string _pipeName = "ServyHostTest_" + Guid.NewGuid().ToString("N");
        private readonly InMemoryDbContext _db = new InMemoryDbContext();
        private readonly ServiceRepository _repository;
        private readonly Mock<IWindowsServiceApi> _api = new Mock<IWindowsServiceApi>();
        private readonly SwitchableCallerIdentifier _identifier = new SwitchableCallerIdentifier();
        private readonly Service _host;

        public ServiceIntegrationTests()
        {
            _db.Initialize();
            _repository = new ServiceRepository(new DapperExecutor(_db), new PassThroughSecureData(), new XmlServiceSerializer(), new JsonServiceSerializer());

            // The test process is both the host service and the process of IntegrationService
            _api.Setup(a => a.GetServiceProcessId(AppConfig.ServyHostServiceName)).Returns(Process.GetCurrentProcess().Id);
            _api.Setup(a => a.GetServiceProcessId(ServiceName)).Returns(Process.GetCurrentProcess().Id);
            _api.Setup(a => a.GetServiceProcessId("OtherService")).Returns(Process.GetCurrentProcess().Id + 100);

            _host = new Service(new Mock<IServyLogger>().Object, new NamedPipesService(_pipeName), _repository, _api.Object, _identifier)
            {
                PipeName = _pipeName,
                // Generous: twelve concurrent synchronous clients can wait a while for thread-pool threads
                RequestTimeoutMs = 15000,
            };
        }

        public void Dispose()
        {
            try { _host.StopListening(); } catch { /* best effort */ }
            _host.Dispose();
            _db.Dispose();
        }

        private NamedPipesService Client(int requestTimeoutMs = TestTimeouts.CiGenerousMs, int connectTimeoutMs = TestTimeouts.CiGenerousMs)
            => new NamedPipesService(_pipeName, new ServyHostServerVerifier(_api.Object), connectTimeoutMs: connectTimeoutMs, requestTimeoutMs: requestTimeoutMs);

        private async Task SeedAsync(string name)
                  => await _repository.UpsertAsync(new ServiceDto
                  {
                      Name = name,
                      ExecutablePath = "C:\\app.exe",
                      Parameters = "--secret",
                      Password = "pwd",
                      StdoutPath = "C:\\out.log",
                      StderrPath = "C:\\err.log"
                  }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: CancellationToken.None);

        [Fact]
        public async Task ServiceProcess_ReadsItsConfigurationAndWritesItsRuntimeStateAndCounter()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.StartListening();
            var client = Client();

            // Act
            var config = await Task.Run(() => client.GetByName(ServiceName, ct), ct);
            var updated = await Task.Run(() => client.UpdateRuntimeState(ServiceName, new ServiceRuntimeStateDto
            {
                Pid = 31337,
                ActiveStdoutPath = "C:\\out.log",
                ActiveStderrPath = "C:\\err.log",
                UpdatePreviousStopTimeout = true,
                PreviousStopTimeout = 45,
            }, ct), ct);
            var written = await client.UpdateRestartAttemptsAsync(ServiceName, 2, ct);
            var attempts = await client.GetRestartAttemptsAsync(ServiceName, ct);

            // Assert: the configuration arrives decrypted, without the password
            Assert.Equal("C:\\app.exe", config.ExecutablePath);
            Assert.Equal("--secret", config.Parameters);
            Assert.Null(config.Password);

            // ... the runtime state and the counter reached the database
            Assert.Equal(1, updated);
            Assert.Equal(1, written);
            Assert.Equal(2, attempts.Attempts);
            Assert.NotNull(attempts.UpdatedAtUtc);
            Assert.True(attempts.UpdatedAtUtc > DateTime.UtcNow.AddMinutes(-5));
            var row = await _repository.GetByNameAsync(ServiceName, decrypt: true, ct);
            Assert.Equal(31337, row.Pid);
            Assert.Equal("C:\\out.log", row.ActiveStdoutPath);
            Assert.Equal(45, row.PreviousStopTimeout);

            // ... and the configuration was not touched
            Assert.Equal("C:\\app.exe", row.ExecutablePath);
            Assert.Equal("--secret", row.Parameters);
            Assert.Equal("pwd", row.Password);
        }

        [Fact]
        public async Task ServiceProcess_AskingAboutAnotherService_IsRefusedAndTheOtherServiceIsUntouched()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync("OtherService");
            _host.StartListening();
            var client = Client();

            // Act
            var read = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => client.GetByName("OtherService", ct), ct));
            var write = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => client.UpdateRuntimeState("OtherService", new ServiceRuntimeStateDto { Pid = 1 }, ct), ct));
            var counter = await Assert.ThrowsAsync<InvalidOperationException>(() => client.UpdateRestartAttemptsAsync("OtherService", 99, ct));

            // Assert
            Assert.Contains("Access denied.", read.Message);
            Assert.Contains("Access denied.", write.Message);
            Assert.Contains("Access denied.", counter.Message);
            var row = await _repository.GetByNameAsync("OtherService", decrypt: true, ct);
            Assert.Null(row.Pid);
            Assert.Null(row.RestartAttempts);
        }

        [Fact]
        public async Task ServiceProcess_AskingToRefreshTheDacl_IsRefused()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            _host.StartListening();

            // Act
            var refreshed = await Client().RefreshPipeAccessAsync(CancellationToken.None);

            // Assert: refused by the host, which identified the caller; an unreachable host also gives false
            Assert.False(refreshed);
            Assert.False(_identifier.LastWasRemote);
        }

        [Fact]
        public async Task Administrator_RefreshesTheDacl_TheNewServiceAccountIsGranted()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            var localService = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
            _host.StartListening();
            var before = _host.CurrentPipeSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().Any(r => localService.Equals(r.IdentityReference));
            await _repository.UpsertAsync(new ServiceDto { Name = "LocalServiceApp", ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\LocalService" }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
            _identifier.IsAdministrator = true;

            // Act
            var refreshed = await Client().RefreshPipeAccessAsync(ct);

            // Assert
            Assert.False(before);
            Assert.True(refreshed);
            var rule = Assert.Single(_host.CurrentPipeSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>(), r => localService.Equals(r.IdentityReference));
            Assert.Equal(0, (int)(rule.PipeAccessRights & PipeAccessRights.CreateNewInstance));

            // ... and the listener still serves after recycling its waiting instance
            _identifier.IsAdministrator = false;
            await SeedAsync(ServiceName);
            Assert.NotNull(await Task.Run(() => Client().GetByName(ServiceName, ct), ct));
        }

        [Fact]
        public async Task ManyClientsAtOnce_AreAllServed()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.StartListening();

            // Act
            var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Factory.StartNew(() => Client().GetByName(ServiceName, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

            // Assert
            Assert.All(results, r => Assert.Equal(ServiceName, r.Name));
        }

        [Fact]
        public async Task ClientThatNeverSendsItsRequest_DoesNotBlockTheOthers()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.RequestTimeoutMs = 1500;
            _host.StartListening();

            using (var silent = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await silent.ConnectAsync(TestTimeouts.CiGenerousMs, ct);

                // Act: a real request while the silent client holds its connection
                var config = await Task.Run(() => Client().GetByName(ServiceName, ct), ct);

                // Assert
                Assert.Equal(ServiceName, config.Name);

                // The silent connection is closed by the host once its request timeout expires
                var buffer = new byte[1];
                var reading = silent.ReadAsync(buffer, 0, 1, ct);
                Assert.Same(reading, await Task.WhenAny(reading, Task.Delay(TestTimeouts.CiGenerous, ct)));
                Assert.Equal(0, await reading);
            }
        }

        [Fact]
        public async Task GarbageFrame_IsDroppedAndTheListenerKeepsServing()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.StartListening();

            using (var rogue = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await rogue.ConnectAsync(TestTimeouts.CiGenerousMs, ct);
                var garbage = BitConverter.GetBytes(int.MaxValue).Concat(new byte[] { 1, 2, 3 }).ToArray();
                try
                {
                    await rogue.WriteAsync(garbage, 0, garbage.Length, ct);
                    await rogue.FlushAsync(ct);
                }
                catch (IOException)
                {
                    // The host may already have dropped the connection after reading the oversized length prefix
                }
            }

            // Act
            var config = await Task.Run(() => Client().GetByName(ServiceName, ct), ct);

            // Assert
            Assert.Equal(ServiceName, config.Name);
        }

        [Fact]
        public async Task StopListening_NoMoreConnectionsAreAccepted()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.StartListening();
            Assert.NotNull(await Task.Run(() => Client().GetByName(ServiceName, ct), ct));

            // Act
            _host.StopListening();

            // Assert
            var shortClient = new NamedPipesService(_pipeName, new ServyHostServerVerifier(_api.Object), connectTimeoutMs: 300, requestTimeoutMs: 1000);
            await Assert.ThrowsAsync<TimeoutException>(() => Task.Run(() => shortClient.GetByName(ServiceName, ct), ct));
        }

        [Fact]
        public void PipeSecurity_AfterStart_IsTheProtectedHostDacl()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Act
            _host.StartListening();

            // Assert
            var security = _host.CurrentPipeSecurity;
            Assert.True(security.AreAccessRulesProtected);
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
            Assert.DoesNotContain(rules, r => r.AccessControlType == AccessControlType.Deny);
            Assert.DoesNotContain(rules, r => new SecurityIdentifier(WellKnownSidType.WorldSid, null).Equals(r.IdentityReference));
            Assert.DoesNotContain(rules, r => new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null).Equals(r.IdentityReference));
        }

        [Fact]
        public async Task Administrator_RefreshesTheDacl_ThePipeItselfCarriesTheNewGrant()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            var localService = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
            var created = TrackCreatedInstances();
            _host.StartListening();
            await _repository.UpsertAsync(new ServiceDto { Name = "LocalServiceApp", ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\LocalService" }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
            _identifier.IsAdministrator = true;

            // Act
            Assert.True(await Client().RefreshPipeAccessAsync(ct));
            await WaitForInstanceCreatedWithAsync(created, localService, ct);

            // Assert: the security descriptor the kernel checks a client against, not the host's in-memory copy. Every
            // instance of a pipe name shares the descriptor of the first one, so without writing it through the handle
            // the grant never reached the pipe until the host restarted (#7330).
            var kernel = KernelRules(created);
            var rule = Assert.Single(kernel, r => localService.Equals(r.IdentityReference));
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(0, (int)(rule.PipeAccessRights & PipeAccessRights.CreateNewInstance));
        }

        [Fact]
        public async Task Administrator_RefreshesTheDacl_AfterTheLastServiceOfAnAccountIsRemoved_ThePipeRevokesIt()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange
            var ct = CancellationToken.None;
            var localService = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
            var created = TrackCreatedInstances();
            await _repository.UpsertAsync(new ServiceDto { Name = "LocalServiceApp", ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\LocalService" }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
            _host.StartListening();
            await WaitForInstanceCreatedWithAsync(created, localService, ct);
            Assert.Contains(KernelRules(created), r => localService.Equals(r.IdentityReference));
            await _repository.DeleteAsync("LocalServiceApp", ct);
            _identifier.IsAdministrator = true;
            int before;
            lock (created) before = created.Count;

            // Act
            Assert.True(await Client().RefreshPipeAccessAsync(ct));

            // Assert: once an instance was created after the refresh, the pipe no longer grants Local Service anything
            var recreated = false;
            for (var i = 0; i < TestTimeouts.CiGenerousMs / 25 && !recreated; i++)
            {
                lock (created)
                    recreated = created.Skip(before).Any(c => !c.Requested.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().Any(r => localService.Equals(r.IdentityReference)));
                if (!recreated) await Task.Delay(25, ct);
            }
            Assert.True(recreated);
            Assert.DoesNotContain(KernelRules(created), r => localService.Equals(r.IdentityReference));
        }

        [Fact]
        public async Task RealAccounts_GrantedAfterTheHostStarted_ConnectWithTheirOwnToken_AndAreRefusedOnceRevoked()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: the order of a real installation - the host is already running, then services are installed under
            // these accounts and the installer asks the host to refresh. Each client runs as a scheduled task under the
            // account itself, so the access check is made against that account's real token (not an administrator's).
            var ct = CancellationToken.None;
            using (var sandbox = new AccountSandbox(_pipeName))
            {
                _host.StartListening();

                var accounts = new[]
                {
                    (Stored: ServiceAccounts.NetworkService, RunAs: "NT AUTHORITY\\NETWORKSERVICE", Password: (string)null),
                    (Stored: ServiceAccounts.LocalService, RunAs: "NT AUTHORITY\\LOCALSERVICE", Password: (string)null),
                    (Stored: ".\\" + sandbox.LocalUser, RunAs: Environment.MachineName + "\\" + sandbox.LocalUser, Password: (string)sandbox.LocalUserPassword),
                };

                // Not granted yet: refused by the pipe's DACL
                foreach (var account in accounts)
                    Assert.StartsWith("ERROR UnauthorizedAccessException", await sandbox.ConnectAsAsync(account.RunAs, account.Password, ct));

                // Act 1: install
                var index = 0;
                foreach (var account in accounts)
                    await _repository.UpsertAsync(new ServiceDto { Name = "Svc" + index++, ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = account.Stored }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
                _identifier.IsAdministrator = true;
                Assert.True(await Client().RefreshPipeAccessAsync(ct));

                // Assert 1
                foreach (var account in accounts)
                    Assert.Equal("CONNECTED", await sandbox.ConnectAsAsync(account.RunAs, account.Password, ct));
                Assert.Equal("CONNECTED", await sandbox.ConnectAsAsync("SYSTEM", null, ct));

                // Act 2: uninstall
                for (var i = 0; i < accounts.Length; i++)
                    await _repository.DeleteAsync("Svc" + i, ct);
                Assert.True(await Client().RefreshPipeAccessAsync(ct));

                // Assert 2
                foreach (var account in accounts)
                    Assert.StartsWith("ERROR UnauthorizedAccessException", await sandbox.ConnectAsAsync(account.RunAs, account.Password, ct));
            }
        }

        [Fact]
        public async Task RunningServiceProcess_ItsRealAccountIsGranted_WhileTheServiceNowNamesAnother()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: the SCM reports this test process as the service's process, and the service is configured for
            // LocalService now, as after a reinstall under another account that has not been followed by a restart
            var ct = CancellationToken.None;
            SecurityIdentifier me;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                me = identity.User;
            }
            await _repository.UpsertAsync(new ServiceDto { Name = ServiceName, ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\LocalService" }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);

            // Act: the real token of the running process is read
            _host.StartListening();

            // Assert
            var rules = _host.CurrentPipeSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
            Assert.Contains(rules, r => me.Equals(r.IdentityReference) && r.AccessControlType == AccessControlType.Allow);
            Assert.Contains(rules, r => new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null).Equals(r.IdentityReference));
        }

        [Fact]
        public async Task NetworkLogon_OfAGrantedAccount_ConnectsOnceGranted()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: a real network logon (LOGON32_LOGON_NETWORK) of a local user, so the token carries
            // NT AUTHORITY\NETWORK - what a local process started over WinRM or PowerShell remoting runs with (#7330)
            var ct = CancellationToken.None;
            using (var sandbox = new AccountSandbox(_pipeName))
            using (var token = sandbox.NetworkLogon())
            {
                using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
                    Assert.Contains(identity.Groups, g => new SecurityIdentifier(WellKnownSidType.NetworkSid, null).Equals(g));
                _host.StartListening();

                // Act & Assert: refused while not granted, connects once its service is installed
                Assert.StartsWith("ERROR UnauthorizedAccessException", ConnectAs(token));
                await _repository.UpsertAsync(new ServiceDto { Name = "NetworkLogonApp", ExecutablePath = "C:\\a.exe", RunAsLocalSystem = false, UserAccount = ".\\" + sandbox.LocalUser }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
                _identifier.IsAdministrator = true;
                Assert.True(await Client().RefreshPipeAccessAsync(ct));
                Assert.Equal("CONNECTED", ConnectAs(token));
            }
        }

        [Fact]
        public void AccountSandbox_ItsScriptDirectory_IsNotWritableByEveryoneNorByTheAccountsItRunsAs()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: the sandbox runs its scripts as SYSTEM and as service accounts, so a folder others can write to would
            // let any local user run code as SYSTEM
            using (var sandbox = new AccountSandbox(_pipeName))
            {
                var broad = new[]
                {
                    new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                };
                var runAs = new[]
                {
                    new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null),
                    new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
                    (SecurityIdentifier)new NTAccount(Environment.MachineName, sandbox.LocalUser).Translate(typeof(SecurityIdentifier)),
                };

                // Act
                var scripts = new DirectoryInfo(sandbox.ScriptDirectory).GetAccessControl();
                var results = new DirectoryInfo(sandbox.ResultDirectory).GetAccessControl();
                var scriptRules = scripts.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                var resultRules = results.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();

                // Assert
                Assert.True(scripts.AreAccessRulesProtected);
                Assert.True(results.AreAccessRulesProtected);
                foreach (var sid in broad)
                {
                    Assert.DoesNotContain(scriptRules, r => sid.Equals(r.IdentityReference));
                    Assert.DoesNotContain(resultRules, r => sid.Equals(r.IdentityReference));
                }
                const FileSystemRights Write = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
                Assert.DoesNotContain(scriptRules, r => runAs.Any(sid => sid.Equals(r.IdentityReference)) && (r.FileSystemRights & Write) != 0);
            }
        }

        [Fact]
        public async Task ClientOnAnotherComputer_ThroughSmb_CannotOpenThePipeEvenWhenGranted()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason
            if (!IsServerServiceRunning()) return; // The Server (LanmanServer) service is not running, so no SMB client can be simulated.

            // Arrange: the test account is granted, and connects through \\<machine>\pipe\..., i.e. over SMB as a remote
            // client. The identifier is told to report an administrator, so nothing but the pipe's own remote-client
            // rejection can stop it.
            var ct = CancellationToken.None;
            string testAccount;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                testAccount = identity.Name;
            }
            await _repository.UpsertAsync(new ServiceDto { Name = ServiceName, ExecutablePath = "C:\\a.exe", Parameters = "--secret", RunAsLocalSystem = false, UserAccount = testAccount }, preserveExistingRuntimeState: false, preserveExistingCredentials: false, cancellationToken: ct);
            _host.StartListening();
            _identifier.IsAdministrator = true;
            var frames = new NamedPipesService(_pipeName);

            // Act: the remote open is refused by the pipe itself, before any request can be sent
            var opened = false;
            var error = await Record.ExceptionAsync(async () =>
            {
                using (var remote = new NamedPipeClientStream(Environment.MachineName, _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
                {
                    await remote.ConnectAsync(10000, ct);
                    opened = true;
                    await frames.WriteAsync(remote, new IpcRequestDto { Action = AppConfig.ServyHostGetByNameAction, ServiceName = ServiceName }, ct);
                    await frames.ReadAsync<IpcResponseDto>(remote, ct);
                }
            });

            // Assert: never connected, never identified, and refused by the pipe itself - access denied - not by a missing
            // SMB path or a timeout; the same account still connects locally
            Assert.NotNull(error);
            Assert.False(opened, "A client on another computer opened the pipe: " + error);
            Assert.IsType<UnauthorizedAccessException>(error);
            Assert.Null(_identifier.LastWasRemote);
            _identifier.IsAdministrator = false;
            Assert.NotNull(await Task.Run(() => Client().GetByName(ServiceName, ct), ct));
        }

        [Fact]
        public async Task LocalClient_IsStillIdentifiedAsLocalAndServed_NowThatOnlyErrorPipeLocalMeansLocal()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: an ordinary local client, the one case for which GetNamedPipeClientComputerName fails with
            // ERROR_PIPE_LOCAL. Every other failure of that call is now read as "not proven local" and denied
            // (#7350), so this pins that the local path is still served.
            var ct = CancellationToken.None;
            await SeedAsync(ServiceName);
            _host.StartListening();

            // Act
            var config = await Task.Run(() => Client().GetByName(ServiceName, ct), ct);

            // Assert
            Assert.False(_identifier.LastWasRemote);
            Assert.NotNull(config);
            Assert.Equal("C:\\app.exe", config.ExecutablePath);
        }

        /// <summary>
        /// Tells whether the Server (<c>LanmanServer</c>) service is running; a client can only reach a pipe through
        /// <c>\\&lt;machine&gt;\pipe\...</c> over SMB while it is.
        /// </summary>
        private static bool IsServerServiceRunning()
        {
            using (var server = new System.ServiceProcess.ServiceController("LanmanServer"))
                return server.Status == System.ServiceProcess.ServiceControllerStatus.Running;
        }

        /// <summary>
        /// Connects to the host's pipe while impersonating a token, and returns <c>CONNECTED</c> or <c>ERROR</c> and the exception.
        /// </summary>
        private string ConnectAs(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token)
        {
            return WindowsIdentity.RunImpersonated(token, () =>
            {
                try
                {
                    using (var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut))
                        client.Connect(5000);
                    return "CONNECTED";
                }
                catch (Exception ex)
                {
                    return "ERROR " + ex.GetType().Name + ": " + ex.Message;
                }
            });
        }

        private List<(PipeSecurity Requested, NamedPipeServerStream Stream)> TrackCreatedInstances()
        {
            var created = new List<(PipeSecurity Requested, NamedPipeServerStream Stream)>();
            var inner = _host.ServerStreamFactory;
            _host.ServerStreamFactory = (name, security) =>
            {
                var stream = inner(name, security);
                lock (created) created.Add((security, stream));
                return stream;
            };
            return created;
        }

        private static async Task WaitForInstanceCreatedWithAsync(List<(PipeSecurity Requested, NamedPipeServerStream Stream)> created, SecurityIdentifier grantee, CancellationToken ct)
        {
            for (var i = 0; i < TestTimeouts.CiGenerousMs / 25; i++)
            {
                lock (created)
                {
                    var match = created.Where(c => c.Requested.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().Any(r => grantee.Equals(r.IdentityReference)))
                        .Select(c => c.Stream).LastOrDefault();
                    if (match != null) return;
                }
                await Task.Delay(25, ct);
            }
            throw new TimeoutException("No pipe instance was created with the expected grant.");
        }

        /// <summary>
        /// Reads the pipe's security descriptor through the newest instance that is still open: every instance of a pipe
        /// name shares one descriptor, and the older ones may have served a client and been closed already.
        /// </summary>
        private static List<PipeAccessRule> KernelRules(List<(PipeSecurity Requested, NamedPipeServerStream Stream)> created)
        {
            List<NamedPipeServerStream> streams;
            lock (created) streams = created.Select(c => c.Stream).Reverse().ToList();

            foreach (var stream in streams)
            {
                try
                {
                    return stream.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
                }
                catch (ObjectDisposedException)
                {
                    // Served a client and closed; the next one shares the same descriptor
                }
            }

            throw new InvalidOperationException("No pipe instance is open.");
        }

        #region Test doubles

        /// <summary>
        /// Runs a named pipe client as another account through a scheduled task, and owns the local user, the tasks and
        /// the folder it needs; everything is removed on dispose.
        /// </summary>
        private sealed class AccountSandbox : IDisposable
        {
            private readonly string _pipeName;
            private string _directory = string.Empty;
            private readonly string _taskPrefix = "ServyPipeTest_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            private readonly List<string> _tasks = new List<string>();
            private int _run;

            /// <summary>
            /// Whether this instance created <see cref="_directory"/>, so <see cref="Dispose"/> never deletes a folder the
            /// run did not create (the constructor refuses a pre-existing one).
            /// </summary>
            private bool _directoryCreated;

            /// <summary>
            /// Initializes a new instance of the <see cref="AccountSandbox"/> class. When it throws part way, it removes what
            /// it had created so far, because the caller's <c>using</c> never receives the instance and cannot dispose it.
            /// </summary>
            /// <param name="pipeName">The name of the pipe the scheduled tasks connect to.</param>
            public AccountSandbox(string pipeName)
            {
                _pipeName = pipeName;
                LocalUser = "svypt" + Guid.NewGuid().ToString("N").Substring(0, 10);
                // net.exe asks for confirmation, and so fails without a console, for a password longer than 14 characters
                LocalUserPassword = "Aa1!" + Guid.NewGuid().ToString("N").Substring(0, 10);

                try
                {
                    Initialize();
                }
                catch
                {
                    // A constructor that throws is never disposed by the caller's "using": undo what it did so far
                    Dispose();
                    throw;
                }
            }

            /// <summary>
            /// Gets the local name of the built-in <c>Performance Log Users</c> group (SID <c>S-1-5-32-559</c>), which is
            /// translated on a localized Windows.
            /// </summary>
            /// <returns>The group name without the <c>BUILTIN</c> prefix.</returns>
            private static string ResolvePerformanceLogUsersGroup()
            {
                var account = (NTAccount)new SecurityIdentifier("S-1-5-32-559").Translate(typeof(NTAccount));
                var name = account.Value;
                return name.Substring(name.LastIndexOf('\\') + 1);
            }

            /// <summary>
            /// Creates the local user, adds it to the group, and creates the protected script and result folders.
            /// </summary>
            private void Initialize()
            {
                // A plain local user. Performance Log Users holds "Log on as a batch job" by default, which a scheduled
                // task needs, and grants nothing on the pipe.
                Run("net.exe", $"user {LocalUser} {LocalUserPassword} /add");
                Run("net.exe", $"localgroup \"{ResolvePerformanceLogUsersGroup()}\" {LocalUser} /add");

                // The scripts run as SYSTEM, Network Service, Local Service and the local user, so no one else may be able to
                // replace them: a uniquely named folder directly under the drive root (there is no shared parent to squat),
                // refused if it already exists, created with its protected DACL in one call. The run-as accounts may read
                // and execute the scripts and write only into the "out" subfolder that holds the result files.
                _directory = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "ServyPipeTests_" + _taskPrefix);
                if (Directory.Exists(_directory))
                    throw new InvalidOperationException($"'{_directory}' already exists; refusing a directory this run did not create.");

                var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                var runAs = new[]
                {
                    new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null),
                    new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
                    (SecurityIdentifier)new NTAccount(Environment.MachineName, LocalUser).Translate(typeof(SecurityIdentifier)),
                };

                var scripts = ProtectedSecurity(system, admins);
                foreach (var sid in runAs) scripts.AddAccessRule(Rule(sid, FileSystemRights.ReadAndExecute));
                new DirectoryInfo(_directory).Create(scripts);
                _directoryCreated = true;

                var results = ProtectedSecurity(system, admins);
                foreach (var sid in runAs) results.AddAccessRule(Rule(sid, FileSystemRights.Modify));
                new DirectoryInfo(ResultDirectory).Create(results);
            }

            /// <summary>
            /// Gets the folder that holds the scripts the scheduled tasks run.
            /// </summary>
            public string ScriptDirectory => _directory;

            /// <summary>
            /// Gets the subfolder the run-as accounts write their result files into.
            /// </summary>
            public string ResultDirectory => Path.Combine(_directory, "out");

            /// <summary>
            /// Creates a protected (no inherited rules) security descriptor that grants full control to the given owners.
            /// </summary>
            /// <param name="owners">The accounts that get full control.</param>
            /// <returns>The descriptor, ready for more rules.</returns>
            private static DirectorySecurity ProtectedSecurity(params SecurityIdentifier[] owners)
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                foreach (var sid in owners) security.AddAccessRule(Rule(sid, FileSystemRights.FullControl));
                return security;
            }

            /// <summary>
            /// Creates an allow rule that is inherited by every file and subfolder.
            /// </summary>
            /// <param name="sid">The account.</param>
            /// <param name="rights">The rights to allow.</param>
            /// <returns>The rule.</returns>
            private static FileSystemAccessRule Rule(SecurityIdentifier sid, FileSystemRights rights)
                => new FileSystemAccessRule(sid, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

            public string LocalUser { get; }

            public string LocalUserPassword { get; }

            /// <summary>
            /// Logs the local user on with a network logon, whose token carries <c>NT AUTHORITY\NETWORK</c>.
            /// </summary>
            public Microsoft.Win32.SafeHandles.SafeAccessTokenHandle NetworkLogon()
            {
                const int Logon32LogonNetwork = 3;
                const int Logon32ProviderDefault = 0;
                Assert.True(LogonUser(LocalUser, ".", LocalUserPassword, Logon32LogonNetwork, Logon32ProviderDefault, out var token),
                    $"LogonUser (network) failed: {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
                return token;
            }

            [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            private static extern bool LogonUser(string userName, string domain, string password, int logonType, int logonProvider, out Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token);

            /// <summary>
            /// Connects to the pipe as the account and returns <c>CONNECTED</c>, or <c>ERROR</c> and the exception, or
            /// <c>TIMEOUT</c> and the scheduled task's status when the task wrote no result within 180 s.
            /// </summary>
            public async Task<string> ConnectAsAsync(string runAs, string password, CancellationToken ct)
            {
                var run = ++_run;
                var output = Path.Combine(ResultDirectory, $"out{run}.txt");
                var script = Path.Combine(_directory, $"c{run}.ps1");
                File.WriteAllText(script,
                    "$out = '" + output + "'\r\n" +
                    "try {\r\n" +
                    "  $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', '" + _pipeName + "', [System.IO.Pipes.PipeDirection]::InOut)\r\n" +
                    "  $c.Connect(5000)\r\n" +
                    "  $c.Dispose()\r\n" +
                    "  Set-Content -LiteralPath $out -Value 'CONNECTED'\r\n" +
                    "} catch {\r\n" +
                    "  $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }\r\n" +
                    "  Set-Content -LiteralPath $out -Value ('ERROR ' + $e.GetType().Name + ': ' + $e.Message + ' as ' + [Security.Principal.WindowsIdentity]::GetCurrent().Name)\r\n" +
                    "}\r\n");

                var task = $"{_taskPrefix}_{run}";
                _tasks.Add(task);
                var command = $"powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File {script}";
                Run("schtasks.exe", $"/Create /F /TN {task} /SC ONCE /ST 23:59 /RU \"{runAs}\"" + (password == null ? "" : $" /RP \"{password}\"") + $" /TR \"{command}\"");
                Run("schtasks.exe", $"/Run /TN {task}");

                // A first-ever logon of a service account on a slow runner can take minutes to start powershell.exe
                for (var i = 0; i < 720; i++)
                {
                    if (File.Exists(output))
                    {
                        try
                        {
                            var text = File.ReadAllText(output).Trim();
                            if (text.Length > 0) return text;
                        }
                        catch (IOException)
                        {
                            // Still being written
                        }
                    }
                    await Task.Delay(250, ct);

                    // Nothing after 60 s: ask the scheduler to start the task again (ignored while an instance is still running)
                    if (i == 239) TryRun("schtasks.exe", $"/Run /TN {task}");
                }

                var (_, status) = Execute("schtasks.exe", $"/Query /TN {task} /V /FO LIST");
                var details = string.Join(" | ", status.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Status:") || l.StartsWith("Last Result:") || l.StartsWith("Last Run Time:")));
                return $"TIMEOUT: the scheduled task as '{runAs}' wrote nothing in 180 s ({details})";
            }

            public void Dispose()
            {
                foreach (var task in _tasks)
                    TryRun("schtasks.exe", $"/Delete /F /TN {task}");
                TryRun("net.exe", $"user {LocalUser} /delete");
                if (_directoryCreated)
                {
                    try { Directory.Delete(_directory, recursive: true); } catch { /* best effort */ }
                }
            }

            private static void Run(string file, string arguments)
            {
                var (exitCode, output) = Execute(file, arguments);
                Assert.True(exitCode == 0, $"{file} {arguments} failed ({exitCode}): {output}");
            }

            private static void TryRun(string file, string arguments)
            {
                try { Execute(file, arguments); } catch { /* best effort */ }
            }

            private static (int ExitCode, string Output) Execute(string file, string arguments)
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, file), arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };

                using (var process = System.Diagnostics.Process.Start(psi))
                {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    process.WaitForExit();
                    return (process.ExitCode, stdout.Result + stderr.Result);
                }
            }
        }

        /// <summary>
        /// Wraps the production <see cref="PipeCallerIdentifier"/> and replaces its administrator answer, so the tests
        /// can play a service account (or an administrator) from an elevated test process.
        /// </summary>
        private sealed class SwitchableCallerIdentifier : IPipeCallerIdentifier
        {
            private readonly PipeCallerIdentifier _inner = new PipeCallerIdentifier();

            public bool IsAdministrator { get; set; }

            /// <summary>
            /// Pins the client through the production identifier, unchanged.
            /// </summary>
            /// <param name="connectedServer">The connected server end of the pipe.</param>
            /// <returns>The production identifier's pin.</returns>
            public PipeClientPin Pin(NamedPipeServerStream connectedServer) => _inner.Pin(connectedServer);

            public PipeCaller Identify(NamedPipeServerStream connectedServer, PipeClientPin pin)
            {
                var identified = _inner.Identify(connectedServer, pin);
                LastWasRemote = identified.IsRemote;
                return new PipeCaller(identified.ProcessId, IsAdministrator, identified.IsRemote);
            }

            public bool? LastWasRemote { get; private set; }
        }

        /// <summary>
        /// A shared in-memory SQLite database kept alive by a master connection, migrated by the production initializer.
        /// </summary>
        private sealed class InMemoryDbContext : IAppDbContext, IDisposable
        {
            // System.Data.SQLite has no Mode or Cache keyword and reads "Data Source=<name>" as a file in the working directory,
            // so the named shared-cache memory database is requested through FullUri.
            private readonly string _connectionString = $"FullUri=file:ServyHostTests_{Guid.NewGuid():N}?mode=memory&cache=shared;";
            private readonly SQLiteConnection _master;

            public InMemoryDbContext()
            {
                _master = new SQLiteConnection(_connectionString);
                _master.Open();
            }

            public void Initialize() => SQLiteDbInitializer.Initialize(_master);

            public DbConnection CreateConnection() => new SQLiteConnection(_connectionString);

            public void Dispose() => _master.Dispose();
        }

        /// <summary>
        /// Stores secrets as is, so the tests can read what the host decrypted and what it left in the database.
        /// </summary>
        private sealed class PassThroughSecureData : ISecureData
        {
            public string Encrypt(string plainText) => plainText;

            public string Decrypt(string cipherText) => cipherText;

            public void Dispose()
            {
            }
        }

        #endregion
    }
}
