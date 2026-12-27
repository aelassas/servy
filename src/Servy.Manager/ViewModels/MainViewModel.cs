using Servy.Core.Config;
using Servy.Core.Data;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Core.Services;
using Servy.Manager.Config;
using Servy.Manager.Design;
using Servy.Manager.Mappers;
using Servy.Manager.Models;
using Servy.Manager.Resources;
using Servy.Manager.Services;
using Servy.UI;
using Servy.UI.Commands;
using Servy.UI.Localization;
using Servy.UI.Services;
using Servy.UI.Theming;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;

namespace Servy.Manager.ViewModels
{
    /// <summary>
    /// ViewModel for the main window of Servy Manager.
    /// Holds the list of services and exposes commands for managing them.
    /// </summary>
    public class MainViewModel : SearchableViewModelBase
    {
        #region Private Fields

        private readonly Dispatcher _dispatcher;
        private readonly IServiceManager _serviceManager;
        private readonly IServiceRepository _serviceRepository;
        private readonly IMessageBoxService _messageBoxService;
        private AppLanguage _language;
        private AppTheme _theme;
        private bool _showInfoDialogs = InfoDialogSettings.DefaultValue;
        private readonly IHelpService _helpService;
        private IServiceCommands _serviceCommands;

        private CancellationTokenSource? _cts;

        private DispatcherTimer? _refreshTimer;
        private readonly BulkObservableCollection<ServiceRowViewModel> _services = new BulkObservableCollection<ServiceRowViewModel>();
        private bool _isConfiguratorEnabled = false;
        private string? _searchText;
        private bool? _selectAll;
        private bool _isUpdatingSelectAll;
        private readonly object _servicesLock = new object();
        private int _isRefreshingFlag = 0; // 0 = false, 1 = true
        private readonly IAppConfiguration _appConfig;
        private readonly IProcessHelper _processHelper;

        /// <summary>
        /// Gets the effective degree of parallelism for bulk and refresh work: 2x logical CPU cores,
        /// capped by <see cref="IAppConfiguration.MaxBulkOperationParallelism"/>, never below 1.
        /// </summary>
        private int EffectiveParallelism =>
            Math.Max(1, Math.Min(Environment.ProcessorCount * 2, _appConfig.MaxBulkOperationParallelism));

        #endregion

        #region Properties

        /// <summary>
        /// Gets the performance view model.
        /// </summary>
        public PerformanceViewModel PerformanceVM { get; }

        /// <summary>
        /// Gets the console view model.
        /// </summary>
        public ConsoleViewModel ConsoleVM { get; }

        /// <summary>
        /// Get the dependencies view model.
        /// </summary>
        public DependenciesViewModel DependenciesVM { get; }

        /// <summary>
        /// Get the logs view model.
        /// </summary>
        public LogsViewModel LogsVM { get; }

        /// <summary>
        /// Gets or sets the search text used for filtering or querying services.
        /// </summary>
        public string? SearchText
        {
            get => _searchText;
            set => Set(ref _searchText, value);
        }

