using Servy.Core.Config;
using Servy.Manager.Models;
using Servy.Manager.Views.Controls;
using Servy.Testing;
using Servy.UI.Theming;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the corner above the vertical scrollbar of the services list looks like the "Service" column header next to
    /// it in the light, dark and high-contrast themes (issue #8617), with no vertical divider between them (issue #8621). Also
    /// tests the separators (issue #8858) and the hover brush (issue #8875) the XAML of the control declares for its rows. The
    /// control is laid out and rendered to a bitmap without a window, on the thread of the shared test
    /// <see cref="Application"/>. The high-contrast case uses the high-contrast dictionaries with the system colors of the
    /// machine that runs the test.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class ServiceListHeaderCornerTests
    {
        /// <summary>
        /// The number of services in the list, enough to scroll at <see cref="ControlSize"/>.
        /// </summary>
        private const int ServiceCount = 50;

        /// <summary>
        /// The size the control is laid out at.
        /// </summary>
        private static readonly Size ControlSize = new Size(320, 400);

        /// <summary>
        /// Builds a laid-out <see cref="ServiceListControl"/> with a vertical scrollbar on the thread of the shared test
        /// application and runs <paramref name="test"/> on it there. The Fluent dictionary, the Servy palette and the shared
        /// styles of the theme are merged into the application for the duration of the call, in the order Servy Manager uses.
        /// </summary>
        /// <param name="theme">The theme: <c>Light</c>, <c>Dark</c> or <c>HC</c>.</param>
        /// <param name="test">The test body.</param>
        private static void OnServiceList(string theme, Action<Application, ServiceListControl> test)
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

                    var control = new ServiceListControl
                    {
                        Services = new ObservableCollection<ServiceItemBase>(
                            Enumerable.Range(1, ServiceCount).Select(i => new ConsoleService { Name = "service " + i })),
                    };
                    control.Measure(ControlSize);
                    control.Arrange(new Rect(ControlSize));
                    control.UpdateLayout();
                    control.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    control.UpdateLayout();

                    test(app, control);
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
        /// Gets the bounds of an element inside the control, as rendered.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="control">The control.</param>
        /// <returns>The bounds in device-independent pixels.</returns>
        private static Rect GetBounds(FrameworkElement element, ServiceListControl control)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), control), element.RenderSize);
        }

        /// <summary>
        /// Gets the visible vertical scrollbar of the services list.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <returns>The scrollbar.</returns>
        private static ScrollBar GetVerticalScrollBar(ServiceListControl control)
        {
            // The search box has a scrollbar with the same name in its own template.
            var grid = GetDescendants<DataGrid>(control).Single();
            var scrollBar = GetDescendants<ScrollBar>(grid).Single(bar => bar.Name == "PART_VerticalScrollBar");
            Assert.Equal(Visibility.Visible, scrollBar.Visibility);
            Assert.True(scrollBar.ActualWidth > 0);
            return scrollBar;
        }

        /// <summary>
        /// Gets the "Service" column header of the services list.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <returns>The column header.</returns>
        private static DataGridColumnHeader GetServiceHeader(ServiceListControl control)
        {
            return GetDescendants<DataGridColumnHeader>(control).Single(header => header.Column != null);
        }

        /// <summary>
        /// Renders the control and reads one vertical line of pixels.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="x">The horizontal position of the line.</param>
        /// <param name="top">The first row.</param>
        /// <param name="bottom">The row after the last one.</param>
        /// <returns>The premultiplied ARGB value of each pixel, from top to bottom.</returns>
        private static string[] RenderLine(ServiceListControl control, double x, double top, double bottom)
        {
            var dpi = VisualTreeHelper.GetDpi(control);
            var bitmap = DpiRendering.Render(control, ControlSize);

            var firstRow = (int)Math.Round(top * dpi.DpiScaleY);
            var pixels = new int[(int)Math.Round(bottom * dpi.DpiScaleY) - firstRow];
            bitmap.CopyPixels(new Int32Rect(DpiRendering.ToPixel(x, dpi.DpiScaleX), firstRow, 1, pixels.Length), pixels, sizeof(int), 0);
            return pixels.Select(pixel => pixel.ToString("X8")).ToArray();
        }

        /// <summary>
        /// Renders the control and reads one horizontal line of pixels.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="y">The vertical position of the line.</param>
        /// <param name="left">The first column.</param>
        /// <param name="right">The column after the last one.</param>
        /// <returns>The premultiplied ARGB value of each pixel, from left to right.</returns>
        private static string[] RenderRow(ServiceListControl control, double y, double left, double right)
        {
            var dpi = VisualTreeHelper.GetDpi(control);
            var bitmap = DpiRendering.Render(control, ControlSize);

            var firstColumn = (int)Math.Round(left * dpi.DpiScaleX);
            var pixels = new int[(int)Math.Round(right * dpi.DpiScaleX) - firstColumn];
            var row = DpiRendering.ToPixel(y, dpi.DpiScaleY);
            bitmap.CopyPixels(new Int32Rect(firstColumn, row, pixels.Length, 1), pixels, pixels.Length * sizeof(int), 0);
            return pixels.Select(pixel => pixel.ToString("X8")).ToArray();
        }

        /// <summary>
        /// Verifies that every pixel row of the corner, the bottom line included, has the color the "Service" column header
        /// has in an empty part of the same row.
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void Corner_AboveTheVerticalScrollBar_RendersLikeTheServiceHeader(string theme)
        {
            OnServiceList(theme, (app, control) =>
            {
                // Arrange
                var header = GetBounds(GetServiceHeader(control), control);
                var scrollBar = GetBounds(GetVerticalScrollBar(control), control);
                Assert.True(scrollBar.Top > header.Top);

                // Act
                var headerLine = RenderLine(control, header.Left + header.Width * 0.75, header.Top, scrollBar.Top);
                var cornerLine = RenderLine(control, scrollBar.Left + scrollBar.Width / 2, header.Top, scrollBar.Top);

                // Assert
                Assert.Equal(headerLine, cornerLine);
            });
        }

        /// <summary>
        /// Verifies that the header row has one color from the empty part of the "Service" column header to the end of the corner,
        /// both halfway down and in the bottom line, so there is no vertical divider between them.
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void ServiceHeader_NextToTheCorner_HasNoVerticalDivider(string theme)
        {
            OnServiceList(theme, (app, control) =>
            {
                // Arrange
                var serviceHeader = GetServiceHeader(control);
                var header = GetBounds(serviceHeader, control);
                var scrollBar = GetBounds(GetVerticalScrollBar(control), control);
                var left = header.Left + header.Width * 0.75;
                Assert.True(left < header.Right && header.Right < scrollBar.Right);

                // Act
                var middleRow = RenderRow(control, header.Top + header.Height / 2, left, scrollBar.Right);
                var onePixel = 1 / VisualTreeHelper.GetDpi(control).DpiScaleY;
                var bottomRow = RenderRow(control, header.Bottom - onePixel, left, scrollBar.Right);

                var dpiScaleX = VisualTreeHelper.GetDpi(control).DpiScaleX;

                static void AssertUniform(string name, string[] row, double left, double dpiScaleX, double headerRight, double scrollBarRight)
                {
                    var distinct = row.Distinct().ToArray();
                    if (distinct.Length > 1)
                    {
                        var firstDiff = Array.FindIndex(row, px => px != row[0]);

                        // The row is in device pixels, the bounds are in device-independent pixels
                        var x = left + firstDiff / dpiScaleX;
                        Assert.Fail($"{name}: expected 1 color, got [{string.Join(", ", distinct)}]. First diff at index {firstDiff}/{row.Length} (x={x}, header.Right={headerRight}, scrollBar.Right={scrollBarRight}).");
                    }
                }

                // Assert
                AssertUniform("middleRow", middleRow, left, dpiScaleX, header.Right, scrollBar.Right);
                AssertUniform("bottomRow", bottomRow, left, dpiScaleX, header.Right, scrollBar.Right);
                Assert.NotEqual(middleRow[0], bottomRow[0]);
                Assert.Equal(Visibility.Collapsed, serviceHeader.SeparatorVisibility);
            });
        }

        /// <summary>
        /// Verifies that the header row covers the corner with the header background and bottom line brushes of the theme,
        /// that the "Service" column stays exactly as wide as the rows, and that the search box keeps its shared style.
        /// </summary>
        /// <param name="theme">The theme.</param>
        [Theory]
        [InlineData("Light")]
        [InlineData("Dark")]
        [InlineData("HC")]
        public void Corner_AboveTheVerticalScrollBar_UsesTheHeaderBrushesOfTheTheme(string theme)
        {
            OnServiceList(theme, (app, control) =>
            {
                // Arrange
                var scrollBar = GetBounds(GetVerticalScrollBar(control), control);
                var expectedBackground = app.FindResource("DataGridHeaderBackground");
                var expectedBorder = app.FindResource("DataGridHeaderBorderBrush");
                var onePixel = 1 / VisualTreeHelper.GetDpi(control).DpiScaleX;

                // Act
                var headerRow = GetDescendants<DataGridColumnHeadersPresenter>(control).Single();
                var filler = GetDescendants<DataGridColumnHeader>(control).Single(header => header.Column == null);
                var rows = GetDescendants<ScrollContentPresenter>(control).Single(presenter => presenter.Content is ItemsPresenter);
                var searchBox = GetDescendants<TextBox>(control).Single();

                // Assert
                Assert.Equal(scrollBar.Right, GetBounds(headerRow, control).Right, 3);
                // Layout rounding snaps the two edges to device pixels separately, so they can differ by one (issue #8919)
                Assert.True(scrollBar.Right - GetBounds(filler, control).Right <= onePixel + 0.001, "The filler header does not reach the corner.");
                Assert.True(ReferenceEquals(expectedBackground, filler.Background), "The corner does not use the header background brush.");
                Assert.True(ReferenceEquals(expectedBorder, filler.BorderBrush), "The corner does not use the header border brush.");
                Assert.Equal(rows.ActualWidth, GetServiceHeader(control).ActualWidth, 3);
                Assert.True(ReferenceEquals(app.FindResource(typeof(TextBox)), searchBox.Style), "The search box lost its shared style.");
            });
        }

        /// <summary>
        /// Verifies that the rows of the services list draw their separators with the bottom border of the cell template only,
        /// not with the built-in gridlines of the grid (issue #8858).
        /// </summary>
        [Fact]
        public void SidebarRows_UseOnlyTheBottomBorderForSeparators()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory),
                "src", "Servy.Manager", "Views", "Controls", "ServiceListControl.xaml");
            var root = XDocument.Load(path).Root!;
            var ns = root.Name.Namespace;

            // Act
            var grid = root.Descendants(ns + "DataGrid").Single();
            var separator = grid.Descendants(ns + "DataGridTemplateColumn.CellTemplate")
                .Single().Element(ns + "DataTemplate")!.Element(ns + "Border")!;

            // Assert
            Assert.Equal("None", grid.Attribute("GridLinesVisibility")?.Value);
            Assert.Equal("0,0,0,1", separator.Attribute("BorderThickness")?.Value);
            Assert.Equal("{DynamicResource SeparatorBrush}", separator.Attribute("BorderBrush")?.Value);
        }

        /// <summary>
        /// Verifies that the rows of the services list take the hover brush of the theme under the mouse, and that no
        /// <c>RowBackground</c> on the grid overrides it (issue #8875). The row style has no key, so that the grid applies it
        /// to its rows (issue #8892).
        /// </summary>
        [Fact]
        public void SidebarRows_UseTheThemeHoverBrushUnderTheMouse()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory),
                "src", "Servy.Manager", "Views", "Controls", "ServiceListControl.xaml");
            var root = XDocument.Load(path).Root!;
            var ns = root.Name.Namespace;
            var grid = root.Descendants(ns + "DataGrid").Single();
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

            // Act
            var rowStyle = grid.Element(ns + "DataGrid.Resources")!.Elements(ns + "Style")
                .Single(style => style.Attribute("TargetType")?.Value == "DataGridRow");
            var hover = rowStyle.Element(ns + "Style.Triggers")!.Elements(ns + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == "IsMouseOver" && trigger.Attribute("Value")?.Value == "True");
            var background = hover.Elements(ns + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "Background");

            // Assert
            Assert.Null(rowStyle.Attribute(x + "Key"));
            Assert.Null(grid.Attribute("RowBackground"));
            Assert.Equal("{DynamicResource RowHoverBrush}", background.Attribute("Value")?.Value);
        }
    }
}
