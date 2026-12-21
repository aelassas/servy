using Servy.Core.Resources;
using Servy.Testing;
using Xunit;

namespace Servy.Core.UnitTests.Localization
{
    // UseEnglish() changes the process-wide Strings.Culture, so no parallel test may read a Core string meanwhile
    [Collection(Logging.LoggerCollection.Name)]
    public class ResourceLanguageTests
    {
        private const string English = "An unexpected error occurred.";

        private static string ReadUnderChineseUiCulture()
        {
            using (new UiCultureScope("zh-CN"))
            {
                return Strings.Msg_UnexpectedError;
            }
        }

        [Fact]
        public void UseEnglish_ChineseUiCulture_KeepsTheCoreStringsInEnglishUntilFollowUiCultureIsCalled()
        {
            try
            {
                // Arrange: without the pin the translated satellite assembly answers under a Chinese UI culture
                ResourceLanguage.FollowUiCulture();
                var translated = ReadUnderChineseUiCulture();

                // Act
                ResourceLanguage.UseEnglish();
                var pinned = ReadUnderChineseUiCulture();
                ResourceLanguage.FollowUiCulture();
                var released = ReadUnderChineseUiCulture();

                // Assert
                Assert.NotEqual(English, translated);
                Assert.Equal(English, pinned);
                Assert.Equal(translated, released);
            }
            finally
            {
                ResourceLanguage.FollowUiCulture();
            }
        }

        [Theory]
        [InlineData("fr-FR")]
        [InlineData("de-DE")]
        [InlineData("es-ES")]
        [InlineData("ja-JP")]
        [InlineData("it-IT")]
        [InlineData("pt-PT")]
        [InlineData("pt-BR")]
        [InlineData("ko-KR")]
        [InlineData("zh-TW")]
        public void UseEnglish_TranslatedUiCulture_KeepsTheCoreStringsInEnglish(string cultureName)
        {
            using (new UiCultureScope(cultureName))
            {
                try
                {
                    // Arrange: without the pin the translated satellite assembly answers under that UI culture
                    ResourceLanguage.FollowUiCulture();
                    var translated = Strings.Msg_UnexpectedError;

                    // Act
                    ResourceLanguage.UseEnglish();
                    var pinned = Strings.Msg_UnexpectedError;

                    // Assert
                    Assert.NotEqual(English, translated);
                    Assert.Equal(English, pinned);
                }
                finally
                {
                    ResourceLanguage.FollowUiCulture();
                }
            }
        }
    }
}