        /// <summary>
        /// The set of service commands available for each service row.
        /// </summary>
        public IServiceCommands ServiceCommands
        {
            get => _serviceCommands;
            set
            {
                _serviceCommands = value ?? throw new ArgumentNullException(nameof(value));
                PerformanceVM.ServiceCommands = value;
                ConsoleVM.ServiceCommands = value;
                DependenciesVM.ServiceCommands = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Collection of services displayed in the DataGrid.
        /// </summary>
        public ICollectionView ServicesView { get; }

        /// <summary>
        /// Indicates whether any services are currently selected.
        /// </summary>
        public bool HasSelectedServices => _services.Any(s => s.IsChecked);

        /// <summary>
        /// Gets or sets the tri-state "Select All" value for the services.
        /// </summary>
        /// <remarks>
        /// Setting this property does two things to every row: it applies the new check state
        /// (<see cref="ServiceRowViewModel.IsChecked"/>) and it clears the row highlight
        /// (<see cref="ServiceRowViewModel.IsSelected"/>), so a single highlighted row is not shown
        /// alongside a bulk selection. Checking a row by hand does not clear the highlight, so the
        /// two paths are deliberately asymmetric.
        /// The <c>_isUpdatingSelectAll</c> guard skips the loop while the header state is being
        /// recomputed from the rows by <see cref="UpdateSelectAllState"/>, which is what stops a
        /// background refresh from clearing the highlight.
        /// </remarks>
        public bool? SelectAll
        {
            get => _selectAll;
            set
            {
                if (_selectAll == value) return;

                _selectAll = value;
                OnPropertyChanged();

                if (!_isUpdatingSelectAll)
                {
                    _isUpdatingSelectAll = true;

                    try
                    {
                        bool targetState = value == true;

                        // Apply the target check-state to every row in a single pass, and clear the
                        // row highlight as well so a highlighted row is not left next to a bulk selection.
                        foreach (var service in _services)
                        {
                            service.IsChecked = targetState;
                            service.IsSelected = false;
                        }
                    }
                    finally
                    {
                        _isUpdatingSelectAll = false;
                    }

                    // This updates the header state based on the children's new values
                    UpdateSelectAllState();
                    OnPropertyChanged(nameof(HasSelectedServices));
                }
            }
        }

        /// <summary>
        /// Determines whether the configuration app launch button is enabled.
        /// </summary>
        public bool IsConfiguratorEnabled
        {
            get => _isConfiguratorEnabled;
            set => Set(ref _isConfiguratorEnabled, value);
        }

        #endregion

        #region Commands

        /// <summary>
        /// Command to search services.
        /// </summary>
        public IAsyncCommand SearchCommand { get; }

        /// <summary>
        /// Command to open the configuration for a service.
        /// </summary>
        public IAsyncCommand ConfigureCommand { get; }

        /// <summary>
        /// Command to browse and import an XML configuration file.
        /// </summary>
        public IAsyncCommand ImportXmlCommand { get; }

        /// <summary>
        /// Command to browse and import a JSON configuration file.
        /// </summary>
        public IAsyncCommand ImportJsonCommand { get; }

        /// <summary>
        /// Start selected services command.
        /// </summary>
        public IAsyncCommand StartSelectedCommand { get; }

        /// <summary>
        /// Stop selected services command.
        /// </summary>
        public IAsyncCommand StopSelectedCommand { get; }

        /// <summary>
        /// Restart selected services command.
        /// </summary>
        public IAsyncCommand RestartSelectedCommand { get; }

        /// <summary>
        /// Command to open documentation.
        /// </summary>
        public IAsyncCommand OpenDocumentationCommand { get; }

        /// <summary>
        /// Command to check for updates.
        /// </summary>
        public IAsyncCommand CheckUpdatesCommand { get; }

        /// <summary>
        /// Command to open about dialog.
        /// </summary>
        public IAsyncCommand OpenAboutDialogCommand { get; }

        /// <summary>
        /// Command to switch the display language; the parameter is the <see cref="AppLanguage"/> value.
        /// </summary>
        public IAsyncCommand SetLanguageCommand { get; }

        /// <summary>
        /// Gets whether the language menu follows the Windows display language.
        /// </summary>
        public bool IsSystemLanguageSelected => _language == AppLanguage.System;

        /// <summary>
        /// Gets whether the language menu selects English.
        /// </summary>
        public bool IsEnglishSelected => _language == AppLanguage.English;

        /// <summary>
        /// Gets whether the language menu selects Simplified Chinese.
        /// </summary>
        public bool IsChineseSimplifiedSelected => _language == AppLanguage.ChineseSimplified;

        /// <summary>
        /// Gets whether the language menu selects French.
        /// </summary>
        public bool IsFrenchSelected => _language == AppLanguage.French;

        /// <summary>
        /// Gets whether the language menu selects German.
        /// </summary>
        public bool IsGermanSelected => _language == AppLanguage.German;

        /// <summary>
        /// Gets whether the language menu selects Spanish.
        /// </summary>
        public bool IsSpanishSelected => _language == AppLanguage.Spanish;

        /// <summary>
        /// Gets whether the language menu selects Japanese.
        /// </summary>
        public bool IsJapaneseSelected => _language == AppLanguage.Japanese;

        /// <summary>
        /// Gets whether the language menu selects Italian.
        /// </summary>
        public bool IsItalianSelected => _language == AppLanguage.Italian;

        /// <summary>
        /// Gets whether the language menu selects European Portuguese.
        /// </summary>
        public bool IsPortuguesePortugalSelected => _language == AppLanguage.PortuguesePortugal;

        /// <summary>
        /// Gets whether the language menu selects Brazilian Portuguese.
        /// </summary>
        public bool IsPortugueseBrazilSelected => _language == AppLanguage.PortugueseBrazil;

        /// <summary>
        /// Gets whether the language menu selects Korean.
        /// </summary>
        public bool IsKoreanSelected => _language == AppLanguage.Korean;

        /// <summary>
        /// Gets whether the language menu selects Traditional Chinese.
        /// </summary>
        public bool IsTraditionalChineseSelected => _language == AppLanguage.TraditionalChinese;

        /// <summary>
        /// Gets the language stored in the settings file, read when the view model is created and updated by
        /// <see cref="SetLanguageCommand"/>, which restarts the application to apply it.
        /// </summary>
        public AppLanguage Language => _language;

        /// <summary>
        /// Gets or sets the full path of the settings file the language is stored in.
        /// </summary>
        public string LanguageSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Command to switch the color theme; the parameter is the <see cref="AppTheme"/> value.
        /// </summary>
        public IAsyncCommand SetThemeCommand { get; }

        /// <summary>
        /// Gets whether the theme menu follows the Windows app mode.
        /// </summary>
        public bool IsSystemThemeSelected => _theme == AppTheme.System;

        /// <summary>
        /// Gets whether the theme menu selects the light theme.
        /// </summary>
        public bool IsLightThemeSelected => _theme == AppTheme.Light;

        /// <summary>
        /// Gets whether the theme menu selects the dark theme.
        /// </summary>
        public bool IsDarkThemeSelected => _theme == AppTheme.Dark;

        /// <summary>
        /// Gets the theme stored in the settings file, read when the view model is created and updated by
        /// <see cref="SetThemeCommand"/>, which restarts the application to apply it.
        /// </summary>
        public AppTheme Theme => _theme;

        /// <summary>
        /// Gets or sets the full path of the settings file the theme is stored in.
        /// </summary>
        public string ThemeSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Command of the checkable Settings &gt; Show Info Dialogs menu item: turns the information dialogs shown after
        /// a service state change on or off, for this application and the other one, and restarts the application
        /// once the user confirmed the restart.
        /// </summary>
        public IAsyncCommand ToggleShowInfoDialogsCommand { get; }

        /// <summary>
        /// Gets whether the information dialogs shown after a service state change are on: the
        /// <see cref="InfoDialogSettings.SettingKey"/> setting read when the view model is created, updated by
        /// <see cref="ToggleShowInfoDialogsCommand"/>, which restarts the application to apply it.
        /// </summary>
        public bool ShowInfoDialogs => _showInfoDialogs;

        /// <summary>
        /// Gets or sets the full path of the settings file the <see cref="InfoDialogSettings.SettingKey"/> setting is stored in.
        /// </summary>
        public string InfoDialogSettingsPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the action that puts a <see cref="ShowInfoDialogs"/> value into force for the running
        /// application; by default it sets <see cref="InfoDialogSettings.IsEnabled"/>.
        /// </summary>
        public Action<bool> ApplyShowInfoDialogs { get; set; } = value => InfoDialogSettings.IsEnabled = value;

        /// <summary>
        /// Gets or sets the action that restarts the application after the language, the theme or the
        /// <see cref="ShowInfoDialogs"/> setting was changed.
        /// </summary>
        public Action RestartApplication { get; set; } = Servy.UI.Helpers.AppRestarter.Restart;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of <see cref="MainViewModel"/>.
        /// </summary>
        public MainViewModel(
            IServiceManager serviceManager,
            IServiceRepository serviceRepository,
            IServiceCommands serviceCommands,
            IHelpService helpService,
            IMessageBoxService messageBoxService,
            PerformanceViewModel performanceVM,
            ConsoleViewModel consoleVM,
            DependenciesViewModel dependenciesVM,
            LogsViewModel logsVM,
            IAppConfiguration appConfig,
            ICursorService cursorService,
            IProcessHelper processHelper,
            Dispatcher? dispatcher = null
            ) : base(cursorService)
        {
            _serviceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
            _serviceRepository = serviceRepository ?? throw new ArgumentNullException(nameof(serviceRepository));
            _serviceCommands = serviceCommands ?? throw new ArgumentNullException(nameof(serviceCommands));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _helpService = helpService ?? throw new ArgumentNullException(nameof(helpService));
            _messageBoxService = messageBoxService ?? throw new ArgumentNullException(nameof(messageBoxService));
            _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _selectAll = false;

            _processHelper = processHelper ?? throw new ArgumentNullException(nameof(processHelper));

            // Assign child ViewModels injected via DI
            PerformanceVM = performanceVM ?? throw new ArgumentNullException(nameof(performanceVM));
            ConsoleVM = consoleVM ?? throw new ArgumentNullException(nameof(consoleVM));
            DependenciesVM = dependenciesVM ?? throw new ArgumentNullException(nameof(dependenciesVM));
            LogsVM = logsVM ?? throw new ArgumentNullException(nameof(logsVM));
            ServiceCommands = _serviceCommands;

            ServicesView = new ListCollectionView(_services);

            SearchCommand = new AsyncCommand(SearchServicesAsync, name: nameof(SearchCommand));
            ConfigureCommand = new AsyncCommand(ConfigureServiceAsync, name: nameof(ConfigureCommand));
            ImportXmlCommand = new AsyncCommand(ImportXmlConfigAsync, name: nameof(ImportXmlCommand));
            ImportJsonCommand = new AsyncCommand(ImportJsonConfigAsync, name: nameof(ImportJsonCommand));
            StartSelectedCommand = new AsyncCommand(StartSelectedAsync, name: nameof(StartSelectedCommand));
            StopSelectedCommand = new AsyncCommand(StopSelectedAsync, name: nameof(StopSelectedCommand));
            RestartSelectedCommand = new AsyncCommand(RestartSelectedAsync, name: nameof(RestartSelectedCommand));
            OpenDocumentationCommand = new AsyncCommand(OpenDocumentationAsync, name: nameof(OpenDocumentationCommand));
            CheckUpdatesCommand = new AsyncCommand(CheckUpdatesAsync, name: nameof(CheckUpdatesCommand));
            OpenAboutDialogCommand = new AsyncCommand(OpenAboutDialogAsync, name: nameof(OpenAboutDialogCommand));
            SetLanguageCommand = new AsyncCommand(SetLanguageAsync, name: nameof(SetLanguageCommand));
            SetThemeCommand = new AsyncCommand(SetThemeAsync, name: nameof(SetThemeCommand));
            ToggleShowInfoDialogsCommand = new AsyncCommand(ToggleShowInfoDialogsAsync, name: nameof(ToggleShowInfoDialogsCommand));
            LanguageSettingsPath = System.IO.Path.Combine(AppFoldersHelper.GetAppDirectory(), App.AppSettingsFileName);
            _language = StartupCulture.ReadLanguage(LanguageSettingsPath);
            ThemeSettingsPath = LanguageSettingsPath;
            _theme = ThemeManager.ReadTheme(ThemeSettingsPath);
            InfoDialogSettingsPath = LanguageSettingsPath;
            _showInfoDialogs = InfoDialogSettings.Read(InfoDialogSettingsPath);
            ApplyShowInfoDialogs(_showInfoDialogs);

            IsConfiguratorEnabled = _appConfig.IsDesktopAppAvailable;
            _appConfig.PropertyChanged += AppConfig_PropertyChanged;

            CreateAndStartTimer();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MainViewModel"/> class for design-time support.
        /// </summary>
        /// <remarks>
        /// This constructor provides lightweight, no-op implementations of mandatory dependencies
        /// to prevent <see cref="ArgumentNullException"/> when the XAML designer instantiates the VM.
        /// </remarks>
        public MainViewModel() : this(
            new UI.Design.DesignTimeServiceManager(),     // IServiceManager
            new UI.Design.DesignTimeServiceRepository(),  // IServiceRepository
            new DesignTimeServiceCommands(),              // IServiceCommands
            new UI.Design.DesignTimeHelpService(),        // HelpService
            new UI.Design.DesignTimeMessageBoxService(),  // IMessageBoxService
            new PerformanceViewModel(),                   // Design-time PerformanceVM
            new ConsoleViewModel(),                       // Design-time ConsoleVM
            new DependenciesViewModel(),                  // Design-time DependenciesVM
            new LogsViewModel(),                          // Design-time LogsVM
            new DesignTimeAppConfig(),                    // AppConfig placeholder
            new UI.Design.DesignTimeCursorService(),      // CursorService placeholder
            new UI.Design.DesignTimeProcessHelper(),      // ProcessHelper placeholder
            null                                          // dispatcher
        )
        { }

        #endregion

        #region Private Methods/Events

        /// <summary>
        /// PropertyChanged event handler to capture dynamically updated settings from the application.
        /// </summary>
        private void AppConfig_PropertyChanged(object? sender, PropertyChangedEventArgs? e)
        {
            if (e?.PropertyName == nameof(IAppConfiguration.IsDesktopAppAvailable))
            {
                IsConfiguratorEnabled = _appConfig.IsDesktopAppAvailable;
            }
        }

        /// <summary>
        /// Triggers when a property on a service row changes.
        /// </summary>
        private void Service_PropertyChanged(object? sender, PropertyChangedEventArgs? e)
        {
            if (e?.PropertyName == nameof(ServiceRowViewModel.IsChecked))
            {
                if (_isUpdatingSelectAll) return;
                UpdateSelectAllState();
                OnPropertyChanged(nameof(HasSelectedServices));
            }
        }

        /// <summary>
        /// Updates the <see cref="SelectAll"/> property based on the current state of all services.
        /// </summary>
        private void UpdateSelectAllState()
        {
            if (_isUpdatingSelectAll) return;

            _isUpdatingSelectAll = true;
            try
            {
                if (_services.Any() && _services.All(s => s.IsChecked))
                {
                    SelectAll = true;
                }
                else if (_services.Any(s => s.IsChecked))
                {
                    SelectAll = null;
                }
                else
                {
                    SelectAll = false;
                }
            }
            finally
            {
                _isUpdatingSelectAll = false;
            }
        }

        /// <summary>
        /// Creates a new <see cref="DispatcherTimer"/> configured with the application's refresh interval.
        /// </summary>
        private DispatcherTimer CreateTimer()
        {
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(_appConfig.RefreshIntervalInSeconds)
            };

            timer.Tick += OnTick;

            return timer;
        }

        /// <summary>
        /// Handles the <see cref="DispatcherTimer.Tick"/> event for refreshing services.
        /// Uses an <see cref="Interlocked"/> re-entrancy flag (<see cref="_isRefreshingFlag"/>) so an in-progress
        /// refresh causes subsequent ticks to return immediately; the timer itself is not stopped.
        /// </summary>
        private async void OnTick(object? sender, EventArgs? e)
        {
            if (Interlocked.CompareExchange(ref _isRefreshingFlag, 1, 0) == 1)
            {
                Logger.Debug("Timer tick skipped; a service refresh is already in flight.");
                return;
            }

            try
            {
                // Local copy pattern to protect against UI navigation/Search resets
                var cts = _cts;
                if (cts == null || cts.IsCancellationRequested) return;

                var token = cts.Token;

                await RefreshAllServicesAsync(token);
            }
            finally
            {
                Interlocked.Exchange(ref _isRefreshingFlag, 0);
            }
        }

        #endregion

        #region Service Commands

        /// <summary>
        /// Performs search of services asynchronously.
        /// </summary>
        private async Task SearchServicesAsync(object? parameter)
        {
            await ExecuteSearchPipelineAsync(
                async (token) =>
                {
                    // fetchAndApplyAsync 1 of 4 (runs inside the pipeline's step 5 & 6):
                    // fetch data off UI thread
                    var stopwatch = Stopwatch.StartNew();
                    var results = await Task.Run(() => ServiceCommands.SearchServicesAsync(SearchText, calculatePerf: true, token), token);
                    stopwatch.Stop();
                    Logger.Debug($"Fetched {results.Count} services in {stopwatch.ElapsedMilliseconds} ms");

                    // fetchAndApplyAsync 2 of 4: build the row view models off UI thread
                    stopwatch = Stopwatch.StartNew();
                    var vms = await Task.Run(() =>
                        results.Select(s => new ServiceRowViewModel(s, ServiceCommands, _cursorService)).ToList()
                    , token);
                    stopwatch.Stop();
                    Logger.Debug($"Created {vms.Count} ServiceRowViewModels in {stopwatch.ElapsedMilliseconds} ms");

                    // Superseded while the rows were being built (#1796): do not replace the newer search's grid.
                    if (token.IsCancellationRequested)
                    {
                        foreach (var vm in vms) vm.Dispose();
                        return 0;
                    }

                    // fetchAndApplyAsync 3 of 4: update collection on UI thread
                    await _dispatcher.InvokeAsync(() =>
                    {
                        // Re-checked on the UI thread: the callback is queued at Background priority, so a newer
                        // search can cancel this one between the check above and this point.
                        if (token.IsCancellationRequested)
                        {
                            foreach (var vm in vms) vm.Dispose();
                            return;
                        }

                        // Mutual exclusion: prevents the background refresh thread from
                        // accessing the collection while we are rebuilding it.
                        lock (_servicesLock)
                        {
                            // Explicitly dispose of existing ViewModels before clearing the collection
                            foreach (var oldVm in _services)
                            {
                                oldVm.PropertyChanged -= Service_PropertyChanged;
                                oldVm.Dispose();
                            }

                            _services.Clear();

                            // 1. Hook up property changed events first
                            foreach (var vm in vms)
                            {
                                vm.PropertyChanged += Service_PropertyChanged;
                            }

                            // 2. Add all items at once to trigger a single UI layout pass
                            _services.AddRange(vms);
                        }

                        // Properties updated outside the lock to avoid potential nested UI notifications
                        // while holding a synchronization primitive.
                        SelectAll = false;

                        // Notify that bulk action availability changed
                        OnPropertyChanged(nameof(HasSelectedServices));
                    }, DispatcherPriority.Background);

                    // Superseded while the apply callback was queued: the callback disposed the rows, so start no refresh.
                    if (token.IsCancellationRequested) return 0;

                    // fetchAndApplyAsync 4 of 4: refresh all service statuses and details in the background.
                    // Cancel any in-flight timer refresh targeting old row ViewModels and assign a fresh token source.
                    var oldCts = Interlocked.Exchange(ref _cts, new CancellationTokenSource());
                    Helpers.Helper.CancelAndDisposeSafely(oldCts);

                    var freshCts = _cts;
                    var refreshToken = freshCts?.Token ?? token;

                    _ = Task.Run(async () =>
                    {
                        // Wait out any canceling tick that is currently releasing _isRefreshingFlag
                        while (Interlocked.CompareExchange(ref _isRefreshingFlag, 1, 0) == 1)
                        {
                            if (refreshToken.IsCancellationRequested) return;
                            await Task.Delay(10, refreshToken).ConfigureAwait(false);
                        }

                        try
                        {
                            await RefreshAllServicesAsync(refreshToken);
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _isRefreshingFlag, 0);
                        }
                    }, refreshToken);

                    return vms.Count;
                },
                noneFormat: Strings.Footer_Service_None,
                oneFormat: Strings.Footer_Service_One,
                manyFormat: Strings.Footer_Service_Many,
                onPreFetchYieldAsync: async () =>
                {
                    // onPreFetchYieldAsync hook (runs inside the pipeline's step 3 & 4):
                    // allow WPF to repaint the button and show progress bar
                    await _dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                });
        }

        /// <summary>
        /// Surfaces a search-pipeline failure to the user as a modal warning dialog.
        /// </summary>
        protected override async Task HandleSearchExceptionAsync(Exception ex)
        {
            await _messageBoxService.ShowWarningAsync(Core.Resources.Strings.Msg_UnexpectedError, UiAppConfig.Caption);
        }

        /// <summary>
        /// Launches configuration for the given service.
        /// </summary>
        private async Task ConfigureServiceAsync(object? parameter)
        {
            await ServiceCommands.ConfigureServiceAsync(parameter as Service, cancellationToken: _cts?.Token ?? CancellationToken.None);
        }

        /// <summary>
        /// Imports XML configuration for services.
        /// </summary>
        private async Task ImportXmlConfigAsync(object? parameter)
        {
            await ServiceCommands.ImportXmlConfigAsync(cancellationToken: _cts?.Token ?? CancellationToken.None);
        }

        /// <summary>
        /// Imports JSON configuration for services.
        /// </summary>
        private async Task ImportJsonConfigAsync(object? parameter)
        {
            await ServiceCommands.ImportJsonConfigAsync(cancellationToken: _cts?.Token ?? CancellationToken.None);
        }

        /// <summary>
        /// Start all selected services.
        /// </summary>
        private Task StartSelectedAsync(object? parameter) =>
            ExecuteBulkOperationAsync(
                (s, token) =>
                {
                    return ServiceCommands.StartServiceAsync(s, showMessageBox: false, cancellationToken: token);
                },
                Strings.Confirm_StartSelectedServices,
                "Failed to start selected services",
                _cts?.Token ?? CancellationToken.None);

        /// <summary>
        /// Stop all selected services.
        /// </summary>
        private Task StopSelectedAsync(object? parameter) =>
            ExecuteBulkOperationAsync(
                (s, token) =>
                {
                    return ServiceCommands.StopServiceAsync(s, showMessageBox: false, cancellationToken: token);
                },
                Strings.Confirm_StopSelectedServices,
                "Failed to stop selected services",
                _cts?.Token ?? CancellationToken.None);

        /// <summary>
        /// Restart all selected services.
        /// </summary>
        private Task RestartSelectedAsync(object? parameter) =>
            ExecuteBulkOperationAsync(
                (s, token) =>
                {
                    return ServiceCommands.RestartServiceAsync(s, showMessageBox: false, cancellationToken: token);
                },
                Strings.Confirm_RestartSelectedServices,
                "Failed to restart selected services",
                _cts?.Token ?? CancellationToken.None);

        #endregion

        #region Help/Updates/About Commands

        /// <summary>
        /// Opens the Servy documentation page in the default browser.
        /// </summary>
        private async Task OpenDocumentationAsync(object? parameter)
        {
            await _helpService.OpenDocumentationAsync(UiAppConfig.Caption);
        }

        /// <summary>
        /// Checks for the latest Servy release on GitHub and prompts the user if an update is available.
        /// </summary>
        private async Task CheckUpdatesAsync(object? parameter)
        {
            await _helpService.CheckUpdatesAsync(UiAppConfig.Caption);
        }

        /// <summary>
        /// Displays the "About Servy" dialog with version and copyright information.
        /// </summary>
        private async Task OpenAboutDialogAsync(object? parameter)
        {
            await _helpService.OpenAboutDialogAsync(
               string.Format(Strings.Text_About,
               AppConfig.Version,
               Helper.GetBuiltWithFramework(),
               DateTime.Now.Year),
               UiAppConfig.Caption);
        }

        /// <summary>
        /// Asks the user to confirm the restart, then stores the language chosen in the menu and restarts.
        /// </summary>
        /// <param name="parameter">The <see cref="AppLanguage"/> value of the menu item.</param>
        private async Task SetLanguageAsync(object? parameter)
        {
            var selected = await LanguageSwitcher.ChangeAsync(LanguageSettingsPath, _language, parameter, _messageBoxService, UiAppConfig.Caption, true, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _language = selected;
            OnPropertyChanged(nameof(Language));
            OnPropertyChanged(nameof(IsSystemLanguageSelected));
            OnPropertyChanged(nameof(IsEnglishSelected));
            OnPropertyChanged(nameof(IsChineseSimplifiedSelected));
            OnPropertyChanged(nameof(IsFrenchSelected));
            OnPropertyChanged(nameof(IsGermanSelected));
            OnPropertyChanged(nameof(IsSpanishSelected));
            OnPropertyChanged(nameof(IsJapaneseSelected));
            OnPropertyChanged(nameof(IsItalianSelected));
            OnPropertyChanged(nameof(IsPortuguesePortugalSelected));
            OnPropertyChanged(nameof(IsPortugueseBrazilSelected));
            OnPropertyChanged(nameof(IsKoreanSelected));
            OnPropertyChanged(nameof(IsTraditionalChineseSelected));
        }

        /// <summary>
        /// Asks the user to confirm the restart, then stores the theme chosen in the menu and restarts.
        /// </summary>
        /// <param name="parameter">The <see cref="AppTheme"/> value of the menu item.</param>
        private async Task SetThemeAsync(object? parameter)
        {
            var selected = await ThemeSwitcher.ChangeAsync(ThemeSettingsPath, _theme, parameter, _messageBoxService, UiAppConfig.Caption, true, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _theme = selected;
            OnPropertyChanged(nameof(Theme));
            OnPropertyChanged(nameof(IsSystemThemeSelected));
            OnPropertyChanged(nameof(IsLightThemeSelected));
            OnPropertyChanged(nameof(IsDarkThemeSelected));
        }

        /// <summary>
        /// Asks the user to confirm the restart, then turns the information dialogs shown after a service state change
        /// on or off, stores the choice for both applications and restarts the application, which closes the Servy
        /// Desktop windows it launched. When the user declines, the stored and the in-force value do not change and the
        /// menu item falls back to the stored state.
        /// </summary>
        /// <param name="parameter">Unused.</param>
        private async Task ToggleShowInfoDialogsAsync(object? parameter)
        {
            var selected = await InfoDialogSettings.ChangeAsync(InfoDialogSettingsPath, _showInfoDialogs, !_showInfoDialogs, _messageBoxService, UiAppConfig.Caption, true, RestartApplication);

            // Raised even when nothing changed: the clicked item is checkable and must fall back to the stored state
            _showInfoDialogs = selected;
            ApplyShowInfoDialogs(selected);
            OnPropertyChanged(nameof(ShowInfoDialogs));
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Stops and cleans up the refresh timer to release resources and prevent references
        /// from keeping the UI Dispatcher alive. Should be called when the window or view model is closing.
        /// </summary>
        public void StopRefreshTimer()
        {
            // Thread-safe disposal pattern
            var oldCts = Interlocked.Exchange(ref _cts, null);
            Helpers.Helper.CancelAndDisposeSafely(oldCts);

            if (_refreshTimer != null)
            {
                _refreshTimer.Stop();         // Stop the timer
                _refreshTimer.Tick -= OnTick; // Unsubscribe event
                _refreshTimer = null;
            }
        }

        /// <summary>
        /// Ensures the refresh timer exists and is running. Creates the timer if it does not exist,
        /// and starts it if it is not already enabled.
        /// </summary>
        public void CreateAndStartTimer()
        {
            if (Volatile.Read(ref _isDisposed) != 0) return;

            // Resync state in case AppConfig changed while the Main tab was deactivated
            IsConfiguratorEnabled = _appConfig.IsDesktopAppAvailable;

            if (Volatile.Read(ref _cts) == null)
            {
                var candidate = new CancellationTokenSource();
                if (Interlocked.CompareExchange(ref _cts, candidate, null) != null)
                {
                    // Lost the race - another thread installed a CTS first.
                    candidate.Dispose();
                }
            }

            if (_refreshTimer == null)
            {
                _refreshTimer = CreateTimer();
            }

            // Start the timer only if it is not already running
            if (!_refreshTimer.IsEnabled)
            {
                _refreshTimer.Start();
            }
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Executes a bulk operation on all selected and installed services.
        /// </summary>
        /// <param name="operation">
        /// The asynchronous action delegate to execute for each service. Must handle any UI updates safely on the UI thread.
        /// </param>
        /// <param name="confirmMessage">Confirmation prompt displayed to the user before starting the operation.</param>
        /// <param name="logErrorMessage">Error message logged if the overall bulk operation fails.</param>
        /// <param name="token">Cancellation token to observe during execution.</param>
        private async Task ExecuteBulkOperationAsync(
            Func<Service?, CancellationToken, Task<bool>> operation,
            string confirmMessage,
            string logErrorMessage,
            CancellationToken token)
        {
            bool busyEntered = false;

            try
            {
                token.ThrowIfCancellationRequested();

                // 1. Identify selected and installed services
                var selectedServices = _services
                    .Where(s => s.IsInstalled && s.IsChecked)
                    .Select(s => s.Service)
                    .ToList();

                if (selectedServices.Count == 0)
                {
                    await _messageBoxService.ShowInfoAsync(Strings.Msg_NoServicesSelected, UiAppConfig.Caption);
                    return;
                }

                // 2. Request user confirmation
                if (!await _messageBoxService.ShowConfirmAsync(confirmMessage, UiAppConfig.Caption))
                    return;

                await SetBusyStateAsync(true);
                busyEntered = true;

                // 3. Dispatch all operations concurrently, at the shared hardware-aware ceiling.
                int maxDegreeOfParallelism = EffectiveParallelism;

                using (var throttler = new SemaphoreSlim(maxDegreeOfParallelism))
                {
                    var operationTasks = selectedServices.Select(async service =>
                    {
                        await throttler.WaitAsync(token).ConfigureAwait(false);
                        try
                        {
                            token.ThrowIfCancellationRequested();

                            bool success = await operation(service, token).ConfigureAwait(false);
                            return new { ServiceName = service?.Name ?? string.Empty, Success = success };
                        }
                        finally
                        {
                            throttler.Release();
                        }
                    }).ToList();

                    var results = await Task.WhenAll(operationTasks).ConfigureAwait(false);

                    // Filter out the failed ones
                    var failed = results.Where(r => !r.Success).Select(r => r.ServiceName).ToList();

                    // 4. Handle results and UI feedback
                    await await _dispatcher.InvokeAsync(new Func<Task>(async () =>
                    {
                        if (failed.Count == 0)
                        {
                            await InfoDialogSettings.ShowStateChangeAsync(_messageBoxService, _showInfoDialogs, Strings.Msg_OperationCompletedSuccessfully, UiAppConfig.Caption);
                        }
                        else
                        {
                            var message = failed.Count == selectedServices.Count
                                ? Strings.Msg_AllOperationsFailed
                                : string.Format(Strings.Msg_OperationCompletedWithErrorsDetails, string.Join(Strings.List_Separator, failed));

                            await _messageBoxService.ShowWarningAsync(message, UiAppConfig.Caption);
                        }
                    }));
                }
            }
            catch (OperationCanceledException)
            {
                // Expected cleanup execution path on application close
            }
            catch (Exception ex)
            {
                Logger.Error($"{logErrorMessage}.", ex);
            }
            finally
            {
                if (busyEntered)
                {
                    await SetBusyStateAsync(false);
                }
            }
        }

        /// <summary>
        /// Refresh all services description, status, startup type, user and installation state without blocking the UI thread.
        /// </summary>
        /// <param name="token">Explicit cancellation token to prevent mid-execution NullReferenceExceptions.</param>
        private async Task RefreshAllServicesAsync(CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();

                // 1. Take snapshot of services safely
                List<Service> snapshot;
                lock (_servicesLock)
                {
                    snapshot = _services.Select(r => r.Service).ToList();
                }

                if (snapshot.Count == 0)
                {
                    return; // nothing to refresh: skip the SCM enumeration and the DB read
                }

                // 2. Fetch OS Info in bulk (Off UI thread)
#if DEBUG
                var stopwatch = Stopwatch.StartNew();
#endif
                var allServicesList = await Task.Run(() => _serviceManager.GetAllServices(token), token);
#if DEBUG
                stopwatch.Stop();
                Logger.Debug($"GetAllServices finished in {stopwatch.ElapsedMilliseconds} ms");
#endif
                var allServicesDict = BuildUniqueNameDictionary(allServicesList, s => s.Name);

                // 3. Fetch all Repository DTOs in bulk. The tick reads only Pid, StartupType, Description, DisplayName,
                // RunAsLocalSystem, UserAccount and PreserveServiceState, none of them encrypted, so it does not decrypt: a record whose sensitive fields cannot be decrypted is then returned
                // as stored rather than degraded, and no password is decrypted for nothing (#7328, #6486).
                var allDtosList = await _serviceRepository.GetAllAsync(decrypt: false, token);
                var allDtosDict = BuildUniqueNameDictionary(allDtosList, d => d.Name);

                // 4. Process data collection in parallel
                // We collect the updates in thread-safe bags instead of applying them immediately
                var changedDtos = new System.Collections.Concurrent.ConcurrentBag<ServiceDto>();
                var uiUpdates = new System.Collections.Concurrent.ConcurrentBag<ServiceUpdateInfo>();
                int maxRefreshDegreeOfParallelism = EffectiveParallelism;

                await Task.Run(() =>
                {
                    Parallel.ForEach(
                        snapshot,
                        new ParallelOptions
                        {
                            MaxDegreeOfParallelism = maxRefreshDegreeOfParallelism,
                            CancellationToken = token
                        },
                        service =>
                        {
                            if (service == null || string.IsNullOrWhiteSpace(service.Name)) return;
                            allDtosDict.TryGetValue(service.Name, out var dto);

                            // Read the stored description BEFORE GetServiceUpdateInfo runs: it mutates the DTO it is
                            // given and returns that same reference, so by the time the write-back guard below is
                            // reached dto.Description already holds the service control manager's text (#7377)
                            var marked = DecryptionFailureMarker.IsPresent(dto?.Description);

                            // Collect updates without touching the UI model yet
                            var result = GetServiceUpdateInfo(service, allServicesDict, dto, token);

                            if (result.UpdateInfo != null)
                                uiUpdates.Add(result.UpdateInfo);

                            // Never write back a service whose STORED description carries a decryption failure marker:
                            // the drift the tick sees for such a row is the marker prefix itself rather than a metadata
                            // change, so the refresh tick is not what should rewrite it - the next real save strips the
                            // marker through DecryptionFailureMarker.Strip (#7334, #7377; the read no longer decrypts,
                            // see step 3, so the stored text is all there is to recognize such a row by)
                            if (result.UpdatedDto != null && !marked)
                                changedDtos.Add(result.UpdatedDto);
                        });
                }, token);

                // 5. Batch-Apply all UI updates to the UI thread in one go
                // This prevents the "Collection modified" crash by ensuring
                // property changes happen in a controlled, sequential batch.
                if (!uiUpdates.IsEmpty)
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        foreach (var info in uiUpdates)
                        {
                            ApplyServiceUpdate(info);
                        }

                        // Run this once after the batch finishes to stabilize the UI state
                        UpdateSelectAllState();
                    }, DispatcherPriority.Background, cancellationToken: token);
                }

                // 6. Write back the drifted metadata. The tick syncs only Description and StartupType, so it
                // writes only those two columns instead of upserting the whole DTO: a row read for display can
                // then never overwrite its own stored secrets, whatever state the in-memory copy is in (#7328).
                foreach (var dto in changedDtos)
                {
                    await _serviceRepository.UpdateDescriptionAndStartupTypeAsync(dto.Name, dto.Description, dto.StartupType, token);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on cancellation
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to refresh all services.", ex);
            }
        }

        /// <summary>
        /// Aggregates an enumerable collection of entities into a case-insensitive dictionary by name.
        /// Filters out blank entries and logs structured warning alerts for duplicate name variants.
        /// </summary>
        /// <typeparam name="T">The type of the entity model within the collection.</typeparam>
        /// <param name="sourceList">The incoming database or system source collection.</param>
        /// <param name="nameExtractor">A delegate to retrieve the naming string property from the entity.</param>
        /// <returns>
        /// A dictionary keyed by name using <see cref="StringComparer.OrdinalIgnoreCase"/>;
        /// blank names are skipped and case-insensitive duplicates keep the first occurrence (a warning is logged for the rest).
        /// </returns>
        private static Dictionary<string, T> BuildUniqueNameDictionary<T>(
            IEnumerable<T>? sourceList,
            Func<T, string?> nameExtractor) where T : class
        {
            var dictionary = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);

            if (sourceList == null) return dictionary;

            foreach (var item in sourceList)
            {
                string? name = nameExtractor(item);

                if (string.IsNullOrWhiteSpace(name))
                {
                    Logger.Warn("Service with no name ignored during refresh.");
                    continue;
                }

                if (!dictionary.ContainsKey(name))
                {
                    dictionary[name] = item;
                }
                else
                {
                    Logger.Warn($"Duplicate service name under OrdinalIgnoreCase ignored during refresh: '{name}'.");
                }
            }

            return dictionary;
        }

        /// <summary>
        /// Calculates what needs to change for one service without touching the UI models. When the stored description or
        /// startup type has drifted from the service control manager's, it writes the current values into
        /// <paramref name="serviceDto"/> in place and returns that same instance as the DTO to write back, unless the
        /// native details could not be read (<see cref="ServiceInfo.DetailsUnavailable"/>), in which case nothing is written back.
        /// The stored startup type of a service with <see cref="ServiceDto.PreserveServiceState"/> on is never synced from the
        /// service control manager: it keeps the configured automatic variant (#8384). A startup type that could not be read
        /// (<see cref="ServiceStartType.Unknown"/>) is shown on the row but never stored either (#8820).
        /// </summary>
        private (ServiceUpdateInfo? UpdateInfo, ServiceDto? UpdatedDto) GetServiceUpdateInfo(
            Service service,
            Dictionary<string, ServiceInfo> allServices,
            ServiceDto? serviceDto,
            CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();

                var update = new ServiceUpdateInfo(service);
                bool scmDetailsUnavailable = false;

                // 1. Evaluate OS Status First
                if (!string.IsNullOrWhiteSpace(service.Name) && allServices.TryGetValue(service.Name, out var info) && info != null)
                {
                    update.IsInstalled = true;
                    update.Status = info.Status;
                    update.StartupType = info.StartupType;
                    // An account the SCM query never returned is unknown, not Local System: keep the row's current value.
                    update.LogOnAs = info.DetailsUnavailable && string.IsNullOrEmpty(info.LogOnAs)
                        ? null
                        : ServiceMapper.GetLogOnAsDisplayName(info.LogOnAs);
                    update.Description = info.Description;
                    update.DisplayName = info.DisplayName;
                    scmDetailsUnavailable = info.DetailsUnavailable;
                }
                else
                {
                    update.IsInstalled = false;
                    update.Status = ServiceStatus.NotInstalled;
                }

                // 2. Determine if the wrapper is actually dead according to Windows
                bool isProcessDead = update.Status == ServiceStatus.Stopped || update.Status == ServiceStatus.NotInstalled;

                // 3. Prioritize DB PID, but force to null if the process is dead (Ignore Ghost PIDs)
                int? targetPid = isProcessDead ? null : (serviceDto?.Pid ?? service.Pid);

                // Gather metrics using the safe targetPid
                double? cpu = null;
                long? ram = null;
                if (targetPid.HasValue && targetPid.Value > 0)
                {
                    _processHelper.MaintainCache();
                    var metrics = _processHelper.GetProcessTreeMetrics(targetPid.Value);
                    cpu = metrics.CpuUsage;
                    ram = metrics.RamUsage;
                }

                update.CpuUsage = cpu;
                update.RamUsage = ram;

                if (update.StartupType == null && serviceDto != null && serviceDto.StartupType.HasValue)
                {
                    // ParseEnum accepts Unknown (0) because it is a declared member, but it cannot be installed.
                    update.StartupType = serviceDto.StartupType == (int)ServiceStartType.Unknown
                        ? AppConfig.DefaultStartupType
                        : ConfigParser.ParseEnum(serviceDto.StartupType, AppConfig.DefaultStartupType);
                }

                // The SCM does not know this service, so the stored description is the only authority:
                // never let the row's in-memory copy overwrite it. The same goes for the display name and the
                // log on account, shown the way the load maps them (ServiceDtoMapper.ToDomain, ServiceMapper.ToModelAsync).
                if (!update.IsInstalled && serviceDto != null)
                {
                    update.Description = serviceDto.Description ?? string.Empty;
                    update.DisplayName = serviceDto.DisplayName ?? string.Empty;
                    update.LogOnAs = (serviceDto.RunAsLocalSystem ?? AppConfig.DefaultRunAsLocalSystem)
                        ? Strings.Account_LocalSystem
                        : ServiceMapper.GetLogOnAsDisplayName(serviceDto.UserAccount);
                }

                ServiceDto? resultDto = null;
                if (serviceDto != null)
                {
                    // 4. Sync PID to UI. Because we use targetPid, this correctly pushes 'null'
                    // to the UI if the service crashed, even if the DB is stuck on 7020.
                    if (service.Pid != targetPid)
                    {
                        update.RequiresPidUpdate = true;
                        update.NewPid = targetPid;
                    }

                    // Check for DB metadata drift
                    var currentDescription = update.Description ?? service.Description;
                    var currentStartupType = update.StartupType ?? service.StartupType;

                    var dbDesc = serviceDto.Description ?? string.Empty;
                    var currDesc = currentDescription ?? string.Empty;

                    // A service that preserves its state across system reboots keeps its configured automatic variant in
                    // Servy.db while the SCM holds the live Manual/Automatic type, so its stored startup type is never synced
                    // from the SCM (#8384)
                    bool preservesState = serviceDto.PreserveServiceState == true;

                    // Unknown means the startup type could not be read, so it is not the SCM's value (#8820)
                    bool syncStartupType = !preservesState && currentStartupType.HasValue && currentStartupType.Value != ServiceStartType.Unknown;

                    bool descDrifted = !string.Equals(dbDesc, currDesc, StringComparison.Ordinal);
                    bool startupDrifted = syncStartupType && serviceDto.StartupType != (int)currentStartupType!.Value;

                    // A placeholder description and an unrefined start type are not the SCM's values:
                    // show them on the row, but never store them.
                    if (!scmDetailsUnavailable && (descDrifted || startupDrifted))
                    {
                        serviceDto.Description = currentDescription;
                        if (syncStartupType)
                        {
                            serviceDto.StartupType = (int)currentStartupType!.Value;
                        }

                        // Note: We are deliberately NOT modifying serviceDto.Pid here,
                        // leaving database writes exclusively to the wrapper.
                        resultDto = serviceDto;
                    }
                }
                else
                {
                    update.RequiresPidUpdate = true;
                    update.NewPid = null;
                }

                return (update, resultDto);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to prepare refresh for {service.Name}.", ex);
                return (null, null);
            }
        }

