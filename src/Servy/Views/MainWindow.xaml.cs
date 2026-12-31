using Servy.Config;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Helpers;
using Servy.UI.Helpers;
using Servy.ViewModels;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Servy.Views
{
    /// <summary>
    /// Interaction logic for <see cref="MainWindow"/>.
    /// Represents the main window of the Servy application.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class MainWindow : Window
    {
        /// <summary>
        /// The primary view model acting as the <see cref="FrameworkElement.DataContext"/> for this window.
        /// </summary>
        private readonly MainViewModel _mainViewModel;

        /// <summary>
        /// The service responsible for terminating child processes when the window closes.
        /// </summary>
        private readonly IProcessKiller _processKiller;

        /// <summary>
        /// The application configuration that holds the persisted window height.
        /// </summary>
        private readonly IAppConfiguration _appConfig;

        /// <summary>
        /// The height the window is declared with, the startup default when no height is persisted and the height the
        /// "Reset window layout" menu item restores.
        /// </summary>
        private readonly double _defaultHeight;

        /// <summary>
        /// The height the "Reset window layout" menu item last gave the window, or <see langword="null"/> when it was not used or
        /// the user has resized the window since. While it is set and the window keeps that height, closing it does not persist
        /// it, so the default height applies at the next start.
        /// </summary>
        private double? _resetHeight;

        /// <summary>
        /// The height the window code itself last gave the window, at startup, after a DPI change, or from the "Reset window layout"
        /// menu item, or <see langword="null"/> once the user has resized the window. The size change that height causes does not
        /// schedule a save.
        /// </summary>
        private double? _programmaticHeight;

        /// <summary>
        /// The <c>WM_GETMINMAXINFO</c> hook that fits the maximized window to the work area of its monitor, or
        /// <see langword="null"/> before <see cref="OnSourceInitialized(EventArgs)"/> and after <see cref="OnClosed(EventArgs)"/>.
        /// </summary>
        private MaximizedWindowHook? _maximizedWindowHook;

        /// <summary>
        /// The debounce timer that persists the window height <see cref="WindowHeightFitter.ResizeSaveDebounceMilliseconds"/> after
        /// the last height change caused by the user, so the height survives an abrupt end of the process.
        /// </summary>
        private readonly DispatcherTimer _saveHeightTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(WindowHeightFitter.ResizeSaveDebounceMilliseconds),
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="MainWindow"/> class using constructor injection.
        /// </summary>
        /// <param name="mainViewModel">The primary <see cref="FrameworkElement.DataContext"/> for the application.</param>
        /// <param name="processKiller">The service responsible for terminating child processes.</param>
        /// <param name="appConfig">The application configuration that holds the persisted window height.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="mainViewModel"/>, <paramref name="processKiller"/> or <paramref name="appConfig"/> is <see langword="null"/>.
        /// </exception>
        public MainWindow(MainViewModel mainViewModel, IProcessKiller processKiller, IAppConfiguration appConfig)
        {
            InitializeComponent();

            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _defaultHeight = Height;

            // Start with the height of the previous session when one is persisted
            AdjustWindowDimensionsForMonitor(
                GetStartupPreferredHeight(SystemParameters.PrimaryScreenHeight),
                SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Height,
                clampTop: true);
            _programmaticHeight = Height;
            _saveHeightTimer.Tick += SaveHeightTimer_Tick;

            _mainViewModel = mainViewModel ?? throw new ArgumentNullException(nameof(mainViewModel));
            _processKiller = processKiller ?? throw new ArgumentNullException(nameof(processKiller));
            DataContext = _mainViewModel;
        }

        /// <summary>
        /// Raises the <see cref="Window.SourceInitialized"/> event, adjusts window height constraints
        /// to fit the usable work area of the monitor hosting the window, and attaches a <see cref="MaximizedWindowHook"/>
        /// so the maximized window also fits that work area.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> object that contains the event data.</param>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var (monitorHeight, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            AdjustWindowDimensionsForMonitor(
                GetStartupPreferredHeight(monitorHeight),
                workAreaTop,
                workAreaHeight,
                clampTop: true);

            // Fit the maximized window to the work area of its monitor, so the bottom action buttons stay above the taskbar
            _maximizedWindowHook = MaximizedWindowHook.Attach(this);
        }

        /// <summary>
        /// Returns the height the window would like to have when it opens on a monitor.
        /// </summary>
        /// <param name="monitorHeight">The total vertical height of the monitor in WPF DIPs.</param>
        /// <returns>
        /// The persisted <see cref="IAppConfiguration.MainWindowHeight"/> when it is valid; otherwise the default from
        /// <see cref="WindowHeightFitter.GetPreferredHeight(double, double)"/> for the declared height, so the second startup
        /// pass does not start from the height the first pass fitted to the primary monitor.
        /// </returns>
        private double GetStartupPreferredHeight(double monitorHeight)
            => WindowHeightFitter.GetStartupPreferredHeight(_appConfig.MainWindowHeight, monitorHeight, _defaultHeight);

        /// <summary>
        /// Handles the <see cref="System.Windows.Controls.MenuItem.Click"/> event of the "Reset window layout" menu item.
        /// Forgets the persisted height, restores the normal window state, gives the window the default height for the
        /// monitor now hosting it, and centers it vertically inside that monitor's work area.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event arguments containing event data.</param>
        private void ResetWindowLayout_Click(object sender, RoutedEventArgs e)
        {
            // A save queued by an earlier resize must not overwrite the cleared height
            _saveHeightTimer.Stop();

            if (Application.Current is App app)
            {
                app.SaveMainWindowHeight(string.Empty);
            }

            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            var (monitorHeight, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            if (workAreaHeight <= 0)
            {
                return;
            }

            var layout = WindowHeightFitter.GetResetLayout(monitorHeight, _defaultHeight, workAreaTop, workAreaHeight);

            MinHeight = layout.MinHeight;
            Height = layout.Height;
            Top = layout.Top;

            _resetHeight = Height;
            _programmaticHeight = Height;
        }

        /// <summary>
        /// Raises the <see cref="FrameworkElement.SizeChanged"/> event and, when the user changed the height of the window,
        /// restarts the debounce timer that persists it.
        /// </summary>
        /// <param name="sizeInfo">Details of the old and new size.</param>
        /// <remarks>
        /// The decision is <see cref="WindowHeightFitter.ApplyHeightChange(double, bool, double?, double?)"/>: nothing is scheduled
        /// for a minimized or maximized window, for the height the window code itself gave the window, or for the height the
        /// "Reset window layout" menu item gave it. The first height change the user makes retires both height markers, so a
        /// later return to the reset height is saved too.
        /// </remarks>
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);

            if (!sizeInfo.HeightChanged)
            {
                return;
            }

            bool scheduleSave;
            (scheduleSave, _programmaticHeight, _resetHeight) = WindowHeightFitter.ApplyHeightChange(
                Height, WindowState == WindowState.Normal, _programmaticHeight, _resetHeight);
            if (!scheduleSave)
            {
                return;
            }

            _saveHeightTimer.Stop();
            _saveHeightTimer.Start();
        }

        /// <summary>
        /// Handles the <see cref="DispatcherTimer.Tick"/> event of the debounce timer and persists the window height once
        /// the user has stopped resizing the window.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Event arguments containing event data.</param>
        private void SaveHeightTimer_Tick(object? sender, EventArgs e)
        {
            _saveHeightTimer.Stop();
            SaveWindowHeight();
        }

        /// <summary>
        /// Persists the height of the window, its normal height when it is minimized or maximized, as
        /// <see cref="IAppConfiguration.MainWindowHeight"/>.
        /// </summary>
        /// <remarks>
        /// Nothing is persisted when the height is not a finite positive number, or when the window still has the height
        /// the "Reset window layout" menu item gave it. Failures are logged and never thrown, so they cannot prevent the
        /// window from closing.
        /// </remarks>
        private void SaveWindowHeight()
        {
            try
            {
                var isNormalState = WindowState == WindowState.Normal;
                if (WindowHeightFitter.IsResetHeight(Height, RestoreBounds.Height, isNormalState, _resetHeight))
                {
                    return;
                }

                var height = WindowHeightFitter.FormatHeightToSave(Height, RestoreBounds.Height, isNormalState);
                if (height != null && Application.Current is App app)
                {
                    app.SaveMainWindowHeight(height);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save the window height: {ex.Message}");
            }
        }

        /// <summary>
        /// Called when the DPI of the monitor hosting the window changes, for example when the window is dragged
        /// to a monitor with a different display scaling, and schedules a re-fit of the window height.
        /// </summary>
        /// <remarks>
        /// Under per-monitor DPI awareness WPF keeps the window size in DIPs across a DPI change, so a window that fit
        /// the previous monitor can extend past the work area of a monitor with a higher scaling and hide the bottom
        /// action buttons. The re-fit runs after WPF has applied the new window bounds, and it only shrinks the window:
        /// a height the user chose is kept whenever it still fits.
        /// </remarks>
        /// <param name="oldDpi">The DPI scale before the change.</param>
        /// <param name="newDpi">The DPI scale after the change.</param>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefitToCurrentMonitor));
        }

        /// <summary>
        /// Shrinks <see cref="FrameworkElement.Height"/> and adjusts <see cref="FrameworkElement.MinHeight"/> so the window
        /// fits the usable work area of the monitor now hosting it, without moving the window.
        /// </summary>
        /// <remarks>
        /// <see cref="Window.Top"/> is left alone because a DPI change usually happens while the user is dragging the window.
        /// Nothing is changed unless the window is in the <see cref="WindowState.Normal"/> state.
        /// </remarks>
        private void RefitToCurrentMonitor()
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }

            var (_, workAreaTop, workAreaHeight) = GetCurrentMonitorMetrics();
            AdjustWindowDimensionsForMonitor(Height, workAreaTop, workAreaHeight, clampTop: false);
        }

        /// <summary>
        /// Adjusts <see cref="FrameworkElement.MinHeight"/>, <see cref="FrameworkElement.Height"/>, and optionally
        /// <see cref="Window.Top"/> so the window keeps its preferred height while never exceeding the monitor's usable work area.
        /// </summary>
        /// <param name="preferredHeight">
        /// The height the window would like to have in WPF DIPs: the result of <see cref="GetStartupPreferredHeight(double)"/> when
        /// the window opens, or its current <see cref="FrameworkElement.Height"/> after a DPI change.
        /// </param>
        /// <param name="workAreaTop">The top coordinate of the usable work area in WPF DIPs.</param>
        /// <param name="workAreaHeight">The usable vertical height of the work area (excluding taskbars) in WPF DIPs.</param>
        /// <param name="clampTop">
        /// <see langword="true"/> to also move <see cref="Window.Top"/> so the window lies inside the work area vertically.
        /// </param>
        private void AdjustWindowDimensionsForMonitor(double preferredHeight, double workAreaTop, double workAreaHeight, bool clampTop)
        {
            if (workAreaHeight <= 0)
            {
                return;
            }

            var targetHeight = WindowHeightFitter.FitHeight(preferredHeight, workAreaHeight);

            MinHeight = WindowHeightFitter.FitMinHeight(targetHeight);
            Height = targetHeight;
            _programmaticHeight = Height;

            if (clampTop && !double.IsNaN(Top))
            {
                Top = WindowHeightFitter.FitTop(Top, Height, workAreaTop, workAreaHeight);
            }
        }

        /// <summary>
        /// Retrieves the total monitor height, work-area top offset, and usable work-area height (in WPF DIPs)
        /// for the display monitor currently hosting this window.
        /// </summary>
        /// <returns>
        /// A tuple containing <c>MonitorHeight</c>, <c>WorkAreaTop</c>, and <c>WorkAreaHeight</c> in WPF DIPs.
        /// Falls back to <see cref="SystemParameters"/> primary display metrics if the window handle is unavailable.
        /// </returns>
        private (double MonitorHeight, double WorkAreaTop, double WorkAreaHeight) GetCurrentMonitorMetrics()
        {
            var fallback = (
                SystemParameters.PrimaryScreenHeight,
                SystemParameters.WorkArea.Top,
                SystemParameters.WorkArea.Height);

            var source = PresentationSource.FromVisual(this) as HwndSource;
            if (source?.Handle == null || source.Handle == IntPtr.Zero)
            {
                return fallback;
            }

            if (!MaximizedWindowHook.TryGetMonitorRects(source.Handle, out var monitor, out var workArea))
            {
                return fallback;
            }

            var dpiScaleY = source.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            if (dpiScaleY <= 0)
            {
                dpiScaleY = 1.0;
            }

            var monitorHeight = monitor.Height / dpiScaleY;
            var workAreaTop = workArea.Y / dpiScaleY;
            var workAreaHeight = workArea.Height / dpiScaleY;

            return (monitorHeight, workAreaTop, workAreaHeight);
        }

        /// <summary>
        /// Loads the current service configuration based on the Windows service name.
        /// </summary>
        /// <param name="serviceName">The Windows service name.</param>
        /// <returns>A task representing the asynchronous load operation.</returns>
        public Task LoadServiceConfigurationAsync(string serviceName)
            => _mainViewModel.LoadServiceConfigurationAsync(serviceName);

        /// <summary>
        /// Handles the <see cref="FrameworkElement.Loaded"/> event.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Logger.Debug($"DPI: {dpi.DpiScaleX}x{dpi.DpiScaleY} ({dpi.PixelsPerInchX}x{dpi.PixelsPerInchY}), FontSize: {FontSize}");
        }

        /// <summary>
        /// Clears keyboard and logical focus from an action button when the user clicks outside the action button panel.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootPanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source &&
                ActionButtonsPanel.IsKeyboardFocusWithin &&
                !IsDescendantOf(source, ActionButtonsPanel))
            {
                ClearActionButtonFocus();
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from an action button when the user presses Escape.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the pressed key and handled state.</param>
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && ActionButtonsPanel.IsKeyboardFocusWithin)
            {
                ClearActionButtonFocus();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from the currently focused element in the window.
        /// </summary>
        private void ClearActionButtonFocus()
        {
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, null);
        }

        /// <summary>
        /// Determines whether <paramref name="source"/> is <paramref name="ancestor"/> or a visual descendant of it.
        /// </summary>
        /// <param name="source">The element to test.</param>
        /// <param name="ancestor">The potential ancestor element.</param>
        /// <returns><see langword="true"/> if <paramref name="source"/> is inside <paramref name="ancestor"/>; otherwise <see langword="false"/>.</returns>
        private static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
        {
            for (var current = source; current != null; current = VisualTreeHelper.GetParent(current))
            {
                if (ReferenceEquals(current, ancestor))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Handles the <see cref="Window.Closed"/> event.
        /// </summary>
        /// <param name="e">An <see cref="EventArgs"/> object that contains the event data.</param>
        /// <remarks>
        /// This override ensures that when the main window is closed, all child processes
        /// spawned by the current process are terminated. This prevents orphaned processes
        /// from remaining in the system after the application exits.
        ///
        /// The method retrieves the current process ID and passes it to
        /// <see cref="IProcessKiller.KillChildren(int)"/> to terminate all descendants.
        /// Any exceptions thrown during this cleanup are caught and logged for debugging.
        /// </remarks>
        protected override void OnClosed(EventArgs e)
        {
            _maximizedWindowHook?.Dispose();
            _maximizedWindowHook = null;

            try
            {
                int currentPID;
                using (var current = Process.GetCurrentProcess())
                {
                    currentPID = current.Id;
                }
                _processKiller.KillChildren(currentPID);
            }
            catch (Exception ex)
            {
                Logger.Error("Error killing child processes.", ex);
            }

            _mainViewModel.Dispose();
            base.OnClosed(e);
        }

        /// <summary>
        /// Ensures the entire application process is terminated when the main window is closed.
        /// </summary>
        /// <param name="e">
        /// Provides data for the closing event.
        /// </param>
        /// <remarks>
        /// This explicitly calls <see cref="Application.Shutdown()"/> to guarantee
        /// that no background threads, timers, or hidden windows keep the process alive.
        /// </remarks>
        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);

            // No handler currently sets e.Cancel, so the guard is a placeholder for a future "confirm before closing" feature rather than an active check today.
            if (!e.Cancel)
            {
                // Saving now also flushes a resize whose debounced save is still pending
                _saveHeightTimer.Stop();
                SaveWindowHeight();
                Application.Current.Shutdown();
            }
        }
    }
}
