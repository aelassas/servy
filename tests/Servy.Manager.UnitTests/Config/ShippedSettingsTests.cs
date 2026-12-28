using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using Servy.Manager.Config;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Manager.UnitTests.Config
{
    /// <summary>
    /// Tests that the settings file shipped with Servy Manager, <c>appsettings.manager.json</c>, holds the documented defaults.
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
    }
}
