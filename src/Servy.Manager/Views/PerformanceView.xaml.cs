using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Input;

namespace Servy.Manager.Views
{
    /// <summary>
    /// Interaction logic for PerformanceView.xaml.
    /// Provides the UI for monitoring service performance metrics and searching available services.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class PerformanceView : ServiceSearchUserControl
    {
        /// <summary>
        /// Gets the distinct name of the view used to build explicit contextual log messages.
        /// </summary>
        protected override string ViewName => nameof(PerformanceView);

        /// <summary>
        /// Initializes a new instance of the <see cref="PerformanceView"/> class.
        /// </summary>
        public PerformanceView()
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
    }
}
