using Newtonsoft.Json.Linq;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Native;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;

namespace Servy.UI.Localization
{
    /// <summary>
    /// Selects the display language of a Servy application at start-up, from the <c>--lang</c> command-line
    /// option and the <c>Language</c> key of the application's settings file, and keeps the two in sync.
    /// </summary>
    /// <remarks>
    /// <see cref="Apply(string, IEnumerable{string}, CultureInfo)"/> switches only the UI culture, which is what resource
    /// lookups follow. <see cref="CultureInfo.CurrentCulture"/> stays the one Windows gave the process until
    /// <see cref="ApplyFormattingCulture(StartupCultureResult)"/> switches it to the selected language, so that dates
    /// (such as those of a <see cref="System.Windows.Controls.DatePicker"/>) follow it; the numbers and duration units the user interfaces format on
    /// purpose in the display language (<see cref="Helpers.Helper.FormatNumber"/>, <see cref="Helpers.Helper.FormatDuration"/>
    /// and <see cref="Helpers.UiProcessHelper"/>) follow the UI culture instead.
    /// </remarks>
    public static class StartupCulture
    {
        /// <summary>Set to 1 once the default <see cref="FrameworkElement.Language"/> has been overridden.</summary>
        private static int _defaultLanguageOverridden;

        /// <summary>The settings key holding the selected language.</summary>
        public const string LanguageSettingKey = "Language";

        /// <summary>The command-line option selecting the language, as <c>--lang zh-CN</c> or <c>--lang=zh-CN</c>.</summary>
        public const string LanguageArg = "--lang";

        /// <summary>
        /// The settings files of the applications that share the display language. They sit in the same directory,
        /// and a language change is written to all of them.
        /// </summary>
        public static readonly IReadOnlyList<string> SettingsFileNames = new[] { "appsettings.desktop.json", "appsettings.manager.json" };

        /// <summary>
        /// Gets the outcome of the last <see cref="Apply(string, IEnumerable{string}, CultureInfo)"/> call, or <see langword="null"/> before the first one.
        /// </summary>
        public static StartupCultureResult? Last { get; private set; }

        /// <summary>
        /// Selects the language and applies its UI culture to the calling thread and to the threads started later.
        /// </summary>
        /// <param name="configPath">The full path of the application's settings file.</param>
        /// <param name="args">The command-line arguments, without the executable path.</param>
        /// <param name="systemUiCulture">The Windows display language; defaults to <see cref="CultureInfo.CurrentUICulture"/>.</param>
        /// <returns>What was selected. The method never throws: a problem is reported in the result.</returns>
        /// <remarks>
        /// A valid <c>--lang</c> wins over the settings file and is written to the settings files of both
        /// applications (see <see cref="SettingsFileNames"/>), so the next start of either one without the option
        /// uses the same language. An unsupported <c>--lang</c> value is ignored. An unsupported <c>Language</c> value
        /// in the settings file is treated as <see cref="AppLanguage.System"/> and reported in
        /// <see cref="StartupCultureResult.RejectedSetting"/>, unless a valid <c>--lang</c> value replaces it.
        /// </remarks>
        public static StartupCultureResult Apply(string configPath, IEnumerable<string>? args, CultureInfo? systemUiCulture = null)
        {
            return Apply(configPath, args, systemUiCulture, ApplyUiCulture);
        }

        /// <summary>
        /// Selects the language and hands its UI culture to <paramref name="applyCulture"/>.
        /// </summary>
        /// <param name="configPath">The full path of the application's settings file.</param>
        /// <param name="args">The command-line arguments, without the executable path.</param>
        /// <param name="systemUiCulture">The Windows display language; <see langword="null"/> uses <see cref="CultureInfo.CurrentUICulture"/>.</param>
        /// <param name="applyCulture">Switches the UI culture; not called when the culture is left as Windows set it.</param>
        /// <returns>What was selected. The method never throws for a settings or argument problem: it is reported in the result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="applyCulture"/> is <see langword="null"/>.</exception>
        public static StartupCultureResult Apply(string configPath, IEnumerable<string>? args, CultureInfo? systemUiCulture, Action<CultureInfo> applyCulture)
        {
            if (applyCulture == null) throw new ArgumentNullException(nameof(applyCulture));

            var language = ReadLanguage(configPath, out var rejectedSetting);
            string? rejected = null;
            string? syncError = null;

            if (TryGetLanguageArg(args, out var value))
            {
                if (LocalizationCulture.TryParse(value, out var requested))
                {
                    if (GetSettingsFiles(configPath).Any(path => ReadLanguage(path, out var unsupported) != requested || unsupported != null))
                    {
                        try
                        {
                            var failures = WriteLanguageToAll(configPath, requested);
                            if (failures.Count > 0)
                            {
                                syncError = string.Join("; ", failures);
                            }
                        }
                        catch (Exception ex)
                        {
                            syncError = LogText(ex);
                        }
                    }

                    language = requested;
                    rejectedSetting = null;
                }
                else
                {
                    rejected = value ?? string.Empty;
                }
            }

            var culture = LocalizationCulture.Resolve(language, systemUiCulture ?? CultureInfo.CurrentUICulture);
            if (culture != null)
            {
                applyCulture(culture);
            }

            var result = new StartupCultureResult(language, culture, rejected, syncError, rejectedSetting);
            Last = result;
            return result;
        }

