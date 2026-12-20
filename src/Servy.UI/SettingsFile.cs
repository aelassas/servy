using Newtonsoft.Json.Linq;
using Servy.Core.Helpers;
using Servy.UI.Localization;
using System.IO;
using System.Text;

namespace Servy.UI
{
    /// <summary>
    /// Sets string keys in the JSON settings files of the Servy desktop applications (<c>appsettings.desktop.json</c>
    /// and <c>appsettings.manager.json</c>), keeping every other key, in one atomic replacement per file.
    /// </summary>
    /// <remarks>
    /// The one copy of the settings write used by <see cref="StartupCulture.WriteLanguage"/>,
    /// <see cref="StartupCulture.WriteLanguageToAll"/>, <see cref="Theming.ThemeManager.WriteTheme"/>,
    /// <see cref="Theming.ThemeManager.WriteThemeToAll"/> and the <c>PersistSetting</c> methods of both applications.
    /// The methods throw; whether a failure is thrown on or logged and swallowed is the caller's choice, and so is
    /// the log text.
    /// </remarks>
    internal static class SettingsFile
    {
        /// <summary>
        /// Sets string keys in a JSON settings file, replacing a differently cased spelling of a key, and writes the
        /// result in one atomic replacement, so either every key is saved or none is.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="settings">The property names to set, each with the string value to store, in the order they are set.</param>
        /// <remarks>
        /// The file is read once and written once, as indented UTF-8 without a byte order mark, through
        /// <see cref="Helper.WriteFileAtomic(string, Action{Stream}, System.Threading.CancellationToken)"/>, so an
        /// interrupted write never leaves a truncated or half-written file behind. An empty <paramref name="settings"/>
        /// still rewrites the file.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is <see langword="null"/>.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        internal static void SetValues(string configPath, IReadOnlyList<KeyValuePair<string, string>> settings)
        {
            if (string.IsNullOrWhiteSpace(configPath))
            {
                throw new ArgumentException("The configuration path cannot be null or empty.", nameof(configPath));
            }

            if (settings == null) throw new ArgumentNullException(nameof(settings));

            var root = File.Exists(configPath) ? JObject.Parse(File.ReadAllText(configPath)) : new JObject();

            foreach (var setting in settings)
            {
                // Configuration keys are case-insensitive, so a differently cased spelling is replaced, not shadowed
                var existing = root.Property(setting.Key, StringComparison.OrdinalIgnoreCase);
                if (existing != null)
                {
                    existing.Value = setting.Value;
                }
                else
                {
                    root[setting.Key] = setting.Value;
                }
            }

            var bytes = new UTF8Encoding(false).GetBytes(root.ToString(Newtonsoft.Json.Formatting.Indented));
            Helper.WriteFileAtomic(configPath, stream => stream.Write(bytes, 0, bytes.Length));
        }

        /// <summary>
        /// Sets a string key in the settings file of the running application, then in the settings file of the
        /// other application in the same directory (see <see cref="StartupCulture.GetSettingsFiles"/>), so both
        /// applications use the same value.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="key">The property name to set.</param>
        /// <param name="value">The string value to store.</param>
        /// <returns>
        /// One message per other settings file that could not be written, for the log: the file name and the text
        /// <see cref="StartupCulture.LogText"/> returns for the failure. Empty when every file was written.
        /// </returns>
        /// <remarks>
        /// The file of the running application is written first and its failure is thrown, exactly as
        /// <see cref="SetValues"/> throws it: nothing else is written then.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        internal static IReadOnlyList<string> SetValueInAll(string configPath, string key, string value)
        {
            var settings = new[] { new KeyValuePair<string, string>(key, value) };
            SetValues(configPath, settings);

            var failures = new List<string>();
            foreach (var other in StartupCulture.GetSettingsFiles(configPath).Skip(1))
            {
                try
                {
                    SetValues(other, settings);
                }
                catch (Exception ex)
                {
                    failures.Add($"{Path.GetFileName(other)}: {StartupCulture.LogText(ex)}");
                }
            }

            return failures;
        }
    }
}
