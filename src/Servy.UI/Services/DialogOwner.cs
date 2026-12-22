using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Windows;
using System.Windows.Interop;

namespace Servy.UI.Services
{
    /// <summary>
    /// Chooses the window that owns a modal message box or dialog, so the dialog stays above that window,
    /// gets no taskbar button of its own and cannot be sent behind a main window that it blocks.
    /// </summary>
    /// <remarks>
    /// The owner is the active window of the application, else its main window when that window is visible,
    /// else no window at all: a modal dialog shown before any window is visible (for example a startup check)
    /// stays unowned, as before.
    /// </remarks>
    public static class DialogOwner
    {
        /// <summary>
        /// Selects the owner for a modal dialog from a set of windows: the first active one, else
        /// <paramref name="mainWindow"/> when it is visible, else <c>null</c>.
        /// </summary>
        /// <typeparam name="T">The window type; <see cref="Window"/> in production.</typeparam>
        /// <param name="windows">The open windows of the application, in the order the application lists them.</param>
        /// <param name="mainWindow">The main window of the application, or <c>null</c> when there is none yet.</param>
        /// <param name="isActive">Returns <c>true</c> when a window is the active window.</param>
        /// <param name="isVisible">Returns <c>true</c> when a window is visible.</param>
        /// <returns>The window that should own the dialog, or <c>null</c> when the dialog should stay unowned.</returns>
        public static T SelectOwner<T>(IEnumerable<T> windows, T mainWindow, Func<T, bool> isActive, Func<T, bool> isVisible)
            where T : class
        {
            var active = windows.FirstOrDefault(isActive);
            if (active != null)
            {
                return active;
            }

            return mainWindow != null && isVisible(mainWindow) ? mainWindow : null;
        }

        /// <summary>
        /// Resolves the owner for a modal dialog from the current WPF application: its active window,
        /// else its main window when that window is visible, else <c>null</c>. Call it on the UI thread.
        /// </summary>
        /// <returns>The window that should own the dialog, or <c>null</c> when there is no application or no such window.</returns>
        /// <remarks>Excluded from code coverage: it reads <see cref="Application.Current"/>, which only a running WPF application has.</remarks>
        [ExcludeFromCodeCoverage]
        public static Window Resolve()
        {
            var app = Application.Current;
            if (app == null)
            {
                return null;
            }

            return SelectOwner(app.Windows.OfType<Window>(), app.MainWindow, w => w.IsActive, w => w.IsVisible);
        }

        /// <summary>
        /// Wraps the native handle of a WPF window as a Windows Forms <see cref="System.Windows.Forms.IWin32Window"/>,
        /// so that a Windows Forms dialog such as <see cref="System.Windows.Forms.FolderBrowserDialog"/> can be owned by it.
        /// Call it on the UI thread.
        /// </summary>
        /// <param name="owner">The WPF window that should own the dialog, or <c>null</c>.</param>
        /// <returns>
        /// A window whose <see cref="System.Windows.Forms.IWin32Window.Handle"/> is the native handle of <paramref name="owner"/>,
        /// or <c>null</c> when <paramref name="owner"/> is <c>null</c> or has no native window yet.
        /// </returns>
        public static System.Windows.Forms.IWin32Window ToWin32Owner(Window owner)
        {
            if (owner == null)
            {
                return null;
            }

            var handle = new WindowInteropHelper(owner).Handle;
            return handle != IntPtr.Zero ? new Win32Owner(handle) : null;
        }

        /// <summary>
        /// Shows a modal message box owned by the window <see cref="Resolve"/> returns, or an unowned one
        /// when it returns <c>null</c>. Call it on the UI thread.
        /// </summary>
        /// <param name="message">The body text to display.</param>
        /// <param name="caption">The title of the message box.</param>
        /// <param name="buttons">The buttons the message box shows.</param>
        /// <param name="image">The icon the message box shows.</param>
        /// <returns>The button the user clicked.</returns>
        /// <remarks>
        /// <see cref="MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage)"/> throws on a
        /// <c>null</c> owner, hence the unowned overload when there is no owner.
        /// The wait cursor is cleared while the message box is open (<see cref="ModalDialogCursor.ShowModal{T}"/>).
        /// Excluded from code coverage: it shows a real message box, which needs an interactive desktop session.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        public static MessageBoxResult ShowMessageBox(string message, string caption, MessageBoxButton buttons, MessageBoxImage image)
        {
            var owner = Resolve();
            return ModalDialogCursor.ShowModal(() => owner != null
                ? MessageBox.Show(owner, message, caption, buttons, image)
                : MessageBox.Show(message, caption, buttons, image));
        }

        /// <summary>
        /// A Windows Forms window that stands for a native window handle, used as the owner of a Windows Forms dialog.
        /// </summary>
        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="Win32Owner"/> class.
            /// </summary>
            /// <param name="handle">The native handle of the owner window.</param>
            public Win32Owner(IntPtr handle)
            {
                Handle = handle;
            }

            /// <summary>
            /// Gets the native handle of the owner window.
            /// </summary>
            public IntPtr Handle { get; }
        }
    }
}
