using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Servy.Testing;
using Servy.UI.Theming;
using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

// WPF0001: the ThemeMode API is marked experimental in WPF.
#pragma warning disable WPF0001

namespace Servy.UI.UnitTests.Theming
{
    [Collection("StaticLogger")]
    public class ThemeManagerTests : IDisposable
    {
        /// <summary>The name of the registry value that Windows uses for the app light or dark mode.</summary>
        private const string AppsUseLightTheme = "AppsUseLightTheme";

        private readonly string _directory;
        private readonly string _configPath;

        /// <summary>A scratch key under <c>HKEY_CURRENT_USER</c> that stands in for the Windows personalization key.</summary>
        private readonly string _registryPath;

        /// <summary>The production High Contrast reader, restored in <see cref="Dispose"/>.</summary>
        private readonly Func<bool> _originalHighContrastReader;

        /// <summary>The production high-contrast system brushes reader, restored in <see cref="Dispose"/>.</summary>
        private readonly Func<SolidColorBrush[]> _originalHighContrastBrushesReader;

        /// <summary>The production personalization key opener, restored in <see cref="Dispose"/>.</summary>
        private readonly Func<RegistryKey?> _originalPersonalizeKeyOpener;

        /// <summary>The production <see cref="SystemEvents.UserPreferenceChanged"/> subscriber, restored in <see cref="Dispose"/>.</summary>
        private readonly Action<UserPreferenceChangedEventHandler> _originalSubscriber;

        /// <summary>The production <see cref="SystemEvents.UserPreferenceChanged"/> unsubscriber, restored in <see cref="Dispose"/>.</summary>
        private readonly Action<UserPreferenceChangedEventHandler> _originalUnsubscriber;

        /// <summary>The <see cref="ThemeManager"/> <c>_application</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly Application? _originalApplication;

        /// <summary>The <see cref="ThemeManager"/> <c>_requestedTheme</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly AppTheme _originalRequestedTheme;

        /// <summary>The <see cref="ThemeManager"/> <c>_activeDictionary</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly ResourceDictionary? _originalActiveDictionary;

        /// <summary>The <see cref="ThemeManager"/> <c>_systemEventsAttached</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly bool _originalSystemEventsAttached;

        /// <summary>The <see cref="ThemeManager"/> <c>_appliedApplication</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly Application? _originalAppliedApplication;

        /// <summary>The <see cref="ThemeManager"/> <c>_appliedEffectiveTheme</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly AppTheme? _originalAppliedEffectiveTheme;

        /// <summary>The <see cref="ThemeManager"/> <c>_appliedHighContrast</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly bool _originalAppliedHighContrast;

        /// <summary>The <see cref="ThemeManager"/> <c>_appliedHighContrastColors</c> value found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly Color[] _originalAppliedHighContrastColors;

        /// <summary>The <see cref="ThemeManager.LastUnknownValue"/> found before the test, restored in <see cref="Dispose"/>.</summary>
        private readonly string? _originalLastUnknownValue;

        /// <summary>Every handler <see cref="ThemeManager"/> subscribed through the fake subscriber.</summary>
        private readonly List<UserPreferenceChangedEventHandler> _subscribed = new List<UserPreferenceChangedEventHandler>();

        /// <summary>Every handler <see cref="ThemeManager"/> unsubscribed through the fake unsubscriber.</summary>
        private readonly List<UserPreferenceChangedEventHandler> _unsubscribed = new List<UserPreferenceChangedEventHandler>();

        /// <summary>The High Contrast state the fake reader returns.</summary>
        private bool _highContrast;

        /// <summary>The system colors of the contrast theme the fake brushes reader reports.</summary>
        private Color[] _contrastThemeColors = { Colors.Black, Colors.White };

        /// <summary>What the fake personalization key opener returns; no key by default.</summary>
        private Func<RegistryKey?> _openPersonalizeKey = () => null;

        /// <summary>How many times <see cref="ThemeManager"/> opened the personalization key.</summary>
        private int _personalizeKeyOpens;

        /// <summary>The shared test <see cref="Application"/>, once a test has asked for it.</summary>
        private Application? _app;

        /// <summary>The theme mode of <see cref="_app"/> before the test, restored in <see cref="Dispose"/>.</summary>
        private ThemeMode _originalThemeMode;

        /// <summary>The merged dictionaries of <see cref="_app"/> before the test, restored in <see cref="Dispose"/>.</summary>
        private ResourceDictionary[] _originalMergedDictionaries = Array.Empty<ResourceDictionary>();

        /// <summary>
        /// Creates the temporary directory, records the static state of <see cref="ThemeManager"/>, replaces its OS seams
        /// with fakes and starts every test from a theme manager that has applied nothing.
        /// </summary>
        public ThemeManagerTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ServyThemeManagerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _configPath = Path.Combine(_directory, "appsettings.desktop.json");
            _registryPath = @"Software\ServyThemeManagerTests_" + Guid.NewGuid().ToString("N");

