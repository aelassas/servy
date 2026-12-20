using Moq;
using Servy.Core.Config;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Core.Validation;
using Servy.Testing;
using System.Runtime.InteropServices;

namespace Servy.Core.UnitTests.Validation
{
    /// <summary>
    /// Pins the rule that an import or export refusal is returned in the display language but written to the
    /// log in English (#8497). Every test runs under a French UI, because under English the two texts are identical.
    /// </summary>
    [Collection(LoggerCollection.Name)] // the refusals are asserted through the static Logger
    public class ImportExportRefusalLogLanguageTests : TempDirectoryTestBase
    {
        /// <summary>
        /// A <see cref="JsonServiceValidator"/> with a small payload limit, so the size arm is reached without a 10 MB string.
        /// </summary>
        private sealed class SmallLimitJsonServiceValidator : JsonServiceValidator
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="SmallLimitJsonServiceValidator"/> class.
            /// </summary>
            /// <param name="rules">The validation rules passed to the base validator.</param>
            /// <param name="maxPayloadBytes">The payload limit, in UTF-8 bytes.</param>
            public SmallLimitJsonServiceValidator(IServiceValidationRules rules, long maxPayloadBytes)
                : base(rules)
            {
                MaxPayloadBytes = maxPayloadBytes;
            }

            /// <summary>
            /// Gets the payload limit, in UTF-8 bytes, that this validator enforces.
            /// </summary>
            protected override long MaxPayloadBytes { get; }
        }

