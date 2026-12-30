using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the text cells of the Servy Manager services grid show no empty tooltip.
    /// </summary>
    public class ServicesGridToolTipTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Style</c>, <c>Trigger</c> and <c>TextBlock</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// Verifies that every text block of the main window with a bound tooltip uses the shared style, and that the style
        /// turns the tooltip off when the text is empty or <see langword="null"/>.
        /// </summary>
        [Fact]
        public void BoundToolTips_AreTurnedOffForAnEmptyText()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "MainWindow.xaml");
            var document = XDocument.Load(path);
            var style = document.Descendants(Presentation + "Style")
                .Single(element => element.Attribute(Xaml + "Key")?.Value == "NonEmptyTextBlockToolTipStyle");

            // Act
            var styles = document.Descendants(Presentation + "TextBlock")
                .Where(text => text.Attribute("ToolTip")?.Value.StartsWith("{Binding ", StringComparison.Ordinal) == true)
                .Select(text => text.Attribute("ToolTip").Value + " " + text.Attribute("Style")?.Value)
                .ToArray();
            var emptyTextSetters = new[] { string.Empty, "{x:Null}" }
                .Select(value => style.Descendants(Presentation + "Trigger")
                    .Single(trigger => trigger.Attribute("Property")?.Value == "Text" && trigger.Attribute("Value")?.Value == value)
                    .Elements(Presentation + "Setter")
                    .Select(setter => $"{setter.Attribute("Property")?.Value}={setter.Attribute("Value")?.Value}")
                    .ToArray())
                .ToArray();

            // Assert
            Assert.Equal(
                new[] { "Name", "DisplayName", "Description", "LogOnAs" }
                    .Select(column => $"{{Binding {column}}} {{StaticResource NonEmptyTextBlockToolTipStyle}}"),
                styles);
            Assert.All(emptyTextSetters, setters => Assert.Equal(new[] { "ToolTipService.IsEnabled=False" }, setters));
        }
    }
}
