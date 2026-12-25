using Servy.Manager.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Manager.UnitTests.Config
{
    /// <summary>
    /// Tests that the settings file shipped with Servy Manager, <c>App.config</c>, holds the documented defaults.
    /// </summary>
    public class ShippedSettingsTests
    {
        /// <summary>
        /// Verifies that the cap on paused console states is shipped with its default value (issue #8634).
        /// </summary>
        [Fact]
        public void ConsoleMaxPausedServices_IsShippedWithItsDefault()
        {
            // Arrange
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.config");

            // Act
            var values = XDocument.Load(file).Descendants("add")
                .Where(add => (string)add.Attribute("key") == nameof(IAppConfiguration.ConsoleMaxPausedServices))
                .Select(add => (string)add.Attribute("value"));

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
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.config");

            // Act
            var values = XDocument.Load(file).Descendants("add")
                .Where(add => (string)add.Attribute("key") == nameof(IAppConfiguration.PerformanceMaxCachedServices))
                .Select(add => (string)add.Attribute("value"));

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
            var file = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.config");

            // Act
            var values = XDocument.Load(file).Descendants("add")
                .Where(add => (string)add.Attribute("key") == nameof(IAppConfiguration.DependenciesMaxCachedServices))
                .Select(add => (string)add.Attribute("value"));

            // Assert
            Assert.Equal(AppConfig.DefaultDependenciesMaxCachedServices.ToString(), Assert.Single(values));
        }
    }
}
