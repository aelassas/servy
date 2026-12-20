using Microsoft.Win32.SafeHandles;
using Servy.Core.Config;
using Servy.Core.Enums;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Validation;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using System.Text.RegularExpressions;

namespace Servy.Core.IO
{
    /// <summary>
    /// Writes text to a file with automatic log rotation based on file size and/or a date interval
    /// (daily, weekly, or monthly). When a rotation trigger is met, the current file is renamed with a
    /// timestamp suffix and a new log file is started. When both modes are enabled, size rotation takes precedence.
    /// </summary>
    public class RotatingStreamWriter : IDisposable
    {
        /// <summary>
        /// Validates the rotated filename segment: a <c>yyyyMMdd_HHmmss</c> timestamp followed by any number of
        /// collision suffixes (e.g., <c>20260429_213213.(1).(2)</c>) produced during high-frequency rotations within a single second.
        /// </summary>
        private static readonly Regex _rotatedTimestampRegex = new Regex(@"^\d{8}_\d{6}(?:\.\(\d+\))*$", RegexOptions.Compiled, AppConfig.InputRegexTimeout);

        private const string RotationTimestampFormat = "yyyyMMdd_HHmmss";
        // length includes the leading dot
        private static readonly int RotationTimestampExtensionLength = RotationTimestampFormat.Length + 1;

        private bool _disposed;
        private readonly FileInfo _file;
        private StreamWriter? _writer;
        private FileStream? _baseStream;
        private readonly bool _enableSizeRotation;
        private readonly long _rotationSizeInBytes;
        private readonly bool _enableDateRotation;
        private readonly DateRotationType _dateRotationType;
        private readonly bool _useLocalTimeForRotation;
        private DateTime _lastRotationDate;
        private DateTime _pendingRotationDate; // Tracks the uncommitted date of an in-flight rotation
        private readonly int _maxRotations; // 0 = unlimited
        private int _consecutiveDeletionFailures;
        private readonly object _lock = new object();
        private readonly Func<DateTime> _timeProvider;
        private DateTime _oversizeWarningNextEligibleAt = DateTime.MinValue;

        /// <summary>
        /// Returns <c>true</c> when any ancestor directory of a full path is a junction, symbolic link or mount point.
        /// <c>null</c> when this writer does not refuse reparse points, which is the default; when set, every open,
        /// reopen, rotation rename and retention delete is checked (see the <c>refuseReparsePoints</c> constructor parameter).
        /// </summary>
        private readonly Func<string, bool>? _hasAncestorReparsePoint;

        /// <summary>
        /// Returns <c>true</c> when an opened file handle resolves to the given full path. Consulted only when
        /// <see cref="_hasAncestorReparsePoint"/> is set.
        /// </summary>
        private readonly Func<SafeFileHandle, string, bool> _handleNamesPath;

        /// <summary>
        /// Set once a reparse-point or final-path check refused the log file. From then on every write is dropped,
        /// so output capture to this file stays disabled for the lifetime of the writer.
        /// </summary>
        private bool _captureDisabled;

        /// <summary>
        /// A circuit-breaker flag that disables all rotation logic if a permanent failure occurs.
        /// This prevents infinite loops of failed moves that spike CPU usage.
        /// </summary>
        private bool _rotationDisabled;

        /// <summary>
        /// Indicates that a thread is currently moving the log file on disk.
        /// Other threads must wait to avoid opening a handle to a file that is about to be renamed.
        /// </summary>
        private bool _rotationInProgress;

        /// <summary>
        /// The timestamp when the circuit breaker will auto-reset to a half-open state.
        /// </summary>
        private DateTime _disabledCooldownUntil = DateTime.MinValue;

        // --- Cooldown and fast-fail constraints ---
        private DateTime _rotationCooldownUntil = DateTime.MinValue;

        /// <summary>
        /// How long <see cref="WaitForRotationToSettle"/> waits on <see cref="_lock"/> before giving up,
        /// in milliseconds. Defaults to <see cref="AppConfig.LogRotationWaitTimeoutMs"/>; exposed as a
        /// settable seam so tests can exercise the timeout arm without paying it in real wall-clock.
        /// </summary>
        internal int RotationWaitTimeoutMs { get; set; } = AppConfig.LogRotationWaitTimeoutMs;

