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
        public async Task ActivateAsync_TabStillSelectedAfterTheFirstSearch_StartsTheTimerOnceTheSearchCompletes()
        {
            // Arrange - the user stays on the Services tab while the first search is still fetching.
            var searches = 0;
            var timerStarts = 0;
            var pendingSearch = new TaskCompletionSource<bool>();
            Func<Task> search = () =>
            {
                searches++;
                return pendingSearch.Task;
            };

            // Act
            var activation = MainTabActivation.ActivateAsync(
                hasSearched: false,
                search,
                () => true,
                () => timerStarts++);
            var startsWhilePending = timerStarts;
            var completedWhilePending = activation.IsCompleted;
            pendingSearch.SetResult(true);
            var started = await activation;

            // Assert
            Assert.Equal(1, searches);
            Assert.Equal(0, startsWhilePending);
            Assert.False(completedWhilePending);
            Assert.True(started);
            Assert.Equal(1, timerStarts);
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
