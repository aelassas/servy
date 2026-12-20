using Servy.Core.Config;
using Servy.Testing;
using Servy.UI.Theming;
using System.Windows;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Theming
{
    /// <summary>
    /// Tests that the light, dark and high-contrast palettes define the same resource keys, so a
    /// <c>{DynamicResource}</c> that resolves in one theme never falls back to the Fluent default in another.
    /// </summary>
    public class ThemePaletteTests
    {
        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// Returns the <c>x:Key</c> of every resource in a palette under <c>src/Servy.UI/Theming</c>.
        /// </summary>
        /// <param name="fileName">The palette file name, for example <c>ThemeLight.xaml</c>.</param>
        /// <returns>The keys, sorted ordinally.</returns>
        /// <exception cref="InvalidOperationException">The palette defines no key.</exception>
        private static string[] PaletteKeys(string fileName)
        {
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", fileName);
            var keys = XDocument.Load(path).Root!.Elements()
                .Select(e => e.Attribute(Xaml + "Key")?.Value)
                .Where(key => key != null)
                .Select(key => key!)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();

            if (keys.Length == 0)
            {
                throw new InvalidOperationException($"No x:Key found in {path}.");
            }

            return keys;
        }

        /// <summary>
        /// Verifies that the dark palette defines exactly the keys of the light palette.
        /// </summary>
        [Fact]
        public void ThemeDark_DefinesTheSameKeysAsThemeLight()
        {
            // Arrange
            var lightKeys = PaletteKeys("ThemeLight.xaml");

            // Act
            var darkKeys = PaletteKeys("ThemeDark.xaml");

            // Assert
            Assert.Equal(lightKeys, darkKeys);
        }

        /// <summary>
        /// Verifies that the high-contrast palette, which <see cref="ThemeManager"/> builds in code from
        /// <see cref="SystemColors"/>, defines exactly the keys of the light palette.
        /// </summary>
        [Fact]
        public void HighContrastDictionary_DefinesTheSameKeysAsThemeLight()
        {
            // Arrange
            var lightKeys = PaletteKeys("ThemeLight.xaml");

            // Act
            var highContrastKeys = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return dictionary.Keys.Cast<object>()
                    .Select(key => key.ToString()!)
                    .OrderBy(key => key, StringComparer.Ordinal)
                    .ToArray();
            });

            // Assert
            Assert.Equal(lightKeys, highContrastKeys);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws standard-error lines in the Console tab with
        /// <see cref="SystemColors.ControlTextBrush"/>, the system partner of their
        /// <see cref="SystemColors.ControlBrush"/> background, so they stay readable in every contrast theme (issue #8507).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_ConsoleErrorText_UsesTheControlTextColor()
        {
            // Arrange
            var expected = Helper.RunOnSTA(() => SystemColors.ControlTextColor);

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return ((System.Windows.Media.SolidColorBrush)dictionary["ConsoleErrorTextBrush"]).Color;
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the light palette defines the menu bar, tab header and progress bar surfaces of issue #8506,
        /// which the two other tests then require in the dark and high-contrast palettes too.
        /// </summary>
        /// <param name="key">The resource key the views reference.</param>
        [Theory]
        [InlineData("MenuBarBackgroundBrush")]
        [InlineData("TabItemBackgroundBrush")]
        [InlineData("TabItemBorderBrush")]
        [InlineData("ProgressTrackBackgroundBrush")]
        [InlineData("ProgressTrackBorderBrush")]
        public void ThemeLight_DefinesTheMenuTabAndProgressSurfaces(string key)
        {
            // Arrange
            const string fileName = "ThemeLight.xaml";

            // Act
            var keys = PaletteKeys(fileName);

            // Assert
            Assert.Contains(key, keys);
        }
    }
}
