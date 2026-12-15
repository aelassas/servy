using Servy.Core.Native;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;
using Xunit.Abstractions;

namespace Servy.Core.IntegrationTests.Native
{
    [Collection(CoreOsIntegrationCollection.Name)]
    public class NativeMethodsIntegrationTests : IDisposable
    {
        private readonly ITestOutputHelper _output;
        private readonly List<string> _tempFiles = new List<string>();

        public NativeMethodsIntegrationTests(ITestOutputHelper output)
        {
            _output = output;
        }

        public void Dispose()
        {
            foreach (var file in _tempFiles)
            {
                if (File.Exists(file))
                {
                    try { File.Delete(file); } catch { /* Clean fallback */ }
                }
            }
        }

        #region Constants Verification

        [Fact]
        public void Constants_ValueMatching_VerifyCorrectValues()
        {
            // Arrange, Act & Assert
            Assert.Equal(0x0004, NativeMethods.SERVICE_QUERY_STATUS);
            Assert.Equal(3, NativeMethods.SERVICE_DEMAND_START);
            Assert.Equal(0xFFFFFFFFu, NativeMethods.SERVICE_NO_CHANGE);
            Assert.Equal(1, NativeMethods.SERVICE_CONTROL_STOP);
            Assert.Equal(3, NativeMethods.SERVICE_CONFIG_DELAYED_AUTO_START_INFO);
            Assert.Equal(1, NativeMethods.SERVICE_CONFIG_DESCRIPTION);
            Assert.Equal(0x0004u, NativeMethods.SC_MANAGER_ENUMERATE_SERVICE);
            Assert.Equal(0x0001u, NativeMethods.SERVICE_QUERY_CONFIG);
            Assert.Equal(3, NativeMethods.LOGON32_LOGON_NETWORK);
            Assert.Equal(0, NativeMethods.LOGON32_PROVIDER_DEFAULT);
            Assert.Equal(5, NativeMethods.LOGON32_LOGON_SERVICE);
            Assert.Equal(0x00000002u, NativeMethods.TH32CS_SNAPPROCESS);
            Assert.Equal(new IntPtr(-1), NativeMethods.INVALID_HANDLE_VALUE);
            Assert.Equal(-1, NativeMethods.ATTACH_PARENT_PROCESS);
            Assert.Equal(65001u, NativeMethods.CP_UTF8);
            Assert.Equal(0x00000100, NativeMethods.SERVICE_ACCEPT_PRESHUTDOWN);
            Assert.Equal(0x00000004, NativeMethods.SERVICE_RUNNING);
            Assert.Equal(0x0000000F, NativeMethods.SERVICE_CONTROL_PRESHUTDOWN);
            Assert.Equal(0x00000003, NativeMethods.SERVICE_STOP_PENDING);
            Assert.Equal(0x00000001, NativeMethods.SERVICE_STOPPED);
            Assert.Equal(0x00000001, NativeMethods.SERVICE_ACCEPT_STOP);
            Assert.Equal(0x00000010, NativeMethods.SERVICE_WIN32_OWN_PROCESS);
            Assert.Equal(0x0u, NativeMethods.VOLUME_NAME_DOS);
            Assert.Equal(0x01u, NativeMethods.MOVEFILE_REPLACE_EXISTING);
            Assert.Equal(0x08u, NativeMethods.MOVEFILE_WRITE_THROUGH);
            Assert.Equal(0x0001u, NativeMethods.SC_MANAGER_CONNECT);
            Assert.Equal(0x0002u, NativeMethods.SC_MANAGER_CREATE_SERVICE);
            Assert.Equal(0x0002u, NativeMethods.SERVICE_CHANGE_CONFIG);
            Assert.Equal(0x0010u, NativeMethods.SERVICE_START);
            Assert.Equal(0x0020u, NativeMethods.SERVICE_STOP);
            Assert.Equal(0x00010000u, NativeMethods.SERVICE_DELETE);
            Assert.Equal(0x00000001u, NativeMethods.SERVICE_ERROR_NORMAL);
            Assert.Equal(7, NativeMethods.SERVICE_CONFIG_PRESHUTDOWN_INFO);

            // The LSA policy access mask that #586 narrowed from POLICY_ALL_ACCESS to minimum rights.
            // A wrong bit here surfaces as an ordinary "Access is denied", so nothing else would catch it.
            Assert.Equal(0x00000800u, NativeMethods.POLICY_ACCESS.POLICY_LOOKUP_NAMES);
            Assert.Equal(0x00000010u, NativeMethods.POLICY_ACCESS.POLICY_CREATE_ACCOUNT);

            // The service DACL grant opens its handle with WRITE_DAC and reads and writes only the DACL.
            // Both failures are logged and swallowed, so a wrong bit would surface only as a logged
            // "Access is denied" and every RestartService grant would stop working unnoticed.
            Assert.Equal(0x00040000u, NativeMethods.SERVICE_WRITE_DAC);
            Assert.Equal(0x00000004u, NativeMethods.DACL_SECURITY_INFORMATION);

            // ToScmStartType's start-type anchors.
            Assert.Equal(0x00000002, NativeMethods.SERVICE_AUTO_START);
            Assert.Equal(0x00000004, NativeMethods.SERVICE_DISABLED);

            // NetLocalGroupGetMembers and the SID_NAME_USE values the group-member walk keys on.
            Assert.Equal(-1, NativeMethods.MAX_PREFERRED_LENGTH);
            Assert.Equal(2, NativeMethods.SidTypeGroup);
            Assert.Equal(4, NativeMethods.SidTypeAlias);
            Assert.Equal(5, NativeMethods.SidTypeWellKnownGroup);

            // FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, which the verified-handle log delete passes
            // to SetFileInformationByHandle.
            Assert.Equal(4, NativeMethods.FileDispositionInfoClass);

            // QueryServiceStatusEx's only info level. A wrong value makes GetServiceProcessId return 0,
            // which reads as "the host service is not running".
            Assert.Equal(0, NativeMethods.SC_STATUS_PROCESS_INFO);

            // Restart Manager buffer sizes (RestartManager.h). The two name lengths size the inline
            // strings of RM_PROCESS_INFO, so a wrong value shifts every field after them.
            Assert.Equal(32, NativeMethods.CCH_RM_SESSION_KEY);
            Assert.Equal(255, NativeMethods.CCH_RM_MAX_APP_NAME);
            Assert.Equal(63, NativeMethods.CCH_RM_MAX_SVC_NAME);
        }

