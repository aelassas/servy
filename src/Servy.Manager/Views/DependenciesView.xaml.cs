using System.Diagnostics.CodeAnalysis;
using System.Windows;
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
        /// Clears keyboard and logical focus from the Copy PID button of the PID badge when the user clicks outside the badge.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data containing the original clicked element.</param>
        private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source)
            {
                ClearFocusOnClickOutside(source, PidBadge);
            }
        }
    }
}
