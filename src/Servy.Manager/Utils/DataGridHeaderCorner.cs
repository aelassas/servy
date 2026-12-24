using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Servy.Manager.Utils
{
    /// <summary>
    /// Fills the corner above the vertical scrollbar of a <see cref="DataGrid"/> like its column headers, without a divider of
    /// its own. It also hides the divider of the last visible column header, unless the grid keeps it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The template of a <see cref="DataGrid"/> puts the header row beside the scrollbar column, so the cell above the vertical
    /// scrollbar holds nothing and shows what is behind the grid. A grid that never scrolls sideways can let its header row span
    /// that cell. In a grid that does, a header that is partly scrolled out would then show above the scrollbar. This class adds
    /// an empty column header to that cell only, so the header row keeps its own clipped area.
    /// </para>
    /// <para>
    /// The added header takes its look from the theme, like every other column header, so no color is repeated here.
    /// </para>
    /// </remarks>
    public static class DataGridHeaderCorner
    {
        /// <summary>
        /// The name of the empty header the template of the header row draws behind the column headers.
        /// </summary>
        private const string FillerHeaderName = "PART_FillerColumnHeader";

        /// <summary>
        /// Identifies the <c>IsFilled</c> attached property: whether the corner next to a header row is filled. Set it with a
        /// style in the resources of the grid, so it also reaches the header row of a template the grid applies later.
        /// </summary>
        public static readonly DependencyProperty IsFilledProperty = DependencyProperty.RegisterAttached(
            "IsFilled", typeof(bool), typeof(DataGridHeaderCorner), new PropertyMetadata(false, OnIsFilledChanged));

        /// <summary>
        /// Identifies the <c>KeepsLastDivider</c> attached property: whether the last visible column header keeps the divider at
        /// its right edge, like the other column headers. Set it in the same style as <see cref="IsFilledProperty"/>, because it
        /// has no effect without that property and does not give back a divider that is already hidden.
        /// </summary>
        public static readonly DependencyProperty KeepsLastDividerProperty = DependencyProperty.RegisterAttached(
            "KeepsLastDivider", typeof(bool), typeof(DataGridHeaderCorner), new PropertyMetadata(false));

        /// <summary>
        /// Attached to a header row by <see cref="OnIsFilledChanged(DependencyObject, DependencyPropertyChangedEventArgs)"/>:
        /// the layout handler it registered, so the handler can be unregistered.
        /// </summary>
        private static readonly DependencyProperty LayoutHookProperty = DependencyProperty.RegisterAttached(
            "LayoutHook", typeof(EventHandler), typeof(DataGridHeaderCorner));

        /// <summary>
        /// Attached to a header row by <see cref="AddCorner(Grid, DataGridColumnHeadersPresenter, DataGridColumnHeader)"/>: the
        /// element that fills the corner next to it.
        /// </summary>
        private static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached(
            "Corner", typeof(Canvas), typeof(DataGridHeaderCorner));

        /// <summary>
        /// Gets whether the corner next to a header row is filled.
        /// </summary>
        /// <param name="headerRow">The header row of the grid.</param>
        /// <returns><see langword="true"/> when the corner is filled.</returns>
        public static bool GetIsFilled(DataGridColumnHeadersPresenter headerRow)
        {
            return (bool)headerRow.GetValue(IsFilledProperty);
        }

        /// <summary>
        /// Sets whether the corner next to a header row is filled.
        /// </summary>
        /// <param name="headerRow">The header row of the grid.</param>
        /// <param name="value">
        /// <see langword="true"/> to fill the corner. <see langword="false"/> stops the updates, but does not remove what was
        /// already added.
        /// </param>
        public static void SetIsFilled(DataGridColumnHeadersPresenter headerRow, bool value)
        {
            headerRow.SetValue(IsFilledProperty, value);
        }

        /// <summary>
        /// Gets whether the last visible column header of a header row keeps its divider.
        /// </summary>
        /// <param name="headerRow">The header row of the grid.</param>
        /// <returns><see langword="true"/> when the last visible column header keeps its divider.</returns>
        public static bool GetKeepsLastDivider(DataGridColumnHeadersPresenter headerRow)
        {
            return (bool)headerRow.GetValue(KeepsLastDividerProperty);
        }

        /// <summary>
        /// Sets whether the last visible column header of a header row keeps its divider.
        /// </summary>
        /// <param name="headerRow">The header row of the grid.</param>
        /// <param name="value">
        /// <see langword="true"/> to keep the divider, <see langword="false"/> to hide it.
        /// </param>
        public static void SetKeepsLastDivider(DataGridColumnHeadersPresenter headerRow, bool value)
        {
            headerRow.SetValue(KeepsLastDividerProperty, value);
        }

        /// <summary>
        /// Starts or stops updating a header row after each layout pass.
        /// </summary>
        /// <param name="d">The header row.</param>
        /// <param name="e">The old and the new value of the property.</param>
        /// <remarks>
        /// The style that sets the property is applied while WPF walks the tree the header row is in, when no element can be
        /// added to it. A layout pass follows in any case, also when a column is shown, hidden, moved or resized.
        /// </remarks>
        private static void OnIsFilledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is DataGridColumnHeadersPresenter headerRow))
            {
                return;
            }

            if (headerRow.GetValue(LayoutHookProperty) is EventHandler oldHook)
            {
                headerRow.LayoutUpdated -= oldHook;
                headerRow.ClearValue(LayoutHookProperty);
            }

            if ((bool)e.NewValue)
            {
                EventHandler hook = (sender, args) => Update(headerRow);
                headerRow.LayoutUpdated += hook;
                headerRow.SetValue(LayoutHookProperty, hook);
            }
        }

        /// <summary>
        /// Adds the corner the first time, and hides the divider of the last visible column header unless the grid keeps it.
        /// </summary>
        /// <param name="headerRow">The header row.</param>
        private static void Update(DataGridColumnHeadersPresenter headerRow)
        {
            if (!(VisualTreeHelper.GetParent(headerRow) is Grid templateGrid)
                || !(headerRow.Template?.FindName(FillerHeaderName, headerRow) is DataGridColumnHeader filler)
                || !((headerRow.TemplatedParent as FrameworkElement)?.TemplatedParent is DataGrid grid))
            {
                return;
            }

            if (headerRow.GetValue(CornerProperty) == null)
            {
                AddCorner(templateGrid, headerRow, filler);
            }

            if (!GetKeepsLastDivider(headerRow))
            {
                HideLastDivider(grid, headerRow);
            }
        }

        /// <summary>
        /// Adds an empty column header to the cell right of the header row, which is above the vertical scrollbar.
        /// </summary>
        /// <param name="templateGrid">The grid of the template that holds the header row and the scrollbars.</param>
        /// <param name="headerRow">The header row.</param>
        /// <param name="filler">The empty header behind the column headers, whose background the corner takes.</param>
        /// <remarks>
        /// The header is in a <see cref="Canvas"/> because a canvas asks for no space: the scrollbar alone decides how wide the
        /// cell is, and without a vertical scrollbar the corner has no width.
        /// </remarks>
        private static void AddCorner(Grid templateGrid, DataGridColumnHeadersPresenter headerRow, DataGridColumnHeader filler)
        {
            var corner = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            Grid.SetRow(corner, Grid.GetRow(headerRow));
            Grid.SetColumn(corner, Grid.GetColumn(headerRow) + Grid.GetColumnSpan(headerRow));

            var header = new DataGridColumnHeader { SeparatorVisibility = Visibility.Collapsed };
            header.SetBinding(Control.BackgroundProperty, new Binding(nameof(Control.Background)) { Source = filler });
            header.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { Source = corner });
            header.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(FrameworkElement.ActualHeight)) { Source = corner });
            corner.Children.Add(header);

            // Some themes also draw a divider at the right edge of the filler, which is next to the corner when the columns are
            // narrower than the grid
            SetDividerHidden(filler, true);

            headerRow.SetValue(CornerProperty, corner);
            templateGrid.Children.Add(corner);
        }

        /// <summary>
        /// Hides the divider of the last visible column header, in display order, and gives the other headers theirs back.
        /// </summary>
        /// <param name="grid">The grid that owns the columns.</param>
        /// <param name="headerRow">The header row.</param>
        private static void HideLastDivider(DataGrid grid, DataGridColumnHeadersPresenter headerRow)
        {
            var lastColumn = grid.Columns
                .Where(column => column.Visibility == Visibility.Visible)
                .OrderBy(column => column.DisplayIndex)
                .LastOrDefault();

            for (var index = 0; index < headerRow.Items.Count; index++)
            {
                if (!(headerRow.ItemContainerGenerator.ContainerFromIndex(index) is DataGridColumnHeader header))
                {
                    continue;
                }

                SetDividerHidden(header, header.Column != null && header.Column == lastColumn);
            }
        }

        /// <summary>
        /// Hides the divider of a header, or gives it back the visibility of its style, and draws the header again when that
        /// changes something.
        /// </summary>
        /// <param name="header">The header.</param>
        /// <param name="hidden">Whether to hide the divider.</param>
        /// <remarks>
        /// The Windows themes draw the background and the divider of a header in one <see cref="Border"/>, which does not draw
        /// itself again when only the visibility of the divider changes.
        /// </remarks>
        private static void SetDividerHidden(DataGridColumnHeader header, bool hidden)
        {
            var oldVisibility = header.SeparatorVisibility;
            if (hidden)
            {
                header.SeparatorVisibility = Visibility.Collapsed;
            }
            else
            {
                header.ClearValue(DataGridColumnHeader.SeparatorVisibilityProperty);
            }

            if (header.SeparatorVisibility != oldVisibility)
            {
                InvalidateBorders(header);
            }
        }

        /// <summary>
        /// Makes every <see cref="Border"/> below an element draw itself again.
        /// </summary>
        /// <param name="parent">The element.</param>
        private static void InvalidateBorders(DependencyObject parent)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                (child as Border)?.InvalidateVisual();
                InvalidateBorders(child);
            }
        }
    }
}