        /// <summary>
        /// Safely applies a gathered update to the UI model. Must be called from the UI thread.
        /// </summary>
        private void ApplyServiceUpdate(ServiceUpdateInfo info)
        {
            var service = info.Target;

            if (info.RequiresPidUpdate)
            {
                service.Pid = info.NewPid;
            }

            service.CpuUsage = info.CpuUsage;
            service.RamUsage = info.RamUsage;
            service.IsInstalled = info.IsInstalled;

            if (info.Status.HasValue && service.Status != info.Status.Value)
                service.Status = info.Status.Value;

            if (info.StartupType.HasValue && service.StartupType != info.StartupType.Value)
                service.StartupType = info.StartupType.Value;

            if (info.LogOnAs != null && service.LogOnAs != info.LogOnAs)
                service.LogOnAs = info.LogOnAs;

            if (info.Description != null && service.Description != info.Description)
                service.Description = info.Description;

            if (info.DisplayName != null && service.DisplayName != info.DisplayName)
                service.DisplayName = info.DisplayName;
        }

        /// <summary>
        /// Simple nested class to hold the results of background work.
        /// </summary>
        internal sealed class ServiceUpdateInfo
        {
            public Service Target { get; }

            public bool RequiresPidUpdate { get; set; }
            public int? NewPid { get; set; }
            public double? CpuUsage { get; set; }
            public long? RamUsage { get; set; }
            public bool IsInstalled { get; set; }
            public ServiceStatus? Status { get; set; }
            public ServiceStartType? StartupType { get; set; }
            public string? LogOnAs { get; set; }
            public string? Description { get; set; }
            public string? DisplayName { get; set; }

