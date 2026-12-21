using Servy.Testing;
using Servy.UI.Services;
using System;
using System.Windows.Input;
using Xunit;

namespace Servy.UI.UnitTests.Services
{
    /// <summary>
    /// Tests for <see cref="ModalDialogCursor"/>, which keeps the wait cursor off modal message boxes (#8535).
    /// Each test runs on the thread of the shared test application, where <see cref="Mouse.OverrideCursor"/> and the
    /// per-thread dialog state live, and clears the override cursor afterwards. The dialog is simulated by the
    /// delegate passed to <see cref="ModalDialogCursor.ShowModal{T}"/>: no real window is shown.
    /// </summary>
    public class ModalDialogCursorTests
    {
        /// <summary>
        /// Runs <paramref name="test"/> on the thread of the shared test application, starting and ending with no
        /// override cursor.
        /// </summary>
        /// <typeparam name="T">The type of the observed values.</typeparam>
        /// <param name="test">Arranges, acts and returns the values the test asserts.</param>
        /// <returns>The value <paramref name="test"/> returned.</returns>
        private static T OnUiThread<T>(Func<T> test)
        {
            var app = Helper.EnsureApplication();
            return app.Dispatcher.Invoke(() =>
            {
                Mouse.OverrideCursor = null;
                try
                {
                    return test();
                }
                finally
                {
                    Mouse.OverrideCursor = null;
                }
            });
        }

        /// <summary>
        /// Verifies that the wait cursor of a busy operation is cleared while the dialog is open and is back once
        /// it closes.
        /// </summary>
        [Fact]
        public void ShowModal_WaitCursorActive_ClearsItWhileTheDialogIsOpenAndRestoresItAfter()
        {
            // Arrange
            var service = new CursorService();

            // Act
            var (duringDialog, afterDialog) = OnUiThread(() =>
            {
                service.SetWaitCursor();
                var during = ModalDialogCursor.ShowModal(() => Mouse.OverrideCursor);
                return (during, Mouse.OverrideCursor);
            });

            // Assert
            Assert.Null(duringDialog);
            Assert.Same(Cursors.Wait, afterDialog);
        }

        /// <summary>
        /// Verifies that a wait cursor set while the dialog is open (a busy state changing behind it) does not
        /// show over the dialog and is applied once the dialog closes.
        /// </summary>
        [Fact]
        public void SetWaitCursor_WhileDialogIsOpen_IsDeferredUntilTheDialogCloses()
        {
            // Arrange
            var service = new CursorService();

            // Act
            var (duringDialog, afterDialog) = OnUiThread(() =>
            {
                var during = ModalDialogCursor.ShowModal(() =>
                {
                    service.SetWaitCursor();
                    return Mouse.OverrideCursor;
                });
                return (during, Mouse.OverrideCursor);
            });

            // Assert
            Assert.Null(duringDialog);
            Assert.Same(Cursors.Wait, afterDialog);
        }

        /// <summary>
        /// Verifies that an operation that finishes while the dialog is open (it resets the cursor) does not get
        /// the wait cursor back when the dialog closes.
        /// </summary>
        [Fact]
        public void ResetCursor_WhileDialogIsOpen_LeavesNoWaitCursorAfterTheDialogCloses()
        {
            // Arrange
            var service = new CursorService();

            // Act
            var afterDialog = OnUiThread(() =>
            {
                service.SetWaitCursor();
                ModalDialogCursor.ShowModal(() =>
                {
                    service.ResetCursor();
                    return true;
                });
                return Mouse.OverrideCursor;
            });

            // Assert
            Assert.Null(afterDialog);
        }

        /// <summary>
        /// Verifies that a dialog opened from another dialog keeps the cursor cleared until the outer dialog
        /// closes too, and that the wait cursor comes back only then.
        /// </summary>
        [Fact]
        public void ShowModal_NestedDialogs_RestoresTheWaitCursorOnlyWhenTheOuterDialogCloses()
        {
            // Arrange
            var service = new CursorService();

            // Act
            var (innerDialog, afterInnerDialog, afterOuterDialog) = OnUiThread(() =>
            {
                service.SetWaitCursor();
                Cursor inner = Cursors.Arrow;
                Cursor afterInner = Cursors.Arrow;
                ModalDialogCursor.ShowModal(() =>
                {
                    inner = ModalDialogCursor.ShowModal(() => Mouse.OverrideCursor);
                    afterInner = Mouse.OverrideCursor;
                    return true;
                });
                return (inner, afterInner, Mouse.OverrideCursor);
            });

            // Assert
            Assert.Null(innerDialog);
            Assert.Null(afterInnerDialog);
            Assert.Same(Cursors.Wait, afterOuterDialog);
        }

        /// <summary>
        /// Verifies that a dialog that throws still restores the wait cursor and leaves no dialog counted as open,
        /// so a wait cursor set afterwards is applied at once instead of being deferred forever.
        /// </summary>
        [Fact]
        public void ShowModal_DialogThrows_RestoresTheCursorAndCountsNoOpenDialog()
        {
            // Arrange
            var service = new CursorService();

            // Act
            var (thrown, afterDialog, afterReset, afterNextWait) = OnUiThread(() =>
            {
                service.SetWaitCursor();
                var ex = Record.Exception(() => { ModalDialogCursor.ShowModal<bool>(() => throw new InvalidOperationException("dialog failed")); });
                var after = Mouse.OverrideCursor;
                service.ResetCursor();
                var reset = Mouse.OverrideCursor;
                service.SetWaitCursor();
                return (ex, after, reset, Mouse.OverrideCursor);
            });

            // Assert
            Assert.IsType<InvalidOperationException>(thrown);
            Assert.Same(Cursors.Wait, afterDialog);
            Assert.Null(afterReset);
            Assert.Same(Cursors.Wait, afterNextWait);
        }
    }
}
