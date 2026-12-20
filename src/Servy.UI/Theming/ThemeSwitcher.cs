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
        public static async Task<AppTheme> ChangeAsync(
            string settingsPath,
            AppTheme current,
            object? parameter,
            IMessageBoxService messageBoxService,
            string caption,
            Action restart)
        {
            if (messageBoxService == null) throw new ArgumentNullException(nameof(messageBoxService));
            if (restart == null) throw new ArgumentNullException(nameof(restart));

            if (!(parameter is AppTheme) || (AppTheme)parameter == current)
            {
                return current;
            }

            var requested = (AppTheme)parameter;

            var confirmed = await messageBoxService.ShowConfirmAsync(
                string.Format(Strings.Msg_ThemeRestartConfirm, DisplayName(requested), caption),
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