        // The Win32 error codes of Errors.cs, from winerror.h. Each one selects a branch on a native call's
        // last error, so a wrong digit changes behaviour while every test that never meets the code stays green
        // (#657 declared ERROR_INVALID_PARAMETER as 7 instead of 87). One row per code, so every wrong value
        // fails its own row.
        [Theory]
        [InlineData(5, Errors.ERROR_ACCESS_DENIED)]
        [InlineData(6, Errors.ERROR_INVALID_HANDLE)]
        [InlineData(17, Errors.ERROR_NOT_SAME_DEVICE)]
        [InlineData(24, Errors.ERROR_BAD_LENGTH)]
        [InlineData(31, Errors.ERROR_GEN_FAILURE)]
        [InlineData(87, Errors.ERROR_INVALID_PARAMETER)]
        [InlineData(122, Errors.ERROR_INSUFFICIENT_BUFFER)]
        [InlineData(229, Errors.ERROR_PIPE_LOCAL)]
        [InlineData(233, Errors.ERROR_PIPE_NOT_CONNECTED)]
        [InlineData(234, Errors.ERROR_MORE_DATA)]
        [InlineData(1056, Errors.ERROR_SERVICE_ALREADY_RUNNING)]
        [InlineData(1060, Errors.ERROR_SERVICE_DOES_NOT_EXIST)]
        [InlineData(1061, Errors.ERROR_SERVICE_CANNOT_ACCEPT_CTRL)]
        [InlineData(1062, Errors.ERROR_SERVICE_NOT_ACTIVE)]
        [InlineData(1072, Errors.ERROR_SERVICE_MARKED_FOR_DELETE)]
        [InlineData(1326, Errors.ERROR_LOGON_FAILURE)]
        [InlineData(1327, Errors.ERROR_ACCOUNT_RESTRICTION)]
        [InlineData(1385, Errors.ERROR_LOGON_TYPE_NOT_GRANTED)]
        public void Errors_ValueMatching_VerifyWinErrorValues(int expected, int actual)
        {
            // Arrange, Act & Assert
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ServiceControlAndStatusAccess_CombinesTheEightRightsServiceControllerNeeds()
        {
            // Arrange
            const uint expected = NativeMethods.SERVICE_QUERY_CONFIG
                                | (uint)NativeMethods.SERVICE_QUERY_STATUS
                                | NativeMethods.SERVICE_ENUMERATE_DEPENDENTS
                                | NativeMethods.SERVICE_START
                                | NativeMethods.SERVICE_STOP
                                | NativeMethods.SERVICE_PAUSE_CONTINUE
                                | NativeMethods.SERVICE_INTERROGATE
                                | NativeMethods.SERVICE_READ_CONTROL;

            // Act
            uint actual = NativeMethods.SERVICE_CONTROL_AND_STATUS_ACCESS;

            // Assert
            // The literal is spelled out so a dropped term in the composite fails here rather than
            // surfacing as an ordinary "Access is denied" from ServiceController.Stop().
            Assert.Equal(0x000200FDu, actual);
            Assert.Equal(expected, actual);
            Assert.Equal(0x0008u, NativeMethods.SERVICE_ENUMERATE_DEPENDENTS);
            Assert.Equal(0x0040u, NativeMethods.SERVICE_PAUSE_CONTINUE);
            Assert.Equal(0x0080u, NativeMethods.SERVICE_INTERROGATE);
        }

        #endregion

        #region Regression Test (Process Snapshot Name Validity)

        [Fact]
        public void ProcessSnapshots_CurrentProcess_ReturnsValidNonMojibakeName()
        {
            // Arrange & Act
            IntPtr hSnapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
            Assert.NotEqual(NativeMethods.INVALID_HANDLE_VALUE, hSnapshot);

            try
            {
                var pe32 = new NativeMethods.PROCESSENTRY32
                {
                    dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32>()
                };

                using (var currentProcess = Process.GetCurrentProcess())
                {
                    uint currentPid = (uint)currentProcess.Id;
                    bool foundCurrentProcess = false;
                    string expectedProcessName = Path.GetFileName(currentProcess.MainModule?.FileName ?? "testhost.exe");

                    if (NativeMethods.Process32First(hSnapshot, ref pe32))
                    {
                        do
                        {
                            if (pe32.th32ProcessID == currentPid)
                            {
                                foundCurrentProcess = true;
                                _output.WriteLine($"Found current process name: {pe32.szExeFile}");

                                // Assert
                                Assert.False(string.IsNullOrWhiteSpace(pe32.szExeFile));

                                // 1. Verify it has a clean executable extension
                                Assert.True(pe32.szExeFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
                                    $"The captured snapshot name '{pe32.szExeFile}' was corrupted into mojibake.");

                                // 2. Dynamically check against the actual host process name running this test frame
                                // This handles local test execution AND arbitrary CI test host wrappers flawlessly.
                                Assert.Contains(expectedProcessName, pe32.szExeFile, StringComparison.OrdinalIgnoreCase);
                                break;
                            }
                        } while (NativeMethods.Process32Next(hSnapshot, ref pe32));
                    }

                    Assert.True(foundCurrentProcess, "Process lookup snapshot tracking loop should isolate host runtime PID context.");
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hSnapshot);
            }
        }

        #endregion

        #region Process & System Utilities

        [Fact]
        public void GetTickCount64_Execution_ReturnsPositiveSystemUptime()
        {
            ulong tickCount = NativeMethods.GetTickCount64();
            Assert.True(tickCount > 0, "Uptime tick counter should be non-zero.");
        }

        [Fact]
        public void CommandLineToArgvW_ValidStringInput_ParsesArgumentsCorrectly()
        {
            // Arrange
            string cmdLine = "servy-service.exe -c \"C:\\Program Files\\Config.json\" --verbose";

            // Act
            IntPtr argArrayPointer = NativeMethods.CommandLineToArgvW(cmdLine, out int numArgs);

            // Assert & Marshalling Pipeline
            Assert.NotEqual(IntPtr.Zero, argArrayPointer);

            string[] items;
            try
            {
                Assert.Equal(4, numArgs);

                items = new string[numArgs];
                for (int i = 0; i < numArgs; i++)
                {
                    IntPtr itemPtr = Marshal.ReadIntPtr(argArrayPointer, i * IntPtr.Size);
                    items[i] = Marshal.PtrToStringUni(itemPtr);
                }
            }
            finally
            {
                // Guarantee the allocated Win32 memory block is released back to the OS pool
                if (argArrayPointer != IntPtr.Zero)
                {
                    NativeMethods.LocalFree(argArrayPointer);
                }
            }

            // Assert Parsed Property Content Symmetrically
            Assert.Equal("servy-service.exe", items[0]);
            Assert.Equal("-c", items[1]);
            Assert.Equal("C:\\Program Files\\Config.json", items[2]);
            Assert.Equal("--verbose", items[3]);
        }

        [Fact]
        public void OpenProcess_CurrentProcessId_ReturnsValidHandle()
        {
            // Arrange
            using (var currentProcess = Process.GetCurrentProcess())
            {
                // Act
                using (var handle = NativeMethods.OpenProcess(NativeMethods.ProcessAccess.QueryLimitedInformation, false, currentProcess.Id))
                {
                    // Assert
                    Assert.False(handle.IsInvalid);
                }
            }
        }

        [Fact]
        public void OpenProcess_InvalidProcessId_ReturnsInvalidHandle()
        {
            // Arrange & Act
            using (var handle = NativeMethods.OpenProcess(NativeMethods.ProcessAccess.QueryLimitedInformation, false, TestProcessIds.NeverValid))
            {
                // Assert
                Assert.True(handle.IsInvalid);
            }
        }

        #endregion

        #region File Tracking & Security Utilities

        [Fact]
        public void MoveFileEx_ValidPaths_ExecutesAtomicFileRelocation()
        {
            // Arrange
            string src = Path.GetTempFileName();
            string dst = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".moved");
            _tempFiles.Add(src);
            _tempFiles.Add(dst);

            File.WriteAllText(src, "Payload Data");

            // Act
            bool success = NativeMethods.MoveFileEx(src, dst, NativeMethods.MOVEFILE_REPLACE_EXISTING | NativeMethods.MOVEFILE_WRITE_THROUGH);

            // Assert
            Assert.True(success);
            Assert.False(File.Exists(src));
            Assert.True(File.Exists(dst));
        }

