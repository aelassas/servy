using Moq;
using Servy.Core.Config;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Core.UnitTests.Logging;
using Servy.Core.Validation;
using Servy.Testing;
using System.IO;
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
    }
}
