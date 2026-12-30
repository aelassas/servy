using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Servy.UI.UnitTests
{
    /// <summary>
    /// Tests for <see cref="SettingsFile"/>, the one copy of the case-insensitive JSON settings write shared by
    /// <c>StartupCulture</c>, <c>ThemeManager</c>, <c>InfoDialogSettings</c> and the <c>PersistSetting</c> methods of
    /// both applications, including its conversion of boolean settings stored as strings.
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
        /// Verifies that the overload that sets string and boolean keys names the null list it was given, and writes
        /// nothing (issue #8897).
        /// </summary>
        [Fact]
        public void SetValues_NullStringOrBooleanSettings_ThrowsArgumentNullExceptionAndCreatesNoFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");

            // Act
            var noSettings = Assert.Throws<ArgumentNullException>(() =>
                SettingsFile.SetValues(configPath, null!, Array.Empty<KeyValuePair<string, bool>>()));
            var noBooleans = Assert.Throws<ArgumentNullException>(() =>
                SettingsFile.SetValues(configPath, Array.Empty<KeyValuePair<string, string>>(), null!));

            // Assert
            Assert.Equal("settings", noSettings.ParamName);
            Assert.Equal("booleanSettings", noBooleans.ParamName);
            Assert.False(File.Exists(configPath));
        }

        /// <summary>
        /// Verifies that an empty settings list still writes the file, as the remarks of
        /// <see cref="SettingsFile.SetValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> say, so a missing file becomes an empty JSON object.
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

        [Fact]
        public void SetBooleanValue_KeyStoredAsAString_ReplacesItWithAJsonBooleanAndKeepsTheOthers()
        {
            // Arrange: the string spelling earlier versions wrote
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"isDisplayNameColumnMigrated\": \"false\", \"LogLevel\": \"DEBUG\"}");

            // Act
            SettingsFile.SetBooleanValue(configPath, "IsDisplayNameColumnMigrated", true);

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            var migrated = Assert.Single(json.Properties(), p => string.Equals(p.Name, "IsDisplayNameColumnMigrated", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(JTokenType.Boolean, migrated.Value.Type);
            Assert.True(migrated.Value.Value<bool>());
            Assert.Equal("DEBUG", json.Value<string>("LogLevel"));
            Assert.Equal(2, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void SetBooleanValue_False_ReplacesAStoredTrueStringWithJsonFalse()
        {
            // Arrange: the string spelling of the opposite value
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"IsDisplayNameColumnMigrated\": \"true\"}");

            // Act
            SettingsFile.SetBooleanValue(configPath, "IsDisplayNameColumnMigrated", false);

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["IsDisplayNameColumnMigrated"]!.Type);
            Assert.False(json.Value<bool>("IsDisplayNameColumnMigrated"));
        }

        [Fact]
        public void ConvertBooleanStrings_TrueAndFalseStrings_RewritesThemAsJsonBooleansAndLeavesEveryOtherValue()
        {
            // Arrange: two listed keys stored as strings (one in another case and with whitespace), a listed key that is
            // not a boolean, and an unlisted key that holds a boolean string
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath,
                "{\"ShowInfoDialogs\": \"false\", \"isDisplayNameColumnMigrated\": \" TRUE \", \"Theme\": \"dark\", \"Language\": \"true\"}");

            // Act
            var converted = SettingsFile.ConvertBooleanStrings(configPath, new[] { "ShowInfoDialogs", "IsDisplayNameColumnMigrated", "Theme" });

            // Assert
            Assert.Equal(new[] { "ShowInfoDialogs", "isDisplayNameColumnMigrated" }, converted);
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["ShowInfoDialogs"]!.Type);
            Assert.False(json.Value<bool>("ShowInfoDialogs"));
            Assert.Equal(JTokenType.Boolean, json["isDisplayNameColumnMigrated"]!.Type);
            Assert.True(json.Value<bool>("isDisplayNameColumnMigrated"));
            Assert.Equal(JTokenType.String, json["Theme"]!.Type);
            Assert.Equal("dark", json.Value<string>("Theme"));
            Assert.Equal(JTokenType.String, json["Language"]!.Type);
            Assert.Equal("true", json.Value<string>("Language"));
            Assert.Equal(4, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanStrings_ValuesAlreadyJsonBooleansOrMissing_DoesNotRewriteTheFile()
        {
            // Arrange: compact formatting, which any rewrite would replace with the indented layout
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string content = "{\"ShowInfoDialogs\":false,\"LogLevel\":\"INFO\"}";
            File.WriteAllText(configPath, content);

            // Act
            var converted = SettingsFile.ConvertBooleanStrings(configPath, new[] { "ShowInfoDialogs", "IsDisplayNameColumnMigrated" });

            // Assert
            Assert.Empty(converted);
            Assert.Equal(content, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanStrings_MissingFile_ConvertsNothingAndCreatesNoFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");

            // Act
            var converted = SettingsFile.ConvertBooleanStrings(configPath, new[] { "ShowInfoDialogs" });

            // Assert
            Assert.Empty(converted);
            Assert.False(File.Exists(configPath));
        }

        [Fact]
        public void ConvertBooleanStrings_InvalidArguments_ThrowBeforeMissingFileCheck()
        {
            // Arrange: a settings file that does not exist
            var configPath = Path.Combine(_directory, "appsettings.manager.json");

            // Act
            var badPath = Record.Exception(() => SettingsFile.ConvertBooleanStrings("  ", new[] { "ShowInfoDialogs" }));
            var badKeys = Record.Exception(() => SettingsFile.ConvertBooleanStrings(configPath, null!));

            // Assert
            Assert.Equal("configPath", Assert.IsType<ArgumentException>(badPath).ParamName);
            Assert.Equal("keys", Assert.IsType<ArgumentNullException>(badKeys).ParamName);
            Assert.Empty(Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanStrings_UnrelatedIsoTimestampString_KeepsItExactlyAsWritten()
        {
            // Arrange: a key the conversion does not list, holding a timestamp with an offset and milliseconds, which date
            // parsing would rewrite as another spelling of the same instant
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"ShowInfoDialogs\":\"false\",\"ImportedAt\":\"2026-03-01T10:20:30.000+05:30\"}");

            // Act
            var converted = SettingsFile.ConvertBooleanStrings(configPath, new[] { "ShowInfoDialogs" });

            // Assert: the raw file text, so no date conversion happens in the assertion either
            Assert.Equal(new[] { "ShowInfoDialogs" }, converted);
            var text = File.ReadAllText(configPath);
            Assert.Contains("\"ImportedAt\": \"2026-03-01T10:20:30.000+05:30\"", text);
            Assert.Contains("\"ShowInfoDialogs\": false", text);
        }

        [Fact]
        public void SetValues_UnrelatedIsoTimestampString_KeepsItExactlyAsWritten()
        {
            // Arrange: a key the write does not set, holding a timestamp with an offset and milliseconds, which date
            // parsing would rewrite as another spelling of the same instant
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            File.WriteAllText(configPath, "{\"Theme\":\"light\",\"ImportedAt\":\"2026-03-01T10:20:30.000+05:30\"}");

            // Act
            SettingsFile.SetValues(configPath, new[] { new KeyValuePair<string, string>("Theme", "dark") });

            // Assert: the raw file text, so no date conversion happens in the assertion either
            var text = File.ReadAllText(configPath);
            Assert.Contains("\"ImportedAt\": \"2026-03-01T10:20:30.000+05:30\"", text);
            Assert.Contains("\"Theme\": \"dark\"", text);
        }

        [Fact]
        public void SetValues_ContentAfterTheJsonObject_ThrowsJsonReaderExceptionAndLeavesTheFileUntouched()
        {
            // Arrange: a second value after the settings object, which is not a comment
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            const string content = "{\"Theme\":\"light\"} {\"Theme\":\"dark\"}";
            File.WriteAllText(configPath, content);

            // Act
            var ex = Record.Exception(() => SettingsFile.SetValues(configPath, new[] { new KeyValuePair<string, string>("Language", "fr") }));

            // Assert
            Assert.IsType<JsonReaderException>(ex);
            Assert.Equal(content, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Theory]
        [InlineData(" /* note */", true)]
        [InlineData(" /* note */ {}", false)]
        public void SetValues_AfterAComment_StillChecksForMoreContent(string suffix, bool valid)
        {
            // Arrange: a trailing comment is accepted, but what follows it is still read
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            var content = "{\"Theme\":\"light\"}" + suffix;
            File.WriteAllText(configPath, content);
            var settings = new[] { new KeyValuePair<string, string>("Theme", "dark") };

            // Act
            var ex = Record.Exception(() => SettingsFile.SetValues(configPath, settings));

            // Assert
            if (valid)
            {
                Assert.Null(ex);
                Assert.Equal("dark", JObject.Parse(File.ReadAllText(configPath)).Value<string>("Theme"));
            }
            else
            {
                Assert.IsType<JsonReaderException>(ex);
                Assert.Equal(content, File.ReadAllText(configPath));
            }
        }
    }
}
