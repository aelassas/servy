using Servy.Core.Config;
using Servy.Core.Native;
using Servy.Core.Resources;
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Principal;
using Xunit;

namespace Servy.Core.UnitTests.Native
{
    public class NativeMethodsHelpersTests : IDisposable
    {
        private readonly string _testDir;

        public NativeMethodsHelpersTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "ServyNativeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_testDir))
            {
                try
                {
                    Directory.Delete(_testDir, true);
                }
                catch
                {
                    // Best effort cleanup
                }
            }
        }

        #region ValidateCredentials Tests

        /// <summary>
        /// Formats the English (neutral) text of a Servy.Core resource, which is what ValidateCredentials
        /// stores under <see cref="NativeMethodsHelpers.LogMessageDataKey"/> for the log.
        /// </summary>
        /// <param name="resourceName">The name of the resource.</param>
        /// <param name="args">The values formatted into the resource, if any.</param>
        /// <returns>The English text.</returns>
        private static string English(string resourceName, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, Strings.ResourceManager.GetString(resourceName, CultureInfo.InvariantCulture), args);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void ValidateCredentials_EmptyUsername_ThrowsArgumentException(string invalidUsername)
        {
            // Arrange
            // The dialog shows ex.Message, so it must be the localized text alone, with no English parameter-name suffix.
            var expected = Strings.Msg_CredentialUsernameEmpty;

            // Act
            var ex = Assert.Throws<ArgumentException>(
                () => NativeMethodsHelpers.ValidateCredentials(invalidUsername, null));

            // Assert
            Assert.Equal(expected, ex.Message);
            Assert.Equal(English(nameof(Strings.Msg_CredentialUsernameEmpty)), ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Theory]
        [InlineData("Everyone")]
        [InlineData("Anonymous Logon")]
        [InlineData("NT AUTHORITY\\Interactive")]
        // Account names are case-insensitive on Windows
        [InlineData("everyone")]
        [InlineData("nt authority\\INTERACTIVE")]
        // Padding is trimmed before the lookup
        [InlineData("  Everyone  ")]
        // BUILTIN groups, qualified and bare (#6122)
        [InlineData("BUILTIN\\Administrators")]
        [InlineData("builtin\\users")]
        [InlineData("Guests")]
        [InlineData("BUILTIN\\Backup Operators")]
        public void ValidateCredentials_ForbiddenGroup_ThrowsArgumentException(string forbiddenGroup)
        {
            // Arrange
            var identity = forbiddenGroup.Trim();

            // Act
            var ex = Assert.Throws<ArgumentException>(() => NativeMethodsHelpers.ValidateCredentials(forbiddenGroup, null));

            // Assert
            Assert.Equal(string.Format(Strings.Msg_CredentialGroupIdentity, identity), ex.Message);
            Assert.Equal(English(nameof(Strings.Msg_CredentialGroupIdentity), identity), ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Theory]
        [InlineData("LocalSystem")]
        [InlineData("NT AUTHORITY\\NetworkService")]
        [InlineData(".\\LocalService")]
        [InlineData("NT SERVICE\\MyCustomService")]
        [InlineData("IIS APPPOOL\\DefaultAppPool")]
        public void ValidateCredentials_BuiltInAccount_WithPassword_ThrowsArgumentException(string builtInAccount)
        {
            // Arrange, Act
            var ex = Assert.Throws<ArgumentException>(() => NativeMethodsHelpers.ValidateCredentials(builtInAccount, "SomePassword"));

            // Assert
            Assert.Equal(string.Format(Strings.Msg_CredentialPasswordForBuiltInAccount, builtInAccount), ex.Message);
            Assert.Equal(English(nameof(Strings.Msg_CredentialPasswordForBuiltInAccount), builtInAccount), ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Theory]
        [InlineData("LocalSystem")]
        [InlineData("NT AUTHORITY\\NetworkService")]
        [InlineData(".\\LocalService")]
        [InlineData("NT SERVICE\\MyCustomService")]
        [InlineData("IIS APPPOOL\\DefaultAppPool")]
        public void ValidateCredentials_BuiltInOrVirtualAccount_WithoutPassword_Succeeds(string account)
        {
            // Arrange, Act & Assert - Should not throw
            var ex = Record.Exception(() => NativeMethodsHelpers.ValidateCredentials(account, null));
            Assert.Null(ex);
        }

        [Theory]
        [InlineData("JustAUser")]
        [InlineData("DOMAIN\\")]
        [InlineData(".\\")]
        // The two rows below pass the format regex and are rejected by the later
        // whitespace-after-trim guard: the account half is blank once the trailing '$' is stripped.
        [InlineData("DOMAIN\\ $")]
        [InlineData(".\\   $")]
        public void ValidateCredentials_InvalidFormat_ThrowsArgumentException(string badFormat)
        {
            // Arrange, Act
            var ex = Assert.Throws<ArgumentException>(() => NativeMethodsHelpers.ValidateCredentials(badFormat, null));

            // Assert
            Assert.Equal(Strings.Msg_CredentialInvalidUsernameFormat, ex.Message);
            Assert.Equal(English(nameof(Strings.Msg_CredentialInvalidUsernameFormat)), ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public void ValidateCredentials_UnmappedAccount_ThrowsSecurityException()
        {
            // Arrange
            string fakeUser = $".\\FakeUser_{Guid.NewGuid():N}";

            // Act
            var ex = Assert.Throws<SecurityException>(() => NativeMethodsHelpers.ValidateCredentials(fakeUser, null));

            // Assert
            Assert.Equal(string.Format(Strings.Msg_CredentialAccountNotResolved, fakeUser), ex.Message);
            Assert.Equal(English(nameof(Strings.Msg_CredentialAccountNotResolved), fakeUser), ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public void ValidateCredentials_ValidLocalAccount_BadPassword_ThrowsException()
        {
            // Arrange
            string currentUser = $".\\{Environment.UserName}";

            // The bad-password path is only reachable when the name resolves as a local account.
            // On domain-joined hosts or under a service identity, ValidateCredentials fails earlier
            // (SecurityException at translation, ArgumentException at built-in/group guards) and
            // LogonUser is never reached.
            bool resolvable;
            try
            {
                var ntAccount = new NTAccount(Environment.MachineName, Environment.UserName);
                _ = ntAccount.Translate(typeof(SecurityIdentifier));
                resolvable = true;
            }
            catch (IdentityNotMappedException)
            {
                resolvable = false;
            }

            if (!resolvable) return; // Skip - Current identity does not resolve as a local account; LogonUser is unreachable here.

            string badPassword = Guid.NewGuid().ToString(); // Guaranteed to be wrong

            // Act & Assert
            var exception = Assert.ThrowsAny<Exception>(() => NativeMethodsHelpers.ValidateCredentials(currentUser, badPassword));

            Assert.True(
                exception is UnauthorizedAccessException || exception is Win32Exception,
                $"Expected a logon failure exception from LogonUser, but received {exception.GetType().Name}: {exception.Message}");
        }

        #endregion

        #region AtomicSecureMove Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void AtomicSecureMove_NullOrEmptySource_ThrowsArgumentException(string source)
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentException>("source", () => NativeMethodsHelpers.AtomicSecureMove(source, "dest.txt"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void AtomicSecureMove_NullOrEmptyDestination_ThrowsArgumentException(string destination)
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentException>("destination", () => NativeMethodsHelpers.AtomicSecureMove("src.txt", destination));
        }

        [Fact]
        public void AtomicSecureMove_SourceDoesNotExist_ThrowsWin32Exception()
        {
            // Arrange
            string src = Path.Combine(_testDir, "doesnotexist.txt");
            string dest = Path.Combine(_testDir, "dest.txt");

            // Act & Assert
            var ex = Assert.Throws<Win32Exception>(() => NativeMethodsHelpers.AtomicSecureMove(src, dest));
            Assert.Contains("Failed to atomically replace", ex.Message);
        }

        [Fact]
        public void AtomicSecureMove_ValidFiles_Succeeds()
        {
            // Arrange
            string src = Path.Combine(_testDir, "src.txt");
            string dest = Path.Combine(_testDir, "dest.txt");
            File.WriteAllText(src, "Hello World");

            // Act
            NativeMethodsHelpers.AtomicSecureMove(src, dest);

            // Assert
            Assert.False(File.Exists(src));
            Assert.True(File.Exists(dest));
            Assert.Equal("Hello World", File.ReadAllText(dest));
        }

        [Fact]
        public void AtomicSecureMove_DestinationExists_ReplacesAtomically()
        {
            // Arrange
            string src = Path.Combine(_testDir, "src.txt");
            string dest = Path.Combine(_testDir, "dest.txt");
            File.WriteAllText(src, "New Content");
            File.WriteAllText(dest, "Old Content");   // destination already exists

            // Act
            NativeMethodsHelpers.AtomicSecureMove(src, dest);

            // Assert
            Assert.False(File.Exists(src));
            Assert.True(File.Exists(dest));
            Assert.Equal("New Content", File.ReadAllText(dest));
        }

        #endregion

        #region GetFileIdentity Tests

        [Fact]
        public void GetFileIdentity_EmptyFile_ReturnsEmptyPrefixDigest()
        {
            // Arrange
            string filePath = Path.Combine(_testDir, "empty.log");
            File.WriteAllBytes(filePath, Array.Empty<byte>());

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                // Act
                var identity = NativeMethodsHelpers.GetFileIdentity(fs);

                // Assert
                Assert.True(identity.IsValidHandleInfo);
                Assert.Equal(string.Empty, identity.PrefixDigest);
            }
        }

        [Fact]
        public void GetFileIdentity_FileWithContent_ReturnsValidDigest()
        {
            // Arrange
            string filePath = Path.Combine(_testDir, "content.log");
            File.WriteAllText(filePath, "Testing log prefix hashing.");

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                // Act
                var identity = NativeMethodsHelpers.GetFileIdentity(fs);

                // Assert
                Assert.True(identity.IsValidHandleInfo);
                Assert.False(string.IsNullOrEmpty(identity.PrefixDigest));

                // Digest should be a hex string
                Assert.Matches("^[a-f0-9]+$", identity.PrefixDigest);
            }
        }

        [Fact]
        public void GetFileIdentity_DifferentFileLengthsWithSamePrefix_ProduceDifferentDigests()
        {
            // Arrange
            // Generate a shared prefix block that spans exactly the 4096-byte prefix buffer window
            int prefixSize = AppConfig.FileIdentityPrefixBytes; // 4096 bytes
            byte[] sharedPrefix = new byte[prefixSize];
            for (int i = 0; i < prefixSize; i++)
            {
                sharedPrefix[i] = (byte)'A';
            }

            string file1Path = Path.Combine(_testDir, "file1.log");
            string file2Path = Path.Combine(_testDir, "file2.log");

            // File 1: Exactly the shared prefix (exactly 4096 bytes)
            File.WriteAllBytes(file1Path, sharedPrefix);

            // File 2: Same prefix, but larger file size (additional characters appended past the 4096-byte limit)
            using (var fs = new FileStream(file2Path, FileMode.Create))
            {
                fs.Write(sharedPrefix, 0, sharedPrefix.Length);

                // Append extra padding. Because this sits past the 4096-byte boundary,
                // the content read by the digest buffer remains completely identical to File 1.
                byte[] extraPadding = new byte[1000];
                for (int i = 0; i < extraPadding.Length; i++)
                {
                    extraPadding[i] = (byte)'B';
                }
                fs.Write(extraPadding, 0, extraPadding.Length);
            }

            string digest1, digest2;

            // Act
            using (var fs1 = new FileStream(file1Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                digest1 = NativeMethodsHelpers.GetFileIdentity(fs1).PrefixDigest;
            }

            using (var fs2 = new FileStream(file2Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                digest2 = NativeMethodsHelpers.GetFileIdentity(fs2).PrefixDigest;
            }

            // Assert
            Assert.False(string.IsNullOrEmpty(digest1));
            Assert.False(string.IsNullOrEmpty(digest2));

            // Under an identical 4096-byte prefix read, this assertion is guaranteed to fail
            // if the native length-domain separator logic is ever modified or removed.
            Assert.NotEqual(digest1, digest2);
        }

        [Fact]
        public void GetFileIdentity_SameLengthDifferentContent_ProducesDifferentDigests()
        {
            // Arrange
            string firstPath = Path.Combine(_testDir, "same-length-1.log");
            string secondPath = Path.Combine(_testDir, "same-length-2.log");
            File.WriteAllText(firstPath, "2026-01-01 service started");
            File.WriteAllText(secondPath, "2026-01-02 service stopped");
            Assert.Equal(new FileInfo(firstPath).Length, new FileInfo(secondPath).Length);

            // Act
            string first, second;
            using (var fs = new FileStream(firstPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                first = NativeMethodsHelpers.GetFileIdentity(fs).PrefixDigest;
            }
            using (var fs = new FileStream(secondPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                second = NativeMethodsHelpers.GetFileIdentity(fs).PrefixDigest;
            }

            // Assert
            Assert.False(string.IsNullOrEmpty(first));
            Assert.NotEqual(first, second);
        }

        [Fact]
        public void GetFileIdentity_SameContentInTwoFiles_ProducesTheSameDigest()
        {
            // Arrange
            string firstPath = Path.Combine(_testDir, "twin-1.log");
            string secondPath = Path.Combine(_testDir, "twin-2.log");
            File.WriteAllText(firstPath, "identical content");
            File.WriteAllText(secondPath, "identical content");

            // Act
            string first, second;
            using (var fs = new FileStream(firstPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                first = NativeMethodsHelpers.GetFileIdentity(fs).PrefixDigest;
            }
            using (var fs = new FileStream(secondPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                second = NativeMethodsHelpers.GetFileIdentity(fs).PrefixDigest;
            }

            // Assert
            Assert.False(string.IsNullOrEmpty(first));
            Assert.Equal(first, second);
        }

        [Fact]
        public void GetFileIdentity_NullStream_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>("fs", () => NativeMethodsHelpers.GetFileIdentity(null));
        }

        [Fact]
        public void GetFileIdentity_ClosedStream_HandlesGracefullyAndLeavesPrefixDigestNull()
        {
            // Arrange
            string filePath = Path.Combine(_testDir, "closed.log");
            File.WriteAllText(filePath, "Content");

            FileStream closedStream;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                closedStream = fs;
            } // fs is now disposed and handles are closed

            // Act
            // Passing a closed stream will force SafeFileHandle to throw ObjectDisposedException
            // and fs.CanSeek to return false. The method should catch these safely and leave PrefixDigest null.
            var identity = NativeMethodsHelpers.GetFileIdentity(closedStream);

            // Assert
            Assert.False(identity.IsValidHandleInfo); // Kernel32 probe failed
            Assert.Null(identity.PrefixDigest); // Prefix probe skipped/failed (returns null, not string.Empty)
        }

        [Fact]
        public void GetFileIdentity_StreamPositionedMidFile_RestoresCallerPosition()
        {
            // Arrange
            string filePath = Path.Combine(_testDir, "position.log");
            File.WriteAllText(filePath, "0123456789ABCDEFGHIJ");

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                // A non-zero start, so a probe that leaves the stream at 0 or at the end of its read is visible.
                fs.Seek(7, SeekOrigin.Begin);

                // Act
                var identity = NativeMethodsHelpers.GetFileIdentity(fs);

                // Assert
                // The content probe did run and moved the stream, so the restore in the finally block
                // is what puts it back. This is the contract established by issue 1479.
                Assert.False(string.IsNullOrEmpty(identity.PrefixDigest));
                Assert.Equal(7, fs.Position);
                Assert.Equal((int)'7', fs.ReadByte());
            }
        }

        [Fact]
        public void GetFileIdentity_ReadFails_LeavesPrefixDigestNullAndRestoresPosition()
        {
            // Arrange
            string filePath = Path.Combine(_testDir, "writeonly.log");
            File.WriteAllText(filePath, "0123456789ABCDEFGHIJ");

            // A write-only stream can seek but not read, so the probe's first Read throws
            // NotSupportedException after Seek(0) has already moved the stream. The sibling
            // ClosedStream test goes through CanSeek == false and never reaches the catch.
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                fs.Seek(7, SeekOrigin.Begin);

                // Act
                var identity = NativeMethodsHelpers.GetFileIdentity(fs);

                // Assert
                // A failed content probe is "undeterminable" (null), never an empty-file digest,
                // which IsDifferentFrom would read as "proven same" (#5160).
                Assert.Null(identity.PrefixDigest);

                // The finally block restores the caller's position on the exception path too (#1479);
                // moving the restore to the end of the inner try keeps every other test green.
                Assert.Equal(7, fs.Position);
            }
        }

        #endregion

        #region Access Right Constants Tests

        [Fact]
        public void TokenQuery_MatchesWin32TokenQueryAccessRight()
        {
            // Arrange
            // winnt.h defines TOKEN_QUERY as 0x0008; ProcessAccount.TryGetUser passes it to
            // OpenProcessToken to read the token's user (#7364).
            const uint expected = 0x0008;

            // Act
            uint actual = NativeMethods.TOKEN_QUERY;

            // Assert
            Assert.Equal(expected, actual);
        }

        #endregion
    }
}
