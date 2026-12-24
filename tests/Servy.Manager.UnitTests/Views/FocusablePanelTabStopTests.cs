using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the focusable search-row panels of the Servy Manager views show where the keyboard focus is
    /// (issue #8600).
    /// </summary>
    public class FocusablePanelTabStopTests
    {
        /// <summary>
        /// Verifies that no element of the Servy Manager views is a Tab stop without a focus visual: an element that is
        /// made focusable and turns its focus visual off must also leave the Tab order (issue #8600).
        /// </summary>
        /// <param name="relativePath">The view file under <c>src/Servy.Manager/Views</c>.</param>
        [Theory]
        [InlineData("MainWindow.xaml")]
        [InlineData("LogsView.xaml")]
        [InlineData("Controls/ServiceListControl.xaml")]
        public void ManagerView_FocusablePanel_IsNotAnInvisibleTabStop(string relativePath)
        {
            // Arrange
            var path = new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views" }
                .Concat(relativePath.Split('/'))
                .ToArray();
            var document = XDocument.Load(Path.Combine(path));

            // Act
            var focusable = document.Descendants()
                .Where(element => element.Attribute("Focusable")?.Value == "True")
                .ToArray();
            var invisibleTabStops = focusable
                .Where(element => element.Attribute("FocusVisualStyle")?.Value == "{x:Null}"
                    && element.Attribute("KeyboardNavigation.IsTabStop")?.Value != "False")
                .ToArray();

            // Assert
            Assert.NotEmpty(focusable);
            Assert.Empty(invisibleTabStops);
        }
    }
}
