using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Servy.Manager.Views.Controls
{
    /// <summary>
    /// A <see cref="Grid"/> that appears in the UI Automation tree, so the <c>AutomationProperties.Name</c>,
    /// <c>AutomationProperties.AutomationId</c> and <c>AutomationProperties.HelpText</c> set on it reach screen readers
    /// and UI automation scripts.
    /// </summary>
    /// <remarks>
    /// A plain <see cref="Panel"/> creates no automation peer, so the automation properties set on it are never
    /// exposed. This grid creates a <see cref="FrameworkElementAutomationPeer"/>, which reads them from the element.
    /// </remarks>
    public class AutomationGrid : Grid
    {
        /// <summary>
        /// Creates the automation peer that exposes this grid and its automation properties to UI Automation.
        /// </summary>
        /// <returns>A <see cref="FrameworkElementAutomationPeer"/> for this grid.</returns>
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }
    }
}
