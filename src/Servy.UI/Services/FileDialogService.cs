using Servy.Core.Resources;
using System.Diagnostics.CodeAnalysis;

namespace Servy.UI.Services
{
    /// <summary>
    /// Concrete implementation of <see cref="IFileDialogService"/> that uses standard Windows dialogs.
    /// </summary>
    /// <remarks>
    /// Every method can be called from any thread: the dialog is created, owned and shown on the UI thread through
    /// <see cref="DialogOwner.RunOnUiThread{T}"/>, and the calling thread waits until it closes (#8575).
    /// </remarks>
    [ExcludeFromCodeCoverage]
    public class FileDialogService : IFileDialogService
    {
        #region Private Helpers

        /// <summary>
        /// Displays a standard Windows Open File dialog with the specified filter and title.
        /// </summary>
        /// <param name="filter">The file extension filter string (e.g., "Text files (*.txt)|*.txt").</param>
        /// <param name="title">The text to display in the title bar of the dialog.</param>
        /// <returns>The full path of the selected file if the user clicks OK; otherwise, <see langword="null"/>.</returns>
        /// <remarks>
        /// The dialog is owned by the window <see cref="DialogOwner.Resolve"/> returns (the active window, else the visible
        /// main window), so it takes that window's icon and stays modal to it; it is unowned when there is no such window.
        /// </remarks>
        private static string? ShowOpenDialog(string filter, string title)
        {
            return DialogOwner.RunOnUiThread(() =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = filter,
                    Title = title
                };
                var owner = DialogOwner.Resolve();
                var result = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                return result == true ? dlg.FileName : null;
            });
        }

        /// <summary>
        /// Displays a standard Windows Save File dialog with the specified filter and title.
        /// </summary>
        /// <param name="filter">The file extension filter string (e.g., "JSON files (*.json)|*.json").</param>
        /// <param name="title">The text to display in the title bar of the dialog.</param>
        /// <returns>The full path where the file should be saved if the user clicks OK; otherwise, <see langword="null"/>.</returns>
        /// <remarks>
        /// The dialog is owned by the window <see cref="DialogOwner.Resolve"/> returns (the active window, else the visible
        /// main window), so it takes that window's icon and stays modal to it; it is unowned when there is no such window.
        /// </remarks>
        private static string? ShowSaveDialog(string filter, string title)
        {
            return DialogOwner.RunOnUiThread(() =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = filter,
                    Title = title
                };
                var owner = DialogOwner.Resolve();
                var result = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                return result == true ? dlg.FileName : null;
            });
        }

        #endregion

        /// <inheritdoc />
        public string? OpenExecutable(string? title = null) =>
            ShowOpenDialog(Strings.FileFilter_Executable, title ?? Strings.Title_SelectExecutable);

        /// <inheritdoc />
        public string? OpenXml(string? title = null) =>
            ShowOpenDialog(Strings.FileFilter_Xml, title ?? Strings.Title_SelectXml);

        /// <inheritdoc />
        public string? OpenJson(string? title = null) =>
            ShowOpenDialog(Strings.FileFilter_Json, title ?? Strings.Title_SelectJson);

        /// <inheritdoc />
        /// <remarks>
        /// The dialog is owned by the window <see cref="DialogOwner.Resolve"/> returns, wrapped by
        /// <see cref="DialogOwner.ToWin32Owner"/>, so it takes that window's icon and stays modal to it;
        /// it is unowned when there is no such window.
        /// </remarks>
        public string? OpenFolder(string? title = null)
        {
            return DialogOwner.RunOnUiThread(() =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = title ?? Strings.Title_SelectStartupDirectory,
                    ShowNewFolderButton = true
                })
                {
                    var owner = DialogOwner.ToWin32Owner(DialogOwner.Resolve());
                    var result = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                    return result == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
                }
            });
        }

        /// <inheritdoc />
        public string? SaveFile(string title) =>
            ShowSaveDialog(Strings.FileFilter_AllFiles, title);

        /// <inheritdoc />
        public string? SaveXml(string title) =>
            ShowSaveDialog(Strings.FileFilter_Xml, title);

        /// <inheritdoc />
        public string? SaveJson(string title) =>
            ShowSaveDialog(Strings.FileFilter_Json, title);
    }
}
