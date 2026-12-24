using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Manager.Models;
using Servy.Manager.ViewModels;
using Servy.UI.Helpers;
using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        /// Set while <see cref="RestoreScrollOffset"/> scrolls, so that scroll does not change the paused state.
        /// </summary>
        private bool _isRestoringScrollOffset;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleView"/> class.
        /// Sets up the data context change listener to wire up ViewModel events and manages selection changes.
        /// </summary>
        public ConsoleView()
        {
            InitializeComponent();

            DataContextChanged += ConsoleView_DataContextChanged;

            LogList.SelectionChanged += (_, __) =>
            {
                if (DataContext is ConsoleViewModel vm)
                {
                    if (LogList.SelectedItems.Count > 0)
                    {
                        vm.SetPaused(true);
                    }
                    else
                    {
                        var sv = Helper.GetVisualChild<ScrollViewer>(LogList);
                        bool isAtBottom = sv != null && sv.VerticalOffset >= (sv.ScrollableHeight - ResumeAtBottomThresholdLines);
                        if (isAtBottom)
                        {
                            vm.SetPaused(false);
                        }
                    }
                }
            };
        }

        /// <summary>
        /// Clears keyboard and logical focus from the console filter box when the user clicks outside it.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source &&
                !Helper.IsSelfOrDescendantOf(source, ConsoleFilterTextBox))
            {
                if (ConsoleFilterTextBox.IsKeyboardFocusWithin)
                {
                    Keyboard.ClearFocus();
                }

                // Keyboard.ClearFocus leaves the box as the focused element of its focus scope, and WPF gives the
                // keyboard focus back to that element when the window is activated again (issue #8613).
                if (ConsoleFilterTextBox.IsFocused)
                {
                    FocusManager.SetFocusedElement(FocusManager.GetFocusScope(ConsoleFilterTextBox), null);
                }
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
            }

            if (e.NewValue is ConsoleViewModel newVm)
            {
                newVm.RequestScroll += OnRequestScroll;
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
                Dispatcher.BeginInvoke(new Action(() =>
                {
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
                bool isAtBottom = sv.VerticalOffset >= (sv.ScrollableHeight - ResumeAtBottomThresholdLines);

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
        /// Handles requests from the ViewModel to adjust the scroll position of the log list.
        /// </summary>
        /// <param name="scrollToEnd">If true, forces a scroll to the bottom regardless of current position.</param>
        private void OnRequestScroll(bool scrollToEnd = false)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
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
        /// Scrolls the log list to the last item and snaps the scroll viewer to the bottom.
        /// </summary>
        private void ScrollToEnd()
        {
            if (LogList.Items.Count > 0)
            {
                LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
                var sv = Helper.GetVisualChild<ScrollViewer>(LogList);
                sv?.ScrollToEnd();
            }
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
