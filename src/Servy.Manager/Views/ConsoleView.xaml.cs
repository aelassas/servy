using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Manager.Models;
using Servy.Manager.ViewModels;
using Servy.UI.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Servy.Manager.Views
{
    /// <summary>
    /// Interaction logic for ConsoleView.xaml.
    /// Provides the UI for live-monitoring stdout/stderr and searching available services.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class ConsoleView : ServiceSearchUserControl
    {
        /// <summary>
        /// Gets the distinct name of the view used to build explicit contextual log messages.
        /// </summary>
        protected override string ViewName => nameof(ConsoleView);

        /// <summary>
        /// Flag to track if the console history is being loaded for the first time.
        /// </summary>
        private bool _isFirstLoad = true;

        /// <summary>Defines the tolerance below which a vertical scroll change is treated as zero.</summary>
        private const double ScrollTolerance = 0.001;

        /// <summary>Defines the distance from the bottom, in log lines, that still counts as being at the bottom and resumes tailing.</summary>
        private const double ResumeAtBottomThresholdLines = 0.5;

        /// <summary>Defines how many times a scroll to the end is laid out before it is accepted, even short of the bottom.</summary>
        private const int MaxScrollToEndPasses = 4;

        /// <summary>Defines the distance from the bottom, in log lines, where auto-scrolling remains active.</summary>
        private const double AutoFollowBandLines = 50;

        /// <summary>
        /// The <see cref="ScrollViewer"/> that raised the last scroll event of the log list,
        /// or <see langword="null"/> before the first one.
        /// </summary>
        private ScrollViewer _logScrollViewer;

        /// <summary>
        /// The vertical offset the log list was last scrolled to, kept so it can be restored on a replacement <see cref="ScrollViewer"/>.
        /// </summary>
        private double _logScrollOffset;

        /// <summary>
        /// Set while <see cref="RestoreScrollOffset"/> or <see cref="OnPausedStateRestored"/> scrolls or selects,
        /// so that does not change the paused state.
        /// </summary>
        private bool _isRestoringScrollOffset;

        /// <summary>
        /// Counts the restored paused states, so a scroll that was queued for the previous service is dropped.
        /// </summary>
        private int _restoreCount;

        /// <summary>
        /// Moves the rendered log lines down so the last one touches the bottom of the log list, set by <see cref="AlignLastLineToBottom"/>.
        /// </summary>
        private readonly TranslateTransform _lastLineAlignment = new TranslateTransform();

        /// <summary>
        /// Set while <see cref="ScrollToEnd"/> scrolls, so a pass that stops short of the bottom does not pause the console.
        /// </summary>
        private bool _isScrollingToEnd;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleView"/> class.
        /// Sets up the data context change listener to wire up ViewModel events and manages selection changes.
        /// </summary>
        public ConsoleView()
        {
            InitializeComponent();

            DataContextChanged += ConsoleView_DataContextChanged;

            // Not ScrollChanged: at the maximum number of lines, new lines can leave the offset, extent and viewport unchanged.
            LogList.LayoutUpdated += (_, __) => AlignLastLineToBottom();

            LogList.SelectionChanged += (_, __) =>
            {
                if (!_isRestoringScrollOffset && DataContext is ConsoleViewModel vm)
                {
                    if (LogList.SelectedItems.Count > 0)
                    {
                        vm.SetPaused(true);
                    }
                    else
                    {
                        var sv = Helper.GetVisualChild<ScrollViewer>(LogList);
                        bool isAtBottom = sv != null && IsAtBottom(sv);
                        if (isAtBottom)
                        {
                            vm.SetPaused(false);
                        }
                    }
                }
            };
        }

        /// <summary>
        /// Clears keyboard and logical focus from the console filter box, from the Copy PID button of the PID badge, and
        /// from the search button of the service list, when the user clicks outside them.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source)
            {
                ClearFocusOnClickOutside(source, ConsoleFilterTextBox);
                ClearFocusOnClickOutside(source, PidBadge);
                ServiceList.ClearSearchButtonFocusOnClickOutside(source);
            }
        }

        /// <summary>
        /// Handles changes to the <see cref="FrameworkElement.DataContext"/>, detaching event handlers
        /// from the previous <see cref="ConsoleViewModel"/> and attaching them to the new instance.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event arguments containing <see cref="DependencyPropertyChangedEventArgs.OldValue"/>
        /// and <see cref="DependencyPropertyChangedEventArgs.NewValue"/> used for clean event unsubscription and resubscription.</param>
        private void ConsoleView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is ConsoleViewModel oldVm)
            {
                oldVm.PropertyChanged -= OnVmPropertyChanged;
                oldVm.RequestScroll -= OnRequestScroll;
                oldVm.PausedStateSaving -= OnPausedStateSaving;
                oldVm.PausedStateRestored -= OnPausedStateRestored;
            }

            if (e.NewValue is ConsoleViewModel newVm)
            {
                newVm.RequestScroll += OnRequestScroll;
                newVm.PausedStateSaving += OnPausedStateSaving;
                newVm.PausedStateRestored += OnPausedStateRestored;
                newVm.PropertyChanged += OnVmPropertyChanged;
            }
        }

        /// <summary>
        /// Reacts to the view model leaving the paused state: clears the list selection and
        /// snaps the log list to the bottom once the reloaded history has been rendered.
        /// </summary>
        /// <param name="sender">The source of the property change event, expected to be a <see cref="ConsoleViewModel"/> instance.</param>
        /// <param name="e">A <see cref="PropertyChangedEventArgs"/> containing event data such as the property name.</param>
        private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e?.PropertyName == nameof(ConsoleViewModel.IsPaused) && sender is ConsoleViewModel vm && !vm.IsPaused)
            {
                LogList.SelectedItems.Clear();

                // Snap to the bottom. The history SwitchServiceAsync reloads on resume arrives later, and the
                // view model requests its own scroll to the end once those lines are added.
                // Queued at Render priority rather than run inline, so the ListBox renders before the scroll.
                int restoreCount = _restoreCount;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (restoreCount != _restoreCount) return;
                    OnRequestScroll(true);
                }), DispatcherPriority.Render);
            }
        }

        /// <summary>
        /// Monitors user-initiated scrolling within the log list.
        /// Pauses the console if the user scrolls up or has an active selection.
        /// Automatically resumes tailing only if the user scrolls to the bottom with no items selected.
        /// An event that also reports a changed number of log lines neither pauses nor resumes: it comes from
        /// new or filtered lines, and the automatic scroll to the end can still be a few lines short then.
        /// The same goes for a scroll to the end that has not reached the bottom yet.
        /// When a theme change rebuilt the list template, the replacement <see cref="ScrollViewer"/> starts at the top:
        /// it is scrolled back to the bottom, or to the last known offset while the console is paused.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data; its original source is the <see cref="ScrollViewer"/> that scrolled.</param>
        private void LogList_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            var sv = e.OriginalSource as ScrollViewer;
            if (sv == null) return;

            // The first ScrollViewer is only recorded: nothing has been scrolled yet.
            bool isReplacement = _logScrollViewer != null && !ReferenceEquals(_logScrollViewer, sv);
            _logScrollViewer = sv;
            AlignLastLineToBottom();

            if (isReplacement && DataContext is ConsoleViewModel currentVm)
            {
                if (currentVm.IsPaused)
                    RestoreScrollOffset();
                else
                    OnRequestScroll(true);
                return;
            }

            if (Math.Abs(e.VerticalChange) < ScrollTolerance)
                return;

            _logScrollOffset = sv.VerticalOffset;

            if (_isRestoringScrollOffset)
                return;

            // The list scrolls by line, so the extent is the number of log lines.
            if (Math.Abs(e.ExtentHeightChange) >= ScrollTolerance)
                return;

            if (DataContext is ConsoleViewModel vm)
            {
                bool isAtBottom = IsAtBottom(sv);

                // Pausing here would make the next pass resume, and a resume reloads the whole history.
                if (_isScrollingToEnd && !isAtBottom)
                    return;

                // UI/UX Logic: Resume only if at the bottom AND nothing is selected.
                // Otherwise, stay in "Paused" mode to protect the user's focus.
                // SetPaused is a no-op when the state already matches.
                vm.SetPaused(!(isAtBottom && LogList.SelectedItems.Count == 0));
            }
        }

        /// <summary>
        /// Scrolls a replacement <see cref="ScrollViewer"/> back to the last known offset without changing the paused state.
        /// </summary>
        private void RestoreScrollOffset()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _isRestoringScrollOffset = true;
                try
                {
                    // UpdateLayout raises the resulting ScrollChanged event here, while the flag is still set.
                    _logScrollViewer?.ScrollToVerticalOffset(_logScrollOffset);
                    _logScrollViewer?.UpdateLayout();
                }
                finally
                {
                    _isRestoringScrollOffset = false;
                }
            }), DispatcherPriority.DataBind);
        }

        /// <summary>
        /// Adds the first line in view and the selected lines to the state of a paused console that is being left.
        /// </summary>
        /// <param name="state">The state to complete.</param>
        private void OnPausedStateSaving(ConsolePausedState state)
        {
            // The list scrolls by line, so the offset is the index of the first line in view.
            int top = (int)(_logScrollViewer?.VerticalOffset ?? 0);
            state.TopLine = top < LogList.Items.Count ? LogList.Items[top] as LogLine : null;
            state.SelectedLines = LogList.SelectedItems.OfType<LogLine>().ToList();
        }

        /// <summary>
        /// Selects the lines of a restored state and scrolls to its first line in view, without changing the paused state.
        /// The filter can have changed in the meantime: hidden lines are not selected, and when the first line is hidden,
        /// the next visible one takes its place.
        /// </summary>
        /// <param name="state">The restored state, whose lines are in the log list again.</param>
        private void OnPausedStateRestored(ConsolePausedState state)
        {
            _restoreCount++;
            _isRestoringScrollOffset = true;
            try
            {
                var visible = new HashSet<LogLine>(LogList.Items.OfType<LogLine>());
                var selected = state.SelectedLines.Where(visible.Contains).ToList();

                LogList.SelectedItems.Clear();
                if (selected.Count > 0 && selected.Count == visible.Count)
                {
                    // Adding lines one by one looks each of them up in the list, which is slow after Ctrl+A.
                    LogList.SelectAll();
                }
                else
                {
                    selected.ForEach(line => LogList.SelectedItems.Add(line));
                }

                var above = new HashSet<LogLine>(state.Lines.TakeWhile(line => !ReferenceEquals(line, state.TopLine)));
                int top = LogList.Items.OfType<LogLine>().TakeWhile(above.Contains).Count();

                // The panel remembers the offsets it tried during a scroll until its dispatcher work is done. Emptying the list for
                // the switch leaves such a scroll behind, and a new scroll to one of those offsets then ends at the bottom.
                // A new panel remembers nothing.
                LogList.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));

                // UpdateLayout raises the resulting ScrollChanged events here, while the flag is still set.
                _logScrollViewer?.ScrollToVerticalOffset(top);
                LogList.UpdateLayout();
            }
            finally
            {
                _isRestoringScrollOffset = false;
            }
        }

        /// <summary>
        /// Handles requests from the ViewModel to adjust the scroll position of the log list.
        /// </summary>
        /// <param name="scrollToEnd">If true, forces a scroll to the bottom regardless of current position.</param>
        private void OnRequestScroll(bool scrollToEnd = false)
        {
            int restoreCount = _restoreCount;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (restoreCount != _restoreCount) return;

                var sv = Helper.GetVisualChild<ScrollViewer>(LogList);
                if (sv == null) return;

                if (_isFirstLoad || scrollToEnd)
                {
                    ScrollToEnd();
                    _isFirstLoad = false;
                }
                else if (DataContext is ConsoleViewModel vm && sv.VerticalOffset >= (sv.ScrollableHeight - AutoFollowBandLines) && !vm.IsPaused)
                {
                    // Only auto-scroll if the user hasn't paused (by selecting or scrolling up)
                    ScrollToEnd();
                }
            }), DispatcherPriority.DataBind);
        }

        /// <summary>
        /// Checks whether a scroll viewer of the log list is scrolled to the bottom.
        /// </summary>
        /// <param name="sv">The scroll viewer.</param>
        /// <returns><see langword="true"/> when it is within <see cref="ResumeAtBottomThresholdLines"/> of the bottom.</returns>
        private static bool IsAtBottom(ScrollViewer sv)
        {
            return sv.VerticalOffset >= (sv.ScrollableHeight - ResumeAtBottomThresholdLines);
        }

        /// <summary>
        /// Scrolls the log list to the bottom.
        /// </summary>
        /// <remarks>
        /// <see cref="ListBox.ScrollIntoView(object)"/> is not used: it queues a request that is based on the layout before
        /// the new lines and can move the list off the bottom after the scroll to the end. With wrapped lines one scroll
        /// can stop a few lines short, because the number of lines on the last page is only known once they are laid out,
        /// so it is repeated on the updated layout until the list is at the bottom.
        /// </remarks>
        private void ScrollToEnd()
        {
            var sv = Helper.GetVisualChild<ScrollViewer>(LogList);
            if (sv == null || LogList.Items.Count == 0) return;

            _isScrollingToEnd = true;
            try
            {
                for (int pass = 0; pass < MaxScrollToEndPasses; pass++)
                {
                    // UpdateLayout raises the resulting ScrollChanged event here, while the flag is still set.
                    sv.ScrollToEnd();
                    sv.UpdateLayout();
                    if (IsAtBottom(sv)) break;
                }
            }
            finally
            {
                _isScrollingToEnd = false;
            }
        }

        /// <summary>
        /// Moves the rendered log lines down so no blank space is left below the last one (issue #8615).
        /// </summary>
        /// <remarks>
        /// The list scrolls by whole lines, so the lines of the last page rarely fill it exactly. The rest depends on how
        /// those lines wrap and would be left blank below them. The move is a render transform: it changes neither the
        /// layout nor the scroll offset. Lines that all fit in the list, and a list that is scrolled up, are not moved.
        /// </remarks>
        private void AlignLastLineToBottom()
        {
            double gap = 0;
            var sv = _logScrollViewer;

            if (sv != null && sv.ScrollableHeight > 0
                && LogList.ItemContainerGenerator.ContainerFromIndex(LogList.Items.Count - 1) is ListBoxItem lastLine
                && VisualTreeHelper.GetParent(lastLine) is FrameworkElement panel
                && VisualTreeHelper.GetParent(panel) is ItemsPresenter presenter)
            {
                if (!ReferenceEquals(presenter.RenderTransform, _lastLineAlignment))
                    presenter.RenderTransform = _lastLineAlignment;

                // Never negative: a last line taller than the list keeps showing its start.
                gap = Math.Max(0, panel.ActualHeight - lastLine.TranslatePoint(new Point(0, lastLine.ActualHeight), panel).Y);
            }

            if (Math.Abs(_lastLineAlignment.Y - gap) >= ScrollTolerance)
                _lastLineAlignment.Y = gap;
        }

        /// <summary>
        /// Performs the asynchronous copy operation of currently selected log lines in the ListBox to the system clipboard.
        /// Retries on transient clipboard COM locks and notifies the user upon failure after exhausted retries.
        /// </summary>
        /// <returns>A <see cref="Task"/> representing the asynchronous copy operation.</returns>
        private async Task CopySelectedLinesAsync()
        {
            var selected = LogList.SelectedItems
                                  .OfType<LogLine>()
                                  .Select(l => l.Text)
                                  .ToList();

            if (!selected.Any())
                return;

            var text = string.Join(Environment.NewLine, selected);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            // Since this async execution targets the UI thread context, no dispatcher is passed:
            // the shared helper then writes directly, on the STA context this handler already runs on.
            if (await ClipboardHelper.TrySetTextAsync(text))
            {
                return;
            }

            Logger.Warn($"Failed to copy {selected.Count} log line(s) to clipboard after {AppConfig.ClipboardComMaxRetries} attempts.");

            if (DataContext is ConsoleViewModel vm)
            {
                await vm.ShowClipboardErrorAsync();
            }
        }

        /// <summary>
        /// Copies the currently selected log lines in the ListBox to the system clipboard.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private async void CopyMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await CopySelectedLinesAsync();
        }

        /// <summary>
        /// Handles keyboard shortcuts for the log list: Esc clears the selection and Ctrl+C copies the selected lines.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private async void LogList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 1. Handle ESC to clear selection
            if (e.Key == Key.Escape)
            {
                LogList.SelectedItems.Clear();
                e.Handled = true;
            }
            // 2. Handle Ctrl+C to copy the selected lines
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                await CopySelectedLinesAsync();
            }
        }
    }
}
