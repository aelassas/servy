using Moq;
using Newtonsoft.Json.Linq;
using Servy.Testing;
using Servy.UI.Resources;
using Servy.UI.Services;
using Servy.UI.Theming;

namespace Servy.UI.UnitTests.Theming
{
    [Collection("StaticLogger")]
    public class ThemeSwitcherTests : IDisposable
    {
        private const string Caption = "Servy";

        private readonly string _directory;
        private readonly string _configPath;
        private readonly Mock<IMessageBoxService> _messageBox;

        public ThemeSwitcherTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServyThemeSwitcherTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _configPath = Path.Combine(_directory, "appsettings.desktop.json");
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

        private void Restart()
        {
            _restarts++;
        }

        [Fact]
        public async Task ChangeAsync_UserConfirms_StoresTheThemeForBothApplicationsAndRestarts()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(managerPath, "{\"RefreshIntervalInSeconds\": 7}");
            var expectedText = string.Format(Strings.Msg_ThemeRestartConfirm, Strings.Theme_Dark, Caption);
            _messageBox.Setup(m => m.ShowConfirmAsync(expectedText, Caption)).ReturnsAsync(true);

            // Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.Dark, selected);
            var desktop = JObject.Parse(File.ReadAllText(_configPath));
            Assert.Equal("dark", desktop.Value<string>("Theme"));
            Assert.Equal("INFO", desktop.Value<string>("LogLevel"));
            var manager = JObject.Parse(File.ReadAllText(managerPath));
            Assert.Equal("dark", manager.Value<string>("Theme"));
            Assert.Equal(7, manager.Value<int>("RefreshIntervalInSeconds"));
            Assert.Contains(Strings.Theme_Dark, expectedText);
            Assert.Contains(Caption, expectedText);
            Assert.Equal(1, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(expectedText, Caption), Times.Once);
            _messageBox.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ChangeAsync_UserConfirmsInTheManager_AsksWithTheTextThatSaysDesktopWindowsAreClosed()
        {
            // Arrange
            using var english = new UiCultureScope("en");
            const string managerCaption = "Servy Manager";
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(managerPath, "{\"RefreshIntervalInSeconds\": 7}");
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            var expectedText = string.Format(Strings.Msg_ThemeRestartConfirmManager, Strings.Theme_Dark, managerCaption);
            _messageBox.Setup(m => m.ShowConfirmAsync(expectedText, managerCaption)).ReturnsAsync(true);

            // Act
            var selected = await ThemeSwitcher.ChangeAsync(managerPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, managerCaption, true, Restart);

            // Assert
            Assert.Equal(AppTheme.Dark, selected);
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(managerPath)).Value<string>("Theme"));
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("Theme"));
            Assert.NotEqual(Strings.Msg_ThemeRestartConfirm, Strings.Msg_ThemeRestartConfirmManager);
            Assert.Contains("Servy Desktop", expectedText);
            Assert.Contains(Strings.Theme_Dark, expectedText);
            Assert.Equal(1, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(expectedText, managerCaption), Times.Once);
            _messageBox.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ChangeAsync_UserDeclines_StoresNothingAndDoesNotRestart()
        {
            // Arrange
            const string content = "{\"Theme\": \"light\"}";
            File.WriteAllText(_configPath, content);
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(false);

            // Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.Light, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.Light, selected);
            Assert.Equal(content, File.ReadAllText(_configPath));
            Assert.Equal(new[] { _configPath }, Directory.GetFiles(_directory));
            Assert.Equal(0, _restarts);
            _messageBox.Verify(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption), Times.Once);
        }

        [Fact]
        public async Task ChangeAsync_SameTheme_AsksNothingWritesNothingAndDoesNotRestart()
        {
            // Arrange & Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.Dark, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.Dark, selected);
            Assert.False(File.Exists(_configPath));
            Assert.Equal(0, _restarts);
            _messageBox.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("dark")]
        [InlineData(2)]
        public async Task ChangeAsync_ParameterIsNotATheme_KeepsTheCurrentTheme(object? parameter)
        {
            // Arrange & Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.Light, parameter, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.Light, selected);
            Assert.False(File.Exists(_configPath));
            Assert.Equal(0, _restarts);
            _messageBox.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ChangeAsync_SettingsFileCannotBeWritten_ShowsTheReasonKeepsTheCurrentThemeAndDoesNotRestart()
        {
            // Arrange
            const string content = "{ this is not json";
            File.WriteAllText(_configPath, content);
            string? shown = null;
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(true);
            _messageBox.Setup(m => m.ShowErrorAsync(It.IsAny<string>(), Caption))
                .Callback<string, string>((message, _) => shown = message)
                .Returns(Task.CompletedTask);

            // Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.System, selected);
            Assert.Equal(content, File.ReadAllText(_configPath));
            Assert.NotNull(shown);
            var prefix = Strings.Msg_ThemeSaveFailed.Substring(0, Strings.Msg_ThemeSaveFailed.IndexOf("{0}", StringComparison.Ordinal));
            Assert.StartsWith(prefix, shown);
            Assert.True(shown.Length > prefix.Length, "The failure reason is missing from the message.");
            Assert.Equal(0, _restarts);
        }

        [Fact]
        public async Task ChangeAsync_OtherApplicationsFileCannotBeWritten_StillStoresTheOwnThemeAndRestarts()
        {
            // Arrange
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(managerPath, "{ this is not json");
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(true);

            // Act
            var selected = await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);

            // Assert
            Assert.Equal(AppTheme.Dark, selected);
            Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(_configPath));
            Assert.Equal("{ this is not json", File.ReadAllText(managerPath));
            Assert.Equal(1, _restarts);
            _messageBox.Verify(m => m.ShowErrorAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task ChangeAsync_LogsTheOtherApplicationFileThatWasNotUpdated()
        {
            // Arrange
            File.WriteAllText(Path.Combine(_directory, "appsettings.manager.json"), "{ this is not json");
            _messageBox.Setup(m => m.ShowConfirmAsync(It.IsAny<string>(), Caption)).ReturnsAsync(true);

            // Act
            var log = await LogCapture.RunAsync(async () =>
            {
                await ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, Caption, false, Restart);
            });

            // Assert
            Assert.Contains("Failed to save the Theme setting to appsettings.manager.json: ", log);
            Assert.Equal(1, _restarts);
        }

        [Fact]
        public async Task ChangeAsync_NullMessageBoxServiceOrRestart_ThrowsArgumentNullException()
        {
            // Arrange & Act
            var noMessageBox = await Assert.ThrowsAsync<ArgumentNullException>(
                () => ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, null!, Caption, false, Restart));
            var noRestart = await Assert.ThrowsAsync<ArgumentNullException>(
                () => ThemeSwitcher.ChangeAsync(_configPath, AppTheme.System, AppTheme.Dark, _messageBox.Object, Caption, false, null!));

            // Assert
            Assert.Equal("messageBoxService", noMessageBox.ParamName);
            Assert.Equal("restart", noRestart.ParamName);
        }

        [Theory]
        [InlineData(AppTheme.System, "System")]
        [InlineData(AppTheme.Light, "Light")]
        [InlineData(AppTheme.Dark, "Dark")]
        public void DisplayName_English_ReturnsTheLocalizedThemeName(AppTheme theme, string expected)
        {
            // Arrange
            using var english = new UiCultureScope("en");

            // Act
            var actual = ThemeSwitcher.DisplayName(theme);

            // Assert
            Assert.Equal(expected, actual);
        }
    }
}
