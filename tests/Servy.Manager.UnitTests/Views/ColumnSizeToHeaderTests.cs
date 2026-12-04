using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the Servy Manager grid columns whose localized header is longer than their former fixed width are sized
    /// to their header, so a translated header such as <c>Ouvrir une session en tant que</c> and its sort glyph are not
    /// clipped on first run or after a column reset (issue #8292).
    /// </summary>
    public class ColumnSizeToHeaderTests
    {
        /// <summary>
        /// Matches one <c>DataGridTemplateColumn</c> start tag, attributes included.
        /// </summary>
        private static readonly Regex ColumnTagPattern =
            new Regex(@"<DataGridTemplateColumn\b[^>]*>", RegexOptions.Compiled);

        /// <summary>
        /// Matches a <c>Width="SizeToHeader"</c> attribute (not <c>MinWidth</c> or <c>MaxWidth</c>).
        /// </summary>
        private static readonly Regex SizeToHeaderWidthPattern =
            new Regex(@"\sWidth=""SizeToHeader""", RegexOptions.Compiled);

        /// <summary>
        /// Verifies that the named column in the given production view under <c>src/Servy.Manager/Views</c> has
        /// <c>Width="SizeToHeader"</c> and keeps its <c>MinWidth</c>.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <param name="columnName">The column's <c>x:Name</c>.</param>
        /// <param name="expectedMinWidth">The column's expected <c>MinWidth</c> value.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "ColLogOnAs", "80")]
        [InlineData("MainWindow.xaml", "ColDisplayName", "120")]
        [InlineData("LogsView.xaml", "ColLogEventId", "70")]
        public void Column_SizesToHeader(string relativePath, string columnName, string expectedMinWidth)
        {
            // Arrange
            var segments = new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views" }
                .Concat(relativePath.Split('/'))
                .ToArray();
            var xaml = File.ReadAllText(Path.Combine(segments));
            var namePattern = new Regex(@"\sx:Name=""" + columnName + @"""");
            var minWidthPattern = new Regex(@"\sMinWidth=""" + expectedMinWidth + @"""");

            // Act
            var columns = ColumnTagPattern.Matches(xaml)
                .Cast<Match>()
                .Select(m => m.Value)
                .Where(tag => namePattern.IsMatch(tag))
                .ToArray();

            // Assert
            Assert.Single(columns);
            Assert.Matches(SizeToHeaderWidthPattern, columns[0]);
            Assert.Matches(minWidthPattern, columns[0]);
        }
    }
}
