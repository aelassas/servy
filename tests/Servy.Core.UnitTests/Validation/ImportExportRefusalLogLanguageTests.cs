using Moq;
using Servy.Core.Config;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Core.Validation;
using Servy.Testing;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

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
            const string english = "Security Alert: Importing from UNC paths is prohibited to prevent malicious configuration injection.";

            using (new UiCultureScope("fr"))
            {
                // Act
                var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(@"\\server\share\config.json", FileMode.Open));

                // Assert
                Assert.False(result.IsValid);
                Assert.Equal(Strings.Msg_SecurityUncPathProhibited, result.ErrorMessage);
                Assert.NotEqual(english, result.ErrorMessage);
                Assert.Contains(english, log);
                Assert.DoesNotContain(result.ErrorMessage, log);
            }
        }

        [Fact]
        public void ValidatePathOnly_InvalidExtension_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            string path = Path.Combine(TempDirectory, "config.txt");
            const string english = "Security Alert: Invalid file type '.txt'. Only .json and .xml files are supported.";

            using (new UiCultureScope("fr"))
            {
                // Act
                var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(path, FileMode.Open));

                // Assert
                Assert.False(result.IsValid);
                Assert.Equal(string.Format(Strings.Msg_SecurityInvalidFileType, ".txt"), result.ErrorMessage);
                Assert.NotEqual(english, result.ErrorMessage);
                Assert.Contains(english, log);
                Assert.DoesNotContain(result.ErrorMessage, log);
            }
        }

        [Fact]
        public void ValidatePathSecurityAndSize_FileExceedsSizeLimit_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            string filePath = Path.Combine(TempDirectory, "huge.json");
            using (var fs = new FileStream(filePath, FileMode.CreateNew))
            {
                fs.SetLength(AppConfig.MaxConfigFileSizeBytes + 1); // no write IO, the tail reads as zeros
            }
            string englishTail = $"MB, which exceeds the maximum allowed size of {AppConfig.MaxConfigFileSizeMB} MB.";

            using (new UiCultureScope("fr"))
            {
                // Act
                var (result, log) = LogCapture.Run(() => ImportGuard.ValidatePathSecurityAndSize(filePath, out _));

                // Assert
                Assert.False(result.IsValid);
                Assert.Equal(PathSecurityFailureKind.InvalidArgument, result.FailureKind);
                Assert.DoesNotContain(englishTail, result.ErrorMessage);
                Assert.Contains("Configuration file '", log);
                Assert.Contains(englishTail, log);
                Assert.DoesNotContain(result.ErrorMessage, log);
            }
        }

        [Fact]
        public void TryValidate_PayloadExceedsLimit_UnderFrenchUi_ReturnsTheFrenchMessageAndLogsEnglish()
        {
            // Arrange
            var validator = new SmallLimitJsonServiceValidator(new Mock<IServiceValidationRules>().Object, 32);
            var oversized = new string('x', 33);

            using (new UiCultureScope("fr"))
            {
                // Act
                var (valid, log) = LogCapture.Run(() => validator.TryValidate(oversized, out var error) ? null : error);

                // Assert
                Assert.Equal(string.Format(Strings.Msg_ImportPayloadTooLarge, "JSON", AppConfig.MaxConfigFileSizeMB), valid);
                Assert.Contains("JSON import blocked: payload of 33 bytes exceeds 32.", log);
                Assert.DoesNotContain(valid, log);
            }
        }

        [Theory]
        [InlineData("unc-export")]
        // No "reserved" row on net48: .NET Framework expands a reserved device name to \\.\CON in Path.GetFullPath, so it is
        // refused by the UNC arm before the reserved-name arm is reached (see ValidatePathOnly_ReservedDeviceName_ReturnsFail).
        [InlineData("protected-import")]
        [InlineData("protected-export")]
        [InlineData("not-found")]
        public void ValidatePathOnly_OtherRefusalArms_UnderFrenchUi_LogTheEnglishOfTheReturnedResource(string arm)
        {
            // Arrange
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string missing = Path.Combine(TempDirectory, "missing.json");
            string path;
            FileMode mode;
            string english;
            switch (arm)
            {
                case "unc-export":
                    path = @"\\server\share\export.json";
                    mode = FileMode.OpenOrCreate;
                    english = "Security Alert: Exporting to UNC paths is prohibited to prevent configuration exfiltration.";
                    break;
                case "protected-import":
                    path = Path.Combine(windows, "servy-config.json");
                    mode = FileMode.Open;
                    english = $"Security Alert: The resolved path targets protected system directory '{windows}'. Import prohibited.";
                    break;
                case "protected-export":
                    path = Path.Combine(windows, "servy-config.json");
                    mode = FileMode.OpenOrCreate;
                    english = $"Security Alert: The resolved path targets protected system directory '{windows}'. Export prohibited.";
                    break;
                default:
                    path = missing;
                    mode = FileMode.Open;
                    english = $"File not found: {missing}";
                    break;
            }

            using (new UiCultureScope("fr"))
            {
                // Act
                var (result, log) = LogCapture.Run(() => PathSecurityGuard.ValidatePathOnly(path, mode));

                // Assert
                Assert.False(result.IsValid);
                Assert.NotEqual(english, result.ErrorMessage);
                Assert.Contains(english, log);
                Assert.DoesNotContain(result.ErrorMessage, log);
            }
        }

        [Fact]
        public void ValidatePath_SecondHardLink_UnderFrenchUi_LogsTheEnglishReasonInsideTheEnglishMessage()
        {
            // Arrange
            string filePath = Path.Combine(TempDirectory, "linked_export.json");
            string linkPath = Path.Combine(TempDirectory, "second_name.json");
            File.WriteAllText(filePath, "{}");
            if (!NativeTestMethods.CreateHardLink(linkPath, filePath, IntPtr.Zero))
            {
                // xUnit v2 has no Assert.Skip: return early when the volume refuses hard links
                return;
            }
            const string english = "Security Alert: Target file handle validation was rejected (the target file must have exactly one hard link).";

            using (new UiCultureScope("fr"))
            {
                // Act
                var (result, log) = LogCapture.Run(() =>
                {
                    var r = PathSecurityGuard.ValidatePath(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, out var stream);
                    if (stream != null)
                    {
                        stream.Dispose();
                    }
                    return r;
                });

                // Assert
                Assert.False(result.IsValid);
                Assert.NotEqual(english, result.ErrorMessage);
                Assert.Contains(english, log);
                Assert.DoesNotContain(result.ErrorMessage, log);
            }
        }
    }
}
