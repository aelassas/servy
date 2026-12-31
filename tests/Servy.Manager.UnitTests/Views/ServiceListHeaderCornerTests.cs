using Servy.Core.Config;
using Servy.Manager.Models;
using Servy.Manager.Views.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the corner above the vertical scrollbar of the services list looks like the "Service" column header next to
    /// it (issue #8617), with no vertical divider between them (issue #8621). Also tests the separators (issue #8858) and the
    /// hover brush (issue #8875) the XAML of the control declares for its rows. The control is laid out without a window, on
    /// the thread of the shared test <see cref="Application"/>, with the Windows theme of the machine that runs the test. It
    /// is not rendered to a bitmap: that sometimes kept the .NET Framework test host from exiting after the last test, so the
    /// recorded drawings are compared instead.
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
        /// application and runs <paramref name="test"/> on it there. The keyed resources the control takes from the Servy Manager
        /// <c>App.xaml</c> are replaced by placeholders for the duration of the call.
        /// </summary>
        /// <param name="test">The test body.</param>
        private static void OnServiceList(Action<ServiceListControl> test)
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
            {
                var resources = new ResourceDictionary
                {
                    { "DataGridSelectionColorsStyle", new Style(typeof(DataGrid)) },
                    { "ToolbarFocusVisualStyle", new Style(typeof(Control)) },
                    { "RowHoverBrush", Brushes.LightGray },
                };
                app.Resources.MergedDictionaries.Add(resources);
                try
                {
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

                    test(control);
                }
                finally
                {
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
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
        /// Describes what a column header draws behind its content: the vertical position, height and colors of each shape.
        /// </summary>
        /// <param name="header">The column header.</param>
        /// <returns>One line per shape.</returns>
        private static string[] DescribeBackground(DataGridColumnHeader header)
        {
            var drawing = VisualTreeHelper.GetDrawing(GetDescendants<Border>(header).First());
            Assert.True(drawing != null, "The column header draws nothing.");

            return GetShapes(drawing)
                .Select(shape => string.Format(
                    CultureInfo.InvariantCulture, "{0:0.##}+{1:0.##} {2}", shape.Bounds.Top, shape.Bounds.Height, DescribeBrush(shape.Brush)))
                .ToArray();
        }

        /// <summary>
        /// Gets the width of each shape a column header draws behind its content. A vertical line is narrower than the header.
        /// </summary>
        /// <param name="header">The column header.</param>
        /// <returns>The widths in device-independent pixels.</returns>
        private static double[] GetShapeWidths(DataGridColumnHeader header)
        {
            var drawing = VisualTreeHelper.GetDrawing(GetDescendants<Border>(header).First());
            Assert.True(drawing != null, "The column header draws nothing.");

            return GetShapes(drawing).Select(shape => shape.Bounds.Width).ToArray();
        }

        /// <summary>
        /// Verifies that the header row covers the corner, that the filler header it shows there has the same height, background
        /// and bottom line as the "Service" column header, and that the "Service" column stays exactly as wide as the rows.
        /// </summary>
        [Fact]
        public void Corner_AboveTheVerticalScrollBar_IsDrawnLikeTheServiceHeader()
        {
            OnServiceList(control =>
            {
                // Arrange
                var scrollBar = GetBounds(GetVerticalScrollBar(control), control);
                var header = GetServiceHeader(control);
                var filler = GetDescendants<DataGridColumnHeader>(control).Single(columnHeader => columnHeader.Column == null);
                var rows = GetDescendants<ScrollContentPresenter>(control).Single(presenter => presenter.Content is ItemsPresenter);
                var onePixel = 1 / VisualTreeHelper.GetDpi(control).DpiScaleX;

                // Act
                var headerRow = GetBounds(GetDescendants<DataGridColumnHeadersPresenter>(control).Single(), control);
                var headerBackground = DescribeBackground(header);
                var cornerBackground = DescribeBackground(filler);

                // Assert
                Assert.Equal(scrollBar.Right, headerRow.Right, 3);
                Assert.Equal(scrollBar.Top, headerRow.Bottom, 3);
                // Layout rounding snaps the two edges to device pixels separately, so they can differ by one (issue #8919)
                Assert.True(scrollBar.Right - GetBounds(filler, control).Right <= onePixel + 0.001, "The filler header does not reach the corner.");
                Assert.Equal(header.ActualHeight, filler.ActualHeight, 3);
                Assert.NotEmpty(headerBackground);
                Assert.Equal(headerBackground, cornerBackground);
                Assert.Equal(rows.ActualWidth, header.ActualWidth, 3);
            });
        }

        /// <summary>
        /// Verifies that neither the "Service" column header nor the filler header in the corner draws a vertical line at its
        /// left or right edge, so there is no vertical divider between them.
        /// </summary>
        [Fact]
        public void ServiceHeader_NextToTheCorner_HasNoVerticalDivider()
        {
            OnServiceList(control =>
            {
                // Arrange
                var header = GetServiceHeader(control);
                var filler = GetDescendants<DataGridColumnHeader>(control).Single(columnHeader => columnHeader.Column == null);

                // Act
                var headerWidths = GetShapeWidths(header);
                var fillerWidths = GetShapeWidths(filler);

                // Assert
                Assert.NotEmpty(headerWidths);
                Assert.NotEmpty(fillerWidths);
                Assert.All(headerWidths, width => Assert.Equal(header.ActualWidth, width, 3));
                Assert.All(fillerWidths, width => Assert.Equal(filler.ActualWidth, width, 3));
                Assert.Equal(Visibility.Collapsed, header.SeparatorVisibility);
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
            var root = XDocument.Load(path).Root;
            var ns = root.Name.Namespace;

            // Act
            var grid = root.Descendants(ns + "DataGrid").Single();
            var separator = grid.Descendants(ns + "DataGridTemplateColumn.CellTemplate")
                .Single().Element(ns + "DataTemplate").Element(ns + "Border");

            // Assert
            Assert.Equal("None", grid.Attribute("GridLinesVisibility")?.Value);
            Assert.Equal("0,0,0,1", separator.Attribute("BorderThickness")?.Value);
            Assert.Equal("#F0F0F0", separator.Attribute("BorderBrush")?.Value);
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
            var root = XDocument.Load(path).Root;
            var ns = root.Name.Namespace;
            var grid = root.Descendants(ns + "DataGrid").Single();
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

            // Act
            var rowStyle = grid.Element(ns + "DataGrid.Resources").Elements(ns + "Style")
                .Single(style => style.Attribute("TargetType")?.Value == "DataGridRow");
            var hover = rowStyle.Element(ns + "Style.Triggers").Elements(ns + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == "IsMouseOver" && trigger.Attribute("Value")?.Value == "True");
            var background = hover.Elements(ns + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "Background");

            // Assert
            Assert.Null(rowStyle.Attribute(x + "Key"));
            Assert.Null(grid.Attribute("RowBackground"));
            Assert.Equal("{StaticResource RowHoverBrush}", background.Attribute("Value")?.Value);
        }
    }
}
