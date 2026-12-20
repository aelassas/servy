using System.Globalization;

namespace Servy.UI.Localization
{
    /// <summary>
    /// What <see cref="StartupCulture.Apply(string, IEnumerable{string}, System.Globalization.CultureInfo)"/> selected and what it could not do.
    /// </summary>
    public sealed class StartupCultureResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StartupCultureResult"/> class.
        /// </summary>
        /// <param name="language">The selected language.</param>
        /// <param name="culture">The UI culture that was applied, or <see langword="null"/> when it was left as Windows set it.</param>
        /// <param name="rejectedArgument">The unsupported <c>--lang</c> value that was ignored, or <see langword="null"/>.</param>
        /// <param name="syncError">Why the <c>--lang</c> value could not be written to every settings file that shares the language, or <see langword="null"/>.</param>
        /// <param name="rejectedSetting">The unsupported <c>Language</c> value of the settings file that was ignored, or <see langword="null"/>.</param>
        public StartupCultureResult(AppLanguage language, CultureInfo? culture, string? rejectedArgument, string? syncError, string? rejectedSetting = null)
        {
            Language = language;
            Culture = culture;
            RejectedArgument = rejectedArgument;
            SyncError = syncError;
            RejectedSetting = rejectedSetting;
        }

        /// <summary>Gets the selected language.</summary>
        public AppLanguage Language { get; }

        /// <summary>Gets the UI culture that was applied, or <see langword="null"/> when it was left as Windows set it.</summary>
        public CultureInfo? Culture { get; }

        /// <summary>Gets the unsupported <c>--lang</c> value that was ignored, or <see langword="null"/>.</summary>
        public string? RejectedArgument { get; }

        /// <summary>Gets why the <c>--lang</c> value could not be written to every settings file that shares the language, or <see langword="null"/>.</summary>
        public string? SyncError { get; }

        /// <summary>
        /// Gets the unsupported <c>Language</c> value of the settings file that was ignored, or <see langword="null"/>.
        /// It is not reported when a valid <c>--lang</c> value replaced the setting.
        /// </summary>
        public string? RejectedSetting { get; }
    }
}
