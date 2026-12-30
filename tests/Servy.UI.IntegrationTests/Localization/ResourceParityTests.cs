using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Servy.Testing;
using Xunit;

namespace Servy.UI.IntegrationTests.Localization
{
    /// <summary>
    /// Guards the translated resource files (Simplified Chinese, French, German, Spanish, Japanese, Italian, European
    /// Portuguese, Brazilian Portuguese, Korean and Traditional Chinese) against the mistakes a translation can make: a key
    /// the English file does not have, a repeated key, an empty value, and a format placeholder that was dropped, added or
    /// escaped so that it prints literally.
    /// It also keeps the language names in one place: the Language menus of Servy and Servy Manager and the
    /// restart confirmation of <c>LanguageSwitcher</c> all read the <c>Language_*</c> entries of Servy.UI.
    /// </summary>
    /// <remarks>
    /// A key that is missing from a translation is allowed on purpose: the lookup falls back to the English
    /// text, so a string added in English does not have to wait for its translation.
    /// </remarks>
    public class ResourceParityTests
    {
        private static readonly string[] Cultures = { "zh-CN", "fr", "de", "es", "ja", "it", "pt-PT", "pt-BR", "ko", "zh-TW" };

        private static readonly Regex PlaceholderPattern = new Regex(@"\{(\d+)(?:[^}]*)\}", RegexOptions.Compiled);

        private const string LanguageNamePrefix = "Language_";

        private const string UiResourcesNamespace = "clr-namespace:Servy.UI.Resources;assembly=Servy.UI";

        private static readonly Regex XmlnsPattern = new Regex(@"xmlns:(?<prefix>\w+)=""(?<ns>[^""]*)""", RegexOptions.Compiled);

        private static readonly Regex MenuHeaderPattern =
            new Regex(@"Header=""\{x:Static\s+\w+:Strings\.(?<name>Language_\w+)\}""", RegexOptions.Compiled);

        private static readonly Regex LanguageNameReferencePattern =
            new Regex(@"\{x:Static\s+(?<prefix>\w+):Strings\.(?<name>Language_\w+)\}", RegexOptions.Compiled);

        private static readonly string[] Projects = { "Servy", "Servy.Manager", "Servy.UI", "Servy.Core" };

        public static TheoryData<string, string> ProjectsAndCultures
        {
            get
            {
                var data = new TheoryData<string, string>();
                foreach (var project in Projects)
                {
                    foreach (var culture in Cultures)
                    {
                        data.Add(project, culture);
                    }
                }

                return data;
            }
        }

        public static TheoryData<string, string> SatelliteAssemblies
        {
            get
            {
                var data = new TheoryData<string, string>();
                foreach (var assemblyName in new[] { "Servy.UI", "Servy.Core" })
                {
                    foreach (var culture in Cultures)
                    {
                        data.Add(assemblyName, culture);
                    }
                }

                return data;
            }
        }

