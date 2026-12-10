using Servy.Core.Config;
using System.Diagnostics;

namespace Servy.Core.Logging
{
    /// <summary>
    /// Logs messages to the Windows Event Log with Event IDs.
    /// </summary>
    public class EventLogLogger : IServyLogger
    {
        #region Private Fields

        private readonly object _eventLogLock = new object();
        private bool _isInitialized;

        // Volatile backing fields ensure thread visibility when updated dynamically
        private volatile int _currentLogLevel;
        private volatile bool _isEventLogEnabled;

        private readonly string _source;

        #endregion

        #region Properties

        /// <summary>
        /// Gets a value indicating whether logging to the Windows Event Log is enabled.
        /// </summary>
        public bool IsEventLogEnabled => _isEventLogEnabled;

        #endregion

        #region ILogger implementation

        /// <inheritdoc />
        public string? Prefix { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="EventLogLogger"/> class.
        /// </summary>
        /// <param name="source">The event source name used for logging.</param>
        /// <param name="level">Log level. Messages below this level are ignored.</param>
        /// <param name="isEventLogEnabled">Whether to enable writing to Windows Event Log.</param>
        /// <param name="prefix">Optional immutable prefix for this logger instance.</param>
        public EventLogLogger(
            string source,
            LogLevel level = LogLevel.Info,
            bool isEventLogEnabled = true,
            string? prefix = null)
        {
            _source = source;
            _isEventLogEnabled = isEventLogEnabled;
            _currentLogLevel = (int)level;

            // Sanitize and wrap the optional instance prefix if supplied.
            Prefix = string.IsNullOrWhiteSpace(prefix)
                ? null
                : $"[{ScopedEventLogLogger.SanitizePrefixSegment(prefix)}]";

            if (_isEventLogEnabled)
            {
                InitializeEventLog();
            }
        }

        /// <summary>
        /// Enables or disables the Windows Event Log writing.
        /// </summary>
        /// <param name="isEnabled">True to enable, false to disable.</param>
        public void SetIsEventLogEnabled(bool isEnabled)
        {
            lock (_eventLogLock)
            {
                if (isEnabled)
                {
                    if (!_isInitialized)
                    {
                        InitializeEventLog();
                        // InitializeEventLog sets _isEventLogEnabled to false on failure.
                    }
                    else
                    {
                        _isEventLogEnabled = true;
                    }
                }
                else
                {
                    _isEventLogEnabled = false;
                }
            }
        }

        /// <inheritdoc />
        public IServyLogger CreateScoped(string? prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                return this;
            }

            string sanitizedSegment = ScopedEventLogLogger.SanitizePrefixSegment(prefix);
            string combined = string.IsNullOrWhiteSpace(Prefix)
                ? $"[{sanitizedSegment}]"
                : $"{Prefix} [{sanitizedSegment}]";

            return new ScopedEventLogLogger(this, combined, (LogLevel)_currentLogLevel, _isEventLogEnabled);
        }

        /// <inheritdoc />
        public void SetLogLevel(LogLevel level)
        {
            _currentLogLevel = (int)level;
        }

        /// <inheritdoc />
        public void Debug(string message, Exception? ex = null)
        {
            DebugCore(_currentLogLevel, Format, message, ex);
        }

        /// <inheritdoc />
        public void Info(string message, Exception? ex = null)
        {
            WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Info, EventLogEntryType.Information, EventIds.Info, message, ex, Format, _isEventLogEnabled, Logger.Info);
        }

