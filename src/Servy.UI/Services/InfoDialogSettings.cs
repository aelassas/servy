using Newtonsoft.Json.Linq;
using Servy.Core.Logging;
using Servy.UI.Localization;
using Servy.UI.Resources;
using System.IO;

namespace Servy.UI.Services
{
    /// <summary>
    /// Reads, stores and applies the <c>ShowInfoDialogs</c> setting of the Servy applications, which turns the
    /// information dialogs shown after a service state change (installed, removed, started, stopped, restarted) on or off.
    /// </summary>
    /// <remarks>
    /// The setting is shared by Servy Desktop and Servy Manager the same way the language and the theme are: it is
    /// written to the settings file of both applications (see <see cref="StartupCulture.GetSettingsFiles"/>). It is
    /// enabled by default. Only the success information of a state change is gated; warnings, errors and
    /// confirmations are always shown.
    /// </remarks>
    public static class InfoDialogSettings
    {
        /// <summary>The settings key holding whether state-change information dialogs are shown.</summary>
        public const string SettingKey = "ShowInfoDialogs";

        /// <summary>The value used when the setting is missing or cannot be read: the dialogs are shown.</summary>
        public const bool DefaultValue = true;

        /// <summary>
        /// Gets or sets whether the running application shows the information dialog after a service state change.
        /// </summary>
        /// <remarks>
        /// <see langword="true"/> until the application applies the stored value at startup or the user changes it
        /// from the Settings menu.
        /// </remarks>
        public static bool IsEnabled { get; set; } = DefaultValue;

        /// <summary>
        /// Parses a stored <c>ShowInfoDialogs</c> value.
        /// </summary>
        /// <param name="value">The stored value: <c>true</c> or <c>false</c>, in any casing and with surrounding whitespace.</param>
        /// <returns>
        /// <see langword="false"/> only for <c>false</c>; <see cref="DefaultValue"/> for a missing, blank or unknown value.
        /// </returns>
        public static bool Parse(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return DefaultValue;
            }

            return bool.TryParse(value.Trim(), out var parsed) ? parsed : DefaultValue;
        }

        /// <summary>
        /// Formats a <c>ShowInfoDialogs</c> value as text, for the log.
        /// </summary>
        /// <param name="enabled">Whether the dialogs are shown.</param>
        /// <returns><c>true</c> or <c>false</c>.</returns>
        /// <remarks>
        /// The settings file stores the value as a JSON boolean (see <see cref="WriteToAll"/>), not as this text.
        /// </remarks>
        public static string Serialize(bool enabled)
        {
            return enabled ? "true" : "false";
        }