        [Theory]
        [MemberData(nameof(ProjectsAndCultures))]
        public void Translation_HasNoKeyTheEnglishFileLacks(string project, string culture)
        {
            // Arrange
            var english = ReadResx(NeutralPath(project));
            var translated = ReadResx(TranslatedPath(project, culture));

            // Act
            var unknown = translated.Keys.Where(k => !english.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();

            // Assert
            Assert.NotEmpty(translated);
            Assert.Empty(unknown);
        }

        [Theory]
        [MemberData(nameof(ProjectsAndCultures))]
        public void Translation_HasNoBlankValueForANonBlankEnglishText(string project, string culture)
        {
            // Arrange
            var english = ReadResx(NeutralPath(project));
            var translated = ReadResx(TranslatedPath(project, culture));

            // Act
            var blank = translated
                .Where(p => string.IsNullOrWhiteSpace(p.Value) && english.TryGetValue(p.Key, out var text) && !string.IsNullOrWhiteSpace(text))
                .Select(p => p.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            // Assert
            Assert.Empty(blank);
        }

        [Theory]
        [MemberData(nameof(ProjectsAndCultures))]
        public void Translation_KeepsEveryFormatPlaceholderOfTheEnglishText(string project, string culture)
        {
            // Arrange
            var english = ReadResx(NeutralPath(project));
            var translated = ReadResx(TranslatedPath(project, culture));

            // Act
            var mismatches = translated
                .Where(p => english.TryGetValue(p.Key, out var text)
                    && (!Placeholders(text).SetEquals(Placeholders(p.Value)) || !RendersEveryArgument(text, p.Value)))
                .Select(p => p.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            // Assert
            Assert.Empty(mismatches);
        }

        [Theory]
        [MemberData(nameof(SatelliteAssemblies))]
        public void Build_PlacesTheSatelliteAssemblyNextToTheBinaries(string assemblyName, string culture)
        {
            // Arrange
            var satellite = Path.Combine(AppContext.BaseDirectory, culture, assemblyName + ".resources.dll");

            // Act
            var exists = File.Exists(satellite);

            // Assert
            Assert.True(exists, $"{assemblyName} was built without its {culture} satellite assembly at '{satellite}'.");
        }

        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void ApplicationResources_KeepNoCopyOfTheLanguageNames(string project)
        {
            // Arrange
            var english = ReadResx(NeutralPath(project));
            var translated = Cultures.SelectMany(culture => ReadResx(TranslatedPath(project, culture)).Keys).ToList();

            // Act
            var copies = english.Keys
                .Concat(translated)
                .Where(k => k.StartsWith(LanguageNamePrefix, StringComparison.Ordinal))
                .Distinct()
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            // Assert
            Assert.NotEmpty(english);
            Assert.NotEmpty(translated);
            Assert.Empty(copies);
        }

        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void LanguageMenu_ReadsEveryLanguageNameFromServyUI(string project)
        {
            // Arrange
            var xaml = ReadXamlWithoutComments(Path.Combine(FindRepositoryRoot(), "src", project, "Views", "MainWindow.xaml"));
            var uiNames = ReadResx(NeutralPath("Servy.UI"));
            var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in XmlnsPattern.Matches(xaml))
            {
                namespaces[match.Groups["prefix"].Value] = match.Groups["ns"].Value;
            }

            // Act
            var references = LanguageNameReferencePattern.Matches(xaml).Cast<Match>().ToList();
            var elsewhere = references
                .Where(m => !namespaces.TryGetValue(m.Groups["prefix"].Value, out var ns) || ns != UiResourcesNamespace)
                .Select(m => m.Value)
                .ToList();
            var unknown = references
                .Select(m => m.Groups["name"].Value)
                .Where(name => !uiNames.ContainsKey(name))
                .ToList();

            // Assert
            Assert.NotEmpty(references);
            Assert.Empty(elsewhere);
            Assert.Empty(unknown);
        }

        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void LanguageMenu_OffersEveryLanguageServyUINames(string project)
        {
            // Arrange
            var xaml = ReadXamlWithoutComments(Path.Combine(FindRepositoryRoot(), "src", project, "Views", "MainWindow.xaml"));
            var uiNames = ReadResx(NeutralPath("Servy.UI")).Keys
                .Where(k => k.StartsWith(LanguageNamePrefix, StringComparison.Ordinal))
                .ToList();

            // Act
            var headers = new HashSet<string>(
                MenuHeaderPattern.Matches(xaml).Cast<Match>().Select(m => m.Groups["name"].Value),
                StringComparer.Ordinal);
            var missing = uiNames.Where(name => !headers.Contains(name)).OrderBy(name => name, StringComparer.Ordinal).ToList();

            // Assert
            Assert.Equal(12, uiNames.Count);
            Assert.Empty(missing);
        }

        [Fact]
        public void ReadResx_RepeatedKey_ThrowsInvalidDataException()
        {
            // Arrange
            var path = Path.Combine(Path.GetTempPath(), "ServyResourceParityTests_" + Guid.NewGuid().ToString("N") + ".resx");
            File.WriteAllText(path,
                "<root><data name=\"Language_English\"><value>English</value></data>"
                + "<data name=\"Language_English\"><value>duplicate</value></data></root>");
            try
            {
                // Act
                var thrown = Assert.Throws<InvalidDataException>(
                    () => TestReflection.InvokeNonPublicStatic(typeof(ResourceParityTests), "ReadResx", path));

                // Assert
                Assert.Contains("Language_English", thrown.Message);
                Assert.Contains(path, thrown.Message);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// Reads a XAML file as text without its XML comments, so that commented-out markup does not count as live.
        /// </summary>
        private static string ReadXamlWithoutComments(string path)
        {
            var document = XDocument.Load(path);
            document.DescendantNodes().OfType<XComment>().Remove();
            return document.ToString(SaveOptions.DisableFormatting);
        }

        private static string NeutralPath(string project)
        {
            return Path.Combine(FindRepositoryRoot(), "src", project, "Resources", "Strings.resx");
        }

        private static string TranslatedPath(string project, string culture)
        {
            return Path.Combine(FindRepositoryRoot(), "src", project, "Resources", "Strings." + culture + ".resx");
        }

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "src", "Servy.Core", "Resources", "Strings.resx")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException($"The repository root was not found above '{AppContext.BaseDirectory}'.");
        }

        private static Dictionary<string, string> ReadResx(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"The resource file '{path}' was not found.", path);
            }

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var data in XDocument.Load(path).Root.Elements("data"))
            {
                var name = data.Attribute("name")?.Value;
                var value = data.Element("value")?.Value;
                if (name != null && value != null)
                {
                    // The compiled resource can keep the first entry, so a repeated key would hide the shipped text
                    if (result.ContainsKey(name))
                    {
                        throw new InvalidDataException($"Duplicate key {name} in {path}");
                    }

                    result[name] = value;
                }
            }

            return result;
        }

        /// <summary>
        /// Formats a translation with a distinct marker for each argument of the English text and checks that every
        /// marker shows up in the result, which an escaped placeholder such as <c>{{0}}</c> does not do.
        /// </summary>
        /// <param name="original">The English text, whose placeholders name the arguments to look for.</param>
        /// <param name="translated">The translated text that is formatted.</param>
        /// <returns>
        /// <see langword="true"/> if the English text has no placeholder or every argument is printed;
        /// <see langword="false"/> if an argument is missing or the translation is not a valid format string.
        /// </returns>
        private static bool RendersEveryArgument(string original, string translated)
        {
            var indices = Placeholders(original).Select(i => int.Parse(i, CultureInfo.InvariantCulture)).ToList();
            if (indices.Count == 0)
            {
                return true;
            }

            var arguments = Enumerable.Range(0, indices.Max() + 1).Select(i => $"__ARG_{i}__").ToArray();
            try
            {
                var rendered = string.Format(CultureInfo.InvariantCulture, translated, arguments.Cast<object>().ToArray());
                return indices.All(i => rendered.Contains(arguments[i]));
            }
            catch (FormatException)
            {
                // Reported as a mismatch so that the failing test names the key.
                return false;
            }
        }

        private static HashSet<string> Placeholders(string value)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in PlaceholderPattern.Matches(value ?? string.Empty))
            {
                found.Add(match.Groups[1].Value);
            }

            return found;
        }
    }
}
