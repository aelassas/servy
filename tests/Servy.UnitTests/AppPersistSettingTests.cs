using Newtonsoft.Json.Linq;
using Servy.Testing;

namespace Servy.UnitTests
{
    /// <summary>
    /// Tests for <c>App.PersistSetting(string, string, string)</c>, the internal seam that writes a setting such as
    /// the persisted <c>MainWindowHeight</c> into the Desktop App's JSON configuration file through <c>Helper.WriteFileAtomic</c>.
    /// </summary>
    public class AppPersistSettingTests : IDisposable
    {
        /// <summary>
        /// A private directory per test, so the staging-file check sees only what this test wrote.
        /// </summary>
        private readonly string _directory;

        /// <summary>
        /// Creates the private directory used by the test.
        /// </summary>
        public AppPersistSettingTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServyDesktopPersistSetting_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        /// <summary>
        /// Deletes the private directory and everything in it.
        /// </summary>
        public void Dispose()
        {
            try { Directory.Delete(_directory, true); } catch { /* best effort */ }
        }

        [Fact]
        public void PersistSetting_ExistingFile_UpdatesKeyKeepsOtherKeysAndLeavesNoStagingFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            File.WriteAllText(configPath, "{\"Language\": \"fr\", \"MainWindowHeight\": \"700\"}");

            // Act
            TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", "812.5");

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal("812.5", json.Value<string>("MainWindowHeight"));
            Assert.Equal("fr", json.Value<string>("Language"));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_ExistingKeyInAnotherCase_ReplacesItAndAddsNoSecondProperty()
        {
            // Arrange: a hand-edited spelling of the key, which the case-insensitive configuration loader reads as the same key
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            File.WriteAllText(configPath, "{\"Language\": \"fr\", \"mainWindowHeight\": \"600\"}");

            // Act
            TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", "700");

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            var height = Assert.Single(json.Properties(), p => string.Equals(p.Name, "MainWindowHeight", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("700", height.Value.Value<string>());
            Assert.Equal("fr", json.Value<string>("Language"));
            Assert.Equal(2, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_ExistingFileIsNotValidJson_DoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            const string torn = "{\"Language\": \"fr\", \"MainWindowHei";
            File.WriteAllText(configPath, torn);

            // Act
            TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", "812.5");

            // Assert
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }
    }
}
