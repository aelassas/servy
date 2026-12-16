using Servy.UI;
using Servy.UI.Services;
using Servy.Views;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

namespace Servy.Services
{
    /// <summary>
    /// Shows <see cref="PasswordPromptWindow"/> to ask for the password of the account a service logs on as.
    /// </summary>
    public class PasswordPromptService : IPasswordPromptService
    {
        private readonly IUiDispatcher _dispatcher;

        /// <summary>
        /// Initializes a new instance of the <see cref="PasswordPromptService"/> class.
        /// </summary>
        /// <param name="dispatcher">The UI dispatcher the prompt window is shown on.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="dispatcher"/> is <c>null</c>.</exception>
        public PasswordPromptService(IUiDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        /// <summary>
        /// Shows a modal prompt for the password of <paramref name="userAccount"/> and waits until it is closed.
        /// In headless mode no window is shown and the prompt counts as canceled.
        /// </summary>
        /// <param name="userAccount">The account the service logs on as, shown in the prompt message.</param>
        /// <returns>
        /// The password the user entered and confirmed, or <c>null</c> when the prompt was canceled or closed.
        /// </returns>
        public Task<string> PromptForPasswordAsync(string userAccount)
        {
            if (UiHeadless.IsEnabled)
            {
                Console.WriteLine($"[HEADLESS PASSWORD] {userAccount} -> Auto-answering 'Cancel'.");
                return Task.FromResult<string>(null);
            }

            return ShowOnDispatcherAsync(userAccount);
        }

        /// <summary>
        /// Shows <see cref="PasswordPromptWindow"/> on the UI dispatcher, owned by the window
        /// <see cref="DialogOwner.Resolve"/> returns (the active window, else the visible main window) when there is one.
        /// </summary>
        /// <param name="userAccount">The account the service logs on as, shown in the prompt message.</param>
        /// <returns>The confirmed password, or <c>null</c> when the window was canceled or closed.</returns>
        [ExcludeFromCodeCoverage]
        private Task<string> ShowOnDispatcherAsync(string userAccount)
        {
            return _dispatcher.InvokeAsync(() =>
            {
                var window = new PasswordPromptWindow(userAccount);
                var owner = DialogOwner.Resolve();
                if (owner != null)
                {
                    window.Owner = owner;
                }

                return window.ShowDialog() == true ? window.EnteredPassword : null;
            });
        }
    }
}
