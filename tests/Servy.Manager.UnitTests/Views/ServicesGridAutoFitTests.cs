using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that every column of the Servy Manager services grid can be auto-fitted to its full content by a double-click
    /// on its header edge, while long values are still trimmed with an ellipsis when the column is narrower (issue #8436).
    /// </summary>
    public class ServicesGridAutoFitTests
    {
        /// <summary>
        /// Verifies that no cell <c>TextBlock</c> of <c>ServicesDataGrid</c> binds its <c>MaxWidth</c> to an ancestor's
        /// <c>ActualWidth</c>, which caps the width the cell measures during the auto-fit pass to the column's current
        /// width, and that no column carries a <c>MaxWidth</c> or a star width that would stop the fit.
        /// </summary>
        [Fact]
        public void ServicesDataGrid_ColumnsAreNotCappedDuringAutoFit()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "MainWindow.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var grid = xaml.Descendants()
                .Single(e => e.Name.LocalName == "DataGrid"
                    && e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "ServicesDataGrid"));
            var columns = grid.Elements()
                .Where(e => e.Name.LocalName == "DataGrid.Columns")
                .Elements()
                .ToArray();
            var cellTextBlocks = columns
                .SelectMany(c => c.Descendants())
                .Where(e => e.Name.LocalName == "TextBlock" && e.Ancestors().Any(a => a.Name.LocalName.EndsWith(".CellTemplate")))
                .ToArray();
            if (columns.Length == 0 || cellTextBlocks.Length == 0)
            {
                throw new InvalidOperationException("No ServicesDataGrid column or cell TextBlock was parsed from " + path + ".");
            }

            var cappedCells = cellTextBlocks
                .Where(e => (e.Attribute("MaxWidth")?.Value ?? string.Empty).Contains("ActualWidth"))
                .Select(e => e.Attribute("Text")?.Value)
                .ToArray();
            var cappedColumns = columns
                .Where(c => c.Attribute("MaxWidth") != null || (c.Attribute("Width")?.Value ?? string.Empty).EndsWith("*"))
                .Select(c => c.Attribute("Header")?.Value)
                .ToArray();

            var trimmedCells = cellTextBlocks
                .Where(e => e.Attribute("TextTrimming")?.Value == "CharacterEllipsis")
                .Select(e => e.Attribute("Text")?.Value)
                .ToArray();

            // Assert
            Assert.Empty(cappedCells);
            Assert.Empty(cappedColumns);
            Assert.Equal(
                new[] { "{Binding Name}", "{Binding DisplayName}", "{Binding Description}", "{Binding LogOnAs}" },
                trimmedCells);
            Assert.All(
                cellTextBlocks.Where(e => e.Attribute("TextWrapping")?.Value == "NoWrap"),
                e => Assert.Equal("CharacterEllipsis", e.Attribute("TextTrimming")?.Value));
        }
    }
}
