using Moq;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Manager.Models;
using Servy.Manager.Services;
using Servy.Manager.Utils;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI.Services;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests the corner above the vertical scrollbar of the services and logs grids, which scroll sideways (issue #8622): it
    /// looks like the column headers, it has no divider of its own, and column headers that are scrolled out do not show in it.
    /// The last column header keeps its right border in the services grid (issue #8627) and has none in the logs grid. Also
    /// tests the background of an idle row and of the row under the mouse in both grids (issue #8638). Each
    /// grid is loaded from the XAML of its view and laid out without a window, on the thread of the shared test
    /// <see cref="Application"/>, with the Windows theme of the machine that runs the test. It is not rendered to a bitmap:
    /// that sometimes kept the .NET Framework test host from exiting after the last test, so the recorded drawings are compared
    /// instead.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class ScrollableGridHeaderCornerTests
    {
        /// <summary>
        /// The name of the services grid in <c>MainWindow.xaml</c>.
        /// </summary>
        private const string ServicesGrid = "ServicesDataGrid";

        /// <summary>
        /// The name of the logs grid in <c>LogsView.xaml</c>.
        /// </summary>
        private const string LogsGrid = "LogsDataGrid";

        /// <summary>
        /// A width at which the columns of both grids do not fit, so the grids scroll sideways.
        /// </summary>
        private const int NarrowWidth = 400;

        /// <summary>
        /// A width at which all columns of both grids fit.
        /// </summary>
        private const int WideWidth = 1600;

        /// <summary>
        /// The height the grids are laid out at.
        /// </summary>
        private const int GridHeight = 300;

        /// <summary>
        /// The number of rows in a grid, enough to scroll at <see cref="GridHeight"/>.
        /// </summary>
        private const int RowCount = 50;

        /// <summary>
        /// Builds a laid-out grid on the thread of the shared test application and runs <paramref name="test"/> on it there. The
        /// keyed resources the grids take from the Servy Manager <c>App.xaml</c> are replaced by placeholders for the duration of
        /// the call.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="width">The width to lay the grid out at.</param>
        /// <param name="test">The test body. It gets the element that was laid out and the grid in it.</param>
        private static void OnGrid(string gridName, int width, Action<FrameworkElement, DataGrid> test)
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
            {
                var resources = new ResourceDictionary
                {
                    { "DataGridSelectionColorsStyle", new Style(typeof(DataGrid)) },
                    { "RowHoverBrush", Brushes.LightGray },
                };
                app.Resources.MergedDictionaries.Add(resources);
                try
                {
                    var root = LoadGrid(gridName);
                    root.Width = width;
                    root.Height = GridHeight;
                    var grid = root.Children.OfType<DataGrid>().Single();
                    grid.ItemsSource = CreateRows(gridName, RowCount);
                    UpdateLayout(root);

                    test(root, grid);
                }
                finally
                {
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
        }

        /// <summary>
        /// Loads a grid from the XAML of its view, with the resources of the view. The event handlers and the references of the
        /// column menu to the columns are left out, because they need the code-behind of the view.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>A panel that holds the grid.</returns>
        private static Grid LoadGrid(string gridName)
        {
            var file = gridName == ServicesGrid ? "MainWindow.xaml" : "LogsView.xaml";
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", file);
            var xaml = Regex.Replace(File.ReadAllText(path), "\"clr-namespace:([\\w.]+)\"", "\"clr-namespace:$1;assembly=Servy.Manager\"");
            var view = XDocument.Parse(xaml).Root;
            XNamespace presentation = view.GetDefaultNamespace();
            XNamespace language = view.GetNamespaceOfPrefix("x");

            var grid = view.Descendants(presentation + "DataGrid").Single(element => element.Attribute(language + "Name")?.Value == gridName);
            grid.Descendants(presentation + "EventSetter").Remove();
            grid.DescendantsAndSelf().Attributes().Where(attribute =>
                attribute.Name == "Click"
                || attribute.Name == "Opened"
                || attribute.Name == "KeyDown"
                || attribute.Name == "PreviewMouseLeftButtonDown"
                || attribute.Value.StartsWith("{x:Reference ", StringComparison.Ordinal)).Remove();

            var root = new XElement(
                presentation + "Grid",
                view.Attributes().Where(attribute => attribute.IsNamespaceDeclaration),
                new XAttribute("UseLayoutRounding", "True"),
                new XAttribute("SnapsToDevicePixels", "True"),
                new XElement(presentation + "Grid.Resources", view.Element(presentation + view.Name.LocalName + ".Resources").Elements()),
                grid);
            return (Grid)XamlReader.Parse(root.ToString(SaveOptions.DisableFormatting));
        }

        /// <summary>
        /// Creates the rows of a grid.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="count">The number of rows.</param>
        /// <returns>The rows.</returns>
        private static IEnumerable CreateRows(string gridName, int count)
        {
            if (gridName == LogsGrid)
            {
                return Enumerable.Range(1, count)
                    .Select(i => new LogEntryModel { EventId = i, Level = EventLogLevel.Information, Message = "message " + i })
                    .ToList();
            }

            return Enumerable.Range(1, count)
                .Select(i => new ServiceRowViewModel(new Service { Name = "service " + i }, Mock.Of<IServiceCommands>(), Mock.Of<ICursorService>()))
                .ToList();
        }

        /// <summary>
        /// Lays out an element at its own size, including the work the layout leaves for the dispatcher.
        /// </summary>
        /// <param name="root">The element.</param>
        private static void UpdateLayout(FrameworkElement root)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(root.Width, root.Height));
                root.Arrange(new Rect(0, 0, root.Width, root.Height));
                root.UpdateLayout();
                root.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            }
        }

        /// <summary>
        /// Gets the elements of a type below an element in the visual tree.
        /// </summary>
        /// <typeparam name="T">The type of the elements.</typeparam>
        /// <param name="parent">The element to search below.</param>
        /// <returns>The elements, in tree order.</returns>
        private static IEnumerable<T> GetDescendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                {
                    yield return match;
                }

                foreach (var descendant in GetDescendants<T>(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary>
        /// Gets the bounds of an element inside the element that was laid out.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="root">The element that was laid out.</param>
        /// <returns>The bounds in device-independent pixels.</returns>
        private static Rect GetBounds(FrameworkElement element, FrameworkElement root)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), root), element.RenderSize);
        }

        /// <summary>
        /// Moves the mouse of the test thread over an element, the way WPF does after a hit test, so <c>IsMouseOver</c> changes on
        /// the element and its ancestors.
        /// </summary>
        /// <param name="element">The element, or <see langword="null"/> to move the mouse away.</param>
        private static void MoveMouseOver(IInputElement element)
        {
            TestReflection.InvokeNonPublic(Mouse.PrimaryDevice, "ChangeMouseOver", element, Environment.TickCount);
        }

        /// <summary>
        /// Gets the vertical scrollbar of a grid.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <returns>The scrollbar.</returns>
        private static ScrollBar GetVerticalScrollBar(DataGrid grid)
        {
            return GetDescendants<ScrollBar>(grid).Single(bar => bar.Name == "PART_VerticalScrollBar");
        }

        /// <summary>
        /// Gets the headers of the visible columns of a grid, in display order.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <returns>The column headers.</returns>
        private static DataGridColumnHeader[] GetColumnHeaders(DataGrid grid)
        {
            return GetDescendants<DataGridColumnHeader>(grid)
                .Where(header => header.Column != null && header.Column.Visibility == Visibility.Visible)
                .OrderBy(header => header.Column.DisplayIndex)
                .ToArray();
        }

        /// <summary>
        /// Gets the columns whose header draws no divider at its right edge.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <returns>The columns, in display order.</returns>
        private static DataGridColumn[] GetColumnsWithoutDivider(DataGrid grid)
        {
            return GetColumnHeaders(grid)
                .Where(header => CountVerticalLines(header, true) == 0)
                .Select(header => header.Column)
                .ToArray();
        }

        /// <summary>
        /// Gets the empty header in the corner above the vertical scrollbar.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <returns>The header.</returns>
        private static DataGridColumnHeader GetCornerHeader(DataGrid grid)
        {
            return GetDescendants<Canvas>(grid).SelectMany(canvas => canvas.Children.OfType<DataGridColumnHeader>()).Single();
        }

        /// <summary>
        /// Gets the shapes of a drawing, including those in nested groups.
        /// </summary>
        /// <param name="drawing">The drawing.</param>
        /// <returns>The shapes.</returns>
        private static IEnumerable<GeometryDrawing> GetShapes(DrawingGroup drawing)
        {
            return drawing.Children.OfType<GeometryDrawing>()
                .Concat(drawing.Children.OfType<DrawingGroup>().SelectMany(GetShapes));
        }

        /// <summary>
        /// Gets the shapes a column header draws behind its content.
        /// </summary>
        /// <param name="header">The column header.</param>
        /// <returns>The shapes.</returns>
        private static GeometryDrawing[] GetBackgroundShapes(DataGridColumnHeader header)
        {
            var drawing = VisualTreeHelper.GetDrawing(GetDescendants<Border>(header).First());
            Assert.True(drawing != null, "The column header draws nothing.");

            return GetShapes(drawing).ToArray();
        }

        /// <summary>
        /// Describes a brush by its colors.
        /// </summary>
        /// <param name="brush">The brush.</param>
        /// <returns>The color, or the offset and color of every gradient stop.</returns>
        private static string DescribeBrush(Brush brush)
        {
            var gradient = brush as GradientBrush;
            return gradient == null
                ? Convert.ToString(brush, CultureInfo.InvariantCulture)
                : string.Join(" ", gradient.GradientStops.Select(stop => stop.Offset.ToString(CultureInfo.InvariantCulture) + "=" + stop.Color));
        }

        /// <summary>
        /// Describes the shapes a column header draws over its full width, which are its background and its bottom line: the
        /// vertical position, height and colors of each shape.
        /// </summary>
        /// <param name="header">The column header.</param>
        /// <returns>One line per shape.</returns>
        private static string[] DescribeBackground(DataGridColumnHeader header)
        {
            return GetBackgroundShapes(header)
                .Where(shape => Math.Abs(shape.Bounds.Width - header.ActualWidth) < 0.001)
                .Select(shape => string.Format(
                    CultureInfo.InvariantCulture, "{0:0.##}+{1:0.##} {2}", shape.Bounds.Top, shape.Bounds.Height, DescribeBrush(shape.Brush)))
                .ToArray();
        }

        /// <summary>
        /// Counts the vertical lines a column header draws, which are the shapes that are narrower than the header.
        /// </summary>
        /// <param name="header">The column header.</param>
        /// <param name="atRightEdge">Whether to count only the lines at the right edge of the header.</param>
        /// <returns>The number of lines.</returns>
        private static int CountVerticalLines(DataGridColumnHeader header, bool atRightEdge)
        {
            return GetBackgroundShapes(header)
                .Where(shape => shape.Bounds.Width < header.ActualWidth - 0.001)
                .Count(shape => !atRightEdge || Math.Abs(shape.Bounds.Right - header.ActualWidth) < 0.001);
        }

        /// <summary>
        /// Gets the number of dividers at the right edge of the last visible column header. The services grid keeps that
        /// divider, like the ones between the columns (issue #8627). The logs grid has none.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>The number of dividers.</returns>
        private static int GetLastDividerCount(string gridName)
        {
            return gridName == ServicesGrid ? 1 : 0;
        }

        /// <summary>
        /// Verifies that, scrolled to the last column, the corner fills the cell above the vertical scrollbar and draws the same
        /// background and bottom line as the last column header without a vertical line, and that the last column header draws the
        /// same vertical lines as the one before it in the services grid and none in the logs grid.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void Corner_NextToTheLastColumnHeader_ContinuesItWithoutDivider(string gridName)
        {
            OnGrid(gridName, NarrowWidth, (root, grid) =>
            {
                // Arrange
                GetDescendants<ScrollViewer>(grid).First().ScrollToRightEnd();
                UpdateLayout(root);
                var headers = GetColumnHeaders(grid);
                var lastHeader = headers.Last();
                var expectedLines = gridName == ServicesGrid ? CountVerticalLines(headers[headers.Length - 2], false) : 0;
                var corner = GetCornerHeader(grid);
                var scrollBar = GetBounds(GetVerticalScrollBar(grid), root);
                Assert.True(scrollBar.Width > 0);

                // Act
                var headerBounds = GetBounds(lastHeader, root);
                var cornerBounds = GetBounds(corner, root);
                var headerBackground = DescribeBackground(lastHeader);
                var cornerBackground = DescribeBackground(corner);

                // Assert
                // Above 100% the edges are not whole numbers, so they match only within floating-point error (issue #8935)
                const double tolerance = 0.001;
                Assert.InRange(headerBounds.Right, scrollBar.Left - scrollBar.Width - tolerance, scrollBar.Left + tolerance);
                Assert.Equal(scrollBar.Left, cornerBounds.Left, 3);
                Assert.Equal(headerBounds.Top, cornerBounds.Top, 3);
                Assert.Equal(headerBounds.Bottom, cornerBounds.Bottom, 3);
                Assert.Equal(scrollBar.Right, cornerBounds.Right, 3);
                Assert.Equal(scrollBar.Top, cornerBounds.Bottom, 3);
                Assert.NotEmpty(headerBackground);
                Assert.Equal(headerBackground, cornerBackground);
                Assert.Equal(expectedLines, CountVerticalLines(lastHeader, false));
                Assert.Equal(GetLastDividerCount(gridName), CountVerticalLines(lastHeader, true));
                Assert.Equal(0, CountVerticalLines(corner, false));
            });
        }

        /// <summary>
        /// Verifies that the header row is clipped where the corner starts at five sampled scroll positions, while column
        /// headers continue beyond it.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void ScrolledColumnHeaders_DoNotShowInTheCorner(string gridName)
        {
            OnGrid(gridName, NarrowWidth, (root, grid) =>
            {
                // Arrange
                var scrollViewer = GetDescendants<ScrollViewer>(grid).First();
                var headerRow = GetDescendants<DataGridColumnHeadersPresenter>(grid).Single();
                var scrollBar = GetBounds(GetVerticalScrollBar(grid), root);
                Assert.True(scrollViewer.ScrollableWidth > scrollBar.Width);
                Assert.True(GetBounds(GetColumnHeaders(grid).Last(), root).Right > scrollBar.Right);

                var offsets = new List<double>();

                // Act
                var rightEdges = new[] { 0, 0.25, 0.5, 0.75, 1 }.Select(position =>
                {
                    scrollViewer.ScrollToHorizontalOffset(scrollViewer.ScrollableWidth * position);
                    UpdateLayout(root);
                    offsets.Add(scrollViewer.HorizontalOffset);
                    return headerRow.TranslatePoint(VisualTreeHelper.GetClip(headerRow).Bounds.TopRight, root).X;
                }).ToArray();

                // Assert
                Assert.Equal(5, offsets.Count);
                Assert.Equal(0d, offsets[0]);
                for (var i = 1; i < offsets.Count; i++)
                {
                    Assert.True(offsets[i] > offsets[i - 1], $"No scroll progress at sample {i}");
                }

                Assert.InRange(Math.Abs(scrollViewer.ScrollableWidth - offsets[4]), 0d, 1d);
                Assert.All(rightEdges, rightEdge => Assert.Equal(scrollBar.Left, rightEdge, 3));
                Assert.Equal(scrollBar.Left, GetBounds(GetCornerHeader(grid), root).Left, 3);
            });
        }

        /// <summary>
        /// Verifies that every column header has a divider at its right edge, except the last one of the logs grid, that the filler
        /// header behind the column headers has none, and that they all draw the same background and bottom line.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void HeaderRow_KeepsTheDividersBetweenColumnsAndOneBottomLine(string gridName)
        {
            OnGrid(gridName, WideWidth, (root, grid) =>
            {
                // Arrange
                var headers = GetColumnHeaders(grid);
                var filler = GetDescendants<DataGridColumnHeader>(grid).Single(header => header.Name == "PART_FillerColumnHeader");

                // Act
                var dividers = headers.Select(header => CountVerticalLines(header, true)).ToArray();
                var fillerLines = CountVerticalLines(filler, false);
                var backgrounds = headers.Concat(new[] { filler, GetCornerHeader(grid) }).Select(DescribeBackground).ToArray();

                // Assert
                Assert.Equal(Enumerable.Repeat(1, headers.Length - 1).Concat(new[] { GetLastDividerCount(gridName) }), dividers);
                Assert.Equal(0, fillerLines);
                Assert.All(backgrounds, background => Assert.Equal(backgrounds[0], background));
            });
        }

        /// <summary>
        /// Verifies that in the logs grid only the last visible column header has no divider, also after that column is hidden and
        /// shown again and after another column is moved behind it.
        /// </summary>
        [Fact]
        public void HiddenDivider_FollowsTheLastVisibleColumn()
        {
            OnGrid(LogsGrid, WideWidth, (root, grid) =>
            {
                // Arrange
                var columns = GetColumnHeaders(grid).Select(header => header.Column).ToArray();
                var last = columns[columns.Length - 1];
                var previous = columns[columns.Length - 2];

                // Act
                var atFirst = GetColumnsWithoutDivider(grid);

                last.Visibility = Visibility.Collapsed;
                UpdateLayout(root);
                var afterHiding = GetColumnsWithoutDivider(grid);

                last.Visibility = Visibility.Visible;
                UpdateLayout(root);
                var afterShowing = GetColumnsWithoutDivider(grid);

                previous.DisplayIndex = grid.Columns.Count - 1;
                UpdateLayout(root);
                var afterMoving = GetColumnsWithoutDivider(grid);

                // Assert
                Assert.Equal(new[] { last }, atFirst);
                Assert.Equal(new[] { previous }, afterHiding);
                Assert.Equal(new[] { last }, afterShowing);
                Assert.Equal(new[] { previous }, afterMoving);
            });
        }

        /// <summary>
        /// Verifies that in the services grid, where empty space follows the columns, every visible column header has a divider at
        /// its right edge, the last one draws the same vertical lines as the one before it, and the filler header behind them has
        /// none: at first, after the last column is hidden and shown again, after another column is moved behind it, and without a
        /// vertical scrollbar.
        /// </summary>
        [Fact]
        public void ServicesGrid_LastVisibleColumn_KeepsItsDivider()
        {
            OnGrid(ServicesGrid, WideWidth, (root, grid) =>
            {
                // Arrange
                var scrollBar = GetVerticalScrollBar(grid);
                var filler = GetDescendants<DataGridColumnHeader>(grid).Single(header => header.Name == "PART_FillerColumnHeader");
                var columns = GetColumnHeaders(grid).Select(header => header.Column).ToArray();
                var last = columns[columns.Length - 1];
                var previous = columns[columns.Length - 2];
                var lastColumns = new List<DataGridColumn>();
                var missingDividers = new List<DataGridColumn>();
                var lineCounts = new List<int[]>();
                var fillerLines = new List<int>();
                Assert.Equal(Visibility.Visible, scrollBar.Visibility);

                void Record()
                {
                    UpdateLayout(root);
                    var headers = GetColumnHeaders(grid);
                    Assert.True(GetBounds(headers.Last(), root).Right < GetBounds(filler, root).Right, "No empty space follows the last column.");

                    lastColumns.Add(headers.Last().Column);
                    missingDividers.AddRange(GetColumnsWithoutDivider(grid));
                    lineCounts.Add(headers.Skip(headers.Length - 2).Select(header => CountVerticalLines(header, false)).ToArray());
                    fillerLines.Add(CountVerticalLines(filler, false));
                }

                // Act
                Record();

                last.Visibility = Visibility.Collapsed;
                Record();

                last.Visibility = Visibility.Visible;
                Record();

                previous.DisplayIndex = grid.Columns.Count - 1;
                Record();

                grid.ItemsSource = CreateRows(ServicesGrid, 1);
                Record();

                // Assert
                Assert.NotEqual(Visibility.Visible, scrollBar.Visibility);
                Assert.Equal(new[] { last, previous, last, previous, previous }, lastColumns);
                Assert.Empty(missingDividers);
                Assert.All(lineCounts, counts => Assert.Equal(counts[0], counts[1]));
                Assert.All(fillerLines, count => Assert.Equal(0, count));
            });
        }

        /// <summary>
        /// Verifies that the corner is exactly as large as the cell above the vertical scrollbar, takes no mouse input, and has no
        /// width without that scrollbar, and that the columns can still be resized and the rows are still virtualized.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void Corner_LeavesTheLayoutAndTheInputOfTheGridAlone(string gridName)
        {
            OnGrid(gridName, WideWidth, (root, grid) =>
            {
                // Arrange
                var scrollBar = GetVerticalScrollBar(grid);
                var headerRow = GetDescendants<DataGridColumnHeadersPresenter>(grid).Single();
                var corner = GetDescendants<Canvas>(grid).Single(canvas => canvas.Children.OfType<DataGridColumnHeader>().Any());
                var resizable = GetColumnHeaders(grid).Where(header => header.Column.CanUserResize).ToArray();
                Assert.NotEmpty(resizable);

                // Act
                var scrollBarBounds = GetBounds(scrollBar, root);
                var cornerBounds = GetBounds(corner, root);
                var hit = root.InputHitTest(new Point(cornerBounds.Left + cornerBounds.Width / 2, cornerBounds.Top + cornerBounds.Height / 2));
                var rowCount = GetDescendants<DataGridRow>(grid).Count();
                var grippers = resizable
                    .Select(header => GetDescendants<Thumb>(header).Single(thumb => thumb.Name == "PART_RightHeaderGripper"))
                    .ToArray();

                grid.ItemsSource = CreateRows(gridName, 1);
                UpdateLayout(root);

                // Assert
                Assert.True(scrollBarBounds.Width > 0);
                Assert.Equal(new Rect(scrollBarBounds.Left, GetBounds(headerRow, root).Top, scrollBarBounds.Width, headerRow.ActualHeight), cornerBounds);
                Assert.False(hit is DependencyObject element && corner.IsAncestorOf(element), "The corner takes mouse input.");
                Assert.InRange(rowCount, 1, RowCount - 1);
                Assert.All(grippers, gripper => Assert.Equal(Visibility.Visible, gripper.Visibility));
                Assert.NotEqual(Visibility.Visible, scrollBar.Visibility);
                Assert.Equal(0, corner.ActualWidth);
            });
        }

        /// <summary>
        /// Verifies that the last column header is no longer followed once
        /// <see cref="DataGridHeaderCorner.IsFilledProperty"/> is <see langword="false"/>.
        /// </summary>
        [Fact]
        public void IsFilled_SetToFalse_StopsTheUpdates()
        {
            OnGrid(LogsGrid, WideWidth, (root, grid) =>
            {
                // Arrange
                var headerRow = GetDescendants<DataGridColumnHeadersPresenter>(grid).Single();
                var wasFilled = DataGridHeaderCorner.GetIsFilled(headerRow);

                // Act
                DataGridHeaderCorner.SetIsFilled(headerRow, false);
                GetColumnHeaders(grid).Last().Column.Visibility = Visibility.Collapsed;
                UpdateLayout(root);

                // Assert
                Assert.True(wasFilled);
                Assert.Empty(GetColumnsWithoutDivider(grid));
            });
        }

        /// <summary>
        /// Verifies that a header row keeps the divider of its last visible column header once
        /// <see cref="DataGridHeaderCorner.SetKeepsLastDivider(DataGridColumnHeadersPresenter, bool)"/> is called with
        /// <see langword="true"/>, that a divider hidden before that call stays hidden, and that the dividers follow the last
        /// visible column again once it is called with <see langword="false"/>.
        /// </summary>
        [Fact]
        public void KeepsLastDivider_SetOnAFilledHeaderRow_StopsAndResumesHidingTheLastDivider()
        {
            OnGrid(LogsGrid, WideWidth, (root, grid) =>
            {
                // Arrange
                var headerRow = GetDescendants<DataGridColumnHeadersPresenter>(grid).Single();
                var columns = GetColumnHeaders(grid).Select(header => header.Column).ToArray();
                var last = columns[columns.Length - 1];
                var previous = columns[columns.Length - 2];
                var keptAtFirst = DataGridHeaderCorner.GetKeepsLastDivider(headerRow);

                // Act
                DataGridHeaderCorner.SetKeepsLastDivider(headerRow, true);
                var keptAfterSetting = DataGridHeaderCorner.GetKeepsLastDivider(headerRow);
                previous.DisplayIndex = grid.Columns.Count - 1;
                UpdateLayout(root);
                var whileKept = GetColumnsWithoutDivider(grid);

                DataGridHeaderCorner.SetKeepsLastDivider(headerRow, false);
                root.InvalidateArrange();
                UpdateLayout(root);
                var afterClearing = GetColumnsWithoutDivider(grid);

                // Assert
                Assert.False(keptAtFirst);
                Assert.True(keptAfterSetting);
                Assert.Equal(new[] { last }, whileKept);
                Assert.Equal(new[] { previous }, afterClearing);
            });
        }

        /// <summary>
        /// Verifies that the row under the mouse, and only that row, has the hover background, that it gets the window background
        /// back when the mouse leaves, and that its cells do not cover the background (issue #8638).
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void RowUnderTheMouse_UsesTheHoverBackground(string gridName)
        {
            OnGrid(gridName, WideWidth, (root, grid) =>
            {
                // Arrange
                var hover = ((SolidColorBrush)grid.FindResource("RowHoverBrush")).Color;
                var window = SystemColors.WindowColor;
                Assert.NotEqual(window, hover);
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(1);
                var nextRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(2);
                var cells = GetDescendants<DataGridCell>(row).ToArray();
                Assert.NotEmpty(cells);

                try
                {
                    // Act
                    var idle = ((SolidColorBrush)row.Background).Color;
                    MoveMouseOver(cells.Last());
                    var isMouseOver = row.IsMouseOver;
                    var underTheMouse = ((SolidColorBrush)row.Background).Color;
                    var next = ((SolidColorBrush)nextRow.Background).Color;
                    var cellOpacities = cells.Select(cell => ((SolidColorBrush)cell.Background).Color.A).ToArray();
                    MoveMouseOver(null);
                    var afterLeaving = ((SolidColorBrush)row.Background).Color;

                    // Assert
                    Assert.True(isMouseOver);
                    Assert.Equal(window, idle);
                    Assert.Equal(hover, underTheMouse);
                    Assert.Equal(window, next);
                    Assert.All(cellOpacities, opacity => Assert.Equal(0, opacity));
                    Assert.Equal(window, afterLeaving);
                }
                finally
                {
                    MoveMouseOver(null);
                }
            });
        }
    }
}
