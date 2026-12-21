using Servy.Core.Logging;
using Servy.UI.Resources;
using Servy.UI.Services;

namespace Servy.UI.Theming
{
    /// <summary>
    /// Changes the color theme from the theme menu: asks the user to confirm the restart, stores the theme
    /// for both applications and restarts.
    /// </summary>
    public static class ThemeSwitcher
    {
        /// <summary>
        /// Asks for confirmation, stores the requested theme and restarts the application.
        /// </summary>
        /// <param name="settingsPath">The full path of the application's settings file.</param>
        /// <param name="current">The theme currently selected in the menu.</param>
        /// <param name="parameter">The command parameter of the menu item, an <see cref="AppTheme"/> value.</param>
        /// <param name="messageBoxService">The service that asks for the confirmation and shows a failure.</param>
        /// <param name="caption">The application name, used as the dialog caption and in the confirmation text.</param>
        /// <param name="closesLaunchedDesktopWindows">
        /// <see langword="true"/> for Servy Manager: the confirmation also says that the Servy Desktop windows it
        /// launched will be closed (<see cref="Strings.Msg_ThemeRestartConfirmManager"/>);
        /// <see langword="false"/> for Servy Desktop (<see cref="Strings.Msg_ThemeRestartConfirm"/>).
        /// </param>
        /// <param name="restart">Restarts the application; called only after the theme was stored.</param>
        /// <returns>
        /// The theme now selected: the requested one when the user confirmed and it was stored, otherwise
        /// <paramref name="current"/>.
        /// </returns>
        /// <remarks>
        /// Nothing is asked when <paramref name="parameter"/> is not an <see cref="AppTheme"/> or equals
        /// <paramref name="current"/>. When the user declines, nothing is stored and nothing changes. The theme is
        /// stored for the Desktop app and for the Manager (see <see cref="ThemeManager.WriteThemeToAll"/>); a failure
        /// to store it for the other application is logged and does not stop the change, while a failure to store it
        /// for the running application is logged and shown, and the application is not restarted.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageBoxService"/> or <paramref name="restart"/> is <see langword="null"/>.</exception>
        public static async Task<AppTheme> ChangeAsync(
            string settingsPath,
            AppTheme current,
            object? parameter,
            IMessageBoxService messageBoxService,
            string caption,
            bool closesLaunchedDesktopWindows,
            Action restart)
        {
            if (messageBoxService == null) throw new ArgumentNullException(nameof(messageBoxService));
            if (restart == null) throw new ArgumentNullException(nameof(restart));

            if (!(parameter is AppTheme) || (AppTheme)parameter == current)
            {
                return current;
            }

            var requested = (AppTheme)parameter;

            var confirmation = closesLaunchedDesktopWindows
                ? Strings.Msg_ThemeRestartConfirmManager
                : Strings.Msg_ThemeRestartConfirm;
            var confirmed = await messageBoxService.ShowConfirmAsync(
                string.Format(confirmation, DisplayName(requested), caption),
                caption);

            if (!confirmed)
            {
                return current;
            }

            try
            {
                foreach (var failure in ThemeManager.WriteThemeToAll(settingsPath, requested))
                {
                    Logger.Warn($"Failed to save the {ThemeManager.ThemeSettingKey} setting to {failure}");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save the {ThemeManager.ThemeSettingKey} setting", ex);
                await messageBoxService.ShowErrorAsync(string.Format(Strings.Msg_ThemeSaveFailed, ex.Message), caption);
                return current;
            }

            Logger.Info($"Saved {ThemeManager.ThemeSettingKey} setting: {ThemeManager.Serialize(requested)}; restarting to apply it");
            restart();
            return requested;
        }

        /// <summary>
        /// Returns the localized display name of a theme.
        /// </summary>
        /// <param name="theme">The theme to name.</param>
        /// <returns>The menu text of <paramref name="theme"/>; the text of <see cref="AppTheme.System"/> for any other value.</returns>
        public static string DisplayName(AppTheme theme)
        {
            return theme switch
            {
                AppTheme.Light => Strings.Theme_Light,
                AppTheme.Dark => Strings.Theme_Dark,
                _ => Strings.Theme_System
            };
        }
    }
}