        /// <summary>
        /// Initializes a new instance of the <see cref="RotatingStreamWriter"/> class.
        /// </summary>
        /// <param name="path">The path to the log file.</param>
        /// <param name="enableSizeRotation">
        /// Enables rotation when the log file exceeds the size specified
        /// in <paramref name="rotationSizeInBytes"/>.
        /// </param>
        /// <param name="rotationSizeInBytes">The maximum file size in bytes before rotating.</param>
        /// <param name="enableDateRotation">
        /// Enables rotation based on the date interval specified by <paramref name="dateRotationType"/>.
        /// </param>
        /// <param name="dateRotationType">
        /// Defines the date-based rotation schedule (daily, weekly, monthly, or none).
        /// <see cref="DateRotationType.None"/> disables date-based rotation even when
        /// <paramref name="enableDateRotation"/> is <c>true</c>.
        /// </param>
        /// <param name="maxRotations">The maximum number of rotated log files to keep. Set to 0 for unlimited.</param>
        /// <param name="useLocalTimeForRotation">Indicates whether to use local system time for log rotation (Default: false (UTC)).</param>
        /// <param name="timeProvider">The function to provide the current time. Defaults to system clock based on <paramref name="useLocalTimeForRotation"/>.</param>
        /// <param name="refuseReparsePoints">
        /// When <c>true</c>, the writer applies the same checks as <c>ProcessLauncher.TryOpenAppendWriter</c>: it refuses a
        /// log path whose directory (or any ancestor directory) or file is a junction, symbolic link or mount point, before
        /// and after creating the directory and again on every open, reopen and rotation rename; it compares the final path
        /// of every handle it opens with the intended path; and it deletes expired rotated files only through a handle whose
        /// final path was verified. A refusal during construction throws <see cref="IOException"/>; a refusal afterwards
        /// logs an error and disables output capture to this file. As in that method, an ancestor directory that is a volume mount
        /// point is allowed (see <see cref="Helper.HasAncestorReparsePoint(string)"/>). Defaults to <c>false</c>, which keeps the
        /// unchecked behaviour.
        /// </param>
        /// <exception cref="ArgumentException"><paramref name="path"/> is <c>null</c>, empty or whitespace.</exception>
        /// <exception cref="IOException">
        /// <paramref name="refuseReparsePoints"/> is <c>true</c> and the log directory, an ancestor directory or the log file is
        /// a junction, symbolic link or mount point.
        /// </exception>
        /// <remarks>
        /// When both size-based and date-based rotation are enabled,
        /// size rotation takes precedence. If a size-based rotation occurs,
        /// date-based rotation is skipped for that write.
        /// </remarks>
        public RotatingStreamWriter(
            string path,
            bool enableSizeRotation,
            long rotationSizeInBytes,
            bool enableDateRotation,
            DateRotationType dateRotationType,
            int maxRotations,
            bool useLocalTimeForRotation,
            Func<DateTime>? timeProvider = null,
            bool refuseReparsePoints = false)
            : this(
                path,
                enableSizeRotation,
                rotationSizeInBytes,
                enableDateRotation,
                dateRotationType,
                maxRotations,
                useLocalTimeForRotation,
                timeProvider,
                refuseReparsePoints ? new Func<string, bool>(Helper.HasAncestorReparsePoint) : null,
                HandleNamesPath)
        {
        }

        /// <summary>
        /// Test seam for the public constructor. It runs exactly the same sequence, with the ancestor reparse-point check
        /// and the handle-path check supplied by the caller so that their refusal branches can be exercised.
        /// </summary>
        /// <remarks>
        /// The public constructor forwards <see cref="Helper.HasAncestorReparsePoint(string)"/> (or <c>null</c> when
        /// reparse points are not refused) and <see cref="HandleNamesPath(SafeFileHandle, string)"/> unchanged, so a
        /// production call runs the same code with the same checks.
        /// </remarks>
        /// <param name="path">The path to the log file.</param>
        /// <param name="enableSizeRotation">Enables rotation when the log file exceeds <paramref name="rotationSizeInBytes"/>.</param>
        /// <param name="rotationSizeInBytes">The maximum file size in bytes before rotating.</param>
        /// <param name="enableDateRotation">Enables rotation based on <paramref name="dateRotationType"/>.</param>
        /// <param name="dateRotationType">Defines the date-based rotation schedule.</param>
        /// <param name="maxRotations">The maximum number of rotated log files to keep. Set to 0 for unlimited.</param>
        /// <param name="useLocalTimeForRotation">Indicates whether to use local system time for log rotation.</param>
        /// <param name="timeProvider">The function to provide the current time, or <c>null</c> for the system clock.</param>
        /// <param name="hasAncestorReparsePoint">
        /// Returns <c>true</c> when any ancestor directory of the given full path is a junction, symbolic link or mount
        /// point. <c>null</c> disables every reparse-point and final-path check.
        /// </param>
        /// <param name="handleNamesPath">
        /// Returns <c>true</c> when the opened handle resolves to the given full path. Returning <c>false</c> makes the
        /// open or delete fail closed.
        /// </param>
        /// <exception cref="ArgumentException"><paramref name="path"/> is <c>null</c>, empty or whitespace.</exception>
        /// <exception cref="IOException">
        /// <paramref name="hasAncestorReparsePoint"/> is set and the log directory, an ancestor directory or the log file is
        /// a junction, symbolic link or mount point.
        /// </exception>
        internal RotatingStreamWriter(
            string path,
            bool enableSizeRotation,
            long rotationSizeInBytes,
            bool enableDateRotation,
            DateRotationType dateRotationType,
            int maxRotations,
            bool useLocalTimeForRotation,
            Func<DateTime>? timeProvider,
            Func<string, bool>? hasAncestorReparsePoint,
            Func<SafeFileHandle, string, bool> handleNamesPath)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path cannot be null or empty.", nameof(path));
            }
            _hasAncestorReparsePoint = hasAncestorReparsePoint;
            _handleNamesPath = handleNamesPath;