        /// <summary>
        /// Switches the UI culture of the calling thread and of the threads started later.
        /// <see cref="CultureInfo.CurrentCulture"/> is left alone.
        /// </summary>
        /// <param name="culture">The UI culture to apply.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="culture"/> is <see langword="null"/>.</exception>
        public static void ApplyUiCulture(CultureInfo culture)
        {
            if (culture == null) throw new ArgumentNullException(nameof(culture));

            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }

        /// <summary>
        /// Makes dates and other culture-dependent formatting follow the language selected at start-up: switches
        /// <see cref="CultureInfo.CurrentCulture"/> of the calling thread and of the threads started later, and the
        /// default <see cref="FrameworkElement.Language"/> of every WPF element, to the specific culture of that language.
        /// A WPF <see cref="System.Windows.Controls.DatePicker"/> formats its dates and names its months and days with
        /// <see cref="CultureInfo.CurrentCulture"/>, not with the UI culture.
        /// </summary>
        /// <param name="result">The outcome of <see cref="Apply(string, IEnumerable{string}, CultureInfo)"/>; <see langword="null"/> changes nothing.</param>
        /// <returns>The culture that was applied, or <see langword="null"/> when nothing was changed.</returns>
        /// <remarks>
        /// Nothing is changed for <see cref="AppLanguage.System"/> or when no UI culture was applied, so the Windows
        /// regional format, with the user's own changes to it, stays in effect. Call it once, from the application
        /// constructor, before the first WPF element is created.
        /// </remarks>
        public static CultureInfo? ApplyFormattingCulture(StartupCultureResult? result)
        {
            return ApplyFormattingCulture(result, OverrideDefaultLanguage);
        }

        /// <summary>
        /// Switches <see cref="CultureInfo.CurrentCulture"/> to the specific culture of the language selected at start-up
        /// and hands its <see cref="XmlLanguage"/> to <paramref name="overrideLanguage"/>.
        /// </summary>
        /// <param name="result">The outcome of <see cref="Apply(string, IEnumerable{string}, CultureInfo)"/>; <see langword="null"/> changes nothing.</param>
        /// <param name="overrideLanguage">Sets the default WPF language; not called when nothing is changed.</param>
        /// <returns>The culture that was applied, or <see langword="null"/> when nothing was changed.</returns>
        /// <remarks>
        /// The selected culture can be neutral (<c>en</c>, <c>fr</c>), which cannot format dates, so the specific
        /// culture .NET picks for it (<c>en-US</c>, <c>fr-FR</c>) is applied.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="overrideLanguage"/> is <see langword="null"/>.</exception>
        public static CultureInfo? ApplyFormattingCulture(StartupCultureResult? result, Action<XmlLanguage> overrideLanguage)
        {
            if (overrideLanguage == null) throw new ArgumentNullException(nameof(overrideLanguage));

            if (result == null)
            {
                return null;
            }

            if (result.Culture == null)
            {
                return null;
            }

            if (result.Language == AppLanguage.System)
            {
                return null;
            }

            var culture = CultureInfo.CreateSpecificCulture(result.Culture.Name);

            CultureInfo.CurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;

            overrideLanguage(XmlLanguage.GetLanguage(culture.IetfLanguageTag));

            return culture;
        }

        /// <summary>
        /// Makes <paramref name="language"/> the default <see cref="FrameworkElement.Language"/> of every WPF element.
        /// Only the first call has an effect: WPF refuses a second metadata override for the same type.
        /// </summary>
        /// <param name="language">The language to apply.</param>
        private static void OverrideDefaultLanguage(XmlLanguage language)
        {
            if (Interlocked.Exchange(ref _defaultLanguageOverridden, 1) != 0)
            {
                return;
            }

            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(language));
        }

