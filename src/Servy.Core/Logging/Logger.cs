using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.IO;
using Servy.Core.Native;
using Servy.Core.Security;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Servy.Core.Logging
{
    /// <summary>
    /// Provides a thread-safe, fail-silent static logging utility for the Servy ecosystem.
    /// Uses <see cref="RotatingStreamWriter"/> to rotate logs by size and/or date interval
    /// (daily, weekly, monthly), preventing unbounded file growth.
    /// </summary>
    /// <remarks>
    /// While Servy's built-in entry points configure the logger in one call via <see cref="Initialize(string?, LogLevel, bool, int, DateRotationType, bool, int, string?)"/>,
    /// the individual runtime setters (<see cref="SetLogRotationSize"/>, <see cref="SetMaxBackupLogFiles"/>,
    /// <see cref="SetDateRotationType"/>, <see cref="SetUseLocalTimeForRotation"/>, and <see cref="SetLogLevel"/>)
    /// are intentionally retained as part of the public <c>Servy.Core</c> API for live reconfiguration.
    /// </remarks>
    public static class Logger
    {
        /// <summary>
        /// Matches any sequence of standard or Unicode line terminators
        /// </summary>
        private static readonly Regex LineBreakingRegex = new Regex(@"\r\n|[\r\n\u0085\u2028\u2029]",
            RegexOptions.Compiled,
            AppConfig.InputRegexTimeout);

        /// <summary>
        /// Matches non-printable vertical control spaces that shouldn't act as delimiters
        /// </summary>
        private static readonly Regex VerticalControlRegex = new Regex(@"[\v\f]", RegexOptions.Compiled, AppConfig.InputRegexTimeout);

        private static readonly object _lock = new object();
        private static volatile RotatingStreamWriter _writer;

        // Volatile int backing field for LogLevel to ensure visibility across threads on hot paths
        private static volatile int _currentLogLevel = (int)LogLevel.Info;

        private static string _fileName;
        private static string _logDirectory;
        private static bool _enableSizeRotation = AppConfig.DefaultEnableInternalLogSizeRotation;
        private static int _logRotationSizeMB = AppConfig.DefaultRotationSizeMB;
        private static DateRotationType _dateRotationType;
        private static bool _useLocalTimeForRotation;

        /// <summary>
        /// Gets the effective directory path where active log output is currently written.
        /// </summary>
        public static string EffectiveLogsPath => !string.IsNullOrEmpty(_logDirectory) ? _logDirectory : AppConfig.LogsFolderPath;

        /// <summary>
        /// The maximum number of backup log files to keep.
        /// Set to 0 to allow an unlimited number of backup files.
        /// </summary>
        private static int _maxBackupLogFiles = AppConfig.LoggerDefaultMaxBackupLogFiles;

        // Counters to limit fallback file growth
        private static int _initFallbackWriteCount = 0;
        private static int _logFallbackWriteCount = 0;

        // DEADLOCK GUARD: Tracks if the current thread is already actively processing a Log() request.
        [ThreadStatic]
        private static bool _isLogging;

        /// <summary>
        /// Pre-computed, uppercase string representations of LogLevels.
        /// Indexed directly by (int)LogLevel, so this array must carry one entry per
        /// loggable member of <see cref="LogLevel"/> in declaration order.
        /// LogLevel.None is a threshold sentinel and is never passed to Log().
        /// </summary>
        private static readonly string[] LevelStrings = new[]
        {
            "DEBUG", // LogLevel.Debug = 0
            "INFO",  // LogLevel.Info  = 1
            "WARN",  // LogLevel.Warn  = 2
            "ERROR"  // LogLevel.Error = 3
        };

        /// <summary>
        /// Initializes the logger with a specific file name and sets up the rotating stream.
        /// This should be called once at the beginning of the application lifecycle.
        /// </summary>
        /// <param name="fileName">The name of the log file (e.g., "Servy.Manager.log").</param>
        /// <param name="logLevel">The starting log level. Defaults to <see cref="LogLevel.Info"/>.</param>
        /// <param name="enableSizeRotation">Indicates whether to enable size-based log rotation. Defaults to <see cref="AppConfig.DefaultEnableInternalLogSizeRotation"/>.</param>
        /// <param name="logRotationSizeMB">The maximum size of the log file in MB before rotation. Defaults to 10MB.</param>
        /// <param name="dateRotationType">
        /// Specifies the interval (Daily, Weekly, Monthly) for time-based log rotation.
        /// Defaults to <see cref="DateRotationType.None"/>.
        /// </param>
        /// <param name="useLocalTimeForRotation">Indicates whether to use local system time for log rotation (Default: false (UTC)).</param>
        /// <param name="maxBackupLogFiles">The maximum number of backup files to retain. Defaults to 10. Set to 0 for unlimited backups.</param>
        /// <param name="logDirectory">
        /// An optional custom directory path for log files. Pass <c>null</c> (the default) to leave the
        /// currently configured directory unchanged; pass an empty string to reset it to
        /// <see cref="AppConfig.LogsFolderPath"/>. A non-empty value becomes the new log directory.
        /// </param>
        public static void Initialize(
            string fileName,
            LogLevel logLevel = LogLevel.Info,
            bool enableSizeRotation = AppConfig.DefaultEnableInternalLogSizeRotation,
            int logRotationSizeMB = AppConfig.DefaultRotationSizeMB,
            DateRotationType dateRotationType = DateRotationType.None,
            bool useLocalTimeForRotation = AppConfig.DefaultUseLocalTimeForRotation,
            int maxBackupLogFiles = AppConfig.LoggerDefaultMaxBackupLogFiles,
            string logDirectory = null
            )
        {
            lock (_lock)
            {
                _fileName = fileName;

                // Only override _logDirectory when a non-null custom path is explicitly provided.
                if (logDirectory != null)
                {
                    _logDirectory = logDirectory;
                }

                if (string.IsNullOrEmpty(_fileName))
                {
                    Shutdown();
                }

                Initialize(logLevel, enableSizeRotation, logRotationSizeMB, dateRotationType, useLocalTimeForRotation, maxBackupLogFiles);
            }
        }

        /// <summary>
        /// Configures and initializes the global logging state, including severity filters and rotation policies.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This method is thread-safe and can be called at runtime to reconfigure logging parameters.
        /// If an active log writer already exists, or if a filename was previously established, it is automatically
        /// reinitialized to immediately apply the new rotation and retention settings.
        /// </para>
        /// <para>
        /// Settings established here govern the behavior of the <c>InternalInitialize</c> process, which
        /// manages the physical file handles and archive logic for the calling application's log file.
        /// </para>
        /// </remarks>
        /// <param name="logLevel">The minimum severity level required for an entry to be recorded. Defaults to <see cref="LogLevel.Info"/>.</param>
        /// <param name="enableSizeRotation">Indicates whether to enable size-based log rotation. Defaults to <see cref="AppConfig.DefaultEnableInternalLogSizeRotation"/>.</param>
        /// <param name="logRotationSizeMB">The maximum size of the log file in MB before rotation occurs. Defaults to 10MB.</param>
        /// <param name="dateRotationType">
        /// Specifies the interval (Daily, Weekly, Monthly) for time-based log rotation.
        /// Defaults to <see cref="DateRotationType.None"/>.
        /// </param>
        /// <param name="useLocalTimeForRotation">Indicates whether to use local system time for log rotation (Default: false (UTC)).</param>
        /// <param name="maxBackupLogFiles">The maximum number of backup files to retain. Defaults to 10. Set to 0 for unlimited backups.</param>
        public static void Initialize(
            LogLevel logLevel = LogLevel.Info,
            bool enableSizeRotation = AppConfig.DefaultEnableInternalLogSizeRotation,
            int logRotationSizeMB = AppConfig.DefaultRotationSizeMB,
            DateRotationType dateRotationType = DateRotationType.None,
            bool useLocalTimeForRotation = AppConfig.DefaultUseLocalTimeForRotation,
            int maxBackupLogFiles = AppConfig.LoggerDefaultMaxBackupLogFiles
            )
        {
            lock (_lock)
            {
                _currentLogLevel = (int)logLevel;
                _enableSizeRotation = enableSizeRotation;
                _dateRotationType = dateRotationType;
                _useLocalTimeForRotation = useLocalTimeForRotation;

                // Validates and bounds inputs to align initialization policies with runtime API constraints
                _logRotationSizeMB = logRotationSizeMB > 0 ? logRotationSizeMB : AppConfig.DefaultRotationSizeMB;
                _maxBackupLogFiles = maxBackupLogFiles >= 0 ? maxBackupLogFiles : AppConfig.LoggerDefaultMaxBackupLogFiles;

                // Re-arm or cycle the writer if we have a valid baseline path,
                // ensuring re-initialization requests that follow a Shutdown() do not silently lose their state.
                if (!string.IsNullOrEmpty(_fileName))
                {
                    InternalInitialize();
                }
            }
        }

        /// <summary>
        /// Core initialization logic. Assumes lock is already acquired.
        /// </summary>
        private static void InternalInitialize()
        {
            if (string.IsNullOrEmpty(_fileName)) return;

            RotatingStreamWriter oldWriter = null;
            try
            {
                EnsureLogsDir();

                string logPath = Path.Combine(EffectiveLogsPath, _fileName);

                // Convert MB to Bytes for the underlying writer
                long rotationSizeInBytes = AppConfig.ToBytes(_logRotationSizeMB);

                // ROBUSTNESS: Instantiate the new stream writer in local space first.
                // This keeps the old writer online and fully serviceable for incoming logs
                // until the new resource is ready, eliminating the volatile null race window.
                var newWriter = new RotatingStreamWriter(
                    path: logPath,
                    enableSizeRotation: _enableSizeRotation,
                    rotationSizeInBytes: rotationSizeInBytes,
                    enableDateRotation: _dateRotationType != DateRotationType.None,
                    dateRotationType: _dateRotationType,
                    maxRotations: _maxBackupLogFiles,
                    useLocalTimeForRotation: _useLocalTimeForRotation
                );

                // ATOMIC SWAP: Capture the old writer context under lock, swap references,
                // and then cleanly tear down the legacy handle in a try/finally block.
                oldWriter = _writer;
                try
                {
                    _writer = newWriter;
                }
                finally
                {
                    oldWriter?.Dispose();
                }

                // Primary writer just came back online; allow another fallback budget.
                Interlocked.Exchange(ref _initFallbackWriteCount, 0);
                Interlocked.Exchange(ref _logFallbackWriteCount, 0);
            }
            catch (Exception ex)
            {
                try
                {
                    // Fail-silent, but limit writes to prevent disk exhaustion
                    if (Interlocked.Increment(ref _initFallbackWriteCount) <= AppConfig.LoggerMaxFallbackWrites)
                    {
                        EnsureLogsDir();
                        File.AppendAllText(Path.Combine(EffectiveLogsPath, "LoggerInitializationErrors.log"),
                            $"{FormatTimestampPrefix()} Failed to initialize logger with file '{_fileName}'. Exception: {ex}{Environment.NewLine}");
                    }
                }
                catch
                {
                    // Fail-silent
                }
            }
        }

        /// <summary>
        /// Sets the maximum size for log rotation in Megabytes.
        /// If the logger is already initialized, the underlying writer is recreated to apply the new limit.
        /// </summary>
        /// <param name="sizeMB">The size in MB. Must be greater than 0.</param>
        public static void SetLogRotationSize(int sizeMB)
        {
            lock (_lock)
            {
                if (sizeMB > 0 && _logRotationSizeMB != sizeMB)
                {
                    _logRotationSizeMB = sizeMB;

                    // If we have an active writer, recreate it to apply the new size constraint
                    if (_writer != null)
                    {
                        InternalInitialize();
                    }
                }
            }
        }

        /// <summary>
        /// Sets the maximum number of backup log files to retain.
        /// </summary>
        /// <param name="maxBackupLogFiles">Maximum number of backup files. Set to 0 for unlimited backups.</param>
        public static void SetMaxBackupLogFiles(int maxBackupLogFiles)
        {
            lock (_lock)
            {
                if (maxBackupLogFiles >= 0 && _maxBackupLogFiles != maxBackupLogFiles)
                {
                    _maxBackupLogFiles = maxBackupLogFiles;

                    // If we have an active writer, recreate it to apply the new max backup files constraint
                    if (_writer != null)
                    {
                        InternalInitialize();
                    }
                }
            }
        }

        /// <summary>
        /// Updates the date-based rotation strategy at runtime.
        /// </summary>
        /// <param name="dateRotationType">
        /// The new <see cref="DateRotationType"/> to apply (e.g., Daily, Weekly, Monthly, or None).
        /// </param>
        public static void SetDateRotationType(DateRotationType dateRotationType)
        {
            lock (_lock)
            {
                if (_dateRotationType != dateRotationType)
                {
                    _dateRotationType = dateRotationType;

                    if (_writer != null)
                    {
                        InternalInitialize();
                    }
                }
            }
        }

        /// <summary>
        /// Updates the time context used for log rotation calculations at runtime.
        /// </summary>
        /// <param name="useLocalTimeForRotation">
        /// <c>true</c> to rotate logs based on the server's local system time;
        /// <c>false</c> to use Coordinated Universal Time (UTC).
        /// </param>
        /// <remarks>
        /// <para>
        /// Changing this value at runtime triggers a thread-safe update. If a log writer is currently
        /// active, it will be re-initialized to ensure subsequent rotation checks immediately
        /// respect the new time context.
        /// </para>
        /// <para>
        /// Note: Transitioning from UTC to Local (or vice versa) while a log file is open may result
        /// in a one-time rotation delay or premature rotation if the offset between the two time
        /// standards crosses a rotation boundary (e.g., midnight).
        /// </para>
        /// <para>
        /// <b>Architectural Warning:</b> This configuration couples two distinct behavioral domains: log file rotation policy
        /// and log line token rendering. Modifying this setting dynamically at runtime will instantly alter the time-base format
        /// of all subsequent entries appended to active logs.
        /// </para>
        /// <para>
        /// This format drift can negatively affect downstream log indexers, automated SIEM regex ingestion rules, and forensic
        /// timeline reconstruction when troubleshooting across different infrastructure nodes.
        /// </para>
        /// </remarks>
        public static void SetUseLocalTimeForRotation(bool useLocalTimeForRotation)
        {
            lock (_lock)
            {
                if (_useLocalTimeForRotation != useLocalTimeForRotation)
                {
                    _useLocalTimeForRotation = useLocalTimeForRotation;

                    // If we have an active writer, recreate it to apply the new time context
                    if (_writer != null)
                    {
                        InternalInitialize();
                    }
                }
            }
        }

        /// <summary>
        /// Sets the minimum log level to be recorded.
        /// Messages below this level will be ignored.
        /// </summary>
        /// <param name="level">The new <see cref="LogLevel"/>.</param>
        public static void SetLogLevel(LogLevel level)
        {
            lock (_lock)
            {
                _currentLogLevel = (int)level;
            }
        }

        /// <summary>
        /// Logs a debug message and optional exception details at the DEBUG level.
        /// </summary>
        /// <param name="message">The operational message to log.</param>
        /// <param name="ex">An optional <see cref="Exception"/> to include in the log trace.</param>
        public static void Debug(string message, Exception ex = null)
        {
            WriteLeveled(LogLevel.Debug, message, ex);
        }

        /// <summary>
        /// Logs an informational message, optionally including detailed exception data.
        /// </summary>
        /// <param name="message">The informational message to log.</param>
        /// <param name="ex">An optional exception to include in the log entry. If provided, the exception is formatted and appended to the message.</param>
        /// <remarks>
        /// <para>
        /// This method checks the current <see cref="LogLevel"/> before proceeding. The log is only written
        /// if the system is configured for <see cref="LogLevel.Info"/> or more verbose output.
        /// </para>
        /// <para>
        /// When an exception is provided, it is processed via <c>FormatException</c> and appended to the
        /// message using the format: <c>{message} | Exception: {formattedException}</c>.
        /// </para>
        /// </remarks>
        public static void Info(string message, Exception ex = null)
        {
            WriteLeveled(LogLevel.Info, message, ex);
        }

        /// <summary>
        /// Logs a message at the WARN level.
        /// Use this for non-critical issues or unexpected states that do not halt execution.
        /// </summary>
        /// <param name="message">The warning message to log.</param>
        /// <param name="ex">An optional <see cref="Exception"/> to include in the log trace.</param>
        public static void Warn(string message, Exception ex = null)
        {
            WriteLeveled(LogLevel.Warn, message, ex);
        }

        /// <summary>
        /// Logs an error message and optional exception details at the ERROR level.
        /// </summary>
        /// <param name="message">The description of the error.</param>
        /// <param name="ex">An optional <see cref="Exception"/> to include in the log trace.</param>
        public static void Error(string message, Exception ex = null)
        {
            WriteLeveled(LogLevel.Error, message, ex);
        }

        /// <summary>
        /// Writes a multi-line report: the title, then every physical line of the body as its own
        /// entry, so a composed section layout survives the single-line contract that
        /// <see cref="Debug"/>, <see cref="Info"/>, <see cref="Warn"/> and <see cref="Error"/> enforce.
        /// Use it for structured dumps; the leveled methods stay single-line.
        /// </summary>
        /// <param name="level">The severity level of the report; skipped if below the configured minimum.</param>
        /// <param name="title">The report heading, written as its own entry.</param>
        /// <param name="body">The report body; every physical line becomes its own entry.</param>
        /// <remarks>
        /// Each emitted line carries its own timestamp and level, which is what keeps a report
        /// greppable. A leading indent is deliberately not added: <see cref="Log"/> sanitizes with
        /// <c>Trim()</c>, so leading whitespace cannot reach the file anyway.
        /// </remarks>
        public static void Report(LogLevel level, string title, string body)
        {
            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body)) return;

            if ((uint)level >= (uint)LevelStrings.Length || (LogLevel)_currentLogLevel > level) return;

            if (!string.IsNullOrEmpty(title))
            {
                Log(level, title);
            }

            if (string.IsNullOrEmpty(body)) return;

            // Split on LF and drop a trailing CR, so a body composed with either "\n" or
            // Environment.NewLine yields the same one-entry-per-line result.
            foreach (var line in body.Split('\n'))
            {
                Log(level, line.TrimEnd('\r'));
            }
        }

        /// <summary>
        /// Core logging logic that handles thread synchronization and delegated I/O via the rotating writer.
        /// </summary>
        /// <param name="level">The severity level enum.</param>
        /// <param name="message">The content of the log entry.</param>
        private static void Log(LogLevel level, string message)
        {
            // Defense in depth: LogLevel.None and out-of-range casts have no LevelStrings entry.
            if ((uint)level >= (uint)LevelStrings.Length) return;

            // Fast path: nothing to write to. Shutdown() is the only writer that nulls this.
            if (_writer == null) return;

            // DEADLOCK GUARD: If the underlying RotatingStreamWriter calls Logger.Warn/Error
            // during its rotation loop, it will synchronously re-enter this method on the same thread.
            // Sending it back to _writer.WriteLine will hit Monitor.Wait and permanently hang the thread.
            // Short-circuit the loop and write directly to the fallback file.
            if (_isLogging)
            {
                try
                {
                    if (Interlocked.Increment(ref _logFallbackWriteCount) <= AppConfig.LoggerMaxFallbackWrites)
                    {
                        EnsureLogsDir();
                        File.AppendAllText(Path.Combine(EffectiveLogsPath, "LoggerWriteErrors.log"),
                            $"{FormatTimestampPrefix()} RE-ENTRANT LOGGER AVOIDED: {message}{Environment.NewLine}");
                    }
                }
                catch { /* fail-silent */ }
                return;
            }

            // Pre-compute formatting, regex sanitization, and timestamping outside the global lock.
            // This minimizes critical section contention, allowing concurrent log entry formatting.
            string levelName = LevelStrings[(int)level];

            // Sanitize message into a single-line representation for better scannability
            string sanitizedMessage = SanitizeToSingleLine(message);

            // Format: [2026-05-06 08:58:20.123+01:00] [INFO] | Message text  OR  [2026-05-06 08:58:20.123Z] [INFO] | Message text
            string logEntry = $"{FormatTimestampPrefix()} [{levelName}] | {sanitizedMessage}";

            try
            {
                // Lock current thread context to block underlying I/O wrappers from calling back here
                _isLogging = true;

                lock (_lock)
                {
                    // Re-check under the lock: Shutdown() may have disposed and nulled the writer
                    // between the fast-path read and here. InternalInitialize swaps atomically and
                    // never publishes null, so a re-init cannot be observed as a gap.
                    if (_writer == null) return;

                    _writer.WriteLine(logEntry);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    // Fail-silent, but limit writes to prevent disk exhaustion.
                    // Interlocked is critical here as Log() can be called concurrently from multiple threads.
                    if (Interlocked.Increment(ref _logFallbackWriteCount) <= AppConfig.LoggerMaxFallbackWrites)
                    {
                        EnsureLogsDir();
                        File.AppendAllText(Path.Combine(EffectiveLogsPath, "LoggerWriteErrors.log"),
                            $"{FormatTimestampPrefix()} Failed to write log entry: {ex.Message}{Environment.NewLine}");
                    }
                }
                catch { /* truly fail-silent only as last resort */ }
            }
            finally
            {
                // Release context so next authentic log on this thread proceeds
                _isLogging = false;
            }
        }

        /// <summary>
        /// Gracefully shuts down the logger by disposing the underlying stream writer.
        /// </summary>
        public static void Shutdown()
        {
            lock (_lock)
            {
                if (_writer != null)
                {
                    try
                    {
                        _writer.Dispose();
                    }
                    catch
                    {
                        // Fail-silent
                    }
                    finally
                    {
                        _writer = null;
                    }
                }
            }
        }

        #region Private Helpers

        /// <summary>
        /// Centralized parameterized pipeline to eliminate code duplication across target logging severities.
        /// </summary>
        /// <param name="targetLevel">The severity level of this entry; skipped if below the configured minimum.</param>
        /// <param name="message">The log message.</param>
        /// <param name="ex">An optional exception; when present it is formatted and appended as " | Exception: ...".</param>
        private static void WriteLeveled(LogLevel targetLevel, string message, Exception ex)
        {
            if (string.IsNullOrEmpty(message) && ex == null) return;

            if ((LogLevel)_currentLogLevel <= targetLevel)
            {
                string entry = ex != null
                    ? (string.IsNullOrEmpty(message) ? FormatException(ex) : $"{message} | Exception: {FormatException(ex)}")
                    : message;
                Log(targetLevel, entry);
            }
        }

        /// <summary>
        /// Validates that the logging directory exists and applies the required security descriptors to protect log integrity.
        /// </summary>
        private static void EnsureLogsDir()
        {
            // Uses SecurityHelper to create the directory with specific permissions
            SecurityHelper.CreateSecureDirectory(EffectiveLogsPath, breakInheritance: false);
        }

        /// <summary>
        /// Formats an exception into a scannable, single-line representation with depth and length limits,
        /// handling multi-exception trees (like AggregateException and ReflectionTypeLoadException) completely.
        /// </summary>
        /// <param name="ex">The exception to format.</param>
        /// <returns>A formatted string with frame separators instead of newlines.</returns>
        private static string FormatException(Exception ex)
        {
            var sb = new StringBuilder();

            // Stack tracking for true tree traversal
            var nodeStack = new Stack<(Exception Exception, int Depth)>();
            nodeStack.Push((ex, 0));

            int currentStructuralDepth = 0;

            while (nodeStack.Count > 0)
            {
                var (current, depth) = nodeStack.Pop();

                if (depth >= AppConfig.LoggerMaxInnerExceptionDepth)
                {
                    if (currentStructuralDepth > 0)
                    {
                        sb.Append(" [Inner -> ... depth limit reached]");
                    }
                    continue;
                }

                // Close structural context tags if we drop down to a shallower/sibling path
                while (currentStructuralDepth > depth)
                {
                    sb.Append(']');
                    currentStructuralDepth--;
                }

                if (currentStructuralDepth > 0)
                {
                    sb.Append(" [Inner -> ");
                }

                currentStructuralDepth = depth + 1;

                // Append the core exception details
                // A Servy.Core message shown in the display language carries its English text for the log
                sb.Append(current.GetType().Name).Append(": ").Append(current.Data[NativeMethodsHelpers.LogMessageDataKey] as string ?? current.Message);

                if (!string.IsNullOrWhiteSpace(current.StackTrace))
                {
                    // Sanitize the stack trace for single-line output
                    var sanitizedStack = SanitizeToSingleLine(current.StackTrace);

                    sb.Append(" (at ").Append(sanitizedStack).Append(')');
                }

                // Hard size limit check to prevent OOM and disk pressure
                if (sb.Length > AppConfig.LoggerMaxFormattedExceptionLength)
                {
                    const string truncMarker = "... [truncated]";

                    // The structural depth tracks depth+1 so we offset it back by 1.
                    int reservedBrackets = Math.Max(0, currentStructuralDepth - 1);
                    int reserved = truncMarker.Length + reservedBrackets;
                    int target = Math.Max(0, AppConfig.LoggerMaxFormattedExceptionLength - reserved);

                    // Avoid splitting a UTF-16 surrogate pair
                    if (target > 0 && char.IsHighSurrogate(sb[target - 1]))
                    {
                        target--;
                    }

                    sb.Length = target;
                    sb.Append(truncMarker);

                    // Process until depth reaches 1 to explicitly close all outstanding open contexts
                    // and guarantee log scannability/regex parser safety during truncation events.
                    while (currentStructuralDepth > 1)
                    {
                        sb.Append(']');
                        currentStructuralDepth--;
                    }
                    return sb.ToString();
                }

                // Push child exceptions onto the execution stack in reverse order to preserve
                // canonical chronological sequence (Left-to-Right evaluation) during Pop phases.
                if (current is AggregateException agg)
                {
                    for (int i = agg.InnerExceptions.Count - 1; i >= 0; i--)
                    {
                        nodeStack.Push((agg.InnerExceptions[i], currentStructuralDepth));
                    }
                }
                else if (current is ReflectionTypeLoadException tl && tl.LoaderExceptions != null)
                {
                    for (int i = tl.LoaderExceptions.Length - 1; i >= 0; i--)
                    {
                        // Assign to a local variable to let the compiler safely infer nullability clearance
                        Exception loaderEx = tl.LoaderExceptions[i];
                        if (loaderEx != null)
                        {
                            nodeStack.Push((loaderEx, currentStructuralDepth));
                        }
                    }
                }
                else if (current.InnerException != null)
                {
                    nodeStack.Push((current.InnerException, currentStructuralDepth));
                }
            }

            // Close any outstanding structural contextual tracking tags safely
            // Because the root element does not emit an open bracket, we halt closing loops at depth 1.
            while (currentStructuralDepth > 1)
            {
                sb.Append(']');
                currentStructuralDepth--;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Generates a standardized timestamp prefix for log entries based on the current rotation configuration.
        /// </summary>
        /// <remarks>
        /// The prefix format is <c>[yyyy-MM-dd HH:mm:ss.fff{tz}]</c>.
        /// If <see cref="_useLocalTimeForRotation"/> is true, the local timezone offset is appended;
        /// otherwise, the UTC "Z" marker is used.
        /// </remarks>
        /// <returns>A formatted string containing the current high-precision timestamp and timezone indicator.</returns>
        private static string FormatTimestampPrefix()
        {
            var now = _useLocalTimeForRotation ? DateTime.Now : DateTime.UtcNow;
            string tzMarker = _useLocalTimeForRotation ? now.ToString("zzz", CultureInfo.InvariantCulture) : "Z";
            return $"[{now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}{tzMarker}]";
        }

        /// <summary>
        /// Collapses any line breaks / vertical control chars into a single scannable line.
        /// </summary>
        /// <param name="text">Text to sanitize.</param>
        private static string SanitizeToSingleLine(string text)
        {
            var s = LineBreakingRegex.Replace(text, " ; ");
            s = VerticalControlRegex.Replace(s, " ");
            return s.Trim();
        }

        #endregion
    }
}
