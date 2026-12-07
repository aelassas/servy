using Servy.Core.Helpers;
using Servy.Testing;
using Servy.UI.Helpers;
using System.Globalization;
using Xunit;

namespace Servy.UI.UnitTests.Helpers
{
    public class UiProcessHelperTests
    {
        [Theory]
        [InlineData("de", 12.46, "12,5%")]
        [InlineData("fr", 0.04, "0,0%")]
        [InlineData("en-US", 12.46, "12.5%")]
        public void FormatCpuUsage_UiCulture_WritesTheDecimalSeparatorOfTheUiLanguage(string culture, double cpuUsage, string expected)
        {
            // Arrange
            var helper = new UiProcessHelper();

            using (new UiCultureScope(culture))
            {
                // Act
                var result = helper.FormatCpuUsage(cpuUsage);

                // Assert
                Assert.Equal(expected, result);
            }
        }

        [Theory]
        [InlineData("de", 1536L, "1,5 KB")]
        [InlineData("es", 1610612736L, "1,5 GB")]
        [InlineData("en-US", 1536L, "1.5 KB")]
        public void FormatRamUsage_UiCulture_WritesTheDecimalSeparatorAndKeepsTheUnit(string culture, long ramUsage, string expected)
        {
            // Arrange
            var helper = new UiProcessHelper();

            using (new UiCultureScope(culture))
            {
                // Act
                var result = helper.FormatRamUsage(ramUsage);

                // Assert
                Assert.Equal(expected, result);
            }
        }

        [Fact]
        public void FormatRamUsage_GermanUi_CoreProcessHelperStaysInvariant()
        {
            // Arrange - the CLI and the logs use the Core helper, whose output must not follow the UI language
            var uiHelper = new UiProcessHelper();
            var coreHelper = new ProcessHelper();

            using (new UiCultureScope("de"))
            {
                // Act
                var uiText = uiHelper.FormatRamUsage(1536L);
                var coreText = coreHelper.FormatRamUsage(1536L);

                // Assert
                Assert.Equal("1,5 KB", uiText);
                Assert.Equal("1.5 KB", coreText);
            }
        }

        [Fact]
        public void FormatCpuUsage_UiCultureDiffersFromFormattingCulture_FollowsTheUiCulture()
        {
            // Arrange - CurrentCulture (regional format) is English, the display language is German
            var helper = new UiProcessHelper();
            var previous = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

                using (new UiCultureScope("de"))
                {
                    // Act
                    var result = helper.FormatCpuUsage(45.5);

                    // Assert
                    Assert.Equal("45,5%", result);
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }
    }
}
