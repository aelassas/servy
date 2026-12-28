using System.Windows;
using System.Windows.Controls;
using UiHelper = Servy.UI.Helpers.Helper;

namespace Servy.Manager.Utils
{
    /// <summary>
    /// Clears the row selection of a grid when the user clicks elsewhere on the tab that shows it.
    /// </summary>
    /// <remarks>
    /// The window receives every mouse click that no element handled, including the clicks on the other tabs and on the
    /// headers of the tabs. Only a click on the content of the grid's own tab clears the selection, so rows selected on
    /// one tab stay selected while the user switches to another tab and works there.
    /// </remarks>
    public static class OutsideClickSelection
    {
        /// <summary>
        /// Clears the selected items of <paramref name="grid"/> when <paramref name="source"/> lies inside
        /// <paramref name="tabContent"/> but outside <paramref name="grid"/>.
        /// </summary>
        /// <param name="source">The element that was clicked, for example the original source of a mouse event.</param>
        /// <param name="tabContent">The content of the tab that shows <paramref name="grid"/>.</param>
        /// <param name="grid">The grid whose selection is cleared.</param>
        /// <returns>
        /// <see langword="true"/> if the selection was cleared; otherwise, <see langword="false"/>, also when
        /// <paramref name="source"/> is <see langword="null"/>.
        /// </returns>
        public static bool ClearOnClickOutside(DependencyObject? source, DependencyObject tabContent, DataGrid grid)
        {
            if (!UiHelper.IsSelfOrDescendantOf(source, tabContent)
                || UiHelper.IsSelfOrDescendantOf(source, grid))
            {
                return false;
            }

            grid.SelectedItems.Clear();
            return true;
        }
    }
}
