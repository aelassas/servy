using System.Collections;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests the resource dictionary that gives the Visual Studio XAML designer a placeholder for the resource keys only the WPF
    /// Fluent theme defines, <c>Properties/DesignTimeResources.xaml</c>, and that it stays out of the app (issue #8644).
    /// </summary>
    public class DesignTimeResourcesTests
    {
        /// <summary>
        /// The path of the design-time dictionary in the Servy Manager project, as the project file writes it.
        /// </summary>
        private const string DictionaryPath = @"Properties\DesignTimeResources.xaml";

        /// <summary>
        /// The XAML namespace of <c>x:Key</c>.
        /// </summary>
        private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// Gets the folder of a project under <c>src</c>.
        /// </summary>
        /// <param name="project">The name of the project.</param>
        /// <returns>The absolute path of the folder.</returns>
        private static string GetProjectFolder(string project)
        {
            return Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", project);
        }

        /// <summary>
        /// Gets the XAML files of a project, without the design-time dictionary.
        /// </summary>
        /// <param name="project">The name of the project.</param>
        /// <returns>The parsed files.</returns>
        private static List<XDocument> LoadRuntimeXaml(string project)
        {
            var folder = GetProjectFolder(project);
            return Directory.EnumerateFiles(folder, "*.xaml", SearchOption.AllDirectories)
                .Where(file => Path.GetRelativePath(folder, file) != DictionaryPath)
                .Select(file => XDocument.Load(file))
                .ToList();
        }

        /// <summary>
        /// Gets the resource keys a XAML file defines.
        /// </summary>
        /// <param name="xaml">The parsed file.</param>
        /// <returns>The values of the <c>x:Key</c> attributes.</returns>
        private static IEnumerable<string> GetDefinedKeys(XDocument xaml)
        {
            return xaml.Descendants().Attributes(XamlNamespace + "Key").Select(attribute => attribute.Value);
        }

        /// <summary>
        /// Gets the resource keys a XAML file refers to by name. A reference to an implicit style, <c>{x:Type ...}</c>, is not a
        /// name.
        /// </summary>
        /// <param name="xaml">The parsed file.</param>
        /// <returns>The keys in the <c>StaticResource</c> and <c>DynamicResource</c> references.</returns>
        private static IEnumerable<string> GetReferencedKeys(XDocument xaml)
        {
            return xaml.Descendants().Attributes()
                .SelectMany(attribute => Regex.Matches(attribute.Value, @"\{(?:Static|Dynamic)Resource\s+(?:ResourceKey=)?(\w+)\s*\}"))
                .Select(match => match.Groups[1].Value);
        }

        /// <summary>
        /// Verifies that the design-time dictionary defines exactly the keys that Servy Manager refers to and that no XAML file of
        /// Servy Manager or Servy.UI defines, so the designer finds every key and no placeholder is left over.
        /// </summary>
        [Fact]
        public void Dictionary_DefinesEveryKeyOnlyTheFluentThemeDefines()
        {
            // Arrange
            var managerXaml = LoadRuntimeXaml("Servy.Manager");
            var definedKeys = managerXaml.Concat(LoadRuntimeXaml("Servy.UI")).SelectMany(GetDefinedKeys).ToHashSet();
            var fluentKeys = managerXaml.SelectMany(GetReferencedKeys).Where(key => !definedKeys.Contains(key)).Distinct().Order().ToList();

            // Act
            var designTimeKeys = GetDefinedKeys(XDocument.Load(Path.Combine(GetProjectFolder("Servy.Manager"), DictionaryPath))).Order();

            // Assert
            Assert.Contains("DataGridHeaderBorderBrush", fluentKeys);
            Assert.Equal(fluentKeys, designTimeKeys);
        }

        /// <summary>
        /// Verifies that the project file marks the dictionary with the metadata the Visual Studio XAML designer looks for.
        /// </summary>
        [Fact]
        public void ProjectFile_MarksTheDictionaryAsDesignTimeResources()
        {
            // Arrange
            var project = XDocument.Load(Path.Combine(GetProjectFolder("Servy.Manager"), "Servy.Manager.csproj"));

            // Act
            var item = Assert.Single(project.Descendants(), element => (string?)element.Attribute("Include") == DictionaryPath);

            // Assert
            Assert.Equal("None", item.Name.LocalName);
            Assert.Equal("true", (string?)item.Element("ContainsDesignTimeResources"));
        }

        /// <summary>
        /// Verifies that the dictionary is not compiled into Servy Manager, so it cannot replace a color of the Fluent theme at
        /// runtime. The compiled main window shows that the right resources are read.
        /// </summary>
        [Fact]
        public void Assembly_DoesNotContainTheDictionary()
        {
            // Arrange
            var assembly = typeof(App).Assembly;
            using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources");
            Assert.NotNull(stream);
            using var reader = new ResourceReader(stream);

            // Act
            var names = reader.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).ToList();

            // Assert
            Assert.Contains("views/mainwindow.baml", names);
            Assert.DoesNotContain(names, name => name.Contains("designtimeresources", StringComparison.OrdinalIgnoreCase));
        }
    }
}
