using Servy.Testing;
using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace Servy.UI.IntegrationTests.Helpers
{
    public class HelperTests
    {
        #region GetVisualChild Tests

        [Fact]
        public void GetVisualChild_NoChildren_ReturnsNull()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: Loop i < GetChildrenCount (zero count)
                var border = new Border();

                // Force layout generation
                border.Measure(new Size(100, 100));
                border.Arrange(new Rect(0, 0, 100, 100));

                // Act
                var result = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(border);

                // Assert
                Assert.Null(result);
            });
        }

        [Fact]
        public void GetVisualChild_ImmediateChildFound_ReturnsChild()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: if (child is T t) return t;
                var grid = new Grid();
                var scrollViewer = new ScrollViewer();
                grid.Children.Add(scrollViewer);

                // Force WPF to build the visual tree in memory
                grid.Measure(new Size(100, 100));
                grid.Arrange(new Rect(0, 0, 100, 100));
                grid.UpdateLayout();

                // Act
                var result = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(grid);

                // Assert
                Assert.Same(scrollViewer, result);
            });
        }

        [Fact]
        public void GetVisualChild_DeepChildFound_ReturnsChild()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: var res = GetVisualChild<T>(child); if (res != null) return res;
                var grid = new Grid();
                var border = new Border();
                var scrollViewer = new ScrollViewer();

                grid.Children.Add(border);
                border.Child = scrollViewer;

                // Force WPF to build the deep visual tree in memory
                grid.Measure(new Size(100, 100));
                grid.Arrange(new Rect(0, 0, 100, 100));
                grid.UpdateLayout();

                // Act
                var result = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(grid);

                // Assert
                Assert.Same(scrollViewer, result);
            });
        }

        [Fact]
        public void GetVisualChild_SiblingWithoutMatch_ContinuesToNextChild()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: the for loop's back-edge - the first child and its subtree are not a
                // match, so both ifs are false on that iteration and the loop has to continue to
                // the next sibling instead of returning on i == 0.
                var grid = new Grid();
                var emptyBorder = new Border();
                var scrollViewer = new ScrollViewer();

                grid.Children.Add(emptyBorder);
                grid.Children.Add(scrollViewer);

                // Force WPF to build the visual tree in memory
                grid.Measure(new Size(100, 100));
                grid.Arrange(new Rect(0, 0, 100, 100));
                grid.UpdateLayout();

                // Act
                var result = UI.Helpers.Helper.GetVisualChild<ScrollViewer>(grid);

                // Assert
                Assert.Same(scrollViewer, result);
            });
        }

        #endregion

        #region FormatDuration Tests

        [Theory]
        [InlineData(0, 0, 0, 0, "0ms")]                  // Branch: Zero duration
        [InlineData(0, 0, 0, 500, "500ms")]              // Branch: Milliseconds > 0
        [InlineData(0, 0, 30, 0, "30s")]                 // Branch: Seconds > 0
        [InlineData(0, 45, 0, 0, "45m")]                 // Branch: Minutes > 0
        [InlineData(5, 0, 0, 0, "5h")]                   // Branch: TotalHours > 0
        [InlineData(26, 10, 5, 1, "26h 10m 5s 1ms")]     // Branch: All components > 0
        [InlineData(0, 0, 0, -500, "-500ms")]            // Branch: Negative milliseconds
        [InlineData(0, -45, -15, 0, "-45m 15s")]         // Branch: Negative compound duration
        public void FormatDuration_VariousTimeSpans_ReturnsExpectedFormat(
            int hours, int minutes, int seconds, int milliseconds, string expected)
        {
            // Arrange
            var duration = new TimeSpan(0, hours, minutes, seconds, milliseconds);

            // Act
            var result = UI.Helpers.Helper.FormatDuration(duration);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("ja", 26, 10, 5, 1, "26\u00A0\u6642\u9593 10\u00A0\u5206 5\u00A0\u79D2 1\u00A0\u30DF\u30EA\u79D2")] // jikan, fun, byo, miribyo
        [InlineData("zh-CN", 1, 5, 0, 0, "1\u00A0\u5C0F\u65F6 5\u00A0\u5206\u949F")]                                  // xiaoshi, fenzhong
        [InlineData("ko", 0, 0, 30, 0, "30\uCD08")]                                                                       // cho, no space
        [InlineData("de", 1, 5, 0, 0, "1\u00A0Std. 5\u00A0Min.")]
        [InlineData("fr", 0, -45, -15, 0, "-45\u00A0min 15\u00A0s")]
        public void FormatDuration_TranslatedUiCulture_WritesTheUnitsOfThatLanguage(
            string culture, int hours, int minutes, int seconds, int milliseconds, string expected)
        {
            // Arrange
            var duration = new TimeSpan(0, hours, minutes, seconds, milliseconds);

            using (new UiCultureScope(culture))
            {
                // Act
                var result = UI.Helpers.Helper.FormatDuration(duration);

                // Assert
                Assert.Equal(expected, result);
            }
        }

        [Fact]
        public void FormatDuration_ZeroDurationInJapanese_WritesZeroMillisecondsInJapanese()
        {
            // Arrange
            var duration = TimeSpan.Zero;

            using (new UiCultureScope("ja"))
            {
                // Act
                var result = UI.Helpers.Helper.FormatDuration(duration);

                // Assert - 0 miribyo, not the English 0ms
                Assert.Equal("0\u00A0\u30DF\u30EA\u79D2", result);
            }
        }

        #endregion

        #region FormatNumber Tests

        [Theory]
        [InlineData(123, "123")]
        [InlineData(1234, "1,234")]
        [InlineData(1000000, "1,000,000")]
        public void FormatNumber_EnglishUiWithGermanFormattingCulture_FollowsTheUiCulture(int number, string expected)
        {
            // Arrange
            var prev = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // The regional format is German, the display language English

                using (new UiCultureScope("en-US"))
                {
                    // Act
                    var result = UI.Helpers.Helper.FormatNumber(number);   // Comma-grouped, as the English UI writes it

                    // Assert
                    Assert.Equal(expected, result);
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = prev;
            }
        }

        [Theory]
        [InlineData("de", 1234, "1.234")]
        [InlineData("es", 1000000, "1.000.000")]
        [InlineData("ja", 1234, "1,234")]
        public void FormatNumber_TranslatedUiCulture_UsesTheGroupSeparatorOfThatLanguage(string culture, int number, string expected)
        {
            // Arrange
            var prev = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; // Only the display language may decide

                using (new UiCultureScope(culture))
                {
                    // Act
                    var result = UI.Helpers.Helper.FormatNumber(number);

                    // Assert
                    Assert.Equal(expected, result);
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = prev;
            }
        }

        [Fact]
        public void GetRowsInfo_GermanUi_FormatsTheCountWithTheGermanGroupSeparator()
        {
            // Arrange
            using (new UiCultureScope("de"))
            {
                // Act
                var result = UI.Helpers.Helper.GetRowsInfo(1234, TimeSpan.FromSeconds(1), None, One, Many);

                // Assert - 1.234, and the German unit for the second
                Assert.Equal("Many: 1.234 1\u00A0Sek.", result);
            }
        }

        #endregion

        #region GetRowsInfo Tests

        private const string None = "None: {1}";
        private const string One = "One: {1}";
        private const string Many = "Many: {0} {1}";

        [Fact]
        public void GetRowsInfo_CountZero_ReturnsNoneFormat()
        {
            // Arrange & Act
            // Branch: if (count == 0)
            var result = UI.Helpers.Helper.GetRowsInfo(0, TimeSpan.FromSeconds(1), None, One, Many);

            // Assert
            Assert.Equal("None: 1s", result);
        }

        [Fact]
        public void GetRowsInfo_CountOne_ReturnsOneFormat()
        {
            // Arrange & Act
            // Branch: if (count == 1)
            var result = UI.Helpers.Helper.GetRowsInfo(1, TimeSpan.FromSeconds(1), None, One, Many);

            // Assert
            Assert.Equal("One: 1s", result);
        }

        [Fact]
        public void GetRowsInfo_CountMany_ReturnsManyFormat()
        {
            // Arrange & Act
            // Branch: Default/Many
            var result = UI.Helpers.Helper.GetRowsInfo(1234, TimeSpan.FromSeconds(1), None, One, Many);

            // Assert
            Assert.Equal("Many: 1,234 1s", result);
        }

        #endregion
    }
}
