using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using Servy.Testing;
using System.Globalization;
using System.Text;

namespace Servy.Manager.UnitTests
{
    /// <summary>
    /// Tests for <see cref="App.PersistSetting(string, string, string)"/>, the path-taking overload that writes a
    /// setting into the Manager's JSON configuration file through <c>Helper.WriteFileAtomic</c>, for its batch
    /// counterpart <see cref="App.PersistSettings(string, IReadOnlyList{KeyValuePair{string, string}})"/>, and for
    /// <see cref="App.GetLayoutChanges"/>, which picks the window-layout settings <see cref="App.SaveWindowLayout"/> writes in that batch,
    /// and for the boolean settings: <see cref="App.PersistSetting(string, string, bool)"/>, which writes a JSON boolean,
    /// <see cref="App.ReadIsDisplayNameColumnMigrated"/>, which also reads the strings earlier versions wrote,
    /// <see cref="App.ConvertBooleanSettings"/>, the startup conversion of those strings to JSON booleans, and
    /// <see cref="App.PersistDisplayNameColumnMigration"/>, which saves the hidden columns and the migration flag together.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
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
            _directory = Path.Combine(Path.GetTempPath(), "ServyPersistSetting_" + Guid.NewGuid().ToString("N"));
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
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"RefreshIntervalInSeconds\": 7, \"ServicesHiddenColumns\": \"Old\"}");

            // Act
            App.PersistSetting(configPath, "ServicesHiddenColumns", "Pid,Ram");

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal("Pid,Ram", json.Value<string>("ServicesHiddenColumns"));
            Assert.Equal(7, json.Value<int>("RefreshIntervalInSeconds"));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_MissingFile_CreatesUtf8FileWithoutBomAndLeavesNoStagingFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");

            // Act
            App.PersistSetting(configPath, "IsDisplayNameColumnMigrated", "true");

            // Assert
            var bytes = File.ReadAllBytes(configPath);
            Assert.NotEmpty(bytes);
            Assert.NotEqual(0xEF, bytes[0]);
            var json = JObject.Parse(Encoding.UTF8.GetString(bytes));
            Assert.Equal("true", json.Value<string>("IsDisplayNameColumnMigrated"));
            Assert.Single(json.Properties());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_ExistingFileIsNotValidJson_LogsAWarningDoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string torn = "{\"RefreshIntervalInSeconds\": 7, \"ServicesHiddenCol";
            File.WriteAllText(configPath, torn);

            // Act
            var log = LogCapture.Run(() => App.PersistSetting(configPath, "ServicesHiddenColumns", "Pid,Ram"));

            // Assert
            Assert.Contains("Failed to save ServicesHiddenColumns setting", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSettings_SeveralKeys_WritesThemAllKeepsOtherKeysAndLeavesNoStagingFile()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"RefreshIntervalInSeconds\": 7, \"ServicesColumnWidths\": \"Name=100\"}");
            var settings = new[]
            {
                new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                new KeyValuePair<string, string>("ServicesColumnWidths", "Name=180,Status=90"),
            };

            // Act
            var (saved, log) = LogCapture.Run(() => App.PersistSettings(configPath, settings));

            // Assert
            Assert.True(saved);
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal("10,20,1200,700,Normal", json.Value<string>("MainWindowPlacement"));
            Assert.Equal("Name=180,Status=90", json.Value<string>("ServicesColumnWidths"));
            Assert.Equal(7, json.Value<int>("RefreshIntervalInSeconds"));
            Assert.Equal(3, json.Properties().Count());
            Assert.Contains("Saved MainWindowPlacement setting", log);
            Assert.Contains("Saved ServicesColumnWidths setting", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSettings_ExistingKeyInAnotherCase_ReplacesItAndAddsNoSecondProperty()
        {
            // Arrange: hand-edited spellings of two keys, which the case-insensitive configuration loader reads as the same keys
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"RefreshIntervalInSeconds\": 7, \"mainWindowPlacement\": \"0,0,800,600,Normal\", \"SERVICESCOLUMNWIDTHS\": \"Name=100\"}");
            var settings = new[]
            {
                new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                new KeyValuePair<string, string>("ServicesColumnWidths", "Name=180"),
            };

            // Act
            App.PersistSettings(configPath, settings);

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            var placement = Assert.Single(json.Properties(), p => string.Equals(p.Name, "MainWindowPlacement", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("10,20,1200,700,Normal", placement.Value.Value<string>());
            var widths = Assert.Single(json.Properties(), p => string.Equals(p.Name, "ServicesColumnWidths", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Name=180", widths.Value.Value<string>());
            Assert.Equal(7, json.Value<int>("RefreshIntervalInSeconds"));
            Assert.Equal(3, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSettings_NoKeys_DoesNotCreateOrTouchTheFile()
        {
            // Arrange
            var missingPath = Path.Combine(_directory, "missing.json");
            var existingPath = Path.Combine(_directory, "appsettings.manager.json");
            const string content = "{ \"RefreshIntervalInSeconds\":   7 }";
            File.WriteAllText(existingPath, content);

            // Act
            var missingSaved = App.PersistSettings(missingPath, Array.Empty<KeyValuePair<string, string>>());
            var existingSaved = App.PersistSettings(existingPath, Array.Empty<KeyValuePair<string, string>>());

            // Assert: both report success, and the existing file keeps its exact text, so it was not rewritten
            Assert.True(missingSaved);
            Assert.True(existingSaved);
            Assert.False(File.Exists(missingPath));
            Assert.Equal(content, File.ReadAllText(existingPath));
            Assert.Equal(new[] { existingPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSettings_ExistingFileIsNotValidJson_LogsAWarningPerKeyAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string torn = "{\"RefreshIntervalInSeconds\": 7, \"ServicesHiddenCol";
            File.WriteAllText(configPath, torn);
            var settings = new[]
            {
                new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                new KeyValuePair<string, string>("LogsColumnWidths", "Time=200"),
            };

            // Act
            var (saved, log) = LogCapture.Run(() => App.PersistSettings(configPath, settings));

            // Assert
            Assert.False(saved);
            Assert.Contains("Failed to save MainWindowPlacement setting", log);
            Assert.Contains("Failed to save LogsColumnWidths setting", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSettings_FileCannotBeWrittenInAnotherLanguage_LogsTheEnglishReasonPerKey()
        {
            // Arrange: a settings path whose staging file would exceed MAX_PATH, so the atomic write refuses it with a
            // message in the display language and its English text attached for the log
            var prefix = Path.Combine(_directory, "t");
            var configPath = prefix + new string('a', Servy.Core.Config.AppConfig.WriteFileAtomicMaxPathLength - prefix.Length);
            var french = new CultureInfo("fr-FR");
            var resource = nameof(Servy.Core.Resources.Strings.Msg_AtomicStagingPathTooLong);
            var englishText = Servy.Core.Resources.Strings.ResourceManager.GetString(resource, CultureInfo.InvariantCulture)!;
            var frenchText = Servy.Core.Resources.Strings.ResourceManager.GetString(resource, french)!;
            var englishReason = englishText.Substring(0, englishText.IndexOf("{0}", StringComparison.Ordinal));
            var frenchReason = frenchText.Substring(0, frenchText.IndexOf("{0}", StringComparison.Ordinal));
            var settings = new[]
            {
                new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                new KeyValuePair<string, string>("LogsColumnWidths", "Time=200"),
            };
            string log;

            using (new UiCultureScope("fr-FR"))
            {
                // Act
                log = LogCapture.Run(() => App.PersistSettings(configPath, settings)).Log;
            }

            // Assert
            Assert.NotEqual(englishReason, frenchReason);
            Assert.Contains("Failed to save MainWindowPlacement setting to appsettings.manager.json | Exception: PathTooLongException: " + englishReason, log);
            Assert.Contains("Failed to save LogsColumnWidths setting to appsettings.manager.json | Exception: PathTooLongException: " + englishReason, log);
            Assert.DoesNotContain(frenchReason, log);
            Assert.False(File.Exists(configPath));
        }

        [Fact]
        public void GetLayoutChanges_EveryValueChanged_ReturnsTheThreeSettingsUnderTheirConfigurationKeys()
        {
            // Act
            var changes = App.GetLayoutChanges(
                string.Empty, "10,20,1200,700,Normal",
                "Name=100", "Name=180",
                string.Empty, "Time=200");

            // Assert
            Assert.Equal(
                new[]
                {
                    new KeyValuePair<string, string>("MainWindowPlacement", "10,20,1200,700,Normal"),
                    new KeyValuePair<string, string>("ServicesColumnWidths", "Name=180"),
                    new KeyValuePair<string, string>("LogsColumnWidths", "Time=200"),
                },
                changes);
        }

        [Fact]
        public void GetLayoutChanges_NullOrUnchangedValue_IsLeftOut()
        {
            // Act: the placement is unchanged, the services widths are not supplied, the logs widths are cleared
            var changes = App.GetLayoutChanges(
                "10,20,1200,700,Normal", "10,20,1200,700,Normal",
                "Name=100", null,
                "Time=200", string.Empty);

            // Assert
            Assert.Equal(new[] { new KeyValuePair<string, string>("LogsColumnWidths", string.Empty) }, changes);
        }

        [Fact]
        public void PersistSetting_BooleanValue_WritesAJsonBooleanReplacingAStoredString()
        {
            // Arrange: the string spelling earlier versions wrote
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"RefreshIntervalInSeconds\": 7, \"IsDisplayNameColumnMigrated\": \"false\"}");

            // Act
            var log = LogCapture.Run(() => App.PersistSetting(configPath, "IsDisplayNameColumnMigrated", true));

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["IsDisplayNameColumnMigrated"]!.Type);
            Assert.True(json.Value<bool>("IsDisplayNameColumnMigrated"));
            Assert.Equal(7, json.Value<int>("RefreshIntervalInSeconds"));
            Assert.Equal(2, json.Properties().Count());
            Assert.Contains("Saved IsDisplayNameColumnMigrated setting to appsettings.manager.json: true", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void PersistSetting_BooleanValueAndFileIsNotValidJson_LogsAWarningDoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string torn = "{\"IsDisplayNameColumnMigrated\":";
            File.WriteAllText(configPath, torn);

            // Act
            var log = LogCapture.Run(() => App.PersistSetting(configPath, "IsDisplayNameColumnMigrated", false));

            // Assert
            Assert.Contains("Failed to save IsDisplayNameColumnMigrated setting to appsettings.manager.json", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Theory]
        [InlineData("{\"IsDisplayNameColumnMigrated\": true}", true)]
        [InlineData("{\"IsDisplayNameColumnMigrated\": \"true\"}", true)]
        [InlineData("{\"IsDisplayNameColumnMigrated\": false}", false)]
        [InlineData("{\"IsDisplayNameColumnMigrated\": \"false\"}", false)]
        [InlineData("{\"LogLevel\": \"INFO\"}", false)]
        public void ReadIsDisplayNameColumnMigrated_JsonBooleanOrString_ReadsTheStoredValue(string content, bool expected)
        {
            // Arrange: loaded the way the bootstrapper loads appsettings.manager.json
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, content);
            var config = new ConfigurationBuilder().AddJsonFile(configPath, optional: true, reloadOnChange: false).Build();

            // Act
            var migrated = App.ReadIsDisplayNameColumnMigrated(config);

            // Assert
            Assert.Equal(expected, migrated);
        }

        [Fact]
        public void ConvertBooleanSettings_ValuesStoredAsStrings_RewritesBothAsJsonBooleansAndLogsEach()
        {
            // Arrange: a file written by an earlier version
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath,
                "{\"EnableEventLog\": true, \"IsDisplayNameColumnMigrated\": \"true\", \"Theme\": \"dark\", \"ShowInfoDialogs\": \"false\"}");

            // Act
            var log = LogCapture.Run(() => App.ConvertBooleanSettings(configPath));

            // Assert
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["ShowInfoDialogs"]!.Type);
            Assert.False(json.Value<bool>("ShowInfoDialogs"));
            Assert.Equal(JTokenType.Boolean, json["IsDisplayNameColumnMigrated"]!.Type);
            Assert.True(json.Value<bool>("IsDisplayNameColumnMigrated"));
            Assert.True(json.Value<bool>("EnableEventLog"));
            Assert.Equal("dark", json.Value<string>("Theme"));
            Assert.Equal(4, json.Properties().Count());
            Assert.Contains("Saved ShowInfoDialogs setting to appsettings.manager.json as a JSON boolean", log);
            Assert.Contains("Saved IsDisplayNameColumnMigrated setting to appsettings.manager.json as a JSON boolean", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanSettings_ValuesAlreadyJsonBooleans_LeavesTheFileUntouched()
        {
            // Arrange: compact formatting, which any rewrite would replace with the indented layout
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string content = "{\"IsDisplayNameColumnMigrated\":true,\"ShowInfoDialogs\":false}";
            File.WriteAllText(configPath, content);

            // Act
            var log = LogCapture.Run(() => App.ConvertBooleanSettings(configPath));

            // Assert
            Assert.Equal(content, File.ReadAllText(configPath));
            Assert.DoesNotContain("as a JSON boolean", log);
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void ConvertBooleanSettings_FileIsNotValidJson_LogsAWarningDoesNotThrowAndLeavesTheFileAsItIs()
        {
            // Arrange
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string torn = "{\"ShowInfoDialogs\": \"false\", \"IsDisplayNameCol";
            File.WriteAllText(configPath, torn);

            // Act
            var log = LogCapture.Run(() => App.ConvertBooleanSettings(configPath));

            // Assert
            Assert.Contains("Failed to save the boolean settings of appsettings.manager.json as JSON booleans", log);
            Assert.Equal(torn, File.ReadAllText(configPath));
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void GetLayoutChanges_NothingChanged_ReturnsNoSettings()
        {
            // Act
            var changes = App.GetLayoutChanges(
                "10,20,1200,700,Normal", "10,20,1200,700,Normal",
                "Name=100", "Name=100",
                string.Empty, null);

            // Assert
            Assert.Empty(changes);
        }

        [Fact]
        public void SaveLayoutChanges_DifferentGridWidths_SavesBothUnderTheirOwnKeys()
        {
            // Arrange
            var batches = new List<KeyValuePair<string, string>[]>();
            var expected = new[]
            {
                new KeyValuePair<string, string>("ServicesColumnWidths", "Name=180"),
                new KeyValuePair<string, string>("LogsColumnWidths", "Time=200"),
            };

            // Act
            var saved = App.SaveLayoutChanges(string.Empty, null, "Name=100", "Name=180", "Time=80", "Time=200",
                changes =>
                {
                    batches.Add(changes.ToArray());
                    return true;
                });

            // Assert
            Assert.Equal(expected, Assert.Single(batches));
            Assert.Equal(expected, saved);
        }

        [Fact]
        public void SaveLayoutChanges_WriteFailedThenSamePlacementAfterRecovery_WritesItAgainAndThenNoMore()
        {
            // Arrange: placement A on disk and held, and a move to B
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            const string placementA = "0,0,800,600,Normal";
            const string placementB = "10,20,1200,700,Normal";
            File.WriteAllText(configPath, "{\"MainWindowPlacement\": \"" + placementA + "\"}");
            var held = placementA;
            var writes = 0;
            Func<IReadOnlyList<KeyValuePair<string, string>>, bool> persist = changes =>
            {
                writes++;
                return App.PersistSettings(configPath, changes);
            };
            IReadOnlyList<KeyValuePair<string, string>> savedWhileLocked;

            // Act: the delayed save while another process holds the file, then the closing save of the same B after
            // the file is released, then one more identical save
            using (new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                savedWhileLocked = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);
            }

            var placementOnDiskAfterFailure = JObject.Parse(File.ReadAllText(configPath)).Value<string>("MainWindowPlacement");
            var savedAfterRecovery = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);
            foreach (var change in savedAfterRecovery)
            {
                held = change.Value;
            }

            var savedThird = App.SaveLayoutChanges(held, placementB, string.Empty, null, string.Empty, null, persist);

            // Assert
            Assert.Empty(savedWhileLocked);
            Assert.Equal(placementA, placementOnDiskAfterFailure);
            Assert.Equal(new[] { new KeyValuePair<string, string>("MainWindowPlacement", placementB) }, savedAfterRecovery);
            Assert.Equal(placementB, JObject.Parse(File.ReadAllText(configPath)).Value<string>("MainWindowPlacement"));
            Assert.Empty(savedThird);
            Assert.Equal(2, writes);
        }

        [Fact]
        public void PersistDisplayNameColumnMigration_WriteFailsOnceThenSucceeds_KeepsTheFlagFalseThenSavesBothTogether()
        {
            // Arrange: the shipped first-start state (empty hidden columns, migration not run) and an unrelated key
            var configPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(configPath, "{\"RefreshIntervalInSeconds\": 7, \"ServicesHiddenColumns\": \"\", \"IsDisplayNameColumnMigrated\": false}");
            (bool Result, string Log) whileLocked;

            // Act: the migration save while another process holds the file, then the save on the next start
            using (new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                whileLocked = LogCapture.Run(() => App.PersistDisplayNameColumnMigration(configPath, "DisplayName,Pid"));
            }

            var configAfterFailure = new ConfigurationBuilder().AddJsonFile(configPath, optional: true, reloadOnChange: false).Build();
            var migratedAfterFailure = App.ReadIsDisplayNameColumnMigrated(configAfterFailure);
            var hiddenAfterFailure = configAfterFailure["ServicesHiddenColumns"];

            var savedAfterRecovery = App.PersistDisplayNameColumnMigration(configPath, "DisplayName,Pid");
            var configAfterRecovery = new ConfigurationBuilder().AddJsonFile(configPath, optional: true, reloadOnChange: false).Build();

            // Assert: the failed write saved neither setting, so the migration runs again on the next start
            Assert.False(whileLocked.Result);
            Assert.Contains("Failed to save ServicesHiddenColumns setting to appsettings.manager.json", whileLocked.Log);
            Assert.Contains("Failed to save IsDisplayNameColumnMigrated setting to appsettings.manager.json", whileLocked.Log);
            Assert.False(migratedAfterFailure);
            Assert.Equal(string.Empty, hiddenAfterFailure);

            // Assert: the retry saved both in one file, the flag as a JSON boolean, and kept the unrelated key
            Assert.True(savedAfterRecovery);
            Assert.True(App.ReadIsDisplayNameColumnMigrated(configAfterRecovery));
            Assert.Equal("DisplayName,Pid", configAfterRecovery["ServicesHiddenColumns"]);
            var json = JObject.Parse(File.ReadAllText(configPath));
            Assert.Equal(JTokenType.Boolean, json["IsDisplayNameColumnMigrated"]!.Type);
            Assert.Equal(7, json.Value<int>("RefreshIntervalInSeconds"));
            Assert.Equal(3, json.Properties().Count());
            Assert.Equal(new[] { configPath }, Directory.GetFiles(_directory));
        }
    }
}
