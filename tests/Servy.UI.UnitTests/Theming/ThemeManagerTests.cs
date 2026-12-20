using Newtonsoft.Json.Linq;
using Servy.UI.Theming;

namespace Servy.UI.UnitTests.Theming
{
    [Collection("StaticLogger")]
    public class ThemeManagerTests : IDisposable
    {
        private readonly string _directory;
        private readonly string _configPath;

        public ThemeManagerTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServyThemeManagerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _configPath = Path.Combine(_directory, "appsettings.desktop.json");
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary directory
            }
        }

        [Theory]
        [InlineData(null, AppTheme.System)]
        [InlineData("", AppTheme.System)]
        [InlineData("   ", AppTheme.System)]
        [InlineData("system", AppTheme.System)]
        [InlineData("SYSTEM", AppTheme.System)]
        [InlineData(" Light ", AppTheme.Light)]
        [InlineData("DARK", AppTheme.Dark)]
        [InlineData("sepia", AppTheme.System)]
        public void Parse_ReturnsTheMatchingThemeAndFallsBackToSystem(string? value, AppTheme expected)
        {
            // Act
            var actual = ThemeManager.Parse(value);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(AppTheme.System, "system")]
        [InlineData(AppTheme.Light, "light")]
        [InlineData(AppTheme.Dark, "dark")]
        public void Serialize_RoundTripsThroughParse(AppTheme theme, string expected)
        {
            // Act
            var serialized = ThemeManager.Serialize(theme);

            // Assert
            Assert.Equal(expected, serialized);
            Assert.Equal(theme, ThemeManager.Parse(serialized));
        }

        [Fact]
        public void ReadTheme_MissingFile_ReturnsSystem()
        {
            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
        }

        [Theory]
        [InlineData("{\"Theme\": \"dark\"}", AppTheme.Dark)]
        [InlineData("{\"theme\": \"light\"}", AppTheme.Light)]
        [InlineData("{\"THEME\": \"System\"}", AppTheme.System)]
        [InlineData("{\"Theme\": \"sepia\"}", AppTheme.System)]
        [InlineData("{\"Theme\": 7}", AppTheme.System)]
        [InlineData("{\"LogLevel\": \"INFO\"}", AppTheme.System)]
        [InlineData("{ this is not json", AppTheme.System)]
        public void ReadTheme_FileContent_ReadsTheKeyInAnyCasingAndNeverThrows(string content, AppTheme expected)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(expected, theme);
        }

        [Fact]
        public void ReadTheme_UnknownValue_RecordsItForTheWarningLog()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"Theme\": \"sepia\"}");

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Equal("sepia", ThemeManager.LastUnknownValue);
        }

        [Theory]
        [InlineData("{\"Theme\": 7}", "7")]
        [InlineData("{\"Theme\": true}", "True")]
        public void ReadTheme_NonStringValue_RecordsItForTheWarningLog(string content, string expected)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Equal(expected, ThemeManager.LastUnknownValue);
        }

        [Theory]
        [InlineData("{\"Theme\": \"dark\"}")]
        [InlineData("{\"LogLevel\": \"INFO\"}")]
        [InlineData(null)]
        public void ReadTheme_AfterAnUnknownValue_AcceptedOrAbsentValueClearsLastUnknownValue(string? nextContent)
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"Theme\": \"sepia\"}");
            ThemeManager.ReadTheme(_configPath);
            Assert.Equal("sepia", ThemeManager.LastUnknownValue);
            if (nextContent == null)
            {
                File.Delete(_configPath);
            }
            else
            {
                File.WriteAllText(_configPath, nextContent);
            }

            // Act
            ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Null(ThemeManager.LastUnknownValue);
        }

        [Fact]
        public void WriteTheme_ExistingFile_StoresTheThemeKeepsOtherKeysAndLeavesNoStagingFile()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"DEBUG\", \"Theme\": \"light\"}");

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.Dark);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            Assert.Equal("dark", json.Value<string>("Theme"));
            Assert.Equal("DEBUG", json.Value<string>("LogLevel"));
            Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(_configPath));
            Assert.Equal(new[] { _configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void WriteTheme_KeyStoredInAnotherCasing_ReplacesItInsteadOfAddingASecondKey()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"theme\": \"light\"}");

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.Dark);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            var property = Assert.Single(json.Properties(), property => property.Name.Equals("Theme", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("dark", property.Value.Value<string>());
        }

        [Fact]
        public void WriteTheme_ExistingFileIsNotValidJson_ThrowsAndLeavesTheFileAsItIs()
        {
            // Arrange
            const string torn = "{\"Theme\": \"li";
            File.WriteAllText(_configPath, torn);

            // Act & Assert
            Assert.ThrowsAny<Exception>(() => ThemeManager.WriteTheme(_configPath, AppTheme.Dark));
            Assert.Equal(torn, File.ReadAllText(_configPath));
        }

        [Fact]
        public void WriteThemeToAll_WritesBothApplicationsFilesAndKeepsTheirOtherKeys()
        {
            // Arrange
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            File.WriteAllText(managerPath, "{\"RefreshIntervalInSeconds\": 7}");

            // Act
            var failures = ThemeManager.WriteThemeToAll(_configPath, AppTheme.Dark);

            // Assert
            Assert.Empty(failures);
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("Theme"));
            Assert.Equal("INFO", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("LogLevel"));
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(managerPath)).Value<string>("Theme"));
            Assert.Equal(7, JObject.Parse(File.ReadAllText(managerPath)).Value<int>("RefreshIntervalInSeconds"));
        }

        [Fact]
        public void WriteThemeToAll_OtherApplicationsFileIsInvalid_StillStoresOwnThemeAndReportsFailure()
        {
            // Arrange
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(managerPath, "{ this is not json");

            // Act
            var failures = ThemeManager.WriteThemeToAll(_configPath, AppTheme.Light);

            // Assert
            Assert.Equal(AppTheme.Light, ThemeManager.ReadTheme(_configPath));
            Assert.Single(failures);
            Assert.StartsWith("appsettings.manager.json: ", failures[0]);
            Assert.Equal("{ this is not json", File.ReadAllText(managerPath));
        }
    }
}
