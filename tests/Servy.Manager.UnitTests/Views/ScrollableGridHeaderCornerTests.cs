using Moq;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Manager.Models;
using Servy.Manager.Services;
using Servy.Manager.Utils;
using Servy.Manager.ViewModels;
using Servy.Testing;
using Servy.UI.Services;
using Servy.UI.Theming;
using System.Collections;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests the corner above the vertical scrollbar of the services and logs grids, which scroll sideways (issue #8622): it
    /// looks like the column headers in the light, dark and high-contrast themes, it has no divider of its own, and column
    /// headers that are scrolled out do not show in it. The last column header keeps its right border in the services grid
    /// (issue #8627) and has none in the logs grid. Also tests the background of the rows of both grids: idle, under the mouse,
    /// selected and checked (issue #8638), the separators both grids declare between their rows (issue #8844), and the position
    /// of the vertical scrollbar (issue #8874) and the bindings of both scrollbars (issue #8884) in the grid template of Servy
    /// Manager. Each grid is loaded from the XAML of its view, and laid out and rendered to a bitmap without a window, on the
    /// thread of the shared test <see cref="Application"/>. The high-contrast case uses the high-contrast dictionaries with the
    /// system colors of the machine that runs the test.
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
        /// Both grids in every theme.
        /// </summary>
        public static TheoryData<string, string> GridsAndThemes => new TheoryData<string, string>
        {
            { ServicesGrid, "Light" },
            { ServicesGrid, "Dark" },
            { ServicesGrid, "HC" },
            { LogsGrid, "Light" },
            { LogsGrid, "Dark" },
            { LogsGrid, "HC" },
        };

        /// <summary>
        /// Builds a laid-out grid on the thread of the shared test application and runs <paramref name="test"/> on it there. The
        /// Fluent dictionary, the Servy palette and the shared styles of the theme are merged into the application for the
        /// duration of the call, in the order Servy Manager uses.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme: <c>Light</c>, <c>Dark</c> or <c>HC</c>.</param>
        /// <param name="width">The width to lay the grid out at.</param>
        /// <param name="test">The test body. It gets the element to render and the grid in it.</param>
        private static void OnGrid(string gridName, string theme, int width, Action<FrameworkElement, DataGrid> test)
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
            {
                // WPF changes Application.ThemeMode, and swaps the dictionary for its own, when a Fluent dictionary is merged into
                // the application directly. One level deeper it does not, so removing the container restores the application.
                var resources = new ResourceDictionary();
                app.Resources.MergedDictionaries.Add(resources);
                try
                {
                    resources.MergedDictionaries.Add(LoadDictionary("PresentationFramework.Fluent;component/Themes/Fluent." + theme + ".xaml"));
                    resources.MergedDictionaries.Add(theme == "HC"
                        ? (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!
                        : LoadDictionary("Servy.UI;component/Theming/Theme" + theme + ".xaml"));
                    resources.MergedDictionaries.Add(LoadDictionary("Servy.UI;component/Theming/SharedStyles.xaml"));
                    resources.Add("DataGridSelectionColorsStyle", new Style(typeof(DataGrid), (Style)app.FindResource(typeof(DataGrid))));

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
        /// Loads a compiled resource dictionary.
        /// </summary>
        /// <param name="component">The assembly and the path of the dictionary, in pack URI component form.</param>
        /// <returns>The dictionary.</returns>
        private static ResourceDictionary LoadDictionary(string component)
        {
            return new ResourceDictionary { Source = new Uri("pack://application:,,,/" + component, UriKind.Absolute) };
        }

        /// <summary>
        /// Loads a grid from the XAML of its view, with the resources of the view. The event handlers and the references of the
        /// column menu to the columns are left out, because they need the code-behind of the view.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>A panel that holds the grid.</returns>
        private static Grid LoadGrid(string gridName)
        {
            var xaml = Regex.Replace(File.ReadAllText(GetViewPath(gridName)), "\"clr-namespace:([\\w.]+)\"", "\"clr-namespace:$1;assembly=Servy.Manager\"");
            var view = XDocument.Parse(xaml).Root!;
            XNamespace presentation = view.GetDefaultNamespace();

            var grid = FindGrid(view, gridName);
            grid.Descendants(presentation + "EventSetter").Remove();
            grid.DescendantsAndSelf().Attributes().Where(attribute =>
                attribute.Name == "Click"
                || attribute.Name == "Opened"
                || attribute.Name == "KeyDown"
                || attribute.Name == "PreviewKeyDown"
                || attribute.Name == "PreviewMouseDown"
                || attribute.Name == "PreviewMouseLeftButtonDown"
                || attribute.Value.StartsWith("{x:Reference ", StringComparison.Ordinal)).Remove();

            var root = new XElement(
                presentation + "Grid",
                view.Attributes().Where(attribute => attribute.IsNamespaceDeclaration),
                new XAttribute("UseLayoutRounding", "True"),
                new XAttribute("SnapsToDevicePixels", "True"),
                new XElement(presentation + "Grid.Resources", view.Element(presentation + view.Name.LocalName + ".Resources")!.Elements()),
                grid);
            return (Grid)XamlReader.Parse(root.ToString(SaveOptions.DisableFormatting));
        }

        /// <summary>
        /// Gets the path of the XAML file of the view that holds a grid.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>The path.</returns>
        private static string GetViewPath(string gridName)
        {
            var file = gridName == ServicesGrid ? "MainWindow.xaml" : "LogsView.xaml";
            return Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", file);
        }

        /// <summary>
        /// Finds the element of a grid in the XAML of its view.
        /// </summary>
        /// <param name="view">The root element of the view.</param>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>The element of the grid.</returns>
        private static XElement FindGrid(XElement view, string gridName)
        {
            XNamespace presentation = view.GetDefaultNamespace();
            XNamespace language = view.GetNamespaceOfPrefix("x")!;
            return view.Descendants(presentation + "DataGrid").Single(element => element.Attribute(language + "Name")?.Value == gridName);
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
        /// Gets the bounds of an element inside the rendered element.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="root">The rendered element.</param>
        /// <returns>The bounds in device-independent pixels.</returns>
        private static Rect GetBounds(FrameworkElement element, FrameworkElement root)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), root), element.RenderSize);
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
        /// Gets the columns whose header hides its divider.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <returns>The columns, in display order.</returns>
        private static DataGridColumn[] GetColumnsWithoutDivider(DataGrid grid)
        {
            return GetColumnHeaders(grid)
                .Where(header => header.SeparatorVisibility != Visibility.Visible)
                .Select(header => header.Column)
                .ToArray();
        }

        /// <summary>
        /// Renders an element to a bitmap.
        /// </summary>
        /// <param name="root">The element.</param>
        /// <returns>The premultiplied ARGB values of the device pixels, one array per row.</returns>
        private static int[][] Render(FrameworkElement root)
        {
            var bitmap = DpiRendering.Render(root, new Size(root.Width, root.Height));
            var width = bitmap.PixelWidth;
            var height = bitmap.PixelHeight;

            var pixels = new int[width * height];
            bitmap.CopyPixels(pixels, width * sizeof(int), 0);
            return Enumerable.Range(0, height).Select(y => pixels.Skip(y * width).Take(width).ToArray()).ToArray();
        }

        /// <summary>
        /// Converts a horizontal position or width to device pixels of the bitmap <see cref="Render"/> returns.
        /// </summary>
        /// <param name="root">The rendered element.</param>
        /// <param name="value">The position or width in device-independent pixels.</param>
        /// <returns>The position or width in bitmap pixels.</returns>
        private static int PixelX(FrameworkElement root, double value)
        {
            return DpiRendering.ToPixel(value, VisualTreeHelper.GetDpi(root).DpiScaleX);
        }

        /// <summary>
        /// Converts a vertical position or height to device pixels of the bitmap <see cref="Render"/> returns.
        /// </summary>
        /// <param name="root">The rendered element.</param>
        /// <param name="value">The position or height in device-independent pixels.</param>
        /// <returns>The position or height in bitmap pixels.</returns>
        private static int PixelY(FrameworkElement root, double value)
        {
            return DpiRendering.ToPixel(value, VisualTreeHelper.GetDpi(root).DpiScaleY);
        }

        /// <summary>
        /// Moves the mouse of the test thread over an element, the way WPF does after a hit test, so <c>IsMouseOver</c> changes on
        /// the element and its ancestors.
        /// </summary>
        /// <param name="element">The element, or <see langword="null"/> to move the mouse away.</param>
        private static void MoveMouseOver(IInputElement? element)
        {
            TestReflection.InvokeNonPublic(Mouse.PrimaryDevice, "ChangeMouseOver", element, Environment.TickCount);
        }

        /// <summary>
        /// Gets a visible row of a grid.
        /// </summary>
        /// <param name="grid">The grid.</param>
        /// <param name="index">The index of the row.</param>
        /// <returns>The row.</returns>
        private static DataGridRow GetRowContainer(DataGrid grid, int index)
        {
            return (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(index);
        }

        /// <summary>
        /// Gets the background colors of a row as rendered: one pixel in the empty top right corner of each visible cell.
        /// </summary>
        /// <param name="root">The element to render.</param>
        /// <param name="grid">The grid.</param>
        /// <param name="index">The index of the row.</param>
        /// <returns>The distinct premultiplied ARGB values.</returns>
        private static string[] GetRowColors(FrameworkElement root, DataGrid grid, int index)
        {
            root.UpdateLayout();
            var pixels = Render(root);
            var cells = GetDescendants<DataGridCell>(GetRowContainer(grid, index))
                .Where(cell => cell.Column.Visibility == Visibility.Visible)
                .Select(cell => GetBounds(cell, root))
                .ToArray();
            Assert.Equal(grid.Columns.Count(column => column.Visibility == Visibility.Visible), cells.Length);
            return cells.Select(cell => pixels[PixelY(root, cell.Top + 3)][PixelX(root, cell.Right - 4)].ToString("X8")).Distinct().ToArray();
        }

        /// <summary>
        /// Gets the color of a theme brush, in the form <see cref="GetRowColors"/> returns.
        /// </summary>
        /// <param name="grid">The grid that looks the brush up.</param>
        /// <param name="key">The resource key of the brush.</param>
        /// <returns>The color, as a list of one.</returns>
        private static string[] GetBrushColor(DataGrid grid, string key)
        {
            var color = ((SolidColorBrush)grid.FindResource(key)).Color;
            Assert.Equal(byte.MaxValue, color.A);
            return new[] { $"{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}" };
        }

        /// <summary>
        /// Gets the colors in a part of one row of a bitmap.
        /// </summary>
        /// <param name="pixels">The bitmap.</param>
        /// <param name="y">The row.</param>
        /// <param name="left">The first column.</param>
        /// <param name="right">The column after the last one.</param>
        /// <returns>The premultiplied ARGB value of each pixel, from left to right.</returns>
        private static string[] GetRow(int[][] pixels, int y, int left, int right)
        {
            return pixels[y].Skip(left).Take(right - left).Select(pixel => pixel.ToString("X8")).ToArray();
        }

        /// <summary>
        /// Gets the width of the divider at the right edge of the last visible column header. The services grid keeps that
        /// divider, like the ones between the columns (issue #8627). The logs grid has none.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <returns>The width in device-independent pixels.</returns>
        private static int GetLastDividerWidth(string gridName)
        {
            return gridName == ServicesGrid ? 1 : 0;
        }

        /// <summary>
        /// Gets the colors in one row of a bitmap from just before the right edge of the last column header, without the divider
        /// the header keeps there.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="root">The rendered element.</param>
        /// <param name="pixels">The bitmap.</param>
        /// <param name="y">The row, in bitmap pixels.</param>
        /// <param name="lastHeaderRight">The right edge of the last column header, in device-independent pixels.</param>
        /// <param name="right">The end of the range, in device-independent pixels.</param>
        /// <returns>The premultiplied ARGB value of each pixel, from left to right.</returns>
        private static string[] GetRowAroundLastDivider(string gridName, FrameworkElement root, int[][] pixels, int y, double lastHeaderRight, double right)
        {
            var edge = PixelX(root, lastHeaderRight);

            // Layout rounding rounds the width of the divider to whole device pixels the same way
            var divider = (int)Math.Round(GetLastDividerWidth(gridName) * VisualTreeHelper.GetDpi(root).DpiScaleX);

            return GetRow(pixels, y, edge - PixelX(root, 3), edge - divider)
                .Concat(GetRow(pixels, y, edge, PixelX(root, right)))
                .ToArray();
        }

        /// <summary>
        /// Verifies that, scrolled to the last column, every pixel row from the empty end of the last column header to the end of
        /// the corner has one color, apart from the right border the last column header has in the services grid. So the corner has
        /// the background and the bottom line of the header, without a divider of its own.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void Corner_NextToTheLastColumnHeader_ContinuesItWithoutDivider(string gridName, string theme)
        {
            OnGrid(gridName, theme, NarrowWidth, (root, grid) =>
            {
                // Arrange
                GetDescendants<ScrollViewer>(grid).First().ScrollToRightEnd();
                UpdateLayout(root);
                var lastHeader = GetBounds(GetColumnHeaders(grid).Last(), root);
                var scrollBar = GetBounds(GetVerticalScrollBar(grid), root);
                Assert.True(scrollBar.Width > 4);

                // Above 100% the edges are not whole numbers, so they match only within floating-point error (issue #8935)
                const double tolerance = 0.001;
                Assert.InRange(lastHeader.Right, scrollBar.Left - scrollBar.Width - tolerance, scrollBar.Left + tolerance);
                Assert.Equal(lastHeader.Bottom, scrollBar.Top, 3);

                // The rounded border of the grid is drawn over the last pixels at the top right
                var right = (int)scrollBar.Right - 4;

                // Act
                var pixels = Render(root);
                var rows = Enumerable.Range(PixelY(root, lastHeader.Top), PixelY(root, lastHeader.Height))
                    .Select(y => GetRowAroundLastDivider(gridName, root, pixels, y, lastHeader.Right, right))
                    .ToArray();
                var lastHeaderEdge = PixelX(root, lastHeader.Right);
                var dividerPixel = GetRow(pixels, PixelY(root, lastHeader.Top + lastHeader.Height / 2), lastHeaderEdge - 1, lastHeaderEdge).Single();

                // Assert
                Assert.All(rows, row => Assert.Single(row.Distinct()));
                Assert.NotEqual(rows[rows.Length / 2][0], rows.Last()[0]);
                Assert.Equal(GetLastDividerWidth(gridName) > 0, dividerPixel != rows[rows.Length / 2][0]);
            });
        }

        /// <summary>
        /// Verifies that the corner looks the same at five sampled scroll positions, and that the header row ends where the
        /// corner starts, while column headers continue beyond it.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void ScrolledColumnHeaders_DoNotShowInTheCorner(string gridName, string theme)
        {
            OnGrid(gridName, theme, NarrowWidth, (root, grid) =>
            {
                // Arrange
                var scrollViewer = GetDescendants<ScrollViewer>(grid).First();
                var headerRow = GetBounds(GetDescendants<DataGridColumnHeadersPresenter>(grid).Single(), root);
                var scrollBar = GetBounds(GetVerticalScrollBar(grid), root);
                Assert.True(scrollViewer.ScrollableWidth > scrollBar.Width);
                Assert.True(GetBounds(GetColumnHeaders(grid).Last(), root).Right > scrollBar.Right);

                var offsets = new List<double>();

                // Act
                var corners = new[] { 0, 0.25, 0.5, 0.75, 1 }.Select(position =>
                {
                    scrollViewer.ScrollToHorizontalOffset(scrollViewer.ScrollableWidth * position);
                    UpdateLayout(root);
                    offsets.Add(scrollViewer.HorizontalOffset);
                    var pixels = Render(root);
                    return Enumerable.Range(PixelY(root, headerRow.Top), PixelY(root, headerRow.Height))
                        .SelectMany(y => GetRow(pixels, y, PixelX(root, scrollBar.Left), PixelX(root, scrollBar.Right)))
                        .ToArray();
                }).ToArray();

                // Assert
                Assert.Equal(5, offsets.Count);
                Assert.Equal(0d, offsets[0]);
                for (var i = 1; i < offsets.Count; i++)
                {
                    Assert.True(offsets[i] > offsets[i - 1], $"No scroll progress at sample {i}");
                }

                Assert.InRange(Math.Abs(scrollViewer.ScrollableWidth - offsets[4]), 0d, 1d);
                Assert.All(corners, corner => Assert.Equal(corners[0], corner));
                Assert.Equal(scrollBar.Left, headerRow.Right, 3);
            });
        }

        /// <summary>
        /// Verifies that every column header has a divider at its right edge, except the last one of the logs grid, that there is
        /// none up to and including the corner after that, and that the bottom line has one color below all column headers and the
        /// corner.
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void HeaderRow_KeepsTheDividersBetweenColumnsAndOneBottomLine(string gridName, string theme)
        {
            OnGrid(gridName, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var headers = GetColumnHeaders(grid).Select(header => GetBounds(header, root)).ToArray();
                var scrollBar = GetBounds(GetVerticalScrollBar(grid), root);
                var middle = PixelY(root, headers[0].Top + headers[0].Height / 2);
                var bottom = PixelY(root, headers[0].Bottom) - 1;
                var onePixel = 1 / VisualTreeHelper.GetDpi(root).DpiScaleX;
                Assert.True(scrollBar.Width > 0);
                // Layout rounding snaps the position and the width of the last header to device pixels separately, so its right
                // edge can end up one device pixel further (issue #8919)
                Assert.True(headers.Last().Right - scrollBar.Left <= onePixel + 0.001, "The last column header reaches under the corner.");

                // Act
                var pixels = Render(root);
                var withDivider = headers.Take(headers.Length - 1 + GetLastDividerWidth(gridName)).ToArray();
                var dividers = withDivider.Select(header => pixels[middle][PixelX(root, header.Right) - 1]).ToArray();
                var backgrounds = withDivider.Select(header => pixels[middle][PixelX(root, header.Right - 3)]).ToArray();
                var afterLastColumn = GetRowAroundLastDivider(gridName, root, pixels, middle, headers.Last().Right, scrollBar.Right);
                var bottomLine = headers.Select(header => pixels[bottom][PixelX(root, header.Right - 3)])
                    .Append(pixels[bottom][PixelX(root, scrollBar.Right - 3)])
                    .ToArray();

                // Assert
                Assert.All(dividers.Zip(backgrounds), pair => Assert.NotEqual(pair.Second, pair.First));
                Assert.Single(afterLastColumn.Distinct());
                Assert.Single(bottomLine.Distinct());
            });
        }

        /// <summary>
        /// Verifies that in the logs grid only the last visible column header has no divider, also after that column is hidden and
        /// shown again and after another column is moved behind it.
        /// </summary>
        [Fact]
        public void HiddenDivider_FollowsTheLastVisibleColumn()
        {
            OnGrid(LogsGrid, "Light", WideWidth, (root, grid) =>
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
        /// its right edge and nothing after the last one has any: at first, after the last column is hidden and shown again, after
        /// another column is moved behind it, and without a vertical scrollbar.
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void ServicesGrid_LastVisibleColumn_KeepsItsDivider(string theme)
        {
            OnGrid(ServicesGrid, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var scrollBar = GetVerticalScrollBar(grid);
                var corner = GetDescendants<Canvas>(grid).Single(canvas => canvas.Children.OfType<DataGridColumnHeader>().Any());
                var columns = GetColumnHeaders(grid).Select(header => header.Column).ToArray();
                var last = columns[columns.Length - 1];
                var previous = columns[columns.Length - 2];
                var lastColumns = new List<DataGridColumn>();
                var missingDividers = new List<DataGridColumn>();
                var afterLastColumn = new List<string[]>();
                Assert.Equal(Visibility.Visible, scrollBar.Visibility);

                void Record()
                {
                    UpdateLayout(root);
                    var pixels = Render(root);
                    var headers = GetColumnHeaders(grid);
                    var lastBounds = GetBounds(headers.Last(), root);
                    var middle = PixelY(root, lastBounds.Top + lastBounds.Height / 2);

                    // The rounded border of the grid is drawn over the last pixels at the top right
                    var right = (int)GetBounds(corner, root).Right - 4;
                    Assert.True(lastBounds.Right < right - 4, "No empty space follows the last column.");

                    lastColumns.Add(headers.Last().Column);
                    missingDividers.AddRange(headers.Where(header =>
                    {
                        var edge = PixelX(root, GetBounds(header, root).Right);
                        return pixels[middle][edge - 1] == pixels[middle][edge - PixelX(root, 3)];
                    }).Select(header => header.Column));
                    afterLastColumn.Add(GetRowAroundLastDivider(ServicesGrid, root, pixels, middle, lastBounds.Right, right));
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
                Assert.All(afterLastColumn, row => Assert.Single(row.Distinct()));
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
            OnGrid(gridName, "Light", WideWidth, (root, grid) =>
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
            OnGrid(LogsGrid, "Light", WideWidth, (root, grid) =>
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
            OnGrid(LogsGrid, "Light", WideWidth, (root, grid) =>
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
        /// Verifies that the XAML of both grids enables only the horizontal gridlines and draws them with the separator brush of
        /// the theme (issue #8844).
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        [Theory]
        [InlineData(ServicesGrid)]
        [InlineData(LogsGrid)]
        public void ScrollableGrid_UsesHorizontalThemeSeparators(string gridName)
        {
            // Arrange
            var view = XDocument.Load(GetViewPath(gridName)).Root!;

            // Act
            var grid = FindGrid(view, gridName);

            // Assert
            Assert.Equal("Horizontal", grid.Attribute("GridLinesVisibility")?.Value);
            Assert.Equal("{DynamicResource SeparatorBrush}", grid.Attribute("HorizontalGridLinesBrush")?.Value);
        }

        /// <summary>
        /// Verifies that the grid template of Servy Manager, <c>DataGridSelectionColorsStyle</c> in
        /// <c>src/Servy.Manager/App.xaml</c>, puts the column headers in the second column and the vertical scrollbar in the
        /// third, below them, the arrangement the filled corner relies on (issue #8874), and that each scrollbar is bound to the
        /// range, viewport, visibility and offset of its own axis (issue #8884).
        /// </summary>
        [Fact]
        public void ManagerGridTemplate_PlacesTheVerticalScrollBarAfterTheColumnHeaders()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "App.xaml");
            var root = XDocument.Load(path).Root!;
            var ns = root.Name.Namespace;
            var x = root.GetNamespaceOfPrefix("x")!;
            var style = root.Descendants(ns + "Style")
                .Single(element => (string?)element.Attribute(x + "Key") == "DataGridSelectionColorsStyle");

            // Act
            var header = style.Descendants(ns + "DataGridColumnHeadersPresenter")
                .Single(element => (string?)element.Attribute(x + "Name") == "PART_ColumnHeadersPresenter");
            var scrollBar = style.Descendants(ns + "ScrollBar")
                .Single(element => (string?)element.Attribute(x + "Name") == "PART_VerticalScrollBar");
            var horizontalScrollBar = style.Descendants(ns + "ScrollBar")
                .Single(element => (string?)element.Attribute(x + "Name") == "PART_HorizontalScrollBar");

            // Assert
            AssertBoundToAxis(scrollBar, "Vertical", "Height");
            AssertBoundToAxis(horizontalScrollBar, "Horizontal", "Width");
            Assert.Same(header.Parent, scrollBar.Parent);
            Assert.Equal("1", (string?)header.Attribute("Grid.Column"));
            Assert.Null(header.Attribute("Grid.ColumnSpan"));
            Assert.Null(header.Attribute("Grid.Row"));
            Assert.Equal("2", (string?)scrollBar.Attribute("Grid.Column"));
            Assert.Equal("1", (string?)scrollBar.Attribute("Grid.Row"));
        }

        /// <summary>
        /// Asserts that a scrollbar of the grid template has the orientation of an axis and is bound to the values of that axis.
        /// </summary>
        /// <param name="scrollBar">The <c>ScrollBar</c> element.</param>
        /// <param name="axis">The axis: <c>Vertical</c> or <c>Horizontal</c>.</param>
        /// <param name="extent">The dimension along the axis: <c>Height</c> or <c>Width</c>.</param>
        private static void AssertBoundToAxis(XElement scrollBar, string axis, string extent)
        {
            Assert.Equal(axis, (string?)scrollBar.Attribute("Orientation"));
            Assert.Equal("{TemplateBinding Viewport" + extent + "}", (string?)scrollBar.Attribute("ViewportSize"));
            Assert.Equal("{TemplateBinding Scrollable" + extent + "}", (string?)scrollBar.Attribute("Maximum"));
            Assert.Equal("{TemplateBinding Computed" + axis + "ScrollBarVisibility}", (string?)scrollBar.Attribute("Visibility"));
            Assert.Equal(
                "{Binding " + axis + "Offset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}",
                (string?)scrollBar.Attribute("Value"));
        }

        /// <summary>
        /// Verifies that a row that is not selected, not checked and not under the mouse is drawn in the panel color of the theme
        /// (issue #8638).
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void IdleRow_UsesThePanelColorOfTheTheme(string gridName, string theme)
        {
            OnGrid(gridName, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var expected = GetBrushColor(grid, "PanelBackgroundBrush");

                // Act
                var actual = GetRowColors(root, grid, 1);

                // Assert
                Assert.Equal(expected, actual);
            });
        }

        /// <summary>
        /// Verifies that the row under the mouse, and only that row, is drawn in the hover color of the theme, and that it gets the
        /// panel color back when the mouse leaves (issue #8638).
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void RowUnderTheMouse_UsesTheHoverColorOfTheTheme(string gridName, string theme)
        {
            OnGrid(gridName, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var hover = GetBrushColor(grid, "RowHoverBrush");
                var panel = GetBrushColor(grid, "PanelBackgroundBrush");
                Assert.NotEqual(panel, hover);
                var row = GetRowContainer(grid, 1);

                try
                {
                    // Act
                    MoveMouseOver(GetDescendants<DataGridCell>(row).Last());
                    var isMouseOver = row.IsMouseOver;
                    var underTheMouse = GetRowColors(root, grid, 1);
                    var nextRow = GetRowColors(root, grid, 2);
                    MoveMouseOver(null);
                    var afterLeaving = GetRowColors(root, grid, 1);

                    // Assert
                    Assert.True(isMouseOver);
                    Assert.Equal(hover, underTheMouse);
                    Assert.Equal(panel, nextRow);
                    Assert.Equal(panel, afterLeaving);
                }
                finally
                {
                    MoveMouseOver(null);
                }
            });
        }

        /// <summary>
        /// Verifies that a selected row is drawn in the accent color of the theme, also under the mouse (issue #8638).
        /// </summary>
        /// <param name="gridName">The name of the grid.</param>
        /// <param name="theme">The theme.</param>
        [Theory]
        [MemberData(nameof(GridsAndThemes))]
        public void SelectedRow_UsesTheAccentColorAlsoUnderTheMouse(string gridName, string theme)
        {
            OnGrid(gridName, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var accent = GetBrushColor(grid, "AccentBrush");
                grid.SelectedItem = grid.Items[1];
                var row = GetRowContainer(grid, 1);

                try
                {
                    // Act
                    var selected = GetRowColors(root, grid, 1);
                    var wasMouseOver = row.IsMouseOver;
                    MoveMouseOver(row);
                    var isMouseOver = row.IsMouseOver;
                    var underTheMouse = GetRowColors(root, grid, 1);

                    // Assert
                    Assert.False(wasMouseOver);
                    Assert.True(isMouseOver);
                    Assert.Equal(accent, selected);
                    Assert.Equal(accent, underTheMouse);
                }
                finally
                {
                    MoveMouseOver(null);
                }
            });
        }

        /// <summary>
        /// Verifies that a checked row of the services grid is drawn in the checked color of the theme, also under the mouse
        /// (issue #8638).
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void CheckedServiceRow_UsesTheCheckedColorAlsoUnderTheMouse(string theme)
        {
            OnGrid(ServicesGrid, theme, WideWidth, (root, grid) =>
            {
                // Arrange
                var checkedColor = GetBrushColor(grid, "CheckedRowBackgroundBrush");
                Assert.NotEqual(GetBrushColor(grid, "PanelBackgroundBrush"), checkedColor);
                ((ServiceRowViewModel)grid.Items[1]).IsChecked = true;
                var row = GetRowContainer(grid, 1);

                try
                {
                    // Act
                    var idle = GetRowColors(root, grid, 1);
                    var wasMouseOver = row.IsMouseOver;
                    MoveMouseOver(row);
                    var isMouseOver = row.IsMouseOver;
                    var underTheMouse = GetRowColors(root, grid, 1);

                    // Assert
                    Assert.False(wasMouseOver);
                    Assert.True(isMouseOver);
                    Assert.Equal(checkedColor, idle);
                    Assert.Equal(checkedColor, underTheMouse);
                }
                finally
                {
                    MoveMouseOver(null);
                }
            });
        }
    }
}
