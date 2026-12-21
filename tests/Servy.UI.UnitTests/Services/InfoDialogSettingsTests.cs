using Moq;
using Newtonsoft.Json.Linq;
using Servy.UI.Resources;
using Servy.UI.Services;

namespace Servy.UI.UnitTests.Services
{
    /// <summary>
    /// Tests for <see cref="InfoDialogSettings"/>: the default of the <c>ShowInfoDialogs</c> setting, how it is read and
    /// stored for both applications, and the gate that suppresses the state-change information dialog.
    /// </summary>
    [Collection("StaticLogger")]
    public class InfoDialogSettingsTests : IDisposable
    {
        private const string Caption = "Servy";

        private readonly string _directory;
        private readonly string _configPath;
        private readonly string _managerPath;
        private readonly Mock<IMessageBoxService> _messageBox;

        public InfoDialogSettingsTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServyInfoDialogSettingsTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _configPath = Path.Combine(_directory, "appsettings.desktop.json");
            _managerPath = Path.Combine(_directory, "appsettings.manager.json");
            _messageBox = new Mock<IMessageBoxService>();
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

        [Fact]
        public void Defaults_DialogsAreShown()
        {
            // Act
            var defaultValue = InfoDialogSettings.DefaultValue;
            var enabled = InfoDialogSettings.IsEnabled;

            // Assert
            Assert.True(defaultValue);
            Assert.True(enabled);
            Assert.Equal("ShowInfoDialogs", InfoDialogSettings.SettingKey);
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData("maybe", true)]
        [InlineData("0", true)]
        [InlineData("true", true)]
        [InlineData(" TRUE ", true)]
        [InlineData("false", false)]
        [InlineData(" False ", false)]
        public void Parse_ReturnsFalseOnlyForFalse(string? value, bool expected)
        {
            // Act
            var parsed = InfoDialogSettings.Parse(value);

            // Assert
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData(true, "true")]
        [InlineData(false, "false")]
        public void Serialize_WritesLowerCaseBoolean(bool enabled, string expected)
        {
            // Act
            var text = InfoDialogSettings.Serialize(enabled);

            // Assert
            Assert.Equal(expected, text);
        }

        [Fact]
        public void Read_MissingFile_ReturnsTheDefault()
        {
            // Act
            var enabled = InfoDialogSettings.Read(_configPath);

            // Assert
            Assert.True(enabled);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Read_BlankPath_ReturnsTheDefault(string? configPath)
        {
            // Act
            var enabled = InfoDialogSettings.Read(configPath!);

            // Assert
            Assert.True(enabled);
        }

        [Theory]
        [InlineData("{\"LogLevel\": \"INFO\"}", true)]
        [InlineData("{\"ShowInfoDialogs\": null}", true)]
        [InlineData("{\"ShowInfoDialogs\": 0}", true)]
        [InlineData("{\"ShowInfoDialogs\": \"sometimes\"}", true)]
        [InlineData("{\"ShowInfoDialogs\": \"true\"}", true)]
        [InlineData("{\"ShowInfoDialogs\": true}", true)]
        [InlineData("{\"ShowInfoDialogs\": \"false\"}", false)]
        [InlineData("{\"showinfodialogs\": \"FALSE\"}", false)]
        [InlineData("{\"ShowInfoDialogs\": false}", false)]
        [InlineData("{ this is not json", true)]
        public void Read_StoredContent_ReturnsTheStoredValueOrTheDefault(string content, bool expected)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var enabled = InfoDialogSettings.Read(_configPath);

            // Assert
            Assert.Equal(expected, enabled);
        }

        [Fact]
        public void WriteToAll_WritesBothApplicationsFilesAndKeepsTheirOtherKeys()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            File.WriteAllText(_managerPath, "{\"RefreshIntervalInSeconds\": 7}");

            // Act
            var failures = InfoDialogSettings.WriteToAll(_configPath, false);

