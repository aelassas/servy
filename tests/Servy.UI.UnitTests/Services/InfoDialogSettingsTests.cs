using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Servy.Testing;
using Servy.UI.Resources;
using Servy.UI.Services;

namespace Servy.UI.UnitTests.Services
{
    /// <summary>
    /// Tests for <see cref="InfoDialogSettings"/>: the default of the <c>ShowInfoDialogs</c> setting, how it is read and
    /// stored for both applications, the change from the Settings menu with its restart confirmation, and the gate that
    /// suppresses the state-change information dialog.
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

        private int _restarts;

        /// <summary>
        /// Stands in for the application restart and counts the calls.
        /// </summary>
        private void Restart()
        {
            _restarts++;
        }

        [Fact]
        public void Defaults_DialogsAreShown()
        {
            // Arrange & Act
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
            // Arrange & Act
            var parsed = InfoDialogSettings.Parse(value);

            // Assert
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData(true, "true")]
        [InlineData(false, "false")]
        public void Serialize_WritesLowerCaseBoolean(bool enabled, string expected)
        {
            // Arrange & Act
            var text = InfoDialogSettings.Serialize(enabled);

            // Assert
            Assert.Equal(expected, text);
        }

        [Fact]
        public void Read_MissingFile_ReturnsTheDefault()
        {
            // Arrange & Act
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
            // Arrange & Act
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

            // Assert: stored as a JSON boolean, like the other boolean settings, not as the string "false"
            Assert.Empty(failures);
            var desktop = JObject.Parse(File.ReadAllText(_configPath));
            var manager = JObject.Parse(File.ReadAllText(_managerPath));
            Assert.Equal(JTokenType.Boolean, desktop["ShowInfoDialogs"]!.Type);
            Assert.False(desktop.Value<bool>("ShowInfoDialogs"));
            Assert.Equal("INFO", desktop.Value<string>("LogLevel"));
            Assert.Equal(JTokenType.Boolean, manager["ShowInfoDialogs"]!.Type);
            Assert.False(manager.Value<bool>("ShowInfoDialogs"));
            Assert.Equal(7, manager.Value<int>("RefreshIntervalInSeconds"));
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.False(InfoDialogSettings.Read(_managerPath));
        }

        [Fact]
        public void WriteToAll_ValueStoredAsAString_ReplacesItWithAJsonBooleanInBothFiles()
        {
            // Arrange: the string spelling earlier versions wrote
            File.WriteAllText(_configPath, "{\"ShowInfoDialogs\": \"false\"}");
            File.WriteAllText(_managerPath, "{\"ShowInfoDialogs\": \"false\"}");

            // Act
            var failures = InfoDialogSettings.WriteToAll(_configPath, true);

            // Assert
            Assert.Empty(failures);
            foreach (var path in new[] { _configPath, _managerPath })
            {
                var json = JObject.Parse(File.ReadAllText(path));
                Assert.Equal(JTokenType.Boolean, json["ShowInfoDialogs"]!.Type);
                Assert.True(json.Value<bool>("ShowInfoDialogs"));
                Assert.Single(json.Properties());
            }
        }

