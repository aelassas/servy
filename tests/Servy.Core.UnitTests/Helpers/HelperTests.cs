using Servy.Core.Config;
using Servy.Core.Native;
using Servy.Core.Resources;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Helper = Servy.Core.Helpers.Helper;

namespace Servy.Core.UnitTests.Helpers
{
    public class HelperTests : IDisposable
    {
        private readonly string _testRoot;
        private const int MaxFileSystemRetries = 5;

        public HelperTests()
        {
            // Establish an isolated scratch space inside the user profile/temp directory
            _testRoot = Path.Combine(Path.GetTempPath(), "Servy_PathTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testRoot);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testRoot))
                {
                    Directory.Delete(_testRoot, true);
                }
            }
            catch
            {
                // Prevent teardown exceptions from hiding test results
            }
        }

        // Tests for IsValidPath
        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("    ", false)]
        [InlineData("..\\somepath", false)]            // Explicit directory traversal at start
        [InlineData("C:\\valid\\path.txt", true)]     // Valid absolute path (Windows style)
        [InlineData("C:/valid/path.txt", true)]       // Valid absolute path (forward slash)
        [InlineData("relative\\path", false)]         // Relative path (not rooted)
        [InlineData("C:\\invalid|path", false)]       // Invalid character '|'
        [InlineData("C:\\valid\\..\\path", false)]    // Contains traversal segment ".."
        [InlineData("C:\\", true)]                    // Root path
        [InlineData("C:\\my..folder\\path", true)]    // Legitimate ".." inside a folder name
        [InlineData("C:\\folder\\file..txt", true)]   // Legitimate ".." inside a file name
        [InlineData("C:\\valid\\path\\..", false)]    // Traversal segment at the very end

        // COVERS: Filename-invalid characters in the file name segment
        [InlineData("C:\\logs\\app<bad.log", false)]  // Less-than '<' in filename
        [InlineData("C:\\logs\\app>bad.log", false)]  // Greater-than '>' in filename
        [InlineData("C:\\logs\\app*.log", false)]      // Wildcard '*' in filename
        [InlineData("C:\\logs\\app?.log", false)]      // Wildcard '?' in filename
        [InlineData("C:\\logs\\app\"bad\".log", false)] // Quote '"' in filename

        // COVERS: Filename-invalid characters in intermediate directory segments
        [InlineData("C:\\bad<dir\\app.log", false)]   // Less-than '<' in directory segment
        [InlineData("C:\\bad|dir\\app.log", false)]    // Pipe '|' in directory segment
        [InlineData("C:\\bad?dir\\app.log", false)]    // Wildcard '?' in directory segment

