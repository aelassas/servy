using Servy.Core.Config;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Views
{
    /// <summary>
    /// Tests that the splash window draws its progress bar outline once, from the <c>ProgressBar</c> template's own
    /// overlay <c>Border</c>, instead of a second outer <c>Border</c> on top of it whose 0.7 stroke composites with the
    /// template's to about 0.91 (issue #8527).
    /// </summary>
    public class SplashWindowLayoutTests
    {
        /// <summary>
        /// The brush both copies of the progress bar outline used.
        /// </summary>
        private const string ProgressTrackBorderBrush = "{DynamicResource ProgressTrackBorderBrush}";

        /// <summary>
        /// The palette resource that gives an idle outline its opacity: 0.7 in Light and Dark, 1.0 in High Contrast.
        /// </summary>
        private const string ControlBorderIdleOpacity = "{DynamicResource ControlBorderIdleOpacity}";

        /// <summary>
        /// Verifies that only the <c>ProgressBar</c> itself references the progress track border brush, that its template
        /// draws exactly one overlay <c>Border</c> from the control's <c>BorderBrush</c>, and that the bar sits directly in
        /// the window's <c>StackPanel</c> with no wrapping <c>Grid</c>.
        /// </summary>
        [Fact]
        public void SplashProgressBar_OutlineIsDrawnOnceByItsTemplate()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Views", "SplashWindow.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var progressBar = xaml.Descendants()
                .SingleOrDefault(e => e.Name.LocalName == "ProgressBar"
                    && e.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.AutomationId" && a.Value == "SplashProgressBar"));
            if (progressBar == null)
            {
                throw new InvalidOperationException("No SplashProgressBar was parsed from " + path + ".");
            }

            var trackBorderBrushUsers = xaml.Descendants()
                .Where(e => e.Attributes().Any(a => a.Value == ProgressTrackBorderBrush))
                .Select(e => e.Name.LocalName)
                .ToArray();
            var templateOverlays = progressBar.Descendants()
                .Where(e => e.Name.LocalName == "Border" && e.Attribute("BorderBrush")?.Value == "{TemplateBinding BorderBrush}")
                .ToArray();

            // Assert
            Assert.Equal(new[] { "ProgressBar" }, trackBorderBrushUsers);
            Assert.Single(templateOverlays);
            Assert.Equal("StackPanel", progressBar.Parent?.Name.LocalName);
        }

        /// <summary>
        /// Verifies that no <c>Border</c> in the splash window carries a literal <c>Opacity</c>, and that both outlines (the
        /// window outline and the <c>ProgressBar</c> template's overlay) take theirs from the <c>ControlBorderIdleOpacity</c>
        /// palette resource, so High Contrast draws them fully opaque like every shared control outline (issue #8533).
        /// </summary>
        [Fact]
        public void SplashOutlines_TakeTheirOpacityFromThePalette()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Views", "SplashWindow.xaml");
            var xaml = XDocument.Load(path);

            // Act
            var borderOpacities = xaml.Descendants()
                .Where(e => e.Name.LocalName == "Border")
                .Select(e => e.Attribute("Opacity")?.Value)
                .Where(v => v != null)
                .ToArray();
            var literalOpacities = borderOpacities.Where(v => v != ControlBorderIdleOpacity).ToArray();

            // Assert
            Assert.Empty(literalOpacities);
            Assert.Equal(2, borderOpacities.Length);
        }
    }
}
