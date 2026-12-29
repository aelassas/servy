using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Servy.Core.Helpers;
using Servy.UI.Localization;
using System.IO;
using System.Text;

namespace Servy.UI
{
    /// <summary>
    /// Sets string and boolean keys in the JSON settings files of the Servy desktop applications
    /// (<c>appsettings.desktop.json</c> and <c>appsettings.manager.json</c>), keeping every other key, in one atomic
    /// replacement per file.
    /// </summary>
    /// <remarks>
    /// The one copy of the settings write used by <see cref="StartupCulture.WriteLanguage"/>,
    /// <see cref="StartupCulture.WriteLanguageToAll"/>, <see cref="Theming.ThemeManager.WriteTheme"/>,
    /// <see cref="Theming.ThemeManager.WriteThemeToAll"/>, <see cref="Services.InfoDialogSettings.WriteToAll"/>, the
    /// <c>PersistSetting</c> methods of both applications and their startup conversion of boolean settings stored as
    /// strings (<see cref="ConvertBooleanStrings"/>). A boolean setting is written as a JSON boolean
    /// (<c>true</c> / <c>false</c>), never as a string. The methods throw; whether a failure is thrown on or logged and
    /// swallowed is the caller's choice, and so is the log text.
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
            SetTokens(configPath, settings?.Select(s => new KeyValuePair<string, JToken>(s.Key, s.Value)).ToList());
        }

        /// <summary>
        /// Sets string keys and boolean keys in a JSON settings file, replacing a differently cased spelling of a key,
        /// and writes the result in one atomic replacement, so either every key is saved or none is.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="settings">The property names to set, each with the string value to store, in the order they are set.</param>
        /// <param name="booleanSettings">The property names to set as JSON booleans (<c>true</c> / <c>false</c>), set after <paramref name="settings"/>.</param>
        /// <remarks>
        /// Written exactly as <see cref="SetValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> writes its
        /// keys, in a single replacement of the file, so a string key and a boolean key that must agree never diverge.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> or <paramref name="booleanSettings"/> is <see langword="null"/>.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        internal static void SetValues(
            string configPath,
            IReadOnlyList<KeyValuePair<string, string>> settings,
            IReadOnlyList<KeyValuePair<string, bool>> booleanSettings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (booleanSettings == null) throw new ArgumentNullException(nameof(booleanSettings));

            SetTokens(configPath, settings.Select(s => new KeyValuePair<string, JToken>(s.Key, s.Value))
                .Concat(booleanSettings.Select(s => new KeyValuePair<string, JToken>(s.Key, new JValue(s.Value))))
                .ToList());
        }

        /// <summary>
        /// Sets a boolean key in a JSON settings file as a JSON boolean (<c>true</c> / <c>false</c>), replacing a
        /// differently cased spelling of the key, and writes the result in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="key">The property name to set.</param>
        /// <param name="value">The boolean value to store.</param>
        /// <remarks>
        /// Written exactly as <see cref="SetValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> writes a string key; a value stored as the string
        /// <c>"true"</c> or <c>"false"</c> is replaced by the JSON boolean.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        internal static void SetBooleanValue(string configPath, string key, bool value)
        {
            SetTokens(configPath, new[] { new KeyValuePair<string, JToken>(key, new JValue(value)) });
        }

        /// <summary>
        /// Rewrites the given keys of a JSON settings file as JSON booleans where they are stored as the strings
        /// <c>"true"</c> or <c>"false"</c> (in any casing and with surrounding whitespace), as earlier versions wrote
        /// them, keeping every other key, in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <param name="keys">The property names to convert, matched without regard to case.</param>
        /// <returns>
        /// The keys that were converted, as spelled in the file. Empty when the file is missing or no key needed
        /// converting; the file is then neither created nor rewritten.
        /// </returns>
        /// <remarks>
        /// A key that is missing, already a JSON boolean, or holds any other value is left as it is. The file is
        /// written as <see cref="SetValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> writes it.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="keys"/> is <see langword="null"/>.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        internal static IReadOnlyList<string> ConvertBooleanStrings(string configPath, IReadOnlyCollection<string> keys)
        {
            if (string.IsNullOrWhiteSpace(configPath))
            {
                throw new ArgumentException("The configuration path cannot be null or empty.", nameof(configPath));
            }

            if (keys == null) throw new ArgumentNullException(nameof(keys));

            var converted = new List<string>();
            if (!File.Exists(configPath))
            {
                return converted;
            }

            var root = Read(configPath);
            foreach (var key in keys)
            {
                var property = root.Property(key, StringComparison.OrdinalIgnoreCase);
                if (property != null && property.Value.Type == JTokenType.String
                    && bool.TryParse(property.Value.ToString().Trim(), out var parsed))
                {
                    property.Value = new JValue(parsed);
                    converted.Add(property.Name);
                }
            }

            if (converted.Count == 0)
            {
                return converted;
            }

            Write(configPath, root);
            return converted;
        }

        /// <summary>
        /// Sets keys in a JSON settings file to the given JSON values, replacing a differently cased spelling of a
        /// key, and writes the result in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="settings">The property names to set, each with the JSON value to store, in the order they are set.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is <see langword="null"/>.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        private static void SetTokens(string configPath, IReadOnlyList<KeyValuePair<string, JToken>>? settings)
        {
            if (string.IsNullOrWhiteSpace(configPath))
            {
                throw new ArgumentException("The configuration path cannot be null or empty.", nameof(configPath));
            }

            if (settings == null) throw new ArgumentNullException(nameof(settings));

            var root = File.Exists(configPath) ? Read(configPath) : new JObject();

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

            Write(configPath, root);
        }

        /// <summary>
        /// Reads a settings document with date parsing turned off, so a string that looks like a date (an ISO 8601
        /// timestamp, for example) is kept exactly as written, offset and precision included, when the document is
        /// written back.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <returns>The settings document.</returns>
        /// <remarks>
        /// The shared reader of <see cref="ConvertBooleanStrings"/> and <see cref="SetTokens"/>. As
        /// <see cref="JObject.Parse(string)"/> does, it rejects any content after the JSON object other than comments.
        /// </remarks>
        /// <exception cref="JsonException">Thrown when the file is not a valid JSON object.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read.</exception>
        private static JObject Read(string configPath)
        {
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(configPath)))
            {
                DateParseHandling = DateParseHandling.None,
            };

            var root = JObject.Load(reader);
            while (reader.Read())
            {
                // Any content after the object other than a comment throws in the reader
            }

            return root;
        }

        /// <summary>
        /// Writes a settings document as indented UTF-8 without a byte order mark, in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <param name="root">The settings document to write.</param>
        /// <exception cref="IOException">Thrown when the file cannot be replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be replaced.</exception>
        private static void Write(string configPath, JObject root)
        {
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
        /// <see cref="SetValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> throws it: nothing else is written then.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        internal static IReadOnlyList<string> SetValueInAll(string configPath, string key, string value)
        {
            return SetTokenInAll(configPath, key, value);
        }

        /// <summary>
        /// Sets a boolean key, as a JSON boolean (<c>true</c> / <c>false</c>), in the settings file of the running
        /// application, then in the settings file of the other application in the same directory, exactly as
        /// <see cref="SetValueInAll"/> sets a string key.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="key">The property name to set.</param>
        /// <param name="value">The boolean value to store.</param>
        /// <returns>
        /// One message per other settings file that could not be written, for the log, as <see cref="SetValueInAll"/>
        /// returns them. Empty when every file was written.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        internal static IReadOnlyList<string> SetBooleanValueInAll(string configPath, string key, bool value)
        {
            return SetTokenInAll(configPath, key, new JValue(value));
        }

        /// <summary>
        /// Sets a key to a JSON value in the settings file of the running application, then in the settings file of
        /// the other application in the same directory; the shared body of <see cref="SetValueInAll"/> and
        /// <see cref="SetBooleanValueInAll"/>.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="key">The property name to set.</param>
        /// <param name="value">The JSON value to store.</param>
        /// <returns>One message per other settings file that could not be written, for the log.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        private static IReadOnlyList<string> SetTokenInAll(string configPath, string key, JToken value)
        {
            var settings = new[] { new KeyValuePair<string, JToken>(key, value) };
            SetTokens(configPath, settings);

            var failures = new List<string>();
            foreach (var other in StartupCulture.GetSettingsFiles(configPath).Skip(1))
            {
                try
                {
                    SetTokens(other, settings);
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
