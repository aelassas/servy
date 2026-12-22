using Servy.Testing;
using Servy.UI.Services;
using System;
using System.Windows;
using System.Windows.Interop;
using Xunit;

namespace Servy.UI.UnitTests.Services
{
    /// <summary>
    /// Tests for <see cref="DialogOwner.SelectOwner{T}"/>, the choice of the window that owns a modal message box
    /// or dialog (#8453). They use <see cref="FakeWindow"/> instead of a WPF window, whose active and visible
    /// states only a running desktop session can set. The <see cref="DialogOwner.ToWin32Owner"/> tests, which wrap
    /// the owner of a folder dialog (#8568), use a real WPF window on an STA thread.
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
    }
}