        /// <inheritdoc />
        public void Warn(string message, Exception? ex = null)
        {
            WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Warn, EventLogEntryType.Warning, EventIds.Warning, message, ex, Format, _isEventLogEnabled, Logger.Warn);
        }

        /// <inheritdoc />
        public void Error(string message, Exception? ex = null)
        {
            WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Error, EventLogEntryType.Error, EventIds.Error, message, ex, Format, _isEventLogEnabled, Logger.Error);
        }

        /// <inheritdoc />
        public void Report(LogLevel level, string title, string body)
        {
            WriteReport((LogLevel)_currentLogLevel, level, title, body, Format, _isEventLogEnabled);
        }

        #endregion

        #region IDisposable implementation

        /// <summary>
        /// Disables Windows Event Log output and resets initialization state for this logger instance.
        /// </summary>
        public void Dispose()
        {
            lock (_eventLogLock)
            {
                _isInitialized = false;
                _isEventLogEnabled = false;
            }
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Centralized <see cref="LogLevel.Debug"/> pipeline handler shared by <see cref="EventLogLogger"/> and its
        /// nested scoped logger, so the threshold check and the file-log-only routing are stated once.
        /// </summary>
        /// <param name="currentLevel">The active <see cref="LogLevel"/> threshold configured for the invoking scope.</param>
        /// <param name="format">A delegate used to apply instance-specific prefixing to the message.</param>
        /// <param name="message">The primary log text content.</param>
        /// <param name="ex">An optional <see cref="Exception"/> to be appended to the log.</param>
        private static void DebugCore(int currentLevel, Func<string, string> format, string message, Exception? ex)
        {
            if (string.IsNullOrEmpty(message)) return;

            if ((LogLevel)currentLevel <= LogLevel.Debug)
            {
                // Debug logs are traditionally skipped for Event Log to avoid clutter,
                // but we always keep the File Log.
                Logger.Debug(format(message), ex);
            }
        }

        /// <summary>
        /// Centralized parameterized log pipeline handler to eliminate code duplication across log severity variants.
        /// Orchestrates the conditional flow between the Windows Event Log sink and the secondary file system logger,
        /// while enforcing the log level threshold of the invoking logger scope and standardized message formatting.
        /// </summary>
        /// <param name="currentLevel">The active <see cref="LogLevel"/> threshold configured for the invoking scope.</param>
        /// <param name="targetLevel">The <see cref="LogLevel"/> required for this entry to be processed.</param>
        /// <param name="entryType">The <see cref="EventLogEntryType"/> to categorize the Windows Event Log entry.</param>
        /// <param name="eventId">The application-specific ID for the log entry.</param>
        /// <param name="message">The primary log text content.</param>
        /// <param name="ex">An optional <see cref="Exception"/> to be appended to the log.</param>
        /// <param name="formatSelector">A delegate used to apply instance-specific prefixing or structural sanitization to the message.</param>
        /// <param name="isEventLogSinkEnabled">Indicates whether the Windows Event Log sink is active for the current logger scope.</param>
        /// <param name="fileSink">The action delegate (e.g., <see cref="Logger.Info"/>) representing the file-based logging destination.</param>
        private void WriteLeveled(
            LogLevel currentLevel,
            LogLevel targetLevel,
            EventLogEntryType entryType,
            int eventId,
            string message,
            Exception? ex,
            Func<string, string> formatSelector,
            bool isEventLogSinkEnabled,
            Action<string, Exception?> fileSink)
        {
            if (string.IsNullOrEmpty(message)) return;

            if (currentLevel <= targetLevel)
            {
                var fullMessage = formatSelector(ex != null ? $"{message}\n{ex}" : message);
                if (isEventLogSinkEnabled)
                {
                    SafeWriteToEventLog(fullMessage, entryType, eventId);
                }
                fileSink(formatSelector(message), ex);
            }
        }

        /// <summary>
        /// Centralized report pipeline shared by <see cref="EventLogLogger"/> and its nested scoped
        /// logger. The Event Log renders newlines, so it receives the composed block verbatim as one
        /// entry exactly as <see cref="WriteLeveled"/> sends a message today; the file sink receives
        /// the report through <see cref="Logger.Report"/>, one timestamped entry per physical line.
        /// </summary>
        /// <param name="currentLevel">The active <see cref="LogLevel"/> threshold configured for the invoking scope.</param>
        /// <param name="targetLevel">The <see cref="LogLevel"/> required for this report to be processed.</param>
        /// <param name="title">The report heading.</param>
        /// <param name="body">The report body.</param>
        /// <param name="formatSelector">A delegate used to apply instance-specific prefixing to the message.</param>
        /// <param name="isEventLogSinkEnabled">Indicates whether the Windows Event Log sink is active for the current logger scope.</param>
        private void WriteReport(
            LogLevel currentLevel,
            LogLevel targetLevel,
            string title,
            string body,
            Func<string, string> formatSelector,
            bool isEventLogSinkEnabled)
        {
            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body)) return;

            // LogLevel.None is a threshold sentinel, not a report severity; Logger.Report drops it (and
            // out-of-range casts) too, so the Event Log sink must not write what the file sink discards.
            if (targetLevel < LogLevel.Debug || targetLevel >= LogLevel.None) return;

            if (currentLevel <= targetLevel)
            {
                // Debug stays file-only, to avoid Event Log clutter - the same rule DebugCore states.
                if (isEventLogSinkEnabled && targetLevel > LogLevel.Debug)
                {
                    var block = string.IsNullOrEmpty(body) ? title : $"{title}\n{body}";
                    MapEventLogCategory(targetLevel, out var entryType, out var eventId);
                    SafeWriteToEventLog(formatSelector(block), entryType, eventId);
                }

                Logger.Report(targetLevel, formatSelector(title), body);
            }
        }

        /// <summary>
        /// Maps a <see cref="LogLevel"/> onto the Windows Event Log entry type and event ID the
        /// leveled writers already use, so a report is categorized exactly as an Info, Warn or
        /// Error entry is.
        /// </summary>
        /// <param name="level">The report severity.</param>
        /// <param name="entryType">The matching <see cref="EventLogEntryType"/>.</param>
        /// <param name="eventId">The matching application-specific event ID.</param>
        private static void MapEventLogCategory(LogLevel level, out EventLogEntryType entryType, out int eventId)
        {
            switch (level)
            {
                case LogLevel.Error:
                    entryType = EventLogEntryType.Error;
                    eventId = EventIds.Error;
                    break;
                case LogLevel.Warn:
                    entryType = EventLogEntryType.Warning;
                    eventId = EventIds.Warning;
                    break;
                default:
                    entryType = EventLogEntryType.Information;
                    eventId = EventIds.Info;
                    break;
            }
        }

        /// <summary>
        /// Centralized wrapper used to write an entry to the Windows Event Log, enforcing message truncation rules
        /// and providing lazily synchronized registration safeguards across all domains.
        /// </summary>
        /// <param name="logName">The Windows Event Log to write to (e.g., Application).</param>
        /// <param name="source">The event source name.</param>
        /// <param name="message">The formatted log message to write.</param>
        /// <param name="type">The severity classification for the entry (Information, Warning, or Error).</param>
        /// <param name="eventId">The application-specific event ID.</param>
        /// <param name="ensureSourceRegistered">
        /// <see langword="true"/> to check the source and register it when missing, for callers with no
        /// initialization behind them; <see langword="false"/> for a caller that has already established
        /// the source exists. <see cref="EventLog.SourceExists"/> enumerates the subkeys of every log
        /// under HKLM, and on the instance path it runs once per entry written.
        /// </param>
        internal static void WriteRawToWindowsEventLog(string logName, string source, string message, EventLogEntryType type, int eventId, bool ensureSourceRegistered = true)
        {
            try
            {
                // Source registration check: verify structural setup bounds ahead of writing entries
                if (ensureSourceRegistered && !EventLog.SourceExists(source))
                {
                    EventLog.CreateEventSource(source, logName);
                }

                var safeMessage = message.Length > AppConfig.EventLogMessageMaxChars
                    ? message.Substring(0, Math.Max(0, AppConfig.EventLogMessageMaxChars - AppConfig.EventLogTruncationSuffix.Length)) + AppConfig.EventLogTruncationSuffix
                    : message;

                using (var instanceLog = new EventLog(logName))
                {
                    instanceLog.Source = source;
                    instanceLog.WriteEntry(safeMessage, type, eventId);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"EventLog raw static write failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Safely writes an entry to the Windows Event Log, truncating oversized messages
        /// and catching any transient I/O exceptions so the pipeline continues to file logging.
        /// </summary>
        /// <param name="message">The formatted log message.</param>
        /// <param name="type">The severity level of the event.</param>
        /// <param name="eventId">The application-specific event identifier.</param>
        private void SafeWriteToEventLog(string message, EventLogEntryType type, int eventId)
        {
            lock (_eventLogLock)
            {
                if (!_isInitialized) return;
            }

            // Delegate to the shared static writer so instance and static callers use the same
            // truncation and source-registration safeguards.
            // _isInitialized is only ever set true after InitializeEventLog has itself confirmed the
            // source exists and is bound to AppConfig.EventLogName, and it is cleared on every failure
            // path and on Dispose - so reaching here already proves the registration this would re-check.
            WriteRawToWindowsEventLog(AppConfig.EventLogName, _source, message, type, eventId, ensureSourceRegistered: false);
        }

        /// <summary>
        /// Initializes the EventLog component and ensures the event source exists.
        /// </summary>
        private void InitializeEventLog()
        {
            try
            {
                if (!EventLog.SourceExists(_source))
                {
                    EventLog.CreateEventSource(_source, AppConfig.EventLogName);
                }
                else
                {
                    var currentLog = EventLog.LogNameFromSourceName(_source, ".");
                    if (!string.Equals(currentLog, AppConfig.EventLogName, StringComparison.OrdinalIgnoreCase))
                    {
                        // Re-register requires DeleteEventSource + CreateEventSource (admin only).
                        // At minimum, refuse silent misrouting and tell the operator.
                        _isEventLogEnabled = false;
                        _isInitialized = false;
                        Logger.Error(
                            $"Event source '{_source}' is already registered to log '{currentLog}', " +
                            $"not '{AppConfig.EventLogName}'. Refusing to write to the wrong log - " +
                            "falling back to file-only logging. Run as admin and delete/recreate the source to fix.");
                        return;
                    }
                }

                _isInitialized = true;
                _isEventLogEnabled = true; // Ensure flag matches successful initialization
            }
            catch (Exception ex)
            {
                // If we fail to initialize (e.g. lack of admin rights),
                // we fall back to file-only logging.
                _isInitialized = false;
                _isEventLogEnabled = false;
                Logger.Error($"Failed to initialize Windows Event Log for source '{_source}'. Falling back to file-only logging.", ex);
            }
        }

        /// <summary>
        /// Formats a log message by prepending the <see cref="Prefix"/> if it is set.
        /// </summary>
        /// <param name="message">The original log message.</param>
        /// <returns>The formatted message with prefix if available.</returns>
        protected virtual string Format(string message)
        {
            // Since Prefix is now immutable, this is thread-safe.
            return string.IsNullOrWhiteSpace(Prefix) ? message : $"{Prefix} {message}";
        }

        #endregion

        #region ScopedLogger

        /// <summary>
        /// A lightweight wrapper that delegates logging to the parent <see cref="EventLogLogger"/> instance.
        /// Centralizes event source registration and message formatting across scoped contexts.
        /// </summary>
        /// <remarks>
        /// Scoped instances maintain their own independent LogLevel and enabled status.
        /// Enabling event logging on a scope also (re-)enables the parent ("self-heal").
        /// Disabling a scope never affects the parent.
        /// </remarks>
        private sealed class ScopedEventLogLogger : IServyLogger
        {
            private readonly EventLogLogger _parent;
            private volatile int _currentLogLevel;
            private volatile bool _isEventLogEnabled;

            /// <inheritdoc />
            public string? Prefix { get; }

            /// <summary>
            /// Initializes a new instance of the <see cref="ScopedEventLogLogger"/> class.
            /// </summary>
            /// <param name="parent">The parent logger instance that manages event source initialization.</param>
            /// <param name="prefix">The prefix for this scoped logger.</param>
            /// <param name="level">The active structural log level baseline context applied for filtering.</param>
            /// <param name="isEventLogEnabled">Specifies the initial pipeline tracking state for the Event Log sink.</param>
            public ScopedEventLogLogger(EventLogLogger parent, string prefix, LogLevel level, bool isEventLogEnabled)
            {
                _parent = parent;
                Prefix = prefix;

                // Structural configuration properties are bound atomically directly from the parameter pass
                // instead of performing multi-phase updates that cascade mutations back to the core parent layer.
                _currentLogLevel = (int)level;
                _isEventLogEnabled = isEventLogEnabled;
            }

            /// <inheritdoc />
            public void Debug(string message, Exception? ex = null)
            {
                DebugCore(_currentLogLevel, Format, message, ex);
            }

            /// <inheritdoc />
            public void Info(string message, Exception? ex = null)
            {
                _parent.WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Info, EventLogEntryType.Information, EventIds.Info, message, ex, Format, _isEventLogEnabled, Logger.Info);
            }

            /// <inheritdoc />
            public void Warn(string message, Exception? ex = null)
            {
                _parent.WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Warn, EventLogEntryType.Warning, EventIds.Warning, message, ex, Format, _isEventLogEnabled, Logger.Warn);
            }

            /// <inheritdoc />
            public void Error(string message, Exception? ex = null)
            {
                _parent.WriteLeveled((LogLevel)_currentLogLevel, LogLevel.Error, EventLogEntryType.Error, EventIds.Error, message, ex, Format, _isEventLogEnabled, Logger.Error);
            }

            /// <inheritdoc />
            public void Report(LogLevel level, string title, string body)
            {
                _parent.WriteReport((LogLevel)_currentLogLevel, level, title, body, Format, _isEventLogEnabled);
            }

            /// <inheritdoc />
            public void SetLogLevel(LogLevel level)
            {
                _currentLogLevel = (int)level;
            }

            /// <inheritdoc />
            public void SetIsEventLogEnabled(bool isEnabled)
            {
                if (isEnabled) _parent.SetIsEventLogEnabled(true);   // self-heal via parent
                _isEventLogEnabled = isEnabled;
            }

            /// <summary>
            /// No-op implementation. Holds no managed or unmanaged resources.
            /// </summary>
            public void Dispose() { /* no-op */ }

            /// <inheritdoc />
            public IServyLogger CreateScoped(string? prefix) => CreateScopedInstance(prefix);

            /// <summary>
            /// Factory method to construct a new scoped logger instance, ensuring proper prefix hierarchy
            /// and inheriting current operational settings (log level, enabled status) from the current scope.
            /// </summary>
            /// <param name="prefix">The logging label for the new scope; will be sanitized for structural safety.</param>
            /// <returns>
            /// An <see cref="IServyLogger"/> representing the child scope, or <c>this</c> if the prefix is null or whitespace.
            /// </returns>
            private IServyLogger CreateScopedInstance(string? prefix)
            {
                if (string.IsNullOrWhiteSpace(prefix))
                {
                    return this;
                }

                // Sanitize the segment to prevent user-supplied brackets from breaking log text token parsing.
                string sanitizedSegment = SanitizePrefixSegment(prefix);

                // Each segment is wrapped in its own brackets; user-supplied brackets are sanitized to parentheses.
                string combined = string.IsNullOrWhiteSpace(Prefix)
                    ? $"[{sanitizedSegment}]"
                    : $"{Prefix} [{sanitizedSegment}]";

                // Leverages explicit multi-argument constructor pass ensuring clean context inheritance
                // down to secondary nested downstream client contexts.
                return new ScopedEventLogLogger(_parent, combined, (LogLevel)_currentLogLevel, _isEventLogEnabled);
            }

            /// <summary>
            /// Replaces nested or structural bracket symbols with parenthetical characters to guarantee string tokenization integrity.
            /// </summary>
            /// <param name="segment">The prefix segment to sanitize.</param>
            /// <returns>
            /// <paramref name="segment"/> with every '[' replaced by '(' and every ']' by ')', trimmed of leading and trailing white space.
            /// </returns>
            internal static string SanitizePrefixSegment(string segment)
            {
                return segment.Replace('[', '(').Replace(']', ')').Trim();
            }

            /// <summary>
            /// Formats a log message by prepending the pre-constructed <see cref="Prefix"/> if it is set.
            /// </summary>
            /// <param name="message">The original log message.</param>
            /// <returns>The formatted message with structural prefixes if available.</returns>
            private string Format(string message)
            {
                // Prefix is now pre-wrapped safely in its own bracket sets (e.g., "[A]" or "[A] [B]")
                // so Format simply appends it directly without performing outer re-wrapping logic.
                return $"{Prefix} {message}";
            }
        }

        #endregion
    }
}