        /// <summary>
        /// Writes what an <see cref="Apply(string, IEnumerable{string}, CultureInfo)"/> call could not do to the log.
        /// Called once the logger is configured, because the language is selected before that.
        /// </summary>
        /// <param name="result">The outcome to report; <see langword="null"/> reports nothing.</param>
        /// <param name="logger">The logger to write to; <see langword="null"/> uses the static <see cref="Logger"/>.</param>
        public static void LogOutcome(StartupCultureResult? result, IServyLogger? logger = null)
        {
            if (result == null)
            {
                return;
            }

            if (result.RejectedArgument != null)
            {
                Warn(logger, $"Ignored {LanguageArg} '{result.RejectedArgument}': supported values are {SupportedValues}.");
            }

            if (result.RejectedSetting != null)
            {
                Warn(logger, $"Ignored {LanguageSettingKey} value '{result.RejectedSetting}': supported values are {SupportedValues}.");
            }

            if (result.SyncError != null)
            {
                Warn(logger, $"Failed to save the {LanguageSettingKey} setting given with {LanguageArg} to every settings file: {result.SyncError}");
            }
        }

        /// <summary>
        /// Reads the language stored in a settings file.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <returns>
        /// The stored language. A missing or unreadable file, a missing key and an unsupported value all yield
        /// <see cref="AppLanguage.System"/>; the method never throws.
        /// </returns>
        public static AppLanguage ReadLanguage(string configPath)
        {
            return ReadLanguage(configPath, out _);
        }

