using Servy.Manager.Utils;
using Servy.Testing;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Servy.Manager.UnitTests.Utils
{
    /// <summary>
    /// Tests for <see cref="OutsideClickSelection"/>, which clears the row selection of a grid when the user clicks
    /// elsewhere on the tab that shows it, and keeps it for a click on another tab.
    /// </summary>
    public class OutsideClickSelectionTests
    {
        /// <summary>
        /// Builds the content of a tab that holds a grid with two selected rows and a label, like the Services tab.
        /// </summary>
        /// <param name="tabContent">The content of the tab.</param>
        /// <param name="label">An element on the tab, outside the grid.</param>
        /// <returns>The grid, with two of its three rows selected.</returns>
        private static DataGrid CreateTabWithSelectedRows(out Grid tabContent, out TextBlock label)
        {
            var grid = new DataGrid { SelectionMode = DataGridSelectionMode.Extended, ItemsSource = new[] { "A", "B", "C" } };
            grid.SelectedItems.Add("A");
            grid.SelectedItems.Add("C");

            label = new TextBlock();
            tabContent = new Grid();
            tabContent.Children.Add(grid);
            tabContent.Children.Add(label);
            return grid;
        }

        [Fact]
        public void ClearOnClickOutside_ClickOnTheSameTabOutsideTheGrid_ClearsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out var label);

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(label, tabContent, grid);

                // Assert
                Assert.True(cleared);
                Assert.Empty(grid.SelectedItems);
            });
        }

        [Fact]
        public void ClearOnClickOutside_ClickOnANestedElementOutsideTheGrid_ClearsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out var label);
                tabContent.Children.Remove(label);
                tabContent.Children.Add(new Border { Child = label });

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(label, tabContent, grid);

                // Assert
                Assert.True(cleared);
                Assert.Empty(grid.SelectedItems);
            });
        }

        [Fact]
        public void ClearOnClickOutside_ClickOnAnotherTab_KeepsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out _);
                var otherTabButton = new Button();
                var otherTabContent = new Grid();
                otherTabContent.Children.Add(otherTabButton);

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(otherTabButton, tabContent, grid);

                // Assert
                Assert.False(cleared);
                Assert.Equal(new object[] { "A", "C" }, grid.SelectedItems.Cast<object>());
            });
        }

        [Fact]
        public void ClearOnClickOutside_ClickInsideTheGrid_KeepsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out _);

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(grid, tabContent, grid);

                // Assert
                Assert.False(cleared);
                Assert.Equal(new object[] { "A", "C" }, grid.SelectedItems.Cast<object>());
            });
        }

        [Fact]
        public void ClearOnClickOutside_ClickOnGridChild_KeepsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out _);
                grid.ApplyTemplate();
                Assert.True(VisualTreeHelper.GetChildrenCount(grid) > 0);
                var child = VisualTreeHelper.GetChild(grid, 0);

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(child, tabContent, grid);

                // Assert
                Assert.False(cleared);
                Assert.Equal(new object[] { "A", "C" }, grid.SelectedItems.Cast<object>());
            });
        }

        [Fact]
        public void ClearOnClickOutside_NoClickedElement_KeepsTheSelection()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateTabWithSelectedRows(out var tabContent, out _);

                // Act
                var cleared = OutsideClickSelection.ClearOnClickOutside(null, tabContent, grid);

                // Assert
                Assert.False(cleared);
                Assert.Equal(new object[] { "A", "C" }, grid.SelectedItems.Cast<object>());
            });
        }
    }
}
