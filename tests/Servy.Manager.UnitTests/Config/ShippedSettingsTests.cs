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
    }
}
