using Servy.Manager.Utils;
using Servy.Manager.ViewModels;
using Servy.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Servy.Manager.Views
{
    /// <summary>
    /// Interaction logic for <see cref="LogsView"/>.
    /// Represents the Logs tab UI in Servy Manager.
    /// Subscribes to the <see cref="LogsViewModel.ScrollLogsToTopRequested"/> event
    /// to scroll the logs DataGrid to the top when requested, and cancels any in-flight
    /// search when the view is unloaded.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class LogsView : UserControl
    {
        /// <summary>
        /// The width each logs column is declared with, recorded the first time the view is loaded and
        /// before the persisted widths are applied. <see langword="null"/> until then.
        /// </summary>
        private IReadOnlyDictionary<DataGridColumn, DataGridLength> _defaultColumnWidths;

        /// <summary>
        /// Occurs when the width of a column of the logs table changes, once the persisted widths have
        /// been restored. The main window listens to it to persist the window layout.
        /// </summary>
        internal event EventHandler ColumnWidthsChanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="LogsView"/> class, subscribing to
        /// <see cref="FrameworkElement.DataContextChanged"/> to re-wire the view model and to
        /// <see cref="FrameworkElement.Unloaded"/> to cancel any search still running.
        /// </summary>
        public LogsView()
        {
            InitializeComponent();
            DataContextChanged += LogsView_DataContextChanged;
            Unloaded += (s, e) => (DataContext as LogsViewModel)?.CancelSearch();
        }


        /// <summary>
        /// Handles the <see cref="FrameworkElement.Loaded"/> event for the LogsView.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event data that contains information about the event.</param>
        private void LogsView_Loaded(object sender, RoutedEventArgs e)
        {
            RestoreColumnVisibilities();
            RestoreColumnWidths();
        }

        /// <summary>
        /// Restores the column widths of the previous session from the configured LogsColumnWidths string.
        /// </summary>
        /// <remarks>
        /// <see cref="FrameworkElement.Loaded"/> is raised every time the Logs tab is shown, so the widths
        /// are applied the first time only; later calls would undo what the user resized in this session.
        /// </remarks>
        private void RestoreColumnWidths()
        {
            if (_defaultColumnWidths != null)
            {
                return;
            }

            _defaultColumnWidths = DataGridColumnWidths.CaptureDefaults(LogsDataGrid);

            if (Application.Current is App app)
            {
                DataGridColumnWidths.Apply(LogsDataGrid, app.LogsColumnWidths);
            }

            // Watch the columns only now, so restoring the widths is not reported as a change
            DataGridColumnWidths.AddWidthChangedHandler(LogsDataGrid, OnColumnWidthChanged);
            DataGridColumnWidths.AddAutoFitHandler(LogsDataGrid, OnColumnWidthChanged);
        }

        /// <summary>
        /// Raises <see cref="ColumnWidthsChanged"/> when the width of a column of the logs table changes.
        /// </summary>
        /// <param name="sender">The column whose width changed.</param>
        /// <param name="e">Event arguments containing event data.</param>
        private void OnColumnWidthChanged(object sender, EventArgs e)
        {
            ColumnWidthsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Reads the current column widths of the logs table in their persisted form.
        /// </summary>
        /// <returns>
        /// The <c>Header=Width</c> list to persist, or <see langword="null"/> when the view was never
        /// loaded in this session, in which case the persisted widths are left as they are.
        /// </returns>
        internal string CaptureColumnWidths()
        {
            if (_defaultColumnWidths == null)
            {
                return null;
            }

            return DataGridColumnWidths.Capture(LogsDataGrid, (Application.Current as App)?.LogsColumnWidths);
        }

        /// <summary>
        /// Gives every column of the logs table the width it is declared with.
        /// Does nothing when the view was never loaded in this session.
        /// </summary>
        internal void ResetColumnWidths()
        {
            if (_defaultColumnWidths != null)
            {
                DataGridColumnWidths.Reset(LogsDataGrid, _defaultColumnWidths);
            }
        }

        /// <summary>
        /// Restores column visibilities based on the configured LogsHiddenColumns string.
        /// </summary>
        private void RestoreColumnVisibilities()
        {
            var app = Application.Current as App;
            if (app == null || string.IsNullOrWhiteSpace(app.LogsHiddenColumns)) return;

            var hiddenSet = new HashSet<string>(
                app.LogsHiddenColumns.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                     .Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var column in LogsDataGrid.Columns)
            {
                string id = ColumnIds.For(column);

                if (!string.IsNullOrEmpty(id) && hiddenSet.Contains(id))
                {
                    column.Visibility = Visibility.Collapsed;
                }
            }
        }

        /// <summary>
        /// Handles context menu opening to sync checkbox state with actual column visibility.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event data that contains information about the event.</param>
        private void ColumnHeaderContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is ContextMenu contextMenu)
            {
                foreach (var item in contextMenu.Items)
                {
                    if (item is MenuItem menuItem && menuItem.Tag is DataGridColumn column)
                    {
                        menuItem.IsChecked = column.Visibility == Visibility.Visible;
                    }
                }
            }
        }

        /// <summary>
        /// Handles menu item click to toggle column visibility and persist the change.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event data that contains information about the event.</param>
        private void ToggleColumnVisibility_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.Tag is DataGridColumn column)
            {
                column.Visibility = menuItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;

                SaveColumnVisibilities();
            }
        }

        /// <summary>
        /// Serializes collapsed column identifiers to a comma-separated string and saves them.
        /// </summary>
        private void SaveColumnVisibilities()
        {
            var hiddenColumns = LogsDataGrid.Columns
                .Where(c => c.Visibility == Visibility.Collapsed)
                .Select(c => ColumnIds.For(c))
                .Where(id => !string.IsNullOrEmpty(id));

            string csv = string.Join(",", hiddenColumns);

            if (Application.Current is App app)
            {
                app.SaveLogsHiddenColumns(csv);
            }
        }

        /// <summary>
        /// Handles the <see cref="FrameworkElement.DataContextChanged"/> event.
        /// Unsubscribes from the old <see cref="LogsViewModel"/> events and
        /// subscribes to the new one to ensure the view responds to
        /// <see cref="LogsViewModel.ScrollLogsToTopRequested"/>.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event data that contains old and new <see cref="FrameworkElement.DataContext"/> values.</param>
        private void LogsView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is LogsViewModel oldVm)
            {
                oldVm.ScrollLogsToTopRequested -= OnScrollLogsToTopRequested;
            }

            if (e.NewValue is LogsViewModel newVm)
            {
                newVm.ScrollLogsToTopRequested += OnScrollLogsToTopRequested;
            }
        }

        /// <summary>
        /// Scrolls the <see cref="LogsDataGrid"/> to the first item.
        /// Called when <see cref="LogsViewModel.ScrollLogsToTopRequested"/> is raised.
        /// </summary>
        private void OnScrollLogsToTopRequested()
        {
            if (LogsDataGrid.Items.Count == 0)
                return;

            // Realize the rows first: ScrollIntoView cannot reach an item the
            // virtualizing panel has not generated yet.
            LogsDataGrid.UpdateLayout();

            LogsDataGrid.ScrollIntoView(LogsDataGrid.Items[0]);
        }

        /// <summary>
        /// Handles the <see cref="UIElement.KeyDown"/> event on a <see cref="DataGrid"/>.
        /// Clears all selected rows when the user presses <see cref="Key.Escape"/> and at least one item is selected,
        /// marking the event as handled.
        /// </summary>
        /// <param name="sender">The source of the event, expected to be a <see cref="DataGrid"/>.</param>
        /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the key event data.</param>
        private void DataGrid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && sender is DataGrid grid && grid.SelectedItems.Count > 0)
            {
                grid.UnselectAll();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from the log filter controls (search button, date pickers, and level dropdown)
        /// when the user clicks outside them, and from the filter row itself, which takes the focus when the search button
        /// is disabled, when the user clicks outside the row, unless a dropdown or calendar popup is currently open.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source == null)
            {
                return;
            }

            // Don't clear focus when clicking inside a DatePicker calendar popup or ComboBox dropdown popup
            if (LevelComboBox.IsDropDownOpen ||
                FromDatePicker.IsDropDownOpen ||
                ToDatePicker.IsDropDownOpen)
            {
                return;
            }

            ClearFocusOnClickOutside(source, LogsSearchButton);
            ClearFocusOnClickOutside(source, FromDatePicker);
            ClearFocusOnClickOutside(source, ToDatePicker);
            ClearFocusOnClickOutside(source, LevelComboBox);

            if (LogsSearchRow.IsKeyboardFocused && !Helper.IsDescendantOf(source, LogsSearchRow))
            {
                ClearControlFocus();
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from the log filter controls, or from the filter row itself, when the user presses <see cref="Key.Escape"/>,
        /// allowing any open dropdown or calendar popup to close on the first press.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the pressed key and handled state.</param>
        private void LogsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
            {
                return;
            }

            // Let open dropdowns/calendars close on the first Escape press
            if (LevelComboBox.IsDropDownOpen ||
                FromDatePicker.IsDropDownOpen ||
                ToDatePicker.IsDropDownOpen)
            {
                return;
            }

            if (LogsSearchButton.IsKeyboardFocused ||
                LogsSearchRow.IsKeyboardFocused ||
                FromDatePicker.IsKeyboardFocusWithin ||
                ToDatePicker.IsKeyboardFocusWithin ||
                LevelComboBox.IsKeyboardFocusWithin)
            {
                ClearControlFocus();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from <paramref name="target"/> if it has keyboard focus
        /// and <paramref name="source"/> is outside it.
        /// </summary>
        /// <param name="source">The clicked element.</param>
        /// <param name="target">The control whose focus should be cleared.</param>
        private void ClearFocusOnClickOutside(DependencyObject source, UIElement target)
        {
            if (target.IsKeyboardFocusWithin && !Helper.IsDescendantOf(source, target))
            {
                ClearControlFocus();
            }
        }

        /// <summary>
        /// Clears keyboard focus and clears logical focus from the hosting window, if available.
        /// </summary>
        private void ClearControlFocus()
        {
            Keyboard.ClearFocus();
            var window = Window.GetWindow(this);
            if (window != null)
            {
                FocusManager.SetFocusedElement(window, null);
            }
        }
    }
}