        [Fact]
        public void WriteToAll_FromTheManager_AlsoWritesTheDesktopFile()
        {
            // Arrange & Act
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
        public async Task ChangeAsync_UserConfirms_StoresTheValueForBothApplicationsRestartsAndReturnsIt()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            var expectedText = string.Format(Strings.Msg_ShowInfoDialogsRestartConfirm, Caption);
            _messageBox.Setup(m => m.ShowConfirmAsync(expectedText, Caption)).ReturnsAsync(true);

            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.False(selected);
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.False(InfoDialogSettings.Read(_managerPath));
            Assert.Equal("INFO", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("LogLevel"));
            Assert.Equal(1, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(expectedText, Caption), Times.Once);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_UserConfirmsInTheManager_AsksWithTheTextThatSaysDesktopWindowsAreClosed()
        {
            // Arrange
            using var english = new UiCultureScope("en");
            const string managerCaption = "Servy Manager";
            File.WriteAllText(_managerPath, "{\"RefreshIntervalInSeconds\": 7}");
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            var expectedText = string.Format(Strings.Msg_ShowInfoDialogsRestartConfirmManager, managerCaption);
            _messageBox.Setup(m => m.ShowConfirmAsync(expectedText, managerCaption)).ReturnsAsync(true);

            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_managerPath, true, false, _messageBox.Object, managerCaption, true, Restart);

            // Assert
            Assert.False(selected);
            Assert.False(InfoDialogSettings.Read(_managerPath));
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.NotEqual(Strings.Msg_ShowInfoDialogsRestartConfirm, Strings.Msg_ShowInfoDialogsRestartConfirmManager);
            Assert.Contains("Servy Desktop", expectedText);
            Assert.Equal(1, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(expectedText, managerCaption), Times.Once);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_UserDeclines_StoresNothingDoesNotRestartAndKeepsTheCurrentValue()
        {
            // Arrange
            const string content = "{\"ShowInfoDialogs\": true}";
            File.WriteAllText(_configPath, content);
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(false);

            // Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.True(selected);
            Assert.Equal(content, File.ReadAllText(_configPath));
            Assert.False(File.Exists(_managerPath));
            Assert.Equal(0, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption), Times.Once);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_SameValue_AsksNothingWritesNothingAndDoesNotRestart()
        {
            // Arrange & Act
            var selected = await InfoDialogSettings.ChangeAsync(_configPath, false, false, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.False(selected);
            Assert.False(File.Exists(_configPath));
            Assert.False(File.Exists(_managerPath));
            Assert.Equal(0, _restarts);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_SettingsFileCannotBeWritten_ShowsTheReasonKeepsTheCurrentValueAndDoesNotRestart()
        {
            // Arrange
            const string content = "{ this is not json";
            File.WriteAllText(_configPath, content);
            var reason = Assert.Throws<JsonReaderException>(() => JObject.Parse(content)).Message;
            var expected = string.Format(Strings.Msg_ShowInfoDialogsSaveFailed, reason);
            string? shown = null;
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(true);
            _messageBox.Setup(m => m.ShowErrorAsync(It.IsAny<string>(), Caption))
                .Callback<string, string>((message, _) => shown = message)
                .Returns(Task.CompletedTask);

            // Act
            var (selected, log) = await LogCapture.RunAsync(
                () => InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption, false, Restart));

            // Assert
            Assert.True(selected);
            Assert.Equal(content, File.ReadAllText(_configPath));
            Assert.False(File.Exists(_managerPath));
            Assert.Equal(expected, shown);
            Assert.Equal(0, _restarts);
            Assert.Contains("Failed to save the ShowInfoDialogs setting | Exception: JsonReaderException:", log);
            _messageBox.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), Caption), Times.Once);
        }

        [Fact]
        public async Task ChangeAsync_OtherApplicationsFileCannotBeWritten_LogsItStillStoresRestartsAndReturnsTheRequestedValue()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            File.WriteAllText(_managerPath, "{ this is not json");
            var expectedText = string.Format(Strings.Msg_ShowInfoDialogsRestartConfirm, Caption);
            _messageBox.Setup(m => m.ShowConfirmAsync(expectedText, Caption)).ReturnsAsync(true);

            // Act
            var (selected, log) = await LogCapture.RunAsync(
                () => InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption, false, Restart));

            // Assert
            Assert.False(selected);
            Assert.False(InfoDialogSettings.Read(_configPath));
            Assert.Equal("{ this is not json", File.ReadAllText(_managerPath));
            Assert.Equal(1, _restarts);
            Assert.Contains("Failed to save the ShowInfoDialogs setting to appsettings.manager.json: ", log);
            Assert.Contains("Saved ShowInfoDialogs setting: false; restarting to apply it", log);
            _messageBox.Verify(m => m.ShowConfirmAsync(expectedText, Caption), Times.Once);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_NullMessageBoxServiceOrRestart_ThrowsArgumentNullException()
        {
            // Arrange & Act
            var noMessageBox = await Assert.ThrowsAsync<ArgumentNullException>(
                () => InfoDialogSettings.ChangeAsync(_configPath, true, false, null!, Caption, false, Restart));
            var noRestart = await Assert.ThrowsAsync<ArgumentNullException>(
                () => InfoDialogSettings.ChangeAsync(_configPath, true, false, _messageBox.Object, Caption, false, null!));

            // Assert
            Assert.Equal("messageBoxService", noMessageBox.ParamName);
            Assert.Equal("restart", noRestart.ParamName);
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
        public async Task ShowStateChangeAsync_Enabled_WaitsForTheDialogAndPropagatesItsFailure()
        {
            // Arrange: a dialog that stays open until the test releases it
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var error = new InvalidOperationException("dialog failed");
            _messageBox.Setup(m => m.ShowInfoAsync("Service started", Caption)).Returns(pending.Task);

            // Act
            var result = InfoDialogSettings.ShowStateChangeAsync(_messageBox.Object, true, "Service started", Caption);
            var returnedEarly = result.IsCompleted;
            pending.SetException(error);
            var thrown = await Record.ExceptionAsync(() => result);

            // Assert
            Assert.False(returnedEarly);
            Assert.Same(error, thrown);
        }

        [Fact]
        public async Task ShowStateChangeAsync_Disabled_ShowsNothing()
        {
            // Arrange & Act
            await InfoDialogSettings.ShowStateChangeAsync(_messageBox.Object, false, "Service started", Caption);

            // Assert
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ShowStateChangeAsync_NullMessageBoxService_Throws()
        {
            // Arrange, Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(() => InfoDialogSettings.ShowStateChangeAsync(null!, true, "Service started", Caption));
        }
    }
}
