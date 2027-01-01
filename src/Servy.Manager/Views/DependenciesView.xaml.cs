using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Servy.Manager.Views
{
    /// <summary>
    /// Interaction logic for DependenciesView.xaml.
    /// Provides the UI for viewing a service's dependency tree and searching available services.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class DependenciesView : ServiceSearchUserControl
    {
        /// <summary>
        /// Reads whether Windows High Contrast is on. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over <see cref="SystemParameters.HighContrast"/>: the production value returns that property unchanged.
        /// </remarks>
        private static Func<bool> _highContrastReader = () => SystemParameters.HighContrast;

        /// <summary>
        /// Gets the distinct name of the view used to build explicit contextual log messages.
        /// </summary>
        protected override string ViewName => nameof(DependenciesView);

        /// <summary>
        /// Initializes a new instance of the <see cref="DependenciesView"/> class.
        /// </summary>
        public DependenciesView()
        {
            InitializeComponent();
            Loaded += DependenciesView_Loaded;
            Unloaded += DependenciesView_Unloaded;
        }

        /// <summary>
        /// Clears keyboard and logical focus from the Copy PID button of the PID badge, and from the search button of the
        /// service list, when the user clicks outside them.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source)
            {
                ClearFocusOnClickOutside(source, PidBadge);
                ServiceList.ClearSearchButtonFocusOnClickOutside(source);
            }
        }

        /// <summary>
        /// Applies the status colors for the current contrast mode and starts following its changes.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void DependenciesView_Loaded(object sender, RoutedEventArgs e)
        {
            // WPF can raise Loaded twice without an Unloaded in between, so never subscribe twice.
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
            ApplyStatusBrushes();
        }

        /// <summary>
        /// Stops following the contrast mode, so the static event does not keep an unloaded view alive.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void DependenciesView_Unloaded(object sender, RoutedEventArgs e)
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        }

        /// <summary>
        /// Applies the status colors again when Windows High Contrast is switched on or off.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data, holding the name of the changed system parameter.</param>
        private void OnSystemParametersChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                ApplyStatusBrushes();
            }
        }

        /// <summary>
        /// Overrides the status brushes of the view inside the dependency tree panel while Windows High Contrast is on, and
        /// removes the override otherwise.
        /// </summary>
        private void ApplyStatusBrushes()
        {
            DependencyTreePanel.Resources = _highContrastReader() ? CreateHighContrastStatusBrushes() : new ResourceDictionary();
        }

        /// <summary>
        /// Creates the status brushes for Windows High Contrast. The tree panel stays white in every contrast theme, so one
        /// set of dark colors serves all of them.
        /// </summary>
        /// <returns>The brushes of a running, stopped, cyclic and unavailable dependency, under the keys of the view.</returns>
        /// <remarks>
        /// Every color keeps a contrast ratio of at least 4.5:1 on white. Running and stopped share one glyph, so they also
        /// differ in brightness, not only in hue.
        /// </remarks>
        private static ResourceDictionary CreateHighContrastStatusBrushes()
        {
            return new ResourceDictionary
            {
                ["DependencyRunningBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x57, 0x2B)),
                ["DependencyStoppedBrush"] = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)),
                ["DependencyCycleBrush"] = new SolidColorBrush(Color.FromRgb(0x5F, 0x4A, 0x00)),
                ["DependencyUnavailableBrush"] = new SolidColorBrush(Color.FromRgb(0x8F, 0x3A, 0x00)),
            };
        }

        /// <summary>
        /// Clears the current selection in the dependency tree view when the user presses the Escape key,
        /// restoring the node's status-specific icon and text colors.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the pressed key and handled state.</param>
        private void DependencyTreeView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || DependencyTreeView.SelectedItem == null)
            {
                return;
            }

            if (Keyboard.FocusedElement is TreeViewItem item && item.IsSelected)
            {
                item.IsSelected = false;
                e.Handled = true;
            }
        }
    }
}
