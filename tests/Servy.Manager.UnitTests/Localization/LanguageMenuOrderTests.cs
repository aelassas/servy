using Servy.Core.Config;
using Servy.UI.Localization;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Localization
{
    /// <summary>
    /// Tests that the Language menu of the Servy Manager main window lists the languages in the canonical order
    /// the maintainer set on issue #8236, and that each of its items names one language in all its attributes.
    /// </summary>
    public class LanguageMenuOrderTests
    {
        /// <summary>
        /// Matches the <see cref="AppLanguage"/> member each Language menu item passes as its command parameter.
        /// </summary>
        private static readonly Regex CommandParameterPattern =
            new Regex(@"CommandParameter=""\{x:Static loc:AppLanguage\.(?<name>\w+)\}""", RegexOptions.Compiled);

        /// <summary>
        /// Matches one self-closing Language <c>MenuItem</c> element whose command parameter is an <see cref="AppLanguage"/> member,
        /// capturing the member name and the whole attribute text (any whitespace before the closing <c>/&gt;</c> is absorbed).
        /// </summary>
        private static readonly Regex LanguageMenuItemPattern =
            new Regex(@"<MenuItem\b(?<attrs>[^>]*CommandParameter=""\{x:Static loc:AppLanguage\.(?<name>\w+)\}""[^>]*)/>", RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>
        /// Verifies that the production <c>src/Servy.Manager/Views/MainWindow.xaml</c> offers "Follow system language"
        /// first and then English, French, German, Spanish, Portuguese (Brazil), Portuguese (European), Italian,
        /// Chinese (Simplified), Chinese (Traditional), Japanese and Korean, in that order.
        /// </summary>
        [Fact]
        public void LanguageMenu_ListsTheLanguagesInTheCanonicalOrder()
        {
            // Arrange
            var expected = new[]
            {
                AppLanguage.System,
                AppLanguage.English,
                AppLanguage.French,
                AppLanguage.German,
                AppLanguage.Spanish,
                AppLanguage.PortugueseBrazil,
                AppLanguage.PortuguesePortugal,
                AppLanguage.Italian,
                AppLanguage.ChineseSimplified,
                AppLanguage.TraditionalChinese,
                AppLanguage.Japanese,
                AppLanguage.Korean,
            };
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "MainWindow.xaml");
            var xaml = ReadXamlWithoutComments(path);

            // Act
            var actual = CommandParameterPattern.Matches(xaml)
                .Cast<Match>()
                .Select(m => (AppLanguage)Enum.Parse(typeof(AppLanguage), m.Groups["name"].Value))
                .ToArray();

            // Assert
            Assert.NotEmpty(actual);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the Language menu in <c>src/Servy.Manager/Views/MainWindow.xaml</c> has as many items as there are
        /// <see cref="AppLanguage"/> members, that each item binds its <c>Command</c> to <c>SetLanguageCommand</c>,
        /// and that each item's <c>Header</c>, <c>IsChecked</c> binding,
        /// <c>AutomationProperties.Name</c>, <c>AutomationProperties.AutomationId</c> and <c>AutomationProperties.HelpText</c>
        /// all name the same language as its <c>CommandParameter</c>.
        /// </summary>
        [Fact]
        public void LanguageMenu_EveryItemNamesTheSameLanguageInAllItsAttributes()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "MainWindow.xaml");
            var xaml = ReadXamlWithoutComments(path);

            // Act
            var items = LanguageMenuItemPattern.Matches(xaml).Cast<Match>().ToList();

            // Assert
            Assert.Equal(Enum.GetValues(typeof(AppLanguage)).Length, items.Count);
            foreach (var item in items)
            {
                var name = item.Groups["name"].Value;
                var attrs = item.Groups["attrs"].Value;
                var selected = name == nameof(AppLanguage.System) ? "IsSystemLanguageSelected" : $"Is{name}Selected";

                Assert.Contains("Command=\"{Binding SetLanguageCommand}\"", attrs);
                Assert.Contains($"Header=\"{{x:Static uires:Strings.Language_{name}}}\"", attrs);
                Assert.Contains($"IsChecked=\"{{Binding {selected}, Mode=OneWay}}\"", attrs);
                Assert.Contains($"AutomationProperties.Name=\"{{x:Static uires:Strings.Language_{name}}}\"", attrs);
                Assert.Contains($"AutomationProperties.AutomationId=\"Language{name}MenuItem\"", attrs);
                Assert.Contains($"AutomationProperties.HelpText=\"{{x:Static resx:Strings.Automation_Language{name}MenuItem_HelpText}}\"", attrs);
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
    }
}
