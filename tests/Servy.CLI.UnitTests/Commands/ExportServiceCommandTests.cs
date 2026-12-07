using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Security;
using Servy.Core.Validation;
using Servy.Testing;
using System;
using System.IO;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.CLI.UnitTests.Commands
{
    [Collection(ElevationTestCollection.Name)]
    public class ExportServiceCommandTests : TempDirectoryTestBase
    {
        private readonly Mock<IServiceRepository> _serviceRepoMock;
        private readonly ExportServiceCommand _command;

        public ExportServiceCommandTests()
        {
            // ExportServiceCommand has run the elevation pre-flight since #5152, so take the
            // test seam explicitly instead of relying on an elevated host or on a sibling
            // class having left the process-global flag set.
            BaseCommand.BypassElevationCheck = true;

            _serviceRepoMock = new Mock<IServiceRepository>();
            _command = new ExportServiceCommand(_serviceRepoMock.Object);
        }

        public override void Dispose()
        {
            BaseCommand.BypassElevationCheck = false;

            base.Dispose();
        }

        #region Constructor Tests

        [Fact]
        public void Constructor_ShouldThrowArgumentNullException_WhenRepositoryIsNull()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => new ExportServiceCommand(null));
        }

        #endregion

        #region Execute Method Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public async Task Execute_ShouldFail_WhenServiceNameIsNullOrWhiteSpace(string name)
        {
            // Arrange
            var opts = new ExportServiceOptions { ServiceName = name, ConfigFileType = "xml", Path = "file.xml" };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Core.Resources.Strings.Msg_ServiceNameRequired, result.Message);
        }

        [Fact]
        public async Task Execute_ShouldFail_WhenConfigFileTypeIsInvalid()
        {
            // Arrange
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "invalid", Path = "file.xml" };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_UnsupportedFileType, "invalid"), result.Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public async Task Execute_ShouldFail_WhenPathIsNullOrWhiteSpace(string path)
        {
            // Arrange
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "xml", Path = path };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Strings.Msg_PathRequired, result.Message);
        }

        [Fact]
        public async Task Execute_ShouldFail_WhenServiceNotFound()
        {
            // Arrange
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync((ServiceDto)null);
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "xml", Path = Path.Combine(TempDirectory, "out.xml") };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(Core.Resources.Strings.Msg_ServiceNotFound, result.Message);
        }

        [Fact]
        public async Task Execute_ShouldExportXml_WhenConfigTypeIsXml()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            var filePath = Path.Combine(TempDirectory, "out.xml");
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = "TestService" });
            _serviceRepoMock.Setup(r => r.ExportXmlAsync("svc", It.IsAny<CancellationToken>())).ReturnsAsync("<xml>data</xml>");

            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "xml", Path = filePath };

            // Act
            var result = await _command.ExecuteAsync(opts, cts.Token);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ExportSuccess, "XML", opts.Path), result.Message);
            Assert.True(File.Exists(filePath));
            Assert.Equal("<xml>data</xml>", File.ReadAllText(filePath));

            // The existence check must not decrypt secrets it never reads (#5267)
            _serviceRepoMock.Verify(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>()), Times.Once);
            _serviceRepoMock.Verify(r => r.GetByNameAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Never);

            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            var token = cts.Token;
            _serviceRepoMock.Verify(r => r.GetByNameAsync("svc", false, token), Times.Once);
            _serviceRepoMock.Verify(r => r.ExportXmlAsync("svc", token), Times.Once);

            cts.Dispose();
        }

        [Fact]
        public async Task Execute_ShouldExportJson_WhenConfigTypeIsJson()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            var filePath = Path.Combine(TempDirectory, "out.json");
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = "TestService" });
            _serviceRepoMock.Setup(r => r.ExportJsonAsync("svc", It.IsAny<CancellationToken>())).ReturnsAsync("{\"name\":\"svc\"}");

            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "json", Path = filePath };

            // Act
            var result = await _command.ExecuteAsync(opts, cts.Token);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(string.Format(Strings.Msg_ExportSuccess, "JSON", opts.Path), result.Message);
            Assert.True(File.Exists(filePath));
            Assert.Equal("{\"name\":\"svc\"}", File.ReadAllText(filePath));

            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            _serviceRepoMock.Verify(r => r.ExportJsonAsync("svc", cts.Token), Times.Once);

            cts.Dispose();
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task Execute_ShouldFailWithTheReason_WhenTheStoredRowDoesNotDecrypt(string format)
        {
            // Arrange: the repository refuses to export a row whose sensitive fields no longer decrypt
            var filePath = Path.Combine(TempDirectory, "out." + format);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = "svc" });
            _serviceRepoMock.Setup(r => r.ExportXmlAsync("svc", It.IsAny<CancellationToken>())).ThrowsAsync(new ServiceDecryptionFailedException("svc", null));
            _serviceRepoMock.Setup(r => r.ExportJsonAsync("svc", It.IsAny<CancellationToken>())).ThrowsAsync(new ServiceDecryptionFailedException("svc", null));
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = format, Path = filePath };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ExportDecryptionFailed, "svc"), result.Message);
            Assert.False(File.Exists(filePath));
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task Execute_ShouldFailNamingTheLegacyEncryption_WhenTheStoredRowIsRefusedByTheLegacyPolicy(string format)
        {
            // Arrange: the repository refuses to export a row whose sensitive field still uses the pre-v2 encryption (#7816)
            var filePath = Path.Combine(TempDirectory, "out." + format);
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = "svc" });
            _serviceRepoMock.Setup(r => r.ExportXmlAsync("svc", It.IsAny<CancellationToken>())).ThrowsAsync(ServiceDecryptionFailedException.ForLegacyEncryption("svc", null, null));
            _serviceRepoMock.Setup(r => r.ExportJsonAsync("svc", It.IsAny<CancellationToken>())).ThrowsAsync(ServiceDecryptionFailedException.ForLegacyEncryption("svc", null, null));
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = format, Path = filePath };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert: the policy refusal is reported as such, not as a key file to restore
            Assert.False(result.IsSuccess);
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_ExportLegacyEncryptionBlocked, "svc"), result.Message);
            Assert.False(File.Exists(filePath));
        }

        [Theory]
        [InlineData("xml")]
        [InlineData("json")]
        public async Task Execute_ShouldFailAndKeepTheExistingFile_WhenTheRepositoryReturnsNoContent(string format)
        {
            // Arrange: the row passed the existence check but the export returns nothing (deleted in between), and a
            // previous export already sits at the target path
            var filePath = Path.Combine(TempDirectory, "out." + format);
            File.WriteAllText(filePath, "previous export");
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ReturnsAsync(new ServiceDto { Name = "svc" });
            _serviceRepoMock.Setup(r => r.ExportXmlAsync("svc", It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);
            _serviceRepoMock.Setup(r => r.ExportJsonAsync("svc", It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = format, Path = filePath };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert: no success is reported and the previous export is not truncated
            Assert.False(result.IsSuccess);
            Assert.Equal(Core.Resources.Strings.Msg_ServiceNotFound, result.Message);
            Assert.Equal("previous export", File.ReadAllText(filePath));
        }

        [Fact]
        public async Task Execute_ShouldHandleException()
        {
            // Arrange
            _serviceRepoMock.Setup(r => r.GetByNameAsync("svc", false, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
            var opts = new ExportServiceOptions { ServiceName = "svc", ConfigFileType = "xml", Path = Path.Combine(TempDirectory, "out.xml") };

            // Act
            var result = await _command.ExecuteAsync(opts, CancellationToken.None);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(
                string.Format(Strings.Msg_CommandFailedTemplate, string.Format(Strings.Msg_ExportServiceAction, "svc"), "boom")
                    + Environment.NewLine
                    + string.Format(Strings.Msg_SuggestionTemplate, Strings.Msg_ExportServiceSuggestion),
                result.Message);
        }

        #endregion

        #region SaveFile Validation Invariant Checks

        [Fact]
        public void SaveFile_ShouldCreateDirectoryIfNotExists()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "subdir", "file.xml");
            var content = "hello";

            // Act
            InvokeSaveFile(filePath, content);

            // Assert
            Assert.True(File.Exists(filePath));
            Assert.Equal(content, File.ReadAllText(filePath));
        }

        [Fact]
        public void SaveFile_ShouldThrowArgumentException_WhenValidationFailsWithStandardError()
        {
            // Arrange
            // Providing an invalid extension ("txt") routes to PathSecurityGuard's extension filter,
            // producing an error payload that does not contain "Access Denied" or "Security Alert".
            var filePath = Path.Combine(TempDirectory, "denied_extension.txt");

            // Act & Assert
            // TestReflection rethrows the inner exception, so the guard's ArgumentException surfaces directly
            var ex = Assert.Throws<ArgumentException>(() => InvokeSaveFile(filePath, "data"));
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_SecurityInvalidFileType, ".txt"), ex.Message);
        }

        [Fact]
        public void SaveFile_ShouldThrowSecurityException_WhenValidationResultTriggersSecurityAlert()
        {
            // Arrange
            // Forcing a path sequence targeting a structural Windows system environment folder
            // triggers an internal "Security Alert" rule inside PathSecurityGuard, hitting the SecurityException branch.
            string protectedDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var filePath = Path.Combine(protectedDir, "malicious_export.json");

            // Act & Assert
            var ex = Assert.Throws<SecurityException>(() => InvokeSaveFile(filePath, "data"));
            Assert.Equal(string.Format(Core.Resources.Strings.Msg_SecurityProtectedDirectoryExport, protectedDir), ex.Message);
        }

        #endregion

        #region SaveFile I/O Error Catch Boundary Checks

        [Fact]
        public void SaveFile_ShouldThrowSecurityException_WhenFileStreamWriteFailsFromExternalLock()
        {
            // Arrange
            var filePath = Path.Combine(TempDirectory, "locked_out.json");
            File.WriteAllText(filePath, "original contents");

            // Hold the file open with FileShare.None so PathSecurityGuard cannot open it for validation:
            // SaveFile invokes PathSecurityGuard, which opens the file with FileMode.OpenOrCreate and
            // FileAccess.ReadWrite and therefore throws a SecurityException while the lock is held.
            using (var lockStream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // Act & Assert
                var ex = Assert.Throws<SecurityException>(() => InvokeSaveFile(filePath, "new config payload"));

                // The guard's message identifies the failed file-handle validation
                var template = Core.Resources.Strings.Msg_SecurityHandleValidationFailed;
                Assert.StartsWith(template.Substring(0, template.IndexOf("{0}", StringComparison.Ordinal)), ex.Message);
            }
        }

        #endregion

        #region Transactional Rollback & Directory Integrity Tests

        [Fact]
        public void SaveFile_ShouldCreateDeepDirectoryTree_WhenPathIsValid()
        {
            // Arrange
            var deepSubDir = Path.Combine(TempDirectory, "level1", "level2", "level3");
            var filePath = Path.Combine(deepSubDir, "service_export.json");
            var content = "{ \"Name\": \"TestServiceConfig\" }";

            // Act
            InvokeSaveFile(filePath, content);

            // Assert
            Assert.True(Directory.Exists(deepSubDir), "The parent directory chain should be created.");
            Assert.True(File.Exists(filePath), "The output file should be created.");
            Assert.Equal(content, File.ReadAllText(filePath));
        }

        [Fact]
        public void SaveFile_ValidationFailsOnInvalidExtension_RollsBackCreatedDirectoriesCleanly()
        {
            // Arrange
            var deepSubDir = Path.Combine(TempDirectory, "orphaned_tree", "nested_level");
            var filePath = Path.Combine(deepSubDir, "illegal_device_target.txt");
            var content = "[Stale Config Payload Data]";

            // Act & Assert
            var actualEx = Assert.Throws<ArgumentException>(() => InvokeSaveFile(filePath, content));

            Assert.Contains(".txt", actualEx.Message);

            // Directory cleanup assertions
            Assert.False(File.Exists(filePath), "The output file should not have been created.");
            Assert.False(Directory.Exists(deepSubDir), "The nested parent folder should be removed on failure.");
            Assert.False(Directory.Exists(Path.Combine(TempDirectory, "orphaned_tree")), "The entire newly created parent path root should be removed if empty.");
        }

        [Fact]
        public void SaveFile_ValidationFailsOnReservedDeviceName_RollsBackCreatedDirectoriesCleanly()
        {
            // Arrange
            var deepSubDir = Path.Combine(TempDirectory, "dos_device_tree");
            var filePath = Path.Combine(deepSubDir, "CON.json");
            var content = "{ }";

            // Act & Assert
            // On .NET Framework 4.8, reserved device names in Path.Combine can resolve as UNC/device paths (\\.\CON),
            // triggering UNC security checks (SecurityException), whereas .NET Core throws ArgumentException for CON.
            var ex = Assert.ThrowsAny<Exception>(() => InvokeSaveFile(filePath, content));
            Assert.True(ex is ArgumentException || ex is SecurityException, $"Unexpected exception type: {ex.GetType()}");

            // Nothing SaveFile created may remain on disk
            Assert.False(File.Exists(filePath));
            Assert.False(Directory.Exists(deepSubDir), "The directory created before validation failed must be removed.");
        }

        [Fact]
        public void SaveFile_ValidationFailsOnDisallowedExtension_LeavesPreExistingRootUntouched()
        {
            // Arrange
            // The path is entirely inside the test's own sandbox, so no protected system folder is
            // involved: what rejects it is the allowed-extension filter (.json/.xml only), which runs
            // in the ValidatePathOnly pre-flight BEFORE any directory is created. The property under
            // test is therefore that a rejected save adds nothing next to a pre-existing root and
            // leaves that root alone.
            var preExistingRoot = Path.Combine(TempDirectory, "stable_corporate_root");
            Directory.CreateDirectory(preExistingRoot);

            var generatedSubDir = Path.Combine(preExistingRoot, "dynamic_session_branch");
            var filePath = Path.Combine(generatedSubDir, "malformed_file.log");

            // Act & Assert
            var actualEx = Assert.Throws<ArgumentException>(() => InvokeSaveFile(filePath, "content"));

            // Assert: pin WHICH guard fired, so a future change that starts rejecting this path for a
            // different reason (or stops rejecting it) fails here instead of passing silently.
            Assert.Contains(".log", actualEx.Message);

            Assert.False(Directory.Exists(generatedSubDir), "No directory should be left behind next to the pre-existing root when the save is rejected.");
            Assert.True(Directory.Exists(preExistingRoot), "The pre-existing folder root must remain untouched by a rejected save.");
        }

        [Fact]
        public void SaveFile_PostDirectoryCreationValidationFailure_RollsBackCreatedDirectories()
        {
            // Arrange
            var deepSubDir = Path.Combine(TempDirectory, "rollback_test_tree", "nested");
            var filePath = Path.Combine(deepSubDir, "valid_file.json");

            // Use test seam to allow pre-flight, create directory chain, and then fail handle validation
            _command.PathValidator = (userPath, mode, access, share) =>
            {
                var failureResult = PathSecurityResult.Fail(
                    PathSecurityFailureKind.InvalidArgument,
                    "Simulated handle-level validation error");
                return new ExportServiceCommand.PathSecurityResultWithStream(failureResult, null);
            };

            // Act & Assert
            var ex = Assert.Throws<ArgumentException>(() => InvokeSaveFile(filePath, "data"));
            Assert.Contains("Simulated handle-level validation error", ex.Message);

            Assert.False(Directory.Exists(deepSubDir), "The directory chain created prior to handle validation failure should be rolled back.");
            Assert.False(Directory.Exists(Path.Combine(TempDirectory, "rollback_test_tree")), "The entire orphaned root folder created during execution should be deleted.");
        }

        [Fact]
        public void SaveFile_DirectoryCreationFails_WrapsTheFailureInIOException()
        {
            // Arrange
            // Block the directory chain by pre-creating a FILE at the exact path the chain has to
            // create as a directory, so Directory.CreateDirectory itself throws. The sibling rollback
            // tests all let the chain succeed and fail a later PathSecurityGuard/PathValidator check,
            // so none of them reaches the catch around the creation call.
            var blockerPath = Path.Combine(TempDirectory, "blocker");
            File.WriteAllText(blockerPath, "not a directory");
            var filePath = Path.Combine(blockerPath, "nested", "file.xml");

            // Act & Assert
            var ex = Assert.Throws<IOException>(() => InvokeSaveFile(filePath, "data"));

            Assert.Contains("Failed to create directory structure chain", ex.Message);
            Assert.Contains(Path.GetFullPath(blockerPath), ex.Message);

            // The catch's whole job is to wrap, so the original filesystem failure must survive.
            Assert.NotNull(ex.InnerException);
        }

        [Fact]
        public void SaveFile_WriteFails_RollsBackDirectoriesCreatedDuringThisCall()
        {
            // Arrange
            var deepSubDir = Path.Combine(TempDirectory, "write_fail_tree", "nested");
            var filePath = Path.Combine(deepSubDir, "file.json");

            // Let the directory chain be created and the handle validation SUCCEED, but hand back a
            // read-only stream, so the StreamWriter construction throws and "committed" stays false.
            // That reaches the outer finally's rollback - the second RollbackCreatedDirectories call
            // site, which the sibling post-validation-failure test does not exercise.
            _command.PathValidator = (userPath, mode, access, share) =>
            {
                var resolvedPath = Path.GetFullPath(userPath);
                var readOnlyStream = new FileStream(resolvedPath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
                return new ExportServiceCommand.PathSecurityResultWithStream(PathSecurityResult.Success(resolvedPath), readOnlyStream);
            };

            // Act & Assert
            // StreamWriter rejects a non-writable stream with ArgumentException, which the write catch
            // filter (IOException / UnauthorizedAccessException) deliberately does not swallow.
            Assert.Throws<ArgumentException>(() => InvokeSaveFile(filePath, "data"));

            Assert.False(Directory.Exists(deepSubDir), "The directory chain created before the write failure should be rolled back.");
            Assert.False(Directory.Exists(Path.Combine(TempDirectory, "write_fail_tree")), "The orphaned root created during execution should be removed too.");
        }

        [Fact]
        public void SaveFile_WriteThrowsIOException_WrapsFailureAndPropagates()
        {
            // Arrange
            // The sibling rollback test above fails the StreamWriter CONSTRUCTOR (ArgumentException),
            // which the write catch filter deliberately does not match. Hand back a genuinely
            // writable handle whose first flush fails instead, so the failure lands inside the try
            // block and reaches the IOException arm of the filter.
            var filePath = Path.Combine(TempDirectory, "throwing_write.json");
            _command.PathValidator = (userPath, mode, access, share) =>
            {
                var resolvedPath = Path.GetFullPath(userPath);
                var throwingStream = new ThrowingFlushFileStream(resolvedPath);
                return new ExportServiceCommand.PathSecurityResultWithStream(PathSecurityResult.Success(resolvedPath), throwingStream);
            };

            // Act
            var ex = Assert.Throws<IOException>(() => InvokeSaveFile(filePath, "data"));

            // Assert - the write failure is wrapped with the target path rather than surfacing raw,
            // and the original IO error is preserved as the inner exception.
            Assert.Contains("Failed to write export file", ex.Message);
            Assert.Contains(Path.GetFullPath(filePath), ex.Message);
            var inner = Assert.IsType<IOException>(ex.InnerException);
            Assert.Equal("Simulated disk failure", inner.Message);
        }

        [Fact]
        public void SaveFile_WriteFailsOverAPreExistingFile_KeepsTheFile()
        {
            // Arrange
            // The two sibling failure tests above both target a path that did not exist, so
            // createdByUs is true and the finally deleting the file is the expected outcome. This
            // one pre-creates the target, which is the input the #2039 guard exists for.
            var filePath = Path.Combine(TempDirectory, "existing_export.json");
            File.WriteAllText(filePath, "original contents");
            _command.PathValidator = (userPath, mode, access, share) =>
            {
                var resolvedPath = Path.GetFullPath(userPath);
                var throwingStream = new ThrowingFlushFileStream(resolvedPath);
                return new ExportServiceCommand.PathSecurityResultWithStream(PathSecurityResult.Success(resolvedPath), throwingStream);
            };

            // Act
            Assert.Throws<IOException>(() => InvokeSaveFile(filePath, "data"));

            // Assert
            // The file existed before the call, so the failed write must not delete it (#2039).
            // What it now CONTAINS is a separate question: the stream is opened OpenOrCreate and the
            // failing flush is the StreamWriter's, before SetLength runs, so the new bytes overwrite
            // the head of the old content without truncating it. Only existence is asserted here.
            Assert.True(File.Exists(filePath), "A failed export must not delete a file that existed before the call.");
        }

        /// <summary>
        /// A real, writable file stream whose first flush fails, standing in for a write-time IO
        /// failure (disk full, sharing violation) without needing one to occur. <c>FileStream.Flush()</c>
        /// routes through this override, so in <c>SaveFile</c> the flush that fails is the
        /// <c>StreamWriter</c>'s, ahead of the <c>SetLength</c> and <c>Flush(true)</c> calls.
        /// Subsequent flushes succeed so the stream still disposes cleanly during unwinding.
        /// </summary>
        private sealed class ThrowingFlushFileStream : FileStream
        {
            private bool _thrown;

            public ThrowingFlushFileStream(string path)
                : base(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
            {
            }

            public override void Flush(bool flushToDisk)
            {
                if (!_thrown)
                {
                    _thrown = true;
                    throw new IOException("Simulated disk failure");
                }

                base.Flush(flushToDisk);
            }
        }

        #endregion

        #region Reflection Helper Definition

        /// <summary>
        /// Invokes the private SaveFile(path, content) via TestReflection, which rethrows the inner exception.
        /// </summary>
        private void InvokeSaveFile(string path, string content)
        {
            TestReflection.InvokeNonPublic(_command, "SaveFile", path, content);
        }

        #endregion
    }
}
