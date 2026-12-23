using Servy.Testing;
using Servy.UI.Services;
using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Xunit;

namespace Servy.UI.UnitTests.Services
{
    /// <summary>
    /// Tests for <see cref="DialogOwner.SelectOwner{T}"/>, the choice of the window that owns a modal message box
    /// or dialog (#8453). They use <see cref="FakeWindow"/> instead of a WPF window, whose active and visible
    /// states only a running desktop session can set. The <see cref="DialogOwner.ToWin32Owner"/> tests, which wrap
    /// the owner of a folder dialog (#8568), use a real WPF window on an STA thread. The
    /// <see cref="DialogOwner.RunOnDispatcher{T}"/> tests, which cover dialogs requested from a background thread (#8575),
    /// use the dispatcher of the shared test application and show no dialog.
    /// </summary>
    public class DialogOwnerTests
    {
        /// <summary>
        /// A stand-in for a WPF window with settable active and visible states.
        /// </summary>
        private sealed class FakeWindow
        {
            /// <summary>
            /// Gets or sets a value indicating whether the window is the active window.
            /// </summary>
            public bool IsActive { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether the window is visible.
            /// </summary>
            public bool IsVisible { get; set; }
        }

        /// <summary>
        /// Calls <see cref="DialogOwner.SelectOwner{T}"/> with the <see cref="FakeWindow"/> state accessors.
        /// </summary>
        /// <param name="mainWindow">The main window, or <c>null</c>.</param>
        /// <param name="windows">The open windows.</param>
        /// <returns>The selected owner, or <c>null</c>.</returns>
        private static FakeWindow Select(FakeWindow mainWindow, params FakeWindow[] windows)
        {
            return DialogOwner.SelectOwner(windows, mainWindow, w => w.IsActive, w => w.IsVisible);
        }

        [Fact]
        public void SelectOwner_ActiveWindowIsNotTheMainWindow_ReturnsTheActiveWindow()
        {
            // Arrange
            var main = new FakeWindow { IsVisible = true };
            var dialog = new FakeWindow { IsVisible = true, IsActive = true };

            // Act
            var owner = Select(main, main, dialog);

            // Assert
            Assert.Same(dialog, owner);
        }

        [Fact]
        public void SelectOwner_NoActiveWindowAndMainWindowVisible_ReturnsTheMainWindow()
        {
            // Arrange
            var main = new FakeWindow { IsVisible = true };
            var other = new FakeWindow { IsVisible = true };

            // Act
            var owner = Select(main, main, other);

            // Assert
            Assert.Same(main, owner);
        }

        [Fact]
        public void SelectOwner_NoActiveWindowAndMainWindowHidden_ReturnsNull()
        {
            // Arrange
            var main = new FakeWindow { IsVisible = false };

            // Act
            var owner = Select(main, main);

            // Assert
            Assert.Null(owner);
        }

        [Fact]
        public void SelectOwner_NoActiveWindowAndNoMainWindow_ReturnsNull()
        {
            // Arrange
            var other = new FakeWindow { IsVisible = true };

            // Act
            var owner = Select(null, other);

            // Assert
            Assert.Null(owner);
        }

        [Fact]
        public void ToWin32Owner_NullOwner_ReturnsNull()
        {
            // Arrange
            Window window = null;

            // Act
            var owner = DialogOwner.ToWin32Owner(window);

            // Assert
            Assert.Null(owner);
        }

        [Fact]
        public void ToWin32Owner_WindowWithoutNativeHandle_ReturnsNull()
        {
            // Arrange & Act
            var hasOwner = Helper.RunOnSTA(() =>
            {
                var window = new Window();
                return DialogOwner.ToWin32Owner(window) != null;
            });

            // Assert
            Assert.False(hasOwner);
        }