            // Assert
            Assert.Empty(failures);
            var desktop = JObject.Parse(File.ReadAllText(_configPath));
            var manager = JObject.Parse(File.ReadAllText(_managerPath));
            Assert.Equal("false", desktop.Value<string>("ShowInfoDialogs"));
            Assert.Equal("INFO", desktop.Value<string>("LogLevel"));
            Assert.Equal("false", manager.Value<string>("ShowInfoDialogs"));
            Assert.Equal(7, manager.Value<int>("RefreshIntervalInSeconds"));
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.False(InfoDialogSettings.Read(_managerPath));
        }

        [Fact]
        public void WriteToAll_FromTheManager_AlsoWritesTheDesktopFile()
        {
            // Act
            var failures = InfoDialogSettings.WriteToAll(_managerPath, false);

            // Assert
            Assert.Empty(failures);
            Assert.False(InfoDialogSettings.Read(_managerPath));
            Assert.False(InfoDialogSettings.Read(_configPath));
        }

        [Fact]
        public void WriteToAll_OtherApplicationsFileIsInvalid_StillStoresOwnValueAndReportsFailure()
        {
            // Arrange
            File.WriteAllText(_managerPath, "{ this is not json");

            // Act
            var failures = InfoDialogSettings.WriteToAll(_configPath, false);

            // Assert
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.Single(failures);
            Assert.StartsWith("appsettings.manager.json: ", failures[0]);
            Assert.Equal("{ this is not json", File.ReadAllText(_managerPath));
        }

        [Fact]
        public async Task ChangeAsync_TurnedOff_StoresTheValueForBothApplicationsAndReturnsIt()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");

            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption);

            // Assert
            Assert.False(selected);
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.False(InfoDialogSettings.Read(_managerPath));
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_SameValue_WritesNothing()
        {
            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, false, false, _messageBox.Object, Caption);

            // Assert
            Assert.False(selected);
            Assert.False(File.Exists(_configPath));
            Assert.False(File.Exists(_managerPath));
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_SettingsFileCannotBeWritten_ShowsTheReasonAndKeepsTheCurrentValue()
        {
            // Arrange
            const string content = "{ this is not json";
            File.WriteAllText(_configPath, content);
            string? shown = null;
            _messageBox.Setup(m => m.ShowErrorAsync(It.IsAny<string>(), Caption))
                .Callback<string, string>((message, _) => shown = message)
                .Returns(Task.CompletedTask);

            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption);

            // Assert
            Assert.True(selected);
            Assert.Equal(content, File.ReadAllText(_configPath));
            Assert.False(File.Exists(_managerPath));
            Assert.NotNull(shown);
            Assert.StartsWith(Strings.Msg_ShowInfoDialogsSaveFailed.Replace("{0}", string.Empty), shown);
            _messageBox.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), Caption), Times.Once);
        }

        [Fact]
        public async Task ChangeAsync_NullMessageBoxService_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => InfoDialogSettings.ChangeAsync(_configPath, true, false, null!, Caption));
        }

        [Fact]
        public async Task ShowStateChangeAsync_Enabled_ShowsTheInformationDialog()
        {
            // Arrange
            _messageBox.Setup(m => m.ShowInfoAsync("Service started", Caption)).Returns(Task.CompletedTask);

            // Act
            await InfoDialogSettings.ShowStateChangeAsync(_messageBox.Object, true, "Service started", Caption);

            // Assert
            _messageBox.Verify(m => m.ShowInfoAsync("Service started", Caption), Times.Once);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ShowStateChangeAsync_Disabled_ShowsNothing()
        {
            // Act
            await InfoDialogSettings.ShowStateChangeAsync(_messageBox.Object, false, "Service started", Caption);

            // Assert
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ShowStateChangeAsync_NullMessageBoxService_Throws()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => InfoDialogSettings.ShowStateChangeAsync(null!, true, "Service started", Caption));
        }
    }
}
