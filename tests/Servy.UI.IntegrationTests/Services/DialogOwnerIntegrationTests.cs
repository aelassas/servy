using Servy.Testing;
using Servy.UI.Services;
using System;
using System.Threading.Tasks;
using System.Windows;
using Xunit;

namespace Servy.UI.IntegrationTests.Services
{
    /// <summary>
    /// Integration tests for <see cref="DialogOwner"/> against a running WPF <see cref="Application"/> (#8575).
    /// They resolve the owner of a dialog only; no dialog is shown.
    /// </summary>
    [Collection(UiStaCollection.Name)]
    public class DialogOwnerIntegrationTests
    {
        /// <summary>
        /// Verifies that the owner can be resolved from a thread pool thread, as the import and export commands do:
        /// reading <see cref="Application.Windows"/> there directly throws an <see cref="InvalidOperationException"/>.
        /// </summary>
        [Fact]
        public async Task Resolve_CalledFromAThreadPoolThread_DoesNotThrow()
        {
            // Arrange
            var app = Helper.EnsureApplication();

            // Act
            var call = Task.Run(() =>
            {
                var onUiThread = app.Dispatcher.CheckAccess();
                var exception = Record.Exception(() => { DialogOwner.Resolve(); });
                return (onUiThread, exception);
            });
            var finished = await Task.WhenAny(call, Task.Delay(TestTimeouts.CiGenerous));

            // Assert
            Assert.Same(call, finished);
            var (calledOnUiThread, error) = await call;
            Assert.False(calledOnUiThread);
            Assert.Null(error);
        }
    }
}
