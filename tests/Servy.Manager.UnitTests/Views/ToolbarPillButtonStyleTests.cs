using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the shared toolbar pill button style of Servy Manager dims a disabled pill, so the Dependencies tab
    /// Refresh pill does not look clickable while its asynchronous command runs (issue #8548), and that its pressed brush
    /// overrides its hover brush (issue #8861).
    /// </summary>
    public class ToolbarPillButtonStyleTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Style</c>, <c>Trigger</c> and <c>Setter</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// The opacity of a disabled pill, the value the main branch uses for every disabled button.
        /// </summary>
        private const string DisabledOpacity = "0.55";

        /// <summary>
        /// Verifies that <c>ToolbarPillButtonStyle</c> in <c>src/Servy.Manager/App.xaml</c> uses an
        /// <c>IsEnabled=False</c> trigger to set the opacity of the pill border to the disabled-button opacity.
        /// </summary>
        [Fact]
        public void ToolbarPillButtonStyle_DimsTheBorderWhenDisabled()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.xaml");
            var style = XDocument.Load(path)
                .Descendants(Presentation + "Style")
                .Single(e => e.Attribute(Xaml + "Key")?.Value == "ToolbarPillButtonStyle");

            // Act
            var setters = style.Descendants(Presentation + "Trigger")
                .Where(trigger => trigger.Attribute("Property")?.Value == "IsEnabled" && trigger.Attribute("Value")?.Value == "False")
                .Elements(Presentation + "Setter")
                .Select(setter => $"{setter.Attribute("TargetName")?.Value}.{setter.Attribute("Property")?.Value}={setter.Attribute("Value")?.Value}")
                .ToArray();

            // Assert
            Assert.Equal(new[] { "border.Opacity=" + DisabledOpacity }, setters);
        }

        /// <summary>
        /// Verifies that <c>ToolbarPillButtonStyle</c> sets the hover brush while the mouse is over the pill and the pressed
        /// brush while it is pressed, with the pressed trigger after the hover trigger so it wins when both apply (issue #8861).
        /// </summary>
        [Fact]
        public void ToolbarPillButtonStyle_PressedBrushOverridesTheHoverBrush()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.xaml");
            var style = XDocument.Load(path)
                .Descendants(Presentation + "Style")
                .Single(e => e.Attribute(Xaml + "Key")?.Value == "ToolbarPillButtonStyle");
            var triggers = style.Descendants(Presentation + "ControlTemplate.Triggers")
                .Single()
                .Elements(Presentation + "Trigger");

            // Act
            var states = triggers
                .Where(trigger => trigger.Attribute("Property")?.Value == "IsMouseOver" || trigger.Attribute("Property")?.Value == "IsPressed")
                .SelectMany(trigger => trigger.Elements(Presentation + "Setter").Select(setter =>
                    $"{trigger.Attribute("Property")?.Value}={trigger.Attribute("Value")?.Value} " +
                    $"{setter.Attribute("TargetName")?.Value}.{setter.Attribute("Property")?.Value}={setter.Attribute("Value")?.Value}"))
                .ToArray();

            // Assert
            Assert.Equal(
                new[]
                {
                    "IsMouseOver=True border.Background={StaticResource AccentHoverBrush}",
                    "IsPressed=True border.Background={StaticResource AccentPressedBrush}",
                },
                states);
        }
    }
}
