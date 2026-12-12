using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Core.UnitTests.Logging;
using Servy.Testing;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Servy.Core.UnitTests.Security
{
    /// <summary>
    /// Covers the decisions <see cref="ServyExePermissionsHardener"/> makes before and around the ACL writes: which
    /// status each precondition leads to, which files it hardens with which rights, how each outcome is reported, and
    /// which accounts a re-apply covers. The seams replace elevation, account resolution, group membership and the
    /// hard link count, and the vault is a temporary directory, so every ACL rewritten here belongs to an item the test
    /// created; what the hardening leaves on each file is covered by
    /// <c>ServyExePermissionsHardenerIntegrationTests</c>. Outcomes are told apart by the log, hence the
    /// sequential logger collection.
    /// </summary>
    [Collection(LoggerCollection.Name)]
    public class ServyExePermissionsHardenerTests : TempDirectoryTestBase
    {
        /// <summary>The service the tests harden an account for.</summary>
        private const string ServiceName = "svc-one";

        /// <summary>The folder that holds one log folder per service, relative to the vault.</summary>
        private static readonly string ServiceLogsRoot = Path.Combine(AppConfig.LogsFolderName, AppConfig.ServiceLogsFolderName);

        /// <summary>The only folder the hardening lets the account of <see cref="ServiceName"/> write, relative to the vault.</summary>
        private static readonly string ServiceLogsFolder = Path.Combine(ServiceLogsRoot, ServiceName);

        /// <summary>The services the tests harden an account for.</summary>
        private static readonly IReadOnlyCollection<string> Services = new[] { ServiceName };

        private static readonly SecurityIdentifier LocalServiceSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);

        #region Constructor and candidates

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Constructor_BlankVaultDirectory_Throws(string? vaultDirectory)
        {
            // Arrange & Act
            var ex = Record.Exception(() => new ServyExePermissionsHardener(vaultDirectory!));

            // Assert
            var argumentException = Assert.IsType<ArgumentException>(ex);
            Assert.Equal("vaultDirectory", argumentException.ParamName);
        }

        [Fact]
        public void Constructor_Default_HardensTheProgramDataVault()
        {
            // Arrange & Act
            var sut = new ServyExePermissionsHardener();

            // Assert
            Assert.Equal(AppConfig.ProgramDataPath, sut.VaultDirectory);
        }

#if DEBUG
        [Fact]
        public void Constructor_Default_GrantsTheDebugBuildOutputFolder()
        {
            // Arrange & Act
            var sut = new ServyExePermissionsHardener();

            // Assert: Debug builds run the wrappers and the restarter from the build output folder (#8374)
            Assert.Equal(AppDomain.CurrentDomain.BaseDirectory, sut.DebugBinaryDirectory);
        }
#endif

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("LocalSystem", false)]
        [InlineData(@"NT AUTHORITY\SYSTEM", false)]
        [InlineData(@"  .\LocalSystem  ", false)]
        [InlineData(@".\svc-servy", true)]
        [InlineData(@"NT AUTHORITY\LocalService", true)]
        [InlineData(@"DOMAIN\gMSA$", true)]
        public void IsHardeningCandidate_EveryAccountButLocalSystem(string? account, bool expected)
        {
            // Arrange & Act
            var actual = ServyExePermissionsHardener.IsHardeningCandidate(account);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void GetServiceAccounts_KeepsDistinctNonLocalSystemAccountsInFirstSeenOrder()
        {
            // Arrange
            var services = new List<ServiceDto>
            {
                new ServiceDto { Name = "a", RunAsLocalSystem = true, UserAccount = null },
                new ServiceDto { Name = "b", RunAsLocalSystem = false, UserAccount = @" .\svc-one " },
                new ServiceDto { Name = "c", RunAsLocalSystem = false, UserAccount = @".\SVC-ONE" },
                new ServiceDto { Name = "d", RunAsLocalSystem = null, UserAccount = @"NT AUTHORITY\LocalService" },
                new ServiceDto { Name = "e", RunAsLocalSystem = false, UserAccount = "   " },
                new ServiceDto { Name = "f", RunAsLocalSystem = false, UserAccount = "LocalSystem" },
                new ServiceDto { Name = "g", RunAsLocalSystem = true, UserAccount = @".\stale-account" },
                null!,
            };

            // Act
            var accounts = ServyExePermissionsHardener.GetServiceAccounts(services);

            // Assert
            Assert.Equal(new[] { @".\svc-one", @"NT AUTHORITY\LocalService" }, accounts);
        }

        [Fact]
        public void GetServiceAccounts_NullServices_ReturnsEmpty()
        {
            // Arrange & Act
            var accounts = ServyExePermissionsHardener.GetServiceAccounts(null!);

            // Assert
            Assert.Empty(accounts);
        }

        #endregion

        #region Harden preconditions

        [Fact]
        public void Harden_NotElevated_ChangesNothing()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { Elevated = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.NotElevated, result.Status);
            Assert.Equal(0, sut.ResolveCalls);
            Assert.Empty(result.GrantedFolders);
        }

        [Fact]
        public void Harden_VaultMissing_ChangesNothing()
        {
            // Arrange
            var sut = new TestableHardener(Path.Combine(TempDirectory, "absent"));

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.VaultNotFound, result.Status);
            Assert.Equal(0, sut.ResolveCalls);
            Assert.False(Directory.Exists(Path.Combine(TempDirectory, "absent")));
        }

        [Fact]
        public void Harden_AccountDoesNotResolve_ChangesNothing()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { Sid = null };

            // Act
            var result = sut.Harden("nobody", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InvalidAccount, result.Status);
            Assert.Contains("could not be resolved", result.Reason);
            Assert.False(ItemHasAce(TempDirectory, LocalServiceSid));
        }

        [Theory]
        [InlineData(WellKnownSidType.WorldSid)]
        [InlineData(WellKnownSidType.BuiltinUsersSid)]
        [InlineData(WellKnownSidType.AuthenticatedUserSid)]
        public void Harden_BroadGroup_IsRefused(WellKnownSidType broadGroup)
        {
            // Arrange
            var sid = new SecurityIdentifier(broadGroup, null);
            var sut = new TestableHardener(TempDirectory) { Sid = sid };

            // Act
            var result = sut.Harden("group", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InvalidAccount, result.Status);
            Assert.Contains("broad group", result.Reason);
            Assert.False(ItemHasAce(TempDirectory, sid));
        }

        [Theory]
        [InlineData(WellKnownSidType.BuiltinAdministratorsSid)]
        [InlineData(WellKnownSidType.LocalSystemSid)]
        public void Harden_AdministratorsOrLocalSystem_IsSkippedWithoutAMembershipQuery(WellKnownSidType principal)
        {
            // Arrange
            var sid = new SecurityIdentifier(principal, null);
            var sut = new TestableHardener(TempDirectory) { Sid = sid };

            // Act
            var result = sut.Harden("admin", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Skipped, result.Status);
            Assert.Contains("protected administrative principal", result.Reason);
            Assert.Equal(0, sut.MembershipCalls);
            Assert.Empty(result.GrantedFolders);
        }

        [Fact]
        public void Harden_MemberOfAdministrators_IsSkipped()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = true };

            // Act
            var result = sut.Harden("admin-member", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Skipped, result.Status);
            Assert.Contains("member of Administrators", result.Reason);
            Assert.Empty(result.GrantedFolders);
            Assert.False(ItemHasAce(TempDirectory, LocalServiceSid));
        }

        [Fact]
        public void Harden_NotAMember_GrantsTheWritableFoldersAndReportsEveryRequiredFileMissing()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Incomplete, result.Status);
            Assert.Equal(new[] { ServiceLogsFolder }, result.GrantedFolders);
            Assert.False(ItemHasAce(TempDirectory, LocalServiceSid));
            foreach (var folder in result.GrantedFolders)
            {
                Assert.True(Directory.Exists(Path.Combine(TempDirectory, folder)), $"{folder} was created");
                Assert.True(ItemHasAce(Path.Combine(TempDirectory, folder), LocalServiceSid), $"{folder} was granted");
            }
            Assert.Empty(result.Hardened);
            Assert.Empty(result.Failed);
            Assert.Contains(AppConfig.ServyServiceUIExe, result.Missing);
            Assert.Contains(AppConfig.ServyServiceCLIExe, result.Missing);
            Assert.Contains(AppConfig.ServyRestarterExe, result.Missing);
            Assert.DoesNotContain(result.Missing, m => m.StartsWith(AppConfig.DbFolderName + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.DoesNotContain(result.Missing, m => m.StartsWith(AppConfig.SecurityFolderName + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.Equal(new[]
            {
                "Servy.Service.Net48.exe", "Servy.Service.Net48.exe.config",
                "Servy.Service.CLI.Net48.exe", "Servy.Service.CLI.Net48.exe.config",
                "Servy.Restarter.Net48.exe", "Servy.Restarter.Net48.exe.config",
                ServyExePermissionsHardener.ServiceSettingsFileName, ServyExePermissionsHardener.RestarterSettingsFileName,
            }, result.Skipped);
        }

        [Fact]
        public async Task Harden_MembershipUnknown_HardensAndSaysSo()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = null };

            // Act
            var capture = await LogCapture.RunAsync(() => Task.FromResult(sut.Harden("svc", Services, CancellationToken.None)));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Incomplete, capture.Result.Status);
            Assert.Single(capture.Result.GrantedFolders);
            Assert.Contains("Could not rule out that 'svc' is a member of Administrators", capture.Log);
        }

        [Fact]
        public void Harden_Cancelled_StopsBeforeTheFiles()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var ex = Record.Exception(() => sut.Harden("svc", Services, cts.Token));

                // Assert
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
            }
        }

        [Fact]
        public void Harden_CancelledBeforeTheCall_GrantsNoFolder()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = false };
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var ex = Record.Exception(() => sut.Harden("svc", Services, cts.Token));

                // Assert: the token is already cancelled, so the first check reached (in front of the closed folders)
                // throws before any writable folder is created
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                foreach (var folder in ServyExePermissionsHardener.GetWritableFolders(Services))
                    Assert.False(Directory.Exists(Path.Combine(TempDirectory, folder)), $"{folder} was granted after cancellation");
            }
        }

        [Fact]
        public void Harden_CancelledWhileTheLastClosedFolderIsRevoked_GrantsNoFolder()
        {
            // Arrange: recovery\ is the last closed folder (GetClosedFolders_AreTheDatabaseTheKeysTheLogsAndTheLegacyRecoveryFolder),
            // so a cancellation raised while its only file is revoked is first seen by the check in front of the writable folders (#7940)
            var recovery = GrantedFolder(AppConfig.RecoveryFolderName, LocalServiceSid);
            var counter = Path.Combine(recovery, "svc-one_restartAttempts.dat");
            File.WriteAllText(counter, "2");
            AddAce(counter, LocalServiceSid);
            using (var cts = new CancellationTokenSource())
            {
                var sut = new TestableHardener(TempDirectory)
                {
                    IsMember = false,
                    HardLinkCount = _ => { cts.Cancel(); return 1; }
                };

                // Act
                var ex = Record.Exception(() => sut.Harden("svc", Services, cts.Token));

                // Assert: GrantFolderAccess creates each folder it grants, so the service log folder must not exist
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(new[] { "svc-one_restartAttempts.dat" }, sut.HardLinkQueries);
                Assert.False(Directory.Exists(Path.Combine(TempDirectory, ServiceLogsFolder)));
            }
        }

        [Fact]
        public void Harden_CancelledDuringTheFirstFile_DoesNotTouchTheNextFile()
        {
            // Arrange
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe), "ui");
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe), "cli");
            using (var cts = new CancellationTokenSource())
            {
                var sut = new TestableHardener(TempDirectory)
                {
                    IsMember = false,
                    HardLinkCount = _ => { cts.Cancel(); return 1; }
                };

                // Act
                var ex = Record.Exception(() => sut.Harden("svc", Services, cts.Token));

                // Assert: the first file finishes, the check before the second one stops the loop
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, sut.HardLinkQueries);
            }
        }

        [Fact]
        public void Harden_OneFileThrows_IsReportedAsFailedAndTheNextFileIsStillProcessed()
        {
            // Arrange
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe), "ui");
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe), "cli");
            var sut = new TestableHardener(TempDirectory)
            {
                IsMember = false,
                HardLinkCount = path => Path.GetFileName(path) == AppConfig.ServyServiceUIExe
                    ? throw new IOException("The process cannot access the file because it is being used by another process.")
                    : 1
            };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Contains(AppConfig.ServyServiceUIExe, result.Failed);
            Assert.DoesNotContain(AppConfig.ServyServiceUIExe, result.Hardened);
            Assert.Contains(AppConfig.ServyServiceCLIExe, sut.HardLinkQueries);
        }

        [Fact]
        public void Harden_HardLinkCountUnreadable_IsNotTouchedAndFails()
        {
            // Arrange: GetHardLinkCount answers -1 for a file whose link count cannot be read
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe), "ui");
            var sut = new TestableHardener(TempDirectory) { IsMember = false, HardLinkCount = _ => -1 };

            // Act
            var capture = LogCapture.Run(() => sut.Harden("svc", Services, CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Contains(AppConfig.ServyServiceUIExe, capture.Result.Failed);
            Assert.DoesNotContain(AppConfig.ServyServiceUIExe, capture.Result.Hardened);
            Assert.Contains("its hard link count could not be verified", capture.Log);
        }

        [Fact]
        public async Task Harden_ServiceLogsFolderCannotBeCreated_IsReportedAsFailedAndTheFilesAreStillHardened()
        {
            // Arrange: a regular file sits where logs\services\svc-one\ belongs, so creating that folder throws
            Directory.CreateDirectory(Path.Combine(TempDirectory, ServiceLogsRoot));
            File.WriteAllText(Path.Combine(TempDirectory, ServiceLogsFolder), "not a folder");
            File.WriteAllText(Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe), "ui");
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var capture = await LogCapture.RunAsync(() => Task.FromResult(sut.Harden("svc", Services, CancellationToken.None)));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Contains(ServiceLogsFolder, capture.Result.Failed);
            Assert.Empty(capture.Result.GrantedFolders);
            Assert.Contains(AppConfig.ServyServiceUIExe, capture.Result.Hardened);
            Assert.Contains($"Failed to grant 'svc' access to '{ServiceLogsFolder}'", capture.Log);
        }

        [Fact]
        public void Harden_PreviousVersionGrants_AreRemovedFromTheDatabaseTheKeysAndTheLogs()
        {
            // Arrange: what earlier versions granted - the db\ and logs\ folder grants, Read and Write on Servy.db,
            // Read on the key - plus another account's entries, which must stay
            var db = GrantedFolder(AppConfig.DbFolderName, LocalServiceSid);
            var database = Path.Combine(db, AppConfig.DatabaseFileName);
            File.WriteAllText(database, "db");
            AddAce(database, LocalServiceSid);
            AddAce(database, NetworkServiceSid);
            var security = Path.Combine(TempDirectory, AppConfig.SecurityFolderName);
            Directory.CreateDirectory(security);
            var key = Path.Combine(security, AppConfig.AESKeyFileName);
            File.WriteAllText(key, "key");
            AddAce(key, LocalServiceSid);
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);

            // ... and an earlier layout: a grant on logs\services\ itself and on a log in it, and the folder of a service
            // the account no longer runs
            var serviceLogs = GrantedFolder(ServiceLogsRoot, LocalServiceSid);
            var movedLog = Path.Combine(serviceLogs, AppConfig.ServyServiceLogFileName);
            File.WriteAllText(movedLog, "log");
            AddAce(movedLog, LocalServiceSid);
            var formerService = GrantedFolder(Path.Combine(ServiceLogsRoot, "former-svc"), LocalServiceSid);
            var formerLog = Path.Combine(formerService, AppConfig.ServyServiceLogFileName);
            File.WriteAllText(formerLog, "log");
            AddAce(formerLog, LocalServiceSid);
            AddAce(formerLog, NetworkServiceSid);
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Empty(result.Failed);
            foreach (var item in new[] { db, database, key, logs, serviceLogs, movedLog, formerService, formerLog })
                Assert.False(ItemHasAce(item, LocalServiceSid), $"{item} still names the account");
            Assert.True(ItemHasAce(database, NetworkServiceSid));
            Assert.True(ItemHasAce(formerLog, NetworkServiceSid));
            Assert.True(File.Exists(movedLog));

            // ... and the only folder it can write is logs\services\svc-one\
            Assert.Equal(new[] { ServiceLogsFolder }, result.GrantedFolders);
            Assert.True(ItemHasAce(Path.Combine(TempDirectory, ServiceLogsFolder), LocalServiceSid));
        }

        [Fact]
        public void Harden_PreviousVersionGrants_AreRemovedFromTheLegacyRecoveryFolder()
        {
            // Arrange: the write grant earlier versions gave on recovery\ and a counter file in it, which the migration has
            // not deleted yet, plus another account's entry on the file, which must stay (#7532)
            var recovery = GrantedFolder(AppConfig.RecoveryFolderName, LocalServiceSid);
            var counter = Path.Combine(recovery, "svc-one_restartAttempts.dat");
            File.WriteAllText(counter, "2");
            AddAce(counter, LocalServiceSid);
            AddAce(counter, NetworkServiceSid);
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Empty(result.Failed);
            Assert.Contains(AppConfig.RecoveryFolderName, result.Revoked);
            Assert.Contains(Path.Combine(AppConfig.RecoveryFolderName, "svc-one_restartAttempts.dat"), result.Revoked);
            Assert.False(ItemHasAce(recovery, LocalServiceSid), "recovery\\ still names the account");
            Assert.False(ItemHasAce(counter, LocalServiceSid), "the counter file still names the account");
            Assert.True(ItemHasAce(counter, NetworkServiceSid));
            Assert.Equal("2", File.ReadAllText(counter));
        }

        #endregion

        #region GetTargetFiles

        [Fact]
        public void GetWritableFolders_IsTheLogFolderOfEachService()
        {
            // Arrange & Act
            var folders = ServyExePermissionsHardener.GetWritableFolders(new[] { "svc-one", "SVC-ONE", "  ", null!, "My:Svc" });

            // Assert: one folder per distinct service; logs\services\ itself, the database, the keys, the administrative
            // logs and the vault root are deliberately absent
            Assert.Equal(new[] { Path.Combine("logs", "services", "svc-one"), Path.Combine("logs", "services", "My%3ASvc") }, folders);
        }

        [Fact]
        public void GetWritableFolders_NoService_IsEmpty()
        {
            // Arrange & Act
            var folders = ServyExePermissionsHardener.GetWritableFolders(null!);

            // Assert
            Assert.Empty(folders);
        }

        [Fact]
        public void Harden_TwoServices_GrantsBothFoldersAndNotTheSharedOne()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", new[] { "svc-one", "svc-two" }, CancellationToken.None);

            // Assert
            Assert.Equal(new[] { Path.Combine(ServiceLogsRoot, "svc-one"), Path.Combine(ServiceLogsRoot, "svc-two") }, result.GrantedFolders);
            Assert.True(ItemHasAce(Path.Combine(TempDirectory, ServiceLogsRoot, "svc-one"), LocalServiceSid));
            Assert.True(ItemHasAce(Path.Combine(TempDirectory, ServiceLogsRoot, "svc-two"), LocalServiceSid));
            Assert.False(ItemHasAce(Path.Combine(TempDirectory, ServiceLogsRoot), LocalServiceSid));
        }

        [Fact]
        public void Harden_AnotherServiceFolderGrantedToAnotherAccount_IsLeftAlone()
        {
            // Arrange
            var other = GrantedFolder(Path.Combine(ServiceLogsRoot, "svc-two"), NetworkServiceSid);
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Empty(result.Failed);
            Assert.True(ItemHasAce(other, NetworkServiceSid));
            Assert.False(ItemHasAce(other, LocalServiceSid));
            Assert.DoesNotContain(Path.Combine(ServiceLogsRoot, "svc-two"), result.Revoked);
        }

        [Fact]
        public void GetClosedFolders_AreTheDatabaseTheKeysTheLogsAndTheLegacyRecoveryFolder()
        {
            // Arrange & Act
            var folders = ServyExePermissionsHardener.GetClosedFolders();

            // Assert
            Assert.Equal(new[] { "db", "security", "logs", "recovery" }, folders);
        }

        [Fact]
        public void GetWritableFolderFileRights_ServiceLogs_AreReadWriteDelete()
        {
            // Arrange & Act
            var rights = ServyExePermissionsHardener.GetWritableFolderFileRights();

            // Assert: the logger rotates its files, so Delete is needed here
            Assert.Equal(FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete, rights);
        }

        [Fact]
        public void GetTargetFiles_ListsEveryFileWithItsRights()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act
            var targets = sut.GetTargetFiles().ToDictionary(t => t.RelativePath);

            // Assert
            foreach (var exe in new[] { AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe })
            {
                Assert.Equal(FileSystemRights.ReadAndExecute, targets[exe].Rights);
                Assert.False(targets[exe].Optional);
            }

            foreach (var settings in new[] { "appsettings.service.json", "appsettings.restarter.json" })
            {
                Assert.Equal(FileSystemRights.Read, targets[settings].Rights);
                Assert.True(targets[settings].Optional);
                Assert.Equal(0, (int)(targets[settings].Rights & (FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete)));
            }

            // Nothing in db\ or security\ is granted any more: the wrapper reads through the Servy host
            Assert.DoesNotContain(targets.Keys, k => k.StartsWith("db" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(targets.Keys, k => k.StartsWith("security" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void GetTargetFiles_OtherBuildExecutables_AreOptionalReadAndExecuteTargets()
        {
            // Arrange: the services the .NET Framework 4.8 build installed keep running its wrappers and its restarter
            // after a switch to this build (#7945, #7946)
            var sut = new TestableHardener(TempDirectory);

            // Act
            var targets = sut.GetTargetFiles().ToDictionary(t => t.RelativePath);

            // Assert
            foreach (var exe in new[] { "Servy.Service.Net48.exe", "Servy.Service.CLI.Net48.exe", "Servy.Restarter.Net48.exe" })
            {
                Assert.True(targets.ContainsKey(exe), $"{exe} is a target");
                Assert.Equal(FileSystemRights.ReadAndExecute, targets[exe].Rights);
                Assert.True(targets[exe].Optional, $"{exe} is optional");
            }
        }

        [Fact]
        public void GetTargetFiles_OtherBuildConfigFiles_AreOptionalReadOnlyTargets()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act
            var targets = sut.GetTargetFiles().ToDictionary(t => t.RelativePath);

            // Assert
            foreach (var config in new[] { "Servy.Service.Net48.exe.config", "Servy.Service.CLI.Net48.exe.config", "Servy.Restarter.Net48.exe.config" })
            {
                Assert.True(targets.ContainsKey(config), $"{config} is a target");
                Assert.Equal(FileSystemRights.Read, targets[config].Rights);
                Assert.True(targets[config].Optional, $"{config} is optional");
            }
        }

        [Fact]
        public void GetTargetFiles_DllsInTheVault_AreOptionalReadAndExecuteTargets()
        {
            // Arrange: this build is single-file, so a DLL in the vault root belongs to the .NET Framework 4.8 wrappers
            File.WriteAllText(Path.Combine(TempDirectory, "Servy.Core.dll"), "dll");
            File.WriteAllText(Path.Combine(TempDirectory, "e_sqlite3.dll"), "dll");
            var sut = new TestableHardener(TempDirectory);

            // Act
            var targets = sut.GetTargetFiles().ToDictionary(t => t.RelativePath);

            // Assert
            foreach (var dll in new[] { "Servy.Core.dll", "e_sqlite3.dll" })
            {
                Assert.True(targets.ContainsKey(dll), $"{dll} is a target");
                Assert.Equal(FileSystemRights.ReadAndExecute, targets[dll].Rights);
                Assert.True(targets[dll].Optional, $"{dll} is optional");
            }
        }

        [Fact]
        public void Harden_OtherBuildWrapperInTheVault_IsGrantedReadAndExecute()
        {
            // Arrange: a service of the .NET Framework 4.8 build runs Servy.Service.Net48.exe under the account
            var wrapper = Path.Combine(TempDirectory, "Servy.Service.Net48.exe");
            File.WriteAllText(wrapper, "wrapper");
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var result = sut.Harden("svc", Services, CancellationToken.None);

            // Assert
            Assert.Contains("Servy.Service.Net48.exe", result.Hardened);
            Assert.Empty(result.Failed);
            var rights = new FileInfo(wrapper).GetAccessControl(AccessControlSections.Access)
                .GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(r => LocalServiceSid.Equals(r.IdentityReference) && r.AccessControlType == AccessControlType.Allow)
                .Aggregate((FileSystemRights)0, (all, r) => all | r.FileSystemRights);
            Assert.Equal(FileSystemRights.ReadAndExecute, rights & FileSystemRights.ReadAndExecute);
            Assert.Equal(0, (int)(rights & (FileSystemRights.WriteData | FileSystemRights.Delete)));
        }

        [Fact]
        public void GetTargetFiles_LegacyHandleBinariesInTheVault_AreNotHardened()
        {
            // Arrange
            // Earlier versions extracted handle64.exe / handle64a.exe here; they are deleted on start-up now and must
            // not be granted Read & Execute, or reported missing, by the hardening in the meantime.
            foreach (var legacy in AppConfig.LegacyHandleExeFileNames)
                File.WriteAllText(Path.Combine(TempDirectory, legacy), "x");
            var sut = new TestableHardener(TempDirectory);

            // Act
            var names = sut.GetTargetFiles().Select(t => t.RelativePath).ToList();

            // Assert
            Assert.DoesNotContain(names, n => n.StartsWith("handle64", StringComparison.OrdinalIgnoreCase));
        }

        #endregion

        #region ReportResult

        [Theory]
        [InlineData(ExePermissionsHardeningStatus.Hardened, true)]
        [InlineData(ExePermissionsHardeningStatus.Incomplete, true)]
        [InlineData(ExePermissionsHardeningStatus.Skipped, true)]
        [InlineData(ExePermissionsHardeningStatus.Failed, false)]
        [InlineData(ExePermissionsHardeningStatus.NotElevated, false)]
        [InlineData(ExePermissionsHardeningStatus.VaultNotFound, false)]
        [InlineData(ExePermissionsHardeningStatus.InvalidAccount, false)]
        public void ReportResult_OnlyAnOutcomeThatLeftTheAccountUnhardenedIsAFailure(ExePermissionsHardeningStatus status, bool expected)
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(status, "reason");

            // Act
            var actual = LogCapture.Run(() => ServyExePermissionsHardener.ReportResult(result));

            // Assert
            Assert.Equal(expected, actual.Result);
        }

        [Fact]
        public void ReportResult_Incomplete_NamesTheMissingFiles()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc");
            result.AddHardened("Servy.Service.exe");
            result.AddMissing("Servy.Service.CLI.exe");
            result.Complete(ExePermissionsHardeningStatus.Incomplete);

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportResult(result));

            // Assert
            Assert.Contains("1 files locked down", capture.Log);
            Assert.Contains("Not present yet, hardened once extracted: Servy.Service.CLI.exe", capture.Log);
        }

        [Fact]
        public void ReportResult_Failed_NamesTheFailedFilesAtErrorLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc");
            result.AddFailed("Servy.Restarter.exe");
            result.Complete(ExePermissionsHardeningStatus.Failed);

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportResult(result), LogLevel.Error);

            // Assert
            Assert.False(capture.Result);
            Assert.Contains("failed on: Servy.Restarter.exe", capture.Log);
            Assert.Contains("and on the next elevated start of the desktop app, the Manager or the CLI.", capture.Log);
        }

        [Fact]
        public void ReportPurgeResult_Failed_NamesTheItemsThatKeepTheirEntriesAtErrorLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("vault");
            result.AddFailed("Servy.Restarter.exe");
            result.Complete(ExePermissionsHardeningStatus.Failed);

            // Act
            var log = LogCapture.Run(() => ServyExePermissionsHardener.ReportPurgeResult(result), LogLevel.Error);

            // Assert
            Assert.Contains("failed on: Servy.Restarter.exe", log);
            Assert.Contains("tried again on the next elevated start of the desktop app, the Manager or the CLI; ", log);
            Assert.Contains("is refused every time, so its entries and owner stay until they are changed by hand", log);
        }

        [Fact]
        public void ReportPurgeResult_Revoked_NamesThePurgedItemsAtInfoLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("vault");
            result.AddRevoked(AppConfig.ServyServiceUIExe);
            result.AddRevoked(ServiceLogsFolder);
            result.Complete(ExePermissionsHardeningStatus.Revoked);

            // Act
            var log = LogCapture.Run(() => ServyExePermissionsHardener.ReportPurgeResult(result), LogLevel.Info);

            // Assert
            Assert.Contains($"Purged the non-administrative entries of Servy's vault: {AppConfig.ServyServiceUIExe}, {ServiceLogsFolder}.", log);
        }

        [Fact]
        public void ReportPurgeResult_RevokedNothing_WritesNothingAtInfoLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("vault").Complete(ExePermissionsHardeningStatus.Revoked);

            // Act
            var log = LogCapture.Run(() => ServyExePermissionsHardener.ReportPurgeResult(result), LogLevel.Info);

            // Assert: an idle start reports at Debug only
            Assert.DoesNotContain("Servy's vault", log);
        }

        [Theory]
        [InlineData(ExePermissionsHardeningStatus.Skipped, "the vault directory is a reparse point (symlink/junction)")]
        [InlineData(ExePermissionsHardeningStatus.InvalidAccount, "the account 'ghost' could not be resolved, so its grants could not be written back")]
        [InlineData(ExePermissionsHardeningStatus.VaultNotFound, "'C:\\absent' does not exist")]
        public void ReportPurgeResult_NotPurged_GivesTheReasonAtWarnLevel(ExePermissionsHardeningStatus status, string reason)
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("vault").Complete(status, reason);

            // Act
            var log = LogCapture.Run(() => ServyExePermissionsHardener.ReportPurgeResult(result), LogLevel.Warn);

            // Assert
            Assert.Contains($"Servy's vault was not purged of its non-administrative entries: {reason}.", log);
        }

        [Fact]
        public void ReportResult_NotApplied_GivesTheReason()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(ExePermissionsHardeningStatus.InvalidAccount, "the account could not be resolved");

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportResult(result), LogLevel.Error);

            // Assert
            Assert.Contains("for 'svc' was not applied: the account could not be resolved", capture.Log);
        }

        #endregion

        #region HardenAsync

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HardenAsync_BlankAccount_ReturnsFalseWithoutResolvingIt(string account)
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = await sut.HardenAsync(account, Services, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            Assert.Equal(0, sut.ResolveCalls);
        }

        [Theory]
        [InlineData("LocalSystem")]
        [InlineData(@"NT AUTHORITY\SYSTEM")]
        public async Task HardenAsync_LocalSystem_ReturnsTrueWithoutResolvingIt(string account)
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = await sut.HardenAsync(account, Services, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.Equal(0, sut.ResolveCalls);
            Assert.False(ItemHasAce(TempDirectory, LocalServiceSid));
        }

        [Fact]
        public async Task HardenAsync_TrimsTheAccountAndReportsTheOutcome()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { IsMember = false };

            // Act
            var capture = await LogCapture.RunAsync(() => sut.HardenAsync(@"  .\svc-servy  ", Services, TestContext.Current.CancellationToken));

            // Assert
            Assert.True(capture.Result);
            Assert.Equal(@".\svc-servy", sut.LastResolvedAccount);
            Assert.Contains(@"Hardened Servy's vault for '.\svc-servy'", capture.Log);
        }

        [Fact]
        public async Task HardenAsync_UnexpectedException_ReturnsFalseAndLogsIt()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { ResolveException = new InvalidOperationException("LSA unavailable") };

            // Act
            var capture = await LogCapture.RunAsync(() => sut.HardenAsync("svc", Services, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(capture.Result);
            Assert.Contains("Executable permission hardening for 'svc' failed.", capture.Log);
            Assert.Contains("LSA unavailable", capture.Log);
        }

        [Fact]
        public async Task HardenAsync_Cancelled_ReturnsFalseInsteadOfThrowing()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var capture = await LogCapture.RunAsync(() => sut.HardenAsync("svc", Services, cts.Token));

                // Assert
                Assert.False(capture.Result);
                Assert.Equal(0, sut.ResolveCalls);
                Assert.Contains("was cancelled", capture.Log);
            }
        }

        [Fact]
        public async Task HardenAsync_NotElevated_ReturnsFalse()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { Elevated = false };

            // Act
            var capture = await LogCapture.RunAsync(() => sut.HardenAsync("svc", Services, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(capture.Result);
            Assert.Contains("was not applied: the process is not elevated", capture.Log);
        }

        #endregion

        #region HardenServiceAsync

        [Fact]
        public async Task HardenServiceAsync_NullRepository_Throws()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => sut.HardenServiceAsync(ServiceName, "svc", null!, TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HardenServiceAsync_BlankAccount_ReturnsFalseWithoutReadingTheRepository(string account)
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };

            // Act
            var result = await sut.HardenServiceAsync(ServiceName, account, repository.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result);
            repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(sut.HardenedAccounts);
        }

        [Fact]
        public async Task HardenServiceAsync_LocalSystem_ReturnsTrueWithoutReadingTheRepository()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };

            // Act
            var result = await sut.HardenServiceAsync(ServiceName, "LocalSystem", repository.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(sut.HardenedAccounts);
        }

        [Fact]
        public async Task HardenServiceAsync_HardensWithEveryServiceOfTheAccount()
        {
            // Arrange: two other services run under the same account under two spellings, one runs under another
            // account, and the installed service is listed once already
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "same-case", RunAsLocalSystem = false, UserAccount = @" .\SVC " },
                new ServiceDto { Name = "same-sid", RunAsLocalSystem = false, UserAccount = @"HOST\svc" },
                new ServiceDto { Name = "other", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\NetworkService" },
                new ServiceDto { Name = "system", RunAsLocalSystem = true, UserAccount = @".\svc" },
                new ServiceDto { Name = ServiceName, RunAsLocalSystem = false, UserAccount = @".\svc" },
            });
            var sut = new TestableHardener(TempDirectory)
            {
                RecordOnly = true,
                Resolver = a => a.IndexOf("NetworkService", StringComparison.Ordinal) >= 0 ? NetworkServiceSid : LocalServiceSid,
            };

            // Act
            var result = await sut.HardenServiceAsync(ServiceName, @"  .\svc  ", repository.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(result);
            Assert.Equal(new[] { @".\svc" }, sut.HardenedAccounts);
            Assert.Equal(new[] { ServiceName, "same-case", "same-sid" }, sut.HardenedServiceNames[0]);
        }

        [Fact]
        public async Task HardenServiceAsync_RepositoryThrows_ReturnsFalseAndHardensNothing()
        {
            // Arrange: hardening with the installed service alone would take the other services' folders away
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database locked"));
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };

            // Act
            var capture = await LogCapture.RunAsync(() => sut.HardenServiceAsync(ServiceName, "svc", repository.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(capture.Result);
            Assert.Empty(sut.HardenedAccounts);
            Assert.Contains("Failed to read the services of 'svc'", capture.Log);
            Assert.Contains("database locked", capture.Log);
        }

        [Fact]
        public async Task HardenServiceAsync_Cancelled_ReturnsFalseWithoutReadingTheRepository()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var capture = await LogCapture.RunAsync(() => sut.HardenServiceAsync(ServiceName, "svc", repository.Object, cts.Token));

                // Assert
                Assert.False(capture.Result);
                repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.Empty(sut.HardenedAccounts);
                Assert.Contains("was cancelled", capture.Log);
            }
        }

        #endregion

        #region RevokeIfUnused

        private static readonly SecurityIdentifier NetworkServiceSid = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);

        [Fact]
        public void RevokeIfUnused_AccountDoesNotResolve_ChangesNothing()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory) { Sid = null };

            // Act
            var result = sut.RevokeIfUnused("ghost", ServiceName, NoServices, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InvalidAccount, result.Status);
            Assert.Empty(result.Revoked);
        }

        [Theory]
        [InlineData(WellKnownSidType.WorldSid, ExePermissionsHardeningStatus.InvalidAccount)]
        [InlineData(WellKnownSidType.BuiltinUsersSid, ExePermissionsHardeningStatus.InvalidAccount)]
        [InlineData(WellKnownSidType.BuiltinAdministratorsSid, ExePermissionsHardeningStatus.Skipped)]
        [InlineData(WellKnownSidType.LocalSystemSid, ExePermissionsHardeningStatus.Skipped)]
        public void RevokeIfUnused_BroadGroupOrAdministrativePrincipal_IsNeverPurged(WellKnownSidType principal, ExePermissionsHardeningStatus expected)
        {
            // Arrange
            var sid = new SecurityIdentifier(principal, null);
            AddAce(TempDirectory, sid);
            var sut = new TestableHardener(TempDirectory) { Sid = sid };

            // Act
            var result = sut.RevokeIfUnused("principal", ServiceName, NoServices, CancellationToken.None);

            // Assert
            Assert.Equal(expected, result.Status);
            Assert.True(ItemHasAce(TempDirectory, sid));
        }

        [Fact]
        public void RevokeIfUnused_SameAccountStillUsedUnderAnotherCase_KeepsItsEntries()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = sut.RevokeIfUnused(@".\svc", ServiceName, Remaining(("remaining", @".\SVC")), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.Contains(@"'.\SVC'", result.Reason);
            Assert.True(ItemHasAce(logs, LocalServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_SameAccountStillUsedUnderAnotherSpelling_KeepsItsEntries()
        {
            // Arrange: two spellings of one account resolve to the same SID
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { Resolver = _ => LocalServiceSid };

            // Act
            var result = sut.RevokeIfUnused(@".\svc", ServiceName, Remaining(("remaining", @"HOST\svc")), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.True(ItemHasAce(logs, LocalServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_OnlyOtherAccountsRemain_RemovesEveryEntryOfTheAccountAndKeepsTheirs()
        {
            // Arrange
            AddAce(TempDirectory, LocalServiceSid);
            var serviceLogs = GrantedFolder(ServiceLogsFolder, LocalServiceSid);
            var db = GrantedFolder(AppConfig.DbFolderName, LocalServiceSid);
            var database = Path.Combine(db, AppConfig.DatabaseFileName);
            File.WriteAllText(database, "db");
            AddAce(database, LocalServiceSid);
            var logs = Path.Combine(TempDirectory, AppConfig.LogsFolderName);
            AddAce(logs, LocalServiceSid);
            AddAce(logs, NetworkServiceSid);
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            AddAce(exe, NetworkServiceSid);
            var cli = Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe);
            File.WriteAllText(cli, "cli");
            var sut = new TestableHardener(TempDirectory) { Resolver = a => a == "other" ? NetworkServiceSid : LocalServiceSid };

            // Act
            var result = sut.RevokeIfUnused("svc", ServiceName, Remaining(("other-svc", "other")), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Equal(new[] { TempDirectory, AppConfig.DbFolderName, Path.Combine(AppConfig.DbFolderName, AppConfig.DatabaseFileName), AppConfig.LogsFolderName, ServiceLogsFolder, AppConfig.ServyServiceUIExe }, result.Revoked);
            Assert.Empty(result.Failed);
            foreach (var item in new[] { TempDirectory, serviceLogs, db, database, logs, exe })
                Assert.False(ItemHasAce(item, LocalServiceSid), $"{item} still names the account");
            Assert.True(ItemHasAce(logs, NetworkServiceSid));
            Assert.True(ItemHasAce(exe, NetworkServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_AccountStillRunsAnotherService_RevokesOnlyTheRemovedServiceFolder()
        {
            // Arrange
            var removed = GrantedFolder(ServiceLogsFolder, LocalServiceSid);
            var removedLog = Path.Combine(removed, AppConfig.ServyServiceLogFileName);
            File.WriteAllText(removedLog, "log");
            AddAce(removedLog, LocalServiceSid);
            var kept = GrantedFolder(Path.Combine(ServiceLogsRoot, "svc-two"), LocalServiceSid);
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory);

            // Act
            var capture = LogCapture.Run(() => sut.RevokeIfUnused("svc", ServiceName, Remaining(("svc-two", "svc")), CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InUse, capture.Result.Status);
            Assert.Equal(new[] { ServiceLogsFolder, Path.Combine(ServiceLogsFolder, AppConfig.ServyServiceLogFileName) }, capture.Result.Revoked);
            Assert.False(ItemHasAce(removed, LocalServiceSid));
            Assert.False(ItemHasAce(removedLog, LocalServiceSid));
            Assert.True(ItemHasAce(kept, LocalServiceSid));
            Assert.True(ItemHasAce(exe, LocalServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_SameServiceStillRunsUnderTheAccount_KeepsItsFolder()
        {
            // Arrange: the service was reinstalled under another spelling of the same account
            var folder = GrantedFolder(ServiceLogsFolder, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { Elevated = false };

            // Act
            var result = sut.RevokeIfUnused(@".\svc", ServiceName, Remaining((ServiceName.ToUpperInvariant(), @"HOST\svc")), CancellationToken.None);

            // Assert: decided before anything is touched, so not even elevation is needed
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.Empty(result.Revoked);
            Assert.True(ItemHasAce(folder, LocalServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_AccountStillRunsAnotherServiceButNotElevated_ChangesNothing()
        {
            // Arrange
            var removed = GrantedFolder(ServiceLogsFolder, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { Elevated = false };

            // Act
            var result = sut.RevokeIfUnused("svc", ServiceName, Remaining(("svc-two", "svc")), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.NotElevated, result.Status);
            Assert.True(ItemHasAce(removed, LocalServiceSid));
        }

        [Fact]
        public void ReportRevokeResult_InUseWithARevokedFolder_NamesIt()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc");
            result.AddRevoked(ServiceLogsFolder);
            result.Complete(ExePermissionsHardeningStatus.InUse, "another service still runs under it (as 'svc')");

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportRevokeResult(result));

            // Assert
            Assert.True(capture.Result);
            Assert.Contains($"Revoked its access to: {ServiceLogsFolder}.", capture.Log);
        }

        [Fact]
        public void ReportRevokeResult_RevokedNothing_SaysThereWasNothingToRevoke()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(ExePermissionsHardeningStatus.Revoked);

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportRevokeResult(result), LogLevel.Info);

            // Assert
            Assert.True(capture.Result);
            Assert.Contains("'svc' held no entry in Servy's vault; nothing to revoke.", capture.Log);
        }

        [Fact]
        public void ReportRevokeResult_Skipped_GivesTheReasonAtInfoLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(ExePermissionsHardeningStatus.Skipped, "the vault directory is a reparse point (symlink/junction)");

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportRevokeResult(result), LogLevel.Info);

            // Assert
            Assert.True(capture.Result);
            Assert.Contains("Vault access revocation skipped for 'svc': the vault directory is a reparse point (symlink/junction).", capture.Log);
        }

        [Fact]
        public void ReportRevokeResult_Failed_NamesTheItemsAndTheLinkCaveatAtErrorLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc");
            result.AddFailed(ServiceLogsFolder);
            result.Complete(ExePermissionsHardeningStatus.Failed);

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportRevokeResult(result), LogLevel.Error);

            // Assert
            Assert.False(capture.Result);
            Assert.Contains($"Revoking the access of 'svc' to Servy's vault failed on: {ServiceLogsFolder}.", capture.Log);
            Assert.Contains("removed on the next elevated start of the desktop app, the Manager or the CLI, except on a link", capture.Log);
            Assert.Contains("where they stay until they are removed by hand", capture.Log);
        }

        [Fact]
        public void ReportRevokeResult_NotRevoked_GivesTheReasonAtErrorLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(ExePermissionsHardeningStatus.InvalidAccount, "the account could not be resolved");

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportRevokeResult(result), LogLevel.Error);

            // Assert
            Assert.False(capture.Result);
            Assert.Contains("The access of 'svc' to Servy's vault was not revoked: the account could not be resolved.", capture.Log);
        }

        [Fact]
        public void ReportResult_Skipped_GivesTheReasonAtInfoLevel()
        {
            // Arrange
            var result = new ExePermissionsHardeningResult("svc").Complete(ExePermissionsHardeningStatus.Skipped, "the vault directory is a reparse point (symlink/junction)");

            // Act
            var capture = LogCapture.Run(() => ServyExePermissionsHardener.ReportResult(result), LogLevel.Info);

            // Assert
            Assert.True(capture.Result);
            Assert.Contains("Executable permission hardening skipped for 'svc': the vault directory is a reparse point (symlink/junction).", capture.Log);
        }

        [Fact]
        public void RevokeIfUnused_NothingWasGranted_RevokesNothingAndSucceeds()
        {
            // Arrange
            Directory.CreateDirectory(Path.Combine(TempDirectory, AppConfig.LogsFolderName));
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Empty(result.Revoked);
            Assert.Empty(result.Failed);
        }

        [Fact]
        public void RevokeIfUnused_NotElevated_ChangesNothing()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { Elevated = false };

            // Act
            var result = sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.NotElevated, result.Status);
            Assert.True(ItemHasAce(logs, LocalServiceSid));
        }

        [Fact]
        public void RevokeIfUnused_VaultMissing_ChangesNothing()
        {
            // Arrange
            var sut = new TestableHardener(Path.Combine(TempDirectory, "missing"));

            // Act
            var result = sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.VaultNotFound, result.Status);
        }

        [Fact]
        public void RevokeIfUnused_FileWithASecondHardLink_IsNotTouchedAndTheRestIsStillRevoked()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { HardLinkCount = _ => 2 };

            // Act
            var capture = LogCapture.Run(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, capture.Result.Failed);
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.False(ItemHasAce(logs, LocalServiceSid));
            Assert.Contains("it has 2 NTFS hard links", capture.Log);
        }

        [Fact]
        public void RevokeIfUnused_HardLinkCountUnreadable_IsNotTouchedAndFails()
        {
            // Arrange: GetHardLinkCount answers -1 for a file whose link count cannot be read
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { HardLinkCount = _ => -1 };

            // Act
            var capture = LogCapture.Run(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, capture.Result.Failed);
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.Contains("its hard link count could not be verified", capture.Log);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(-1)]
        public void RevokeIfUnused_LinkedFileWithoutAnEntryOfTheAccount_IsNotReportedAsFailed(int links)
        {
            // Arrange: the binary carries no entry of the account and is not owned by it, so there is nothing to
            // revoke and its hard link count must not be consulted (#8246)
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            var sut = new TestableHardener(TempDirectory) { HardLinkCount = _ => links };

            // Act
            var capture = LogCapture.Run(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, capture.Result.Status);
            Assert.Empty(capture.Result.Failed);
            Assert.DoesNotContain(AppConfig.ServyServiceUIExe, sut.HardLinkQueries);
            Assert.False(ItemHasAce(logs, LocalServiceSid));
            Assert.DoesNotContain("hard link", capture.Log);
        }

        [Fact]
        public void RevokeIfUnused_OneFileThrows_IsReportedAsFailedAndTheNextFileIsStillRevoked()
        {
            // Arrange: the first binary throws from inside RevokeEntries' try; the second does not
            var ui = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(ui, "ui");
            AddAce(ui, LocalServiceSid);
            var cli = Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe);
            File.WriteAllText(cli, "cli");
            AddAce(cli, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory)
            {
                HardLinkCount = path => Path.GetFileName(path) == AppConfig.ServyServiceUIExe
                    ? throw new IOException("The process cannot access the file because it is being used by another process.")
                    : 1
            };

            // Act
            var capture = LogCapture.Run(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, CancellationToken.None));

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, capture.Result.Failed);
            Assert.Contains(AppConfig.ServyServiceCLIExe, capture.Result.Revoked);
            Assert.True(ItemHasAce(ui, LocalServiceSid));
            Assert.False(ItemHasAce(cli, LocalServiceSid));
            Assert.Contains($"Failed to revoke the access of 'svc' to '{AppConfig.ServyServiceUIExe}'", capture.Log);
        }

        [Fact]
        public void RevokeIfUnused_Cancelled_StopsBeforeTheFolders()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var ex = Record.Exception(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, cts.Token));

                // Assert
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
            }
        }

        [Fact]
        public void RevokeIfUnused_CancelledBeforeTheCall_RevokesNoFolder()
        {
            // Arrange
            var db = GrantedFolder(AppConfig.DbFolderName, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var ex = Record.Exception(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, cts.Token));

                // Assert: the vault root is revoked before any check, the folder loop's own check stops there
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.True(ItemHasAce(db, LocalServiceSid));
            }
        }

        [Fact]
        public void RevokeIfUnused_CancelledDuringTheFirstFile_DoesNotTouchTheNextFile()
        {
            // Arrange
            var ui = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(ui, "ui");
            AddAce(ui, LocalServiceSid);
            var cli = Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe);
            File.WriteAllText(cli, "cli");
            AddAce(cli, LocalServiceSid);
            using (var cts = new CancellationTokenSource())
            {
                var sut = new TestableHardener(TempDirectory)
                {
                    HardLinkCount = _ => { cts.Cancel(); return 1; }
                };

                // Act
                var ex = Record.Exception(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, cts.Token));

                // Assert: the first file is revoked, the check before the second one stops the loop
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, sut.HardLinkQueries);
                Assert.True(ItemHasAce(cli, LocalServiceSid));
            }
        }

        [Fact]
        public void RevokeIfUnused_CancelledDuringTheFirstFileOfAClosedFolder_DoesNotTouchTheNextFile()
        {
            // Arrange: two files in db\, the cancellation is raised while the first one is revoked (#7940)
            var db = GrantedFolder(AppConfig.DbFolderName, LocalServiceSid);
            foreach (var name in new[] { "first.db", "second.db" })
            {
                File.WriteAllText(Path.Combine(db, name), "x");
                AddAce(Path.Combine(db, name), LocalServiceSid);
            }

            using (var cts = new CancellationTokenSource())
            {
                var sut = new TestableHardener(TempDirectory)
                {
                    HardLinkCount = _ => { cts.Cancel(); return 1; }
                };

                // Act
                var ex = Record.Exception(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, cts.Token));

                // Assert: one file was revoked, the check in front of the other one stopped the walk
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                var queried = Assert.Single(sut.HardLinkQueries);
                var untouched = queried == "first.db" ? "second.db" : "first.db";
                Assert.False(ItemHasAce(Path.Combine(db, queried), LocalServiceSid));
                Assert.True(ItemHasAce(Path.Combine(db, untouched), LocalServiceSid));
            }
        }

        [Fact]
        public void RevokeIfUnused_CancelledDuringTheLastFileOfAClosedFolder_DoesNotWalkItsSubFolders()
        {
            // Arrange: one file and one sub-folder in db\; files are revoked before sub-folders (#7940)
            var db = GrantedFolder(AppConfig.DbFolderName, LocalServiceSid);
            var file = Path.Combine(db, AppConfig.DatabaseFileName);
            File.WriteAllText(file, "db");
            AddAce(file, LocalServiceSid);
            var subFolder = GrantedFolder(Path.Combine(AppConfig.DbFolderName, "backup"), LocalServiceSid);
            using (var cts = new CancellationTokenSource())
            {
                var sut = new TestableHardener(TempDirectory)
                {
                    HardLinkCount = _ => { cts.Cancel(); return 1; }
                };

                // Act
                var ex = Record.Exception(() => sut.RevokeIfUnused("svc", ServiceName, NoServices, cts.Token));

                // Assert: the file was revoked, the sub-folder was never entered
                Assert.IsAssignableFrom<OperationCanceledException>(ex);
                Assert.False(ItemHasAce(file, LocalServiceSid));
                Assert.True(ItemHasAce(subFolder, LocalServiceSid));
            }
        }

        [Theory]
        [InlineData(ExePermissionsHardeningStatus.Revoked, true)]
        [InlineData(ExePermissionsHardeningStatus.InUse, true)]
        [InlineData(ExePermissionsHardeningStatus.Skipped, true)]
        [InlineData(ExePermissionsHardeningStatus.Failed, false)]
        [InlineData(ExePermissionsHardeningStatus.NotElevated, false)]
        [InlineData(ExePermissionsHardeningStatus.VaultNotFound, false)]
        [InlineData(ExePermissionsHardeningStatus.InvalidAccount, false)]
        public void ReportRevokeResult_OnlyAnOutcomeThatLeftTheGrantsInPlaceUnwantedIsAFailure(ExePermissionsHardeningStatus status, bool expected)
        {
            // Arrange & Act
            var reported = ServyExePermissionsHardener.ReportRevokeResult(new ExePermissionsHardeningResult("svc").Complete(status, "reason"));

            // Assert
            Assert.Equal(expected, reported);
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_NullRepository_Throws()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => sut.RevokeIfUnusedAsync("svc", ServiceName, null!, TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("")]
        [InlineData("LocalSystem")]
        [InlineData(@"NT AUTHORITY\SYSTEM")]
        public async Task RevokeIfUnusedAsync_LocalSystemOrBlank_ReturnsTrueWithoutReadingTheRepository(string account)
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory);

            // Act
            var revoked = await sut.RevokeIfUnusedAsync(account, ServiceName, repository.Object, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(revoked);
            repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Equal(0, sut.ResolveCalls);
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_ARemainingServiceRunsUnderTheAccount_KeepsItsEntries()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "remaining", RunAsLocalSystem = false, UserAccount = @" .\svc " },
            });
            var sut = new TestableHardener(TempDirectory);

            // Act
            var capture = await LogCapture.RunAsync(() => sut.RevokeIfUnusedAsync(@"  .\svc  ", ServiceName, repository.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.True(capture.Result);
            Assert.True(ItemHasAce(logs, LocalServiceSid));
            Assert.Contains(@"Kept the access of '.\svc' to Servy's vault", capture.Log);
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_NoRemainingServiceRunsUnderTheAccount_RevokesItsEntries()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "local-system", RunAsLocalSystem = true },
                new ServiceDto { Name = "stale", RunAsLocalSystem = true, UserAccount = @".\svc" },
            });
            var sut = new TestableHardener(TempDirectory);

            // Act
            var capture = await LogCapture.RunAsync(() => sut.RevokeIfUnusedAsync(@".\svc", ServiceName, repository.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.True(capture.Result);
            Assert.False(ItemHasAce(logs, LocalServiceSid));
            Assert.Contains(@"Revoked the access of '.\svc' to Servy's vault: ", capture.Log);
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_RepositoryThrows_ReturnsFalseAndKeepsTheEntries()
        {
            // Arrange
            var logs = GrantedFolder(AppConfig.LogsFolderName, LocalServiceSid);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database locked"));
            var sut = new TestableHardener(TempDirectory);

            // Act
            var capture = await LogCapture.RunAsync(() => sut.RevokeIfUnusedAsync("svc", ServiceName, repository.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.False(capture.Result);
            Assert.True(ItemHasAce(logs, LocalServiceSid));
            Assert.Contains("Revoking the vault access of 'svc' failed.", capture.Log);
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_Cancelled_ReturnsFalseInsteadOfThrowing()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act
                var revoked = await sut.RevokeIfUnusedAsync("svc", ServiceName, repository.Object, cts.Token);

                // Assert
                Assert.False(revoked);
                repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            }
        }

        #endregion

        #region SecureVaultAsync

        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier UsersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

        [Fact]
        public void PurgeVault_RemovesEveryNonAdministrativeEntryBelowTheRootAndKeepsTheAdministrativeOnes()
        {
            // Only an elevated process can hand an item it owns to Administrators
            Assert.SkipUnless(SecurityHelper.IsAdministrator(), "Not elevated: only an elevated process can hand the vault items to Administrators.");

            // Arrange
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            AddAce(exe, AdministratorsSid);
            var serviceLogs = GrantedFolder(ServiceLogsFolder, NetworkServiceSid);
            var log = Path.Combine(serviceLogs, "svc-one.log");
            File.WriteAllText(log, "log");
            AddAce(log, UsersSid);
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = sut.PurgeVault(new List<ServiceAccountGroup>());

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Empty(result.Failed);
            Assert.False(ItemHasAce(exe, LocalServiceSid));
            Assert.False(ItemHasAce(serviceLogs, NetworkServiceSid));
            Assert.False(ItemHasAce(log, UsersSid));
            Assert.True(ItemHasAce(exe, AdministratorsSid));
            Assert.Contains(AppConfig.ServyServiceUIExe, result.Revoked);
            Assert.Contains(ServiceLogsFolder, result.Revoked);
            Assert.Contains(Path.Combine(ServiceLogsFolder, "svc-one.log"), result.Revoked);
        }

        [Fact]
        public void PurgeVault_ItemOwnedByAnotherPrincipal_HandsItToAdministrators()
        {
            // Only an elevated process can hand an item to Administrators
            Assert.SkipUnless(SecurityHelper.IsAdministrator(), "Not elevated: only an elevated process can hand the vault items to Administrators.");

            // Arrange
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            SecurityIdentifier currentUserSid;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                currentUserSid = identity.User!;
            }

            var file = new FileInfo(exe);
            var ownerAcl = file.GetAccessControl(AccessControlSections.Owner);
            ownerAcl.SetOwner(currentUserSid);
            file.SetAccessControl(ownerAcl);
            Assert.Equal(currentUserSid, file.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)));
            var sut = new TestableHardener(TempDirectory);

            // Act
            var result = sut.PurgeVault(new List<ServiceAccountGroup>());

            // Assert
            Assert.Equal(AdministratorsSid, file.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)));
            Assert.Contains(AppConfig.ServyServiceUIExe, result.Revoked);
        }

        [Fact]
        public void PurgeVault_AnAccountDoesNotResolve_PurgesNothing()
        {
            // Arrange
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var group = new ServiceAccountGroup("ghost");
            group.Add(ServiceName);
            var sut = new TestableHardener(TempDirectory) { Sid = null };

            // Act
            var result = sut.PurgeVault(new[] { group });

            // Assert: the grants of an account that cannot be resolved could not be written back
            Assert.Equal(ExePermissionsHardeningStatus.InvalidAccount, result.Status);
            Assert.Empty(result.Revoked);
            Assert.True(ItemHasAce(exe, LocalServiceSid));
        }

        [Theory]
        [InlineData(2, "it has 2 NTFS hard links")]
        [InlineData(-1, "its hard link count could not be verified")]
        public void PurgeVault_FileWithAnUnusableHardLinkCount_IsNotTouchedAndFails(int links, string expectedLog)
        {
            // Arrange
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory) { HardLinkCount = _ => links };

            // Act
            var capture = LogCapture.Run(() => sut.PurgeVault(new List<ServiceAccountGroup>()), LogLevel.Error);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, capture.Result.Failed);
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.Contains(expectedLog, capture.Log);
        }

        [Fact]
        public void PurgeVault_ItemThatThrows_IsRecordedAsFailedAndTheWalkContinues()
        {
            // Arrange: the hard link query throws for the binary only, so its entry is neither purged nor lost track of
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            var other = Path.Combine(TempDirectory, AppConfig.ServyServiceCLIExe);
            File.WriteAllText(exe, "ui");
            File.WriteAllText(other, "cli");
            AddAce(exe, LocalServiceSid);
            AddAce(other, LocalServiceSid);
            var sut = new TestableHardener(TempDirectory)
            {
                HardLinkCount = path => Path.GetFileName(path) == AppConfig.ServyServiceUIExe
                    ? throw new IOException("simulated failure")
                    : 1
            };

            // Act
            var capture = LogCapture.Run(() => sut.PurgeVault(new List<ServiceAccountGroup>()), LogLevel.Error);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, capture.Result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceUIExe }, capture.Result.Failed);
            Assert.Contains(AppConfig.ServyServiceCLIExe, capture.Result.Revoked);
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.False(ItemHasAce(other, LocalServiceSid));
            Assert.Contains($"Failed to purge the non-administrative entries of '{AppConfig.ServyServiceUIExe}'", capture.Log);
        }

        [Fact]
        public void PurgeVault_VaultMissing_ReturnsVaultNotFound()
        {
            // Arrange
            var sut = new TestableHardener(Path.Combine(TempDirectory, "absent"));

            // Act
            var result = sut.PurgeVault(new List<ServiceAccountGroup>());

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.VaultNotFound, result.Status);
        }

        [Fact]
        public async Task SecureVaultAsync_PurgesTheVaultThenGrantsEveryAccountItsAccessBack()
        {
            // Only an elevated process can hand the hardened files to Administrators
            Assert.SkipUnless(SecurityHelper.IsAdministrator(), "Not elevated: only an elevated process can hand the vault items to Administrators.");

            // Arrange: the binary and the service's log folder carry the account's grants and a stray entry
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, NetworkServiceSid);
            var serviceLogs = GrantedFolder(ServiceLogsFolder, LocalServiceSid);
            AddAce(serviceLogs, NetworkServiceSid);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = ServiceName, RunAsLocalSystem = false, UserAccount = @".\svc" },
            });
            var sut = new TestableHardener(TempDirectory);

            // Act
            await sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken);

            // Assert: the stray entries are gone and the account has its grants back
            Assert.False(ItemHasAce(exe, NetworkServiceSid));
            Assert.False(ItemHasAce(serviceLogs, NetworkServiceSid));
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.True(ItemHasAce(serviceLogs, LocalServiceSid));
        }

        [Fact]
        public async Task SecureVaultAsync_GrantsEachDistinctServiceAccountOnce()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "a", RunAsLocalSystem = false, UserAccount = @".\svc-one" },
                new ServiceDto { Name = "b", RunAsLocalSystem = false, UserAccount = @".\SVC-ONE" },
                new ServiceDto { Name = "c", RunAsLocalSystem = true },
                new ServiceDto { Name = "d", RunAsLocalSystem = false, UserAccount = @"NT AUTHORITY\NetworkService" },
                new ServiceDto { Name = "e", RunAsLocalSystem = false, UserAccount = @"HOST\svc-one" },
            });
            var sut = new TestableHardener(TempDirectory)
            {
                RecordOnly = true,
                Resolver = a => a.IndexOf("NetworkService", StringComparison.Ordinal) >= 0 ? NetworkServiceSid : LocalServiceSid,
            };

            // Act
            await sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken);

            // Assert: one grant per account, compared by SID, with every service of that account
            Assert.Equal(new[] { @".\svc-one", @"NT AUTHORITY\NetworkService" }, sut.HardenedAccounts);
            Assert.Equal(new[] { "a", "b", "e" }, sut.HardenedServiceNames[0]);
            Assert.Equal(new[] { "d" }, sut.HardenedServiceNames[1]);
            repository.Verify(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SecureVaultAsync_UnresolvableAccounts_AreGroupedByName()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "a", RunAsLocalSystem = false, UserAccount = "ghost" },
                new ServiceDto { Name = "b", RunAsLocalSystem = false, UserAccount = "GHOST" },
                new ServiceDto { Name = "c", RunAsLocalSystem = false, UserAccount = "phantom" },
            });
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true, Sid = null };

            // Act
            await sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken);

            // Assert: the vault is not purged, but each account is still granted its access once, by name
            Assert.Equal(new[] { "ghost", "phantom" }, sut.HardenedAccounts);
            Assert.Equal(new[] { "a", "b" }, sut.HardenedServiceNames[0]);
        }

        [Fact]
        public async Task SecureVaultAsync_RepositoryCancelled_WarnsInsteadOfReportingAReadFailure()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };

            // Act
            var log = await LogCapture.RunAsync(() => sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken));

            // Assert
            Assert.Empty(sut.HardenedAccounts);
            Assert.Contains("Securing Servy's vault was cancelled before anything was changed.", log);
            Assert.DoesNotContain("Failed to read the service accounts", log);
        }

        [Fact]
        public async Task SecureVaultAsync_RepositoryThrows_PurgesNothing()
        {
            // Arrange
            var exe = Path.Combine(TempDirectory, AppConfig.ServyServiceUIExe);
            File.WriteAllText(exe, "ui");
            AddAce(exe, LocalServiceSid);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database locked"));
            var sut = new TestableHardener(TempDirectory) { RecordOnly = true };

            // Act
            var log = await LogCapture.RunAsync(() => sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken));

            // Assert: without the accounts, a purged grant could not be written back
            Assert.True(ItemHasAce(exe, LocalServiceSid));
            Assert.Empty(sut.HardenedAccounts);
            Assert.Contains("Servy's vault was not purged", log);
        }

        [Fact]
        public async Task SecureVaultAsync_PurgeThrows_StillGrantsEveryAccountItsAccessBack()
        {
            // Arrange: the first resolution (grouping the services) succeeds, the second (inside PurgeVault) throws
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = ServiceName, RunAsLocalSystem = false, UserAccount = @".\svc" },
            });
            var calls = 0;
            var sut = new TestableHardener(TempDirectory)
            {
                RecordOnly = true,
                Resolver = _ => ++calls == 1 ? LocalServiceSid : throw new InvalidOperationException("LSA unavailable"),
            };

            // Act
            var log = await LogCapture.RunAsync(() => sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken));

            // Assert: the failure is logged and the account is still granted its access back
            Assert.Contains("Purging the non-administrative entries of Servy's vault failed.", log);
            Assert.Equal(new[] { @".\svc" }, sut.HardenedAccounts);
            Assert.Equal(new[] { ServiceName }, sut.HardenedServiceNames[0]);
        }

        [Fact]
        public async Task SecureVaultAsync_PurgeThrows_LogsTheFailureOnceWithoutAnEmptyItemList()
        {
            // Arrange: the first resolution (grouping the services) succeeds, the second (inside PurgeVault) throws
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = ServiceName, RunAsLocalSystem = false, UserAccount = @".\svc" },
            });
            var calls = 0;
            var sut = new TestableHardener(TempDirectory)
            {
                RecordOnly = true,
                Resolver = _ => ++calls == 1 ? LocalServiceSid : throw new InvalidOperationException("LSA unavailable"),
            };

            // Act
            var log = await LogCapture.RunAsync(() => sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken));

            // Assert: one Error line carries the exception, and no per-item report with an empty list follows it (#8245)
            const string Failure = "Purging the non-administrative entries of Servy's vault failed";
            Assert.Equal(1, log.Split(new[] { Failure }, StringSplitOptions.None).Length - 1);
            Assert.DoesNotContain(Failure + " on:", log);
        }

        [Fact]
        public async Task SecureVaultAsync_NotElevated_DoesNotReadTheRepository()
        {
            // Arrange
            var repository = new Mock<IServiceRepository>();
            var sut = new TestableHardener(TempDirectory) { Elevated = false, RecordOnly = true };

            // Act
            await sut.SecureVaultAsync(repository.Object, TestContext.Current.CancellationToken);

            // Assert
            repository.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Empty(sut.HardenedAccounts);
        }

        [Fact]
        public async Task SecureVaultAsync_NullRepository_Throws()
        {
            // Arrange
            var sut = new TestableHardener(TempDirectory);

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => sut.SecureVaultAsync(null!, TestContext.Current.CancellationToken));
        }

        [Fact]
        public void GetServiceNamesOf_AccountCannotBeResolved_MatchesItsServicesBySpellingOnly()
        {
            // Arrange
            // The account being hardened does not resolve, the other account does.
            var sut = new TestableHardener(TempDirectory)
            {
                Resolver = a => string.Equals(a, "ghost", StringComparison.OrdinalIgnoreCase) ? null : NetworkServiceSid,
            };
            var services = new List<ServiceDto>
            {
                new ServiceDto { Name = "same-spelling", UserAccount = "GHOST" },
                new ServiceDto { Name = "other-account", UserAccount = "other" },
            };

            // Act
            var names = sut.GetServiceNamesOf("ghost", services, "new-svc");

            // Assert
            Assert.Equal(new[] { "new-svc", "same-spelling" }, names);
        }

        #endregion

        /// <summary>No remaining service.</summary>
        private static readonly IReadOnlyCollection<ServiceDto> NoServices = new List<ServiceDto>();

        /// <summary>
        /// Builds the remaining services from name and account pairs.
        /// </summary>
        private static IReadOnlyCollection<ServiceDto> Remaining(params (string Name, string Account)[] services)
            => services.Select(s => new ServiceDto { Name = s.Name, RunAsLocalSystem = false, UserAccount = s.Account }).ToList();

        /// <summary>
        /// Creates a writable folder in the vault carrying the two entries the hardening grants <paramref name="sid"/>.
        /// </summary>
        private string GrantedFolder(string name, SecurityIdentifier sid)
        {
            var path = Path.Combine(TempDirectory, name);
            Directory.CreateDirectory(path);
            var folder = new DirectoryInfo(path);
            var acl = folder.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.ReadAndExecute | FileSystemRights.CreateFiles,
                InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify,
                InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
            folder.SetAccessControl(acl);
            return path;
        }

        /// <summary>
        /// Adds an explicit Read entry for <paramref name="sid"/> on a file or directory the test owns.
        /// </summary>
        private static void AddAce(string path, SecurityIdentifier sid)
        {
            if (Directory.Exists(path))
            {
                var directory = new DirectoryInfo(path);
                var acl = directory.GetAccessControl(AccessControlSections.Access);
                acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read, AccessControlType.Allow));
                directory.SetAccessControl(acl);
            }
            else
            {
                var file = new FileInfo(path);
                var acl = file.GetAccessControl(AccessControlSections.Access);
                acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Read, AccessControlType.Allow));
                file.SetAccessControl(acl);
            }
        }

        /// <summary>
        /// Whether a file or directory carries an explicit entry for <paramref name="sid"/>.
        /// </summary>
        private static bool ItemHasAce(string path, SecurityIdentifier sid)
        {
            AuthorizationRuleCollection rules;
            if (Directory.Exists(path))
                rules = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier));
            else
                rules = new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier));

            return rules.Cast<FileSystemAccessRule>().Any(r => sid.Equals(r.IdentityReference));
        }

        /// <summary>
        /// Replaces elevation, account resolution and group membership with settable values, and can record the
        /// accounts <see cref="HardenAsync"/> is called for instead of hardening them.
        /// </summary>
        private sealed class TestableHardener : ServyExePermissionsHardener
        {
            public TestableHardener(string vaultDirectory) : base(vaultDirectory)
            {
            }

            public bool Elevated { get; set; } = true;

            public SecurityIdentifier? Sid { get; set; } = LocalServiceSid;

            public Exception? ResolveException { get; set; }

            public bool? IsMember { get; set; } = false;

            public bool RecordOnly { get; set; }

            public int ResolveCalls { get; private set; }

            public int MembershipCalls { get; private set; }

            public string? LastResolvedAccount { get; private set; }

            public List<string> HardenedAccounts { get; } = new List<string>();

            /// <summary>The service names each recorded <see cref="HardenAsync"/> call was given, in call order.</summary>
            public List<List<string>> HardenedServiceNames { get; } = new List<List<string>>();

            public override Task<bool> HardenAsync(string targetAccount, IReadOnlyCollection<string> serviceNames, CancellationToken cancellationToken)
            {
                if (!RecordOnly)
                    return base.HardenAsync(targetAccount, serviceNames, cancellationToken);

                HardenedAccounts.Add(targetAccount);
                HardenedServiceNames.Add(serviceNames.ToList());
                return Task.FromResult(true);
            }

            protected override bool IsProcessElevated() => Elevated;

            /// <summary>
            /// When set, resolves each account on its own instead of every account resolving to <see cref="Sid"/>.
            /// </summary>
            public Func<string, SecurityIdentifier?>? Resolver { get; set; }

            protected override SecurityIdentifier? ResolveAccount(string account)
            {
                ResolveCalls++;
                LastResolvedAccount = account;
                if (ResolveException != null)
                    throw ResolveException;
                return Resolver != null ? Resolver(account) : Sid;
            }

            protected override bool? IsAdministratorsMember(SecurityIdentifier sid)
            {
                MembershipCalls++;
                return IsMember;
            }

            /// <summary>
            /// When set, replaces the NTFS hard link count the hardener reads for a file, so a test can make one
            /// file throw from inside <c>HardenFile</c>'s try block without a real locked file or elevation.
            /// </summary>
            public Func<string, int>? HardLinkCount { get; set; }

            /// <summary>
            /// The file names, in order, whose hard link count was queried. It records how far the file loop got.
            /// </summary>
            public List<string> HardLinkQueries { get; } = new List<string>();

            /// <summary>
            /// Records the query and returns <see cref="HardLinkCount"/>'s answer when one is set, otherwise the
            /// real count.
            /// </summary>
            /// <param name="path">The full path of the file being hardened.</param>
            /// <returns>The number of NTFS hard links to <paramref name="path"/>.</returns>
            protected override int GetHardLinkCount(string path)
            {
                HardLinkQueries.Add(Path.GetFileName(path));
                return HardLinkCount != null ? HardLinkCount(path) : base.GetHardLinkCount(path);
            }
        }
    }
}