        // COVERS: Misplaced colons (Win32 streams syntax validation)
        [InlineData("C:\\logs\\file:name.log", false)] // Colon inside a sub-directory or file segment
        [InlineData("C:relative\\path.log", false)]   // Drive-relative path (fails absolute constraint)
        public void IsValidPath_VariousInputs_ReturnsExpected(string path, bool expected)
        {
            // Arrange & Act
            var result = Helper.IsValidPath(path);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void IsValidPath_TooLongPath_ReturnsFalse()
        {
            // Arrange
            var longFolder = new string('a', short.MaxValue);
            var path = "C:\\" + longFolder;

            // Act
            var result = Helper.IsValidPath(path);

            // Assert
            Assert.False(result);
        }

        [Theory]
        [InlineData(@"C:\Windows", true)]              // Standard drive-rooted absolute path
        [InlineData(@"D:\Data\config.xml", true)]      // Alternate drive-rooted
        [InlineData(@"\\Server\Share\Path", true)]    // UNC absolute path
        [InlineData(@"C:/Windows", true)]              // Forward-slash separator (normalized by .NET)
        [InlineData(@"\Windows\System32", false)]      // Rooted but relative to current drive
        [InlineData(@"\Path", false)]                  // Rooted but relative to current drive
        [InlineData(@"Relative\Path", false)]          // Fully relative
        [InlineData(@"..\Parent", false)]              // Parent relative
        [InlineData(@"\Servy\logs\app.log", false)]    // Was BUG: returned true
        [InlineData(@"/var/log/foo.log", false)]       // Was BUG: returned true
        [InlineData(@"C:", false)]                     // Rooted but relative to current directory on drive
        [InlineData("", false)]                        // Empty
        [InlineData(null, false)]                      // Null
        public void IsAbsolute_ShouldCorrectlyIdentifyPathTypes(string input, bool expected)
        {
            // Arrange & Act
            bool result = Helper.IsAbsolute(input);

            // Assert
            Assert.Equal(expected, result);
        }

        #region EnsureDirectoryExists Tests

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void EnsureDirectoryExists_NullOrEmpty_DoesNotThrow(string path)
        {
            // Arrange, Act & Assert
            var exception = Record.Exception(() => Helper.EnsureDirectoryExists(path));
            Assert.Null(exception);
        }

        [Fact]
        public void EnsureDirectoryExists_ValidPath_CreatesDirectory()
        {
            // Arrange
            string targetDir = Path.Combine(_testRoot, "EnsureDirectoryFolder");
            string dummyFilePath = Path.Combine(targetDir, "dummy.log");

            Assert.False(Directory.Exists(targetDir));

            // Act
            Helper.EnsureDirectoryExists(dummyFilePath);

            // Assert
            Assert.True(Directory.Exists(targetDir), $"Directory was not created at target path: '{targetDir}'");
        }

        #endregion

        #region GetUniqueTempPath Tests

        [Fact]
        public void GetUniqueTempPath_ReturnsUniquePathWithGivenPrefixAndTmpExtension()
        {
            // Arrange
            string basePath = Path.Combine(_testRoot, "Servy_Test");

            // Act
            string path1 = Helper.GetUniqueTempPath(basePath);
            string path2 = Helper.GetUniqueTempPath(basePath);

            // Assert
            Assert.NotNull(path1);
            Assert.NotNull(path2);
            Assert.NotEqual(path1, path2);

            // Verify it starts with the provided base path and ends with .tmp
            Assert.StartsWith(basePath, path1, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(".tmp", path1, StringComparison.OrdinalIgnoreCase);

            // Verify the generated format: basepath.<16-char-guid-hash>.tmp
            string fileName = Path.GetFileName(path1);
            string baseFileName = Path.GetFileName(basePath);
            string[] parts = fileName.Split('.');

            Assert.Equal(3, parts.Length); // [Servy_Test, <hash>, tmp]
            Assert.Equal(baseFileName, parts[0], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(16, parts[1].Length);
            Assert.Equal("tmp", parts[2], StringComparer.OrdinalIgnoreCase);
        }

        #endregion

        [Theory]
        [InlineData(null, "\"\"")]                  // null input
        [InlineData("", "\"\"")]                    // empty string
        [InlineData("abc", "\"abc\"")]              // simple string, no escaping
        [InlineData(@"ab\""c", @"""ab\\\""c""")]    // simple string, escaping
        [InlineData(@"C:\Path", @"""C:\Path""")]    // normal backslashes
        [InlineData(@"C:\Path\", @"""C:\Path\\""")] // trailing backslash (doubles before closing quote)
        [InlineData(@"C:\Path""File", @"""C:\Path\""File""")] // quote in the middle
        [InlineData(@"\\""", @"""\\\\\""""")] // backslash directly before a quote
        [InlineData(@"Mixed\Path""End\", @"""Mixed\Path\""End\\""")] // mix of both
        [InlineData("abc\0def", @"""abc\0def""")] // contains a null character -> replaced with literal "\0"
        public void Quote_ShouldEscapeCorrectly(string input, string expected)
        {
            // Arrange & Act
            var result = Helper.Quote(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("\"C:\\ProgramData\\Servy\\Servy.Service.exe\"", "C:\\ProgramData\\Servy\\Servy.Service.exe")] // quoted, no arguments
        [InlineData("\"C:\\Program Files\\Servy\\Servy.Service.exe\" \"svc\"", "C:\\Program Files\\Servy\\Servy.Service.exe")] // quoted path with a space, then arguments
        [InlineData("C:\\Servy\\Servy.Host.exe", "C:\\Servy\\Servy.Host.exe")] // unquoted, no arguments
        [InlineData("C:\\Servy\\Servy.Host.exe --debug", "C:\\Servy\\Servy.Host.exe")] // unquoted, cut at the first space
        [InlineData("C:\\Program Files\\Servy\\Servy.Service.exe svc", "C:\\Program")] // unquoted path with a space is cut at the space (where the method is stricter than the SCM)
        [InlineData("  \"C:\\Servy\\Servy.Host.exe\" --debug  ", "C:\\Servy\\Servy.Host.exe")] // surrounding white space ignored
        [InlineData("\"\" svc", "")] // empty quoted executable
        [InlineData("", "")] // empty command line
        [InlineData("\"C:\\Unterminated\\Servy.Service.exe svc", null)] // unclosed quote
        [InlineData("\"", null)] // lone quote
        public void GetServiceExecutable_ReturnsTheQuotedTextOrTheFirstSpaceDelimitedToken(string commandLine, string expected)
        {
            // Arrange & Act
            var result = Helper.GetServiceExecutable(commandLine);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void GetServiceExecutable_Null_Throws()
        {
            // Arrange
            string commandLine = null;

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => Helper.GetServiceExecutable(commandLine));
        }

        [Theory]
        [InlineData(null, "")]                  // null input
        [InlineData("", "")]                    // empty string
        [InlineData("abc", "abc")]              // simple string, no escaping
        [InlineData(@"ab\""c", @"ab\\\""c")]    // simple string, escaping
        [InlineData(@"C:\Path", @"C:\Path")]    // normal backslashes
        [InlineData(@"C:\Path\", @"C:\Path\\")] // trailing backslash (doubles before closing quote)
        [InlineData(@"C:\Path""File", @"C:\Path\""File")] // quote in the middle
        [InlineData(@"\\""", @"\\\\\""")] // backslash directly before a quote
        [InlineData(@"Mixed\Path""End\", @"Mixed\Path\""End\\")] // mix of both
        [InlineData("abc\0def", @"abc\0def")] // contains a null character -> replaced with literal "\0"
        public void EscapeArgs_ShouldEscapeCorrectly(string input, string expected)
        {
            // Arrange & Act
            var result = Helper.EscapeArgs(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(null, "")]                               // Null input
        [InlineData("", "")]                                  // Empty string
        [InlineData("abc", "abc")]                            // Simple text, nothing to escape
        [InlineData(@"C:\Path", @"C:\Path")]               // Backslashes not before quotes - unchanged
        [InlineData(@"C:\Path\""File", @"C:\Path\\""File")] // Backslash immediately before quote - doubled
        [InlineData(@"NoQuotesHere\", @"NoQuotesHere\")] // Trailing backslash - unchanged
        [InlineData(@"\""", @"\\""")]                      // Single backslash + quote - doubled before quote
        [InlineData(@"\\\""", @"\\\\\\""")]               // Multiple backslashes before quote
        [InlineData(@"Mix\ed\\\""Case", @"Mix\ed\\\\\\""Case")] // Mixed case: normal + before quote
        [InlineData("abc\0def", @"abc\0def")]           // Contains null char -> replaced with literal "\0"
        public void EscapeBackslashes_ShouldEscapeCorrectly(string input, string expected)
        {
            // Arrange & Act
            var result = Helper.EscapeBackslashes(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("v1.2.3", "1.2.3")]
        [InlineData("1.2.3", "1.2.3")]
        [InlineData("V3.4.5", "3.4.5")]
        [InlineData("2.0", "2.0")]
        [InlineData("v1.10", "1.10")]
        // Suffixes and date-based tags
        [InlineData("v1.2.3-rc.1", "1.2.3")]   // SemVer pre-release suffix
        [InlineData("v1.2.3+build.42", "1.2.3")] // SemVer build metadata
        [InlineData("8.3-stable", "8.3")]      // Common non-standard suffix
        [InlineData("v2026.5.25", "2026.5.25")] // Date-based tags
        [InlineData("2026.05.25", "2026.5.25")] // Leading zeros in segments
        // Edge cases
        [InlineData("1.2.3.4", "1.2.3.4")]     // 4-part versioning
        [InlineData("", null)]                  // Empty input returns null
        [InlineData("    ", null)]              // Whitespace handling
        [InlineData("invalid", null)]          // Non-numeric input returns null
        [InlineData("1.x.0", null)]            // Invalid structure
        public void ParseVersion_ReturnsExpectedVersion(string version, string expectedVersionString)
        {
            // Arrange
            var expected = expectedVersionString != null ? Version.Parse(expectedVersionString) : null;

            // Act
            var result = Helper.ParseVersion(version);

            // Assert
            // System.Version implements Equals() and correctly compares Major, Minor, Build, etc.
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(null, "Unknown")]
        [InlineData("", "Unknown")]
        [InlineData("   ", "Unknown")]
        [InlineData(".NETFramework,Version=v4.8", ".NET Framework 4.8")]
        [InlineData(".NETFramework,Version=unknown", ".NET Framework unknown")]
        [InlineData("SomeOtherFramework", "SomeOtherFramework")]
        public void ParseFrameworkName_CoversAllBranches(string input, string expected)
        {
            string result = Helper.ParseFrameworkName(input);
            Assert.Equal(expected, result);
        }

        /// <summary>
        /// <see cref="Helper.IsReservedForServyHost(string)"/> matches the Servy host service name only, in any case
        /// and with surrounding white space, and never a longer name, a blank one or <see langword="null"/>.
        /// </summary>
        [Theory]
        [InlineData("Servy", true)]
        [InlineData("servy", true)]
        [InlineData(" SERVY ", true)]
        [InlineData("ServyApp", false)]
        [InlineData("Servy.Host", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsReservedForServyHost_MatchesOnlyTheHostServiceName(string name, bool expected)
        {
            // Arrange, Act & Assert
            Assert.Equal(expected, Helper.IsReservedForServyHost(name));
        }

        /// <summary>
        /// Covers Branch 1: string.IsNullOrWhiteSpace(serviceName)
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void IsServiceNameValid_NullOrWhitespace_ReturnsValidationError(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_ValidationError, error);
        }

        /// <summary>
        /// Covers Branch 2: serviceName != serviceName.TrimStart()
        /// </summary>
        [Theory]
        [InlineData(" MyService")] // Leading space
        [InlineData("  MyService")] // Multiple leading spaces
        public void IsServiceNameValid_UntrimmedLeadingWhitespace_ReturnsTrimError(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_ServiceNameContainsLeadingWhitespace, error);
        }

        /// <summary>
        /// Covers Branch 2: serviceName != serviceName.TrimEnd()
        /// </summary>
        [Theory]
        [InlineData("MyService ")] // Trailing space
        [InlineData("MyService  ")] // Multiple trailing spaces
        public void IsServiceNameValid_UntrimmedTrailingWhitespace_ReturnsTrimError(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_ServiceNameContainsTrailingWhitespace, error);
        }

        /// <summary>
        /// Covers Branch 3: serviceName.Length > AppConfig.MaxServiceNameLength
        /// </summary>
        [Fact]
        public void IsServiceNameValid_ExceedsMaxLength_ReturnsFalseWithFormattedMessage()
        {
            // Arrange
            string longName = new string('a', AppConfig.MaxServiceNameLength + 1);
            string expectedMessage = string.Format(Strings.Msg_ServiceNameLengthReached, AppConfig.MaxServiceNameLength);

            // Act
            var (isValid, errorMessage) = Helper.IsServiceNameValid(longName);

            // Assert
            Assert.False(isValid);
            Assert.Equal(expectedMessage, errorMessage);
        }

        /// <summary>
        /// Covers the accepting side of Branch 3: a name of exactly AppConfig.MaxServiceNameLength characters is valid.
        /// </summary>
        [Fact]
        public void IsServiceNameValid_ExactlyAtMaxLength_ReturnsSuccess()
        {
            // Arrange
            string atCap = new string('a', AppConfig.MaxServiceNameLength);

            // Act
            var (isValid, error) = Helper.IsServiceNameValid(atCap);

            // Assert
            Assert.True(isValid);
            Assert.Equal(string.Empty, error);
        }

        /// <summary>
        /// Covers Branch 4a: IsValidServiceNameCharset's name.IndexOfAny(InvalidServiceChars) >= 0
        /// </summary>
        [Theory]
        [InlineData(@"My\Service")]
        [InlineData("My/Service")]
        [InlineData("My:Service")]
        [InlineData("My*Service")]
        [InlineData("My?Service")]
        [InlineData("My\"Service")]
        [InlineData("My<Service")]
        [InlineData("My>Service")]
        [InlineData("My|Service")]
        [InlineData("My;Service")]
        public void IsServiceNameValid_ForbiddenCharacters_ReturnsInvalidCharError(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_InvalidServiceName, error);
        }

        /// <summary>
        /// Covers Branch 4b: IsValidServiceNameCharset's name.Any(IsDisallowedNameChar) (Unicode control, format, line and paragraph separator categories)
        /// </summary>
        [Theory]
        [InlineData("My\nService")] // Newline
        [InlineData("My\tService")] // Tab
        [InlineData("MyService\u0000")] // Null character
        [InlineData("My\u200BService")] // Unicode Format Character (Zero-Width Space, Category Cf)
        [InlineData("My\u2028Service")] // Unicode Line Separator (Category Zl)
        public void IsServiceNameValid_ControlCharacters_ReturnsInvalidCharError(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_InvalidServiceName, error);
        }

        /// <summary>
        /// Covers the Success Path: No branches taken
        /// </summary>
        [Theory]
        [InlineData("MyService")]
        [InlineData("Servy-Agent")]
        [InlineData("Wexflow_Service")]
        [InlineData("Service.123")]
        [InlineData("Servy-Café")]
        [InlineData("My Service (v2)")]
        [InlineData("Backup,Sync")]
        [InlineData("net_svc+1")]
        [InlineData("데이터베이스")]
        public void IsServiceNameValid_ValidInput_ReturnsSuccess(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.True(isValid);
            Assert.Equal(string.Empty, error);
        }

        /// <summary>
        /// Verifies that service names utilizing leading or trailing dots are explicitly rejected
        /// to prevent filesystem and registry volatility.
        /// </summary>
        [Theory]
        [InlineData(".CON")]
        [InlineData(".CON.txt")]
        [InlineData("..PRN")]
        [InlineData(".MyService")]
        [InlineData("MyService.")]
        [InlineData(".")]
        public void IsServiceNameValid_LeadingOrTrailingDots_ReturnsFailure(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_ServiceNameLeadingTrailingDot, error);
        }

        /// <summary>
        /// Verifies that the validation scanner successfully evaluates every dot-separated segment,
        /// catching reserved names regardless of their location or extension layout in the string.
        /// </summary>
        [Theory]
        [InlineData("CON")]
        [InlineData("prn")]
        [InlineData("service.LPT1")]
        [InlineData("AUX.manager")]
        [InlineData("com3.internal.service")]
        public void IsServiceNameValid_ReservedDeviceNamesInSegments_ReturnsFailure(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(string.Format(Strings.Msg_ServiceNameReservedDeviceName, input), error);
        }

        /// <summary>
        /// Edge-case safety check verifying that inputs consisting purely of multiple dots
        /// are handled cleanly and fail closed.
        /// </summary>
        [Theory]
        [InlineData("...")]
        [InlineData(".....")]
        public void IsServiceNameValid_PureDotStrings_ReturnsFailure(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.False(isValid);
            Assert.Equal(Strings.Msg_ServiceNameLeadingTrailingDot, error);
        }

        /// <summary>
        /// Ensures valid, standard multi-segment service names that simply contain a reserved substring
        /// embedded inside a longer segment are allowed (e.g. "CON" inside "Controller").
        /// </summary>
        [Theory]
        [InlineData("MyController.Service")]
        [InlineData("NullifierService")]
        [InlineData("Lpt99.Service")]
        public void IsServiceNameValid_EmbeddedSubstringMatch_ReturnsSuccess(string input)
        {
            // Arrange & Act
            var (isValid, error) = Helper.IsServiceNameValid(input);

            // Assert
            Assert.True(isValid);
            Assert.Equal(string.Empty, error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("    ")]
        public void NormalizePath_NullOrWhiteSpace_ReturnsNull(string input)
        {
            // Arrange & Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void NormalizePath_RelativePath_ReturnsFullPath()
        {
            // Arrange
            var input = "logs";
            var expected = Path.GetFullPath("logs"); // same anchor the method uses (current directory)

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(@"C:\Windows\")]
        [InlineData(@"C:\Windows\\")]
        public void NormalizePath_TrailingSeparators_TrimsThem(string input)
        {
            // Arrange
            var expected = @"C:\Windows";

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Equal(expected, result);
            Assert.False(result.EndsWith(Path.DirectorySeparatorChar.ToString()));
        }

        [Fact]
        public void NormalizePath_ParentDirectoryDots_ResolvesToAbsolute()
        {
            // Arrange
            var baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var input = Path.Combine(baseDir, "subdir", "..");

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Equal(baseDir, result);
        }

        [Fact]
        public void NormalizePath_ForwardSlashes_ConvertsToBackslashesOnWindows()
        {
            // Arrange
            // Path.GetFullPath handles cross-platform slash normalization
            var input = "C:/Windows/System32/";
            var expected = @"C:\Windows\System32";

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(@"C:\")]
        [InlineData("C:/")]
        public void NormalizePath_DriveRootOnly_PreservesRootSeparator(string input)
        {
            // Arrange
            // The trailing-separator tests above all pass a path with a segment below the root, so
            // they only ever exercise the TrimEnd return. A bare drive root is the one input the
            // method deliberately returns untrimmed - the guard added for #1744.
            var expected = @"C:\";

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void NormalizePath_PathWithNullCharacter_ReturnsNull()
        {
            // Arrange
            // A NUL byte makes Path.GetFullPath throw, which is the only way into the catch that
            // turns a malformed path into null instead of letting the exception reach the caller.
            var input = "C:\\Invalid\0Path";

            // Act
            var result = Helper.NormalizePath(input);

            // Assert
            Assert.Null(result);
        }

        #region WriteFileAtomic (Synchronous) Tests

        [Fact]
        public void WriteFileAtomic_Success_WritesFileAndCleansUpTemp()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string targetPath = Path.Combine(tempDir, "target.txt");

            // Act: WriteFileAtomic ensures parent directory creation
            Helper.WriteFileAtomic(targetPath, (Stream stream) =>
            {
                using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    writer.Write("atomic-sync-test-48");
                }
            }, CancellationToken.None);

            // Assert
            Assert.True(File.Exists(targetPath));
            Assert.Equal("atomic-sync-test-48", File.ReadAllText(targetPath));

            // No GUID-suffixed *.tmp staging file may remain after a successful write.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        [Fact]
        public void WriteFileAtomic_CreatesNestedDirectories()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string nestedPath = Path.Combine(tempDir, "deeply", "nested", "path");
            string targetPath = Path.Combine(nestedPath, "test.log");

            // Act: WriteFileAtomic calls Directory.CreateDirectory
            Helper.WriteFileAtomic(targetPath, (Stream stream) =>
            {
                using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    writer.Write("nesting-test");
                }
            }, CancellationToken.None);

            // Assert
            Assert.True(Directory.Exists(nestedPath));
            Assert.True(File.Exists(targetPath));
        }

        [Fact]
        public void WriteFileAtomic_OnException_CleansUpTempAndDoesNotCreateTarget()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string targetPath = Path.Combine(tempDir, "target.txt");

            // Act & Assert
            Assert.Throws<InvalidOperationException>(() =>
            {
                Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                {
                    using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                    {
                        writer.Write("partial-data");
                        throw new InvalidOperationException("Simulated failure");
                    }
                }, CancellationToken.None);
            });

            // CleanupTempFile is called in finally to ensure .tmp is removed
            Assert.False(File.Exists(targetPath), "Target should not exist if move was never reached.");

            // Ensure no dynamically generated GUID staging targets
            // are leaked inside the scratch tracking folder when an unhandled execution exception triggers.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        [Fact]
        public void WriteFileAtomic_OverwritesReadOnlyFile()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");
                // Set read-only to test PrepareDestinationForMove logic
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // Act
                Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                {
                    using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                    {
                        writer.Write("new-content");
                    }
                }, CancellationToken.None);

                // Assert: Attributes should be normalized before move
                Assert.True(File.Exists(targetPath));
                Assert.Equal("new-content", File.ReadAllText(targetPath));

                FileAttributes attributes = File.GetAttributes(targetPath);
                Assert.False((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly);
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        [Fact]
        public void WriteFileAtomic_FailedMove_RestoresReadOnlyAttributeOnDestination()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // Lock with FileAccess.Read so opening the handle succeeds on a ReadOnly file,
                // but FileShare.None blocks AtomicSecureMove from overwriting/moving onto targetPath.
                using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    // Act & Assert
                    Assert.ThrowsAny<Exception>(() =>
                    {
                        Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                        {
                            using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                            {
                                writer.Write("unreachable-content");
                            }
                        }, CancellationToken.None);
                    });
                }

                // Assert: The existing target file remains unchanged and has its ReadOnly attribute restored
                Assert.True(File.Exists(targetPath));
                Assert.Equal("initial-content", File.ReadAllText(targetPath));

                FileAttributes attributes = File.GetAttributes(targetPath);
                Assert.True((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly, "ReadOnly attribute should have been restored after write failure.");
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        /// <summary>
        /// Reads the ReadOnly attribute of <paramref name="path"/> without ever throwing.
        /// Used as a handshake by the transient-lock tests below, from a background thread that
        /// must not fault: an escaping exception there would tear the test host down rather than
        /// fail a single test.
        /// </summary>
        private static bool HasReadOnlyAttribute(string path)
        {
            try
            {
                return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        [Fact]
        public void WriteFileAtomic_TransientLockReleasedDuringRetry_Succeeds()
        {
            // Arrange
            const int handshakeTimeoutMs = 5000;
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");

                // The ReadOnly attribute is a handshake here, not the subject under test:
                // PrepareDestinationForMove clears it on the first pass of the retry loop, which is the only
                // externally observable signal that the first AtomicSecureMove has been attempted.
                // Attribute access is exempt from share-mode checks, so it stays readable and writable
                // through the lock below - the existing FailedMove tests already rely on that.
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // FileAccess.Read so the handle opens on a ReadOnly file, FileShare.None so the move
                // onto targetPath fails the way an antivirus or indexer lock makes it fail.
                using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool observed = false;
                    var releaser = new Thread(() =>
                    {
                        try
                        {
                            var waited = Stopwatch.StartNew();
                            while (waited.ElapsedMilliseconds < handshakeTimeoutMs && HasReadOnlyAttribute(targetPath))
                            {
                                Thread.Sleep(5);
                            }

                            observed = !HasReadOnlyAttribute(targetPath);

                            // The attribute is cleared immediately before AtomicSecureMove runs, so wait
                            // that first attempt out: the write has to be proven to succeed on a LATER pass.
                            Thread.Sleep(AppConfig.WriteFileAtomicRetryDelayMs / 4);
                        }
                        finally
                        {
                            lockStream.Dispose();
                        }
                    })
                    { IsBackground = true };
                    releaser.Start();

                    try
                    {
                        // Act
                        var elapsed = Stopwatch.StartNew();
                        Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                        {
                            using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                            {
                                writer.Write("new-content");
                            }
                        }, CancellationToken.None);
                        elapsed.Stop();

                        // Assert
                        Assert.True(observed, "The lock releaser never observed the retry loop clearing the ReadOnly attribute.");
                        Assert.Equal("new-content", File.ReadAllText(targetPath));

                        // At least one retry delay elapsed, so the move did not succeed on its first
                        // attempt: this is the retry loop succeeding, not a plain overwrite.
                        Assert.True(elapsed.ElapsedMilliseconds >= AppConfig.WriteFileAtomicRetryDelayMs,
                            $"Expected at least one retry delay ({AppConfig.WriteFileAtomicRetryDelayMs} ms) to elapse, but the call returned after {elapsed.ElapsedMilliseconds} ms.");
                    }
                    finally
                    {
                        releaser.Join(handshakeTimeoutMs);
                    }
                }
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        [Fact]
        public void WriteFileAtomic_TempPathExceedsMaxPathLength_ThrowsPathTooLongException()
        {
            // Arrange: a target path that is itself within MAX_PATH, but whose 21-character
            // ".{16-hex}.tmp" staging suffix (added by GetUniqueTempPath) pushes the staging
            // path past AppConfig.WriteFileAtomicMaxPathLength.
            string prefix = Path.Combine(_testRoot, "t");
            string targetPath = prefix + new string('a', AppConfig.WriteFileAtomicMaxPathLength - prefix.Length);

            // Act
            var ex = Assert.Throws<PathTooLongException>(() =>
                Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                {
                    Assert.Fail("writeContent must not run: the MAX_PATH guard is evaluated before the staging file is opened.");
                }, CancellationToken.None));

            // Assert: the target path was legal and the guard is what threw, not a long-path
            // failure raised by the filesystem itself.
            Assert.Equal(AppConfig.WriteFileAtomicMaxPathLength, targetPath.Length);
            Assert.Equal(string.Format(Strings.Msg_AtomicStagingPathTooLong, targetPath.Length + 21, targetPath), ex.Message);
        }

        [Fact]
        public void WriteFileAtomic_HardenedTargetFallback_MoveAsideBlocked_KeepsOriginalAndLeavesNoTempFiles()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");

            // Act: the handle shares neither write nor delete, so the fallback's own first step,
            // File.Move(path, backup), is blocked too and the call reaches its final throw.
            using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.ThrowsAny<Exception>(() =>
                {
                    Helper.WriteFileAtomic(targetPath, stream =>
                    {
                        using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                        {
                            writer.Write("new-content");
                        }
                    }, CancellationToken.None);
                });
            }

            // Assert: the original was never moved aside, so it is still there untouched.
            Assert.Equal("original-content", File.ReadAllText(targetPath));

            // No "*.tmp" may be left behind: the finally block removes the staging file, and the backup
            // the fallback names with the same suffix is never created here, because the move-aside is blocked.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        #endregion

        #region WriteFileAtomicAsync Tests

        [Fact]
        public async Task WriteFileAtomicAsync_Success_WritesFile()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string targetPath = Path.Combine(tempDir, "target.txt");

            // Act: Uses WriteFileAtomicCore internally
            await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
            {
                byte[] data = Encoding.UTF8.GetBytes("atomic-async-test-48");
                await stream.WriteAsync(data, 0, data.Length, cancellationToken);
            }, CancellationToken.None);

            // Assert
            Assert.True(File.Exists(targetPath));

            string result;
            using (StreamReader reader = new StreamReader(targetPath))
            {
                result = await reader.ReadToEndAsync();
            }
            Assert.Equal("atomic-async-test-48", result);
        }

        [Fact]
        public async Task WriteFileAtomicAsync_CreatesNestedDirectories()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string nestedPath = Path.Combine(tempDir, "deeply", "nested", "path");
            string targetPath = Path.Combine(nestedPath, "test.log");

            // Act: Core logic calls Directory.CreateDirectory
            await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
            {
                byte[] data = Encoding.UTF8.GetBytes("nesting-test");
                await stream.WriteAsync(data, 0, data.Length, cancellationToken);
            }, CancellationToken.None);

            // Assert
            Assert.True(Directory.Exists(nestedPath));
            Assert.True(File.Exists(targetPath));
        }

        [Fact]
        public async Task WriteFileAtomicAsync_OnException_CleansUpTempAndDoesNotCreateTarget()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            string targetPath = Path.Combine(tempDir, "target.txt");

            // Act & Assert
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                {
                    byte[] data = Encoding.UTF8.GetBytes("partial-async-data");
                    await stream.WriteAsync(data, 0, data.Length, cancellationToken);
                    throw new InvalidOperationException("Simulated failure");
                }, CancellationToken.None);
            });

            // CleanupTempFile should be executed in the finally block of WriteFileAtomicCore
            Assert.False(File.Exists(targetPath), "Target should not exist if move operation was never reached.");

            // Ensure no dynamically generated GUID staging targets are leaked inside the scratch folder
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        [Fact]
        public async Task WriteFileAtomicAsync_OverwritesReadOnlyFile()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");
                // Set read-only to verify PrepareDestinationForMove behavior inside WriteFileAtomicCore
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // Act
                await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                {
                    byte[] data = Encoding.UTF8.GetBytes("new-async-content");
                    await stream.WriteAsync(data, 0, data.Length, cancellationToken);
                }, CancellationToken.None);

                // Assert: Attributes must be normalized to prevent access exception boundaries
                Assert.True(File.Exists(targetPath));
                Assert.Equal("new-async-content", File.ReadAllText(targetPath));

                FileAttributes attributes = File.GetAttributes(targetPath);
                Assert.False((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly);
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        [Fact]
        public async Task WriteFileAtomicAsync_FailedMove_RestoresReadOnlyAttributeOnDestination()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // Lock with FileAccess.Read so opening the handle succeeds on a ReadOnly file,
                // but FileShare.None blocks AtomicSecureMove from overwriting/moving onto targetPath.
                using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    // Act & Assert
                    await Assert.ThrowsAnyAsync<Exception>(async () =>
                    {
                        await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                        {
                            byte[] data = Encoding.UTF8.GetBytes("unreachable-content");
                            await stream.WriteAsync(data, 0, data.Length, cancellationToken);
                        }, CancellationToken.None);
                    });
                }

                // Assert: The existing target file remains unchanged and has its ReadOnly attribute restored
                Assert.True(File.Exists(targetPath));
                Assert.Equal("initial-content", File.ReadAllText(targetPath));

                FileAttributes attributes = File.GetAttributes(targetPath);
                Assert.True((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly, "ReadOnly attribute should have been restored after async write failure.");
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        [Fact]
        public async Task WriteFileAtomicAsync_TransientLockReleasedDuringRetry_Succeeds()
        {
            // Arrange
            const int handshakeTimeoutMs = 5000;
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");

            try
            {
                File.WriteAllText(targetPath, "initial-content");

                // The ReadOnly attribute is a handshake here, not the subject under test:
                // PrepareDestinationForMove clears it on the first pass of WriteFileAtomicCore's loop, which is the only
                // externally observable signal that the first AtomicSecureMove has been attempted.
                // Attribute access is exempt from share-mode checks, so it stays readable and writable
                // through the lock below - the existing FailedMove tests already rely on that.
                File.SetAttributes(targetPath, FileAttributes.ReadOnly);

                // FileAccess.Read so the handle opens on a ReadOnly file, FileShare.None so the move
                // onto targetPath fails the way an antivirus or indexer lock makes it fail.
                using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool observed = false;
                    var releaser = new Thread(() =>
                    {
                        try
                        {
                            var waited = Stopwatch.StartNew();
                            while (waited.ElapsedMilliseconds < handshakeTimeoutMs && HasReadOnlyAttribute(targetPath))
                            {
                                Thread.Sleep(5);
                            }

                            observed = !HasReadOnlyAttribute(targetPath);

                            // The attribute is cleared immediately before AtomicSecureMove runs, so wait
                            // that first attempt out: the write has to be proven to succeed on a LATER pass.
                            Thread.Sleep(AppConfig.WriteFileAtomicRetryDelayMs / 4);
                        }
                        finally
                        {
                            lockStream.Dispose();
                        }
                    })
                    { IsBackground = true };
                    releaser.Start();

                    try
                    {
                        // Act
                        var elapsed = Stopwatch.StartNew();
                        await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                        {
                            byte[] data = Encoding.UTF8.GetBytes("new-async-content");
                            await stream.WriteAsync(data, 0, data.Length, cancellationToken);
                        }, CancellationToken.None);
                        elapsed.Stop();

                        // Assert
                        Assert.True(observed, "The lock releaser never observed the retry loop clearing the ReadOnly attribute.");
                        Assert.Equal("new-async-content", File.ReadAllText(targetPath));

                        // At least one retry delay elapsed, so the move did not succeed on its first
                        // attempt: this is the retry loop succeeding, not a plain overwrite.
                        Assert.True(elapsed.ElapsedMilliseconds >= AppConfig.WriteFileAtomicRetryDelayMs,
                            $"Expected at least one retry delay ({AppConfig.WriteFileAtomicRetryDelayMs} ms) to elapse, but the call returned after {elapsed.ElapsedMilliseconds} ms.");
                    }
                    finally
                    {
                        releaser.Join(handshakeTimeoutMs);
                    }
                }
            }
            finally
            {
                if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal);
            }
        }

        [Fact]
        public async Task WriteFileAtomicAsync_TempPathExceedsMaxPathLength_ThrowsPathTooLongException()
        {
            // Arrange: same legal target with an over-long staging path as the synchronous
            // case; WriteFileAtomicCore carries its own copy of the guard.
            string prefix = Path.Combine(_testRoot, "t");
            string targetPath = prefix + new string('a', AppConfig.WriteFileAtomicMaxPathLength - prefix.Length);

            // Act
            var ex = await Assert.ThrowsAsync<PathTooLongException>(async () =>
                await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                {
                    Assert.Fail("writer must not run: the MAX_PATH guard is evaluated before the staging file is opened.");
                    await Task.CompletedTask;
                }, CancellationToken.None));

            // Assert: the target path was legal and the guard is what threw, not a long-path
            // failure raised by the filesystem itself.
            Assert.Equal(AppConfig.WriteFileAtomicMaxPathLength, targetPath.Length);
            Assert.Equal(string.Format(Strings.Msg_AtomicStagingPathTooLong, targetPath.Length + 21, targetPath), ex.Message);

            // The log reads the English text, whatever the display language
            Assert.Equal(
                $"The calculated atomic staging path length ({targetPath.Length + 21}) exceeds the Windows MAX_PATH limit for target destination '{targetPath}'. Ensure the installation path or service name fits within bounds.",
                ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
        }

        [Fact]
        public async Task WriteFileAtomicAsync_HardenedTargetFallback_MoveAsideBlocked_KeepsOriginalAndLeavesNoTempFiles()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");

            // Act: the handle shares neither write nor delete, so the fallback's own first step,
            // File.Move(path, backup), is blocked too and the call reaches its final throw.
            using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAnyAsync<Exception>(async () =>
                {
                    await Helper.WriteFileAtomicAsync(targetPath, async (stream, ct) =>
                    {
                        byte[] data = Encoding.UTF8.GetBytes("new-async-content");
                        await stream.WriteAsync(data, 0, data.Length, ct);
                    }, CancellationToken.None);
                });
            }

            // Assert: the original was never moved aside, so it is still there untouched.
            Assert.Equal("original-content", File.ReadAllText(targetPath));

            // No "*.tmp" may be left behind: the finally block removes the staging file, and the backup
            // the fallback names with the same suffix is never created here, because the move-aside is blocked.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        #endregion

        #region HasAncestorReparsePoint tests

        [Fact]
        public void HasAncestorReparsePoint_WhenPathDoesNotExist_ReturnsFalse()
        {
            // Arrange: Generate a canonical path that is guaranteed not to exist on disk
            string nonExistentPath = Path.Combine(_testRoot, "SubFolder1", "SubFolder2", "config.json");

            // Act
            bool result = Helper.HasAncestorReparsePoint(nonExistentPath);

            // Assert
            // Branch Covered: The loop safely walks upward past non-existent directories
            // until reaching the root, verifying no ReparsePoint exists anywhere in the chain.
            Assert.False(result);
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenPathDoesNotExistButAncestorIsJunction_ReturnsTrue()
        {
            // Arrange
            string realDir = Path.Combine(_testRoot, "RealDirectoryMissingLeaf");
            string junctionTarget = Path.Combine(_testRoot, "JunctionDirMissingLeaf");

            CreateDirectoryLinkWithRetry(junctionTarget, realDir);

            try
            {
                // The junction exists, but the target file and its immediate parent folder DO NOT exist
                string targetFilePath = Path.Combine(junctionTarget, "NotYet", "config.json");

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetFilePath);

                // Assert
                // Branch Covered: Walks past the non-existent 'NotYet' folder and successfully
                // detects the junction at the existing ancestor level.
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(junctionTarget, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenStandardLocalPath_ReturnsFalse()
        {
            // Arrange: Construct a normal directory chain on disk
            string deepDir = Path.Combine(_testRoot, "Level1", "Level2", "Level3");
            Directory.CreateDirectory(deepDir);
            string targetFilePath = Path.Combine(deepDir, "service.xml");

            // Act
            bool result = Helper.HasAncestorReparsePoint(targetFilePath);

            // Assert
            // Branch Covered: Inside the loop, both LinkTarget and ReparsePoint flags are empty.
            // It walks all the way up to the root safely.
            Assert.False(result);
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenImmediateParentIsJunctionOrSymlink_ReturnsTrue()
        {
            // Arrange
            string realDir = Path.Combine(_testRoot, "RealDirectory");
            string junctionTarget = Path.Combine(_testRoot, "JunctionDir");

            CreateDirectoryLinkWithRetry(junctionTarget, realDir);

            try
            {
                // Act
                string targetFilePath = Path.Combine(junctionTarget, "config.json");
                bool result = Helper.HasAncestorReparsePoint(targetFilePath);

                // Assert
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(junctionTarget, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenDeepAncestorIsJunction_ReturnsTrue()
        {
            // Arrange
            string realDir = Path.Combine(_testRoot, "ActualData");
            string junctionDir = Path.Combine(_testRoot, "HiddenJunction");
            string deepNestedPath = Path.Combine(junctionDir, "App_Data", "Logs");

            CreateDirectoryLinkWithRetry(junctionDir, realDir, () => Directory.CreateDirectory(deepNestedPath));

            try
            {
                // Act
                string targetFilePath = Path.Combine(deepNestedPath, "output.log");
                bool result = Helper.HasAncestorReparsePoint(targetFilePath);

                // Assert
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(junctionDir, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_TrustedDirectoryDiffersOnlyInCase_StopsAtIt()
        {
            // Arrange
            // The trusted directory is itself a link, as Scoop's apps\servy\current is, and the caller spells it in
            // another case than the target path (an absolute configured path typed by hand). Windows paths are
            // case-insensitive, so the walk must still recognise it and stop there. A plain junction is used, which
            // needs no symlink privilege, so the test always runs.
            string realDir = Path.Combine(_testRoot, "RealAppDirCase");
            string linkDir = Path.Combine(_testRoot, "LinkAppDirCase");
            string trustedOtherCase = Path.Combine(_testRoot, "LINKAPPDIRCASE");
            Directory.CreateDirectory(realDir);
            CreateJunctionWithMklink(linkDir, realDir);

            try
            {
                Assert.NotEqual(linkDir, trustedOtherCase);
                Assert.Equal(linkDir, trustedOtherCase, ignoreCase: true);

                string targetFilePath = Path.Combine(linkDir, "Servy.exe");
                Assert.True(Helper.HasAncestorReparsePoint(targetFilePath)); // without a trusted directory the link is reported

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetFilePath, trustedOtherCase);

                // Assert
                Assert.False(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(linkDir, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_TrustedDirectoryIsOnlyANamePrefixOfTheLink_StillReportsTheLink()
        {
            // Arrange
            // "...\cur" is not an ancestor of "...\current\Servy.exe", only a string prefix of it. The walk must
            // compare whole directory names, so the link at "...\current" is still inspected and reported.
            string realDir = Path.Combine(_testRoot, "RealAppDirPrefix");
            string linkDir = Path.Combine(_testRoot, "current");
            string notAnAncestor = Path.Combine(_testRoot, "cur");
            Directory.CreateDirectory(realDir);
            CreateJunctionWithMklink(linkDir, realDir);

            try
            {
                string targetFilePath = Path.Combine(linkDir, "Servy.exe");

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetFilePath, notAnAncestor);

                // Assert
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(linkDir, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenPathIsDriveRoot_ReturnsFalse()
        {
            // Arrange: a drive-root path has no parent directory, so Path.GetDirectoryName
            // returns null. GetPathRoot keeps this portable across whatever drive the temp
            // directory sits on instead of hardcoding a drive letter.
            string driveRoot = Path.GetPathRoot(_testRoot);

            // Act
            bool result = Helper.HasAncestorReparsePoint(driveRoot);

            // Assert
            // Branch Covered: the early-exit guard returns false immediately, without
            // constructing a DirectoryInfo from the null parent or walking any ancestor.
            Assert.False(result);
        }

        #endregion

        #region Reparse Points Management Helpers

        /// <summary>
        /// Creates an NTFS directory junction with <c>cmd /c mklink /J</c>, which needs no symlink privilege, so a
        /// test that relies on it always runs; fails the test if the junction cannot be created.
        /// </summary>
        private static void CreateJunctionWithMklink(string junctionPath, string targetDirectory)
        {
            var psi = new ProcessStartInfo(Servy.Testing.TestProcessStarter.CmdPath, $"/c mklink /J \"{junctionPath}\" \"{targetDirectory}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using (var process = Process.Start(psi))
            {
                string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, $"mklink /J \"{junctionPath}\" \"{targetDirectory}\" failed: {output}");
            }
        }

        /// <summary>
        /// Centralized factory method to create symbolic links with backoff retry routines.
        /// </summary>
        private static void CreateDirectoryLinkWithRetry(string linkPath, string targetPath, Action additionalSetup = null)
        {
            const int ErrorPrivilegeNotHeld = 1314;

            Directory.CreateDirectory(targetPath);

            for (int i = 0; i < MaxFileSystemRetries; i++)
            {
                try
                {
                    Testing.Helper.CreateJunction(linkPath, targetPath);
                    additionalSetup?.Invoke();
                    return;
                }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) == ErrorPrivilegeNotHeld)
                {
                    return; // Skip test - Symlink creation unavailable on this runner (SeCreateSymbolicLinkPrivilege not held; enable Developer Mode or run elevated).
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (i == MaxFileSystemRetries - 1)
                    {
                        Assert.Fail($"Failed to establish a directory link from '{linkPath}' to '{targetPath}' after {MaxFileSystemRetries} attempts: {ex.Message}");
                    }

                    try { if (Directory.Exists(linkPath)) Directory.Delete(linkPath); } catch { }
                    Thread.Sleep(200 * (i + 1));
                }
            }
        }

        /// <summary>
        /// Centralized teardown: unlinks the directory link through <see cref="DeleteDirectoryLink"/>, which logs
        /// and swallows its own failures, then deletes the real target directory recursively, retrying that
        /// delete on I/O and access errors.
        /// </summary>
        private static void TeardownDirectoryLinkWithRetry(string linkPath, string targetPath)
        {
            for (int i = 0; i < MaxFileSystemRetries; i++)
            {
                try
                {
                    DeleteDirectoryLink(linkPath);

                    if (Directory.Exists(targetPath))
                    {
                        Directory.Delete(targetPath, true);
                    }
                    break;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (i == MaxFileSystemRetries - 1)
                    {
                        // Every call site runs this from a finally block, so a teardown
                        // failure must not hide the test result - same stance as Dispose().
                        Console.WriteLine($"Failed to tear down directory link '{linkPath}': {ex.Message}");
                        return;
                    }

                    Thread.Sleep(200 * (i + 1));
                }
            }
        }

        /// <summary>
        /// Safely removes a directory symbolic link or junction point without disturbing the target directory's contents.
        /// </summary>
        /// <param name="linkPath">The path of the directory link to remove.</param>
        private static void DeleteDirectoryLink(string linkPath)
        {
            if (!Directory.Exists(linkPath)) return;

            try
            {
                // In modern .NET, passing recursive: false to Delete() on a reparse point
                // safely unlinks it without deleting anything inside the targeted directory.
                Directory.Delete(linkPath, recursive: false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to cleanly unlink directory reparse point at '{linkPath}': {ex.Message}");
            }
        }

        #endregion
    }
}
