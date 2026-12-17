using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Servy.Helpers
{
    /// <summary>
    /// Shows a message in a <see cref="TextBlock"/> that is a UI Automation live region and tells screen readers that
    /// its content changed.
    /// </summary>
    /// <remarks>
    /// Setting <c>AutomationProperties.LiveSetting</c> in XAML only marks the element as a live region; WPF announces
    /// nothing until code raises <see cref="AutomationEvents.LiveRegionChanged"/> on the element's automation peer.
    /// </remarks>
    public static class LiveRegionAnnouncer
    {
        /// <summary>
        /// Shows <paramref name="message"/> in <paramref name="target"/>, makes it visible and, when the message is not
        /// empty and the element has an automation peer, raises <see cref="AutomationEvents.LiveRegionChanged"/> on that peer.
        /// </summary>
        /// <param name="target">The live region <see cref="TextBlock"/> that shows the message.</param>
        /// <param name="message">The message to show.</param>
        public static void Show(TextBlock target, string message)
        {
            Show(target, message, (peer, automationEvent) => peer.RaiseAutomationEvent(automationEvent));
        }

        /// <summary>
        /// Shows <paramref name="message"/> in <paramref name="target"/>, makes it visible and, when the message is not
        /// empty and the element has an automation peer, passes that peer and
        /// <see cref="AutomationEvents.LiveRegionChanged"/> to <paramref name="raiseEvent"/>.
        /// </summary>
        /// <remarks>
        /// Seam for <see cref="Show(TextBlock, string)"/>, which passes a delegate that forwards unchanged to
        /// <see cref="AutomationPeer.RaiseAutomationEvent(AutomationEvents)"/>. No peer exists until UI Automation or a
        /// caller has asked for one (<see cref="UIElementAutomationPeer.FromElement(UIElement)"/> returns <c>null</c>),
        /// and then nothing is raised.
        /// </remarks>
        /// <param name="target">The live region <see cref="TextBlock"/> that shows the message.</param>
        /// <param name="message">The message to show.</param>
        /// <param name="raiseEvent">Raises the given automation event on the given peer.</param>
        public static void Show(TextBlock target, string message, Action<AutomationPeer, AutomationEvents> raiseEvent)
        {
            target.Text = message;
            target.Visibility = Visibility.Visible;

            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            var peer = UIElementAutomationPeer.FromElement(target);
            if (peer != null)
            {
                raiseEvent(peer, AutomationEvents.LiveRegionChanged);
            }
        }
    }
}
