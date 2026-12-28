using Newtonsoft.Json.Linq;
using Servy.Testing;
using Servy.UI.Services;
using System.Text;

namespace Servy.UnitTests
{
    /// <summary>
    /// Tests for <c>App.PersistSetting(string, string, string)</c>, the internal seam that writes a setting such as
    /// the persisted <c>MainWindowHeight</c> into the Desktop App's JSON configuration file through <c>Helper.WriteFileAtomic</c>,
    /// and for <c>App.ConvertBooleanSettings(string)</c>, which converts the <c>ShowInfoDialogs</c> string earlier
    /// versions wrote to a JSON boolean at startup.
    /// </summary>
    [Collection(LogCaptureCollection.Name)]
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
            Assert.Equal(JTokenType.String, json["MainWindowHeight"]!.Type);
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
            Assert.Equal(JTokenType.String, height.Value.Type);
            Assert.Equal("700", height.Value.Value<string>());
            Assert.Equal("fr", json.Value<string>("Language"));
            Assert.Equal(2, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_MissingFile_CreatesUtf8FileWithoutBomAndLeavesNoStagingFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");

            // Act
            TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", "812.5");

            // Assert
            var bytes = File.ReadAllBytes(configPath);
            Assert.NotEmpty(bytes);
            Assert.NotEqual(0xEF, bytes[0]);
            var json = JObject.Parse(Encoding.UTF8.GetString(bytes));
            Assert.Equal(JTokenType.String, json["MainWindowHeight"]!.Type);
            Assert.Equal("812.5", json.Value<string>("MainWindowHeight"));
            Assert.Single(json.Properties());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_ExistingFileIsNotValidJson_LogsAWarningDoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            const string torn = "{\"Language\": \"fr\", \"MainWindowHei";
            File.WriteAllText(configPath, torn);

            // Act
            var log = LogCapture.Run(() => { TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", "812.5"); });

            // Assert
            Assert.Contains("Failed to save MainWindowHeight setting", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void SaveIfChanged_WriteFailedThenSameHeightAfterRecovery_WritesItAgainAndThenNoMore()
        {
            // Arrange: the persisted height, held in memory, and a normal height the user resized the window to
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            File.WriteAllText(configPath, "{\"MainWindowHeight\": \"700\"}");
            var held = "700";
            const string resized = "812.5";
            var writes = 0;
            Func<string, bool> persist = value =>
            {
                writes++;
                return (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "PersistSetting", configPath, "MainWindowHeight", value)!;
            };
            bool savedWhileLocked;

            // Act: the delayed save while another process holds the file, then the closing save of the same height after
            // the file is released, then one more identical save
            using (new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                savedWhileLocked = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist)!;
            }

            var heightOnDiskAfterFailure = JObject.Parse(File.ReadAllText(configPath)).Value<string>("MainWindowHeight");
            var savedAfterRecovery = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist)!;
            if (savedAfterRecovery)
            {
                held = resized;
            }

            var savedThird = (bool)TestReflection.InvokeNonPublicStatic(typeof(App), "SaveIfChanged", held, resized, persist)!;

            // Assert
            Assert.False(savedWhileLocked);
            Assert.Equal("700", heightOnDiskAfterFailure);
            Assert.True(savedAfterRecovery);
            Assert.Equal("812.5", JObject.Parse(File.ReadAllText(configPath)).Value<string>("MainWindowHeight"));
            Assert.False(savedThird);
            Assert.Equal(2, writes);
        }

        [Theory]
        [InlineData("false", false)]
        [InlineData("true", true)]
        public void ConvertBooleanSettings_ShowInfoDialogsStoredAsAString_RewritesItAsAJsonBooleanWithTheSameValue(string stored, bool expected)
        {
            // Arrange: a file written by an earlier version
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            File.WriteAllText(configPath, "{\"Language\": \"fr\", \"ShowInfoDialogs\": \"" + stored + "\", \"MainWindowHeight\": \"\"}");
            var before = InfoDialogSettings.Read(configPath);

            // Act
            var log = LogCapture.Run(() => { TestReflection.InvokeNonPublicStatic(typeof(App), "ConvertBooleanSettings", configPath); });

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["ShowInfoDialogs"]!.Type);
            Assert.Equal(expected, json.Value<bool>("ShowInfoDialogs"));
            Assert.Equal(expected, before);
            Assert.Equal(expected, InfoDialogSettings.Read(configPath));
            Assert.Equal("fr", json.Value<string>("Language"));
            Assert.Equal(string.Empty, json.Value<string>("MainWindowHeight"));
            Assert.Equal(3, json.Properties().Count());
            Assert.Contains("Saved ShowInfoDialogs setting to appsettings.desktop.json as a JSON boolean", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanSettings_ShowInfoDialogsAlreadyAJsonBoolean_LeavesTheFileUntouched()
        {
            // Arrange: compact formatting, which any rewrite would replace with the indented layout
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            const string content = "{\"Language\":\"fr\",\"ShowInfoDialogs\":false}";
            File.WriteAllText(configPath, content);

            // Act
            var log = LogCapture.Run(() => { TestReflection.InvokeNonPublicStatic(typeof(App), "ConvertBooleanSettings", configPath); });

            // Assert
            Assert.Equal(content, File.ReadAllText(configPath));
            Assert.DoesNotContain("as a JSON boolean", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanSettings_FileIsNotValidJson_LogsAWarningDoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.desktop.json");
            const string torn = "{\"Language\": \"fr\", \"ShowInfoDia";
            File.WriteAllText(configPath, torn);

            // Act
            var log = LogCapture.Run(() => { TestReflection.InvokeNonPublicStatic(typeof(App), "ConvertBooleanSettings", configPath); });

            // Assert
            Assert.Contains("Failed to save the boolean settings of appsettings.desktop.json as JSON booleans", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }
    }
}
