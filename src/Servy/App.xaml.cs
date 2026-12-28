using Microsoft.Extensions.DependencyInjection;
using Servy.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.NamedPipes;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Core.Validation;
using Servy.Resources;
using Servy.Services;
using Servy.UI.Bootstrapping;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Validation;
using Servy.UI.Views;
using Servy.ViewModels;
using Servy.Views;
using System;
using System.ComponentModel;
using System.Configuration;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class App : Application, IAppConfiguration
    {
        #region Constants

        /// <summary>
        /// The base namespace where embedded resource files are located.
        /// Used for locating and extracting files such as the service executable.
        /// </summary>
        public const string ResourcesNamespace = "Servy.Resources";

        /// <summary>
        /// The configuration key that holds the persisted height of the main window.
        /// </summary>
        private const string MainWindowHeightKey = "MainWindowHeight";

        #endregion

        #region Static Properties

        /// <summary>
        /// Service provider for dependency injection, built in the App constructor.
        /// Cleared on exit for test hosts.
        /// </summary>
        public static IServiceProvider Services { get; private set; }

        #endregion

        #region Fields

        private readonly AppBootstrapper _bootstrapper;
        private bool _isManagerAppAvailable;

        #endregion

        #region Events

        /// <summary>
        /// Occurs when a property value changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Raises the <see cref="PropertyChanged"/> event for the specified property name.
        /// </summary>
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        #endregion

        #region Internal Properties

        internal IServiceRepository ServiceRepository => _bootstrapper.ServiceRepository;

        #endregion

        #region Properties

        /// <inheritdoc />
        public string ManagerAppPublishPath { get; private set; }

        /// <inheritdoc />
        public bool IsManagerAppAvailable
        {
            get => _isManagerAppAvailable;
            private set
            {
                if (_isManagerAppAvailable != value)
                {
                    _isManagerAppAvailable = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <inheritdoc />
        public bool ForceSoftwareRendering => _bootstrapper.ForceSoftwareRendering;

        /// <inheritdoc />
        public string LanguageCode => LocalizationCulture.Serialize(
            StartupCulture.ReadLanguage(AppDomain.CurrentDomain.SetupInformation.ConfigurationFile));

        /// <inheritdoc />
        public string MainWindowHeight { get; private set; } = string.Empty;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="App"/> class.
        /// </summary>
        /// <remarks>
        /// This constructor configures the <see cref="BootstrapperOptions"/> required for the shared
        /// <see cref="AppBootstrapper"/>. It sets up project-specific paths, localized strings,
        /// and the factories responsible for instantiating the UI components and custom configuration logic.
        /// </remarks>
        public App()
        {
            // Select the display language before the first resource string is read
            var cultureResult = StartupCulture.Apply(
                AppDomain.CurrentDomain.SetupInformation.ConfigurationFile,
                Environment.GetCommandLineArgs().Skip(1));

            // Make dates (DatePicker) follow the selected language too, not the Windows regional format
            StartupCulture.ApplyFormattingCulture(cultureResult);

            var services = new ServiceCollection();

            // Register dependencies
            services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
            services.AddSingleton<IProcessHelper, ProcessHelper>();
            services.AddSingleton<IProcessKiller, ProcessKiller>();

            Services = services.BuildServiceProvider();

            var options = new BootstrapperOptions
            {
                LogFileName = "Servy.log",
                ResourcesNamespace = ResourcesNamespace,
                SecurityWarningTitle = Strings.Msg_SecurityWarningTitle,
                SecurityWarningMessage = Strings.Msg_SecurityWarningMessage,
                SqliteVersionWarningTitle = Strings.Msg_SqliteVersionWarningTitle,
                SqliteVersionWarningMessageFormat = Strings.Msg_SqliteVersionWarningMessage,
                ResourceExtractionWarningTitle = UI.Resources.Strings.Msg_ResourceExtractionWarningTitle,
                SplashWindowFactory = () => new SplashWindow(Strings.Splash_Text),
                // CRITICAL: The composition root is here, not in the View.
                MainWindowFactoryAsync = async (serviceName) =>
                {
                    // 0. Retrieve DI-managed services
                    var processHelper = Services.GetRequiredService<IProcessHelper>();
                    var processKiller = Services.GetRequiredService<IProcessKiller>();
                    var uiDispatcher = Services.GetRequiredService<IUiDispatcher>();

                    // 1. Initialize Infrastructure & Domain Services
                    Func<string, IServiceControllerWrapper> controllerFactory = name => new ServiceControllerWrapper(name);
                    var serviceManager = new ServiceManager(
                        controllerFactory,
                        new ServiceControllerProvider(controllerFactory),
                        new WindowsServiceApi(),
                        new Win32ErrorProvider(),
                        ServiceRepository,
                        new ServyExePermissionsHardener(),
                        new NamedPipesService()
                    );

                    // 2. Initialize UI Services
                    var fileDialogService = new FileDialogService();
                    var messageBoxService = new MessageBoxService(uiDispatcher);
                    var helpService = new HelpService(messageBoxService, _bootstrapper.AppLifetimeToken);
                    var serviceValidationRules = new ServiceValidationRules(processHelper);
                    var configValidator = new ServiceConfigurationValidator(messageBoxService, serviceValidationRules, UiAppConfig.Caption);

                    // 3. Resolve Circular Dependency using Proxies
                    MainViewModel viewModel = null;

                    Func<ServiceDto> modelToDtoProxy = () => viewModel?.ModelToServiceDto();
                    Action<ServiceDto> bindDtoProxy = (dto) => viewModel?.BindServiceDtoToModel(dto);

                    var serviceCommands = new ServiceCommands(
                        modelToDtoProxy,
                        bindDtoProxy,
                        serviceManager,
                        messageBoxService,
                        fileDialogService,
                        configValidator,
                        new XmlServiceValidator(serviceValidationRules),
                        new JsonServiceValidator(serviceValidationRules),
                        this,
                        new CursorService(),
                        processHelper
                    );

                    // 4. Initialize Main ViewModel
                    viewModel = new MainViewModel(
                        fileDialogService,
                        serviceCommands,
                        messageBoxService,
                        ServiceRepository,
                        helpService,
                        this,
                        new PasswordPromptService(uiDispatcher),
                        new CurrentUserService()
                    );

                    // 5. Inject dependencies into the View and initialize
                    var mainWindow = new MainWindow(viewModel, processKiller, this);
                    mainWindow.Show();

                    if (!string.IsNullOrWhiteSpace(serviceName))
                    {
                        await mainWindow.LoadServiceConfigurationAsync(serviceName);
                    }

                    return mainWindow;
                },
                CustomConfigAction = (config) =>
                {
#if DEBUG
                    ManagerAppPublishPath = AppConfig.ManagerAppPublishReleasePath;
#else
                    var baseDirectory = AppFoldersHelper.GetAppDirectory();
                    string configuredPath = config["ManagerAppPublishPath"] ?? AppConfig.DefaultManagerAppPublishPath;

                    if (PathSecurityGuard.TryResolveWithinAppDirectory(configuredPath, baseDirectory, out var resolvedPath))
                    {
                        ManagerAppPublishPath = resolvedPath;
                    }
                    else
                    {
                        Logger.Warn($"Security refusal: ManagerAppPublishPath '{configuredPath}' is not contained within application directory '{baseDirectory}'.");
                        ManagerAppPublishPath = string.Empty;
                    }
#endif
                    IsManagerAppAvailable = !string.IsNullOrEmpty(ManagerAppPublishPath) && File.Exists(ManagerAppPublishPath);
                    if (!IsManagerAppAvailable)
                    {
                        Logger.Warn($"Manager app executable not found: {ManagerAppPublishPath}");
                    }
                    else
                    {
                        // Perform diagnostic ACL check on target executable directory
                        PathSecurityGuard.WarnIfDirectoryAclNotHardened(ManagerAppPublishPath);
                    }

                    MainWindowHeight = config[MainWindowHeightKey] ?? string.Empty;
                }
            };

            _bootstrapper = new AppBootstrapper(
                options,
                Services.GetRequiredService<IProcessKiller>()
                );
        }

        #endregion

        #region Application Lifecycle

        /// <summary>
        /// Called when the WPF application starts.
        /// Runs the bootstrapper's synchronous startup (configuration and logger), starts the
        /// companion-app availability monitor, and fire-and-forgets the asynchronous application
        /// initialization, which is where the database is initialized and resources are extracted.
        /// </summary>
        /// <param name="e">The startup event arguments.</param>
        protected override void OnStartup(StartupEventArgs e)
        {
            if (Services == null)
            {
                throw new InvalidOperationException("Service provider is not initialized.");
            }

            // 1. Run base bootstrapper startup (initializes configuration and logger)
            // If OnStartup returns false, it has already called app.Shutdown() internally.
            if (!_bootstrapper.OnStartup(this, e))
            {
                return; // Short-circuit to avoid initializing DB and extracting resources
            }

            base.OnStartup(e);

            // 2. SAFE START: Start the monitor now that _bootstrapper is guaranteed to be initialized
            // and configuration has been processed by the call above.
            _ = _bootstrapper.StartAvailabilityMonitorAsync(ManagerAppPublishPath, isAvailable => IsManagerAppAvailable = isAvailable, this);

            // 3. Fire-and-forget initialization
            // Use a dedicated async method instead of a chained ContinueWith
            // to ensure the startup lifecycle and any faults are correctly observed.
            _ = _bootstrapper.InitializeAppWithFaultHandlingAsync(this, e, UiAppConfig.Caption);
        }

        /// <summary>
        /// Raises the <see cref="Application.Exit"/> event.
        /// Performs final cleanup of sensitive data providers and encryption keys before the application terminates.
        /// </summary>
        /// <param name="e">An <see cref="ExitEventArgs"/> that contains the event data.</param>
        /// <remarks>
        /// This override ensures that the bootstrapper's secure data (which may hold sensitive cryptographic
        /// material or file handles for AES keys) is explicitly disposed of, following the
        /// deterministic disposal pattern before the process exits.
        /// </remarks>
        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _bootstrapper.OnExit(e); // disposal warnings still logged
            }
            finally
            {
                (Services as IDisposable)?.Dispose();
                Services = null; // clear the static reference for test hosts
                try
                {
                    // Raises Application.Exit, where AppRestarter starts the new instance and logs a failure
                    base.OnExit(e);
                }
                finally
                {
                    try { Logger.Shutdown(); } catch { /* fail-silent */ }
                }
            }
        }

        #endregion

        #region Settings Persistence

        /// <summary>
        /// Updates the persisted height of the main window and writes it to AppSettings in the application configuration file.
        /// </summary>
        /// <param name="mainWindowHeight">
        /// The new <see cref="MainWindowHeight"/>, or an empty string to forget it so the default height applies at the next start.
        /// </param>
        /// <remarks>
        /// The file is not touched when the value did not change, so closing the window without resizing it costs no write.
        /// <see cref="MainWindowHeight"/> is updated only when the write succeeds, so a height whose write failed is still
        /// seen as changed and is written again by the next save, even when it is the same height.
        /// </remarks>
        public void SaveMainWindowHeight(string mainWindowHeight)
        {
            var value = mainWindowHeight ?? string.Empty;
            if (SaveIfChanged(MainWindowHeight, value, v => PersistAppSetting(MainWindowHeightKey, v)))
            {
                MainWindowHeight = value;
            }
        }

        /// <summary>
        /// Writes <paramref name="updated"/> with <paramref name="persist"/> when it differs from <paramref name="current"/>.
        /// </summary>
        /// <param name="current">The value currently held.</param>
        /// <param name="updated">The new value.</param>
        /// <param name="persist">
        /// Writes the value it is given and returns <see langword="true"/> when it was saved, or <see langword="false"/>
        /// when the write failed.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when <paramref name="updated"/> was saved, so the caller now holds it;
        /// <see langword="false"/> when it equals <paramref name="current"/> (then <paramref name="persist"/> is not
        /// called) or when the write failed.
        /// </returns>
        /// <remarks>
        /// Seam for unit testing: <see cref="SaveMainWindowHeight(string)"/> passes <see cref="MainWindowHeight"/> and a
        /// <paramref name="persist"/> that forwards unchanged to <see cref="PersistAppSetting(string, string)"/>.
        /// </remarks>
        internal static bool SaveIfChanged(string current, string updated, Func<string, bool> persist)
        {
            return !string.Equals(updated, current, StringComparison.Ordinal) && persist(updated);
        }

        /// <summary>
        /// Writes a key-value setting into AppSettings in the application configuration file.
        /// </summary>
        /// <param name="key">The AppSettings key to update or create.</param>
        /// <param name="value">The string value to store.</param>
        /// <remarks>
        /// Failures are logged as warnings and never thrown.
        /// </remarks>
        /// <returns>
        /// <see langword="true"/> when the setting was saved; <see langword="false"/> when the save failed and the file
        /// still holds the previous value.
        /// </returns>
        private static bool PersistAppSetting(string key, string value)
        {
            try
            {
                // Open the app.config / exe.config file associated with the executable
                Configuration config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);

                // Update or add the key under <appSettings>
                if (config.AppSettings.Settings[key] != null)
                {
                    config.AppSettings.Settings[key].Value = value;
                }
                else
                {
                    config.AppSettings.Settings.Add(key, value);
                }

                // Save the configuration file changes
                config.Save(ConfigurationSaveMode.Modified);

                // Refresh the AppSettings section so ConfigurationManager reads the updated value in memory
                ConfigurationManager.RefreshSection("appSettings");

                Logger.Info($"Saved {key} setting to AppSettings: {(string.IsNullOrWhiteSpace(value) ? "<empty>" : value)}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to save {key} setting to AppSettings: {ex.Message}");
                return false;
            }
        }

        #endregion
    }
}
