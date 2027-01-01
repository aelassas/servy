using Servy.Manager.Utils;
using Servy.Manager.ViewModels;
using Servy.UI.Helpers;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Servy.Manager.Views
{
    /// <summary>
    /// Provides a shared base implementation for search-capable user controls to unify event handler routines.
    /// </summary>
    public abstract class ServiceSearchUserControl : UserControl
    {
        /// <summary>
        /// Gets the distinct name of the view used to build explicit contextual log messages.
        /// </summary>
        protected abstract string ViewName { get; }

        /// <summary>
        /// Test seam: Stores the background task started on <see cref="FrameworkElement.LoadedEvent"/>
        /// so unit tests can directly await and inspect its completion state.
        /// </summary>
        internal Task LastLoadedTask { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceSearchUserControl"/> class.
        /// </summary>
        protected ServiceSearchUserControl()
        {
            Loaded += UserControl_Loaded;
        }

        /// <summary>
        /// Routes the synchronous Loaded event into an asynchronous initialization sequence.
        /// </summary>
        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            LastLoadedTask = UiTaskRunner.RunAsync(() => UserControl_LoadedAsync(sender, e), ViewName);
        }

        /// <summary>
        /// Performs asynchronous initialization for the UserControl.
        /// Automatically triggers an initial service search if no search has completed yet for the view model.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
        private async Task UserControl_LoadedAsync(object sender, RoutedEventArgs e)
        {
            // Only trigger the search if the ViewModel is initialized and the search has not yet run
            // to avoid redundant API/DB calls on view switching.
            // Cancellation and failures are handled by UiTaskRunner.RunAsync, which routes this method.
            if (DataContext is ServiceSearchViewModelBase vm && !vm.HasSearched)
            {
                await vm.SearchCommand.ExecuteAsync(null);
            }
        }

        /// <summary>
        /// Clears keyboard and logical focus from an element, or from the element inside it that has the focus,
        /// when the user clicks outside it.
        /// </summary>
        /// <param name="source">The original clicked element.</param>
        /// <param name="element">The element that loses the focus.</param>
        /// <remarks>
        /// Shared by the search-capable views, <see cref="LogsView"/>, <see cref="Controls.ServiceListControl"/> and the
        /// Services tab of <see cref="MainWindow"/>, so a click outside an element clears its focus the same way everywhere.
        /// </remarks>
        internal static void ClearFocusOnClickOutside(DependencyObject source, UIElement element)
        {
            if (Helper.IsDescendantOf(source, element))
            {
                return;
            }

            if (element.IsKeyboardFocusWithin)
            {
                Keyboard.ClearFocus();
            }

            // Keyboard.ClearFocus leaves the focused element of the focus scope unchanged, and WPF gives the keyboard
            // focus back to that element when the window is activated again (issues #8613 and #8625).
            var scope = FocusManager.GetFocusScope(element);
            if (Helper.IsDescendantOf(FocusManager.GetFocusedElement(scope) as DependencyObject, element))
            {
                FocusManager.SetFocusedElement(scope, null);
            }
        }
    }
}