            _originalHighContrastReader = TestReflection.GetFieldStatic<Func<bool>>(typeof(ThemeManager), "_highContrastReader");
            _originalHighContrastBrushesReader = TestReflection.GetFieldStatic<Func<SolidColorBrush[]>>(typeof(ThemeManager), "_highContrastBrushesReader");
            _originalPersonalizeKeyOpener = TestReflection.GetFieldStatic<Func<RegistryKey?>>(typeof(ThemeManager), "_personalizeKeyOpener");
            _originalSubscriber = TestReflection.GetFieldStatic<Action<UserPreferenceChangedEventHandler>>(typeof(ThemeManager), "_userPreferenceChangedSubscriber");
            _originalUnsubscriber = TestReflection.GetFieldStatic<Action<UserPreferenceChangedEventHandler>>(typeof(ThemeManager), "_userPreferenceChangedUnsubscriber");
            _originalApplication = TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_application");
            _originalRequestedTheme = TestReflection.GetFieldStatic<AppTheme>(typeof(ThemeManager), "_requestedTheme");
            _originalActiveDictionary = TestReflection.GetFieldStatic<ResourceDictionary?>(typeof(ThemeManager), "_activeDictionary");
            _originalSystemEventsAttached = TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_systemEventsAttached");
            _originalAppliedApplication = TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_appliedApplication");
            _originalAppliedEffectiveTheme = TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme");
            _originalAppliedHighContrast = TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast");
            _originalAppliedHighContrastColors = TestReflection.GetFieldStatic<Color[]>(typeof(ThemeManager), "_appliedHighContrastColors");
            _originalLastUnknownValue = ThemeManager.LastUnknownValue;