            public ServiceUpdateInfo(Service target)
            {
                Target = target;
            }
        }

        /// <summary>
        /// Sets the busy state and updates the mouse cursor accordingly without blocking the calling thread.
        /// </summary>
        private async Task SetBusyStateAsync(bool busy)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                IsBusy = busy;
                if (busy)
                {
                    _cursorService.SetWaitCursor();
                }
                else
                {
                    _cursorService.ResetCursor();
                }
            });
        }

        /// <summary>
        /// Removes a service from the services collection, unsubscribes from its events,
        /// and refreshes the view. This method is thread-safe and dispatches to the UI thread.
        /// </summary>
        /// <remarks>
        /// Also cancels any in-flight search via <see cref="SearchableViewModelBase.ClearActiveSearchContext"/>: its results
        /// would describe a list this removal has already changed. The search is abandoned silently -
        /// the footer keeps the previous search's row count until the next search runs.
        /// </remarks>
        public void RemoveService(string serviceName)
        {
            if (string.IsNullOrWhiteSpace(serviceName)) return;

            Action action = () =>
            {
                var stopwatch = Stopwatch.StartNew();
                ServiceRowViewModel? itemToRemove;

                lock (_servicesLock)
                {
                    itemToRemove = _services.FirstOrDefault(s =>
                        string.Equals(s.Service?.Name, serviceName, StringComparison.OrdinalIgnoreCase));
                    if (itemToRemove == null)
                    {
                        Logger.Warn($"RemoveService({serviceName}) called, but no matching service found in the collection.");
                        return;
                    }

                    itemToRemove.PropertyChanged -= Service_PropertyChanged;
                    _services.Remove(itemToRemove);
                }

                itemToRemove.Dispose();
                ServicesView.Refresh();

                stopwatch.Stop();
                Logger.Debug($"RemoveService({serviceName}) finished in {stopwatch.ElapsedMilliseconds} ms");
                ClearActiveSearchContext();
                UpdateSelectAllState();
                OnPropertyChanged(nameof(HasSelectedServices));
            };

            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.InvokeAsync(action, DispatcherPriority.Background);
            }
        }

        /// <summary>
        /// Refreshes the services list by re-running the search.
        /// </summary>
        public async Task RefreshAsync()
        {
            await SearchServicesAsync(null);
        }

        #endregion

        #region IDisposable implementation

        /// <summary>
        /// Protected virtual dispose method following the standard pattern.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _appConfig.PropertyChanged -= AppConfig_PropertyChanged;

                // Stop the main timer first so no more ticks reach ServiceCommands.
                StopRefreshTimer();

                // Dispose child VMs so their timers/CTS/tailers stop before we tear down
                // the shared ServiceCommands instance they still reference.
                PerformanceVM.Dispose();
                ConsoleVM.Dispose();
                DependenciesVM.Dispose();
                LogsVM.Dispose();

                // Drain the row VM list - unhook MainViewModel's handler and
                // dispose each row so its own Service.PropertyChanged unsubscription runs.
                lock (_servicesLock)
                {
                    foreach (var vm in _services)
                    {
                        vm.PropertyChanged -= Service_PropertyChanged;
                        vm.Dispose();
                    }
                    _services.Clear();
                }

                // Now safe to dispose the shared command engine.
                ServiceCommands.Dispose();
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}
