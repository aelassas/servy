using Moq;
using Servy.Manager.Resources;
using Servy.Manager.ViewModels;
using Servy.UI.Services;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.Manager.UnitTests.ViewModels
{
    /// <summary>
    /// Covers the disposal race window in <see cref="SearchableViewModelBase.ExecuteSearchPipelineAsync"/>
    /// that opens between the atomic search-token swap and the recheck a few statements later, and the
    /// wait-state restore <see cref="SearchableViewModelBase.ClearActiveSearchContext"/> performs when a
    /// search is disposed after that window has closed. It also pins that a pipeline which runs to completion
    /// sets <see cref="SearchableViewModelBase.HasSearched"/>, even when the fetch matches nothing, and that a
    /// search canceled before its fetch returns leaves that flag and the footer unset.
    /// </summary>
    public class SearchableViewModelBaseTests
    {
        #region Test Class Implementation

        // The window under test is a handful of synchronous statements with no await in it, so a
        // single-threaded test can never land inside it and a loop racing Dispose against the
        // pipeline can only reach it by luck. OnSearchCtsSwapped is the production hook that makes
        // the interleaving deterministic: the override below parks the search thread exactly where
        // a racing Dispose would have to land, runs that Dispose on a second OS thread, and joins.
        private sealed class RacingSearchViewModel : SearchableViewModelBase
        {
            private readonly Action<RacingSearchViewModel> _duringCtsSwap;

            private int _fetchCallCount;

            public RacingSearchViewModel(ICursorService cursorService, Action<RacingSearchViewModel> duringCtsSwap)
                : base(cursorService)
            {
                _duringCtsSwap = duringCtsSwap;
            }

            public int FetchCallCount => Volatile.Read(ref _fetchCallCount);

            protected override void OnSearchCtsSwapped() => _duringCtsSwap(this);

            // Dispose(disposing: false) trips _isDisposed and stops short of ClearActiveSearchContext,
            // which is exactly the state a real Dispose is in between its first and second statements:
            // the flag is set and the freshly swapped-in token source is still alive.
            public void TripDisposedFlagOnly() => Dispose(disposing: false);

            public Task RunSearchAsync() =>
                ExecuteSearchPipelineAsync(_ =>
                {
                    Interlocked.Increment(ref _fetchCallCount);
                    return Task.FromResult(0);
                });

            // The wait state is set AFTER the token swap, so a Dispose racing the swap never sees it.
            // The pre-fetch yield hook is the point where the pipeline holds both a live token source
            // and the applied wait state, which is the only state in which ClearActiveSearchContext's
            // restore has anything to undo.
            public Task RunSearchDisposingAtPreFetchAsync() =>
                ExecuteSearchPipelineAsync(
                    _ =>
                    {
                        Interlocked.Increment(ref _fetchCallCount);
                        return Task.FromResult(0);
                    },
                    onPreFetchYieldAsync: () =>
                    {
                        RunOnSecondThread(Dispose);
                        return Task.CompletedTask;
                    });

            /// <summary>
            /// Runs the pipeline and cancels the active search from the pre-fetch yield hook, the way
            /// <c>MainViewModel.RemoveService</c> does: no <c>Dispose</c> and no successor search. The fetch
            /// then RETURNS a count instead of throwing, as the service-list delegates do after their own
            /// token re-check.
            /// </summary>
            /// <returns>A task that completes when the pipeline has run to its end.</returns>
            public Task RunSearchCanceledAtPreFetchAsync() =>
                ExecuteSearchPipelineAsync(
                    _ =>
                    {
                        Interlocked.Increment(ref _fetchCallCount);
                        return Task.FromResult(3);
                    },
                    noneFormat: "none",
                    oneFormat: "one",
                    manyFormat: "many",
                    onPreFetchYieldAsync: () =>
                    {
                        ClearActiveSearchContext();
                        return Task.CompletedTask;
                    });
        }

        private static void RunOnSecondThread(Action action)
        {
            var thread = new Thread(() => action());
            thread.Start();
            thread.Join();
        }

        #endregion

        [Fact]
        public async Task ExecuteSearchPipelineAsync_DisposalFlagSetDuringCtsSwap_ReturnsBeforeFetching()
        {
            // Arrange
            var cursorService = new Mock<ICursorService>();
            var viewModel = new RacingSearchViewModel(
                cursorService.Object,
                self => RunOnSecondThread(self.TripDisposedFlagOnly));

            // Act - the search thread is parked between the token swap and the recheck while a second
            // thread trips the disposal flag, so the recheck is the guard that has to stop the pipeline.
            await viewModel.RunSearchAsync();

            // Assert
            Assert.Equal(0, viewModel.FetchCallCount);
            Assert.False(viewModel.IsBusy);
            Assert.False(viewModel.HasSearched);
        }

        [Fact]
        public async Task ExecuteSearchPipelineAsync_TokenSourceDisposedDuringCtsSwap_SwallowsObjectDisposedException()
        {
            // Arrange
            var cursorService = new Mock<ICursorService>();
            var viewModel = new RacingSearchViewModel(
                cursorService.Object,
                self => RunOnSecondThread(self.Dispose));

            // Act - a full Dispose on the second thread also disposes the token source the pipeline
            // just swapped in, so reading its Token throws and only the catch can absorb it. The
            // absence of an escaping exception here is the assertion; awaiting an unhandled
            // ObjectDisposedException would fail the test on the line above.
            await viewModel.RunSearchAsync();

            // Assert
            Assert.Equal(0, viewModel.FetchCallCount);
            Assert.False(viewModel.IsBusy);
            Assert.False(viewModel.HasSearched);
        }

        [Fact]
        public async Task ExecuteSearchPipelineAsync_FetchReturnsNoMatches_SetsHasSearched()
        {
            // Arrange
            // The two tests above only assert that an ABORTED pipeline leaves HasSearched false, so
            // nothing pins the assignment #6029 added. A no-op swap hook lets the pipeline run to
            // completion, and RunSearchAsync's fetch returns 0 matches, which is the count the flag
            // must be set for: the views gate their initial search on it, not on an empty list.
            var cursorService = new Mock<ICursorService>();
            var viewModel = new RacingSearchViewModel(cursorService.Object, _ => { });

            // Act
            await viewModel.RunSearchAsync();

            // Assert
            Assert.Equal(1, viewModel.FetchCallCount);
            Assert.True(viewModel.HasSearched);
        }

        [Fact]
        public async Task Dispose_WhileSearchHoldsTheWaitState_RestoresTheIdleSearchUiState()
        {
            // Arrange
            // Disposing from the pre-fetch yield hook nulls the active token source, so the pipeline's
            // own Step 7 gate no longer matches and does not restore. ClearActiveSearchContext is then
            // the only path that can undo the wait state, which is what this asserts.
            var cursorService = new Mock<ICursorService>();
            var viewModel = new RacingSearchViewModel(cursorService.Object, _ => { });

            // Act
            await viewModel.RunSearchDisposingAtPreFetchAsync();

            // Assert
            Assert.False(viewModel.IsBusy);
            Assert.Equal(Strings.Button_Search, viewModel.SearchButtonText);
            cursorService.Verify(c => c.SetWaitCursor(), Times.Once);
            cursorService.Verify(c => c.ResetCursor(), Times.Once);
        }

        [Fact]
        public async Task ExecuteSearchPipelineAsync_CanceledBeforeTheFetchReturns_LeavesHasSearchedAndTheFooterUnset()
        {
            // Arrange
            // The fetch returns a count after the search was canceled, so only the token re-check that
            // follows it keeps an abandoned search from marking the view model as searched and writing
            // a footer for a result that was never applied.
            var cursorService = new Mock<ICursorService>();
            var viewModel = new RacingSearchViewModel(cursorService.Object, _ => { });

            // Act
            await viewModel.RunSearchCanceledAtPreFetchAsync();

            // Assert
            Assert.Equal(1, viewModel.FetchCallCount);
            Assert.False(viewModel.HasSearched);
            Assert.Equal(string.Empty, viewModel.FooterText);
        }
    }
}
