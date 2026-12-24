using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Servy.UI.Localization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Servy.UI.Theming
{
    /// <summary>
    /// Reads, stores and applies the color theme of the Servy applications.
    /// </summary>
    public static class ThemeManager
    {
        /// <summary>The settings key holding the selected theme.</summary>
        public const string ThemeSettingKey = "Theme";

        private const string LightDictionarySource = "pack://application:,,,/Servy.UI;component/Theming/ThemeLight.xaml";
        private const string DarkDictionarySource = "pack://application:,,,/Servy.UI;component/Theming/ThemeDark.xaml";

        private static Application? _application;
        private static AppTheme _requestedTheme = AppTheme.System;
        private static ResourceDictionary? _activeDictionary;
        private static bool _systemEventsAttached;
        private static Application? _appliedApplication;
        private static AppTheme? _appliedEffectiveTheme;
        private static bool _appliedHighContrast;

        /// <summary>
        /// The system colors the applied high-contrast palette was built from, in the order of <see cref="_highContrastBrushesReader"/>.
        /// Empty while no high-contrast palette is applied.
        /// </summary>
        private static Color[] _appliedHighContrastColors = Array.Empty<Color>();

        /// <summary>
        /// Reads whether Windows High Contrast is on. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over <see cref="SystemParameters.HighContrast"/>: the production value returns that property unchanged.
        /// </remarks>
        private static Func<bool> _highContrastReader = () => SystemParameters.HighContrast;

        /// <summary>
        /// Reads the system brushes whose colors tell one contrast theme from another. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over <see cref="SystemColors"/>: the production value returns every system brush <see cref="CreateHighContrastDictionary"/>
        /// uses, once. A system color added there must be added here too.
        /// </remarks>
        private static Func<SolidColorBrush[]> _highContrastBrushesReader = () => new[]
        {
            SystemColors.WindowBrush,
            SystemColors.WindowTextBrush,
            SystemColors.ControlBrush,
            SystemColors.ControlTextBrush,
            SystemColors.ControlDarkBrush,
            SystemColors.ControlLightBrush,
            SystemColors.GrayTextBrush,
            SystemColors.HighlightBrush,
            SystemColors.HighlightTextBrush,
            SystemColors.HotTrackBrush,
            SystemColors.MenuBarBrush,
        };

        /// <summary>
        /// Opens the Windows personalization key that holds <c>AppsUseLightTheme</c>, or returns <see langword="null"/> when
        /// it does not exist. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over <see cref="RegistryKey.OpenSubKey(string)"/> on <see cref="Registry.CurrentUser"/>: the production value
        /// forwards that call unchanged, and the caller still reads the value and disposes the key.
        /// </remarks>
        private static Func<RegistryKey?> _personalizeKeyOpener = () => Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

        /// <summary>
        /// Subscribes a handler to <see cref="SystemEvents.UserPreferenceChanged"/>. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over the <see cref="SystemEvents.UserPreferenceChanged"/> <c>add</c> accessor: the production value forwards the
        /// handler to it unchanged.
        /// </remarks>
        private static Action<UserPreferenceChangedEventHandler> _userPreferenceChangedSubscriber = handler => SystemEvents.UserPreferenceChanged += handler;

        /// <summary>
        /// Unsubscribes a handler from <see cref="SystemEvents.UserPreferenceChanged"/>. Replaced by tests through <c>TestReflection</c>.
        /// </summary>
        /// <remarks>
        /// Seam over the <see cref="SystemEvents.UserPreferenceChanged"/> <c>remove</c> accessor: the production value forwards the
        /// handler to it unchanged.
        /// </remarks>
        private static Action<UserPreferenceChangedEventHandler> _userPreferenceChangedUnsubscriber = handler => SystemEvents.UserPreferenceChanged -= handler;

        /// <summary>
        /// Gets the unknown value encountered by the last <see cref="ReadTheme(string)"/> call, or
        /// <see langword="null"/> when the stored value was accepted or absent.
        /// </summary>
        public static string? LastUnknownValue { get; private set; }

        /// <summary>
        /// Parses a stored theme value. Missing or unknown values fall back to <see cref="AppTheme.System"/>.
        /// </summary>
        /// <param name="value">The stored value: <c>system</c>, <c>light</c> or <c>dark</c>, in any casing and with surrounding whitespace.</param>
        /// <returns>The parsed theme; <see cref="AppTheme.System"/> for a missing, blank or unknown value.</returns>
        public static AppTheme Parse(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return AppTheme.System;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "light":
                    return AppTheme.Light;
                case "dark":
                    return AppTheme.Dark;
                case "system":
                    return AppTheme.System;
                default:
                    return AppTheme.System;
            }
        }

        /// <summary>
        /// Serializes a theme for the settings file.
        /// </summary>
        /// <param name="theme">The theme to serialize.</param>
        /// <returns><c>light</c>, <c>dark</c>, or <c>system</c> for any other value.</returns>
        public static string Serialize(AppTheme theme)
        {
            return theme switch
            {
                AppTheme.Light => "light",
                AppTheme.Dark => "dark",
                _ => "system"
            };
        }

        /// <summary>
        /// Reads the theme stored in a settings file. Never throws; a missing or invalid value yields
        /// <see cref="AppTheme.System"/>.
        /// </summary>
        /// <param name="configPath">The full path of the settings file.</param>
        /// <returns>
        /// The stored theme. A missing or unreadable file, a missing key and an unsupported value all yield
        /// <see cref="AppTheme.System"/>; an unsupported value is also kept in <see cref="LastUnknownValue"/>.
        /// </returns>
        public static AppTheme ReadTheme(string configPath)
        {
            LastUnknownValue = null;

            try
            {
                if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                {
                    return AppTheme.System;
                }

                var root = JObject.Parse(File.ReadAllText(configPath));
                var token = root.GetValue(ThemeSettingKey, StringComparison.OrdinalIgnoreCase);
                if (token == null || token.Type == JTokenType.Null)
                {
                    return AppTheme.System;
                }

                if (token.Type != JTokenType.String)
                {
                    LastUnknownValue = token.ToString();
                    return AppTheme.System;
                }

                var raw = token.ToString();
                if (!string.IsNullOrWhiteSpace(raw) &&
                    !raw.Trim().Equals("system", StringComparison.OrdinalIgnoreCase) &&
                    !raw.Trim().Equals("light", StringComparison.OrdinalIgnoreCase) &&
                    !raw.Trim().Equals("dark", StringComparison.OrdinalIgnoreCase))
                {
                    LastUnknownValue = raw;
                }

                return Parse(raw);
            }
            catch (Exception)
            {
                return AppTheme.System;
            }
        }

        /// <summary>
        /// Stores the theme in a settings file, keeping every other key, in one atomic replacement.
        /// </summary>
        /// <param name="configPath">The full path of the settings file; it is created when missing.</param>
        /// <param name="theme">The theme to store.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the existing file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the file cannot be read or replaced.</exception>
        public static void WriteTheme(string configPath, AppTheme theme)
        {
            SettingsFile.SetValues(configPath, new[] { new KeyValuePair<string, string>(ThemeSettingKey, Serialize(theme)) });
        }

        /// <summary>
        /// Stores the theme in the running application's settings file and in the settings file of the other
        /// application in the same directory, so both applications use the same theme.
        /// </summary>
        /// <param name="configPath">The full path of the settings file of the running application.</param>
        /// <param name="theme">The theme to store.</param>
        /// <returns>
        /// One message per other settings file that could not be written, for the log. Empty when every file was
        /// written. The file of the running application is written first and its failure is thrown.
        /// </returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configPath"/> is null or blank.</exception>
        /// <exception cref="Newtonsoft.Json.JsonException">Thrown when the running application's file is not valid JSON; it is left untouched.</exception>
        /// <exception cref="IOException">Thrown when the running application's file cannot be read or replaced.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when the running application's file cannot be read or replaced.</exception>
        public static IReadOnlyList<string> WriteThemeToAll(string configPath, AppTheme theme)
        {
            return SettingsFile.SetValueInAll(configPath, ThemeSettingKey, Serialize(theme));
        }

        /// <summary>
        /// Applies the Fluent theme and the shared Servy palette to the application before any window is shown.
        /// </summary>
        /// <param name="app">The application whose theme mode and resources are set.</param>
        /// <param name="theme">The requested theme. In Windows High Contrast the high-contrast palette is applied instead.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="app"/> is <see langword="null"/>.</exception>
        public static void Apply(Application app, AppTheme theme)
        {
            if (app == null) throw new ArgumentNullException(nameof(app));

            _requestedTheme = theme;

            // WPF0001: the ThemeMode API is marked experimental in WPF.
#pragma warning disable WPF0001
            app.ThemeMode = theme switch
            {
                AppTheme.Light => ThemeMode.Light,
                AppTheme.Dark => ThemeMode.Dark,
                _ => ThemeMode.System
            };
#pragma warning restore WPF0001

            var useHighContrast = _highContrastReader();
            var effective = useHighContrast ? AppTheme.Light : ResolveEffectiveTheme(theme);
            ApplyPalette(app, effective, useHighContrast);

            _application = app;
            AttachSystemEvents(app);
        }

        /// <summary>
        /// Logs an invalid stored theme value once the logger is configured.
        /// </summary>
        /// <param name="value">The unsupported value read from the settings file; nothing is logged when it is null or blank.</param>
        public static void LogUnknownValue(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Core.Logging.Logger.Warn($"Ignored {ThemeSettingKey} value '{value}': supported values are system, light and dark.");
            }
        }

        private static AppTheme ResolveEffectiveTheme(AppTheme theme)
        {
            if (theme != AppTheme.System)
            {
                return theme;
            }

            try
            {
                using var key = _personalizeKeyOpener();
                if (key?.GetValue("AppsUseLightTheme") is int value)
                {
                    return value == 0 ? AppTheme.Dark : AppTheme.Light;
                }
            }
            catch
            {
                // Fall back to light when the Windows personalization key cannot be read.
            }

            return AppTheme.Light;
        }

        private static void ApplyPalette(Application app, AppTheme effective, bool highContrast)
        {
            // The high-contrast palette is a snapshot of the system colors, so another contrast theme needs a new one.
            var highContrastColors = highContrast
                ? _highContrastBrushesReader().Select(brush => brush.Color).ToArray()
                : Array.Empty<Color>();

            if (ReferenceEquals(_appliedApplication, app) &&
                _appliedEffectiveTheme == effective &&
                _appliedHighContrast == highContrast &&
                _appliedHighContrastColors.SequenceEqual(highContrastColors))
            {
                return;
            }

            var dictionary = highContrast
                ? CreateHighContrastDictionary()
                : new ResourceDictionary
                {
                    Source = new Uri(effective == AppTheme.Dark ? DarkDictionarySource : LightDictionarySource, UriKind.Absolute)
                };

            ReplaceThemeDictionary(app, dictionary);
            _activeDictionary = dictionary;
            _appliedApplication = app;
            _appliedEffectiveTheme = effective;
            _appliedHighContrast = highContrast;
            _appliedHighContrastColors = highContrastColors;
        }

        private static void ReplaceThemeDictionary(Application app, ResourceDictionary dictionary)
        {
            var merged = app.Resources.MergedDictionaries;
            var previous = merged.FirstOrDefault(IsThemeDictionary) ?? _activeDictionary;

            if (previous != null)
            {
                merged.Remove(previous);
            }

            merged.Insert(0, dictionary);
        }

        private static bool IsThemeDictionary(ResourceDictionary dictionary)
        {
            var source = dictionary.Source?.ToString() ?? string.Empty;
            return source.Contains("Servy.UI;component/Theming/Theme", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns the dependency status colors of the high-contrast palette for a background. The system colors of a
        /// contrast theme have no four distinct status colors, so one of two fixed sets is picked: light colors on a dark
        /// background and dark colors on a light one.
        /// </summary>
        /// <param name="background">The opaque background color the statuses are drawn on.</param>
        /// <returns>The colors of a running, stopped, cyclic and unavailable dependency.</returns>
        /// <remarks>
        /// Every color keeps a contrast ratio of at least 4.5:1 on the window color of the Aquatic, Desert, Dusk and Night Sky
        /// contrast themes. Running and stopped share one glyph, so they also differ in brightness, not only in hue.
        /// </remarks>
        internal static (Color Running, Color Stopped, Color Cycle, Color Unavailable) GetHighContrastStatusColors(Color background)
        {
            // The relative luminance at which black and white text have the same WCAG contrast ratio.
            const double equalContrastLuminance = 0.179;

            var luminance = 0.2126 * background.ScR + 0.7152 * background.ScG + 0.0722 * background.ScB;

            return luminance < equalContrastLuminance
                ? (Color.FromRgb(0x66, 0xE5, 0x9A), Color.FromRgb(0xFF, 0x6B, 0x6B), Color.FromRgb(0xFF, 0xE0, 0x66), Color.FromRgb(0xFF, 0xA6, 0x4D))
                : (Color.FromRgb(0x00, 0x57, 0x2B), Color.FromRgb(0xC6, 0x28, 0x28), Color.FromRgb(0x5F, 0x4A, 0x00), Color.FromRgb(0x8F, 0x3A, 0x00));
        }

        /// <summary>
        /// Creates a frozen brush, like the <see cref="SystemColors"/> brushes of the high-contrast palette.
        /// </summary>
        /// <param name="color">The color of the brush.</param>
        /// <returns>The frozen brush.</returns>
        private static SolidColorBrush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static ResourceDictionary CreateHighContrastDictionary()
        {
            // Read from the brush used as PanelBackgroundBrush below, so the status colors always match that background.
            var statusColors = GetHighContrastStatusColors(SystemColors.WindowBrush.Color);

            var dictionary = new ResourceDictionary
            {
                ["WindowBackgroundBrush"] = SystemColors.WindowBrush,
                ["PanelBackgroundBrush"] = SystemColors.WindowBrush,
                ["AccentBrush"] = SystemColors.HighlightBrush,
                ["AccentHoverBrush"] = SystemColors.HotTrackBrush,
                ["AccentPressedBrush"] = SystemColors.HighlightBrush,
                ["AccentTextBrush"] = SystemColors.HighlightBrush,
                ["OnAccentTextBrush"] = SystemColors.HighlightTextBrush,
                ["SelectionHighlightTextBrush"] = SystemColors.HighlightTextBrush,
                ["ControlBorderBrush"] = SystemColors.ControlDarkBrush,
                ["ControlBorderIdleOpacity"] = 1.0,
                ["ControlBorderHoverOpacity"] = 1.0,
                ["ColumnHeaderDividerOpacity"] = 1.0,
                ["MenuDividerOpacity"] = 1.0,
                ["RowHoverBrush"] = SystemColors.ControlBrush,
                ["CheckedRowBackgroundBrush"] = SystemColors.ControlBrush,
                ["GraphGridBrush"] = Brushes.Transparent,
                ["MenuGutterBrush"] = Brushes.Transparent,
                ["PrimaryTextBrush"] = SystemColors.WindowTextBrush,
                ["SecondaryTextBrush"] = SystemColors.GrayTextBrush,
                ["ErrorTextBrush"] = SystemColors.WindowTextBrush,
                ["SeparatorBrush"] = SystemColors.ControlDarkBrush,
                ["PidBadgeBackgroundBrush"] = SystemColors.ControlBrush,
                ["MenuBarBackgroundBrush"] = SystemColors.MenuBarBrush,
                ["TabItemBackgroundBrush"] = SystemColors.ControlBrush,
                ["TabItemBorderBrush"] = SystemColors.ControlDarkBrush,
                ["TabItemHoverBackgroundBrush"] = SystemColors.HotTrackBrush,
                ["TabItemHoverForegroundBrush"] = SystemColors.HighlightTextBrush,
                ["ProgressTrackBackgroundBrush"] = SystemColors.ControlBrush,
                ["ProgressTrackBorderBrush"] = SystemColors.ControlDarkBrush,
                ["GraphStrokeBrush"] = SystemColors.HighlightBrush,
                ["GraphFillBrush"] = SystemColors.HighlightBrush,
                ["GraphBorderBrush"] = SystemColors.ControlDarkBrush,
                ["GraphGridPenBrush"] = SystemColors.ControlLightBrush,
                ["GraphBackgroundBrush"] = SystemColors.WindowBrush,
                ["DependencyCycleBrush"] = CreateFrozenBrush(statusColors.Cycle),
                ["DependencyUnavailableBrush"] = CreateFrozenBrush(statusColors.Unavailable),
                ["DependencyRunningBrush"] = CreateFrozenBrush(statusColors.Running),
                ["DependencyStoppedBrush"] = CreateFrozenBrush(statusColors.Stopped),
                ["SelectionHighlightColor"] = SystemColors.HighlightColor,
                ["SelectionHighlightTextColor"] = SystemColors.HighlightTextColor,
                ["ConsoleBackgroundBrush"] = SystemColors.WindowBrush,
                ["ConsoleToolbarBackgroundBrush"] = SystemColors.ControlBrush,
                ["ConsoleInputBackgroundBrush"] = SystemColors.WindowBrush,
                ["ConsoleInputBorderBrush"] = SystemColors.GrayTextBrush,
                ["ConsoleInputHoverBorderBrush"] = SystemColors.HotTrackBrush,
                ["ConsoleInputFocusBorderBrush"] = SystemColors.WindowTextBrush,
                ["ConsoleScrollBarHoverBrush"] = SystemColors.HotTrackBrush,
                ["ConsoleTextBrush"] = SystemColors.WindowTextBrush,
                ["ConsoleMutedTextBrush"] = SystemColors.GrayTextBrush,
                ["ConsoleErrorBackgroundBrush"] = SystemColors.ControlBrush,
                ["ConsoleErrorTextBrush"] = SystemColors.ControlTextBrush,
                ["ConsoleSelectionBackgroundBrush"] = SystemColors.HighlightBrush,
                ["ConsoleHoverBackgroundBrush"] = SystemColors.ControlBrush,
                ["SplitterBrush"] = SystemColors.ControlDarkBrush,
            };

            return dictionary;
        }

        private static void AttachSystemEvents(Application app)
        {
            if (_systemEventsAttached)
            {
                return;
            }

            _userPreferenceChangedSubscriber(OnUserPreferenceChanged);
            _systemEventsAttached = true;

            app.Exit += (_, _) =>
            {
                if (_systemEventsAttached)
                {
                    _userPreferenceChangedUnsubscriber(OnUserPreferenceChanged);
                    _systemEventsAttached = false;
                }

                if (ReferenceEquals(_application, app))
                {
                    _application = null;
                    _activeDictionary = null;
                    _appliedApplication = null;
                    _appliedEffectiveTheme = null;
                    _appliedHighContrast = false;
                    _appliedHighContrastColors = Array.Empty<Color>();
                }
            };
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General &&
                e.Category != UserPreferenceCategory.Color &&
                e.Category != UserPreferenceCategory.VisualStyle)
            {
                return;
            }

            var app = _application;
            if (app == null)
            {
                return;
            }

            app.Dispatcher.BeginInvoke(() =>
            {
                var highContrast = _highContrastReader();
                var effective = highContrast ? AppTheme.Light : ResolveEffectiveTheme(_requestedTheme);
                ApplyPalette(app, effective, highContrast);
            });
        }
    }
}