        /// <summary>
        /// Reads the <c>ShowInfoDialogs</c> setting stored in a settings file. Never throws.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <returns>
        /// The stored value, written as a JSON boolean or as a string. A missing or unreadable file, a missing key and
        /// an unsupported value all yield <see cref="DefaultValue"/>.
        /// </returns>
        public static bool Read(string configPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                {
                    return DefaultValue;
                }

                var root = JObject.Parse(File.ReadAllText(configPath));
                var token = root.GetValue(SettingKey, StringComparison.OrdinalIgnoreCase);
                if (token == null)
                {
                    return DefaultValue;
                }

                if (token.Type == JTokenType.Boolean)
                {
                    return token.Value<bool>();
                }

                return token.Type == JTokenType.String ? Parse(token.ToString()) : DefaultValue;
            }
            catch (Exception)
            {
                return DefaultValue;
            }
        }

        /// <summary>
        /// Stores the <c>ShowInfoDialogs</c> setting, as a JSON boolean (<c>true</c> / <c>false</c>), in the running
        /// application's settings file and in the settings file of the other application in the same directory, so
        /// both applications use the same value.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="enabled">Whether the dialogs are shown.</param>
        /// <returns>
        /// One message per other settings file that could not be written, for the log. Empty when every file was
        /// written. The file of the running application is written first and its failure is thrown.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        public static IReadOnlyList<string> WriteToAll(string configPath, bool enabled)
        {
            return SettingsFile.SetBooleanValueInAll(configPath, SettingKey, enabled);
        }

        /// <summary>
        /// Asks the user to confirm the restart, then stores a new <c>ShowInfoDialogs</c> value for both applications,
        /// as chosen from the Settings menu, and restarts the application.
        /// </summary>
        /// <param name="settingsPath">The full path of the application's settings file.</param>
        /// <param name="current">The value currently in force.</param>
        /// <param name="requested">The value the user chose.</param>
        /// <param name="messageBoxService">The service that asks for the confirmation and shows a failure to store the value.</param>
        /// <param name="caption">The application name, used as the dialog caption and in the confirmation text.</param>
        /// <param name="closesLaunchedDesktopWindows">
        /// <see langword="true"/> for Servy Manager: the confirmation also says that the Servy Desktop windows it
        /// launched will be closed (<see cref="Strings.Msg_ShowInfoDialogsRestartConfirmManager"/>);
        /// <see langword="false"/> for Servy Desktop (<see cref="Strings.Msg_ShowInfoDialogsRestartConfirm"/>).
        /// </param>
        /// <param name="restart">Restarts the application; called only after the value was stored.</param>
        /// <returns>
        /// The value now in force: <paramref name="requested"/> when the user confirmed and it was stored, otherwise
        /// <paramref name="current"/>.
        /// </returns>
        /// <remarks>
        /// The change restarts the application, like a change of the language or the theme, so every running instance
        /// uses the same value: a restart of Servy Manager closes the Servy Desktop windows it launched, and a window
        /// that is already open reads the setting only at startup. The confirmation says that input which is not saved
        /// will be lost. Nothing is asked or written when <paramref name="requested"/> equals <paramref name="current"/>.
        /// When the user declines, nothing is stored, nothing is restarted and <paramref name="current"/> is returned.
        /// A failure to store the value for the other application is logged and does not stop the change; a failure
        /// to store it for the running application is logged and shown, the value in force does not change and the
        /// application is not restarted. The caller applies the returned value, for example to <see cref="IsEnabled"/>.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageBoxService"/> or <paramref name="restart"/> is <see langword="null"/>.</exception>
        public static async Task<bool> ChangeAsync(
            string settingsPath,
            bool current,
            bool requested,
            IMessageBoxService messageBoxService,
            string caption,
            bool closesLaunchedDesktopWindows,
            Action restart)
        {
            if (messageBoxService == null) throw new ArgumentNullException(nameof(messageBoxService));
            if (restart == null) throw new ArgumentNullException(nameof(restart));

            if (requested == current)
            {
                return current;
            }

            var confirmation = closesLaunchedDesktopWindows
                ? Strings.Msg_ShowInfoDialogsRestartConfirmManager
                : Strings.Msg_ShowInfoDialogsRestartConfirm;
            var confirmed = await messageBoxService.ShowConfirmAsync(string.Format(confirmation, caption), caption);

            if (!confirmed)
            {
                return current;
            }

            try
            {
                foreach (var failure in WriteToAll(settingsPath, requested))
                {
                    Logger.Warn($"Failed to save the {SettingKey} setting to {failure}");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save the {SettingKey} setting", ex);
                await messageBoxService.ShowErrorAsync(string.Format(Strings.Msg_ShowInfoDialogsSaveFailed, ex.Message), caption);
                return current;
            }

            Logger.Info($"Saved {SettingKey} setting: {Serialize(requested)}; restarting to apply it");
            restart();
            return requested;
        }

        /// <summary>
        /// Shows the information dialog that reports a successful service state change, unless such dialogs are
        /// turned off.
        /// </summary>
        /// <param name="messageBoxService">The service that shows the dialog.</param>
        /// <param name="enabled">Whether state-change information dialogs are shown, normally <see cref="IsEnabled"/>.</param>
        /// <param name="message">The message text to display.</param>
        /// <param name="caption">The caption of the dialog.</param>
        /// <returns>
        /// The task of <see cref="IMessageBoxService.ShowInfoAsync"/> when <paramref name="enabled"/> is
        /// <see langword="true"/>; a completed task otherwise.
        /// </returns>
        /// <remarks>
        /// Use it only for the success information of a state change (installed, removed, started, stopped,
        /// restarted). Warnings, errors, confirmations and other information keep calling
        /// <see cref="IMessageBoxService"/> directly, so they are never suppressed.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageBoxService"/> is <see langword="null"/>.</exception>
        public static Task ShowStateChangeAsync(IMessageBoxService messageBoxService, bool enabled, string? message, string caption)
        {
            if (messageBoxService == null) throw new ArgumentNullException(nameof(messageBoxService));

            return enabled ? messageBoxService.ShowInfoAsync(message, caption) : Task.CompletedTask;
        }
    }
}
