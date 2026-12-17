using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.UnitTests.Views
{
    /// <summary>
    /// Tests that the Servy Desktop App main window exposes the UI Automation attributes added by the accessibility
    /// audit of issue #8471: the runtime variables link is named, identifiable and described, and the two required
    /// inputs tell a screen reader they are required, which their automation names (without the asterisk) do not.
    /// </summary>
    public class MainWindowAutomationTests
    {
        /// <summary>
        /// Loads the production <c>src/Servy/Views/MainWindow.xaml</c> as XML.
        /// </summary>
        /// <returns>The parsed view.</returns>
        private static XDocument LoadMainWindow()
        {
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy", "Views", "MainWindow.xaml");
            return XDocument.Load(path);
        }

        /// <summary>
        /// Verifies that the hyperlink that opens the runtime variables page has a stable <c>AutomationId</c>, the
        /// visible link text as its automation name, and its own help text. Its text is a nested <c>TextBlock</c>, which
        /// a hyperlink's automation peer does not read, so without an explicit name the link is announced unnamed.
        /// </summary>
        [Fact]
        public void RuntimeVariablesHyperlink_HasAnAutomationIdNameAndHelpText()
        {
            // Arrange
            var xaml = LoadMainWindow();

            // Act
            var hyperlink = xaml.Descendants()
                .Single(e => e.Name.LocalName == "Hyperlink"
                    && e.Attribute("Command")?.Value == "{Binding OpenRuntimeVariablesLinkCommand}");

            // Assert
            Assert.Equal("HyperlinkRuntimeVariables", hyperlink.Attribute("AutomationProperties.AutomationId")?.Value);
            Assert.Equal("{x:Static resx:Strings.Label_RuntimeVariablesLink}", hyperlink.Attribute("AutomationProperties.Name")?.Value);
            Assert.Equal(
                "{x:Static resx:Strings.Automation_HyperlinkRuntimeVariables_HelpText}",
                hyperlink.Attribute("AutomationProperties.HelpText")?.Value);
        }

        /// <summary>
        /// Verifies that the input with the given <c>AutomationId</c>, whose visible label ends with an asterisk, sets
        /// <c>AutomationProperties.IsRequiredForForm</c>.
        /// </summary>
        /// <param name="automationId">The input's <c>AutomationId</c>.</param>
        [Theory]
        [InlineData("TextBoxServiceName")]
        [InlineData("TextBoxProcessPath")]
        public void RequiredInput_IsRequiredForForm(string automationId)
        {
            // Arrange
            var xaml = LoadMainWindow();

            // Act
            var input = xaml.Descendants()
                .Single(e => e.Name.LocalName == "TextBox"
                    && e.Attribute("AutomationProperties.AutomationId")?.Value == automationId);

            // Assert
            Assert.Equal("True", input.Attribute("AutomationProperties.IsRequiredForForm")?.Value);
        }
    }
}