            // Refuse a junctioned or symlinked log path before anything is created on disk.
            ThrowIfReparsePoint(path);

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Re-verify after the directory may have been created, as ProcessLauncher.TryOpenAppendWriter does.
            ThrowIfReparsePoint(path);

            _file = new FileInfo(path);
            _enableSizeRotation = enableSizeRotation;
            _rotationSizeInBytes = rotationSizeInBytes;
            _enableDateRotation = enableDateRotation;
            _dateRotationType = dateRotationType;
            _useLocalTimeForRotation = useLocalTimeForRotation;
            // Initialize the time provider. Defaults to the system clock based on configuration.
            _timeProvider = timeProvider ?? (() => _useLocalTimeForRotation ? DateTime.Now : DateTime.UtcNow);

            var now = _timeProvider();
            _lastRotationDate = File.Exists(path)
                ? (useLocalTimeForRotation ? File.GetLastWriteTime(path) : File.GetLastWriteTimeUtc(path))
                : now; // baseline for date rotation
            _maxRotations = maxRotations;
        }

        /// <summary>
        /// Returns whether an opened handle resolves to <paramref name="fullPath"/>, using
        /// <see cref="PathSecurityGuard.TryGetFinalPathByHandle(SafeFileHandle, out string)"/> and failing closed when the
        /// handle cannot be resolved.
        /// </summary>
        /// <param name="handle">The open file handle.</param>
        /// <param name="fullPath">The full path the handle was opened by.</param>
        /// <returns><c>true</c> when the handle names <paramref name="fullPath"/>, ignoring case; otherwise, <c>false</c>.</returns>
        private static bool HandleNamesPath(SafeFileHandle handle, string fullPath)
            => PathSecurityGuard.TryGetFinalPathByHandle(handle, out string finalPath)
               && PathSecurityGuard.HandleNamesValidatedPath(handle, finalPath, fullPath);

        /// <summary>
        /// Returns the refusal message when reparse points are refused and <paramref name="fullPath"/> has an ancestor
        /// directory, or is a file, that is a junction, symbolic link or mount point.
        /// </summary>
        /// <param name="fullPath">The full path of the log file to check.</param>
        /// <param name="action">The operation being refused (for example "open"), used in the message.</param>
        /// <returns>The refusal message, or <c>null</c> when the path passes or reparse points are not refused.</returns>
        private string? FindReparsePoint(string fullPath, string action)
        {
            if (_hasAncestorReparsePoint == null)
            {
                return null;
            }

            if (_hasAncestorReparsePoint(fullPath))
            {
                return $"Refusing to {action} log file '{fullPath}': a directory in the path is a junction, symbolic link, or mount point.";
            }

            if (File.Exists(fullPath) && new FileInfo(fullPath).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return $"Refusing to {action} log file '{fullPath}': the file is a junction, symbolic link, or mount point.";
            }

            return null;
        }

        /// <summary>
        /// Throws when reparse points are refused and <paramref name="path"/> fails <see cref="FindReparsePoint(string, string)"/>.
        /// </summary>
        /// <param name="path">The log file path as passed to the constructor.</param>
        /// <exception cref="IOException">The path has a junction, symbolic link or mount point in it.</exception>
        private void ThrowIfReparsePoint(string path)
        {
            string? refusal = FindReparsePoint(Path.GetFullPath(path), "open");
            if (refusal != null)
            {
                throw new IOException(refusal);
            }
        }

        /// <summary>
        /// Logs <paramref name="reason"/> as an error, closes the current handle and disables output capture to this file
        /// for the lifetime of the writer.
        /// </summary>
        /// <param name="reason">The refusal message.</param>
        private void DisableCapture(string reason)
        {
            Logger.Error($"{reason} Output capture to this file is disabled.");
            lock (_lock)
            {
                _captureDisabled = true;
                CloseWriter();
            }
        }

        /// <summary>
        /// Deletes an expired rotated file through a handle whose final path was verified, so a junction or symbolic link
        /// swapped in after enumeration cannot redirect the delete.
        /// </summary>
        /// <param name="path">The rotated file to delete.</param>
        /// <param name="refusal">When this method returns <c>false</c>, the refusal message; otherwise <c>null</c>.</param>
        /// <returns><c>true</c> when the file was marked for deletion; <c>false</c> when a check refused it.</returns>
        /// <exception cref="Win32Exception">The verified handle could not be marked for deletion.</exception>
        private bool TryDeleteThroughVerifiedHandle(string path, out string? refusal)
        {
            string fullPath = Path.GetFullPath(path);
            refusal = FindReparsePoint(fullPath, "delete");
            if (refusal != null)
            {
                return false;
            }

            using (var stream = FileSystemAclExtensions.Create(
                fileInfo: new FileInfo(fullPath),
                mode: FileMode.Open,
                rights: FileSystemRights.Delete | FileSystemRights.ReadData,
                share: FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1,
                options: FileOptions.None,
                fileSecurity: null))
            {
                if (!_handleNamesPath(stream.SafeFileHandle, fullPath))
                {
                    refusal = $"Refusing to delete log file '{fullPath}': the opened handle does not resolve to that path.";
                    return false;
                }

                // The file is removed when this verified handle closes.
                var disposition = new NativeMethods.FILE_DISPOSITION_INFO { DeleteFile = 1 };
                if (!NativeMethods.SetFileInformationByHandle(
                    stream.SafeFileHandle,
                    NativeMethods.FileDispositionInfoClass,
                    ref disposition,
                    (uint)Marshal.SizeOf(typeof(NativeMethods.FILE_DISPOSITION_INFO))))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }

            return true;
        }

        /// <summary>
        /// Initializes the underlying <see cref="FileStream"/> and <see cref="StreamWriter"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Uses <see cref="FileMode.Append"/> to ensure that the file pointer is always positioned
        /// at the true end-of-file, preventing "NULL holes" during concurrent access or process restarts.
        /// </para>
        /// <para>
        /// The <see cref="StreamWriter"/> is configured with <see cref="StreamWriter.AutoFlush"/> enabled
        /// and uses UTF-8 encoding without a Byte Order Mark (BOM) for compatibility with Unix-style log viewers.
        /// </para>
        /// <para>
        /// When reparse points are refused, the path is checked before the open and the handle's final path is compared
        /// with it after the open; a refusal leaves <see cref="_writer"/> <c>null</c> and disables output capture.
        /// </para>
        /// </remarks>
        private void InitializeWriter()
        {
            string? refusal = FindReparsePoint(_file.FullName, "open");
            if (refusal != null)
            {
                DisableCapture(refusal);
                return;
            }

            // Native Win32 Atomic Append:
            // Explicitly using FileSystemRights.AppendData forces the Win32 kernel to drop FILE_WRITE_DATA.
            // The OS will now physically reject any write that doesn't go to the true EOF,
            // completely eliminating NULL holes even if an external process clears the file.
            _baseStream = FileSystemAclExtensions.Create(
                fileInfo: _file,
                mode: FileMode.Append,
                rights: FileSystemRights.AppendData, // The strict Win32 flag FileSystemRights.AppendData
                share: FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                options: FileOptions.None,
                fileSecurity: null);

            // Verify the handle landed on the intended file, defending against a junction or symlink swapped in after the check.
            if (_hasAncestorReparsePoint != null && !_handleNamesPath(_baseStream.SafeFileHandle, _file.FullName))
            {
                DisableCapture($"Refusing to open log file '{_file.FullName}': the opened handle does not resolve to that path.");
                return;
            }

            _writer = new StreamWriter(_baseStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) // UTF-8 without BOM
            {
                AutoFlush = true
            };
        }

        /// <summary>
        /// Waits for an in-flight log rotation to complete.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the in-flight rotation settled or no rotation was in progress;
        /// <c>false</c> if waiting timed out while rotation remained in progress, signaling callers
        /// to skip/defer stream operations to avoid attaching handles mid-rename.
        /// </returns>
        /// <remarks>
        /// The caller must hold <see cref="_lock"/>.
        /// </remarks>
        private bool WaitForRotationToSettle()
        {
            // Block other threads from writing, flushing, or disposing
            // while the physical File.Move is taking place.
            while (_rotationInProgress)
            {
                // ROBUSTNESS: Use the timed overload of Monitor.Wait to prevent permanent thread freezes
                // if PerformPhysicalRotation deadlocks or drops its PulseAll invocation.
                if (!Monitor.Wait(_lock, RotationWaitTimeoutMs))
                {
                    // Do NOT clear _rotationInProgress = false here!
                    // Forcefully resetting the state gate while PerformPhysicalRotation is still running File.Move
                    // allows waiting writers to call InitializeWriter() and attach a new handle to _file.FullName.
                    // Because FileShare.Delete is active, Windows permits the move to complete, silently redirecting
                    // subsequent writes into the rotated/archived log file (#6873).
                    Logger.Warn(
                        $"Log rotation lock timed out after {RotationWaitTimeoutMs}ms for '{_file.Name}'. " +
                        "Rotation is taking longer than expected; skipping write on this thread to avoid misdirecting log output.");

                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Writes a line to the log file and checks for rotation.
        /// </summary>
        /// <param name="line">The line of text to write.</param>
        public void WriteLine(string line)
        {
            WriteInternal(w => w.WriteLine(line));
        }

        /// <summary>
        /// Writes text to the log file without adding a newline, checking for rotation.
        /// </summary>
        /// <param name="text">The text to write.</param>
        public void Write(string text)
        {
            WriteInternal(w => w.Write(text));
        }

        /// <summary>
        /// Shared internal logic for writing to the underlying stream and triggering rotation checks.
        /// </summary>
        /// <param name="writeAction">The specific write operation to perform on the <see cref="StreamWriter"/>.</param>
        private void WriteInternal(Action<StreamWriter> writeAction)
        {
            string? pathToRotate = null;
            string? targetRotatedPath = null;

            lock (_lock)
            {
                if (!WaitForRotationToSettle())
                {
                    // Rotation is taking longer than LogRotationWaitTimeoutMs.
                    // Skip this write pass instead of force-opening a handle on _file.FullName.
                    return;
                }

                // Check disposal *after* waking up, in case Dispose was called while we waited
                if (_disposed) return;

                // A reparse-point or final-path refusal disabled capture to this file for good.
                if (_captureDisabled) return;

                // 1. Lazy Initialize if null (first run, just rotated, or the file was deleted or renamed by another process)
                if (_writer == null)
                {
                    InitializeWriter();
                }

                // Execute the provided write action (Write or WriteLine)
                if (_writer != null)
                {
                    writeAction(_writer);

                    // AutoFlush is true in InitializeWriter, but explicit flush ensures
                    // the FileInfo.Length is accurate for the next CheckRotation call.
                    _writer.Flush();
                }

                // 2. Check if we need to rotate
                (pathToRotate, targetRotatedPath) = CheckRotation();
                if (pathToRotate != null && targetRotatedPath != null)
                {
                    _rotationInProgress = true;
                }
            }

            // Perform the physical file move and retry logic completely outside the lock
            // to prevent blocking other threads during I/O-intensive rotation operations.
            if (pathToRotate != null && targetRotatedPath != null)
            {
                try
                {
                    PerformPhysicalRotation(pathToRotate, targetRotatedPath);
                }
                finally
                {
                    lock (_lock)
                    {
                        _rotationInProgress = false;
                        Monitor.PulseAll(_lock); // Wake up waiting writers
                    }
                }
            }
        }

        /// <summary>
        /// Determines whether a date-based rotation should occur
        /// based on the configured <see cref="DateRotationType"/>.
        /// </summary>
        private bool ShouldRotateByDate(DateTime now)
        {
            switch (_dateRotationType)
            {
                case DateRotationType.Daily:
                    // A DST transition repeats or skips an hour within a single local date, so it can never
                    // advance now.Date twice for the same logical day; the date comparison is sufficient.
                    return now.Date > _lastRotationDate.Date;

                case DateRotationType.Weekly:
                    if (now.Date <= _lastRotationDate.Date) return false;   // backward/same-day clock: never rotate

                    var lastWeek = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(
                        _lastRotationDate, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
                    var thisWeek = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(
                        now, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);

                    // ROBUSTNESS: Ensure year-over-year transitions where both dates fall in GetWeekOfYear week 1
                    // do not bypass rotation when a full calendar year has actually passed.
                    return (now.Date - _lastRotationDate.Date).TotalDays >= 7 || thisWeek != lastWeek;

                case DateRotationType.Monthly:
                    if (now.Date <= _lastRotationDate.Date) return false;
                    return now.Month != _lastRotationDate.Month || now.Year != _lastRotationDate.Year;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Determines whether the current log file should be rotated,
        /// based on enabled rotation modes (size and/or date).
        /// If rotation is required, detaches the writer and returns the target paths.
        /// If the file no longer exists at its path (deleted or renamed by another process), detaches the writer
        /// so that the next write recreates the file there, and returns no paths.
        /// </summary>
        private (string? oldPath, string? newPath) CheckRotation()
        {
            var now = _timeProvider();

            // Checked before the circuit breaker and the IO cooldown below, so a deleted or renamed file is noticed
            // even while rotation is disabled.
            if (_writer != null)
            {
                _file.Refresh();
                if (!_file.Exists)
                {
                    // Another process deleted or renamed the file while we held it open (FileShare.Delete), so the handle
                    // now writes to an unnamed or renamed file. Drop it so the next write recreates the file at the configured path.
                    CloseWriter();
                    Logger.Warn($"Log file '{_file.FullName}' no longer exists; it will be recreated on the next write.");
                    return (null, null);
                }
            }

            // Self-Healing Circuit Breaker: Try to clear a disabled state after a cool-off period.
            if (_rotationDisabled)
            {
                if (now > _disabledCooldownUntil)
                {
                    Logger.Info($"Log rotation circuit breaker resetting for '{_file.Name}'. Attempting rotation again.");
                    _rotationDisabled = false;
                }
                else
                {
                    // Optionally log a warning if file size gets egregiously large while disabled
                    _file.Refresh();
                    if (_enableSizeRotation && _file.Exists && _file.Length > _rotationSizeInBytes * 2 && now >= _oversizeWarningNextEligibleAt)
                    {
                        Logger.Warn($"Log rotation is currently disabled due to previous errors. File '{_file.Name}' has exceeded twice its max size ({_file.Length} bytes).");
                        _oversizeWarningNextEligibleAt = _disabledCooldownUntil;
                    }
                    return (null, null);
                }
            }

            if (_writer == null) return (null, null);

            // If we recently failed a rotation due to an IO lock, bypass rotation checks
            // until the short IO cooldown expires to prevent pipe stalling.
            if (now < _rotationCooldownUntil) return (null, null);

            long currentLength = _file.Length;

            bool rotateBySize = false;
            bool rotateByDate = false;

            // --- SIZE ROTATION ---
            if (_enableSizeRotation && _rotationSizeInBytes > 0 && currentLength >= _rotationSizeInBytes)
            {
                rotateBySize = true;
            }

            if (rotateBySize)
            {
                return PrepareRotation(now);
            }

            // --- DATE ROTATION ---
            if (_enableDateRotation)
            {
                rotateByDate = ShouldRotateByDate(now);
            }

            if (rotateByDate)
            {
                return PrepareRotation(now);
            }

            return (null, null);
        }

        /// <summary>
        /// Atomically detaches the writer from the current log file and constructs the rotation paths.
        /// </summary>
        private (string oldPath, string newPath) PrepareRotation(DateTime now)
        {
            CloseWriter();

            var timestamp = now.ToString(RotationTimestampFormat, CultureInfo.InvariantCulture);

            var directory = Path.GetDirectoryName(_file.FullName) ?? AppFoldersHelper.GetAppDirectory();
            var fileNameWithoutExt = Path.GetFileNameWithoutExtension(_file.FullName);
            var extension = Path.GetExtension(_file.FullName);

            var newFileName = $"{fileNameWithoutExt}.{timestamp}{extension}";
            var rotatedPath = Path.Combine(directory, newFileName);

            // Set the short IO cooldown immediately inside the lock so subsequent concurrent writes
            // don't try to rotate the detached file while the physical move is pending.
            _rotationCooldownUntil = now.AddMilliseconds(AppConfig.LogRotationCooldownMs);

            // Store the rotation date as pending. It will only be committed upon physical success.
            _pendingRotationDate = now;

            return (_file.FullName, rotatedPath);
        }

        /// <summary>
        /// Generates a unique file path by inserting a numeric suffix before the file extension if the file already exists.
        /// </summary>
        private static string GenerateUniqueFileName(string basePath)
        {
            if (!File.Exists(basePath))
                return basePath;

            string? directory = Path.GetDirectoryName(basePath);
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException($"Cannot determine directory from path: {basePath}", nameof(basePath));
            string fileName = Path.GetFileName(basePath);

            string extension = Path.GetExtension(fileName);
            string namePart;

            bool isTimestamp = extension.Length == RotationTimestampExtensionLength &&
                               extension.StartsWith(".") &&
                               extension.Substring(1).All(c => char.IsDigit(c) || c == '_');

            if (string.IsNullOrEmpty(extension) || isTimestamp)
            {
                namePart = fileName;
                extension = "";
            }
            else
            {
                namePart = Path.GetFileNameWithoutExtension(fileName);
            }

            int count = 1;
            string newPath;

            do
            {
                // Safety bound: Prevent the process from hanging or causing high I/O latency
                // if the directory is pathologically full or locked.
                if (count > AppConfig.RotatingStreamWriterMaxUniqueFilenameRetries)
                {
                    throw new IOException(
                        $"Failed to generate a unique filename for '{basePath}' after {AppConfig.RotatingStreamWriterMaxUniqueFilenameRetries} attempts. " +
                        "Please verify directory permissions or clean up orphaned files.");
                }

                newPath = Path.Combine(directory, $"{namePart}.({count}){extension}");
                count++;
            }
            while (File.Exists(newPath));

            return newPath;
        }

        /// <summary>
        /// Deletes older rotated log files to enforce the maximum rotation limit.
        /// </summary>
        /// <remarks>
        /// When reparse points are refused, each expired file is deleted through a handle whose final path was verified;
        /// a refusal logs an error, stops the pass and disables output capture.
        /// </remarks>
        private void EnforceMaxRotations()
        {
            if (_maxRotations <= 0)
                return;

            // Safely resolve directory to prevent NRE if _file context is bare
            var parentDir = _file.Directory;
            if (parentDir == null)
            {
                Logger.Warn($"Log file '{_file.Name}' has no directory context. Skipping rotation enforcement.");
                return;
            }

            string directory = parentDir.FullName;
            string currentFullName = _file.FullName;
            string fileNameWithoutExt = Path.GetFileNameWithoutExtension(currentFullName);
            string extension = Path.GetExtension(currentFullName);

            // Pre-calculate values outside the lambda so the analyzer doesn't
            // have to track string nullability across scopes.
            int extensionLength = extension.Length;
            string prefix = fileNameWithoutExt + ".";

            // Tighten the glob pattern to require the dot separator
            string searchPattern = $"{fileNameWithoutExt}.*{extension}";

            string[] allPotentialFiles;
            try
            {
                allPotentialFiles = Directory.GetFiles(directory, searchPattern);
            }
            catch (Exception ex)
            {
                int currentFailures = Interlocked.Increment(ref _consecutiveDeletionFailures);
                Logger.Warn($"Failed to enumerate rotated log files in '{directory}': {ex.Message}. Consecutive failures: {currentFailures}");
                if (currentFailures >= AppConfig.LogRotationDeletionFailureEscalationThreshold)
                {
                    Logger.Error($"Persistent failure to enumerate rotated log files for '{_file.FullName}' (consecutive failures: {currentFailures}, max retained: {_maxRotations}). Log retention checks cannot be completed.");
                }
                return;
            }

            Func<string, DateTime> orderingClock;
            if (_useLocalTimeForRotation)
            {
                orderingClock = File.GetLastWriteTime;
            }
            else
            {
                orderingClock = File.GetLastWriteTimeUtc;
            }

            var rotatedFiles = allPotentialFiles
                .Where(f =>
                {
                    string name = Path.GetFileName(f);
                    if (string.IsNullOrEmpty(name))
                        return false;

                    if (f.Equals(currentFullName, StringComparison.OrdinalIgnoreCase))
                        return false;

                    // 1. Validate Prefix (using the pre-calculated local variable)
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return false;

                    // 2. Validate Suffix
                    // Using extensionLength > 0 proves to Sonar that we aren't accessing a null string's properties
                    if (extensionLength > 0 && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    // 3. Extract the middle portion (the injected timestamp + potential collision suffix)
                    int startIndex = prefix.Length;
                    int expectedMiddleLength = name.Length - startIndex - extensionLength;

                    if (expectedMiddleLength <= 0)
                        return false;

                    string middle = name.Substring(startIndex, expectedMiddleLength);

                    // 4. Strictly validate the middle portion against the expected rotation format
                    return _rotatedTimestampRegex.IsMatch(middle);
                })
                .OrderByDescending(orderingClock)
                .ToList();

            if (rotatedFiles.Count <= _maxRotations)
            {
                // Reset counter if we are successfully within limits
                Interlocked.Exchange(ref _consecutiveDeletionFailures, 0);
                return;
            }

            int failuresThisPass = 0;

            foreach (var file in rotatedFiles.Skip(_maxRotations))
            {
                try
                {
                    if (_hasAncestorReparsePoint == null)
                    {
                        File.Delete(file);
                    }
                    else if (!TryDeleteThroughVerifiedHandle(file, out string? refusal))
                    {
                        DisableCapture(refusal!);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    failuresThisPass++;
                    Logger.Warn($"Failed to delete old log file '{file}': {ex.Message}");
                }
            }

            if (failuresThisPass == 0)
            {
                Interlocked.Exchange(ref _consecutiveDeletionFailures, 0);
                return;
            }

            int consecutivePassFailures = Interlocked.Increment(ref _consecutiveDeletionFailures);
            Logger.Warn($"Log retention pass left {failuresThisPass} of {rotatedFiles.Count - _maxRotations} expired file(s) in place for '{_file.FullName}'. Consecutive incomplete passes: {consecutivePassFailures}.");

            if (consecutivePassFailures >= AppConfig.LogRotationDeletionFailureEscalationThreshold)
            {
                Logger.Error($"Persistent failure to enforce log rotation limit for '{_file.FullName}' " +
                             $"(consecutive incomplete passes: {consecutivePassFailures}, retained: {rotatedFiles.Count}, max retained: {_maxRotations}). " +
                             "Disk space growth is no longer bounded.");
            }
        }

        /// <summary>
        /// Executes the physical file rename operation outside the public write lock.
        /// Includes a fast-fail retry mechanism to gracefully handle external file contention.
        /// </summary>
        private void PerformPhysicalRotation(string oldPath, string rotatedPath)
        {
            // Refuse to rename a log file whose directory, an ancestor or the file itself is a reparse point.
            string? refusal = FindReparsePoint(oldPath, "rotate");
            if (refusal != null)
            {
                DisableCapture(refusal);
                return;
            }

            // Execute uniqueness generation outside the lock to minimize the critical section window
            try
            {
                rotatedPath = GenerateUniqueFileName(rotatedPath);
            }
            catch (Exception ex)
            {
                TripCircuitBreaker($"Failed to generate unique filename for rotation: {ex.Message}", ex);
                return;
            }

            bool success = false;

            for (int attempt = 0; attempt < AppConfig.LogRotationMaxSyncRetries; attempt++)
            {
                try
                {
                    File.Move(oldPath, rotatedPath);
                    success = true;
                    break;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (attempt < AppConfig.LogRotationMaxSyncRetries - 1)
                    {
                        // _lock is not held here, but _rotationInProgress is still set: writers, Flush and Dispose
                        // stay parked in WaitForRotationToSettle until the finally in WriteInternal clears it,
                        // so each retry delay adds to their wait rather than letting them proceed.
                        Thread.Sleep(AppConfig.LogRotationSyncRetryDelayMs);
                    }
                    else
                    {
                        Logger.Warn($"Log rotation deferred due to file lock on '{_file.Name}': {ex.Message}. Will retry in {AppConfig.LogRotationCooldownMs}ms.");
                        return; // IO Cooldown is already active, we just abort this attempt
                    }
                }
                catch (Exception ex)
                {
                    TripCircuitBreaker($"Log rotation critical failure: {ex.Message}", ex);
                    break;
                }
            }

            if (success)
            {
                lock (_lock)
                {
                    // HEALING: Reset the breaker state on success
                    _rotationCooldownUntil = DateTime.MinValue;
                    _rotationDisabled = false;
                    _disabledCooldownUntil = DateTime.MinValue;

                    // COMMIT the pending rotation date now that the file move actually succeeded
                    _lastRotationDate = _pendingRotationDate;
                }

                // File management processes are safe to run unlocked
                EnforceMaxRotations();
            }
        }

        /// <summary>
        /// Trips the circuit breaker, disabling rotation until the critical cooldown period expires.
        /// </summary>
        private void TripCircuitBreaker(string message, Exception ex)
        {
            Logger.Error($"{message}. Rotation will be disabled for {AppConfig.LogRotationCriticalFailureCooldownMs / AppConfig.MillisecondsPerMinute} minutes.", ex);
            lock (_lock)
            {
                _rotationDisabled = true;
                _disabledCooldownUntil = _timeProvider().AddMilliseconds(AppConfig.LogRotationCriticalFailureCooldownMs);
            }
        }

        /// <summary>
        /// Gracefully closes and disposes of the <see cref="StreamWriter"/> and the underlying <see cref="FileStream"/>.
        /// </summary>
        private void CloseWriter()
        {
            if (_writer != null)
            {
                try { _writer.Flush(); }
                catch (Exception ex) { Logger.Warn($"CloseWriter: Flush failed for '{_file.Name}': {ex.Message}"); }
                finally
                {
                    try { _writer.Dispose(); } catch { /* best effort */ }
                    _writer = null;
                }
            }
            if (_baseStream != null)
            {
                try { _baseStream.Dispose(); } catch { /* best effort */ }
                _baseStream = null;
            }
        }

        /// <summary>
        /// Flushes the underlying <see cref="StreamWriter"/>, ensuring that all buffered
        /// data is written to the log file.
        /// </summary>
        public void Flush()
        {
            lock (_lock)
            {
                if (!WaitForRotationToSettle())
                {
                    return;
                }

                _writer?.Flush();

                if (_baseStream != null && _baseStream.Length > 0)
                {
                    _baseStream.Flush(true);
                }
            }
        }

        /// <summary>
        /// Public dispose method that clients call.
        /// </summary>
        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Protected virtual dispose method following the standard pattern.
        /// </summary>
        protected virtual void Dispose(bool disposing)
        {
            lock (_lock) // Ensure Dispose doesn't race with Write/Rotate
            {
                WaitForRotationToSettle();

                if (_disposed) return;

                if (disposing)
                {
                    CloseWriter();
                }

                _disposed = true;
            }
        }
    }
}
