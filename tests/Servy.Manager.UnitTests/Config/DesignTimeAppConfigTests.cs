using Servy.Manager.Config;
using System.ComponentModel;
using System.Reflection;
using Xunit;
using AppConfig = Servy.Core.Config.AppConfig;

namespace Servy.Manager.UnitTests.Config
{
    public class DesignTimeAppConfigTests
    {
        [Fact]
        public void DesignTimeAppConfig_Properties_ReturnExpectedValues()
        {
            // Arrange
            IAppConfiguration config = new DesignTimeAppConfig();

            // Act & Assert - UI visibility and state
            Assert.True(config.IsDesktopAppAvailable);
            Assert.False(config.ForceSoftwareRendering);

            // Assert - Language: not known at design time, so no --lang is passed on
            Assert.Null(config.LanguageCode);

            // Assert - Refresh Intervals
            Assert.Equal(AppConfig.DefaultRefreshIntervalInSeconds, config.RefreshIntervalInSeconds);
            Assert.Equal(AppConfig.DefaultMonitoringRefreshIntervalMs, config.PerformanceRefreshIntervalMs);
            Assert.Equal(AppConfig.DefaultMonitoringRefreshIntervalMs, config.ConsoleRefreshIntervalMs);
            Assert.Equal(AppConfig.DefaultMonitoringRefreshIntervalMs, config.DependenciesRefreshIntervalMs);

            // Assert - Limits and Thresholds
            Assert.Equal(AppConfig.DefaultConsoleMaxLines, config.ConsoleMaxLines);
            Assert.Equal(AppConfig.DefaultConsoleMaxPausedServices, config.ConsoleMaxPausedServices);
            Assert.Equal(AppConfig.DefaultPerformanceMaxCachedServices, config.PerformanceMaxCachedServices);
            Assert.Equal(AppConfig.DefaultDependenciesMaxCachedServices, config.DependenciesMaxCachedServices);
            Assert.Equal(AppConfig.DefaultLogsWindowDays, config.LogsWindowDays);
            Assert.Equal(AppConfig.DefaultSearchDebounceDelayMs, config.SearchDebounceDelayMs);
            Assert.Equal(AppConfig.DefaultMaxBulkOperationParallelism, config.MaxBulkOperationParallelism);

            // Assert - Paths
            Assert.Equal(AppConfig.DefaultDesktopAppPublishPath, config.DesktopAppPublishPath);

            // Assert - Column visibility: nothing is hidden at design time
            Assert.Equal(string.Empty, config.ServicesHiddenColumns);
            Assert.Equal(string.Empty, config.LogsHiddenColumns);

            // Assert - Migration flag: the stub reports the display-name column migration as not done
            Assert.False(config.IsDisplayNameColumnMigrated);

            // Assert - Window layout: nothing is persisted at design time, so the default layout applies
            Assert.Equal(string.Empty, config.MainWindowPlacement);
            Assert.Equal(string.Empty, config.ServicesColumnWidths);
            Assert.Equal(string.Empty, config.LogsColumnWidths);
        }

        [Fact]
        public void DesignTimeAppConfig_PropertyChanged_SubscribeAndUnsubscribeRaiseNothing()
        {
            // Arrange
            IAppConfiguration config = new DesignTimeAppConfig();
            var raisedCount = 0;
            PropertyChangedEventHandler handler = (s, e) => raisedCount++;

            // Act: Subscribe, read multiple configuration properties, and unsubscribe
            config.PropertyChanged += handler;
            _ = config.RefreshIntervalInSeconds;
            _ = config.ConsoleMaxLines;
            _ = config.DesktopAppPublishPath;
            config.PropertyChanged -= handler;

            // Assert: Verify that adding/removing the event handler is a complete no-op and never notifies subscribers
            Assert.Equal(0, raisedCount);
        }

        [Fact]
        public void DesignTimeAppConfig_PropertyChanged_DiscardsSubscribers()
        {
            // Arrange
            // An auto-implemented event compiles to a private backing field and would retain every
            // designer subscriber; the empty add/remove accessors compile to no field at all, which
            // is the whole reason this stub declares them explicitly.

            // Act
            var backingField = typeof(DesignTimeAppConfig)
                .GetField(nameof(IAppConfiguration.PropertyChanged), BindingFlags.Instance | BindingFlags.NonPublic);

            // Assert
            Assert.Null(backingField);
        }
    }
}
