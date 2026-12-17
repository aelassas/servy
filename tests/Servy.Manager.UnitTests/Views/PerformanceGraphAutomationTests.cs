using Servy.Core.Config;
using Servy.Manager.Views.Controls;
using System;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Xml.Linq;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the CPU and RAM graphs of the Performance view reach the UI Automation tree with their
    /// <c>AutomationId</c>, name and help text (issue #8472). A plain <c>Grid</c> has no automation peer, so the
    /// attributes set on it were never exposed; the graphs now use <see cref="AutomationGrid"/>.
    /// </summary>
    public class PerformanceGraphAutomationTests
    {
        /// <summary>
        /// Verifies that the graph with the given <c>AutomationId</c> is an <see cref="AutomationGrid"/> that keeps its
        /// existing automation name and help text.
        /// </summary>
        /// <param name="automationId">The graph's <c>AutomationId</c>.</param>
        /// <param name="nameKey">The <c>Strings</c> key of the graph's automation name.</param>
        /// <param name="helpTextKey">The <c>Strings</c> key of the graph's help text.</param>
        [Theory]
        [InlineData("CpuGraphGrid", "Automation_CpuGraphGrid_Name", "Automation_CpuGraphGrid_HelpText")]
        [InlineData("RamGraphGrid", "Automation_RamGraphGrid_Name", "Automation_RamGraphGrid_HelpText")]
        public void Graph_IsAPeerBearingAutomationGridWithItsAttributes(string automationId, string nameKey, string helpTextKey)
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "PerformanceView.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var graph = xaml.Descendants()
                .Single(e => e.Attribute("AutomationProperties.AutomationId")?.Value == automationId);

            // Assert
            Assert.Equal("AutomationGrid", graph.Name.LocalName);
            Assert.Equal("clr-namespace:Servy.Manager.Views.Controls", graph.Name.NamespaceName);
            Assert.Equal("{x:Static resx:Strings." + nameKey + "}", graph.Attribute("AutomationProperties.Name")?.Value);
            Assert.Equal("{x:Static resx:Strings." + helpTextKey + "}", graph.Attribute("AutomationProperties.HelpText")?.Value);
        }

        /// <summary>
        /// Verifies that an <see cref="AutomationGrid"/> creates an automation peer that exposes the
        /// <c>AutomationId</c>, name and help text set on it.
        /// </summary>
        [Fact]
        public void AutomationGrid_CreatesAPeerThatExposesItsAutomationProperties()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new AutomationGrid();
                AutomationProperties.SetAutomationId(grid, "CpuGraphGrid");
                AutomationProperties.SetName(grid, "CPU usage graph");
                AutomationProperties.SetHelpText(grid, "Shows the CPU usage over time.");

                // Act
                var peer = UIElementAutomationPeer.CreatePeerForElement(grid);

                // Assert
                Assert.NotNull(peer);
                Assert.Equal("CpuGraphGrid", peer.GetAutomationId());
                Assert.Equal("CPU usage graph", peer.GetName());
                Assert.Equal("Shows the CPU usage over time.", peer.GetHelpText());
            }, createApp: true);
        }
    }
}
