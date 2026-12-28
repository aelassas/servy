using Servy.Manager.Utils;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Manager.UnitTests.Utils
{
    /// <summary>
    /// Tests for <see cref="MainTabActivation"/>, which runs the first search of the Services tab and then starts the
    /// periodic refresh timer only if the Services tab is still the active one.
    /// </summary>
    public class MainTabActivationTests
    {
        [Fact]
        public async Task ActivateAsync_TabLeftWhileTheFirstSearchRuns_DoesNotStartTheTimer()
        {
            // Arrange - the user selects another tab while the first search is still fetching.
            var mainTabSelected = true;
            var searched = false;
            var timerStarted = false;
            var pendingSearch = new TaskCompletionSource<bool>();
            Func<Task> search = () =>
            {
                searched = true;
                return pendingSearch.Task;
            };

            // Act
            var activation = MainTabActivation.ActivateAsync(
                hasSearched: false,
                search,
                () => mainTabSelected,
                () => timerStarted = true);
            mainTabSelected = false;
            pendingSearch.SetResult(true);
            var started = await activation;

            // Assert
            Assert.True(searched);
            Assert.False(started);
            Assert.False(timerStarted);
        }

        [Fact]
        public async Task ActivateAsync_SearchAlreadyCompletedAndTabStillSelected_StartsTheTimerWithoutSearching()
        {
            // Arrange
            var searched = false;
            var timerStarted = false;
            Func<Task> search = () =>
            {
                searched = true;
                return Task.CompletedTask;
            };

            // Act
            var started = await MainTabActivation.ActivateAsync(
                hasSearched: true,
                search,
                () => true,
                () => timerStarted = true);

            // Assert
            Assert.False(searched);
            Assert.True(started);
            Assert.True(timerStarted);
        }
    }
}
