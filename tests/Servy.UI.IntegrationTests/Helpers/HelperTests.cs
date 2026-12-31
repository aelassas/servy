using Servy.Testing;
using Servy.UI.Resources;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Media3D;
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

        #region IsSelfOrDescendantOf Tests

        [Fact]
        public void IsSelfOrDescendantOf_SameElement_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var border = new Border();

                // Act
                var result = UI.Helpers.Helper.IsSelfOrDescendantOf(border, border);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsSelfOrDescendantOf_TemplateChild_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // A template child has no logical parent, so only the visual tree leads to the button.
                var button = new Button
                {
                    Template = new ControlTemplate(typeof(Button))
                    {
                        VisualTree = new FrameworkElementFactory(typeof(Border))
                    }
                };
                button.ApplyTemplate();
                var border = UI.Helpers.Helper.GetVisualChild<Border>(button);
                Assert.NotNull(border);

                // Act
                var result = UI.Helpers.Helper.IsSelfOrDescendantOf(border, button);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsSelfOrDescendantOf_RunInsideTextBlock_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // A Run is not a visual, so only the logical tree leads to the grid.
                var run = new Run("text");
                var textBlock = new TextBlock(run);
                var grid = new Grid();
                grid.Children.Add(textBlock);

                // Act
                var result = UI.Helpers.Helper.IsSelfOrDescendantOf(run, grid);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsSelfOrDescendantOf_HyperlinkInsideTextBlock_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // A Hyperlink is not a visual either, and here it is the parent of the Run that was clicked.
                var run = new Run("text");
                var hyperlink = new Hyperlink(run);
                var textBlock = new TextBlock(hyperlink);
                var grid = new Grid();
                grid.Children.Add(textBlock);

                // Act
                var result = UI.Helpers.Helper.IsSelfOrDescendantOf(run, grid);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsSelfOrDescendantOf_UnrelatedElement_ReturnsFalse()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new Grid();
                var source = new Border();
                var sibling = new Border();
                grid.Children.Add(source);
                grid.Children.Add(sibling);

                // Act
                var result = UI.Helpers.Helper.IsSelfOrDescendantOf(source, sibling);

                // Assert
                Assert.False(result);
            });
        }

        #endregion

        #region FormatDuration Tests

        [Theory]
        [InlineData(0, 0, 0, 0, "ms:0")]                 // Branch: Zero duration
        [InlineData(0, 0, 0, 500, "ms:500")]             // Branch: Milliseconds > 0
        [InlineData(0, 0, 30, 0, "s:30")]                // Branch: Seconds > 0
        [InlineData(0, 45, 0, 0, "m:45")]                // Branch: Minutes > 0
        [InlineData(5, 0, 0, 0, "h:5")]                  // Branch: TotalHours > 0
        [InlineData(26, 10, 5, 1, "h:26 m:10 s:5 ms:1")] // Branch: All components > 0
        [InlineData(0, 0, 0, -500, "-ms:500")]           // Branch: Negative milliseconds
        [InlineData(0, -45, -15, 0, "-m:45 s:15")]       // Branch: Negative compound duration
        public void FormatDuration_VariousTimeSpans_ReturnsExpectedFormat(
            int hours, int minutes, int seconds, int milliseconds, string expectedParts)
        {
            // Arrange
            var duration = new TimeSpan(0, hours, minutes, seconds, milliseconds);
            var expected = ExpectedDuration(expectedParts); // Built from the Unit_*Short templates of the current UI culture

            // Act
            var result = UI.Helpers.Helper.FormatDuration(duration);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void FormatDuration_FrenchRegionalUi_WritesTheFrenchUnitsWithANonBreakingSpace()
        {
            // Arrange
            var duration = new TimeSpan(0, 0, 0, 1, 500);

            using (new UiCultureScope("fr-FR"))
            {
                // Act
                var result = UI.Helpers.Helper.FormatDuration(duration);

                // Assert - 1 s 500 ms, each number and unit separated by U+00A0
                Assert.Equal("1\u00A0s 500\u00A0ms", result);
            }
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

        /// <summary>
        /// Writes <paramref name="value"/> into the unit template of the current UI culture, as the helper does.
        /// </summary>
        private static string Unit(string template, int value)
        {
            return string.Format(CultureInfo.CurrentUICulture, template, value);
        }

        /// <summary>
        /// Builds the expected duration text from <c>unit:value</c> parts (<c>h</c>, <c>m</c>, <c>s</c>, <c>ms</c>),
        /// with a leading <c>-</c> for a negative duration, using the Unit_*Short templates of the current UI culture.
        /// </summary>
        private static string ExpectedDuration(string parts)
        {
            var negative = parts.StartsWith("-", StringComparison.Ordinal);
            var texts = parts.TrimStart('-').Split(' ').Select(part =>
            {
                var pieces = part.Split(':');
                var value = int.Parse(pieces[1], CultureInfo.InvariantCulture);
                switch (pieces[0])
                {
                    case "h": return Unit(Strings.Unit_HoursShort, value);
                    case "m": return Unit(Strings.Unit_MinutesShort, value);
                    case "s": return Unit(Strings.Unit_SecondsShort, value);
                    default: return Unit(Strings.Unit_MillisecondsShort, value);
                }
            });
            return (negative ? "-" : string.Empty) + string.Join(" ", texts);
        }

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
            Assert.Equal("None: " + Unit(Strings.Unit_SecondsShort, 1), result);
        }

        [Fact]
        public void GetRowsInfo_CountOne_ReturnsOneFormat()
        {
            // Arrange & Act
            // Branch: if (count == 1)
            var result = UI.Helpers.Helper.GetRowsInfo(1, TimeSpan.FromSeconds(1), None, One, Many);

            // Assert
            Assert.Equal("One: " + Unit(Strings.Unit_SecondsShort, 1), result);
        }

        [Fact]
        public void GetRowsInfo_CountMany_ReturnsManyFormat()
        {
            // Arrange & Act
            // Branch: Default/Many
            var result = UI.Helpers.Helper.GetRowsInfo(1234, TimeSpan.FromSeconds(1), None, One, Many);

            // Assert
            var count = 1234.ToString("N0", CultureInfo.CurrentUICulture);
            Assert.Equal("Many: " + count + " " + Unit(Strings.Unit_SecondsShort, 1), result);
        }

        [Fact]
        public void GetRowsInfo_FrenchRegionalUi_FormatsTheCountWithTheFrenchGroupSeparator()
        {
            // Arrange
            using (new UiCultureScope("fr-FR"))
            {
                // Act
                var result = UI.Helpers.Helper.GetRowsInfo(1234, TimeSpan.FromSeconds(1), None, One, Many);

                // Assert - the fr-FR group separator comes from the host's culture data (U+202F under .NET ICU, U+00A0
                // under the NLS data of the net48 CI runner), so the expected count uses the running culture's separator
                var sep = CultureInfo.CurrentUICulture.NumberFormat.NumberGroupSeparator;
                Assert.Equal($"Many: 1{sep}234 1\u00A0s", result);
            }
        }

        #endregion

        #region IsDescendantOf Tests

        [Fact]
        public void IsDescendantOf_NullSource_ReturnsFalse()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: source == null
                var ancestor = new Border();

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(null, ancestor);

                // Assert
                Assert.False(result);
            });
        }

        [Fact]
        public void IsDescendantOf_NullAncestor_ReturnsFalse()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: source != null && ancestor == null
                var source = new Border();

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(source, null);

                // Assert
                Assert.False(result);
            });
        }

        [Fact]
        public void IsDescendantOf_SameElement_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: ReferenceEquals(current, ancestor) is true on the first iteration
                var border = new Border();

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(border, border);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsDescendantOf_TemplateChild_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: current is Visual -> VisualTreeHelper.GetParent
                // A template child has no logical parent, so only the visual tree leads to the button.
                var button = new Button
                {
                    Template = new ControlTemplate(typeof(Button))
                    {
                        VisualTree = new FrameworkElementFactory(typeof(Border))
                    }
                };
                button.ApplyTemplate();
                var border = UI.Helpers.Helper.GetVisualChild<Border>(button);
                Assert.NotNull(border);

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(border, button);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsDescendantOf_Visual3DChild_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: current is not Visual, current is Visual3D -> VisualTreeHelper.GetParent
                var parent = new ModelVisual3D();
                var child = new ModelVisual3D();
                parent.Children.Add(child);

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(child, parent);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsDescendantOf_RunInsideTextBlock_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: neither Visual nor Visual3D -> LogicalTreeHelper.GetParent
                var run = new Run("text");
                var textBlock = new TextBlock(run);
                var grid = new Grid();
                grid.Children.Add(textBlock);

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(run, grid);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsDescendantOf_HyperlinkInsideTextBlock_ReturnsTrue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: multiple logical-tree hops (Run -> Hyperlink -> TextBlock -> Grid)
                var run = new Run("text");
                var hyperlink = new Hyperlink(run);
                var textBlock = new TextBlock(hyperlink);
                var grid = new Grid();
                grid.Children.Add(textBlock);

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(run, grid);

                // Assert
                Assert.True(result);
            });
        }

        [Fact]
        public void IsDescendantOf_UnrelatedElement_ReturnsFalse()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                // Branch: loop exits when current reaches null without finding ancestor
                var grid = new Grid();
                var source = new Border();
                var sibling = new Border();
                grid.Children.Add(source);
                grid.Children.Add(sibling);

                // Act
                var result = UI.Helpers.Helper.IsDescendantOf(source, sibling);

                // Assert
                Assert.False(result);
            });
        }

        #endregion
    }
}
