using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the console instructions text in the header row of the Servy Manager console view wraps inside the
    /// remaining width instead of being clipped on the right when its localized text (for example Portuguese or German)
    /// is longer than the space left beside the PID badge and the Resume button (issue #8305).
    /// </summary>
    public class ConsoleViewInfoTextTests
    {
        /// <summary>
        /// Matches one <c>TextBlock</c> start tag, attributes included.
        /// </summary>
        private static readonly Regex TextBlockTagPattern =
            new Regex(@"<TextBlock\b[^>]*>", RegexOptions.Compiled);

        /// <summary>
        /// Verifies that the <c>TextBlock</c> bound to <c>Strings.Console_Info</c> spans the star column and the last
        /// column of the header row, wraps, and keeps its text right-aligned.
        /// </summary>
        [Fact]
        public void ConsoleInfo_WrapsAcrossTheRemainingWidth()
        {
            // Arrange
            var path = Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "ConsoleView.xaml");
            var xaml = File.ReadAllText(path);

            // Act
            var tags = TextBlockTagPattern.Matches(xaml)
                .Cast<Match>()
                .Select(m => m.Value)
                .Where(tag => tag.Contains(@"Text=""{x:Static resx:Strings.Console_Info}"""))
                .ToArray();

            // Assert
            Assert.Single(tags);
            Assert.Matches(new Regex(@"\sGrid\.Column=""3"""), tags[0]);
            Assert.Matches(new Regex(@"\sGrid\.ColumnSpan=""2"""), tags[0]);
            Assert.Matches(new Regex(@"\sTextWrapping=""Wrap"""), tags[0]);
            Assert.Matches(new Regex(@"\sTextAlignment=""Right"""), tags[0]);
        }
    }
}