        [Fact]
        public void LogonUser_InvalidCredentials_ReturnsFalseAndCapturesWin32Error()
        {
            // Arrange & Act
            bool loggedOn = NativeMethods.LogonUser(
                "FakeAccountName",
                "FakeDomain",
                "WrongPassword",
                NativeMethods.LOGON32_LOGON_SERVICE,
                NativeMethods.LOGON32_PROVIDER_DEFAULT,
                out IntPtr token);
            int lastError = Marshal.GetLastWin32Error();   // must be read first

            // Assert
            Assert.False(loggedOn);
            Assert.Equal(IntPtr.Zero, token);
            Assert.Equal(Errors.ERROR_LOGON_FAILURE, lastError);
        }

        #endregion

        #region SCM & Service Control Management Verification

        [Fact]
        public void OpenSCManager_LocalMachineScope_ReturnsValidHandle()
        {
            // Arrange & Act
            using (var scmHandle = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT | NativeMethods.SC_MANAGER_ENUMERATE_SERVICE))
            {
                // Assert
                Assert.False(scmHandle.IsInvalid);
            }
        }

        [Fact]
        public void OpenService_NonExistentService_ReturnsInvalidHandleAndSetsLastError()
        {
            // Arrange & Act
            using (var scmHandle = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT))
            {
                SafeServiceHandle serviceHandle = null;
                try
                {
                    serviceHandle = NativeMethods.OpenService(scmHandle, "NonExistentService_Phantom_Verification", NativeMethods.SERVICE_QUERY_STATUS);
                    int lastError = Marshal.GetLastWin32Error();   // capture first

                    // Assert
                    Assert.True(serviceHandle.IsInvalid);
                    Assert.Equal(Errors.ERROR_SERVICE_DOES_NOT_EXIST, lastError);
                }
                finally
                {
                    serviceHandle?.Dispose();
                }
            }
        }

        [Fact]
        public void ServiceStructuralProperties_Marshaling_ChecksMemorySizes()
        {
            // Arrange & Act
            int sizeDescription = Marshal.SizeOf<NativeMethods.SERVICE_DESCRIPTION>();
            int sizeAutoStart = Marshal.SizeOf<NativeMethods.SERVICE_DELAYED_AUTO_START_INFO>();
            int sizePreshutdown = Marshal.SizeOf<NativeMethods.SERVICE_PRE_SHUTDOWN_INFO>();
            int sizeStatus = Marshal.SizeOf<NativeMethods.SERVICE_STATUS>();
            int sizeRmProcessInfo = Marshal.SizeOf<NativeMethods.RM_PROCESS_INFO>();
            int sizeStatusProcess = Marshal.SizeOf<NativeMethods.SERVICE_STATUS_PROCESS>();

            // Assert
            // WIN32 ABI MARSHALING: Pin exact structure byte lengths required by the OS kernel.

            // SERVICE_DESCRIPTION contains a single lpDescription pointer (4 bytes on x86, 8 bytes on x64)
            int expectedDescriptionSize = IntPtr.Size;
            Assert.Equal(expectedDescriptionSize, sizeDescription);

            // SERVICE_DELAYED_AUTO_START_INFO contains a single BOOL (System.Int32) -> 4 bytes
            const int ExpectedAutoStartSize = 4;
            Assert.Equal(ExpectedAutoStartSize, sizeAutoStart);

            // SERVICE_PRE_SHUTDOWN_INFO contains a single DWORD dwPreshutdownTimeout (System.UInt32) -> 4 bytes
            const int ExpectedPreshutdownSize = 4;
            Assert.Equal(ExpectedPreshutdownSize, sizePreshutdown);

            // SERVICE_STATUS contains 7 DWORD fields (7 * 4 bytes) -> 28 bytes total
            const int ExpectedStatusSize = 28;
            Assert.Equal(ExpectedStatusSize, sizeStatus);

            // RM_PROCESS_INFO: RM_UNIQUE_PROCESS (DWORD + FILETIME = 12) + WCHAR[256] (512) + WCHAR[64] (128)
            // + four 4-byte fields (16) -> 668 bytes.
            const int ExpectedRmProcessInfoSize = 668;
            Assert.Equal(ExpectedRmProcessInfoSize, sizeRmProcessInfo);

            // SERVICE_STATUS_PROCESS contains 9 DWORD fields (9 * 4 bytes) -> 36 bytes total
            const int ExpectedStatusProcessSize = 36;
            Assert.Equal(ExpectedStatusProcessSize, sizeStatusProcess);
        }

        [Fact]
        public void BufferReadStructs_Marshaling_PinSizesAndFieldOffsets()
        {
            // Arrange
            int ptr = IntPtr.Size;
            bool is64 = ptr == 8;

            // Act
            int sizeMember = Marshal.SizeOf<NativeMethods.LOCALGROUP_MEMBERS_INFO_1>();
            int sizeConfig = Marshal.SizeOf<NativeMethods.QUERY_SERVICE_CONFIG>();
            int sizeFileInfo = Marshal.SizeOf<NativeMethods.BY_HANDLE_FILE_INFORMATION>();

            int offMemberUsage = (int)Marshal.OffsetOf<NativeMethods.LOCALGROUP_MEMBERS_INFO_1>(nameof(NativeMethods.LOCALGROUP_MEMBERS_INFO_1.lgrmi1_sidusage));
            int offMemberName = (int)Marshal.OffsetOf<NativeMethods.LOCALGROUP_MEMBERS_INFO_1>(nameof(NativeMethods.LOCALGROUP_MEMBERS_INFO_1.lgrmi1_name));

            int offConfigBinaryPath = (int)Marshal.OffsetOf<NativeMethods.QUERY_SERVICE_CONFIG>(nameof(NativeMethods.QUERY_SERVICE_CONFIG.lpBinaryPathName));
            int offConfigDependencies = (int)Marshal.OffsetOf<NativeMethods.QUERY_SERVICE_CONFIG>(nameof(NativeMethods.QUERY_SERVICE_CONFIG.lpDependencies));
            int offConfigStartName = (int)Marshal.OffsetOf<NativeMethods.QUERY_SERVICE_CONFIG>(nameof(NativeMethods.QUERY_SERVICE_CONFIG.lpServiceStartName));

            int offFileVolume = (int)Marshal.OffsetOf<NativeMethods.BY_HANDLE_FILE_INFORMATION>(nameof(NativeMethods.BY_HANDLE_FILE_INFORMATION.VolumeSerialNumber));
            int offFileIndexHigh = (int)Marshal.OffsetOf<NativeMethods.BY_HANDLE_FILE_INFORMATION>(nameof(NativeMethods.BY_HANDLE_FILE_INFORMATION.FileIndexHigh));
            int offFileIndexLow = (int)Marshal.OffsetOf<NativeMethods.BY_HANDLE_FILE_INFORMATION>(nameof(NativeMethods.BY_HANDLE_FILE_INFORMATION.FileIndexLow));

            // Assert
            // LOCALGROUP_MEMBERS_INFO_1: PSID, SID_NAME_USE (padded to pointer size), LPWSTR -> 3 pointers.
            // The hardener walks the NetLocalGroupGetMembers buffer in strides of this size.
            Assert.Equal(3 * ptr, sizeMember);
            Assert.Equal(ptr, offMemberUsage);
            Assert.Equal(2 * ptr, offMemberName);

            // QUERY_SERVICE_CONFIGW: 3 DWORD, 2 pointers, DWORD, 3 pointers -> 36 bytes on x86, 64 on x64.
            Assert.Equal(is64 ? 64 : 36, sizeConfig);
            Assert.Equal(is64 ? 16 : 12, offConfigBinaryPath);
            Assert.Equal(is64 ? 40 : 24, offConfigDependencies);
            Assert.Equal(is64 ? 48 : 28, offConfigStartName);

            // BY_HANDLE_FILE_INFORMATION: DWORD + 3 FILETIME + 6 DWORD -> 52 bytes on every architecture.
            Assert.Equal(52, sizeFileInfo);
            Assert.Equal(28, offFileVolume);
            Assert.Equal(44, offFileIndexHigh);
            Assert.Equal(48, offFileIndexLow);
        }

        #endregion

        #region Console & Signal Interface Verification

        [Fact]
        public void SetConsoleCtrlHandler_NullCallbackReference_SucceedsValidly()
        {
            // Arrange & Act
            // With a null handler the flag is not add/remove: TRUE makes this process ignore CTRL+C and
            // FALSE restores normal CTRL+C processing, which is what the finally below puts back.
            bool success = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, true);
            try
            {
                // Assert
                Assert.True(success, "SetConsoleCtrlHandler(null, TRUE) - making this process ignore CTRL+C - should succeed.");
            }
            finally
            {
                NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, false); // restore process-global state regardless
            }
        }

        #endregion

        #region LSA & Security Token Policies

        [Fact]
        public void LsaPolicy_OpenAndClose_SucceedsOrReturnsAccessDenied()
        {
            // Arrange
            // Standard runner environments run on least-privilege tokens.
            // Opening LSA policies succeeds when elevated or fails with ERROR_ACCESS_DENIED when running unelevated.
            var objectAttributes = new NativeMethods.LSA_OBJECT_ATTRIBUTES
            {
                Length = Marshal.SizeOf<NativeMethods.LSA_OBJECT_ATTRIBUTES>()
            };

            // Act
            int ntStatus = NativeMethods.LsaOpenPolicy(
                IntPtr.Zero,
                ref objectAttributes,
                NativeMethods.POLICY_ACCESS.POLICY_LOOKUP_NAMES,
                out IntPtr policyHandle);

            // Assert
            if (ntStatus == 0) // STATUS_SUCCESS (Running elevated/admin)
            {
                Assert.NotEqual(IntPtr.Zero, policyHandle);
                NativeMethods.LsaClose(policyHandle);
            }
            else
            {
                int win32Error = NativeMethods.LsaNtStatusToWinError(ntStatus);

                // STATUS_ACCESS_DENIED -> ERROR_ACCESS_DENIED (5) is the only valid non-zero outcome for a
                // least-privilege token context. Any other Win32 error signals a P/Invoke or struct layout failure.
                Assert.Equal(Errors.ERROR_ACCESS_DENIED, win32Error);
            }
        }

        [Fact]
        public void LsaFreeMemory_NullPointerPassed_ExecutesSafelyWithoutCrashing()
        {
            // Arrange, Act & Assert
            int result = NativeMethods.LsaFreeMemory(IntPtr.Zero);

            // LsaFreeMemory returns status codes; verifying zero-pointers are swallowed without memory segmentation faults.
            // STATUS_SUCCESS, matching the exact-zero NTSTATUS checks elsewhere in this file: >= 0 would also
            // accept the informational 0x4xxxxxxx range, which is not "swallowed without a fault".
            Assert.Equal(0, result);
        }

        #endregion
    }
}