        /// <summary>
        /// Native helpers used to build the hard-link fixture.
        /// </summary>
        private static class NativeTestMethods
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
        }

        [Fact]
        public void ValidatePathOnly_UncImportPath_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            const string english = "Security Alert: Importing from UNC paths is prohibited to prevent malicious configuration injection.";

            // Act
            var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(@"\\server\share\config.json", FileMode.Open));

            // Assert
            Assert.False(result.IsValid);
            Assert.Equal(Strings.Msg_SecurityUncPathProhibited, result.ErrorMessage);
            Assert.NotEqual(english, result.ErrorMessage);
            Assert.Contains(english, log);
            Assert.DoesNotContain(result.ErrorMessage!, log);
        }

        [Fact]
        public void ValidatePathOnly_InvalidExtension_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string path = Path.Combine(TempDirectory, "config.txt");
            const string english = "Security Alert: Invalid file type '.txt'. Only .json and .xml files are supported.";

            // Act
            var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(path, FileMode.Open));

            // Assert
            Assert.False(result.IsValid);
            Assert.Equal(string.Format(Strings.Msg_SecurityInvalidFileType, ".txt"), result.ErrorMessage);
            Assert.NotEqual(english, result.ErrorMessage);
            Assert.Contains(english, log);
            Assert.DoesNotContain(result.ErrorMessage!, log);
        }

        [Fact]
        public void ValidatePathSecurityAndSize_FileExceedsSizeLimit_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string filePath = Path.Combine(TempDirectory, "huge.json");
            using (var fs = new FileStream(filePath, FileMode.CreateNew))
            {
                fs.SetLength(AppConfig.MaxConfigFileSizeBytes + 1); // no write IO, the tail reads as zeros
            }
            string englishTail = $"MB, which exceeds the maximum allowed size of {AppConfig.MaxConfigFileSizeMB} MB.";

            // Act
            var (result, log) = LogCapture.Run(() => ImportGuard.ValidatePathSecurityAndSize(filePath, out _));

            // Assert
            Assert.False(result.IsValid);
            Assert.Equal(PathSecurityFailureKind.InvalidArgument, result.FailureKind);
            Assert.DoesNotContain(englishTail, result.ErrorMessage);
            Assert.Contains("Configuration file '", log);
            Assert.Contains(englishTail, log);
            Assert.DoesNotContain(result.ErrorMessage!, log);
        }

        [Fact]
        public void TryValidate_PayloadExceedsLimit_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            var validator = new SmallLimitJsonServiceValidator(new Mock<IServiceValidationRules>().Object, 32);
            var oversized = new string('x', 33);

            // Act
            var (valid, log) = LogCapture.Run(() => validator.TryValidate(oversized, out var error) ? null : error);

            // Assert
            Assert.Equal(string.Format(Strings.Msg_ImportPayloadTooLarge, "JSON", AppConfig.MaxConfigFileSizeMB), valid);
            Assert.Contains("JSON import blocked: payload of 33 bytes exceeds 32.", log);
            Assert.DoesNotContain(valid!, log);
        }

        [Theory]
        [InlineData("unc-export")]
        [InlineData("reserved")]
        [InlineData("protected-import")]
        [InlineData("protected-export")]
        [InlineData("not-found")]
        public void ValidatePathOnly_OtherRefusalArms_UnderFrenchUi_LogTheEnglishOfTheReturnedResource(string arm)
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string missing = Path.Combine(TempDirectory, "missing.json");
            (string path, FileMode mode, string english) = arm switch
            {
                "unc-export" => (@"\\server\share\export.json", FileMode.OpenOrCreate,
                    "Security Alert: Exporting to UNC paths is prohibited to prevent configuration exfiltration."),
                "reserved" => (Path.Combine(TempDirectory, "CON.json"), FileMode.Open,
                    "Security Alert: 'CON' is a reserved Windows device name and cannot be used."),
                "protected-import" => (Path.Combine(windows, "servy-config.json"), FileMode.Open,
                    $"Security Alert: The resolved path targets protected system directory '{windows}'. Import prohibited."),
                "protected-export" => (Path.Combine(windows, "servy-config.json"), FileMode.OpenOrCreate,
                    $"Security Alert: The resolved path targets protected system directory '{windows}'. Export prohibited."),
                _ => (missing, FileMode.Open, $"File not found: {missing}"),
            };

            // Act
            var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(path, mode));

            // Assert
            Assert.False(result.IsValid);
            Assert.NotEqual(english, result.ErrorMessage);
            Assert.Contains(english, log);
            Assert.DoesNotContain(result.ErrorMessage!, log);
        }

        [Fact]
        public void ValidatePath_SecondHardLink_UnderFrenchUi_LogsTheEnglishReasonInsideTheEnglishMessage()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string filePath = Path.Combine(TempDirectory, "linked_export.json");
            string linkPath = Path.Combine(TempDirectory, "second_name.json");
            File.WriteAllText(filePath, "{}");
            if (!NativeTestMethods.CreateHardLink(linkPath, filePath, IntPtr.Zero))
            {
                Assert.Skip($"Failed to create a hard link. Win32 Error: {Marshal.GetLastWin32Error()}");
            }
            const string english = "Security Alert: Target file handle validation was rejected (the target file must have exactly one hard link).";

            // Act
            var (result, log) = LogCapture.Run(() =>
            {
                var r = PathSecurityGuard.ValidatePath(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, out var stream);
                stream?.Dispose();
                return r;
            });

            // Assert
            Assert.False(result.IsValid);
            Assert.NotEqual(english, result.ErrorMessage);
            Assert.Contains(english, log);
            Assert.DoesNotContain(result.ErrorMessage!, log);
        }

        [Fact]
        public void ValidatePathOnly_InvalidPath_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string invalidPath = new string(Path.GetInvalidPathChars());
            const string english = "The specified path is invalid.: ";

            // Act
            var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(invalidPath, FileMode.Open));

            // Assert
            Assert.False(result.IsValid);
            Assert.Equal(PathSecurityFailureKind.InvalidArgument, result.FailureKind);
            Assert.StartsWith(Strings.Msg_InvalidPath + ": ", result.ErrorMessage);
            Assert.NotEqual(english, Strings.Msg_InvalidPath + ": ");
            Assert.Contains(english, log);
            Assert.DoesNotContain(Strings.Msg_InvalidPath, log);
        }

        [Fact]
        public void ValidatePath_OpenFails_UnderFrenchUi_LogsTheEnglishTemplate()
        {
            // Arrange
            using var french = new UiCultureScope("fr");
            string filePath = Path.Combine(TempDirectory, "held_export.json");
            File.WriteAllText(filePath, "{}");
            const string englishPrefix = "Security Alert: Target file handle validation was rejected (";
            string frenchFormat = Strings.Msg_SecurityHandleValidationFailed;
            string frenchPrefix = frenchFormat.Substring(0, frenchFormat.IndexOf("{0}", StringComparison.Ordinal));
            FileStream? stream = null;

            // Act
            var (result, log) = LogCapture.Run(() =>
            {
                using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    return PathSecurityGuard.ValidatePath(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, out stream);
                }
            });

            // Assert
            // The premise is the sharing violation. If this runner let the open through, the catch arm was
            // never entered, so skip rather than pass for a reason this test is not about.
            string errorMessage = result.ErrorMessage ?? string.Empty;
            if (stream != null || !errorMessage.StartsWith(frenchPrefix, StringComparison.Ordinal))
            {
                stream?.Dispose();
                Assert.Skip($"The FileShare.None open over a held file did not fail on this runner. Actual: {errorMessage}");
            }

            Assert.False(result.IsValid);
            Assert.NotEqual(englishPrefix, frenchPrefix);
            Assert.Contains(englishPrefix, log);
            Assert.DoesNotContain(frenchPrefix, log);
        }
    }
}
