using Servy.Core.Config;
using Servy.Core.Native;
using Servy.Core.Resources;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Text;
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
        public void IsValidPath_VariousInputs_ReturnsExpected(string? path, bool expected)
        {
            // Arrange & Act
            var result = Helper.IsValidPath(path!);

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
        public void IsAbsolute_ShouldCorrectlyIdentifyPathTypes(string? input, bool expected)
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
        public void EnsureDirectoryExists_NullOrEmpty_DoesNotThrow(string? path)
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
        public void Quote_ShouldEscapeCorrectly(string? input, string expected)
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
        public void GetServiceExecutable_ReturnsTheQuotedTextOrTheFirstSpaceDelimitedToken(string commandLine, string? expected)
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
            string? commandLine = null;

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => Helper.GetServiceExecutable(commandLine!));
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
        public void EscapeArgs_ShouldEscapeCorrectly(string? input, string expected)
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
        public void EscapeBackslashes_ShouldEscapeCorrectly(string? input, string expected)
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
        public void ParseVersion_ReturnsExpectedVersion(string version, string? expectedVersionString)
        {
            // Arrange
            var expected = expectedVersionString != null ? Version.Parse(expectedVersionString) : null;

            // Act
            var result = Helper.ParseVersion(version);

            // Assert
            // System.Version implements Equals() and correctly compares Major, Minor, Build, etc.
            Assert.Equal(expected, result);
        }

        private string Run(string? tfm)
        {
            // Create a dynamic assembly so we can attach fake attributes
            var assemblyName = new AssemblyName("TestAsm_" + Guid.NewGuid());
            var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);

            var attrBuilder = tfm == null
                ? null
                : new CustomAttributeBuilder(
                    typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) })!,
                    new object[] { "BuiltWithFramework", tfm });

            if (attrBuilder != null)
                assemblyBuilder.SetCustomAttribute(attrBuilder);

            // Pass the freshly-built dynamic assembly explicitly so GetBuiltWithFramework
            // reads the BuiltWithFramework metadata from it instead of the executing assembly.
            return Helper.GetBuiltWithFramework(assemblyBuilder);
        }

        [Fact]
        public void GetBuiltWithFramework_AttributeMissing_ReturnsUnknown()
        {
            // Arrange & Act
            var result = Run(null);

            // Assert
            Assert.Equal("Unknown", result);
        }

        [Fact]
        public void GetBuiltWithFramework_TfmIsNull_ReturnsUnknown()
        {
            // Arrange & Act
            var result = Run((string?)null);

            // Assert
            Assert.Equal("Unknown", result);
        }

        [Theory]
        [InlineData("")]
        [InlineData("    ")]
        public void GetBuiltWithFramework_TfmEmptyOrWhitespace_ReturnsUnknown(string tfm)
        {
            // Arrange & Act
            var result = Run(tfm);

            // Assert
            Assert.Equal("Unknown", result);
        }

        [Fact]
        public void GetBuiltWithFramework_PlatformSuffix_IsRemoved()
        {
            // Arrange & Act
            var result = Run("net8.0-windows");

            // Assert
            Assert.Equal(".NET 8.0", result);
        }

        [Fact]
        public void GetBuiltWithFramework_PlainNetTfm_IsFormatted()
        {
            // Arrange & Act
            var result = Run("net8.0");

            // Assert
            Assert.Equal(".NET 8.0", result);
        }

        [Theory]
        [InlineData("netstandard2.0", ".NET Standard 2.0")]
        [InlineData("netcoreapp3.1", ".NET Core 3.1")]
        [InlineData("net48", ".NET Framework 4.8")]
        [InlineData("net472", ".NET Framework 4.7.2")]
        public void GetBuiltWithFramework_LegacyMonikers_AreFormatted(string tfm, string expected)
        {
            // Arrange & Act
            var result = Run(tfm);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void GetBuiltWithFramework_NotNetTfm_ReturnsRawValue()
        {
            // Arrange & Act
            var result = Run("random");

            // Assert
            Assert.Equal("random", result);
        }

        [Fact]
        public void GetBuiltWithFramework_DefaultsToExecutingAssembly()
        {
            // Arrange
            // Explicitly pass the production library assembly context to match what
            // Assembly.GetExecutingAssembly() resolves to internally inside the utility method.
            var coreLibraryAssembly = typeof(Helper).Assembly;
            string expectedFrameworkString = Helper.GetBuiltWithFramework(coreLibraryAssembly);

            // Act
            // Invoke the parameterless signature to execute the 'assembly ??=' internal fallback branch
            string actualFrameworkString = Helper.GetBuiltWithFramework();

            // Assert
            // Confirm the parameterless overload targets the core library assembly frame as its baseline
            Assert.Equal(expectedFrameworkString, actualFrameworkString);

            // Both sides are the same call, so pin the result against the "Unknown" fallback:
            // if the BuiltWithFramework metadata stops resolving, the equality alone stays green.
            Assert.NotEqual("Unknown", actualFrameworkString);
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
        public void IsReservedForServyHost_MatchesOnlyTheHostServiceName(string? name, bool expected)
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
        public void IsServiceNameValid_NullOrWhitespace_ReturnsValidationError(string? input)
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
        public void NormalizePath_NullOrWhiteSpace_ReturnsNull(string? input)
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
            Assert.False(result!.EndsWith(Path.DirectorySeparatorChar.ToString()));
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
            }, TestContext.Current.CancellationToken);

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
            }, TestContext.Current.CancellationToken);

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
                }, TestContext.Current.CancellationToken);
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
                }, TestContext.Current.CancellationToken);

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
                // but FileShare.None makes the File.Move onto targetPath fail.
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
                        }, TestContext.Current.CancellationToken);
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
                // externally observable signal that the first File.Move has been attempted. Attribute
                // access is exempt from share-mode checks, so it stays readable and writable through
                // the lock below - the existing FailedMove tests already rely on that.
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

                            // The attribute is cleared immediately before File.Move runs, so wait that
                            // first attempt out: the write has to be proven to succeed on a LATER pass.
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
                        }, TestContext.Current.CancellationToken);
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
        public void WriteFileAtomic_TransientIOExceptionOnMove_RetriesAndSucceeds()
        {
            // Arrange
            string targetPath = Path.Combine(_testRoot, "transient-io-sync.txt");
            File.WriteAllText(targetPath, "initial-content");
            int moveAttempts = 0;

            // The transient arm needs the overwrite move itself to fail with an IOException, which is a
            // sharing violation on the STAGING file - a handle no test can hold, because WriteFileAtomic
            // closes it microseconds before the move. The injected mover raises it deterministically and
            // then performs the real move, so a later attempt succeeds.
            void FlakyMove(string source, string destination)
            {
                moveAttempts++;
                if (moveAttempts == 1)
                {
                    throw new IOException("The process cannot access the file because it is being used by another process.");
                }

                File.Move(source, destination, overwrite: true);
            }

            // Act
            Helper.WriteFileAtomic(targetPath, (Stream stream) =>
            {
                using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    writer.Write("new-content");
                }
            }, FlakyMove, TestContext.Current.CancellationToken);

            // Assert
            // Two attempts, not one: the first IOException was swallowed by the transient retry arm rather
            // than escaping, and the second pass of the loop is what wrote the file.
            Assert.Equal(2, moveAttempts);
            Assert.Equal("new-content", File.ReadAllText(targetPath));
        }

        [Fact]
        public void WriteFileAtomic_IOExceptionOnEveryMove_GivesUpAfterTheRetryBudget()
        {
            // Arrange
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;

            void AlwaysFailingMove(string source, string destination)
            {
                moveAttempts++;

                // A loop that never gives up must fail this test, not hang the run: past the budget the
                // mover throws a type the transient arm does not catch.
                if (moveAttempts > AppConfig.WriteFileAtomicMaxRetries + 2)
                {
                    throw new InvalidOperationException("The retry budget was exceeded.");
                }

                throw new IOException("The process cannot access the file because it is being used by another process.");
            }

            // Act
            Assert.Throws<IOException>(() =>
                Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                {
                    using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                    {
                        writer.Write("new-content");
                    }
                }, AlwaysFailingMove, TestContext.Current.CancellationToken));

            // Assert
            // The first attempt plus WriteFileAtomicMaxRetries retries, then the IOException itself escapes.
            Assert.Equal(AppConfig.WriteFileAtomicMaxRetries + 1, moveAttempts);
            Assert.Equal("original-content", File.ReadAllText(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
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
                }, TestContext.Current.CancellationToken));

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
                        using var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true);
                        writer.Write("new-content");
                    }, TestContext.Current.CancellationToken);
                });
            }

            // Assert: the original was never moved aside, so it is still there untouched.
            Assert.Equal("original-content", File.ReadAllText(targetPath));

            // No "*.tmp" may be left behind: the finally block removes the staging file, and the backup
            // the fallback names with the same suffix is never created here, because the move-aside is blocked.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        [Fact]
        public void WriteFileAtomic_HardenedTargetFallback_MoveAsideSucceeds_ReplacesTargetAndRemovesBackup()
        {
            // Arrange: the target itself is NOT locked, so only the direct overwrite is denied. That is the
            // hardened-ACL shape the fallback exists for, and it is the one the blocked-move-aside test above
            // cannot reach: here File.Move(path, backup) succeeds and the staging file is moved in.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            // Act
            Helper.WriteFileAtomic(targetPath, (Stream stream) =>
            {
                using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    writer.Write("new-content");
                }
            }, DeniedMove, TestContext.Current.CancellationToken);

            // Assert
            // One attempt only: the fallback completed the replacement itself, so the loop broke without
            // falling through to a retry.
            Assert.Equal(1, moveAttempts);
            Assert.Equal("new-content", File.ReadAllText(targetPath));

            // The backup is named with the same ".{hex}.tmp" suffix as the staging file, so a skipped
            // File.Delete(backup) shows up here as a leftover copy of the original.
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public void WriteFileAtomic_HardenedTargetFallback_SecondMoveFails_RestoresOriginalBeforeRetry()
        {
            // Arrange: the direct overwrite is denied, and the staging file is held the way an AV scanner holds
            // it, for the first pass only. So the fallback moves the original aside, its own File.Move(tmp, path)
            // hits the sharing violation, and the restore arm has to put the original back before the retry.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;
            string? contentSeenOnRetry = null;
            FileStream? stagingLock = null;

            void Move(string source, string destination)
            {
                moveAttempts++;
                if (moveAttempts == 1)
                {
                    stagingLock = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                    throw new UnauthorizedAccessException("Access to the path is denied.");
                }

                // Second pass: whatever the restore left at the destination is what this reads. Without the
                // restore the original is still sitting at the backup path and this reads null.
                contentSeenOnRetry = File.Exists(destination) ? File.ReadAllText(destination) : null;
                stagingLock!.Dispose();
                File.Move(source, destination, overwrite: true);
            }

            try
            {
                // Act
                Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                {
                    using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                    {
                        writer.Write("new-content");
                    }
                }, Move, TestContext.Current.CancellationToken);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            // Two attempts: the fallback's failure was handled by the retry arm rather than escaping.
            Assert.Equal(2, moveAttempts);

            // This is the whole of the restore: it is what keeps the original from being lost when the
            // move-aside succeeds and the move-in does not.
            Assert.Equal("original-content", contentSeenOnRetry);
            Assert.Equal("new-content", File.ReadAllText(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public void WriteFileAtomic_HardenedTargetFallback_RetriesExhaustedAfterMoveAside_RestoresOriginal()
        {
            // Arrange: every direct overwrite is denied, and the staging file stays locked for the whole call,
            // so each fallback pass moves the original aside, fails to move the staging file in, and must restore.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;
            string? stagingPath = null;
            FileStream? stagingLock = null;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                stagingPath = source;
                stagingLock ??= new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            try
            {
                // Act
                var ex = Assert.Throws<AggregateException>(() =>
                    Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                    {
                        using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                        {
                            writer.Write("new-content");
                        }
                    }, DeniedMove, TestContext.Current.CancellationToken));

                // Assert
                // Every pass took the fallback, and the last one threw instead of retrying again.
                Assert.Equal(AppConfig.WriteFileAtomicMaxRetries + 1, moveAttempts);
                // The display message names each cause once: the short resource, then the two causes AggregateException appends
                Assert.Equal(
                    string.Format(Strings.Msg_ReplaceHardenedFileFailedShort, targetPath)
                        + " (" + ex.InnerExceptions[0].Message + ")"
                        + " (" + ex.InnerExceptions[1].Message + ")",
                    ex.Message);

                // The log reads the English text, whatever the display language
                Assert.Equal(
                    $"Failed to replace hardened file '{targetPath}'. Direct move failed ({ex.InnerExceptions[0].Message}) and fallback move failed ({ex.InnerExceptions[1].Message}).",
                    ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            // The restore runs before the retries-exhausted throw, so the original is back at the target
            // rather than stranded at its backup path. This is #7154's "a move that keeps failing".
            Assert.True(File.Exists(targetPath), "The original was left at its backup path when the retries ran out.");
            Assert.Equal("original-content", File.ReadAllText(targetPath));

            // The only leftover ".tmp" is the staging file this test held open, never a backup copy.
            Assert.Equal(new[] { stagingPath! }, Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public void WriteFileAtomic_HardenedTargetFallback_CancelledDuringBackOff_RestoresOriginal()
        {
            // Arrange: the first pass moves the original aside and fails its move-in. The token is cancelled
            // inside that pass, so the back-off wait returns at once and the call leaves through the cancellation.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            int moveAttempts = 0;
            string? stagingPath = null;
            FileStream? stagingLock = null;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                stagingPath = source;
                stagingLock ??= new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                cts.Cancel();
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            try
            {
                // Act
                Assert.ThrowsAny<OperationCanceledException>(() =>
                    Helper.WriteFileAtomic(targetPath, (Stream stream) =>
                    {
                        using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                        {
                            writer.Write("new-content");
                        }
                    }, DeniedMove, cts.Token));

                // Assert
                // One pass only: the cancellation in the back-off ended the call, not a further retry.
                Assert.Equal(1, moveAttempts);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            // The restore runs before the back-off, so the cancellation cannot strand the original.
            // This is #7154's "a cancellation during the back-off".
            Assert.True(File.Exists(targetPath), "The original was left at its backup path when the back-off was cancelled.");
            Assert.Equal("original-content", File.ReadAllText(targetPath));
            Assert.Equal(new[] { stagingPath! }, Directory.GetFiles(tempDir, "*.tmp"));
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
            }, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(File.Exists(targetPath));

            string result;
            using (StreamReader reader = new StreamReader(targetPath))
            {
                result = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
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
            }, TestContext.Current.CancellationToken);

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
                }, TestContext.Current.CancellationToken);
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
                }, TestContext.Current.CancellationToken);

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
                // but FileShare.None makes the File.Move onto targetPath fail.
                using (var lockStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    // Act & Assert
                    await Assert.ThrowsAnyAsync<Exception>(async () =>
                    {
                        await Helper.WriteFileAtomicAsync(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                        {
                            byte[] data = Encoding.UTF8.GetBytes("unreachable-content");
                            await stream.WriteAsync(data, 0, data.Length, cancellationToken);
                        }, TestContext.Current.CancellationToken);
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
                // externally observable signal that the first File.Move has been attempted. Attribute
                // access is exempt from share-mode checks, so it stays readable and writable through
                // the lock below - the existing FailedMove tests already rely on that.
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

                            // The attribute is cleared immediately before File.Move runs, so wait that
                            // first attempt out: the write has to be proven to succeed on a LATER pass.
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
                        }, TestContext.Current.CancellationToken);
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
        public async Task WriteFileAtomicCore_TransientIOExceptionOnMove_RetriesAndSucceeds()
        {
            // Arrange: the asynchronous twin of the synchronous case above. WriteFileAtomicCore carries its
            // own copy of the retry loop, so its transient arm needs its own witness.
            string targetPath = Path.Combine(_testRoot, "transient-io-async.txt");
            File.WriteAllText(targetPath, "initial-content");
            int moveAttempts = 0;

            void FlakyMove(string source, string destination)
            {
                moveAttempts++;
                if (moveAttempts == 1)
                {
                    throw new IOException("The process cannot access the file because it is being used by another process.");
                }

                File.Move(source, destination, overwrite: true);
            }

            // Act
            await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
            {
                byte[] payload = Encoding.UTF8.GetBytes("new-content");
                await stream.WriteAsync(payload, cancellationToken);
            }, FlakyMove, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(2, moveAttempts);
            Assert.Equal("new-content", File.ReadAllText(targetPath));
        }

        [Fact]
        public async Task WriteFileAtomicCore_IOExceptionOnEveryMove_GivesUpAfterTheRetryBudget()
        {
            // Arrange: the asynchronous twin of the synchronous case above. WriteFileAtomicCore carries its
            // own copy of the retry filter, so its budget needs its own witness.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;

            void AlwaysFailingMove(string source, string destination)
            {
                moveAttempts++;
                if (moveAttempts > AppConfig.WriteFileAtomicMaxRetries + 2)
                {
                    throw new InvalidOperationException("The retry budget was exceeded.");
                }

                throw new IOException("The process cannot access the file because it is being used by another process.");
            }

            // Act
            await Assert.ThrowsAsync<IOException>(async () =>
                await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                {
                    byte[] payload = Encoding.UTF8.GetBytes("new-content");
                    await stream.WriteAsync(payload, cancellationToken);
                }, AlwaysFailingMove, TestContext.Current.CancellationToken));

            // Assert
            Assert.Equal(AppConfig.WriteFileAtomicMaxRetries + 1, moveAttempts);
            Assert.Equal("original-content", File.ReadAllText(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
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
                }, TestContext.Current.CancellationToken));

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
                    }, TestContext.Current.CancellationToken);
                });
            }

            // Assert: the original was never moved aside, so it is still there untouched.
            Assert.Equal("original-content", File.ReadAllText(targetPath));

            // No "*.tmp" may be left behind: the finally block removes the staging file, and the backup
            // the fallback names with the same suffix is never created here, because the move-aside is blocked.
            var leftovers = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftovers);
        }

        [Fact]
        public async Task WriteFileAtomicCore_HardenedTargetFallback_MoveAsideSucceeds_ReplacesTargetAndRemovesBackup()
        {
            // Arrange: the asynchronous twin of the synchronous case above. WriteFileAtomicCore carries its own
            // copy of the fallback, so its success path needs its own witness.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            // Act
            await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
            {
                byte[] payload = Encoding.UTF8.GetBytes("new-content");
                await stream.WriteAsync(payload, cancellationToken);
            }, DeniedMove, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(1, moveAttempts);
            Assert.Equal("new-content", File.ReadAllText(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public async Task WriteFileAtomicCore_HardenedTargetFallback_SecondMoveFails_RestoresOriginalBeforeRetry()
        {
            // Arrange: the asynchronous twin of the restore case above. WriteFileAtomicCore has its own copy of
            // the restore arm, so deleting that copy alone would otherwise leave the suite green.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;
            string? contentSeenOnRetry = null;
            FileStream? stagingLock = null;

            void Move(string source, string destination)
            {
                moveAttempts++;
                if (moveAttempts == 1)
                {
                    stagingLock = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                    throw new UnauthorizedAccessException("Access to the path is denied.");
                }

                contentSeenOnRetry = File.Exists(destination) ? File.ReadAllText(destination) : null;
                stagingLock!.Dispose();
                File.Move(source, destination, overwrite: true);
            }

            try
            {
                // Act
                await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                {
                    byte[] payload = Encoding.UTF8.GetBytes("new-content");
                    await stream.WriteAsync(payload, cancellationToken);
                }, Move, TestContext.Current.CancellationToken);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            Assert.Equal(2, moveAttempts);
            Assert.Equal("original-content", contentSeenOnRetry);
            Assert.Equal("new-content", File.ReadAllText(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public async Task WriteFileAtomicCore_HardenedTargetFallback_RetriesExhaustedAfterMoveAside_RestoresOriginal()
        {
            // Arrange: the asynchronous twin of the retries-exhausted case above. WriteFileAtomicCore carries
            // its own copy of the restore arm, so deleting that copy alone would otherwise leave the suite green.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            int moveAttempts = 0;
            string? stagingPath = null;
            FileStream? stagingLock = null;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                stagingPath = source;
                stagingLock ??= new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            try
            {
                // Act
                var ex = await Assert.ThrowsAsync<AggregateException>(async () =>
                    await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                    {
                        byte[] payload = Encoding.UTF8.GetBytes("new-content");
                        await stream.WriteAsync(payload, cancellationToken);
                    }, DeniedMove, TestContext.Current.CancellationToken));

                // Assert
                Assert.Equal(AppConfig.WriteFileAtomicMaxRetries + 1, moveAttempts);
                // The display message names each cause once: the short resource, then the two causes AggregateException appends
                Assert.Equal(
                    string.Format(Strings.Msg_ReplaceHardenedFileFailedShort, targetPath)
                        + " (" + ex.InnerExceptions[0].Message + ")"
                        + " (" + ex.InnerExceptions[1].Message + ")",
                    ex.Message);

                // The log reads the English text, whatever the display language
                Assert.Equal(
                    $"Failed to replace hardened file '{targetPath}'. Direct move failed ({ex.InnerExceptions[0].Message}) and fallback move failed ({ex.InnerExceptions[1].Message}).",
                    ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            Assert.True(File.Exists(targetPath), "The original was left at its backup path when the retries ran out.");
            Assert.Equal("original-content", File.ReadAllText(targetPath));
            Assert.Equal(new[] { stagingPath! }, Directory.GetFiles(tempDir, "*.tmp"));
        }

        [Fact]
        public async Task WriteFileAtomicCore_HardenedTargetFallback_CancelledDuringBackOff_RestoresOriginal()
        {
            // Arrange: the asynchronous twin of the cancelled-back-off case above. Task.Delay observes the
            // cancelled token, so the call leaves through TaskCanceledException after a single fallback pass.
            string tempDir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string targetPath = Path.Combine(tempDir, "target.txt");
            File.WriteAllText(targetPath, "original-content");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            int moveAttempts = 0;
            string? stagingPath = null;
            FileStream? stagingLock = null;

            void DeniedMove(string source, string destination)
            {
                moveAttempts++;
                stagingPath = source;
                stagingLock ??= new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None);
                cts.Cancel();
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }

            try
            {
                // Act
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    await Helper.WriteFileAtomicCore(targetPath, async (Stream stream, CancellationToken cancellationToken) =>
                    {
                        byte[] payload = Encoding.UTF8.GetBytes("new-content");
                        await stream.WriteAsync(payload, cancellationToken);
                    }, DeniedMove, cts.Token));

                // Assert
                Assert.Equal(1, moveAttempts);
            }
            finally
            {
                stagingLock?.Dispose();
            }

            // Assert
            Assert.True(File.Exists(targetPath), "The original was left at its backup path when the back-off was cancelled.");
            Assert.Equal("original-content", File.ReadAllText(targetPath));
            Assert.Equal(new[] { stagingPath! }, Directory.GetFiles(tempDir, "*.tmp"));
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
        public void HasAncestorReparsePoint_WhenJunctionPrintNameIsSpoofedVolumeGuid_ReturnsTrue()
        {
            // Arrange
            string realDir = Path.Combine(_testRoot, "RealDirForSpoof");
            Directory.CreateDirectory(realDir);
            string spoofedJunction = Path.Combine(_testRoot, "SpoofedJunction");

            // Create a junction where the substitute name points to realDir,
            // but the print name is artificially spoofed as a Volume GUID.
            CreateJunctionWithSpoofedPrintName(spoofedJunction, realDir, @"Volume{00000000-0000-0000-0000-000000000000}\");

            try
            {
                string targetPath = Path.Combine(spoofedJunction, "test.log");

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetPath);

                // Assert
                // GetVolumeNameForVolumeMountPoint resolves via substitute name, refusing
                // the spoofed print name and returning true for reparse point detection.
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(spoofedJunction, realDir);
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenAncestorIsPlainJunction_ReturnsTrue()
        {
            // Arrange
            // A junction whose print name is its own target, so nothing about it is spoofed:
            // this is the ordinary IO_REPARSE_TAG_MOUNT_POINT shape the three symlink-backed
            // tests above never create.
            string realDir = Path.Combine(_testRoot, "RealDirForJunction");
            string plainJunction = Path.Combine(_testRoot, "PlainJunction");
            CreateJunctionWithSpoofedPrintName(plainJunction, realDir, Path.GetFullPath(realDir));

            try
            {
                string targetPath = Path.Combine(plainJunction, "test.log");

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetPath);

                // Assert
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(plainJunction, realDir);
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
            CreateJunctionWithSpoofedPrintName(linkDir, realDir, Path.GetFullPath(realDir));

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
            CreateJunctionWithSpoofedPrintName(linkDir, realDir, Path.GetFullPath(realDir));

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
        public void HasAncestorReparsePoint_WhenAncestorIsNonLinkReparsePoint_ReturnsTrue()
        {
            // Arrange
            // A third-party reparse tag: the directory carries the ReparsePoint attribute, but
            // DirectoryInfo.LinkTarget is null (it is only populated for symlink and mount point
            // tags), so only the attribute operand of the guard can make it return true.
            string tagged = Path.Combine(_testRoot, "ThirdPartyReparse");
            CreateDirectoryWithThirdPartyReparseTag(tagged);

            try
            {
                var info = new DirectoryInfo(tagged);
                Assert.Null(info.LinkTarget);
                Assert.Equal(FileAttributes.ReparsePoint, info.Attributes & FileAttributes.ReparsePoint);

                string targetPath = Path.Combine(tagged, "test.log");

                // Act
                bool result = Helper.HasAncestorReparsePoint(targetPath);

                // Assert
                Assert.True(result);
            }
            finally
            {
                TeardownDirectoryLinkWithRetry(tagged, Path.Combine(_testRoot, "ThirdPartyReparseUnused"));
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenAncestorIsVolumeMountPoint_ReturnsFalse()
        {
            // Arrange: mount the temp directory's own volume on an empty folder under _testRoot, so
            // the ancestor really is a reparse point. A plain directory has a null LinkTarget and
            // would take the ordinary walk, which is the same case as
            // HasAncestorReparsePoint_WhenStandardLocalPath_ReturnsFalse and never reaches the
            // IsVolumeMountPoint exemption this test is named for.
            string mountDir = Path.Combine(_testRoot, "VolumeMountPoint");
            Directory.CreateDirectory(mountDir);

            string volumeRoot = Path.GetPathRoot(_testRoot)!;
            string volumeName = RunMountvol($"{volumeRoot} /L").Trim();
            if (!volumeName.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Skip($"mountvol did not report a volume GUID path for '{volumeRoot}': '{volumeName}'.");
            }

            RunMountvol($"\"{mountDir}\" {volumeName}");
            try
            {
                if ((new DirectoryInfo(mountDir).Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    Assert.Skip("mountvol could not mount the volume on this runner (not elevated?).");
                }

                // Act
                bool result = Helper.HasAncestorReparsePoint(Path.Combine(mountDir, "sub", "test.log"));

                // Assert
                // Branch Covered: the IsVolumeMountPoint exemption skips the reparse
                // check for the mounted volume, so the walk reaches the plain ancestors and returns
                // false.
                Assert.False(result);
            }
            finally
            {
                RunMountvol($"\"{mountDir}\" /D");
            }
        }

        [Fact]
        public void HasAncestorReparsePoint_WhenPathIsDriveRoot_ReturnsFalse()
        {
            // Arrange: a drive-root path has no parent directory, so Path.GetDirectoryName
            // returns null. GetPathRoot keeps this portable across whatever drive the temp
            // directory sits on instead of hardcoding a drive letter.
            string driveRoot = Path.GetPathRoot(_testRoot)!;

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
        /// Creates or opens a file or I/O device.
        /// </summary>
        /// <param name="lpFileName">The name of the file or device to be created or opened.</param>
        /// <param name="dwDesiredAccess">The requested access to the file or device.</param>
        /// <param name="dwShareMode">The requested sharing mode of the file or device.</param>
        /// <param name="lpSecurityAttributes">A pointer to a SECURITY_ATTRIBUTES structure, or <see cref="IntPtr.Zero"/>.</param>
        /// <param name="dwCreationDisposition">An action to take on a file or device that exists or does not exist.</param>
        /// <param name="dwFlagsAndAttributes">The file or device attributes and flags.</param>
        /// <param name="hTemplateFile">A valid handle to a template file with the GENERIC_READ access right, or <see cref="IntPtr.Zero"/>.</param>
        /// <returns>An open handle to the specified file or device if successful; otherwise, <see cref="Servy.Core.Native.NativeMethods.INVALID_HANDLE_VALUE"/>.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        /// <summary>
        /// Sends a control code directly to a specified device driver, causing the corresponding device to perform the corresponding operation.
        /// </summary>
        /// <param name="hDevice">A handle to the device on which the operation is to be performed.</param>
        /// <param name="dwIoControlCode">The control code for the operation.</param>
        /// <param name="inBuffer">A pointer to the input buffer that contains the data required to perform the operation.</param>
        /// <param name="nInBufferSize">The size of the input buffer, in bytes.</param>
        /// <param name="outBuffer">A pointer to the output buffer that is to receive the data returned by the operation.</param>
        /// <param name="nOutBufferSize">The size of the output buffer, in bytes.</param>
        /// <param name="lpBytesReturned">A variable that receives the size of the data stored in the output buffer, in bytes.</param>
        /// <param name="lpOverlapped">A pointer to an OVERLAPPED structure, or <see cref="IntPtr.Zero"/>.</param>
        /// <returns><see langword="true"/> if the operation succeeds; otherwise, <see langword="false"/>.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            byte[] inBuffer,
            uint nInBufferSize,
            IntPtr outBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        /// <summary>
        /// Closes an open object handle.
        /// </summary>
        /// <param name="hObject">A valid handle to an open object.</param>
        /// <returns><see langword="true"/> if the function succeeds; otherwise, <see langword="false"/>.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        /// <summary>
        /// Requests write access to an object.
        /// </summary>
        private const uint GENERIC_WRITE = 0x40000000;

        /// <summary>
        /// Enables subsequent open operations on an object to request read access.
        /// </summary>
        private const uint FILE_SHARE_READ = 0x00000001;

        /// <summary>
        /// Enables subsequent open operations on an object to request write access.
        /// </summary>
        private const uint FILE_SHARE_WRITE = 0x00000002;

        /// <summary>
        /// Opens a file or device only if it exists.
        /// </summary>
        private const uint OPEN_EXISTING = 3;

        /// <summary>
        /// Flag indicating that file opening should operate on the reparse point itself rather than its target.
        /// </summary>
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

        /// <summary>
        /// Flag required to open a handle to a directory for backup/restore operations or reparse point modification.
        /// </summary>
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

        /// <summary>
        /// File system control code used to set a reparse point on a file or directory.
        /// </summary>
        private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;

        /// <summary>
        /// Reparse tag identifying mount points and directory junctions.
        /// </summary>
        private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

        /// <summary>
        /// Creates a junction point on disk with an arbitrary, spoofed print name to test reparse point spoofing mitigations.
        /// </summary>
        /// <param name="junctionPath">The directory path where the junction point should be established.</param>
        /// <param name="targetDirectory">The actual target directory path the junction should resolve to via its substitute name.</param>
        /// <param name="spoofedPrintName">An arbitrary, artificially assigned print name payload used to test resolution guards.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when opening the junction handle or invoking <c>DeviceIoControl</c> with <c>FSCTL_SET_REPARSE_POINT</c> fails.
        /// </exception>
        private static void CreateJunctionWithSpoofedPrintName(string junctionPath, string targetDirectory, string spoofedPrintName)
        {
            Directory.CreateDirectory(junctionPath);
            Directory.CreateDirectory(targetDirectory);

            string substituteName = @"\??\" + Path.GetFullPath(targetDirectory);

            byte[] subBytes = Encoding.Unicode.GetBytes(substituteName);
            byte[] printBytes = Encoding.Unicode.GetBytes(spoofedPrintName);

            ushort subLen = (ushort)subBytes.Length;
            ushort printLen = (ushort)printBytes.Length;

            // ReparseDataLength excludes the 8-byte header (added to the buffer size below): Offsets (8) + SubName (subLen + 2 NUL) + PrintName (printLen + 2 NUL)
            ushort dataLength = (ushort)(8 + subLen + 2 + printLen + 2);
            byte[] buffer = new byte[8 + dataLength];

            // IO_REPARSE_TAG_MOUNT_POINT
            BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buffer, 0);
            BitConverter.GetBytes(dataLength).CopyTo(buffer, 4);

            ushort subOffset = 0;
            ushort printOffset = (ushort)(subLen + 2);

            BitConverter.GetBytes(subOffset).CopyTo(buffer, 8);
            BitConverter.GetBytes(subLen).CopyTo(buffer, 10);
            BitConverter.GetBytes(printOffset).CopyTo(buffer, 12);
            BitConverter.GetBytes(printLen).CopyTo(buffer, 14);

            Array.Copy(subBytes, 0, buffer, 16 + subOffset, subLen);
            Array.Copy(printBytes, 0, buffer, 16 + printOffset, printLen);

            IntPtr handle = CreateFile(
                junctionPath,
                GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                throw new InvalidOperationException($"CreateFile failed for junction path '{junctionPath}': {Marshal.GetLastWin32Error()}");
            }

            try
            {
                bool success = DeviceIoControl(
                    handle,
                    FSCTL_SET_REPARSE_POINT,
                    buffer,
                    (uint)buffer.Length,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero);

                if (!success)
                {
                    throw new InvalidOperationException($"DeviceIoControl FSCTL_SET_REPARSE_POINT failed: {Marshal.GetLastWin32Error()}");
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        /// <summary>
        /// Creates a directory and tags it with a third-party (non-Microsoft) reparse point, so the
        /// directory carries <see cref="FileAttributes.ReparsePoint"/> while
        /// <see cref="FileSystemInfo.LinkTarget"/> stays <see langword="null"/>.
        /// </summary>
        /// <param name="path">The directory to create and tag.</param>
        /// <remarks>
        /// The buffer is a <c>REPARSE_GUID_DATA_BUFFER</c>-sized block: tag, data length, reserved, GUID, then
        /// the payload. The data length field counts the payload only: measured on the GitHub runners, NTFS
        /// rejects a length that also counts the GUID (<c>ERROR_INVALID_REPARSE_DATA</c>, 4392) and accepts
        /// this one. The test is skipped when the runner refuses the tag anyway.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when opening the directory handle fails.</exception>
        private static void CreateDirectoryWithThirdPartyReparseTag(string path)
        {
            // Bit 31 (0x80000000) clear: not a Microsoft tag. Bit 29 (0x20000000) clear: not a name surrogate, so no link semantics.
            const uint thirdPartyTag = 0x00000BAD;
            byte[] payload = { 0x01, 0x02, 0x03, 0x04 };

            Directory.CreateDirectory(path);

            // Header (tag 4 + length 2 + reserved 2) + GUID (16) + payload; the length field covers the payload only.
            byte[] buffer = new byte[24 + payload.Length];
            BitConverter.GetBytes(thirdPartyTag).CopyTo(buffer, 0);
            BitConverter.GetBytes((ushort)payload.Length).CopyTo(buffer, 4);
            Guid.NewGuid().ToByteArray().CopyTo(buffer, 8);
            payload.CopyTo(buffer, 24);

            IntPtr handle = CreateFile(
                path,
                GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                throw new InvalidOperationException($"CreateFile failed for directory '{path}': {Marshal.GetLastWin32Error()}");
            }

            try
            {
                bool success = DeviceIoControl(
                    handle,
                    FSCTL_SET_REPARSE_POINT,
                    buffer,
                    (uint)buffer.Length,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero);

                if (!success)
                {
                    int error = Marshal.GetLastWin32Error();
                    CloseHandle(handle);
                    handle = IntPtr.Zero;
                    try { Directory.Delete(path); } catch { }
                    Assert.Skip($"FSCTL_SET_REPARSE_POINT refused a third-party tag on this runner: {error}");
                }
            }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    CloseHandle(handle);
                }
            }
        }

        /// <summary>
        /// Runs <c>mountvol.exe</c> with the supplied arguments and returns what it wrote to standard
        /// output, so a volume mount point can be created, inspected and removed from a test.
        /// </summary>
        /// <param name="arguments">The arguments to pass to <c>mountvol.exe</c>.</param>
        /// <returns>The tool's standard output.</returns>
        /// <remarks>
        /// The executable is resolved from <see cref="Environment.SystemDirectory"/> rather than by
        /// bare name, so the test never picks up a <c>mountvol</c> that happens to sit earlier on PATH.
        /// </remarks>
        private static string RunMountvol(string arguments)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mountvol.exe"), arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var process = Process.Start(psi)!)
            {
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return output;
            }
        }

        /// <summary>
        /// Centralized factory method to create symbolic links with backoff retry routines.
        /// </summary>
        private static void CreateDirectoryLinkWithRetry(string linkPath, string targetPath, Action? additionalSetup = null)
        {
            const int ErrorPrivilegeNotHeld = 1314;

            Directory.CreateDirectory(targetPath);

            for (int i = 0; i < MaxFileSystemRetries; i++)
            {
                try
                {
                    Directory.CreateSymbolicLink(linkPath, targetPath);
                    additionalSetup?.Invoke();
                    return;
                }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) == ErrorPrivilegeNotHeld)
                {
                    Assert.Skip("Symlink creation unavailable on this runner (SeCreateSymbolicLinkPrivilege not held; enable Developer Mode or run elevated).");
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