        /// <summary>
        /// Reads the language stored in a settings file and reports a stored value that is not supported.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <param name="unsupportedValue">
        /// The stored value when it is not a supported language: a string <see cref="LocalizationCulture.TryParse"/>
        /// rejects, or a value that is not a string. <see langword="null"/> when the value is supported, blank, null or
        /// missing, or when the file is missing or unreadable.
        /// </param>
        /// <returns>
        /// The stored language. A missing or unreadable file, a missing key and an unsupported value all yield
        /// <see cref="AppLanguage.System"/>; the method never throws.
        /// </returns>
        public static AppLanguage ReadLanguage(string configPath, out string? unsupportedValue)
        {
            unsupportedValue = null;

            try
            {
                if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                {
                    return AppLanguage.System;
                }

                var root = JObject.Parse(File.ReadAllText(configPath));
                var token = root.GetValue(LanguageSettingKey, StringComparison.OrdinalIgnoreCase);
                if (token == null || token.Type == JTokenType.Null)
                {
                    return AppLanguage.System;
                }

                if (token.Type != JTokenType.String)
                {
                    unsupportedValue = token.ToString();
                    return AppLanguage.System;
                }

                var raw = token.ToString();
                if (LocalizationCulture.TryParse(raw, out var language))
                {
                    return language;
                }

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    unsupportedValue = raw;
                }

                return AppLanguage.System;
            }
            catch (Exception)
            {
                return AppLanguage.System;
            }
        }

        /// <summary>
        /// Stores the language in a settings file, keeping every other key, in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="language">The language to store.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        public static void WriteLanguage(string configPath, AppLanguage language)
        {
            SettingsFile.SetValues(configPath, new[] { new KeyValuePair<string, string>(LanguageSettingKey, LocalizationCulture.Serialize(language)) });
        }

        /// <summary>
        /// Lists the settings files a language change is written to: <paramref name="configPath"/> first, then
        /// the settings file of the other application in the same directory.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <returns>
        /// The files to keep in sync. Only <paramref name="configPath"/> when its name is not one of
        /// <see cref="SettingsFileNames"/>; empty when it is null or blank.
        /// </returns>
        public static IReadOnlyList<string> GetSettingsFiles(string configPath)
        {
            var files = new List<string>();
            if (string.IsNullOrWhiteSpace(configPath))
            {
                return files;
            }

            files.Add(configPath);

            var name = Path.GetFileName(configPath);
            if (SettingsFileNames.Any(known => known.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                var directory = Path.GetDirectoryName(configPath) ?? string.Empty;
                files.AddRange(SettingsFileNames
                    .Where(known => !known.Equals(name, StringComparison.OrdinalIgnoreCase))
                    .Select(known => Path.Combine(directory, known)));
            }

            return files;
        }

        /// <summary>
        /// Stores the language in the settings file of the running application and in the settings file of the
        /// other application, so both display the same language.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="language">The language to store.</param>
        /// <returns>
        /// One message per other settings file that could not be written, for the log: it uses the English text
        /// Servy.Core attaches to its exceptions. Empty when every file was written.
        /// </returns>
        /// <remarks>
        /// The file of the running application is written first and its failure is thrown, exactly as
        /// <see cref="WriteLanguage"/> throws it: nothing else is written then.
        /// </remarks>
        public static IReadOnlyList<string> WriteLanguageToAll(string configPath, AppLanguage language)
        {
            return SettingsFile.SetValueInAll(configPath, LanguageSettingKey, LocalizationCulture.Serialize(language));
        }

        /// <summary>
        /// Finds the <c>--lang</c> option in the command-line arguments.
        /// </summary>
        /// <param name="args">The command-line arguments.</param>
        /// <param name="value">The value given with the option; <see langword="null"/> when the option has none.</param>
        /// <returns><see langword="true"/> when the option is present, with or without a value.</returns>
        public static bool TryGetLanguageArg(IEnumerable<string>? args, out string? value)
        {
            value = null;
            if (args == null)
            {
                return false;
            }

            var list = args.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                var arg = list[i];
                if (arg == null)
                {
                    continue;
                }

                if (arg.Equals(LanguageArg, StringComparison.OrdinalIgnoreCase))
                {
                    value = i + 1 < list.Count ? list[i + 1] : null;
                    return true;
                }

                if (arg.StartsWith(LanguageArg + "=", StringComparison.OrdinalIgnoreCase))
                {
                    value = arg.Substring(LanguageArg.Length + 1);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns the command-line arguments without the <c>--lang</c> option and its value, so the positional
        /// arguments keep their places.
        /// </summary>
        /// <param name="args">The command-line arguments.</param>
        /// <returns>The remaining arguments, in their original order.</returns>
        public static IReadOnlyList<string> StripLanguageArg(IEnumerable<string>? args)
        {
            var remaining = new List<string>();
            if (args == null)
            {
                return remaining;
            }

            var skipValue = false;
            foreach (var arg in args)
            {
                if (skipValue)
                {
                    skipValue = false;
                    continue;
                }

                if (arg != null && arg.Equals(LanguageArg, StringComparison.OrdinalIgnoreCase))
                {
                    skipValue = true;
                    continue;
                }

                if (arg != null && arg.StartsWith(LanguageArg + "=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                remaining.Add(arg!);
            }

            return remaining;
        }

        /// <summary>
        /// Returns the text of an exception to write to the log: the English text that Servy.Core stores under
        /// <see cref="NativeMethodsHelpers.LogMessageDataKey"/>, or <see cref="Exception.Message"/> when there is none.
        /// </summary>
        /// <param name="ex">The exception to describe.</param>
        /// <returns>The English text of a Servy.Core message; otherwise the exception's own message.</returns>
        /// <remarks>
        /// The <see cref="Exception.Message"/> of a Servy.Core failure, such as the refusal of
        /// <see cref="Helper.WriteFileAtomic(string, Action{Stream}, System.Threading.CancellationToken)"/>, follows the
        /// display language; log entries stay in English.
        /// </remarks>
        internal static string LogText(Exception ex)
        {
            return ex.Data[NativeMethodsHelpers.LogMessageDataKey] as string ?? ex.Message;
        }

        /// <summary>
        /// Gets the language names a log warning lists as supported: the code of every <see cref="AppLanguage"/> value.
        /// </summary>
        private static string SupportedValues =>
            $"{LocalizationCulture.SystemCode}, {LocalizationCulture.EnglishCode}, {LocalizationCulture.ChineseSimplifiedCode}, "
            + $"{LocalizationCulture.FrenchCode}, {LocalizationCulture.GermanCode}, {LocalizationCulture.SpanishCode}, {LocalizationCulture.JapaneseCode}, "
            + $"{LocalizationCulture.ItalianCode}, {LocalizationCulture.PortuguesePortugalCode}, {LocalizationCulture.PortugueseBrazilCode}, {LocalizationCulture.KoreanCode} and {LocalizationCulture.TraditionalChineseCode}";

        private static void Warn(IServyLogger? logger, string message)
        {
            if (logger != null)
            {
                logger.Warn(message);
            }
            else
            {
                Logger.Warn(message);
            }
        }
    }
}
