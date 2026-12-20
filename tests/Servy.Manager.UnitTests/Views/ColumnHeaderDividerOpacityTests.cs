using Servy.Core.Config;
using System.Xml.Linq;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the divider lines of the select-all column header in the Servy Manager main window take their opacity
    /// from the palette, so the high-contrast palette draws them in the system border color instead of a blend of it
    /// with the background (issue #8529).
    /// </summary>
    public class ColumnHeaderDividerOpacityTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Border</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The <c>Background</c> value of a divider line drawn in the control border color.
        /// </summary>
        private const string ControlBorderBrush = "{DynamicResource ControlBorderBrush}";

        /// <summary>
        /// The <c>Opacity</c> value that takes the divider opacity from the palette.
        /// </summary>
        private const string DividerOpacity = "{DynamicResource ColumnHeaderDividerOpacity}";

        /// <summary>
        /// Verifies that every border of <c>src/Servy.Manager/Views/MainWindow.xaml</c> drawn in the control border color
        /// with its own opacity takes that opacity from the <c>ColumnHeaderDividerOpacity</c> palette resource, instead of
        /// a literal that would also fade the lines in the high-contrast palette.
        /// </summary>
        [Fact]
        public void MainWindow_ControlBorderDividers_TakeTheirOpacityFromThePalette()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "MainWindow.xaml");
            var document = XDocument.Load(path);

            // Act
            var opacities = document.Descendants(Presentation + "Border")
                .Where(border => border.Attribute("Background")?.Value == ControlBorderBrush)
                .Select(border => border.Attribute("Opacity")?.Value)
                .Where(opacity => opacity != null)
                .ToArray();

            // Assert
            Assert.Equal(2, opacities.Length);
            Assert.All(opacities, opacity => Assert.Equal(DividerOpacity, opacity));
        }
    }
}
