using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the Logs tab of Servy Manager attaches its click-outside focus handler to the root grid of the view, as
    /// the Performance, Console and Dependencies tabs do, so a click anywhere on the tab clears the focus of the filter
    /// controls (issue #8921).
    /// </summary>
    public class LogsViewClickOutsideTests
    {
        /// <summary>
        /// Verifies that the root <c>Grid</c> of <c>LogsView.xaml</c> carries the <c>RootGrid_PreviewMouseDown</c> handler
        /// and a transparent background, and that the filter row <c>StackPanel</c> no longer carries the handler, which only
        /// ran for clicks inside that row.
        /// </summary>
        [Fact]
        public void LogsView_RootGrid_HandlesPreviewMouseDownInsteadOfFilterRow()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "LogsView.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var rootGrid = xaml.Root?.Elements().SingleOrDefault(e => e.Name.LocalName == "Grid");
            var filterRow = rootGrid?.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "StackPanel"
                    && e.Attributes().Any(a => a.Name.LocalName == "Grid.Row" && a.Value == "0"));
            if (rootGrid == null || filterRow == null)
            {
                throw new InvalidOperationException("No root Grid or filter row StackPanel was parsed from " + path + ".");
            }

            // Assert
            Assert.Equal("RootGrid_PreviewMouseDown", rootGrid.Attribute("PreviewMouseDown")?.Value);
            Assert.Equal("Transparent", rootGrid.Attribute("Background")?.Value);
            Assert.Null(filterRow.Attribute("PreviewMouseDown"));
        }
    }
}
