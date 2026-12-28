using System;
using System.Threading.Tasks;

namespace Servy.Manager.Utils
{
    /// <summary>
    /// Runs the steps that follow a selection of the Services tab: the first search, then the periodic refresh timer.
    /// </summary>
    /// <remarks>
    /// The tab control stays enabled while the first search runs, so the user can select another tab before it finishes.
    /// That tab has already stopped the refresh timer, so the timer is started only if the Services tab is still the
    /// active one when the search returns.
    /// </remarks>
    public static class MainTabActivation
    {
        /// <summary>
        /// Runs <paramref name="search"/> when no search has completed yet, then calls <paramref name="startTimer"/> if
        /// <paramref name="isStillActive"/> still returns <see langword="true"/>.
        /// </summary>
        /// <param name="hasSearched">Whether a search of the services has already completed.</param>
        /// <param name="search">Starts the first search of the services.</param>
        /// <param name="isStillActive">
        /// Returns whether the Services tab is still selected and the window still shows the same view model.
        /// </param>
        /// <param name="startTimer">Creates and starts the periodic refresh timer.</param>
        /// <returns>
        /// A task whose result is <see langword="true"/> if the timer was started; otherwise, <see langword="false"/>.
        /// </returns>
        public static async Task<bool> ActivateAsync(bool hasSearched, Func<Task> search, Func<bool> isStillActive, Action startTimer)
        {
            if (!hasSearched)
                await search();

            if (!isStillActive())
                return false;

            startTimer();
            return true;
        }
    }
}
