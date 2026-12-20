using Servy.Core.Config;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Theming
{
    /// <summary>
    /// Tests that the implicit <c>TabControl</c> and <c>TabItem</c> styles live once, in
    /// <c>src/Servy.UI/Theming/SharedStyles.xaml</c>, and that the desktop app and Servy Manager both merge that
    /// dictionary instead of keeping their own copy (issue #8511).
    /// </summary>
    public class SharedStylesTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Style</c> and <c>ResourceDictionary</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// The pack URI both <c>App.xaml</c> files use to merge the shared styles.
        /// </summary>
        private const string SharedStylesSource = "pack://application:,,,/Servy.UI;component/Theming/SharedStyles.xaml";

        /// <summary>
        /// Loads a XAML file of the repository.
        /// </summary>
        /// <param name="relativePath">The path under the repository root, one segment per element.</param>
        /// <returns>The parsed document.</returns>
        private static XDocument LoadXaml(params string[] relativePath)
        {
            var path = Path.Combine(new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory) }.Concat(relativePath).ToArray());
            return XDocument.Load(path);
        }

        /// <summary>
        /// Returns the <c>TargetType</c> of every <c>Style</c> in a document that has no <c>x:Key</c>, so applies implicitly.
        /// </summary>
        /// <param name="document">The parsed XAML document.</param>
        /// <returns>The target types, in document order.</returns>
        private static string[] ImplicitStyleTargets(XDocument document)
        {
            return document.Descendants(Presentation + "Style")
                .Where(style => style.Attribute(Xaml + "Key") == null)
                .Select(style => style.Attribute("TargetType")?.Value ?? string.Empty)
                .ToArray();
        }

        /// <summary>
        /// Verifies that the shared dictionary defines exactly one implicit style for each tab control type.
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        [Theory]
        [InlineData("TabControl")]
        [InlineData("TabItem")]
        public void SharedStyles_DefinesOneImplicitStyle(string targetType)
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");

            // Act
            var targets = ImplicitStyleTargets(document);

            // Assert
            Assert.Single(targets, target => target == targetType);
        }

        /// <summary>
        /// Verifies that the tab header hover uses the dedicated tab hover brushes, not the data grid row hover,
        /// which equals the tab header background in the dark and high-contrast palettes (issue #8512).
        /// </summary>
        [Fact]
        public void SharedStyles_TabItemHover_UsesTheTabItemHoverBrushes()
        {
            // Arrange
            var tabItemStyle = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "Style")
                .Single(style => style.Attribute("TargetType")?.Value == "TabItem");

            // Act
            var hoverSetters = tabItemStyle.Descendants(Presentation + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == "IsMouseOver")
                .Elements(Presentation + "Setter")
                .ToDictionary(setter => setter.Attribute("Property")!.Value, setter => setter.Attribute("Value")?.Value);

            // Assert
            Assert.Equal("{DynamicResource TabItemHoverBackgroundBrush}", hoverSetters["Background"]);
            Assert.Equal("{DynamicResource TabItemHoverForegroundBrush}", hoverSetters["Foreground"]);
        }

        /// <summary>
        /// Verifies that each application merges the shared dictionary into its application resources.
        /// </summary>
        /// <param name="project">The application project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void AppXaml_MergesSharedStyles(string project)
        {
            // Arrange
            var document = LoadXaml("src", project, "App.xaml");

            // Act
            var sources = document.Descendants(Presentation + "ResourceDictionary")
                .Select(dictionary => dictionary.Attribute("Source")?.Value)
                .Where(source => source != null)
                .ToArray();

            // Assert
            Assert.Contains(SharedStylesSource, sources);
        }

        /// <summary>
        /// Verifies that neither main window keeps its own copy of the tab styles.
        /// </summary>
        /// <param name="project">The application project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void MainWindow_DoesNotRedefineTheTabStyles(string project)
        {
            // Arrange
            var document = LoadXaml("src", project, "Views", "MainWindow.xaml");

            // Act
            var targets = ImplicitStyleTargets(document);

            // Assert
            Assert.NotEmpty(document.Descendants(Presentation + "TabControl"));
            Assert.DoesNotContain("TabControl", targets);
            Assert.DoesNotContain("TabItem", targets);
        }
    }
}
