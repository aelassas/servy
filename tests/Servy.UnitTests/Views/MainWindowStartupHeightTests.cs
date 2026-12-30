using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Servy.UnitTests.Views
{
    /// <summary>
    /// Tests the startup height wiring of the Servy Desktop App main window (issue #8904). The window is
    /// <c>[ExcludeFromCodeCoverage]</c> and needs the application resources and a real monitor to open, so these tests read
    /// the production code-behind and check which height the startup passes hand to
    /// <see cref="Servy.Helpers.WindowHeightFitter.GetStartupPreferredHeight(string, double, double)"/>.
    /// </summary>
    public class MainWindowStartupHeightTests
    {
        /// <summary>
        /// Loads the production <c>src/Servy/Views/MainWindow.xaml.cs</c> as text.
        /// </summary>
        /// <returns>The source of the code-behind.</returns>
        private static string LoadMainWindowCodeBehind()
        {
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy", "Views", "MainWindow.xaml.cs");
            return File.ReadAllText(path);
        }

        /// <summary>
        /// Verifies that both startup passes (the constructor on the primary monitor and <c>OnSourceInitialized</c> on the
        /// monitor that hosts the window) start from the declared height stored in <c>_defaultHeight</c>. Passing the current
        /// <c>Height</c> made the second pass reuse the height the first pass fitted to the primary monitor, so with no saved
        /// height the window opened at 800 instead of 680 on a 864 DIP monitor when the primary monitor was 1440 DIPs high.
        /// </summary>
        [Fact]
        public void GetStartupPreferredHeight_PassesTheDeclaredHeight_NotTheCurrentHeight()
        {
            // Arrange
            var source = LoadMainWindowCodeBehind();

            // Act
            var match = Regex.Match(
                source,
                @"private double GetStartupPreferredHeight\(double monitorHeight\)\s*=>\s*WindowHeightFitter\.GetStartupPreferredHeight\(([^;]*)\);");

            // Assert
            Assert.True(match.Success, "MainWindow.GetStartupPreferredHeight(double) was not found in MainWindow.xaml.cs.");
            var arguments = match.Groups[1].Value.Split(',').Select(a => a.Trim()).ToArray();
            Assert.Equal(new[] { "_appConfig.MainWindowHeight", "monitorHeight", "_defaultHeight" }, arguments);
        }

        /// <summary>
        /// Verifies that the declared height is captured in <c>_defaultHeight</c> before the constructor's startup pass
        /// changes <c>Height</c>, so the value both passes start from is the one declared in <c>MainWindow.xaml</c>.
        /// </summary>
        [Fact]
        public void Constructor_StoresTheDeclaredHeight_BeforeTheFirstStartupPass()
        {
            // Arrange
            var source = LoadMainWindowCodeBehind();

            // Act
            var stored = source.IndexOf("_defaultHeight = Height;", StringComparison.Ordinal);
            var firstPass = source.IndexOf("GetStartupPreferredHeight(SystemParameters.PrimaryScreenHeight)", StringComparison.Ordinal);

            // Assert
            Assert.True(stored >= 0, "_defaultHeight = Height; was not found in MainWindow.xaml.cs.");
            Assert.True(firstPass >= 0, "The constructor's startup pass was not found in MainWindow.xaml.cs.");
            Assert.True(stored < firstPass, "_defaultHeight must be stored before the constructor's startup pass changes Height.");
        }

        /// <summary>
        /// Verifies that <c>OnSourceInitialized</c> takes its height from <c>GetStartupPreferredHeight</c> for the monitor that
        /// hosts the window, and not from the current <c>Height</c>, which the constructor fitted to the primary monitor.
        /// </summary>
        [Fact]
        public void OnSourceInitialized_StartsFromTheStartupHeightOfTheHostingMonitor()
        {
            // Arrange
            var source = LoadMainWindowCodeBehind();

            // Act
            var match = Regex.Match(
                source,
                @"protected override void OnSourceInitialized\(EventArgs e\)\s*\{.*?AdjustWindowDimensionsForMonitor\(\s*([^;]*?),\s*workAreaTop,",
                RegexOptions.Singleline);

            // Assert
            Assert.True(match.Success, "The startup pass of OnSourceInitialized was not found in MainWindow.xaml.cs.");
            Assert.Equal("GetStartupPreferredHeight(monitorHeight)", match.Groups[1].Value);
        }
    }
}