        [Fact]
        public void ToWin32Owner_WindowWithNativeHandle_ReturnsAnOwnerWithThatHandle()
        {
            // Arrange & Act
            var (expected, actual) = Helper.RunOnSTA(() =>
            {
                var window = new Window();
                var handle = new WindowInteropHelper(window).EnsureHandle();
                try
                {
                    var owner = DialogOwner.ToWin32Owner(window);
                    return (handle, owner?.Handle ?? IntPtr.Zero);
                }
                finally
                {
                    window.Close();
                }
            });

            // Assert
            Assert.NotEqual(IntPtr.Zero, expected);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Calls <see cref="DialogOwner.RunOnDispatcher{T}"/> on a new background thread and waits for it, at most
        /// <see cref="TestTimeouts.CiGenerous"/>.
        /// </summary>
        /// <typeparam name="T">The type of the callback result.</typeparam>
        /// <param name="dispatcher">The dispatcher to run the callback on.</param>
        /// <param name="callback">The callback to run.</param>
        /// <returns>The returned value, the exception the caller saw, and the managed id of the calling thread.</returns>
        private static (T Result, Exception Error, int CallerThreadId) CallFromBackgroundThread<T>(Dispatcher dispatcher, Func<T> callback)
        {
            T result = default(T);
            Exception error = null;
            var caller = new Thread(() =>
            {
                error = Record.Exception(() =>
                {
                    result = DialogOwner.RunOnDispatcher(dispatcher, callback);
                });
            })
            {
                IsBackground = true
            };

            caller.Start();
            Assert.True(caller.Join(TestTimeouts.CiGenerous), "RunOnDispatcher did not return in time.");
            return (result, error, caller.ManagedThreadId);
        }

        [Fact]
        public void RunOnDispatcher_CalledFromAnotherThread_RunsOnTheDispatcherThreadAndReturnsTheResult()
        {
            // Arrange
            var dispatcher = Helper.EnsureApplication().Dispatcher;

            // Act
            var (callbackThreadId, error, callerThreadId) =
                CallFromBackgroundThread(dispatcher, () => Thread.CurrentThread.ManagedThreadId);

            // Assert
            Assert.Null(error);
            Assert.Equal(dispatcher.Thread.ManagedThreadId, callbackThreadId);
            Assert.NotEqual(callerThreadId, callbackThreadId);
        }

        [Fact]
        public void RunOnDispatcher_CallbackThrowsOnTheDispatcherThread_TheExceptionReachesTheCaller()
        {
            // Arrange
            var dispatcher = Helper.EnsureApplication().Dispatcher;
            var expected = new NotSupportedException("dialog failed");

            // Act
            var (_, error, _) = CallFromBackgroundThread<string>(dispatcher, () => throw expected);

            // Assert
            Assert.Same(expected, error);
        }

        [Fact]
        public void RunOnDispatcher_CalledOnTheDispatcherThread_RunsDirectly()
        {
            // Arrange & Act
            // Dispatcher.Invoke installs its own synchronization context around the callback, a direct call does not.
            var (result, before, during) = Helper.RunOnSTA(() =>
            {
                var contextBefore = SynchronizationContext.Current;
                SynchronizationContext contextDuring = null;
                var value = DialogOwner.RunOnDispatcher(Dispatcher.CurrentDispatcher, () =>
                {
                    contextDuring = SynchronizationContext.Current;
                    return "picked";
                });
                return (value, contextBefore, contextDuring);
            });

            // Assert
            Assert.Equal("picked", result);
            Assert.Same(before, during);
        }

        [Fact]
        public void RunOnDispatcher_NoDispatcher_RunsDirectlyOnTheCallingThread()
        {
            // Arrange
            Dispatcher dispatcher = null;

            // Act
            var callbackThreadId = DialogOwner.RunOnDispatcher(dispatcher, () => Thread.CurrentThread.ManagedThreadId);

            // Assert
            Assert.Equal(Thread.CurrentThread.ManagedThreadId, callbackThreadId);
        }
    }
}
