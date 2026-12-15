using Moq;
using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Core.IntegrationTests.Security
{
    /// <summary>
    /// Runs <see cref="ServyExePermissionsHardener"/> against a real, temporary vault and reads the resulting ACLs back.
    /// The target account is <c>NT AUTHORITY\LocalService</c>, which runs the service <c>svc-one</c>;
    /// <c>NT AUTHORITY\NetworkService</c> plays another service account, which runs <c>svc-two</c>. Rewriting owners and DACLs needs an elevated process, as the product does, so every test that
    /// hardens a vault or creates a symbolic link or junction is skipped when the run is not elevated (CI runners are). The account-resolution
    /// and LocalService membership probes only read the system, and so do the hard-link count probe and its test (creating a hard link needs no elevation), and run either way.
    /// </summary>
    [Collection(CoreOsIntegrationCollection.Name)]
    public class ServyExePermissionsHardenerIntegrationTests : TempDirectoryTestBase
    {
        private const string TargetAccount = @"NT AUTHORITY\LocalService";
        private const string OtherAccount = @"NT AUTHORITY\NetworkService";
        private const string ServiceName = "svc-one";
        private const string OtherServiceName = "svc-two";

        private static readonly SecurityIdentifier TargetSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        private static readonly SecurityIdentifier OtherSid = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);
        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier UsersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier EveryoneSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

        private static readonly string DbFile = Path.Combine(AppConfig.DbFolderName, AppConfig.DatabaseFileName);
        private static readonly string KeyFile = Path.Combine(AppConfig.SecurityFolderName, AppConfig.AESKeyFileName);
        private const string DllFile = "Servy.Core.dll";
        private static readonly string ServiceLogsRoot = Path.Combine(AppConfig.LogsFolderName, AppConfig.ServiceLogsFolderName);
        private static readonly string ServiceLogsFolder = ServiceLogPaths.GetRelativeFolderPath(ServiceName);
        private static readonly string OtherServiceLogsFolder = ServiceLogPaths.GetRelativeFolderPath(OtherServiceName);
        private static readonly IReadOnlyCollection<string> Services = new[] { ServiceName };
        private static readonly IReadOnlyCollection<string> OtherServices = new[] { OtherServiceName };

        private readonly bool _isElevated = SecurityHelper.IsAdministrator();
        private readonly string _vault;
        private readonly ServyExePermissionsHardener _sut;

        public ServyExePermissionsHardenerIntegrationTests()
        {
            _vault = Path.Combine(TempDirectory, "Servy");
            _sut = new ServyExePermissionsHardener(_vault);
        }

        #region Full vault

        [Fact]
        public void Harden_FullVault_GrantsTheWritableFoldersAndLocksEveryFileDown()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            GrantInheritedModify(OtherSid);

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Equal(ServyExePermissionsHardener.GetWritableFolders(Services), result.GrantedFolders);
            Assert.Empty(result.Failed);
            Assert.Empty(result.Missing);
            Assert.Equal(7, result.Hardened.Count);

            // 1. Nothing on the vault root; List and Create Files on each writable folder, Read, Write and Delete on the files created in it
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Deny));
            foreach (var folder in ServyExePermissionsHardener.GetWritableFolders(Services))
            {
                AssertWritableFolder(Path.Combine(_vault, folder));
            }

            // 2. Binaries, the Servy host not included: Read & Execute, no write, no Delete
            foreach (var exe in new[] { AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe, DllFile })
            {
                var rights = AllowedRights(Path.Combine(_vault, exe), TargetSid);
                Assert.True(Has(rights, FileSystemRights.ReadAndExecute), $"{exe} is Read & Execute");
                Assert.False(Has(rights, FileSystemRights.WriteData), $"{exe} is not writable");
                Assert.False(Has(rights, FileSystemRights.Delete), $"{exe} is not deletable");
            }

            // 3. Configuration files, the host's not included: Read only
            foreach (var settings in new[] { AppConfig.ServyServiceUIExe + ".config", AppConfig.ServyServiceCLIExe + ".config", AppConfig.ServyRestarterExe + ".config" })
            {
                var rights = AllowedRights(Path.Combine(_vault, settings), TargetSid);
                Assert.True(Has(rights, FileSystemRights.Read), $"{settings} is readable");
                Assert.False(Has(rights, FileSystemRights.WriteData), $"{settings} is not writable");
                Assert.False(Has(rights, FileSystemRights.Delete), $"{settings} is not deletable");
            }

            // 4. Servy.Host.Net48.exe and Servy.Host.Net48.exe.config: no access for custom service accounts
            foreach (var hostItem in new[] { AppConfig.ServyHostExe, ServyExePermissionsHardener.HostSettingsFileName })
            {
                Assert.Equal(0, AllowedRights(Path.Combine(_vault, hostItem), TargetSid));
                Assert.Empty(ExplicitRules(Path.Combine(_vault, hostItem), TargetSid, AccessControlType.Allow));
            }

            // 5. The database, the encryption key and their folders: nothing at all. The wrapper reads its
            // configuration and writes its runtime state through the Servy host service (#7224, #7248).
            foreach (var closed in new[] { AppConfig.DbFolderName, DbFile, AppConfig.SecurityFolderName, KeyFile, AppConfig.LogsFolderName, ServiceLogsRoot })
            {
                Assert.Equal(0, AllowedRights(Path.Combine(_vault, closed), TargetSid));
                Assert.Empty(ExplicitRules(Path.Combine(_vault, closed), TargetSid, AccessControlType.Allow));
            }

            // 6. Every hardened file stops inheriting, is owned by Administrators and keeps Full Control for it.
            // The other account's inherited Modify on the vault is dropped with the inheritance, not converted
            // into an explicit entry on the file.
            foreach (var file in result.Hardened)
            {
                var acl = new FileInfo(Path.Combine(_vault, file)).GetAccessControl();
                Assert.True(acl.AreAccessRulesProtected, $"{file} no longer inherits");
                Assert.Equal(AdministratorsSid, acl.GetOwner(typeof(SecurityIdentifier)));
                Assert.True(Has(AllowedRights(Path.Combine(_vault, file), AdministratorsSid), FileSystemRights.FullControl));
                Assert.Equal(0, AllowedRights(Path.Combine(_vault, file), OtherSid));
            }
        }

        [Fact]
        public void Harden_FilesCreatedAfterwards_AreWritableOnlyInTheWritableFolders()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var serviceLog = Path.Combine(_vault, ServiceLogsFolder, "Servy.Service.log");
            var sharedServiceLog = Path.Combine(_vault, ServiceLogsRoot, "Servy.Service.log");
            Directory.CreateDirectory(Path.Combine(_vault, OtherServiceLogsFolder));
            var otherServiceLog = Path.Combine(_vault, OtherServiceLogsFolder, "Servy.Service.log");
            var wal = Path.Combine(_vault, AppConfig.DbFolderName, "Servy.db-wal");
            var adminLog = Path.Combine(_vault, AppConfig.LogsFolderName, "Servy.Manager.log");
            var planted = Path.Combine(_vault, "planted.exe");
            var securityFile = Path.Combine(_vault, AppConfig.SecurityFolderName, "planted.dat");
            foreach (var file in new[] { serviceLog, sharedServiceLog, otherServiceLog, wal, adminLog, planted, securityFile })
            {
                File.WriteAllText(file, string.Empty);
            }

            // Assert: the service's own logs are writable and deletable (log rotation)...
            Assert.True(Has(AllowedRights(serviceLog, TargetSid), FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete));

            // ...and a file anywhere else, logs\services\ itself, another service's folder, SQLite's side files and the
            // administrative logs included, carries no grant at all
            Assert.Equal(0, AllowedRights(sharedServiceLog, TargetSid));
            Assert.Equal(0, AllowedRights(otherServiceLog, TargetSid));
            Assert.Equal(0, AllowedRights(wal, TargetSid));
            Assert.Equal(0, AllowedRights(adminLog, TargetSid));
            Assert.Equal(0, AllowedRights(planted, TargetSid));
            Assert.Equal(0, AllowedRights(securityFile, TargetSid));
        }

        [Fact]
        public void Harden_VaultGrantOfAPreviousVersion_IsRevoked()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the grant and the denial the vault root carried before
            CreateVault();
            var vault = new DirectoryInfo(_vault);
            var acl = vault.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Delete,
                InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Deny));
            vault.SetAccessControl(acl);
            var pdb = Path.Combine(_vault, "Servy.Service.pdb");
            File.WriteAllText(pdb, "symbols");

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Deny));
            Assert.Equal(0, AllowedRights(pdb, TargetSid));
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, AppConfig.SecurityFolderName), TargetSid));
        }

        [Fact]
        public void Harden_GrantsOfThePreviousLayout_AreRemovedFromTheDatabaseTheKeyAndTheLogs()
        {
            if (!(_isElevated)) return; // NotElevatedSkipReason

            // Arrange: what the previous hardening wrote - List and Create Files plus an inherited Modify on db\ and
            // logs\, Read and Write on a protected Servy.db, Read on a protected key - and the files that inherited
            // the folder grants (SQLite's -wal, the shared log). An earlier layout's grant on logs\services\ is there too, with
            // a log in it.
            CreateVault();
            var db = Path.Combine(_vault, AppConfig.DbFolderName);
            var logs = Path.Combine(_vault, AppConfig.LogsFolderName);
            var serviceLogs = Path.Combine(_vault, ServiceLogsRoot);
            Directory.CreateDirectory(serviceLogs);
            foreach (var folder in new[] { db, logs, serviceLogs })
            {
                var folderInfo = new DirectoryInfo(folder);
                var folderAcl = folderInfo.GetAccessControl(AccessControlSections.Access);
                folderAcl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Read | FileSystemRights.CreateFiles, AccessControlType.Allow));
                folderAcl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Modify,
                    InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
                folderInfo.SetAccessControl(folderAcl);
            }

            ProtectWithGrant(Path.Combine(_vault, DbFile), FileSystemRights.Read | FileSystemRights.Write);
            ProtectWithGrant(Path.Combine(_vault, KeyFile), FileSystemRights.Read);
            var wal = Path.Combine(db, "Servy.db-wal");
            File.WriteAllText(wal, "wal");
            var sharedLog = Path.Combine(logs, "Servy.Service.log");
            File.WriteAllText(sharedLog, "log");
            var movedLog = Path.Combine(serviceLogs, "Servy.Service.log");
            File.WriteAllText(movedLog, "log");
            Assert.True(Has(AllowedRights(movedLog, TargetSid), FileSystemRights.Write));
            Assert.True(Has(AllowedRights(wal, TargetSid), FileSystemRights.Write));
            Assert.True(Has(AllowedRights(Path.Combine(_vault, DbFile), TargetSid), FileSystemRights.Write));

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert: the account can neither read nor write anything in db\, security\ or logs\ any more, the log
            // left in logs\services\ itself included
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            foreach (var item in new[] { db, Path.Combine(_vault, DbFile), wal, Path.Combine(_vault, AppConfig.SecurityFolderName), Path.Combine(_vault, KeyFile), logs, sharedLog, serviceLogs, movedLog })
                Assert.Equal(0, AllowedRights(item, TargetSid));
            Assert.True(File.Exists(movedLog));

            // ... and logs\services\svc-one\ is the one folder it writes
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
        }

        [Fact]
        public void Harden_WritableFolderIsAJunction_IsNotGrantedAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var outside = Path.Combine(TempDirectory, "outside-logs");
            Directory.CreateDirectory(outside);
            Directory.CreateDirectory(Path.Combine(_vault, ServiceLogsRoot));
            RunCmd($"mklink /J \"{Path.Combine(_vault, ServiceLogsFolder)}\" \"{outside}\"");

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { ServiceLogsFolder }, result.Failed);
            Assert.DoesNotContain(ServiceLogsFolder, result.GrantedFolders);
            Assert.Empty(ExplicitRules(outside, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void Harden_RunTwice_IsIdempotent()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            var first = _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var second = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, first.Status);
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, second.Status);
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Allow));
            Assert.Equal(2, ExplicitRules(Path.Combine(_vault, ServiceLogsFolder), TargetSid, AccessControlType.Allow).Count);
            Assert.Single(ExplicitRules(Path.Combine(_vault, AppConfig.ServyServiceUIExe), TargetSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(Path.Combine(_vault, AppConfig.ServyHostExe), TargetSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(Path.Combine(_vault, KeyFile), TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void Harden_TwoAccounts_EachKeepsItsOwnAccess()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var second = _sut.Harden(OtherAccount, OtherServices, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, second.Status);
            var exe = Path.Combine(_vault, AppConfig.ServyServiceUIExe);
            Assert.True(Has(AllowedRights(exe, TargetSid), FileSystemRights.ReadAndExecute));
            Assert.True(Has(AllowedRights(exe, OtherSid), FileSystemRights.ReadAndExecute));
            var key = Path.Combine(_vault, KeyFile);
            Assert.Equal(0, AllowedRights(key, TargetSid));
            Assert.Equal(0, AllowedRights(key, OtherSid));
            var db = Path.Combine(_vault, DbFile);
            Assert.Equal(0, AllowedRights(db, TargetSid));
            Assert.Equal(0, AllowedRights(db, OtherSid));
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder), OtherSid);
        }

        [Fact]
        public void Harden_TwoAccounts_NeitherCanReachTheLogsOfTheOther()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            _sut.Harden(OtherAccount, OtherServices, CancellationToken.None);
            var ownLog = Path.Combine(_vault, ServiceLogsFolder, "Servy.Service.log");
            var otherLog = Path.Combine(_vault, OtherServiceLogsFolder, "Servy.Restarter.log");
            File.WriteAllText(ownLog, "one");
            File.WriteAllText(otherLog, "two");

            // Assert: each account holds no entry at all on the other's folder or on the files in it
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, OtherServiceLogsFolder), TargetSid));
            Assert.Equal(0, AllowedRights(otherLog, TargetSid));
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, ServiceLogsFolder), OtherSid));
            Assert.Equal(0, AllowedRights(ownLog, OtherSid));
            Assert.True(Has(AllowedRights(ownLog, TargetSid), FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete));
            Assert.True(Has(AllowedRights(otherLog, OtherSid), FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete));
        }

        [Fact]
        public void Harden_TwoServicesOfOneAccount_GrantsBothFolders()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            var result = _sut.Harden(TargetAccount, new[] { ServiceName, OtherServiceName }, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Equal(new[] { ServiceLogsFolder, OtherServiceLogsFolder }, result.GrantedFolders);
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder));
        }

        [Fact]
        public void Harden_ServiceTheAccountNoLongerRuns_LosesItsFolder()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the account ran both services, and svc-two has since moved to another account
            CreateVault();
            _sut.Harden(TargetAccount, new[] { ServiceName, OtherServiceName }, CancellationToken.None);
            var otherLog = Path.Combine(_vault, OtherServiceLogsFolder, "Servy.Service.log");
            File.WriteAllText(otherLog, "two");

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(ExplicitRules(Path.Combine(_vault, OtherServiceLogsFolder), TargetSid, AccessControlType.Allow));
            Assert.Equal(0, AllowedRights(otherLog, TargetSid));
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
        }

        [Fact]
        public void Harden_ServiceNameThatIsNotAFolderName_GrantsItsSafeFolder()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            const string unsafeName = "My:Service*";

            // Act
            var result = _sut.Harden(TargetAccount, new[] { unsafeName }, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            var folder = Path.Combine(_vault, ServiceLogsRoot, "My%3AService%2A");
            Assert.True(Directory.Exists(folder));
            AssertWritableFolder(folder);
        }

        #endregion

        #region Existing entries

        [Fact]
        public void Harden_ExplicitEntries_PurgesBroadGroupsAndTheTargetAndKeepsThirdParties()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var exe = Path.Combine(_vault, AppConfig.ServyServiceUIExe);
            var acl = new FileInfo(exe).GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(UsersSid, FileSystemRights.Modify, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Write, AccessControlType.Deny));
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(OtherSid, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            new FileInfo(exe).SetAccessControl(acl);

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(ExplicitRules(exe, UsersSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(exe, TargetSid, AccessControlType.Deny));
            var target = Assert.Single(ExplicitRules(exe, TargetSid, AccessControlType.Allow));
            Assert.False(Has((int)target.FileSystemRights, FileSystemRights.WriteData));
            Assert.True(Has(AllowedRights(exe, OtherSid), FileSystemRights.ReadAndExecute));
        }

        [Fact]
        public void Harden_BroadGroupDeny_IsKeptWhileItsGrantIsPurged()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var exe = Path.Combine(_vault, AppConfig.ServyServiceUIExe);
            var acl = new FileInfo(exe).GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(EveryoneSid, FileSystemRights.WriteData, AccessControlType.Deny));
            acl.AddAccessRule(new FileSystemAccessRule(EveryoneSid, FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(exe).SetAccessControl(acl);

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(ExplicitRules(exe, EveryoneSid, AccessControlType.Allow));
            var deny = Assert.Single(ExplicitRules(exe, EveryoneSid, AccessControlType.Deny));
            Assert.True(Has((int)deny.FileSystemRights, FileSystemRights.WriteData));
        }

        [Fact]
        public void Harden_FileOwnedByAnotherAccount_IsReownedByAdministrators()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange - an elevated process creates files owned by BUILTIN\Administrators already, so hand one file a
            //           different owner first: the current user's own SID, which any token may set as owner.
            CreateVault();
            var exe = Path.Combine(_vault, AppConfig.ServyServiceUIExe);
            using (var identity = WindowsIdentity.GetCurrent())
            {
                SetOwnerAndConfirm(exe, identity.User);

                // Act
                var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

                // Assert
                Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
                Assert.Contains(AppConfig.ServyServiceUIExe, result.Hardened);
                Assert.Equal(AdministratorsSid, new FileInfo(exe).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
            }
        }

        #endregion

        #region Missing and optional files

        [Fact]
        public void Harden_BinariesNotExtractedYet_HardensTheRestAndReportsThem()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            File.Delete(Path.Combine(_vault, AppConfig.ServyServiceCLIExe));
            File.Delete(Path.Combine(_vault, AppConfig.ServyRestarterExe));

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Incomplete, result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe }, result.Missing);
            Assert.Contains(AppConfig.ServyServiceUIExe, result.Hardened);
            Assert.True(Has(AllowedRights(Path.Combine(_vault, AppConfig.ServyServiceUIExe), TargetSid), FileSystemRights.ReadAndExecute));
            Assert.False(Has(AllowedRights(Path.Combine(_vault, AppConfig.ServyServiceUIExe), TargetSid), FileSystemRights.WriteData));
        }

        [Fact]
        public void Harden_ConfigurationFilesAbsent_AreSkippedWithoutFailing()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            File.Delete(Path.Combine(_vault, AppConfig.ServyServiceUIExe + ".config"));
            File.Delete(Path.Combine(_vault, AppConfig.ServyServiceCLIExe + ".config"));
            File.Delete(Path.Combine(_vault, AppConfig.ServyRestarterExe + ".config"));

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            // The three .exe.config files, and the binaries and settings files of the .NET build, which this vault does not hold
            Assert.Equal(8, result.Skipped.Count);
            Assert.Empty(result.Missing);
        }

        #endregion

        #region Links

        [Fact]
        public void Harden_FileIsASymbolicLink_IsNotTouchedAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var outside = Path.Combine(TempDirectory, "outside.exe");
            File.WriteAllText(outside, "outside");
            var link = Path.Combine(_vault, AppConfig.ServyRestarterExe);
            File.Delete(link);
            RunCmd($"mklink \"{link}\" \"{outside}\"");
            var before = new FileInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { AppConfig.ServyRestarterExe }, result.Failed);
            Assert.Equal(before, new FileInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        }

        [Fact]
        public void Harden_FileHasASecondHardLink_IsNotTouchedAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var exe = Path.Combine(_vault, AppConfig.ServyServiceCLIExe);
            RunCmd($"mklink /H \"{Path.Combine(TempDirectory, "second-link.exe")}\" \"{exe}\"");

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { AppConfig.ServyServiceCLIExe }, result.Failed);
            Assert.Empty(ExplicitRules(exe, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void Harden_VaultIsAJunction_GrantsNothingOnItAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            var realVault = Path.Combine(TempDirectory, "real-vault");
            Directory.CreateDirectory(realVault);
            RunCmd($"mklink /J \"{_vault}\" \"{realVault}\"");

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Empty(result.GrantedFolders);
            Assert.Contains(_vault, result.Failed);
            Assert.Empty(ExplicitRules(realVault, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void PurgeVault_VaultIsAJunction_PurgesNothingBehindItAndIsSkipped()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the real folder holds a file with an entry for the target account, and the vault is a junction to it.
            // The entry is written before the junction exists, so the arrange step never goes through the link.
            var realVault = Path.Combine(TempDirectory, "real-vault");
            Directory.CreateDirectory(realVault);
            var realFile = Path.Combine(realVault, AppConfig.ServyServiceUIExe);
            File.WriteAllText(realFile, "test");
            ProtectWithGrant(realFile, FileSystemRights.Read);
            RunCmd($"mklink /J \"{_vault}\" \"{realVault}\"");

            // Act
            var result = _sut.PurgeVault(new List<ServiceAccountGroup>());

            // Assert: the link is refused as a whole, and the file behind it keeps its entry
            Assert.Equal(ExePermissionsHardeningStatus.Skipped, result.Status);
            Assert.Empty(result.Revoked);
            Assert.NotEmpty(ExplicitRules(realFile, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void PurgeVault_FolderInTheVaultIsAJunction_PurgesNothingBehindItAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: a file outside the vault holds an entry for the target account, and the vault's logs\ is a
            // junction to its folder. The entry is written before the junction exists, so the arrange step never
            // goes through the link.
            Directory.CreateDirectory(_vault);
            var outside = Path.Combine(TempDirectory, "outside-logs");
            Directory.CreateDirectory(outside);
            var outsideFile = Path.Combine(outside, "other.log");
            File.WriteAllText(outsideFile, "test");
            ProtectWithGrant(outsideFile, FileSystemRights.Read);
            RunCmd($"mklink /J \"{Path.Combine(_vault, AppConfig.LogsFolderName)}\" \"{outside}\"");

            // Act
            var result = _sut.PurgeVault(new List<ServiceAccountGroup>());

            // Assert: the link is refused and never walked, so the file behind it keeps its entry
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Contains(AppConfig.LogsFolderName, result.Failed);
            Assert.DoesNotContain(Path.Combine(AppConfig.LogsFolderName, "other.log"), result.Revoked);
            Assert.NotEmpty(ExplicitRules(outsideFile, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void PurgeVault_FolderCannotBeListed_IsReportedAsFailedAndTheRestIsStillPurged()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: logs\ refuses List Folder to Administrators, so the walk cannot enumerate it. The Deny is an
            // administrative entry, so the purge keeps it and it is still there when the walk lists the folder.
            // security\ is listed after logs\, so its key file is only reached when the walk goes on.
            CreateVault();
            var key = Path.Combine(_vault, KeyFile);
            ProtectWithGrant(key, FileSystemRights.Read);
            var logs = Path.Combine(_vault, AppConfig.LogsFolderName);
            Directory.CreateDirectory(logs);
            SetListingDenied(logs, true);

            try
            {
                // Act
                var result = _sut.PurgeVault(new List<ServiceAccountGroup>());

                // Assert: the folder is named as failed, and the walk went on to purge a file in a folder after it
                Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
                Assert.Contains(AppConfig.LogsFolderName, result.Failed);
                Assert.Empty(ExplicitRules(key, TargetSid, AccessControlType.Allow));
            }
            finally
            {
                // The Deny would also stop the temporary directory from being cleaned up
                SetListingDenied(logs, false);
            }
        }

        #endregion

        #region Accounts that are not hardened

        [Theory]
        [ClassData(typeof(AdministrativePrincipalsData))]
        public void Harden_AdministrativePrincipal_ChangesNothing(string account)
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var exe = Path.Combine(_vault, AppConfig.ServyServiceUIExe);
            var vaultBefore = Sddl(_vault);
            var exeBefore = Sddl(exe);

            // Act
            var result = _sut.Harden(account, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Skipped, result.Status);
            Assert.Equal(vaultBefore, Sddl(_vault));
            Assert.Equal(exeBefore, Sddl(exe));
        }

        [Theory]
        [InlineData("Everyone")]
        [InlineData(@"BUILTIN\Users")]
        [InlineData("definitely-not-an-account-7c1f")]
        public void Harden_InvalidAccount_ChangesNothing(string account)
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var vaultBefore = Sddl(_vault);

            // Act
            var result = _sut.Harden(account, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InvalidAccount, result.Status);
            Assert.Equal(vaultBefore, Sddl(_vault));
        }

        #endregion

        #region Entry points

        [Fact]
        public async Task HardenAsync_FullVault_ReturnsTrue()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();

            // Act
            var hardened = await _sut.HardenAsync(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.True(hardened);
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, KeyFile), TargetSid));
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, AppConfig.ServyHostExe), TargetSid));
        }

        [Fact]
        public async Task SecureVaultAsync_GrantsTheAccountsOfInstalledServicesTheirAccessBack()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "local-system", RunAsLocalSystem = true },
                new ServiceDto { Name = ServiceName, RunAsLocalSystem = false, UserAccount = TargetAccount },
                new ServiceDto { Name = OtherServiceName, RunAsLocalSystem = false, UserAccount = @"nt authority\localservice" },
            });

            // Act
            await _sut.SecureVaultAsync(repository.Object, CancellationToken.None);

            // Assert
            var restarter = Path.Combine(_vault, AppConfig.ServyRestarterExe);
            Assert.True(Has(AllowedRights(restarter, TargetSid), FileSystemRights.ReadAndExecute));
            Assert.False(Has(AllowedRights(restarter, TargetSid), FileSystemRights.Delete));

            // Both spellings are one account, so it keeps the folders of both its services
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder));
        }

        [Fact]
        public async Task HardenServiceAsync_KeepsTheFoldersOfTheOtherServicesOfTheAccount()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: svc-two already runs under the account, and svc-one is being installed under it
            CreateVault();
            _sut.Harden(TargetAccount, OtherServices, CancellationToken.None);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = OtherServiceName, RunAsLocalSystem = false, UserAccount = TargetAccount },
            });

            // Act
            var hardened = await _sut.HardenServiceAsync(ServiceName, TargetAccount, repository.Object, CancellationToken.None);

            // Assert
            Assert.True(hardened);
            AssertWritableFolder(Path.Combine(_vault, ServiceLogsFolder));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder));
        }

        #endregion

        #region Revocation (#7161)

        [Fact]
        public void RevokeIfUnused_AfterHardening_RemovesEveryEntryOfTheAccountAndKeepsTheOtherAccount()
        {
            if (!_isElevated) return;

            // Arrange
            CreateVault();
            GrantInheritedModify(TargetSid);
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            _sut.Harden(OtherAccount, OtherServices, CancellationToken.None);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = OtherAccount } }, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Empty(result.Failed);
            var items = new List<string> { _vault };
            foreach (var folder in ServyExePermissionsHardener.GetWritableFolders(Services))
                items.Add(Path.Combine(_vault, folder));
            foreach (var file in new[] { AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe, AppConfig.ServyHostExe, DllFile,
                AppConfig.ServyServiceUIExe + ".config", AppConfig.ServyServiceCLIExe + ".config", AppConfig.ServyRestarterExe + ".config", AppConfig.ServyHostExe + ".config",
                DbFile, KeyFile, AppConfig.DbFolderName, AppConfig.SecurityFolderName, AppConfig.LogsFolderName, ServiceLogsRoot })
                items.Add(Path.Combine(_vault, file));
            foreach (var item in items)
            {
                Assert.Empty(ExplicitRules(item, TargetSid, AccessControlType.Allow));
                Assert.Empty(ExplicitRules(item, TargetSid, AccessControlType.Deny));
                Assert.Equal(0, AllowedRights(item, TargetSid));
            }

            // A file the service writes later inherits nothing, and the account that still runs a service keeps
            // exactly what it had - which, for the database and the key, is nothing either
            var laterLog = Path.Combine(_vault, ServiceLogsFolder, "later.log");
            File.WriteAllText(laterLog, "later");
            Assert.Equal(0, AllowedRights(laterLog, TargetSid));
            var otherLaterLog = Path.Combine(_vault, OtherServiceLogsFolder, "later.log");
            File.WriteAllText(otherLaterLog, "later");
            Assert.Equal(0, AllowedRights(otherLaterLog, TargetSid));
            Assert.True(Has(AllowedRights(otherLaterLog, OtherSid), FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete));
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, KeyFile), OtherSid));
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, DbFile), OtherSid));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder), OtherSid);
        }

        [Fact]
        public void RevokeIfUnused_AccountStillRunsAService_KeepsEverything()
        {
            if (!_isElevated) return;

            // Arrange
            CreateVault();
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var before = Sddl(Path.Combine(_vault, KeyFile));

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = ServiceName, UserAccount = @"nt authority\localservice" } }, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.Empty(result.Revoked);
            Assert.Equal(before, Sddl(Path.Combine(_vault, KeyFile)));
            foreach (var folder in ServyExePermissionsHardener.GetWritableFolders(Services))
                AssertWritableFolder(Path.Combine(_vault, folder));
        }

        [Fact]
        public void RevokeIfUnused_AccountStillRunsAnotherService_RevokesOnlyTheRemovedServiceFolder()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the account runs both services, and svc-one is removed
            CreateVault();
            _sut.Harden(TargetAccount, new[] { ServiceName, OtherServiceName }, CancellationToken.None);
            var removedLog = Path.Combine(_vault, ServiceLogsFolder, "Servy.Service.log");
            File.WriteAllText(removedLog, "one");
            var exeBefore = Sddl(Path.Combine(_vault, AppConfig.ServyServiceUIExe));

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = TargetAccount } }, CancellationToken.None);

            // Assert: the removed service's folder and log are out of reach, the remaining one is untouched
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.Equal(new[] { ServiceLogsFolder }, result.Revoked);
            Assert.Empty(ExplicitRules(Path.Combine(_vault, ServiceLogsFolder), TargetSid, AccessControlType.Allow));
            Assert.Equal(0, AllowedRights(removedLog, TargetSid));
            Assert.True(File.Exists(removedLog));
            AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder));
            Assert.Equal(exeBefore, Sddl(Path.Combine(_vault, AppConfig.ServyServiceUIExe)));
        }

        [Fact]
        public void RevokeIfUnused_AccountStillRunsAnotherService_RemovedServiceFolderCannotBeListed_IsReportedAsFailed()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the account runs both services and svc-one is removed, but its log folder refuses List Folder
            // to Administrators, so the walk can rewrite the folder's own ACL yet cannot enumerate its content
            CreateVault();
            _sut.Harden(TargetAccount, new[] { ServiceName, OtherServiceName }, CancellationToken.None);
            var removedFolder = Path.Combine(_vault, ServiceLogsFolder);
            SetListingDenied(removedFolder, true);

            try
            {
                // Act
                var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = TargetAccount } }, CancellationToken.None);

                // Assert: the folder is named as failed, so the outcome is Failed rather than InUse, and the remaining
                //         service's folder is untouched
                Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
                Assert.Equal(new[] { ServiceLogsFolder }, result.Failed);
                Assert.Contains("another service still runs under it", result.Reason);
                AssertWritableFolder(Path.Combine(_vault, OtherServiceLogsFolder));

                // ...and the folder's own grant was still revoked before its listing failed
                Assert.Equal(new[] { ServiceLogsFolder }, result.Revoked);
                Assert.Empty(ExplicitRules(removedFolder, TargetSid, AccessControlType.Allow));
            }
            finally
            {
                // The Deny would also stop the temporary directory from being cleaned up
                SetListingDenied(removedFolder, false);
            }
        }

        [Fact]
        public void RevokeIfUnused_FolderCannotBeListed_IsReportedAsFailedAndTheRestIsStillRevoked()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: logs\ refuses List Folder to Administrators, so the walk cannot enumerate it. Revoking only
            // removes the target's entries, so the Deny is still there when the walk lists the folder.
            CreateVault();
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            // recovery\ is walked after logs\, so a grant written now is only revoked when the walk goes on
            var recovery = Path.Combine(_vault, AppConfig.RecoveryFolderName);
            Directory.CreateDirectory(recovery);
            var counter = Path.Combine(recovery, "svc-one_restartAttempts.dat");
            File.WriteAllText(counter, "2");
            ProtectWithGrant(counter, FileSystemRights.Read);
            var logs = Path.Combine(_vault, AppConfig.LogsFolderName);
            SetListingDenied(logs, true);

            try
            {
                // Act
                var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto>(), CancellationToken.None);

                // Assert: the folder is named as failed, and the walk went on to revoke a file outside it
                Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
                Assert.Contains(AppConfig.LogsFolderName, result.Failed);
                Assert.Empty(ExplicitRules(Path.Combine(_vault, AppConfig.ServyServiceUIExe), TargetSid, AccessControlType.Allow));
                Assert.Empty(ExplicitRules(counter, TargetSid, AccessControlType.Allow));
            }
            finally
            {
                // The Deny would also stop the temporary directory from being cleaned up
                SetListingDenied(logs, false);
            }
        }

        [Fact]
        public void RevokeIfUnused_LogFolderAndFileOwnedByTheAccount_AreReownedByAdministrators()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange - a log the service account created is owned by it; an elevated process creates items owned by
            //           BUILTIN\Administrators, so hand the log folder and a log the current user's own SID, which any
            //           token may set as owner, and revoke that account (#7442)
            CreateVault();
            var folder = Path.Combine(_vault, ServiceLogsFolder);
            Directory.CreateDirectory(folder);
            var log = Path.Combine(folder, "Servy.Service.log");
            File.WriteAllText(log, "one");
            using (var identity = WindowsIdentity.GetCurrent())
            {
                SetOwnerAndConfirm(folder, identity.User);
                SetOwnerAndConfirm(log, identity.User);

                // Act
                var result = _sut.RevokeIfUnused(identity.Name, ServiceName, new List<ServiceDto>(), CancellationToken.None);

                // Assert - neither item is left to the account, so it holds no implicit right to rewrite their DACLs
                Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
                Assert.Empty(result.Failed);
                Assert.Contains(ServiceLogsFolder, result.Revoked);
                Assert.Contains(Path.Combine(ServiceLogsFolder, "Servy.Service.log"), result.Revoked);
                Assert.Equal(AdministratorsSid, new DirectoryInfo(folder).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
                Assert.Equal(AdministratorsSid, new FileInfo(log).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
                Assert.True(File.Exists(log));
            }
        }

        [Fact]
        public void RevokeIfUnused_LegacyRecoveryFolderAndCounterOwnedByTheAccount_AreReownedByAdministrators()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange - a version before v10.2 let the service account write its restart attempts counter in recovery\, so
            //           the folder and the counter it created can be owned by it until the migration deletes them; hand both
            //           the current user's own SID, which any token may set as owner, and revoke that account (#7532)
            CreateVault();
            var recovery = Path.Combine(_vault, AppConfig.RecoveryFolderName);
            Directory.CreateDirectory(recovery);
            var counter = Path.Combine(recovery, "svc-one_restartAttempts.dat");
            File.WriteAllText(counter, "2");
            using (var identity = WindowsIdentity.GetCurrent())
            {
                SetOwnerAndConfirm(recovery, identity.User);
                SetOwnerAndConfirm(counter, identity.User);

                // Act
                var result = _sut.RevokeIfUnused(identity.Name, ServiceName, new List<ServiceDto>(), CancellationToken.None);

                // Assert - neither item is left to the account, so it holds no implicit right to rewrite their DACLs, and the
                //          counter is kept for the migration to import
                Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
                Assert.Empty(result.Failed);
                Assert.Contains(AppConfig.RecoveryFolderName, result.Revoked);
                Assert.Contains(Path.Combine(AppConfig.RecoveryFolderName, "svc-one_restartAttempts.dat"), result.Revoked);
                Assert.Equal(AdministratorsSid, new DirectoryInfo(recovery).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
                Assert.Equal(AdministratorsSid, new FileInfo(counter).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
                Assert.Equal("2", File.ReadAllText(counter));
            }
        }

        [Fact]
        public void RevokeIfUnused_FileIsASymbolicLink_IsNotTouchedAndFails()
        {
            if (!_isElevated) return;

            // Arrange
            CreateVault();
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var outside = Path.Combine(TempDirectory, "outside.exe");
            File.WriteAllText(outside, "outside");
            var outsideAcl = new FileInfo(outside).GetAccessControl(AccessControlSections.Access);
            outsideAcl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(outside).SetAccessControl(outsideAcl);
            var link = Path.Combine(_vault, AppConfig.ServyRestarterExe);
            File.Delete(link);
            RunCmd($"mklink \"{link}\" \"{outside}\"");
            var before = new FileInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto>(), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { AppConfig.ServyRestarterExe }, result.Failed);
            Assert.Equal(before, new FileInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
            Assert.Empty(ExplicitRules(Path.Combine(_vault, KeyFile), TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void RevokeIfUnused_VaultIsAJunction_RemovesNothingOnItsTargetAndFails()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the grant is written on the real directory, before the junction exists,
            // so the arrange step itself never goes through the link.
            var realVault = Path.Combine(TempDirectory, "real-vault");
            Directory.CreateDirectory(realVault);
            var real = new DirectoryInfo(realVault);
            var acl = real.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            real.SetAccessControl(acl);
            RunCmd($"mklink /J \"{_vault}\" \"{realVault}\"");

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto>(), CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { _vault }, result.Failed);
            Assert.Empty(result.Revoked);
            Assert.NotEmpty(ExplicitRules(realVault, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void RevokeIfUnused_ClosedFolderIsAJunction_RemovesNothingOnItsTargetAndFails()
        {
                        if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: a file outside the vault holds an entry for the target account, and the vault's logs\ is a
            // junction to its folder. The grant is written before the junction exists, so the arrange step never
            // goes through the link.
            CreateVault();
            var outside = Path.Combine(TempDirectory, "outside-logs");
            Directory.CreateDirectory(outside);
            var outsideFile = Path.Combine(outside, "other.log");
            File.WriteAllText(outsideFile, "test");
            ProtectWithGrant(outsideFile, FileSystemRights.Read);
            RunCmd($"mklink /J \"{Path.Combine(_vault, AppConfig.LogsFolderName)}\" \"{outside}\"");

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto>(), CancellationToken.None);

            // Assert: the link is refused, and the walk never reached the file behind it
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Contains(AppConfig.LogsFolderName, result.Failed);
            Assert.DoesNotContain(Path.Combine(AppConfig.LogsFolderName, "other.log"), result.Revoked);
            Assert.NotEmpty(ExplicitRules(outsideFile, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public async Task RevokeIfUnusedAsync_LastServiceOfTheAccountRemoved_RevokesAndReturnsTrue()
        {
            if (!_isElevated) return;

            // Arrange
            CreateVault();
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var repository = new Mock<IServiceRepository>();
            repository.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceDto>
            {
                new ServiceDto { Name = "local-system", RunAsLocalSystem = true },
            });

            // Act
            var revoked = await _sut.RevokeIfUnusedAsync(TargetAccount, ServiceName, repository.Object, CancellationToken.None);

            // Assert
            Assert.True(revoked);
            Assert.Equal(0, AllowedRights(Path.Combine(_vault, KeyFile), TargetSid));
            Assert.Empty(ExplicitRules(Path.Combine(_vault, AppConfig.DbFolderName), TargetSid, AccessControlType.Allow));
            Assert.Empty(ExplicitRules(Path.Combine(_vault, ServiceLogsFolder), TargetSid, AccessControlType.Allow));
        }

        #endregion

#if DEBUG
        #region Debug binary directory (#8374)

        [Fact]
        public void Harden_DebugBinaryDirectory_GrantsReadAndExecuteAndKeepsTheDeveloperEntries()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var bin = CreateDebugBinaryDirectory();
            _sut.DebugBinaryDirectory = bin;

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert: one inheritable Read & Execute entry on the folder reaches every binary in it, without write or Delete
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(result.Failed);
            Assert.Contains(bin, result.GrantedFolders);
            var grant = Assert.Single(ExplicitRules(bin, TargetSid, AccessControlType.Allow));
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, grant.InheritanceFlags);
            Assert.Equal(PropagationFlags.None, grant.PropagationFlags);
            foreach (var file in DebugBinaries)
            {
                var rights = AllowedRights(Path.Combine(bin, file), TargetSid);
                Assert.True(Has(rights, FileSystemRights.ReadAndExecute), $"{file} is Read & Execute");
                Assert.False(Has(rights, FileSystemRights.WriteData), $"{file} is not writable");
                Assert.False(Has(rights, FileSystemRights.Delete), $"{file} is not deletable");
            }

            // The developer's entry and the folder's inheritance are left as they are
            Assert.Single(ExplicitRules(bin, OtherSid, AccessControlType.Allow));
            Assert.True(Has(AllowedRights(Path.Combine(bin, AppConfig.ServyServiceUIExe), OtherSid), FileSystemRights.Modify));
            Assert.False(new DirectoryInfo(bin).GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected);
        }

        [Fact]
        public void Harden_DebugBinaryDirectoryIsTheVault_GrantsNothingOnTheVaultRoot()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the base directory ends with a separator, the vault directory does not
            CreateVault();
            _sut.DebugBinaryDirectory = _vault + Path.DirectorySeparatorChar;

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Equal(ServyExePermissionsHardener.GetWritableFolders(Services), result.GrantedFolders);
            Assert.Empty(ExplicitRules(_vault, TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void RevokeIfUnused_DebugBinaryDirectory_RemovesOnlyTheHardeningGrant()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the hardening granted the folder, and the developer gave the account an entry of their own there
            CreateVault();
            var bin = CreateDebugBinaryDirectory();
            _sut.DebugBinaryDirectory = bin;
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var info = new DirectoryInfo(bin);
            var acl = info.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, FileSystemRights.ReadAttributes, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(acl);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = OtherAccount } }, CancellationToken.None);

            // Assert: the binaries are out of reach, and only the developer's entries remain
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Contains(bin, result.Revoked);
            var remaining = Assert.Single(ExplicitRules(bin, TargetSid, AccessControlType.Allow));
            Assert.Equal(InheritanceFlags.None, remaining.InheritanceFlags);
            foreach (var file in DebugBinaries)
                Assert.Equal(0, AllowedRights(Path.Combine(bin, file), TargetSid));
            Assert.Single(ExplicitRules(bin, OtherSid, AccessControlType.Allow));
            Assert.False(info.GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected);
        }

        [Fact]
        public void RevokeIfUnused_DebugBinaryDirectory_AccountStillRunsAService_KeepsTheGrant()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var bin = CreateDebugBinaryDirectory();
            _sut.DebugBinaryDirectory = bin;
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var before = Sddl(bin);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = ServiceName, UserAccount = TargetAccount } }, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.InUse, result.Status);
            Assert.Single(ExplicitRules(bin, TargetSid, AccessControlType.Allow));
            Assert.True(Has(AllowedRights(Path.Combine(bin, AppConfig.ServyServiceUIExe), TargetSid), FileSystemRights.ReadAndExecute));
            Assert.Equal(before, Sddl(bin));
        }

        [Fact]
        public void Harden_DebugBinaryDirectory_InheritanceDisabledBinaries_GrantsEachOfThemReadAndExecute()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the build left every file with inheritance disabled, so the entry on the folder reaches none of them
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert: each wrapper, restarter and companion file holds its own Read & Execute entry, and nothing more
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Empty(result.Failed);
            Assert.Single(ExplicitRules(bin, TargetSid, AccessControlType.Allow));
            foreach (var file in GrantedDebugBinaries)
            {
                var path = Path.Combine(bin, file);
                var grant = Assert.Single(ExplicitRules(path, TargetSid, AccessControlType.Allow));
                Assert.Equal(InheritanceFlags.None, grant.InheritanceFlags);
                var rights = AllowedRights(path, TargetSid);
                Assert.True(Has(rights, FileSystemRights.ReadAndExecute), $"{file} is Read & Execute");
                Assert.False(Has(rights, FileSystemRights.WriteData), $"{file} is not writable");
                Assert.False(Has(rights, FileSystemRights.Delete), $"{file} is not deletable");

                // The file keeps its inheritance setting and the entries it had
                var acl = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
                Assert.True(acl.AreAccessRulesProtected, $"{file} still has inheritance disabled");
                Assert.Single(ExplicitRules(path, AdministratorsSid, AccessControlType.Allow));
            }

            // A file the wrappers do not load is left alone
            Assert.Equal(0, AllowedRights(Path.Combine(bin, UngrantedDebugFile), TargetSid));
        }

        [Fact]
        public void Harden_DebugBinaryDirectoryCannotBeListed_ReportsTheFolderAsFailedOnce()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: the folder's ACL can still be rewritten, but its content cannot be listed
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;
            SetListingDenied(bin, true);

            try
            {
                // Act
                var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

                // Assert: the folder entry was written, the listing failure is reported once, and no binary was granted
                Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
                Assert.Contains(bin, result.GrantedFolders);
                Assert.Equal(new[] { bin }, result.Failed);
                foreach (var file in GrantedDebugBinaries)
                    Assert.Empty(ExplicitRules(Path.Combine(bin, file), TargetSid, AccessControlType.Allow));
            }
            finally
            {
                // The Deny would also stop the temporary directory from being cleaned up
                SetListingDenied(bin, false);
            }
        }

        [Fact]
        public async Task Harden_DebugBinaryDirectory_AfterTheResourceExtraction_GrantsTheExtractedWrapper()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: a Debug build extracts the wrapper into its build output folder with the vault's protected ACL
            CreateVault();
            var bin = CreateDebugBinaryDirectory();
            var wrapper = Path.Combine(bin, AppConfig.ServyServiceCLIExe);
            var assembly = new WrapperResourceAssembly();
            var processKiller = new Mock<IProcessKiller>();
            processKiller.Setup(k => k.KillProcessTreeAndParents(It.IsAny<string>(), It.IsAny<bool>())).Returns(true);
            var resourceHelper = new ResourceHelper(new Mock<IServiceHelper>().Object, processKiller.Object) { BaseExtractionDirectory = bin };
            Assert.True(await resourceHelper.CopyEmbeddedResourceAsync(assembly, "Servy.Resources", AppConfig.ServyServiceCLIFileName, "exe", cancellationToken: CancellationToken.None));
            Assert.True(new FileInfo(wrapper).GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected);
            Assert.Equal(0, AllowedRights(wrapper, TargetSid));
            _sut.DebugBinaryDirectory = bin;

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert
            Assert.Equal(ExePermissionsHardeningStatus.Hardened, result.Status);
            Assert.Single(ExplicitRules(wrapper, TargetSid, AccessControlType.Allow));
            Assert.True(Has(AllowedRights(wrapper, TargetSid), FileSystemRights.ReadAndExecute));
        }

        [Fact]
        public void RevokeIfUnused_DebugBinaryDirectory_RemovesTheGrantOnEachBinary()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;
            _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = OtherAccount } }, CancellationToken.None);

            // Assert: no binary is left within reach, and each keeps its inheritance setting and the entries it had
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Empty(result.Failed);
            foreach (var file in GrantedDebugBinaries)
            {
                var path = Path.Combine(bin, file);
                Assert.Contains(path, result.Revoked);
                Assert.Empty(ExplicitRules(path, TargetSid, AccessControlType.Allow));
                Assert.Equal(0, AllowedRights(path, TargetSid));
                Assert.True(new FileInfo(path).GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected, $"{file} still has inheritance disabled");
                Assert.Single(ExplicitRules(path, AdministratorsSid, AccessControlType.Allow));
            }
        }

        [Fact]
        public void RevokeIfUnused_DebugBinaryDirectoryNeverGranted_ReportsNothingThereAsRevoked()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: a Debug build output folder whose folder and binaries never received the hardening grant
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;
            var before = Sddl(bin);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = OtherAccount } }, CancellationToken.None);

            // Assert: nothing there held the grant, so neither the folder nor any binary is reported as revoked
            Assert.Equal(ExePermissionsHardeningStatus.Revoked, result.Status);
            Assert.Empty(result.Failed);
            Assert.DoesNotContain(bin, result.Revoked);
            foreach (var file in GrantedDebugBinaries)
                Assert.DoesNotContain(Path.Combine(bin, file), result.Revoked);
            Assert.Equal(before, Sddl(bin));
        }

        [Fact]
        public void Harden_DebugBinaryAclCannotBeRewritten_ReportsTheFileAsFailedAndGrantsTheOthers()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: one wrapper in the Debug build output folder refuses an ACL rewrite, even to an elevated process
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;
            var locked = Path.Combine(bin, AppConfig.ServyServiceCLIExe);
            DenyAclRewrite(locked, keepTargetEntries: false);

            // Act
            var result = _sut.Harden(TargetAccount, Services, CancellationToken.None);

            // Assert: the file is reported by its full path and holds no grant, and every other binary was still granted
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { locked }, result.Failed);
            Assert.Empty(ExplicitRules(locked, TargetSid, AccessControlType.Allow));
            foreach (var file in GrantedDebugBinaries.Where(f => f != AppConfig.ServyServiceCLIExe))
                Assert.Single(ExplicitRules(Path.Combine(bin, file), TargetSid, AccessControlType.Allow));
        }

        [Fact]
        public void RevokeIfUnused_DebugBinaryAclCannotBeRewritten_ReportsTheFileAsFailedAndRevokesTheOthers()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange: every binary was granted, then one of them stopped accepting an ACL rewrite with its grant still on it
            CreateVault();
            var bin = CreateInheritanceDisabledDebugBinaries();
            _sut.DebugBinaryDirectory = bin;
            _sut.Harden(TargetAccount, Services, CancellationToken.None);
            var locked = Path.Combine(bin, AppConfig.ServyServiceCLIExe);
            DenyAclRewrite(locked, keepTargetEntries: true);

            // Act
            var result = _sut.RevokeIfUnused(TargetAccount, ServiceName, new List<ServiceDto> { new ServiceDto { Name = OtherServiceName, UserAccount = OtherAccount } }, CancellationToken.None);

            // Assert: the file is reported as failed and keeps its grant, and every other binary was still revoked
            Assert.Equal(ExePermissionsHardeningStatus.Failed, result.Status);
            Assert.Equal(new[] { locked }, result.Failed);
            Assert.Single(ExplicitRules(locked, TargetSid, AccessControlType.Allow));
            Assert.DoesNotContain(locked, result.Revoked);
            foreach (var file in GrantedDebugBinaries.Where(f => f != AppConfig.ServyServiceCLIExe))
                Assert.Contains(Path.Combine(bin, file), result.Revoked);
        }

        /// <summary>
        /// Gives a file a protected DACL in which nobody, its owner included, holds Change Permissions: OWNER RIGHTS and
        /// Everyone get Full Control without it, and only the explicit entries of the target account stay when asked. An
        /// elevated process is refused <c>SetAccessControl</c> on such a file (measured by #8271), and Everyone keeps Delete,
        /// so the temporary directory can still be removed.
        /// </summary>
        /// <param name="file">The file to lock.</param>
        /// <param name="keepTargetEntries"><see langword="true"/> to keep the explicit entries of the target account,
        /// <see langword="false"/> to drop every explicit entry.</param>
        private static void DenyAclRewrite(string file, bool keepTargetEntries)
        {
            var info = new FileInfo(file);
            var acl = info.GetAccessControl(AccessControlSections.Access);
            acl.SetAccessRuleProtection(true, false);
            foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, false, typeof(SecurityIdentifier)))
            {
                if (!keepTargetEntries || !TargetSid.Equals(rule.IdentityReference))
                    acl.RemoveAccessRuleSpecific(rule);
            }

            var noChangePermissions = FileSystemRights.FullControl & ~FileSystemRights.ChangePermissions;
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-3-4"), noChangePermissions, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(EveryoneSid, noChangePermissions, AccessControlType.Allow));
            info.SetAccessControl(acl);
        }

        /// <summary>
        /// An assembly that embeds the CLI service wrapper as <c>Servy.Resources.&lt;wrapper&gt;.exe</c>. Moq cannot proxy
        /// <see cref="Assembly"/> on .NET Framework 4.8, which implements <c>ISerializable</c> without a deserialization
        /// constructor.
        /// </summary>
        private sealed class WrapperResourceAssembly : Assembly
        {
            /// <summary>
            /// Returns a two-byte stand-in for the wrapper, and <see langword="null"/> for any other resource.
            /// </summary>
            /// <param name="name">The manifest resource name.</param>
            /// <returns>The stream, or <see langword="null"/>.</returns>
            public override Stream GetManifestResourceStream(string name)
                => name == $"Servy.Resources.{AppConfig.ServyServiceCLIFileName}.exe" ? new MemoryStream(new byte[] { 0x4D, 0x5A }) : null;
        }

        /// <summary>
        /// The files <see cref="CreateInheritanceDisabledDebugBinaries"/> puts in the Debug build output folder that the
        /// hardening grants one by one: the wrappers and the restarter of both builds, and a file of each companion kind.
        /// </summary>
        private static readonly string[] GrantedDebugBinaries =
        {
            AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe,
            AppConfig.OtherBuildServiceUIExe, AppConfig.OtherBuildServiceCLIExe, AppConfig.OtherBuildRestarterExe,
            "Servy.Core.dll", AppConfig.ServyServiceUIExe + ".config", "Servy.Service.deps.json", "Servy.Service.runtimeconfig.json",
        };

        /// <summary>
        /// A file <see cref="CreateInheritanceDisabledDebugBinaries"/> puts in the Debug build output folder that the
        /// hardening does not grant.
        /// </summary>
        private const string UngrantedDebugFile = "Servy.Service.pdb";

        /// <summary>
        /// Creates the folder <see cref="CreateDebugBinaryDirectory"/> creates, adds the <see cref="GrantedDebugBinaries"/>
        /// and the <see cref="UngrantedDebugFile"/> to it, and disables the inheritance of every file in it, leaving Full
        /// Control for Administrators and Local System only, as the build output can.
        /// </summary>
        /// <returns>The folder's full path.</returns>
        private string CreateInheritanceDisabledDebugBinaries()
        {
            var bin = CreateDebugBinaryDirectory();
            foreach (var file in GrantedDebugBinaries.Append(UngrantedDebugFile))
                File.WriteAllText(Path.Combine(bin, file), "test");

            foreach (var path in Directory.GetFiles(bin))
            {
                var info = new FileInfo(path);
                var acl = info.GetAccessControl(AccessControlSections.Access);
                acl.SetAccessRuleProtection(true, false);
                acl.AddAccessRule(new FileSystemAccessRule(AdministratorsSid, FileSystemRights.FullControl, AccessControlType.Allow));
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
                info.SetAccessControl(acl);
            }

            return bin;
        }

        /// <summary>
        /// The files <see cref="CreateDebugBinaryDirectory"/> puts in the Debug build output folder: a wrapper, the
        /// restarter and a DLL they load.
        /// </summary>
        private static readonly string[] DebugBinaries = { AppConfig.ServyServiceUIExe, AppConfig.ServyRestarterExe, "Servy.Core.dll" };

        /// <summary>
        /// Creates a Debug build output folder outside the vault holding the <see cref="DebugBinaries"/>, and gives
        /// <c>NT AUTHORITY\NetworkService</c> an entry of the developer's own on it: Modify on the folder and everything in it.
        /// </summary>
        /// <returns>The folder's full path.</returns>
        private string CreateDebugBinaryDirectory()
        {
            var bin = Path.GetFullPath(Path.Combine(TempDirectory, "bin", "Debug"));
            Directory.CreateDirectory(bin);
            foreach (var file in DebugBinaries)
                File.WriteAllText(Path.Combine(bin, file), "test");

            var info = new DirectoryInfo(bin);
            var acl = info.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(OtherSid, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(acl);
            return bin;
        }

        #endregion
#endif

        #region Seams against the real system

        [Theory]
        [ClassData(typeof(WellKnownAccountData))]
        public void ResolveAccount_WellKnownNames_ResolveToTheirSid(string account, WellKnownSidType expected)
        {
            // Arrange
            var probe = new SeamProbe(_vault);

            // Act
            var sid = probe.Resolve(account);

            // Assert
            Assert.Equal(new SecurityIdentifier(expected, null), sid);
        }

        [Fact]
        public void ResolveAccount_UnknownName_ReturnsNull()
        {
            // Arrange & Act
            var sid = new SeamProbe(_vault).Resolve("definitely-not-an-account-7c1f");

            // Assert
            Assert.Null(sid);
        }

        [Fact]
        public void ResolveAccount_NameNtAccountRejects_ReturnsNull()
        {
            // Arrange
            var probe = new SeamProbe(_vault);
            var name = new string('a', 600);

            // Act
            var sid = probe.Resolve(name);

            // Assert
            Assert.Null(sid);
        }

        [Fact]
        public void ResolveAccount_RelativeNotation_ResolvesALocalAccount()
        {
            // Arrange
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var name = identity.Name;
                var slash = name.IndexOf('\\');

                // The relative '.\user' notation only names local accounts
                if (slash <= 0 || !string.Equals(name.Substring(0, slash), Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                    return;

                // Act
                var sid = new SeamProbe(_vault).Resolve(@".\" + name.Substring(slash + 1));

                // Assert
                Assert.Equal(identity.User, sid);
            }
        }

        [Fact]
        public void IsAdministratorsMember_ElevatedCurrentUser_IsNeverReportedAsNotAMember()
        {
            if (!_isElevated) return; // rewriting file owners and DACLs requires an elevated process

            // Arrange
            using (var identity = WindowsIdentity.GetCurrent())
            {
                // Act
                var member = new SeamProbe(_vault).IsMember(identity.User);

                // Assert: a direct member is found, one admitted through a nested group is "unknown"
                Assert.NotEqual((bool?)false, member);
            }
        }

        [Fact]
        public void IsAdministratorsMember_LocalService_IsNeverReportedAsAMember()
        {
            // Arrange & Act
            var member = new SeamProbe(_vault).IsMember(TargetSid);

            // Assert
            Assert.NotEqual((bool?)true, member);
        }

        [Fact]
        public void GetHardLinkCount_CountsTheLinks()
        {
            // Arrange
            var probe = new SeamProbe(_vault);
            var file = Path.Combine(TempDirectory, "links.bin");
            File.WriteAllText(file, "x");

            // Act
            var single = probe.LinkCount(file);
            RunCmd($"mklink /H \"{Path.Combine(TempDirectory, "links-2.bin")}\" \"{file}\"");
            var doubled = probe.LinkCount(file);
            var missing = probe.LinkCount(Path.Combine(TempDirectory, "absent.bin"));

            // Assert
            Assert.Equal(1, single);
            Assert.Equal(2, doubled);
            Assert.Equal(-1, missing);
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Creates a vault holding every file the hardening covers.
        /// </summary>
        private void CreateVault()
        {
            Directory.CreateDirectory(Path.Combine(_vault, AppConfig.DbFolderName));
            Directory.CreateDirectory(Path.Combine(_vault, AppConfig.SecurityFolderName));
            foreach (var file in new[]
            {
                AppConfig.ServyServiceUIExe, AppConfig.ServyServiceCLIExe, AppConfig.ServyRestarterExe, AppConfig.ServyHostExe,
                DllFile, AppConfig.ServyServiceUIExe + ".config", AppConfig.ServyServiceCLIExe + ".config", AppConfig.ServyRestarterExe + ".config", AppConfig.ServyHostExe + ".config",
                DbFile, KeyFile,
            })
            {
                File.WriteAllText(Path.Combine(_vault, file), "test");
            }
        }

        /// <summary>
        /// Gives a file the protected ACL an earlier hardening wrote: no inheritance, Full Control for Administrators and
        /// Local System, and <paramref name="rights"/> for the target account.
        /// </summary>
        private static void ProtectWithGrant(string file, FileSystemRights rights)
        {
            var info = new FileInfo(file);
            var acl = info.GetAccessControl(AccessControlSections.Access);
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(AdministratorsSid, FileSystemRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(TargetSid, rights, AccessControlType.Allow));
            info.SetAccessControl(acl);
        }

        /// <summary>
        /// Hands a file or folder to <paramref name="owner"/> and confirms the owner changed, so a test starts from an
        /// item that BUILTIN\Administrators does not own.
        /// </summary>
        private static void SetOwnerAndConfirm(string path, SecurityIdentifier owner)
        {
            if (Directory.Exists(path))
            {
                var info = new DirectoryInfo(path);
                var acl = info.GetAccessControl();
                acl.SetOwner(owner);
                info.SetAccessControl(acl);
                Assert.Equal(owner, info.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
            }
            else
            {
                var info = new FileInfo(path);
                var acl = info.GetAccessControl();
                acl.SetOwner(owner);
                info.SetAccessControl(acl);
                Assert.Equal(owner, info.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
            }
        }

        /// <summary>
        /// Adds or removes a Deny of List Folder for <c>BUILTIN\Administrators</c> on a folder, so that enumerating it
        /// throws <see cref="UnauthorizedAccessException"/> even in an elevated process.
        /// </summary>
        private static void SetListingDenied(string folder, bool denied)
        {
            var info = new DirectoryInfo(folder);
            var acl = info.GetAccessControl(AccessControlSections.Access);
            var deny = new FileSystemAccessRule(AdministratorsSid, FileSystemRights.ListDirectory, AccessControlType.Deny);
            if (denied)
                acl.AddAccessRule(deny);
            else
                acl.RemoveAccessRuleSpecific(deny);
            info.SetAccessControl(acl);
        }

        /// <summary>
        /// Grants an account Modify on the vault, inherited by everything below it, as an earlier hardening would.
        /// </summary>
        private void GrantInheritedModify(SecurityIdentifier sid)
        {
            var vault = new DirectoryInfo(_vault);
            var acl = vault.GetAccessControl(AccessControlSections.Access);
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            vault.SetAccessControl(acl);
        }

        /// <summary>
        /// Asserts the target's two entries on a writable folder: List and Create Files on the folder itself (never
        /// Delete on it), and the rights <see cref="ServyExePermissionsHardener.GetWritableFolderFileRights"/> names on
        /// the files created in it, for the target account or <paramref name="sid"/>. Both rules are bounded from above as
        /// well as from below: neither carries Change Permissions (WRITE_DAC) or Take Ownership, which would let the
        /// target rewrite the ACL it was just given (#7163).
        /// </summary>
        private static void AssertWritableFolder(string path, SecurityIdentifier sid = null)
        {
            // Arrange
            sid = sid ?? TargetSid;
            var rules = ExplicitRules(path, sid, AccessControlType.Allow);

            // Assert
            Assert.Equal(2, rules.Count);

            var self = Assert.Single(rules, r => r.InheritanceFlags == InheritanceFlags.None);
            Assert.True(Has((int)self.FileSystemRights, FileSystemRights.Read | FileSystemRights.CreateFiles));
            Assert.False(Has((int)self.FileSystemRights, FileSystemRights.Delete));
            Assert.False(Has((int)self.FileSystemRights, FileSystemRights.DeleteSubdirectoriesAndFiles));

            // WRITE_DAC on the folder would let the target grant itself Delete Subdirectories And Files and then remove
            // another service's log whatever that file's own ACL says, because FILE_DELETE_CHILD overrides the child's.
            Assert.False(Has((int)self.FileSystemRights, FileSystemRights.ChangePermissions), $"{path} is not re-ACLable by the target");
            Assert.False(Has((int)self.FileSystemRights, FileSystemRights.TakeOwnership), $"{path} is not re-ownable by the target");

            var files = Assert.Single(rules, r => r.InheritanceFlags == InheritanceFlags.ObjectInherit);
            Assert.Equal(PropagationFlags.InheritOnly, files.PropagationFlags);
            var expected = ServyExePermissionsHardener.GetWritableFolderFileRights();
            Assert.True(Has((int)files.FileSystemRights, expected));

            // The rule the files created in it inherit carries neither of those two rights either.
            Assert.False(Has((int)files.FileSystemRights, FileSystemRights.ChangePermissions), $"the files in {path} are not re-ACLable by the target");
            Assert.False(Has((int)files.FileSystemRights, FileSystemRights.TakeOwnership), $"the files in {path} are not re-ownable by the target");

            Assert.False(Has(AllowedRights(path, sid), FileSystemRights.Delete), $"{path} itself is not deletable");
        }

        /// <summary>
        /// The combined Allow rights a SID holds on a file or directory, explicit and inherited, that apply to it.
        /// </summary>
        private static int AllowedRights(string path, SecurityIdentifier sid)
        {
            FileSystemSecurity acl = Directory.Exists(path)
                ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Access);

            return acl.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(r => sid.Equals(r.IdentityReference) && r.AccessControlType == AccessControlType.Allow)
                .Where(r => (r.PropagationFlags & PropagationFlags.InheritOnly) == 0) // an inherit-only entry does not apply to the object itself
                .Aggregate(0, (rights, r) => rights | (int)r.FileSystemRights);
        }

        /// <summary>
        /// The explicit rules of one type a SID holds on a file or directory.
        /// </summary>
        private static List<FileSystemAccessRule> ExplicitRules(string path, SecurityIdentifier sid, AccessControlType type)
        {
            FileSystemSecurity acl = Directory.Exists(path)
                ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Access);

            return acl.GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(r => sid.Equals(r.IdentityReference) && r.AccessControlType == type)
                .ToList();
        }

        private static bool Has(int rights, FileSystemRights flag) => (rights & (int)flag) == (int)flag;

        private static string Sddl(string path) => Directory.Exists(path)
            ? new DirectoryInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.All)
            : new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.All);

        /// <summary>
        /// Runs a <c>cmd.exe</c> built-in (here <c>mklink</c>) and fails the test if it does not succeed.
        /// </summary>
        private static void RunCmd(string arguments)
        {
            var psi = new ProcessStartInfo(TestProcessStarter.CmdPath, "/c " + arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using (var process = Process.Start(psi))
            {
                var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, $"cmd /c {arguments} failed: {output}");
            }
        }

        /// <summary>
        /// Exposes the protected seams so they can be run against the real system.
        /// </summary>
        private sealed class SeamProbe : ServyExePermissionsHardener
        {
            public SeamProbe(string vaultDirectory) : base(vaultDirectory)
            {
            }

            public SecurityIdentifier Resolve(string account) => ResolveAccount(account);

            public bool? IsMember(SecurityIdentifier sid) => IsAdministratorsMember(sid);

            public int LinkCount(string path) => GetHardLinkCount(path);
        }

        #endregion

        #region Test Data

        /// <summary>
        /// Provides dynamic test data for administrative principals resolved against the local system.
        /// </summary>
        public class AdministrativePrincipalsData : TheoryData<string>
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AdministrativePrincipalsData"/> class and populates
            /// localized names for built-in administrative principals.
            /// </summary>
            public AdministrativePrincipalsData()
            {
                // Arrange & Act: Resolve localized account name for BUILTIN\Administrators
                var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                Add(adminSid.Translate(typeof(NTAccount)).Value);

                // Arrange & Act: Resolve localized account name for NT AUTHORITY\SYSTEM
                var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                Add(systemSid.Translate(typeof(NTAccount)).Value);
            }
        }

        /// <summary>
        /// Provides dynamic test data for well-known account resolution tests.
        /// </summary>
        public class WellKnownAccountData : TheoryData<string, WellKnownSidType>
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="WellKnownAccountData"/> class and populates
            /// localized well-known account names mapped to their respective <see cref="WellKnownSidType"/>.
            /// </summary>
            public WellKnownAccountData()
            {
                // Arrange & Act: Resolve localized account name for LocalService
                var localServiceSid = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
                Add(localServiceSid.Translate(typeof(NTAccount)).Value, WellKnownSidType.LocalServiceSid);

                // Arrange & Act: Resolve localized account name for NetworkService
                var networkServiceSid = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);
                Add(networkServiceSid.Translate(typeof(NTAccount)).Value, WellKnownSidType.NetworkServiceSid);

                // Arrange & Act: Resolve localized account name for BUILTIN\Administrators
                var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                Add(adminSid.Translate(typeof(NTAccount)).Value, WellKnownSidType.BuiltinAdministratorsSid);
            }
        }

        #endregion
    }
}
