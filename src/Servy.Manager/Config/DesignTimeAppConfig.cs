using System.ComponentModel;

namespace Servy.Manager.Config
{
    /// <summary>
    /// A no-op implementation of <see cref="IAppConfiguration"/> designed for the XAML designer.
    /// </summary>
    /// <remarks>
    /// This prevents ArgumentNullExceptions in the MainViewModel constructor during design-time
    /// and ensures the UI remains responsive in Visual Studio or Blend.
    /// </remarks>
    public class DesignTimeAppConfig : IAppConfiguration
    {
        public bool IsDesktopAppAvailable => true;
        public bool ForceSoftwareRendering => false;

        /// <inheritdoc />
        public string? LanguageCode => null;

        public int RefreshIntervalInSeconds => Core.Config.AppConfig.DefaultRefreshIntervalInSeconds;
        public int PerformanceRefreshIntervalMs => Core.Config.AppConfig.DefaultMonitoringRefreshIntervalMs;
        public int ConsoleRefreshIntervalMs => Core.Config.AppConfig.DefaultMonitoringRefreshIntervalMs;
        public int DependenciesRefreshIntervalMs => Core.Config.AppConfig.DefaultMonitoringRefreshIntervalMs;

        public int ConsoleMaxLines => Core.Config.AppConfig.DefaultConsoleMaxLines;

        /// <inheritdoc />
        public int ConsoleMaxPausedServices => Core.Config.AppConfig.DefaultConsoleMaxPausedServices;

        /// <inheritdoc />
        public int PerformanceMaxCachedServices => Core.Config.AppConfig.DefaultPerformanceMaxCachedServices;

        /// <inheritdoc />
        public int DependenciesMaxCachedServices => Core.Config.AppConfig.DefaultDependenciesMaxCachedServices;

        public int LogsWindowDays => Core.Config.AppConfig.DefaultLogsWindowDays;
        public int SearchDebounceDelayMs => Core.Config.AppConfig.DefaultSearchDebounceDelayMs; // Standard UI responsiveness delay
        public int MaxBulkOperationParallelism => Core.Config.AppConfig.DefaultMaxBulkOperationParallelism;

        public string? DesktopAppPublishPath => Core.Config.AppConfig.DefaultDesktopAppPublishPath;

        public string ServicesHiddenColumns => string.Empty;
        public string LogsHiddenColumns => string.Empty;
        public bool IsDisplayNameColumnMigrated => false;

        public string MainWindowPlacement => string.Empty;
        public string ServicesColumnWidths => string.Empty;
        public string LogsColumnWidths => string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }
}
