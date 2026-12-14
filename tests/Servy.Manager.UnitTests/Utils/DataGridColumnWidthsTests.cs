using Servy.Manager.Utils;
using Servy.Testing;
using System.Windows.Controls;
using System.Windows;
using System;
using System.Collections.Generic;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;

namespace Servy.Manager.UnitTests.Utils
{
    /// <summary>
    /// Tests for <see cref="DataGridColumnWidths"/>, which applies, captures and resets the persisted
    /// column widths of a <see cref="DataGrid"/>.
    /// </summary>
    public class DataGridColumnWidthsTests
    {
        /// <summary>
        /// Builds a grid shaped like the Manager tables: a header-less fixed column, two resizable pixel
        /// columns, a column the user cannot resize and a star column.
        /// </summary>
        private static DataGrid CreateGrid()
        {
            var grid = new DataGrid { AutoGenerateColumns = false };
            grid.Columns.Add(new DataGridTextColumn { Width = new DataGridLength(32), CanUserResize = false });
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Width = new DataGridLength(120), MinWidth = 100 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Status", Width = new DataGridLength(90), MinWidth = 80, MaxWidth = 400 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Actions", Width = new DataGridLength(160), CanUserResize = false });
            grid.Columns.Add(new DataGridTextColumn { Header = "Message", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 200 });
            return grid;
        }

        /// <summary>
        /// Asserts that a column has an absolute width of <paramref name="expected"/> device-independent units.
        /// </summary>
        private static void AssertPixelWidth(double expected, DataGridColumn column)
        {
            Assert.True(column.Width.IsAbsolute);
            Assert.Equal(expected, column.Width.Value);
        }

        [Fact]
        public void Apply_PersistedWidths_ResizesOnlyTheResizableNonStarColumnsWithAHeader()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();

                // Act
                DataGridColumnWidths.Apply(grid, "Name=250,Status=95.5,Actions=300,Message=500");

                // Assert
                AssertPixelWidth(32, grid.Columns[0]);
                AssertPixelWidth(250, grid.Columns[1]);
                AssertPixelWidth(95.5, grid.Columns[2]);
                AssertPixelWidth(160, grid.Columns[3]);
                Assert.True(grid.Columns[4].Width.IsStar);
            });
        }

        [Fact]
        public void Apply_PersistedWidthOutsideTheColumnLimits_IsLimitedToMinWidthAndMaxWidth()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();

                // Act
                DataGridColumnWidths.Apply(grid, "Name=10,Status=900");

                // Assert
                AssertPixelWidth(100, grid.Columns[1]);
                AssertPixelWidth(400, grid.Columns[2]);
            });
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("PID=60")]
        [InlineData("Name=abc")]
        public void Apply_NothingUsablePersistedForAColumn_KeepsItsWidth(string persisted)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();

                // Act
                DataGridColumnWidths.Apply(grid, persisted);

                // Assert
                AssertPixelWidth(120, grid.Columns[1]);
                AssertPixelWidth(90, grid.Columns[2]);
            });
        }

        [Fact]
        public void Capture_VisibleColumns_WritesTheirWidthsAndKeepsThePreviousWidthOfAHiddenColumn()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                grid.Columns[1].Width = new DataGridLength(250);
                grid.Columns[2].Visibility = Visibility.Collapsed;

                // Act
                var text = DataGridColumnWidths.Capture(grid, "Name=120,Status=300");

                // Assert: no header-less, non-resizable or star column; "Status" is hidden and keeps 300
                Assert.Equal("Name=250,Status=300", text);
            });
        }

        [Fact]
        public void Capture_AutoSizedColumnThatWasNeverResized_IsLeftOut()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: no Width, so the column sizes itself to its content, like Status or Startup Type
                var grid = CreateGrid();
                grid.Columns.Add(new DataGridTextColumn { Header = "Startup Type", MinWidth = 120 });

                // Act
                var text = DataGridColumnWidths.Capture(grid, null);

                // Assert
                Assert.Equal("Name=120,Status=90", text);
            });
        }

        [Fact]
        public void Apply_PersistedWidthForAnAutoSizedColumn_PinsItAndCaptureKeepsIt()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                grid.Columns.Add(new DataGridTextColumn { Header = "Startup Type", MinWidth = 120 });

                // Act
                DataGridColumnWidths.Apply(grid, "Startup Type=200");
                var text = DataGridColumnWidths.Capture(grid, "Startup Type=200");

                // Assert
                AssertPixelWidth(200, grid.Columns[5]);
                Assert.Equal("Name=120,Status=90,Startup Type=200", text);
            });
        }

        [Fact]
        public void Reset_AfterApply_GivesEveryColumnItsDeclaredWidthBack()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var defaults = DataGridColumnWidths.CaptureDefaults(grid);
                DataGridColumnWidths.Apply(grid, "Name=250,Status=200");

                // Act
                DataGridColumnWidths.Reset(grid, defaults);

                // Assert
                AssertPixelWidth(32, grid.Columns[0]);
                AssertPixelWidth(120, grid.Columns[1]);
                AssertPixelWidth(90, grid.Columns[2]);
                AssertPixelWidth(160, grid.Columns[3]);
                Assert.True(grid.Columns[4].Width.IsStar);
            });
        }

        [Fact]
        public void Reset_ColumnAddedAfterTheDefaultsWereRecorded_IsLeftAsItIs()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var defaults = DataGridColumnWidths.CaptureDefaults(grid);
                grid.Columns.Add(new DataGridTextColumn { Header = "Late", Width = new DataGridLength(75) });

                // Act
                DataGridColumnWidths.Reset(grid, defaults);

                // Assert
                AssertPixelWidth(75, grid.Columns[5]);
            });
        }

        [Fact]
        public void AddWidthChangedHandler_HandledColumnResized_CallsTheHandlerWithTheColumn()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var senders = new List<object>();
                DataGridColumnWidths.AddWidthChangedHandler(grid, (s, e) => senders.Add(s));

                // Act
                grid.Columns[1].Width = new DataGridLength(250);

                // Assert
                Assert.Equal(new object[] { grid.Columns[1] }, senders);
            });
        }

        [Fact]
        public void AddWidthChangedHandler_ColumnThatIsNotPersistedResized_DoesNotCallTheHandler()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var calls = 0;
                DataGridColumnWidths.AddWidthChangedHandler(grid, (s, e) => calls++);

                // Act: the header-less column and the one the user cannot resize
                grid.Columns[0].Width = new DataGridLength(50);
                grid.Columns[3].Width = new DataGridLength(200);

                // Assert
                Assert.Equal(0, calls);
            });
        }

        [Fact]
        public void Methods_ResizableColumnWithoutAHeaderText_AreLeftOut()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: resizable pixel columns whose header is a control or an empty text
                var grid = CreateGrid();
                grid.Columns.Add(new DataGridTextColumn { Header = new CheckBox(), Width = new DataGridLength(40) });
                grid.Columns.Add(new DataGridTextColumn { Header = string.Empty, Width = new DataGridLength(50) });
                var calls = 0;
                DataGridColumnWidths.AddWidthChangedHandler(grid, (s, e) => calls++);

                // Act
                grid.Columns[5].Width = new DataGridLength(60);
                grid.Columns[6].Width = new DataGridLength(70);
                var text = DataGridColumnWidths.Capture(grid, null);

                // Assert: nothing was reported, nothing was captured, and Capture did not throw
                Assert.Equal(0, calls);
                Assert.Equal("Name=120,Status=90", text);
            });
        }

        [Fact]
        public void RemoveWidthChangedHandler_ColumnResizedAfterwards_DoesNotCallTheHandler()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var calls = 0;
                EventHandler handler = (s, e) => calls++;
                DataGridColumnWidths.AddWidthChangedHandler(grid, handler);
                grid.Columns[1].Width = new DataGridLength(250);

                // Act
                DataGridColumnWidths.RemoveWidthChangedHandler(grid, handler);
                grid.Columns[1].Width = new DataGridLength(300);
                grid.Columns[2].Width = new DataGridLength(200);

                // Assert: only the change made before the removal was reported
                Assert.Equal(1, calls);
            });
        }

        [Fact]
        public void PinAutoFittedWidth_ColumnAutoFittedByADoubleClick_MakesItsWidthAbsoluteAndCallsTheHandler()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: a double-click on a header gripper sets the width of the column to Auto
                var grid = CreateGrid();
                var column = grid.Columns[1];
                column.Width = DataGridLength.Auto;
                var fitted = column.ActualWidth;
                var senders = new List<object>();

                // Act
                var pinned = DataGridColumnWidths.PinAutoFittedWidth(column, (s, e) => senders.Add(s), new Dictionary<DataGridColumn, DataGridLength>(), 1);
                var text = DataGridColumnWidths.Capture(grid, null);

                // Assert: the fitted width plus one device pixel, which is one unit at 96 DPI
                Assert.True(pinned);
                AssertPixelWidth(fitted + 1, column);
                Assert.Equal(new object[] { column }, senders);
                Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Name={0:0.##},Status=90", fitted + 1), text);
            });
        }

        [Fact]
        public void PinAutoFittedWidth_ColumnThatIsNotAutoSizedOrNotPersisted_IsLeftAsItIs()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: a pixel column, the column the user cannot resize set to Auto, and the star column
                var grid = CreateGrid();
                grid.Columns[3].Width = DataGridLength.Auto;
                var calls = 0;
                EventHandler handler = (s, e) => calls++;
                var starColumns = new Dictionary<DataGridColumn, DataGridLength>();

                // Act
                var pinnedPixel = DataGridColumnWidths.PinAutoFittedWidth(grid.Columns[2], handler, starColumns, 1);
                var pinnedNotResizable = DataGridColumnWidths.PinAutoFittedWidth(grid.Columns[3], handler, starColumns, 1);
                var pinnedStar = DataGridColumnWidths.PinAutoFittedWidth(grid.Columns[4], handler, starColumns, 1);

                // Assert
                Assert.False(pinnedPixel);
                Assert.False(pinnedNotResizable);
                Assert.False(pinnedStar);
                AssertPixelWidth(90, grid.Columns[2]);
                Assert.True(grid.Columns[3].Width.IsAuto);
                Assert.True(grid.Columns[4].Width.IsStar);
                Assert.Equal(0, calls);
            });
        }

        [Fact]
        public void PinAutoFittedWidth_StarColumnTheDoubleClickTurnedIntoAuto_GetsItsStarWidthBackAndIsNotPersisted()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: the star column is recorded with its 2* width, then a double-click on its header gripper sets it to Auto
                var grid = CreateGrid();
                var message = grid.Columns[4];
                message.Width = new DataGridLength(2, DataGridLengthUnitType.Star);
                var starColumns = new Dictionary<DataGridColumn, DataGridLength> { { message, message.Width } };
                message.Width = DataGridLength.Auto;
                var calls = 0;

                // Act
                var pinned = DataGridColumnWidths.PinAutoFittedWidth(message, (s, e) => calls++, starColumns, 1);
                var text = DataGridColumnWidths.Capture(grid, null);

                // Assert: the column fills the remaining width again, nothing was pinned and Message is not written
                Assert.False(pinned);
                Assert.True(message.Width.IsStar);
                Assert.Equal(2, message.Width.Value);
                Assert.Equal(0, calls);
                Assert.Equal("Name=120,Status=90", text);
            });
        }

        /// <summary>
        /// Verifies that a <see cref="DataGridLengthUnitType.SizeToHeader"/> column the user auto-fits by double-clicking the
        /// edge of its header, which turns it into an auto-sized column, gets its fitted width plus one device pixel as an
        /// absolute width and is captured, while the star column of the same grid keeps its star width and is not captured
        /// (issue #8438).
        /// </summary>
        [Fact]
        public void PinAutoFittedWidth_SizeToHeaderColumnAutoFitted_PinsTheFittedWidthPlusOneDevicePixelAndLeavesTheStarColumn()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: Log On As sizes to its header like ColLogOnAs, and the double-click sets it to Auto; 150% DPI
                var grid = CreateGrid();
                var logOnAs = new DataGridTextColumn { Header = "Log On As", Width = DataGridLength.SizeToHeader, MinWidth = 80 };
                grid.Columns.Insert(3, logOnAs);
                var message = grid.Columns[5];
                var starColumns = new Dictionary<DataGridColumn, DataGridLength> { { message, message.Width } };
                logOnAs.Width = DataGridLength.Auto;
                var fitted = logOnAs.ActualWidth;
                var calls = 0;

                // Act
                var pinned = DataGridColumnWidths.PinAutoFittedWidth(logOnAs, (s, e) => calls++, starColumns, 1.5);
                var text = DataGridColumnWidths.Capture(grid, null);

                // Assert
                Assert.True(pinned);
                AssertPixelWidth(fitted + 1 / 1.5, logOnAs);
                Assert.Equal(1, calls);
                Assert.True(message.Width.IsStar);
                Assert.Equal(1, message.Width.Value);
                Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Name=120,Status=90,Log On As={0:0.##}", fitted + 1 / 1.5), text);
            });
        }

        /// <summary>
        /// Verifies, on a laid-out grid that rounds its layout to device pixels like the Manager tables, that a cell whose text
        /// is trimmed with an ellipsis keeps its whole text once the auto-fitted width of its column is pinned, when the width
        /// of that text is rounded down to the device pixel below it (issue #8438: <c>Network Service</c> in Log On As fitted,
        /// then came back with <c>...</c>).
        /// </summary>
        [Fact]
        public void PinAutoFittedWidth_TrimmedTextWhoseFittedWidthIsRoundedDown_KeepsItsWholeText()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: a text whose width with the 5-unit margin ends between 0.05 and 0.45 device pixels past a whole
                // device pixel, so the fitted cell width is rounded down below the width of the text
                var cellTemplate = (DataTemplate)XamlReader.Parse(
                    "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                    + "<TextBlock Text=\"{Binding}\" Margin=\"5,0,0,0\" TextWrapping=\"NoWrap\" TextTrimming=\"CharacterEllipsis\" HorizontalAlignment=\"Left\" />"
                    + "</DataTemplate>");
                var grid = new DataGrid { AutoGenerateColumns = false, UseLayoutRounding = true, IsReadOnly = true };
                var column = new DataGridTemplateColumn { Header = "Log On As", Width = DataGridLength.SizeToHeader, MinWidth = 40, CellTemplate = cellTemplate };
                grid.Columns.Add(column);
                var window = new Window
                {
                    Content = grid,
                    Width = 600,
                    Height = 200,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = SystemParameters.VirtualScreenLeft - 2000,
                    Top = SystemParameters.VirtualScreenTop - 2000,
                };
                try
                {
                    window.Show();
                    var pixelsPerDip = VisualTreeHelper.GetDpi(grid).PixelsPerDip;
                    grid.ItemsSource = new[] { FindTextRoundedDown(grid, pixelsPerDip) };
                    LayOut(window);
                    column.Width = DataGridLength.Auto;
                    LayOut(window);
                    var autoSizedTextWidth = FindCellText(grid).DesiredSize.Width;

                    // Act
                    var pinned = DataGridColumnWidths.PinAutoFittedWidth(column, (s, e) => { }, new Dictionary<DataGridColumn, DataGridLength>(), pixelsPerDip);
                    LayOut(window);

                    // Assert: the text block is as wide as it was while the column was auto-sized, so no character was trimmed
                    Assert.True(pinned);
                    Assert.Equal(autoSizedTextWidth, FindCellText(grid).DesiredSize.Width);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        /// <summary>
        /// Finds a text whose width, with the 5-unit left margin of the cell template, ends between 0.05 and 0.45 device
        /// pixels past a whole device pixel in the font of <paramref name="grid"/>.
        /// </summary>
        /// <param name="grid">The grid whose font is used to measure the candidates.</param>
        /// <param name="pixelsPerDip">The number of device pixels per device-independent unit.</param>
        /// <returns>The first candidate text that matches.</returns>
        private static string FindTextRoundedDown(DataGrid grid, double pixelsPerDip)
        {
            var typeface = new Typeface(grid.FontFamily, grid.FontStyle, grid.FontWeight, grid.FontStretch);
            foreach (var suffix in new[] { "", "i", "l", "r", "t", "e", "s", "x", "m", "W", "ii", "ee", "rr", "tt", "xx", "mm" })
            {
                foreach (var stem in new[] { "Network Service", "Local Service", "LocalSystem", "Network Servic", "NT AUTHORITY", "Wxyz Wxyz" })
                {
                    var candidate = stem + suffix;
                    var formatted = new FormattedText(candidate, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        typeface, grid.FontSize, Brushes.Black, pixelsPerDip);
                    var devicePixels = (formatted.WidthIncludingTrailingWhitespace + 5) * pixelsPerDip;
                    var fraction = devicePixels - Math.Floor(devicePixels);
                    if (fraction > 0.05 && fraction < 0.45)
                    {
                        return candidate;
                    }
                }
            }

            throw new InvalidOperationException("No candidate text ends between 0.05 and 0.45 device pixels past a whole device pixel.");
        }

        /// <summary>
        /// Lays out <paramref name="window"/> and runs the dispatcher for 150 milliseconds, so the layout work the grid
        /// queues on the dispatcher is done too.
        /// </summary>
        /// <param name="window">The shown window to lay out.</param>
        private static void LayOut(Window window)
        {
            window.UpdateLayout();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            window.UpdateLayout();
        }

        /// <summary>
        /// Finds the text block of the first cell of the first column of a laid-out grid.
        /// </summary>
        /// <param name="grid">The grid to search.</param>
        /// <returns>The text block the cell template created.</returns>
        private static TextBlock FindCellText(DataGrid grid)
        {
            var cell = FindDescendant<DataGridCell>(grid, c => c.Column == grid.Columns[0])
                ?? throw new InvalidOperationException("The grid has no cell in its first column.");
            return FindDescendant<TextBlock>(cell, t => true)
                ?? throw new InvalidOperationException("The cell has no text block.");
        }

        /// <summary>
        /// Finds the first descendant of <paramref name="root"/> in the visual tree, depth first, that is a
        /// <typeparamref name="T"/> and matches <paramref name="match"/>.
        /// </summary>
        /// <typeparam name="T">The type of the element to find.</typeparam>
        /// <param name="root">The element whose descendants are searched.</param>
        /// <param name="match">The condition the element must meet.</param>
        /// <returns>The element, or <see langword="null"/> when none matches.</returns>
        private static T FindDescendant<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                if (child is T element && match(element))
                {
                    return element;
                }

                var found = FindDescendant(child, match);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        [Fact]
        public void GetColumnToFit_RightGripper_ReturnsTheColumnOfTheHeader()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();

                // Act
                var column = DataGridColumnWidths.GetColumnToFit(grid, grid.Columns[2], false);

                // Assert
                Assert.Same(grid.Columns[2], column);
            });
        }

        [Fact]
        public void GetColumnToFit_LeftGripper_ReturnsThePreviousVisibleColumn()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange: Status is hidden, so the left gripper of Actions resizes Name
                var grid = CreateGrid();
                grid.Columns[2].Visibility = Visibility.Collapsed;

                // Act
                var beforeStatus = DataGridColumnWidths.GetColumnToFit(grid, grid.Columns[2], true);
                var beforeActions = DataGridColumnWidths.GetColumnToFit(grid, grid.Columns[3], true);
                var beforeFirst = DataGridColumnWidths.GetColumnToFit(grid, grid.Columns[0], true);

                // Assert
                Assert.Same(grid.Columns[1], beforeStatus);
                Assert.Same(grid.Columns[1], beforeActions);
                Assert.Null(beforeFirst);
            });
        }

        [Fact]
        public void RemoveAutoFitHandler_AfterAddAutoFitHandler_UnregistersTheMouseHook()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();
                var hookProperty = TestReflection.GetFieldStatic<DependencyProperty>(typeof(DataGridColumnWidths), "AutoFitHookProperty");
                DataGridColumnWidths.AddAutoFitHandler(grid, (s, e) => { });
                var hookAfterAdd = grid.GetValue(hookProperty);

                // Act
                DataGridColumnWidths.RemoveAutoFitHandler(grid);

                // Assert
                Assert.NotNull(hookAfterAdd);
                Assert.Null(grid.GetValue(hookProperty));
            });
        }

        [Fact]
        public void Methods_NullArguments_Throw()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = CreateGrid();

                // Act & Assert
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.CaptureDefaults(null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.Apply(null, "Name=250"));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.Capture(null, null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.Reset(null, DataGridColumnWidths.CaptureDefaults(grid)));
                Assert.Throws<ArgumentNullException>("defaults", () => DataGridColumnWidths.Reset(grid, null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.AddWidthChangedHandler(null, (s, e) => { }));
                Assert.Throws<ArgumentNullException>("handler", () => DataGridColumnWidths.AddWidthChangedHandler(grid, null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.RemoveWidthChangedHandler(null, (s, e) => { }));
                Assert.Throws<ArgumentNullException>("handler", () => DataGridColumnWidths.RemoveWidthChangedHandler(grid, null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.AddAutoFitHandler(null, (s, e) => { }));
                Assert.Throws<ArgumentNullException>("handler", () => DataGridColumnWidths.AddAutoFitHandler(grid, null));
                Assert.Throws<ArgumentNullException>("grid", () => DataGridColumnWidths.RemoveAutoFitHandler(null));
            });
        }
    }
}
