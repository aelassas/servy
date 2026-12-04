using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the console instructions text in the header row of the Servy Manager console view wraps inside the
    /// remaining width instead of being clipped on the right when its localized text (for example Portuguese or German)
    /// is longer than the space left beside the PID badge and the Resume button (issues #8305 and #8311).
    /// </summary>
    public class ConsoleViewInfoTextTests
    {
        /// <summary>
        /// Verifies that the <c>TextBlock</c> bound to <c>Strings.Console_Info</c> sits alone in the star column, which
        /// is the last column of the header row, and that it wraps and keeps its text right-aligned.
        /// </summary>
        [Fact]
        public void ConsoleInfo_WrapsInTheLastStarColumn()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "ConsoleView.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var textBlock = xaml.Descendants()
                .Single(e => e.Name.LocalName == "TextBlock"
                    && e.Attribute("Text")?.Value == "{x:Static resx:Strings.Console_Info}");
            var columnWidths = (textBlock.Parent?.Elements() ?? Enumerable.Empty<XElement>())
                .Where(e => e.Name.LocalName == "Grid.ColumnDefinitions")
                .Elements()
                .Select(e => e.Attribute("Width")?.Value)
                .ToArray();

            // Assert
            Assert.Equal(new[] { "Auto", "10", "Auto", "*" }, columnWidths);
            Assert.Equal("3", textBlock.Attribute("Grid.Column")?.Value);
            Assert.Null(textBlock.Attribute("Grid.ColumnSpan"));
            Assert.Equal("Wrap", textBlock.Attribute("TextWrapping")?.Value);
            Assert.Equal("Right", textBlock.Attribute("TextAlignment")?.Value);
        }
    }
}
