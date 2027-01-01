using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
        /// Gets the distinct name of the view used to build explicit contextual log messages.
        /// </summary>
        protected override string ViewName => nameof(DependenciesView);

        /// <summary>
        /// Initializes a new instance of the <see cref="DependenciesView"/> class.
        /// </summary>
        public DependenciesView()
        {
            InitializeComponent();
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
