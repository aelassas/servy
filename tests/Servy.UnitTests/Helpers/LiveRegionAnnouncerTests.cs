using Servy.Helpers;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Xunit;
using Helper = Servy.Testing.Helper;

namespace Servy.UnitTests.Helpers
{
    /// <summary>
    /// Tests that <see cref="LiveRegionAnnouncer"/> shows a validation message and raises
    /// <see cref="AutomationEvents.LiveRegionChanged"/> so a screen reader announces it (issue #8472). WPF control
    /// creation requires an STA thread, so every test runs its body through <see cref="Helper.RunOnSTA(Action, bool)"/>.
    /// </summary>
    public class LiveRegionAnnouncerTests
    {
        /// <summary>
        /// Verifies that a non-empty message on an element with an automation peer raises
        /// <see cref="AutomationEvents.LiveRegionChanged"/> exactly once, on that peer.
        /// </summary>
        [Fact]
        public void Show_NonEmptyMessageWithPeer_RaisesLiveRegionChangedOnThePeer()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var textBlock = new TextBlock { Visibility = Visibility.Collapsed };
                var peer = UIElementAutomationPeer.CreatePeerForElement(textBlock);
                var raised = new List<(AutomationPeer Peer, AutomationEvents Event)>();

                // Act
                LiveRegionAnnouncer.Show(textBlock, "Passwords do not match.", (p, e) => raised.Add((p, e)));

                // Assert
                Assert.NotNull(peer);
                var single = Assert.Single(raised);
                Assert.Same(peer, single.Peer);
                Assert.Equal(AutomationEvents.LiveRegionChanged, single.Event);
                Assert.Equal("Passwords do not match.", textBlock.Text);
                Assert.Equal(Visibility.Visible, textBlock.Visibility);
            }, createApp: true);
        }

        /// <summary>
        /// Verifies that an empty message raises nothing, even when the element has an automation peer.
        /// </summary>
        [Fact]
        public void Show_EmptyMessage_RaisesNothing()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var textBlock = new TextBlock();
                UIElementAutomationPeer.CreatePeerForElement(textBlock);
                var raised = new List<(AutomationPeer Peer, AutomationEvents Event)>();

                // Act
                LiveRegionAnnouncer.Show(textBlock, string.Empty, (p, e) => raised.Add((p, e)));

                // Assert
                Assert.Empty(raised);
            }, createApp: true);
        }

        /// <summary>
        /// Verifies that the production overload shows the message and does not throw when the element has no
        /// automation peer yet, which is the case until UI Automation asks for one.
        /// </summary>
        [Fact]
        public void Show_NoPeer_ShowsTheMessageWithoutThrowing()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var textBlock = new TextBlock { Visibility = Visibility.Collapsed };

                // Act
                var exception = Record.Exception(() => LiveRegionAnnouncer.Show(textBlock, "Enter the password."));

                // Assert
                Assert.Null(exception);
                Assert.Null(UIElementAutomationPeer.FromElement(textBlock));
                Assert.Equal("Enter the password.", textBlock.Text);
                Assert.Equal(Visibility.Visible, textBlock.Visibility);
            }, createApp: true);
        }
    }
}
