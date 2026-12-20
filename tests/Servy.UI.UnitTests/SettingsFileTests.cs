using Newtonsoft.Json.Linq;

namespace Servy.UI.UnitTests
{
    /// <summary>
    /// Tests for <see cref="SettingsFile"/>, the one copy of the case-insensitive JSON settings write shared by
    /// <c>StartupCulture</c>, <c>ThemeManager</c> and the <c>PersistSetting</c> methods of both applications.
    /// </summary>
    public class SettingsFileTests : IDisposable
    {
        /// <summary>
        /// A private directory per test, so the staging-file check sees only what this test wrote.
        /// </summary>
        private readonly string _directory;

        /// <summary>
        /// Creates the private directory used by the test.
        /// </summary>
        public SettingsFileTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServySettingsFileTests_" + Guid.NewGuid().ToString("N"));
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
        public void SetValues_KeyStoredInAnotherCaseAndANewKey_ReplacesTheStoredSpellingAddsTheNewKeyAndKeepsTheOthers()
        {
            // Arrange: a hand-edited spelling of the key, which the case-insensitive configuration loader reads as the same key
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"mainWindowHeight\": \"600\", \"LogLevel\": \"DEBUG\"}");
            var settings = new[]
            {
                new KeyValuePair<string, string>("MainWindowHeight", "700"),
                new KeyValuePair<string, string>("Theme", "dark"),
            };

            // Act
            SettingsFile.SetValues(configPath, settings);

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            var height = Assert.Single(json.Properties(), p => string.Equals(p.Name, "MainWindowHeight", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("700", height.Value.Value<string>());
            Assert.Equal("dark", json.Value<string>("Theme"));
            Assert.Equal("DEBUG", json.Value<string>("LogLevel"));
            Assert.Equal(3, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void SetValueInAll_KeyStoredInAnotherCaseInBothFiles_ReplacesItInBothAndReportsNoFailure()
        {
            // Arrange: each application's file holds its own hand-edited spelling of the key
            var desktopPath = Path.Combine(_directory, "appsettings.desktop.json");
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(desktopPath, "{\"theme\": \"light\", \"LogLevel\": \"INFO\"}");
            File.WriteAllText(managerPath, "{\"THEME\": \"light\", \"RefreshIntervalInSeconds\": 7}");

            // Act
            var failures = SettingsFile.SetValueInAll(desktopPath, "Theme", "dark");

            // Assert
            Assert.Empty(failures);

            var desktop = JObject.Parse(File.ReadAllText(desktopPath));
            var desktopTheme = Assert.Single(desktop.Properties(), p => string.Equals(p.Name, "Theme", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("dark", desktopTheme.Value.Value<string>());
            Assert.Equal("INFO", desktop.Value<string>("LogLevel"));

            var manager = JObject.Parse(File.ReadAllText(managerPath));
            var managerTheme = Assert.Single(manager.Properties(), p => string.Equals(p.Name, "Theme", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("dark", managerTheme.Value.Value<string>());
            Assert.Equal(7, manager.Value<int>("RefreshIntervalInSeconds"));
        }

        /// <summary>
        /// Verifies that a null settings list is refused with the <see cref="ArgumentNullException"/> the XML doc
        /// promises, before anything is read or written.
        /// </summary>
        [Fact]
        public void SetValues_NullSettings_ThrowsArgumentNullExceptionAndCreatesNoFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");

            // Act
            var ex = Assert.Throws<ArgumentNullException>(() => SettingsFile.SetValues(configPath, null!));

            // Assert
            Assert.Equal("settings", ex.ParamName);
            Assert.False(File.Exists(configPath));
        }

        /// <summary>
        /// Verifies that an empty settings list still writes the file, as the remarks of
        /// <see cref="SettingsFile.SetValues"/> say, so a missing file becomes an empty JSON object.
        /// </summary>
        [Fact]
        public void SetValues_EmptySettingsAndNoFile_CreatesAnEmptyJsonObject()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");

            // Act
            SettingsFile.SetValues(configPath, Array.Empty<KeyValuePair<string, string>>());

            // Assert
            Assert.True(File.Exists(configPath));
            Assert.Empty(JObject.Parse(File.ReadAllText(configPath)).Properties());
        }
    }
}