            TestReflection.SetFieldStatic(typeof(ThemeManager), "_highContrastReader", new Func<bool>(() => _highContrast));
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_highContrastBrushesReader", new Func<SolidColorBrush[]>(() => _contrastThemeColors.Select(color => new SolidColorBrush(color)).ToArray()));
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_personalizeKeyOpener", new Func<RegistryKey?>(() =>
            {
                _personalizeKeyOpens++;
                return _openPersonalizeKey();
            }));
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_userPreferenceChangedSubscriber", new Action<UserPreferenceChangedEventHandler>(_subscribed.Add));
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_userPreferenceChangedUnsubscriber", new Action<UserPreferenceChangedEventHandler>(_unsubscribed.Add));
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_application", null);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_requestedTheme", AppTheme.System);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_activeDictionary", null);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_systemEventsAttached", false);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedApplication", null);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedEffectiveTheme", null);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedHighContrast", false);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedHighContrastColors", Array.Empty<Color>());
        }

        /// <summary>
        /// Restores the shared test <see cref="Application"/>, the static state and the OS seams of <see cref="ThemeManager"/>,
        /// and deletes the scratch registry key and the temporary directory.
        /// </summary>
        public void Dispose()
        {
            var app = _app;
            if (app != null)
            {
                app.Dispatcher.Invoke(() =>
                {
                    app.ThemeMode = _originalThemeMode;
                    var merged = app.Resources.MergedDictionaries;
                    merged.Clear();
                    foreach (var dictionary in _originalMergedDictionaries)
                    {
                        merged.Add(dictionary);
                    }
                });
            }

            TestReflection.SetFieldStatic(typeof(ThemeManager), "_highContrastReader", _originalHighContrastReader);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_highContrastBrushesReader", _originalHighContrastBrushesReader);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_personalizeKeyOpener", _originalPersonalizeKeyOpener);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_userPreferenceChangedSubscriber", _originalSubscriber);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_userPreferenceChangedUnsubscriber", _originalUnsubscriber);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_application", _originalApplication);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_requestedTheme", _originalRequestedTheme);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_activeDictionary", _originalActiveDictionary);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_systemEventsAttached", _originalSystemEventsAttached);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedApplication", _originalAppliedApplication);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedEffectiveTheme", _originalAppliedEffectiveTheme);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedHighContrast", _originalAppliedHighContrast);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_appliedHighContrastColors", _originalAppliedHighContrastColors);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "<LastUnknownValue>k__BackingField", _originalLastUnknownValue);

            Registry.CurrentUser.DeleteSubKeyTree(_registryPath, throwOnMissingSubKey: false);

            try
            {
                Directory.Delete(_directory, true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary directory
            }
        }

        /// <summary>
        /// Returns the shared test <see cref="Application"/>, recording its theme mode and merged dictionaries the first time
        /// so that <see cref="Dispose"/> can restore them.
        /// </summary>
        /// <returns>The shared test application, which lives on its own STA thread.</returns>
        private Application UseApplication()
        {
            if (_app == null)
            {
                var app = Helper.EnsureApplication();
                app.Dispatcher.Invoke(() =>
                {
                    _originalThemeMode = app.ThemeMode;
                    _originalMergedDictionaries = app.Resources.MergedDictionaries.ToArray();
                });
                _app = app;
            }

            return _app;
        }

        /// <summary>
        /// Runs a function on the thread of the shared test <see cref="Application"/>.
        /// </summary>
        /// <typeparam name="T">The type of the result.</typeparam>
        /// <param name="func">The function to run.</param>
        /// <returns>The result of <paramref name="func"/>.</returns>
        private T OnApp<T>(Func<Application, T> func)
        {
            var app = UseApplication();
            return app.Dispatcher.Invoke(() => func(app));
        }

        /// <summary>
        /// Calls <see cref="ThemeManager.Apply(Application, AppTheme)"/> for the shared test <see cref="Application"/> on its thread.
        /// </summary>
        /// <param name="theme">The theme to apply.</param>
        private void Apply(AppTheme theme)
        {
            var app = UseApplication();
            app.Dispatcher.Invoke(() => ThemeManager.Apply(app, theme));
        }

        /// <summary>
        /// Returns the source of the first merged dictionary of the shared test <see cref="Application"/>.
        /// </summary>
        /// <returns>The source, or <see langword="null"/> for a dictionary built in code.</returns>
        private string? FirstMergedSource()
        {
            return OnApp(app => app.Resources.MergedDictionaries[0].Source?.ToString());
        }

        /// <summary>
        /// Raises the <see cref="Application.Exit"/> event of the shared test <see cref="Application"/> without shutting it down.
        /// </summary>
        private void RaiseExit()
        {
            var app = UseApplication();
            app.Dispatcher.Invoke(() => TestReflection.InvokeNonPublic(app, "OnExit", TestReflection.CreateInstance<ExitEventArgs>(0)));
        }

        /// <summary>
        /// Calls the handler <see cref="ThemeManager"/> subscribed, as <see cref="SystemEvents"/> would from its own thread, and
        /// waits until the shared test <see cref="Application"/> has run the work it queued.
        /// </summary>
        /// <param name="category">The category of the preference change.</param>
        private void RaiseUserPreferenceChanged(UserPreferenceCategory category)
        {
            var handler = Assert.Single(_subscribed);
            handler(this, new UserPreferenceChangedEventArgs(category));
            UseApplication().Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }

        [Theory]
        [InlineData(null, AppTheme.System)]
        [InlineData("", AppTheme.System)]
        [InlineData("   ", AppTheme.System)]
        [InlineData("system", AppTheme.System)]
        [InlineData("SYSTEM", AppTheme.System)]
        [InlineData(" Light ", AppTheme.Light)]
        [InlineData("DARK", AppTheme.Dark)]
        [InlineData("sepia", AppTheme.System)]
        public void Parse_ReturnsTheMatchingThemeAndFallsBackToSystem(string? value, AppTheme expected)
        {
            // Arrange & Act
            var actual = ThemeManager.Parse(value);

            // Assert
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(AppTheme.System, "system")]
        [InlineData(AppTheme.Light, "light")]
        [InlineData(AppTheme.Dark, "dark")]
        public void Serialize_RoundTripsThroughParse(AppTheme theme, string expected)
        {
            // Arrange & Act
            var serialized = ThemeManager.Serialize(theme);

            // Assert
            Assert.Equal(expected, serialized);
            Assert.Equal(theme, ThemeManager.Parse(serialized));
        }

        [Fact]
        public void ReadTheme_MissingFile_ReturnsSystem()
        {
            // Arrange & Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
        }

        [Theory]
        [InlineData("{\"Theme\": \"dark\"}", AppTheme.Dark)]
        [InlineData("{\"theme\": \"light\"}", AppTheme.Light)]
        [InlineData("{\"THEME\": \"System\"}", AppTheme.System)]
        [InlineData("{\"Theme\": \"sepia\"}", AppTheme.System)]
        [InlineData("{\"Theme\": 7}", AppTheme.System)]
        [InlineData("{\"LogLevel\": \"INFO\"}", AppTheme.System)]
        [InlineData("{ this is not json", AppTheme.System)]
        [InlineData("{\"Theme\": null}", AppTheme.System)]
        [InlineData("{\"Theme\": \"   \"}", AppTheme.System)]
        [InlineData("{\"Theme\": \" Dark \"}", AppTheme.Dark)]
        [InlineData("{\"Theme\": \"LIGHT\"}", AppTheme.Light)]
        public void ReadTheme_FileContent_ReadsTheKeyInAnyCasingAndNeverThrows(string content, AppTheme expected)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(expected, theme);
        }

        [Fact]
        public void ReadTheme_UnknownValue_RecordsItForTheWarningLog()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"Theme\": \"sepia\"}");

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Equal("sepia", ThemeManager.LastUnknownValue);
        }

        [Theory]
        [InlineData("{\"Theme\": 7}", "7")]
        [InlineData("{\"Theme\": true}", "True")]
        [InlineData("{\"Theme\": {}}", "{}")]
        public void ReadTheme_NonStringValue_RecordsItForTheWarningLog(string content, string expected)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Equal(expected, ThemeManager.LastUnknownValue);
        }

        [Theory]
        [InlineData("{\"Theme\": \"dark\"}")]
        [InlineData("{\"LogLevel\": \"INFO\"}")]
        [InlineData(null)]
        public void ReadTheme_AfterAnUnknownValue_AcceptedOrAbsentValueClearsLastUnknownValue(string? nextContent)
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"Theme\": \"sepia\"}");
            ThemeManager.ReadTheme(_configPath);
            Assert.Equal("sepia", ThemeManager.LastUnknownValue);
            if (nextContent == null)
            {
                File.Delete(_configPath);
            }
            else
            {
                File.WriteAllText(_configPath, nextContent);
            }

            // Act
            ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Null(ThemeManager.LastUnknownValue);
        }

        [Fact]
        public void WriteTheme_ExistingFile_StoresTheThemeKeepsOtherKeysAndLeavesNoStagingFile()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"DEBUG\", \"Theme\": \"light\"}");

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.Dark);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            Assert.Equal("dark", json.Value<string>("Theme"));
            Assert.Equal("DEBUG", json.Value<string>("LogLevel"));
            Assert.Equal(AppTheme.Dark, ThemeManager.ReadTheme(_configPath));
            Assert.Equal(new[] { _configPath }, Directory.GetFiles(_directory));
        }

        [Fact]
        public void WriteTheme_KeyStoredInAnotherCasing_ReplacesItInsteadOfAddingASecondKey()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"theme\": \"light\"}");

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.Dark);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            var property = Assert.Single(json.Properties(), property => property.Name.Equals("Theme", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("dark", property.Value.Value<string>());
        }

        [Fact]
        public void WriteTheme_ExistingFileIsNotValidJson_ThrowsAndLeavesTheFileAsItIs()
        {
            // Arrange
            const string torn = "{\"Theme\": \"li";
            File.WriteAllText(_configPath, torn);

            // Act & Assert
            Assert.ThrowsAny<Exception>(() => ThemeManager.WriteTheme(_configPath, AppTheme.Dark));
            Assert.Equal(torn, File.ReadAllText(_configPath));
        }

        [Fact]
        public void WriteThemeToAll_WritesBothApplicationsFilesAndKeepsTheirOtherKeys()
        {
            // Arrange
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");
            File.WriteAllText(managerPath, "{\"RefreshIntervalInSeconds\": 7}");

            // Act
            var failures = ThemeManager.WriteThemeToAll(_configPath, AppTheme.Dark);

            // Assert
            Assert.Empty(failures);
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("Theme"));
            Assert.Equal("INFO", JObject.Parse(File.ReadAllText(_configPath)).Value<string>("LogLevel"));
            Assert.Equal("dark", JObject.Parse(File.ReadAllText(managerPath)).Value<string>("Theme"));
            Assert.Equal(7, JObject.Parse(File.ReadAllText(managerPath)).Value<int>("RefreshIntervalInSeconds"));
        }

        [Fact]
        public void WriteThemeToAll_OtherApplicationsFileIsInvalid_StillStoresOwnThemeAndReportsFailure()
        {
            // Arrange
            var managerPath = Path.Combine(_directory, "appsettings.manager.json");
            File.WriteAllText(managerPath, "{ this is not json");

            // Act
            var failures = ThemeManager.WriteThemeToAll(_configPath, AppTheme.Light);

            // Assert
            Assert.Equal(AppTheme.Light, ThemeManager.ReadTheme(_configPath));
            Assert.Single(failures);
            Assert.StartsWith("appsettings.manager.json: ", failures[0]);
            Assert.Equal("{ this is not json", File.ReadAllText(managerPath));
        }

        /// <summary>
        /// Verifies that a missing, empty or blank settings path yields <see cref="AppTheme.System"/> and records no unknown value.
        /// </summary>
        /// <param name="configPath">The settings path.</param>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ReadTheme_BlankPath_ReturnsSystemAndRecordsNothing(string? configPath)
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"Theme\": \"sepia\"}");
            ThemeManager.ReadTheme(_configPath);

            // Act
            var theme = ThemeManager.ReadTheme(configPath!);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Null(ThemeManager.LastUnknownValue);
        }

        /// <summary>
        /// Verifies that an explicit JSON <c>null</c> and a blank string are treated as absent, not as unknown values.
        /// </summary>
        /// <param name="content">The settings file content.</param>
        [Theory]
        [InlineData("{\"Theme\": null}")]
        [InlineData("{\"Theme\": \"   \"}")]
        public void ReadTheme_NullOrBlankValue_RecordsNoUnknownValue(string content)
        {
            // Arrange
            File.WriteAllText(_configPath, content);

            // Act
            var theme = ThemeManager.ReadTheme(_configPath);

            // Assert
            Assert.Equal(AppTheme.System, theme);
            Assert.Null(ThemeManager.LastUnknownValue);
        }

        /// <summary>
        /// Verifies that a missing, empty or blank settings path is rejected with an <see cref="ArgumentException"/>.
        /// </summary>
        /// <param name="configPath">The settings path.</param>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void WriteTheme_BlankPath_ThrowsArgumentException(string? configPath)
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentException>(() => ThemeManager.WriteTheme(configPath!, AppTheme.Dark));

            // Assert
            Assert.Equal("configPath", ex.ParamName);
        }

        /// <summary>
        /// Verifies that a settings file that does not exist yet is created with the theme as its only key.
        /// </summary>
        [Fact]
        public void WriteTheme_MissingFile_CreatesItWithTheTheme()
        {
            // Arrange
            Assert.False(File.Exists(_configPath));

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.Light);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            var property = Assert.Single(json.Properties());
            Assert.Equal("Theme", property.Name);
            Assert.Equal("light", property.Value.Value<string>());
        }

        /// <summary>
        /// Verifies that a settings file without the theme key gets it added next to its other keys.
        /// </summary>
        [Fact]
        public void WriteTheme_ExistingFileWithoutTheKey_AddsTheKey()
        {
            // Arrange
            File.WriteAllText(_configPath, "{\"LogLevel\": \"INFO\"}");

            // Act
            ThemeManager.WriteTheme(_configPath, AppTheme.System);

            // Assert
            var json = JObject.Parse(File.ReadAllText(_configPath));
            Assert.Equal("system", json.Value<string>("Theme"));
            Assert.Equal("INFO", json.Value<string>("LogLevel"));
        }

        /// <summary>
        /// Verifies that a missing, empty or blank unknown value logs nothing.
        /// </summary>
        /// <param name="value">The unknown value.</param>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void LogUnknownValue_BlankValue_LogsNothing(string? value)
        {
            // Arrange & Act
            var log = LogCapture.Run(() => ThemeManager.LogUnknownValue(value));

            // Assert
            Assert.DoesNotContain("Ignored Theme value", log);
        }

        /// <summary>
        /// Verifies that an unknown value is logged as a warning that names the value and the supported values.
        /// </summary>
        [Fact]
        public void LogUnknownValue_Value_LogsAWarning()
        {
            // Arrange & Act
            var log = LogCapture.Run(() => ThemeManager.LogUnknownValue("sepia"));

            // Assert
            Assert.Contains("Ignored Theme value 'sepia': supported values are system, light and dark.", log);
        }

        /// <summary>
        /// Verifies that a <see langword="null"/> application is rejected before any state changes.
        /// </summary>
        [Fact]
        public void Apply_NullApplication_ThrowsArgumentNullException()
        {
            // Arrange & Act
            var ex = Assert.Throws<ArgumentNullException>(() => ThemeManager.Apply(null!, AppTheme.Dark));

            // Assert
            Assert.Equal("app", ex.ParamName);
            Assert.Empty(_subscribed);
        }

        /// <summary>
        /// Verifies that each theme sets the matching Fluent theme mode and inserts the matching Servy palette first, and that
        /// only <see cref="AppTheme.System"/> reads the Windows setting (no key here, so it resolves to light).
        /// </summary>
        /// <param name="theme">The requested theme.</param>
        /// <param name="themeMode">The expected <see cref="ThemeMode.Value"/>.</param>
        /// <param name="palette">The expected palette file.</param>
        [Theory]
        [InlineData(AppTheme.Light, "Light", "ThemeLight.xaml")]
        [InlineData(AppTheme.Dark, "Dark", "ThemeDark.xaml")]
        [InlineData(AppTheme.System, "System", "ThemeLight.xaml")]
        public void Apply_Theme_SetsTheThemeModeAndInsertsThePaletteFirst(AppTheme theme, string themeMode, string palette)
        {
            // Arrange & Act
            Apply(theme);

            // Assert
            Assert.Equal(themeMode, OnApp(app => app.ThemeMode.Value));
            Assert.EndsWith("/Servy.UI;component/Theming/" + palette, FirstMergedSource());
            Assert.Equal(theme == AppTheme.System ? 1 : 0, _personalizeKeyOpens);
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
            Assert.Same(OnApp(app => app.Resources.MergedDictionaries[0]), TestReflection.GetFieldStatic<ResourceDictionary?>(typeof(ThemeManager), "_activeDictionary"));
        }

        /// <summary>
        /// Verifies that with High Contrast on, every theme gets the palette built from the system colors, without reading the
        /// Windows light or dark setting.
        /// </summary>
        /// <param name="theme">The requested theme.</param>
        [Theory]
        [InlineData(AppTheme.Light)]
        [InlineData(AppTheme.Dark)]
        [InlineData(AppTheme.System)]
        public void Apply_HighContrast_InsertsTheSystemColorPaletteWhateverTheTheme(AppTheme theme)
        {
            // Arrange
            _highContrast = true;

            // Act
            Apply(theme);

            // Assert
            Assert.Null(FirstMergedSource());
            Assert.Equal(SystemColors.HighlightColor, OnApp(app => ((SolidColorBrush)app.Resources.MergedDictionaries[0]["AccentBrush"]).Color));
            Assert.True(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
            Assert.Equal(AppTheme.Light, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
            Assert.Equal(0, _personalizeKeyOpens);
        }

        /// <summary>
        /// Verifies that <see cref="AppTheme.System"/> follows the Windows <c>AppsUseLightTheme</c> value: 0 is dark, anything
        /// else is light.
        /// </summary>
        /// <param name="value">The <c>AppsUseLightTheme</c> DWORD.</param>
        /// <param name="expected">The expected effective theme.</param>
        [Theory]
        [InlineData(0, AppTheme.Dark)]
        [InlineData(1, AppTheme.Light)]
        public void Apply_SystemTheme_FollowsAppsUseLightTheme(int value, AppTheme expected)
        {
            // Arrange
            using (var key = Registry.CurrentUser.CreateSubKey(_registryPath))
            {
                key.SetValue(AppsUseLightTheme, value, RegistryValueKind.DWord);
            }

            _openPersonalizeKey = () => Registry.CurrentUser.OpenSubKey(_registryPath);

            // Act
            Apply(AppTheme.System);

            // Assert
            Assert.Equal(expected, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
            Assert.EndsWith(expected == AppTheme.Dark ? "ThemeDark.xaml" : "ThemeLight.xaml", FirstMergedSource());
            Assert.Equal(1, _personalizeKeyOpens);
        }

        /// <summary>
        /// Verifies that <see cref="AppTheme.System"/> falls back to light when the Windows setting is missing, is not a DWORD,
        /// or cannot be read.
        /// </summary>
        /// <param name="scenario">How the setting is unavailable.</param>
        [Theory]
        [InlineData("no-key")]
        [InlineData("no-value")]
        [InlineData("string-value")]
        [InlineData("open-throws")]
        public void Apply_SystemThemeWithoutAReadableSetting_FallsBackToLight(string scenario)
        {
            // Arrange
            using (var key = Registry.CurrentUser.CreateSubKey(_registryPath))
            {
                if (scenario == "string-value")
                {
                    key.SetValue(AppsUseLightTheme, "0", RegistryValueKind.String);
                }
            }

            _openPersonalizeKey = scenario switch
            {
                "no-key" => () => null,
                "open-throws" => () => throw new System.Security.SecurityException("Requested registry access is not allowed."),
                _ => () => Registry.CurrentUser.OpenSubKey(_registryPath)
            };

            // Act
            Apply(AppTheme.System);

            // Assert
            Assert.Equal(AppTheme.Light, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
            Assert.EndsWith("ThemeLight.xaml", FirstMergedSource());
            Assert.Equal(1, _personalizeKeyOpens);
        }

        /// <summary>
        /// Verifies that applying the same theme again keeps the dictionary already applied instead of building a new one.
        /// </summary>
        [Fact]
        public void Apply_SameThemeAgain_KeepsTheAppliedPalette()
        {
            // Arrange
            Apply(AppTheme.Dark);
            var first = OnApp(app => app.Resources.MergedDictionaries[0]);
            var count = OnApp(app => app.Resources.MergedDictionaries.Count);

            // Act
            Apply(AppTheme.Dark);

            // Assert
            Assert.Same(first, OnApp(app => app.Resources.MergedDictionaries[0]));
            Assert.Equal(count, OnApp(app => app.Resources.MergedDictionaries.Count));
        }

        /// <summary>
        /// Verifies that switching theme replaces the Servy palette found among the merged dictionaries instead of adding a second one.
        /// </summary>
        [Fact]
        public void Apply_OtherTheme_ReplacesThePreviousPalette()
        {
            // Arrange
            Apply(AppTheme.Light);
            var light = OnApp(app => app.Resources.MergedDictionaries[0]);
            var count = OnApp(app => app.Resources.MergedDictionaries.Count);

            // Act
            Apply(AppTheme.Dark);

            // Assert
            Assert.EndsWith("ThemeDark.xaml", FirstMergedSource());
            Assert.DoesNotContain(light, OnApp(app => app.Resources.MergedDictionaries.ToArray()));
            Assert.Equal(count, OnApp(app => app.Resources.MergedDictionaries.Count));
        }

        /// <summary>
        /// Verifies that when High Contrast turns off, the high-contrast dictionary, which has no source to recognize it by, is
        /// removed through the dictionary the theme manager applied last.
        /// </summary>
        [Fact]
        public void Apply_HighContrastTurnedOffBetweenCalls_ReplacesTheHighContrastPalette()
        {
            // Arrange
            _highContrast = true;
            Apply(AppTheme.Light);
            var highContrast = OnApp(app => app.Resources.MergedDictionaries[0]);
            var count = OnApp(app => app.Resources.MergedDictionaries.Count);
            _highContrast = false;

            // Act
            Apply(AppTheme.Light);

            // Assert
            Assert.EndsWith("ThemeLight.xaml", FirstMergedSource());
            Assert.DoesNotContain(highContrast, OnApp(app => app.Resources.MergedDictionaries.ToArray()));
            Assert.Equal(count, OnApp(app => app.Resources.MergedDictionaries.Count));
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
        }

        /// <summary>
        /// Verifies that the first call, with no Servy palette to replace, keeps the application's own dictionaries.
        /// </summary>
        [Fact]
        public void Apply_FirstCall_KeepsTheApplicationsOwnDictionaries()
        {
            // Arrange
            var own = OnApp(app =>
            {
                var dictionary = new ResourceDictionary();
                app.Resources.MergedDictionaries.Add(dictionary);
                return dictionary;
            });

            // Act
            Apply(AppTheme.Light);

            // Assert
            Assert.EndsWith("ThemeLight.xaml", FirstMergedSource());
            Assert.Contains(own, OnApp(app => app.Resources.MergedDictionaries.ToArray()));
        }

        /// <summary>
        /// Verifies that only a dictionary loaded from a Servy palette counts as a theme dictionary; one built in code or
        /// loaded from another source does not.
        /// </summary>
        /// <param name="source">The kind of source the dictionary has.</param>
        /// <param name="expected">Whether it is a theme dictionary.</param>
        [Theory]
        [InlineData("none", false)]
        [InlineData("other-file", false)]
        [InlineData("servy-palette", true)]
        public void IsThemeDictionary_RecognizesOnlyServyPalettes(string source, bool expected)
        {
            // Arrange
            var otherFile = Path.Combine(_directory, "Other.xaml");
            File.WriteAllText(otherFile, "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />");

            // Act
            var actual = OnApp(app =>
            {
                var dictionary = new ResourceDictionary();
                if (source == "other-file")
                {
                    dictionary.Source = new Uri(otherFile, UriKind.Absolute);
                }
                else if (source == "servy-palette")
                {
                    dictionary.Source = new Uri("pack://application:,,,/Servy.UI;component/Theming/ThemeDark.xaml", UriKind.Absolute);
                }

                return (bool)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "IsThemeDictionary", dictionary)!;
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the theme manager subscribes to <see cref="SystemEvents.UserPreferenceChanged"/> once, however often
        /// a theme is applied, and remembers the application.
        /// </summary>
        [Fact]
        public void Apply_CalledTwice_SubscribesToUserPreferenceChangedOnce()
        {
            // Arrange & Act
            Apply(AppTheme.Light);
            Apply(AppTheme.Dark);

            // Assert
            var handler = Assert.Single(_subscribed);
            Assert.Equal("OnUserPreferenceChanged", handler.Method.Name);
            Assert.Empty(_unsubscribed);
            Assert.True(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_systemEventsAttached"));
            Assert.Same(UseApplication(), TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_application"));
        }

        /// <summary>
        /// Verifies that the application exit unsubscribes the handler it subscribed and forgets the applied state.
        /// </summary>
        [Fact]
        public void ApplicationExit_UnsubscribesTheHandlerAndResetsTheAppliedState()
        {
            // Arrange
            _highContrast = true;
            Apply(AppTheme.Dark);

            // Act
            RaiseExit();

            // Assert
            var unsubscribed = Assert.Single(_unsubscribed);
            Assert.Equal(Assert.Single(_subscribed), unsubscribed);
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_systemEventsAttached"));
            Assert.Null(TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_application"));
            Assert.Null(TestReflection.GetFieldStatic<ResourceDictionary?>(typeof(ThemeManager), "_activeDictionary"));
            Assert.Null(TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_appliedApplication"));
            Assert.Null(TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
            Assert.Empty(TestReflection.GetFieldStatic<Color[]>(typeof(ThemeManager), "_appliedHighContrastColors"));
        }

        /// <summary>
        /// Verifies that the application exit does not unsubscribe again once the handler is already detached.
        /// </summary>
        [Fact]
        public void ApplicationExit_HandlerAlreadyDetached_DoesNotUnsubscribeAgain()
        {
            // Arrange
            Apply(AppTheme.Light);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_systemEventsAttached", false);

            // Act
            RaiseExit();

            // Assert
            Assert.Empty(_unsubscribed);
            Assert.Null(TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_application"));
        }

        /// <summary>
        /// Verifies that the exit of an application the theme manager no longer tracks leaves the applied state alone.
        /// </summary>
        [Fact]
        public void ApplicationExit_ApplicationNoLongerTracked_LeavesTheAppliedStateAlone()
        {
            // Arrange
            Apply(AppTheme.Dark);
            var active = TestReflection.GetFieldStatic<ResourceDictionary?>(typeof(ThemeManager), "_activeDictionary");
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_application", null);

            // Act
            RaiseExit();

            // Assert
            Assert.Single(_unsubscribed);
            Assert.NotNull(active);
            Assert.Same(active, TestReflection.GetFieldStatic<ResourceDictionary?>(typeof(ThemeManager), "_activeDictionary"));
            Assert.Same(UseApplication(), TestReflection.GetFieldStatic<Application?>(typeof(ThemeManager), "_appliedApplication"));
            Assert.Equal(AppTheme.Dark, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
        }

        /// <summary>
        /// Verifies that a preference change outside the general, color and visual style categories does not re-apply the palette.
        /// </summary>
        /// <param name="category">The category of the preference change.</param>
        [Theory]
        [InlineData(UserPreferenceCategory.Accessibility)]
        [InlineData(UserPreferenceCategory.Desktop)]
        [InlineData(UserPreferenceCategory.Locale)]
        public void OnUserPreferenceChanged_IgnoredCategory_KeepsThePalette(UserPreferenceCategory category)
        {
            // Arrange
            Apply(AppTheme.Light);
            var light = OnApp(app => app.Resources.MergedDictionaries[0]);
            _highContrast = true;

            // Act
            RaiseUserPreferenceChanged(category);

            // Assert
            Assert.Same(light, OnApp(app => app.Resources.MergedDictionaries[0]));
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
        }

        /// <summary>
        /// Verifies that a general, color or visual style change re-applies the palette for the current High Contrast state.
        /// </summary>
        /// <param name="category">The category of the preference change.</param>
        [Theory]
        [InlineData(UserPreferenceCategory.General)]
        [InlineData(UserPreferenceCategory.Color)]
        [InlineData(UserPreferenceCategory.VisualStyle)]
        public void OnUserPreferenceChanged_AcceptedCategory_ReappliesForHighContrast(UserPreferenceCategory category)
        {
            // Arrange
            Apply(AppTheme.Dark);
            _highContrast = true;

            // Act
            RaiseUserPreferenceChanged(category);

            // Assert
            Assert.Null(FirstMergedSource());
            Assert.True(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
            Assert.Equal(AppTheme.Light, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
        }

        /// <summary>
        /// Verifies that when High Contrast turns off, a preference change restores the palette of the requested theme.
        /// </summary>
        [Fact]
        public void OnUserPreferenceChanged_HighContrastTurnedOff_RestoresTheRequestedPalette()
        {
            // Arrange
            _highContrast = true;
            Apply(AppTheme.Dark);
            Assert.Null(FirstMergedSource());
            _highContrast = false;

            // Act
            RaiseUserPreferenceChanged(UserPreferenceCategory.General);

            // Assert
            Assert.EndsWith("ThemeDark.xaml", FirstMergedSource());
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
            Assert.Equal(AppTheme.Dark, TestReflection.GetFieldStatic<AppTheme?>(typeof(ThemeManager), "_appliedEffectiveTheme"));
        }

        /// <summary>
        /// Verifies that a switch from one contrast theme to another, with High Contrast on all the time, replaces the
        /// high-contrast palette instead of keeping the one built from the previous system colors.
        /// </summary>
        [Fact]
        public void OnUserPreferenceChanged_AnotherContrastTheme_RebuildsTheHighContrastPalette()
        {
            // Arrange
            _highContrast = true;
            Apply(AppTheme.Dark);
            var first = OnApp(app => app.Resources.MergedDictionaries[0]);
            var count = OnApp(app => app.Resources.MergedDictionaries.Count);
            _contrastThemeColors = new[] { Colors.Black, Colors.Yellow };

            // Act
            RaiseUserPreferenceChanged(UserPreferenceCategory.Color);

            // Assert
            Assert.Null(FirstMergedSource());
            Assert.DoesNotContain(first, OnApp(app => app.Resources.MergedDictionaries.ToArray()));
            Assert.Equal(count, OnApp(app => app.Resources.MergedDictionaries.Count));
            Assert.Equal(_contrastThemeColors, TestReflection.GetFieldStatic<Color[]>(typeof(ThemeManager), "_appliedHighContrastColors"));
        }

        /// <summary>
        /// Verifies that a preference change that leaves the system colors as they are keeps the applied high-contrast palette,
        /// also when the system brushes are new objects.
        /// </summary>
        [Fact]
        public void OnUserPreferenceChanged_SameContrastTheme_KeepsTheHighContrastPalette()
        {
            // Arrange
            _highContrast = true;
            Apply(AppTheme.Dark);
            var first = OnApp(app => app.Resources.MergedDictionaries[0]);

            // Act
            RaiseUserPreferenceChanged(UserPreferenceCategory.Color);

            // Assert
            Assert.Same(first, OnApp(app => app.Resources.MergedDictionaries[0]));
        }

        /// <summary>
        /// Verifies that a preference change after the application is gone does nothing.
        /// </summary>
        [Fact]
        public void OnUserPreferenceChanged_NoApplication_KeepsThePalette()
        {
            // Arrange
            Apply(AppTheme.Light);
            var light = OnApp(app => app.Resources.MergedDictionaries[0]);
            TestReflection.SetFieldStatic(typeof(ThemeManager), "_application", null);
            _highContrast = true;

            // Act
            RaiseUserPreferenceChanged(UserPreferenceCategory.General);

            // Assert
            Assert.Same(light, OnApp(app => app.Resources.MergedDictionaries[0]));
            Assert.False(TestReflection.GetFieldStatic<bool>(typeof(ThemeManager), "_appliedHighContrast"));
        }

        /// <summary>
        /// Verifies that the production High Contrast reader returns <see cref="SystemParameters.HighContrast"/>.
        /// </summary>
        [Fact]
        public void HighContrastReader_Production_ReturnsSystemParametersHighContrast()
        {
            // Arrange
            var expected = SystemParameters.HighContrast;

            // Act
            var actual = _originalHighContrastReader();

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the production brushes reader returns exactly the system brushes the high-contrast palette uses, so a
        /// change of any color in the palette is noticed. The brushes are compared by reference, because several system colors
        /// can have the same value.
        /// </summary>
        [Fact]
        public void HighContrastBrushesReader_Production_ReturnsEverySystemBrushOfThePalette()
        {
            // Arrange
            static string[] NamesOf(IEnumerable<SolidColorBrush> brushes)
            {
                var instances = brushes.ToHashSet<object>(ReferenceEqualityComparer.Instance);
                return typeof(SystemColors).GetProperties()
                    .Where(property => property.PropertyType == typeof(SolidColorBrush) && instances.Contains(property.GetValue(null)!))
                    .Select(property => property.Name)
                    .ToArray();
            }

            var expected = OnApp(_ =>
            {
                var palette = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return NamesOf(palette.Values.OfType<SolidColorBrush>());
            });

            // Act
            var actual = NamesOf(_originalHighContrastBrushesReader());

            // Assert
            Assert.NotEmpty(expected);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the production key opener opens the current user's Windows personalization key.
        /// </summary>
        [Fact]
        public void PersonalizeKeyOpener_Production_OpensTheWindowsPersonalizationKey()
        {
            // Arrange
            using var expected = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            // Act
            using var actual = _originalPersonalizeKeyOpener();

            // Assert
            Assert.Equal(expected?.Name, actual?.Name);
        }

        /// <summary>
        /// Verifies that the production subscriber and unsubscriber add the handler to, and remove it from,
        /// <see cref="SystemEvents.UserPreferenceChanged"/>.
        /// </summary>
        [Fact]
        public void UserPreferenceChangedSubscribers_Production_AddAndRemoveTheSystemEventsHandler()
        {
            // Arrange
            UserPreferenceChangedEventHandler handler = (_, _) => { };

            // Act
            _originalSubscriber(handler);
            var handlers = TestReflection.GetFieldStatic<IDictionary>(typeof(SystemEvents), "s_handlers");
            var key = TestReflection.GetFieldStatic<object>(typeof(SystemEvents), "s_onUserPreferenceChangedEvent");
            var afterSubscribe = (handlers[key] as ICollection)?.Count ?? 0;
            _originalUnsubscriber(handler);
            var afterUnsubscribe = (handlers[key] as ICollection)?.Count ?? 0;

            // Assert
            Assert.True(afterSubscribe >= 1);
            Assert.Equal(afterSubscribe - 1, afterUnsubscribe);
        }
    }
}
