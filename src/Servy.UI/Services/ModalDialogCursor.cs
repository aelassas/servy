using System;
using System.Windows.Input;

namespace Servy.UI.Services
{
    /// <summary>
    /// Keeps the application's override cursor (the wait cursor of <see cref="CursorService"/>) off modal message
    /// boxes, so a dialog shown while an operation is busy shows the normal arrow cursor (#8535).
    /// </summary>
    /// <remarks>
    /// <see cref="Mouse.OverrideCursor"/> applies to every window of the thread, a modal dialog included. While a
    /// dialog runs through <see cref="ShowModal{T}"/>, the override cursor is cleared, and a cursor that
    /// <see cref="SetOverrideCursor"/> sets in the meantime (for example by a busy state changing behind the dialog)
    /// is only recorded. When the last dialog closes, the last recorded cursor is applied, so an operation that is
    /// still busy shows the wait cursor again and one that finished while the dialog was open does not.
    /// Call every member on the UI thread; the state is kept per thread, as <see cref="Mouse.OverrideCursor"/> is.
    /// </remarks>
    public static class ModalDialogCursor
    {
        /// <summary>
        /// The number of modal dialogs open on this thread through <see cref="ShowModal{T}"/>.
        /// </summary>
        [ThreadStatic]
        private static int _openDialogs;

        /// <summary>
        /// The override cursor to apply when the last open dialog closes, or <c>null</c> for none.
        /// </summary>
        [ThreadStatic]
        private static Cursor _cursorAfterDialogs;

        /// <summary>
        /// Sets <see cref="Mouse.OverrideCursor"/>, or, while a modal dialog is open, records the cursor and applies
        /// it when the last dialog closes.
        /// </summary>
        /// <param name="cursor">The override cursor, or <c>null</c> to clear it.</param>
        public static void SetOverrideCursor(Cursor cursor)
        {
            if (_openDialogs > 0)
            {
                _cursorAfterDialogs = cursor;
                return;
            }

            Mouse.OverrideCursor = cursor;
        }

        /// <summary>
        /// Runs <paramref name="showDialog"/>, which shows a modal dialog and returns when it closes, with no override
        /// cursor, and applies the override cursor that should be in force afterwards once the last dialog closes.
        /// </summary>
        /// <typeparam name="T">The type of the dialog result.</typeparam>
        /// <param name="showDialog">Shows the dialog and returns its result.</param>
        /// <returns>The value <paramref name="showDialog"/> returned.</returns>
        public static T ShowModal<T>(Func<T> showDialog)
        {
            if (_openDialogs++ == 0)
            {
                _cursorAfterDialogs = Mouse.OverrideCursor;
                Mouse.OverrideCursor = null;
            }

            try
            {
                return showDialog();
            }
            finally
            {
                if (--_openDialogs == 0)
                {
                    Mouse.OverrideCursor = _cursorAfterDialogs;
                    _cursorAfterDialogs = null;
                }
            }
        }
    }
}
