using Servy.Manager.Resources;
using System.Globalization;
using Xunit;

namespace Servy.Manager.UnitTests.Localization
{
    public class SatelliteResourcesTests
    {
        [Theory]
        [InlineData("Menu_Language")]
        [InlineData("Automation_LanguageSystemMenuItem_HelpText")]
        [InlineData("Automation_LanguageMenu_HelpText")]
        public void ResourceManager_ChineseCulture_LoadsTheTranslationFromTheSatelliteAssembly(string key)
        {
            // Arrange
            var chinese = CultureInfo.GetCultureInfo("zh-CN");

            // Act
            var english = Strings.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            var translated = Strings.ResourceManager.GetString(key, chinese);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(english));
            Assert.False(string.IsNullOrWhiteSpace(translated));
            Assert.NotEqual(english, translated);
        }

        [Theory]
        [InlineData("fr", "fr-CA", "Menu_Language")]
        [InlineData("fr", "fr-CA", "Automation_LanguageMenu_HelpText")]
        [InlineData("de", "de-CH", "Menu_Language")]
        [InlineData("de", "de-CH", "Automation_LanguageMenu_HelpText")]
        [InlineData("es", "es-419", "Menu_Language")]
        [InlineData("es", "es-419", "Automation_LanguageMenu_HelpText")]
        [InlineData("ja", "ja-JP", "Menu_Language")]
        [InlineData("ja", "ja-JP", "Automation_LanguageMenu_HelpText")]
        [InlineData("it", "it-CH", "Menu_Language")]
        [InlineData("it", "it-CH", "Automation_LanguageMenu_HelpText")]
        [InlineData("ko", "ko-KR", "Menu_Language")]
        [InlineData("ko", "ko-KR", "Automation_LanguageMenu_HelpText")]
        public void ResourceManager_TranslatedCulture_LoadsTheTranslationFromTheSatelliteAssembly(string neutralName, string regionalName, string key)
        {
            // Arrange: a regional culture of the language falls back to the satellite of its neutral culture
            var neutral = CultureInfo.GetCultureInfo(neutralName);
            var regional = CultureInfo.GetCultureInfo(regionalName);

            // Act
            var english = Strings.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            var translated = Strings.ResourceManager.GetString(key, neutral);
            var regionalText = Strings.ResourceManager.GetString(key, regional);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(english));
            Assert.False(string.IsNullOrWhiteSpace(translated));
            Assert.NotEqual(english, translated);
            Assert.Equal(translated, regionalText);
        }

        [Theory]
        [InlineData("Automation_LanguageMenu_HelpText")]
        [InlineData("Automation_LanguageSystemMenuItem_HelpText")]
        public void ResourceManager_PortugueseCultures_LoadTheirOwnTranslationsFromTheirSatelliteAssemblies(string key)
        {
            // Arrange: Portuguese has one satellite per region, so pt-PT and pt-BR each load their own text
            var european = CultureInfo.GetCultureInfo("pt-PT");
            var brazilian = CultureInfo.GetCultureInfo("pt-BR");

            // Act
            var english = Strings.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            var europeanText = Strings.ResourceManager.GetString(key, european);
            var brazilianText = Strings.ResourceManager.GetString(key, brazilian);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(english));
            Assert.False(string.IsNullOrWhiteSpace(europeanText));
            Assert.False(string.IsNullOrWhiteSpace(brazilianText));
            Assert.NotEqual(english, europeanText);
            Assert.NotEqual(english, brazilianText);
            Assert.NotEqual(europeanText, brazilianText);
        }

        [Theory]
        [InlineData("Automation_LanguageMenu_HelpText")]
        [InlineData("Automation_LanguageSystemMenuItem_HelpText")]
        public void ResourceManager_TraditionalChineseCulture_LoadsItsOwnTranslationFromItsSatelliteAssembly(string key)
        {
            // Arrange: zh-TW has its own satellite, distinct from the zh-CN one
            var traditional = CultureInfo.GetCultureInfo("zh-TW");
            var simplified = CultureInfo.GetCultureInfo("zh-CN");

            // Act
            var english = Strings.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            var traditionalText = Strings.ResourceManager.GetString(key, traditional);
            var simplifiedText = Strings.ResourceManager.GetString(key, simplified);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(english));
            Assert.False(string.IsNullOrWhiteSpace(traditionalText));
            Assert.NotEqual(english, traditionalText);
            Assert.NotEqual(simplifiedText, traditionalText);
        }

        [Fact]
        public void ResourceManager_UntranslatedCulture_FallsBackToTheEnglishText()
        {
            // Arrange
            var russian = CultureInfo.GetCultureInfo("ru-RU");

            // Act
            var english = Strings.ResourceManager.GetString("Menu_Language", CultureInfo.InvariantCulture);
            var fallback = Strings.ResourceManager.GetString("Menu_Language", russian);

            // Assert
            Assert.Equal("Language", english);
            Assert.Equal(english, fallback);
        }
    }
}
