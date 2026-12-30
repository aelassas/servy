using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using Servy.Manager.Config;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Manager.UnitTests.Config
{
    /// <summary>
    /// Tests that the settings file shipped with Servy Manager, <c>appsettings.manager.json</c>, holds the documented defaults,
    /// and that it and <c>appsettings.desktop.json</c> load with the JSON configuration provider the applications use and ship
    /// their boolean settings as JSON booleans.
    /// </summary>
    public class ShippedSettingsTests
    {
        /// <summary>
        /// Verifies that the shipped settings file loads with the JSON configuration provider the application uses, which
        /// rejects a duplicate key that <see cref="JObject"/> silently collapses (issue #8859).
        /// </summary>
        [Fact]
        public void ShippedManagerSettings_LoadWithTheApplicationProvider()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "appsettings.manager.json");

            // Act
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(file, optional: false, reloadOnChange: false)
                .Build();
            using var lifetime = configuration as IDisposable;

            // Assert
            Assert.Equal(AppConfig.DefaultConsoleMaxPausedServices.ToString(),
                configuration[nameof(IAppConfiguration.ConsoleMaxPausedServices)]);
        }

        /// <summary>
        /// Verifies that the settings file shipped with the Servy Desktop App loads with the JSON configuration provider the
        /// application uses, which rejects a key repeated in another letter case that <see cref="JObject"/> keeps as two keys (issue #8891).
        /// </summary>
        [Fact]
        public void ShippedDesktopSettings_LoadWithTheApplicationProvider()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy", "appsettings.desktop.json");

            // Act
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(file, optional: false, reloadOnChange: false)
                .Build();
            using var lifetime = configuration as IDisposable;

            // Assert
            Assert.True(bool.Parse(configuration["ShowInfoDialogs"]!));
        }

        /// <summary>
        /// Verifies that the cap on paused console states is shipped with its default value (issue #8634).
        /// </summary>
        [Fact]
        public void ConsoleMaxPausedServices_IsShippedWithItsDefault()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "appsettings.manager.json");

            // Act
            var values = JObject.Parse(File.ReadAllText(file)).Properties()
                .Where(property => property.Name == nameof(IAppConfiguration.ConsoleMaxPausedServices))
                .Select(property => property.Value.ToString());

            // Assert
            Assert.Equal(AppConfig.DefaultConsoleMaxPausedServices.ToString(), Assert.Single(values));
        }

        /// <summary>
        /// Verifies that the cap on kept performance graphs is shipped with its default value (issue #8641).
        /// </summary>
        [Fact]
        public void PerformanceMaxCachedServices_IsShippedWithItsDefault()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "appsettings.manager.json");

            // Act
            var values = JObject.Parse(File.ReadAllText(file)).Properties()
                .Where(property => property.Name == nameof(IAppConfiguration.PerformanceMaxCachedServices))
                .Select(property => property.Value.ToString());

            // Assert
            Assert.Equal(AppConfig.DefaultPerformanceMaxCachedServices.ToString(), Assert.Single(values));
        }

        /// <summary>
        /// Verifies that the cap on kept dependency tree expansion states is shipped with its default value (issue #8642).
        /// </summary>
        [Fact]
        public void DependenciesMaxCachedServices_IsShippedWithItsDefault()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "appsettings.manager.json");

            // Act
            var values = JObject.Parse(File.ReadAllText(file)).Properties()
                .Where(property => property.Name == nameof(IAppConfiguration.DependenciesMaxCachedServices))
                .Select(property => property.Value.ToString());

            // Assert
            Assert.Equal(AppConfig.DefaultDependenciesMaxCachedServices.ToString(), Assert.Single(values));
        }

        /// <summary>
        /// Verifies that a boolean setting of a shipped settings file is a JSON boolean with its default value, not a string
        /// (issue #8872).
        /// </summary>
        /// <param name="project">The folder of the project under <c>src</c>.</param>
        /// <param name="fileName">The name of the shipped settings file.</param>
        /// <param name="key">The name of the setting.</param>
        /// <param name="expected">The default value of the setting.</param>
        [Theory]
        [InlineData("Servy", "appsettings.desktop.json", "ShowInfoDialogs", true)]
        [InlineData("Servy.Manager", "appsettings.manager.json", "ShowInfoDialogs", true)]
        [InlineData("Servy.Manager", "appsettings.manager.json", "IsDisplayNameColumnMigrated", false)]
        public void ShippedBoolean_IsAJsonBooleanWithItsDefault(string project, string fileName, string key, bool expected)
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", project, fileName);

            // Act
            var token = JObject.Parse(File.ReadAllText(file))[key];

            // Assert
            Assert.NotNull(token);
            Assert.Equal(JTokenType.Boolean, token!.Type);
            Assert.Equal(expected, token.Value<bool>());
        }
    }
}
