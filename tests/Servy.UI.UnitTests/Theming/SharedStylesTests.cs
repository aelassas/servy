using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Servy.UI.UnitTests.Theming
{
    /// <summary>
    /// Tests that every <c>StaticResource</c> key used by a XAML file of the desktop app and of Servy Manager is defined
    /// (issue #8612).
    /// </summary>
    public class SharedStylesTests
    {
        /// <summary>
        /// Verifies that every <c>StaticResource</c> key a XAML file of the project uses is defined in that file or in the
        /// <c>App.xaml</c> of the project, which merges no other dictionary on this branch. An undefined key compiles and
        /// only fails when the view is loaded (issue #8612). <c>Servy.UI</c> has no row, because its only XAML file uses
        /// no <c>StaticResource</c> key.
        /// </summary>
        /// <param name="project">The project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void XamlFiles_StaticResourceKeys_AreDefined(string project)
        {
            // Arrange
            var root = AppConfig.FindRepoRoot(AppContext.BaseDirectory);
            var definition = new Regex("x:Key=\"([A-Za-z0-9_]+)\"");
            var use = new Regex("\\{StaticResource ([A-Za-z0-9_]+)\\}");
            string[] KeysOf(string text) => definition.Matches(text).Cast<Match>().Select(match => match.Groups[1].Value).ToArray();
            var appKeys = KeysOf(File.ReadAllText(Path.Combine(root, "src", project, "App.xaml")));
            var files = Directory.GetFiles(Path.Combine(root, "src", project), "*.xaml", SearchOption.AllDirectories)
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    && !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .ToArray();

            // Act
            var used = files
                .SelectMany(path => use.Matches(File.ReadAllText(path)).Cast<Match>().Select(match => (path, key: match.Groups[1].Value)))
                .ToArray();
            var undefined = used
                .Where(item => !appKeys.Contains(item.key) && !KeysOf(File.ReadAllText(item.path)).Contains(item.key))
                .Select(item => Path.GetFileName(item.path) + ": " + item.key)
                .ToArray();

            // Assert
            Assert.NotEmpty(used);
            Assert.Empty(undefined);
        }
    }
}
