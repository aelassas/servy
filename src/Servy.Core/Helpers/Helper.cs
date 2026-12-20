using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Servy.Core.Helpers
{
    /// <summary>
    /// Provides general helper methods.
    /// </summary>
    public static class Helper
    {
        // SEMVER REGEX GATE: Matches the valid leading numeric blocks major[.minor[.build[.revision]]]
        // and safely isolates trailing metadata or pre-release suffixes (-rc.1, +build) to prevent parsing crashes.
        private static readonly Regex VersionSanitizationRegex = new Regex(
            @"^([0-9]+(?:\.[0-9]+){0,3})",
            RegexOptions.Compiled,
            AppConfig.InputRegexTimeout);

        /// <summary>
        /// A predefined array of characters that are forbidden in Windows Service names.
        /// </summary>
        /// <remarks>
        /// This set extends the basic Service Control Manager (SCM) restrictions to include characters
        /// that are invalid in Windows Registry key names, the Windows file system, and SCM dependency list delimiters.
        /// Because a service name acts as a registry key under <c>HKLM\SYSTEM\CurrentControlSet\Services</c>
        /// and is often used to generate log files or directories, prohibiting these characters prevents downstream systemic errors.
        /// </remarks>
        private static readonly char[] InvalidServiceChars = new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', ';' };

        // Cache the invalid characters to avoid array allocations on high-frequency validation calls
        private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();
        private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

        /// <summary>
        /// Checks if the provided path is valid, absolute, and free of invalid directory or filename characters.
        /// </summary>
        /// <param name="path">The path to validate.</param>
        /// <returns>True if the path is valid, otherwise false.</returns>
        public static bool IsValidPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            // 1. Directory Traversal Defense
            var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Any(s => s == ".."))
            {
                return false;
            }

            try
            {
                // 2. Base Path Constraint Check
                if (path.IndexOfAny(InvalidPathChars) >= 0)
                {
                    return false;
                }

                // 3. Absolute Path Enforcement
                if (!IsAbsolute(path))
                {
                    return false;
                }

                // 4. ROBUSTNESS: Validate individual segments against filename restrictions.
                // We skip the first segment if it represents the drive root (e.g., "C:") to preserve the colon ':'.
                for (int i = 0; i < segments.Length; i++)
                {
                    var segment = segments[i];

                    if (string.IsNullOrEmpty(segment))
                    {
                        continue;
                    }

                    // If it's the first segment and looks like a drive specifier (e.g., "C:"), skip filename validation
                    if (i == 0 && segment.Length == 2 && segment[1] == ':' && char.IsLetter(segment[0]))
                    {
                        continue;
                    }

                    // Every sub-directory name and the final file name must conform to strict naming rules
                    if (segment.IndexOfAny(InvalidFileNameChars) >= 0)
                    {
                        return false;
                    }
                }

                // 5. Final Win32 Normalization Pass (validates lengths, formatting, and permissions)
                _ = Path.GetFullPath(path);

                return true;
            }
            catch (Exception ex)
            {
                Logger.Debug($"IsValidPath: rejected '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Determines whether a specified path string represents an absolute path.
        /// </summary>
        /// <param name="p">The path string to evaluate.</param>
        /// <returns>
        /// <c>true</c> if the path is rooted and contains a valid drive letter or UNC server/share definition;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// This method improves upon <see cref="Path.IsPathRooted"/> by ensuring that paths
        /// starting with a directory separator (which are rooted but not absolute in Windows)
        /// are correctly identified as non-absolute.
        /// </remarks>
        public static bool IsAbsolute(string? p)
        {
            if (string.IsNullOrWhiteSpace(p))
                return false;

            string? root = Path.GetPathRoot(p)?.TrimStart('\\', '/');

            return Path.IsPathRooted(p) &&
                !string.IsNullOrEmpty(root) &&
                (root.Contains(Path.DirectorySeparatorChar) || root.Contains(Path.AltDirectorySeparatorChar));
        }

        /// <summary>
        /// Quotes and escapes a string for safe use as a Windows process argument.
        /// </summary>
        /// <param name="input">The string to quote. Can be <c>null</c> or empty.</param>
        /// <returns>
        /// A properly quoted string where:
        /// <list type="bullet">
        ///    <item>All double quotes are escaped with a backslash.</item>
        ///    <item>All backslashes preceding a quote or the end of the string are doubled.</item>
        ///    <item>Trailing backslashes are doubled to avoid truncation.</item>
        ///    <item>Any NUL characters (U+0000) are replaced with the two-character sequence <c>\0</c> (a backslash followed by the digit zero) for safety.</item>
        /// </list>
        /// For example, <c>C:\Path\"File</c> becomes <c>"C:\Path\\\"File"</c>.
        /// </returns>
        /// <remarks>
        /// This method ensures that strings passed to <see cref="System.Diagnostics.Process"/>
        /// or Windows services are interpreted correctly by the command-line parser.
        /// </remarks>
        public static string Quote(string? input)
        {
            if (string.IsNullOrEmpty(input))
                return "\"\"";

            return $"\"{EscapeArgs(input)}\"";
        }

        /// <summary>
        /// Extracts the executable from a service command line (a service's <c>ImagePath</c>): the text between
        /// the leading quote and the next quote when the command line is quoted, otherwise the first
        /// space-delimited token.
        /// </summary>
        /// <param name="commandLine">The command line, quoted or not. Leading and trailing white space is ignored.</param>
        /// <returns>
        /// The executable path, without quotes or arguments, or <see langword="null"/> when the command line
        /// starts with a quote that is never closed.
        /// </returns>
        /// <remarks>
        /// An unquoted path that contains a space is cut at the first space:
        /// <c>C:\Program Files\App.exe</c> yields <c>C:\Program</c>. This is stricter than the Service Control
        /// Manager, which for such a command line tries each space-delimited prefix in turn (<c>C:\Program.exe</c>,
        /// then <c>C:\Program Files\App.exe</c>), so the result need not be the executable the SCM runs.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="commandLine"/> is <see langword="null"/>.</exception>
        public static string? GetServiceExecutable(string commandLine)
        {
            if (commandLine == null) throw new ArgumentNullException(nameof(commandLine));

            var value = commandLine.Trim();
            if (value.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = value.IndexOf('"', 1);
                return end > 0 ? value.Substring(1, end - 1) : null;
            }

            int space = value.IndexOf(' ');
            return space < 0 ? value : value.Substring(0, space);
        }

        /// <summary>
        /// Escapes special characters in a command-line argument without surrounding quotes according to the Win32 'CommandLineToArgvW' rules.
        /// </summary>
        /// <param name="input">The argument string to escape. May be <see langword="null"/> or empty.</param>
        /// <returns>
        /// The escaped string, safe for inclusion inside a quoted command-line argument.
        /// If <paramref name="input"/> is <see langword="null"/> or empty, returns an empty string.
        /// </returns>
        /// <remarks>
        /// - Escapes all backslashes preceding a quote.
        /// - Doubles trailing backslashes before the closing quote.
        /// - Replaces any NUL characters (U+0000) with the two-character sequence <c>\0</c> (a backslash followed by the digit zero).
        /// </remarks>
        public static string EscapeArgs(string? input) => EscapeCore(input, escapeQuotes: true);

        /// <summary>
        /// Escapes backslashes that appear immediately before a double quote, leaving the quotes themselves unescaped.
        /// </summary>
        /// <param name="input">The argument string to escape. May be <see langword="null"/> or empty.</param>
        /// <returns>
        /// The escaped string. If <paramref name="input"/> is <see langword="null"/> or empty, returns an empty string.
        /// </returns>
        /// <remarks>
        /// - Doubles all backslashes preceding a quote; the quote is emitted as-is.
        /// - Unlike <see cref="EscapeArgs(string?)"/>, trailing backslashes are left unchanged, because the result
        ///   is not intended to be followed by a closing quote.
        /// - Replaces any NUL characters (U+0000) with the two-character sequence <c>\0</c> (a backslash followed by the digit zero).
        /// </remarks>
        public static string EscapeBackslashes(string? input) => EscapeCore(input, escapeQuotes: false);

        /// <summary>
        /// Core extraction helper containing common parsing logic for command line escaping.
        /// </summary>
        private static string EscapeCore(string? input, bool escapeQuotes)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            if (input.Contains('\0'))
            {
                // Replace actual null chars with literal "\0" sequence to keep argument safe
                input = input.Replace("\0", "\\0");
            }

            // Replace " with \"
            // But we must also handle backslashes that precede a "
            // because \" is treated as a literal quote, and \\" is a literal backslash + quote.
            // The logic: 2n backslashes + " => n backslashes + literal "
            // 2n+1 backslashes + " => n backslashes + literal " + escape next...
            var sb = new StringBuilder();

            int backslashCount = 0;
            foreach (char c in input)
            {
                if (c == '\\')
                {
                    backslashCount++;
                }
                else if (c == '"')
                {
                    // Escape all backslashes before a quote
                    // EscapeArgs adds an extra backslash to escape the quote itself; EscapeBackslashes does not.
                    sb.Append('\\', backslashCount * 2 + (escapeQuotes ? 1 : 0));
                    sb.Append('"');
                    backslashCount = 0;
                }
                else
                {
                    // Backslashes are only special before a quote, so a run that ends at an ordinary character is literal.
                    if (backslashCount > 0)
                    {
                        sb.Append('\\', backslashCount);
                        backslashCount = 0;
                    }
                    sb.Append(c);
                }
            }

            // Flush any remaining backslashes, doubled only when a closing quote will follow (EscapeArgs).
            if (backslashCount > 0)
                sb.Append('\\', escapeQuotes ? backslashCount * 2 : backslashCount);

            return sb.ToString();
        }

        /// <summary>
        /// Parses a string representation of a version identifier into a nullable <see cref="Version"/> object.
        /// Accounts for leading 'v' characters as well as complex SemVer pre-release or metadata strings.
        /// </summary>
        /// <param name="version">The raw version string to evaluate.</param>
        /// <returns>A valid <see cref="Version"/> object if parsing succeeds; otherwise, <see langword="null"/>.</returns>
        public static Version? ParseVersion(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return null;

            // Trim leading v/V characters commonly found in production Git tags
            version = version.TrimStart('v', 'V');

            // Pre-clean string payload to separate standard numbers from SemVer pre-release strings or build annotations
            var match = VersionSanitizationRegex.Match(version);
            if (match.Success)
            {
                version = match.Groups[1].Value;
            }

            if (Version.TryParse(version, out Version? parsedVersion))
                return parsedVersion;

            return null; // Return null to indicate parsing failure to upstream business components
        }

        /// <summary>
        /// Returns the .NET framework Servy was built with,
        /// using the "BuiltWithFramework" assembly metadata attribute.
        /// </summary>
        /// <param name="assembly">Executing assembly.</param>
        /// <returns>
        /// A friendly string such as ".NET 8.0", ".NET Framework 4.8",
        /// or "Unknown" if the metadata is missing.
        /// </returns>
        public static string GetBuiltWithFramework(Assembly? assembly = null)
        {
            assembly ??= Assembly.GetExecutingAssembly();

            var attr = assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BuiltWithFramework");

            if (attr == null || string.IsNullOrWhiteSpace(attr.Value))
                return "Unknown";

            var tfm = attr.Value;

            // 1. Normalize: remove platform suffix (e.g. "net8.0-windows" -> "net8.0")
            var dashIndex = tfm.IndexOf('-');
            if (dashIndex > 0)
                tfm = tfm.Substring(0, dashIndex);

            // 2. Handle .NET Standard
            if (tfm.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))
                return $".NET Standard {tfm.Substring("netstandard".Length)}";

            // 3. Handle .NET CoreApp (pre-.NET 5)
            if (tfm.StartsWith("netcoreapp", StringComparison.OrdinalIgnoreCase))
                return $".NET Core {tfm.Substring("netcoreapp".Length)}";

            // 4. Handle .NET Framework and Modern .NET (net48, net5.0, net8.0, etc.)
            if (tfm.StartsWith("net", StringComparison.OrdinalIgnoreCase) && tfm.Length > 3 && char.IsDigit(tfm[3]))
            {
                var rest = tfm.Substring(3);

                // If there is no dot, it's a legacy .NET Framework TFM (e.g., "net48", "net472")
                if (!rest.Contains('.'))
                {
                    // Format "48" as "4.8" or "472" as "4.7.2"
                    var version = rest.Length > 1 ? rest.Insert(1, ".") : rest;
                    if (version.Length > 3) version = version.Insert(3, ".");

                    return $".NET Framework {version}";
                }

                // Modern .NET (5.0, 6.0, 8.0+)
                return $".NET {rest}";
            }

            // Fallback: return raw value if it doesn't match known patterns
            return tfm;
        }

        /// <summary>
        /// Ensures that the Event Log source for the service exists.
        /// If the source does not exist, it is created under the Application log.
        /// </summary>
        /// <remarks>
        /// This must be run with administrator privileges.
        /// Event Log sources are machine-wide and typically only need to be created once per machine.
        /// </remarks>
        [ExcludeFromCodeCoverage]
        public static void EnsureEventSourceExists()
        {
            string sourceName = AppConfig.EventSource;
            string logName = AppConfig.EventLogName;

            try
            {
                // Check if the source already exists
                if (!EventLog.SourceExists(sourceName))
                {
                    EventLog.CreateEventSource(sourceName, logName);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Error ensuring Event Log source '{sourceName}' exists.", ex);
                throw NativeMethodsHelpers.WithEnglishLogMessage(
                    new InvalidOperationException(string.Format(Strings.Msg_EventSourceEnsureFailed, sourceName, logName), ex),
                    nameof(Strings.Msg_EventSourceEnsureFailed), sourceName, logName);
            }
        }

        /// <summary>
        /// Replaces <paramref name="destination"/> with <paramref name="source"/> in a single atomic metadata operation.
        /// </summary>
        /// <param name="source">The staging file to move.</param>
        /// <param name="destination">The destination path to replace.</param>
        /// <remarks>
        /// This is the production move both public overloads pass as the <c>moveOverwrite</c> seam; it forwards unchanged to
        /// <see cref="File.Move(string, string, bool)"/>.
        /// </remarks>
        private static void AtomicOverwriteMove(string source, string destination) => File.Move(source, destination, overwrite: true);

        /// <summary>
        /// Writes content to a file atomically by writing to a temporary file first and then performing an atomic move.
        /// </summary>
        /// <param name="path">The full destination path where the file should be written.</param>
        /// <param name="writeContent">A delegate that receives a <see cref="Stream"/> to write the actual file content.</param>
        /// <param name="ct">A cancellation token to observe while waiting for the task to complete.</param>
        /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
        public static Task WriteFileAtomicAsync(string path, Func<Stream, CancellationToken, Task> writeContent, CancellationToken ct = default)
            => WriteFileAtomicCore(path, async (fs, t) => await writeContent(fs, t), AtomicOverwriteMove, ct).AsTask();

        /// <summary>
        /// Writes content to a file atomically by writing to a temporary file first and then performing an atomic move.
        /// This synchronous version is safe to call from UI threads as it avoids the sync-over-async deadlock risk
        /// associated with blocking on asynchronous tasks.
        /// </summary>
        /// <param name="path">The full destination path where the file should be written.</param>
        /// <param name="writeContent">An action that receives a <see cref="Stream"/> to write the actual file content.</param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <remarks>
        /// On NTFS volumes, the final move operation is an atomic metadata update, ensuring the destination
        /// file is never in a partially written state.
        /// </remarks>
        public static void WriteFileAtomic(string path, Action<Stream> writeContent, CancellationToken cancellationToken = default)
            => WriteFileAtomic(path, writeContent, AtomicOverwriteMove, cancellationToken);

        /// <summary>
        /// Seam for unit testing: the synchronous atomic write with an injectable overwrite move.
        /// </summary>
        /// <param name="path">The full destination path where the file should be written.</param>
        /// <param name="writeContent">An action that receives a <see cref="Stream"/> to write the actual file content.</param>
        /// <param name="moveOverwrite">
        /// The move that replaces the destination with the staging file. Receives the staging path and the
        /// destination path.
        /// </param>
        /// <param name="cancellationToken">Optional cancellation token.</param>
        /// <exception cref="PathTooLongException">The calculated staging path exceeds the Windows MAX_PATH limit.</exception>
        /// <exception cref="AggregateException">The direct move and the hardened-target fallback both failed and no retry is left.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.</exception>
        /// <remarks>
        /// <see cref="WriteFileAtomic(string, Action{Stream}, CancellationToken)"/> passes
        /// <see cref="AtomicOverwriteMove"/>, so a production call behaves exactly as it did before this seam
        /// existed. The parameter is deliberately not a mutable static: other test classes in the same assembly
        /// reach this method through <c>ServiceExporter</c> and xUnit runs them in parallel.
        /// </remarks>
        internal static void WriteFileAtomic(string path, Action<Stream> writeContent, Action<string, string> moveOverwrite, CancellationToken cancellationToken = default)
        {
            // Ensure the parent directory exists before attempting to create the temp file.
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = GetUniqueTempPath(path);

            // ROBUSTNESS: Explicitly guard against MAX_PATH breaches before touching the filesystem.
            // This prevents unexpected unhandled failures on legacy systems where long path support is disabled.
            if (tmp.Length > AppConfig.WriteFileAtomicMaxPathLength)
            {
                throw NativeMethodsHelpers.WithEnglishLogMessage(
                    new PathTooLongException(string.Format(Strings.Msg_AtomicStagingPathTooLong, tmp.Length, path)),
                    nameof(Strings.Msg_AtomicStagingPathTooLong), tmp.Length, path);
            }

            bool clearedReadOnly = false;
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    writeContent(fs);
                    // Explicitly flush to disk to ensure data integrity before the move operation.
                    fs.Flush(flushToDisk: true);
                }

                // Standard retry logic to handle transient "Access Denied" errors (Win32 Error 5).
                // This is commonly caused by Antivirus or Indexing services locking the newly created .tmp file.
                int retries = AppConfig.WriteFileAtomicMaxRetries;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        // Remove attributes that would prevent the move operation from succeeding.
                        clearedReadOnly |= PrepareDestinationForMove(path);

                        // On NTFS, moving within the same volume is an atomic metadata operation.
                        moveOverwrite(tmp, path);
                        clearedReadOnly = false; // destination replaced; nothing left to restore
                        break;
                    }
                    catch (UnauthorizedAccessException uex)
                    {
                        // Destination file has explicit file-level ACLs restricting direct overwrite (e.g., Read & Execute + Delete),
                        // but grants explicit Delete permissions on the target binary.
                        // Fall back to moving the target aside before replacing.
                        string? backup = null;
                        try
                        {
                            Logger.Debug($"WriteFileAtomic: File.Move overwrite denied on hardened target '{path}'. Fallback moving target file aside.");
                            if (File.Exists(path))
                            {
                                backup = GetUniqueTempPath(path);
                                File.Move(path, backup);
                            }

                            File.Move(tmp, path);
                            clearedReadOnly = false;

                            if (backup != null)
                            {
                                try { File.Delete(backup); }
                                catch (Exception ex) { Logger.Debug($"WriteFileAtomic: could not remove backup copy '{backup}': {ex.Message}"); }
                            }
                            break;
                        }
                        catch (Exception moveEx)
                        {
                            if (backup != null && !File.Exists(path))
                            {
                                try { File.Move(backup, path); }
                                catch (Exception restoreEx) { Logger.Warn($"WriteFileAtomic: the original of '{path}' is preserved at '{backup}' but could not be restored: {restoreEx.Message}"); }
                            }

                            if (retries <= 0)
                            {
                                throw NativeMethodsHelpers.WithEnglishLogMessage(
                                    new AggregateException(string.Format(Strings.Msg_ReplaceHardenedFileFailedShort, path), uex, moveEx),
                                    nameof(Strings.Msg_ReplaceHardenedFileFailed), path, uex.Message, moveEx.Message);
                            }

                            retries--;
                            Logger.Debug($"WriteFileAtomic retrying fallback move after transient error: {moveEx.Message} (retries left: {retries})");
                            if (cancellationToken.WaitHandle.WaitOne(AppConfig.WriteFileAtomicRetryDelayMs))
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                            }
                        }
                    }
                    catch (Exception ex) when (retries > 0 && ex is IOException)
                    {
                        retries--;
                        Logger.Debug($"WriteFileAtomic retrying after transient '{ex.GetType().Name}': {ex.Message} (retries left: {retries})");
                        // Synchronous pause to allow external locks to be released.
                        if (cancellationToken.WaitHandle.WaitOne(AppConfig.WriteFileAtomicRetryDelayMs))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }
                    }
                }
            }
            finally
            {
                if (clearedReadOnly)
                {
                    RestoreReadOnly(path);
                }

                // Ensure the temporary file is removed if the move failed or an exception occurred during writing.
                CleanupTempFile(tmp);
            }
        }

        /// <summary>
        /// Internal core logic for atomic file writes. Centralizes directory creation,
        /// temp file management, and atomic moves for asynchronous callers.
        /// </summary>
        /// <param name="path">The full destination path where the file should be written.</param>
        /// <param name="writer">An asynchronous function that receives a <see cref="Stream"/> to write content.</param>
        /// <param name="moveOverwrite">
        /// Seam for unit testing: the move that replaces the destination with the staging file. Receives the
        /// staging path and the destination path.
        /// </param>
        /// <param name="cancellationToken">An optional cancellation token to abort the operation.</param>
        /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
        /// <exception cref="PathTooLongException">The calculated staging path exceeds the Windows MAX_PATH limit.</exception>
        /// <exception cref="AggregateException">The direct move and the hardened-target fallback both failed and no retry is left.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.</exception>
        /// <remarks>
        /// <see cref="WriteFileAtomicAsync(string, Func{Stream, CancellationToken, Task}, CancellationToken)"/> passes
        /// <see cref="AtomicOverwriteMove"/>, so a production call behaves exactly as it did before this seam existed.
        /// </remarks>
        internal static async ValueTask WriteFileAtomicCore(string path, Func<Stream, CancellationToken, ValueTask> writer, Action<string, string> moveOverwrite, CancellationToken cancellationToken = default)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                // Ensure the parent directory exists before attempting to create the file.
                Directory.CreateDirectory(dir);
            }

            var tmp = GetUniqueTempPath(path);

            // ROBUSTNESS: Explicitly guard against MAX_PATH breaches before touching the filesystem.
            // This prevents unexpected unhandled failures on legacy systems where long path support is disabled.
            if (tmp.Length > AppConfig.WriteFileAtomicMaxPathLength)
            {
                throw NativeMethodsHelpers.WithEnglishLogMessage(
                    new PathTooLongException(string.Format(Strings.Msg_AtomicStagingPathTooLong, tmp.Length, path)),
                    nameof(Strings.Msg_AtomicStagingPathTooLong), tmp.Length, path);
            }

            bool clearedReadOnly = false;
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await writer(fs, cancellationToken);
                    await fs.FlushAsync(cancellationToken);
                    fs.Flush(flushToDisk: true);   // forces FlushFileBuffers; cheap if already flushed
                }

                int retries = AppConfig.WriteFileAtomicMaxRetries;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        // Ensure the existing file isn't Read-Only, which causes Error 5
                        clearedReadOnly |= PrepareDestinationForMove(path);

                        // On NTFS, moving within the same volume is an atomic metadata operation.
                        moveOverwrite(tmp, path);
                        clearedReadOnly = false; // destination replaced; nothing left to restore
                        break;
                    }
                    catch (UnauthorizedAccessException uex)
                    {
                        // Destination file has explicit file-level ACLs restricting direct overwrite (e.g., Read & Execute + Delete),
                        // but grants explicit Delete permissions on the target binary.
                        // Fall back to moving the target aside before replacing.
                        string? backup = null;
                        try
                        {
                            Logger.Debug($"WriteFileAtomicCore: File.Move overwrite denied on hardened target '{path}'. Fallback moving target file aside.");
                            if (File.Exists(path))
                            {
                                backup = GetUniqueTempPath(path);
                                File.Move(path, backup);
                            }

                            File.Move(tmp, path);
                            clearedReadOnly = false;

                            if (backup != null)
                            {
                                try { File.Delete(backup); }
                                catch (Exception deleteEx) { Logger.Debug($"WriteFileAtomicCore: could not remove backup copy '{backup}': {deleteEx.Message}"); }
                            }
                            break;
                        }
                        catch (Exception moveEx)
                        {
                            if (backup != null && !File.Exists(path))
                            {
                                try { File.Move(backup, path); }
                                catch (Exception restoreEx) { Logger.Warn($"WriteFileAtomicCore: the original of '{path}' is preserved at '{backup}' but could not be restored: {restoreEx.Message}"); }
                            }

                            if (retries <= 0)
                            {
                                throw NativeMethodsHelpers.WithEnglishLogMessage(
                                    new AggregateException(string.Format(Strings.Msg_ReplaceHardenedFileFailedShort, path), uex, moveEx),
                                    nameof(Strings.Msg_ReplaceHardenedFileFailed), path, uex.Message, moveEx.Message);
                            }

                            retries--;
                            Logger.Debug($"WriteFileAtomicCore retrying fallback move after transient error: {moveEx.Message} (retries left: {retries})");
                            await Task.Delay(AppConfig.WriteFileAtomicRetryDelayMs, cancellationToken);
                        }
                    }
                    catch (Exception ex) when (retries > 0 && ex is IOException)
                    {
                        retries--;
                        Logger.Debug($"WriteFileAtomicCore retrying after transient '{ex.GetType().Name}': {ex.Message} (retries left: {retries})");
                        // Asynchronous delay to keep the thread pool unblocked during retries.
                        await Task.Delay(AppConfig.WriteFileAtomicRetryDelayMs, cancellationToken);
                    }
                }
            }
            finally
            {
                if (clearedReadOnly)
                {
                    RestoreReadOnly(path);
                }

                CleanupTempFile(tmp);
            }
        }

        /// <summary>
        /// Generates a unique temporary file path by appending a collision-resistant hexadecimal suffix and a .tmp extension to the specified path.
        /// </summary>
        /// <param name="path">The base file path (e.g., the destination file path).</param>
        /// <returns>
        /// A string representing a unique temporary path, such as <c>C:\Data\config.xml.a1b2c3d4e5f60789.tmp</c>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This method appends a 16-character hexadecimal string derived from a <see cref="Guid"/> to minimize
        /// the path length footprint while maintaining sufficient uniqueness for atomic staging.
        /// </para>
        /// <para>
        /// <b>Warning:</b> Callers must verify that the resulting string length does not exceed
        /// <see cref="AppConfig.WriteFileAtomicMaxPathLength"/> to avoid <see cref="PathTooLongException"/>.
        /// </para>
        /// </remarks>
        public static string GetUniqueTempPath(string path) => $"{path}.{Guid.NewGuid().ToString("N").Substring(0, 16)}.tmp";

        /// <summary>
        /// Prepares the destination file for an overwrite operation by removing restrictive attributes such as ReadOnly.
        /// </summary>
        /// <param name="path">The path to the destination file.</param>
        /// <returns>
        /// <c>true</c> if the <see cref="FileAttributes.ReadOnly"/> attribute was cleared and must be restored if the move operation fails;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Overwriting a destination file that has the ReadOnly attribute set results in a Win32 Error 5 (Access Denied).
        /// Clearing the attribute beforehand allows atomic replacement operations to proceed smoothly.
        /// </remarks>
        private static bool PrepareDestinationForMove(string path)
        {
            if (File.Exists(path))
            {
                var attributes = File.GetAttributes(path);

                // Clear ReadOnly flag if set
                if ((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }

                return (attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
            }
            return false;
        }

        /// <summary>
        /// Restores the ReadOnly attribute on the specified destination file if the move operation failed.
        /// </summary>
        /// <param name="path">The path to the destination file.</param>
        private static void RestoreReadOnly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                }
            }
            catch (Exception ex)
            {
                // Best effort: never mask the original write failure.
                Logger.Debug($"Failed to restore ReadOnly on '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// Safely attempts to delete a temporary file.
        /// </summary>
        /// <param name="tmp">The path to the temporary file to remove.</param>
        private static void CleanupTempFile(string tmp)
        {
            if (File.Exists(tmp))
            {
                try
                {
                    File.Delete(tmp);
                }
                catch
                {
                    // Cleanup errors are swallowed to prevent masking the primary exception
                    // that occurred during the file write or move process.
                }
            }
        }

        /// <summary>
        /// Extracts the directory from a file path and ensures it exists on disk.
        /// </summary>
        /// <param name="filePath">The file path for which to ensure the directory exists.</param>
        public static void EnsureDirectoryExists(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;

            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        /// <summary>
        /// Evaluates whether a candidate string contains only characters valid for use in Windows Service names.
        /// </summary>
        /// <param name="name">The proposed service name string.</param>
        /// <returns>
        /// <c>true</c> if the string contains no forbidden file system, registry, or delimiter characters
        /// and no non-printable Unicode control/format characters; otherwise, <c>false</c>.
        /// </returns>
        public static bool IsValidServiceNameCharset(string name) =>
            name.IndexOfAny(InvalidServiceChars) < 0 && !name.Any(IsDisallowedNameChar);

        /// <summary>
        /// Determines whether a service name is the one Servy reserves for its host service
        /// (<see cref="AppConfig.ServyHostServiceName"/>), compared case-insensitively as the Service Control Manager does.
        /// </summary>
        /// <param name="serviceName">The proposed service name.</param>
        /// <returns><see langword="true"/> when no new service may be installed or imported under this name.</returns>
        public static bool IsReservedForServyHost(string? serviceName)
            => serviceName != null && string.Equals(serviceName.Trim(), AppConfig.ServyHostServiceName, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Validates whether a proposed string can be safely used as a Windows Service name.
        /// </summary>
        /// <param name="serviceName">The unique identifier proposed for the service.</param>
        /// <returns>
        /// A tuple where the first item is a <c>bool</c> indicating if the name is valid,
        /// and the second item is a localized <c>string</c> containing the error message if validation fails.
        /// </returns>
        public static (bool, string) IsServiceNameValid(string? serviceName)
        {
            // 1. Null or Empty Check
            // A service name is a fundamental system identifier and cannot be blank.
            if (string.IsNullOrWhiteSpace(serviceName))
                return (false, Strings.Msg_ValidationError);

            // 2. Invisible Padding Check
            // Leading or trailing spaces are technically permitted by some lower-level Windows APIs,
            // but they cause massive confusion in CLI tools, PowerShell scripts, and visual management consoles.
            if (serviceName != serviceName.TrimEnd())
                return (false, Strings.Msg_ServiceNameContainsTrailingWhitespace);
            if (serviceName != serviceName.TrimStart())
                return (false, Strings.Msg_ServiceNameContainsLeadingWhitespace);

            // 3. Length check
            if (serviceName.Length > AppConfig.MaxServiceNameLength)
                return (false, string.Format(Strings.Msg_ServiceNameLengthReached, AppConfig.MaxServiceNameLength));

            // 4. Structural Integrity Check
            // We reject the input if it fails the shared service name character set rules.
            if (!IsValidServiceNameCharset(serviceName))
                return (false, Strings.Msg_InvalidServiceName);

            // 5. Leading or trailing dots
            // Prevent leading or trailing dots, which cause severe filesystem/registry volatility.
            if (serviceName.StartsWith(".", StringComparison.Ordinal) || serviceName.EndsWith(".", StringComparison.Ordinal))
            {
                return (false, Strings.Msg_ServiceNameLeadingTrailingDot);
            }

            // 6. Reserved Windows device names (case-insensitive across all segments)
            // Tokenize the name by dots to scan every structural segment.
            // This catches (CON.txt, AUX.log, or service.LPT1) uniformly. A leading-dot form (.CON, ..PRN)
            // never reaches this loop: step 5 has already rejected it.
            string[] segments = serviceName.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var segment in segments)
            {
                // Ensure case-insensitive evaluation against the reserved DOS device names blocklist
                if (ReservedNames.IsReservedDeviceName(segment))
                {
                    return (false, string.Format(Strings.Msg_ServiceNameReservedDeviceName, serviceName));
                }
            }

            // If all checks pass, the name is structurally sound for the Windows SCM.
            return (true, string.Empty);
        }

        /// <summary>
        /// Normalizes a file system path by converting it to an absolute path and removing trailing directory separators.
        /// </summary>
        /// <param name="path">The path string to normalize.</param>
        /// <returns>
        /// A fully qualified absolute path without trailing separators;
        /// or <see langword="null"/> if the input is <see langword="null"/>, empty, or consists only of white space.
        /// </returns>
        /// <remarks>
        /// This method uses <see cref="Path.GetFullPath(string)"/> to resolve relative paths (e.g., "." or "..")
        /// based on the current working directory. It then trims any trailing <see cref="Path.DirectorySeparatorChar"/>
        /// to ensure consistent path comparison and storage in the database.
        /// </remarks>
        public static string? NormalizePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                var full = Path.GetFullPath(path);
                // Don't strip the root \ from a drive root like "C:\\" or "\\server\share\\"
                if (Path.GetPathRoot(full)?.Equals(full, StringComparison.OrdinalIgnoreCase) == true)
                    return full;
                return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex)
            {
                Logger.Debug($"NormalizePath: rejected '{path}': {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Determines whether a directory is an NTFS volume mount point.
        /// </summary>
        /// <param name="dir">The directory info instance to check.</param>
        /// <returns><c>true</c> if the directory is a volume mount point; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// DirectoryInfo.LinkTarget returns the print name of a junction/reparse point, which can be
        /// crafted freely by unprivileged creators. To ensure security, this check delegates verification
        /// directly to the Windows Mount Manager via <see cref="NativeMethods.GetVolumeNameForVolumeMountPoint"/>.
        /// </remarks>
        private static bool IsVolumeMountPoint(DirectoryInfo dir)
        {
            var sb = new StringBuilder(50);
            string mountPoint = dir.FullName.TrimEnd('\\') + "\\";
            return NativeMethods.GetVolumeNameForVolumeMountPoint(mountPoint, sb, (uint)sb.Capacity);
        }

        /// <summary>
        /// Recursively walks up the directory tree to determine if the specified path resides
        /// within any directory that is an NTFS reparse point (such as a junction point or symbolic link).
        /// </summary>
        /// <param name="fullPath">The fully canonicalized absolute path to evaluate.</param>
        /// <returns>
        /// <c>true</c> if any ancestor directory in the path hierarchy is a reparse point other than
        /// a volume mount point (see <see cref="IsVolumeMountPoint(DirectoryInfo)"/>);
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// This validation serves as an infiltration and exfiltration guard across the service
        /// ecosystem. It prevents path traversal and redirection bypasses by checking both
        /// the modern <see cref="FileSystemInfo.LinkTarget"/> property and the legacy
        /// <see cref="FileAttributes.ReparsePoint"/> bitmask flag.
        /// </remarks>
        public static bool HasAncestorReparsePoint(string fullPath)
            => HasAncestorReparsePoint(fullPath, null);

        /// <summary>
        /// Walks up the directory tree from the parent of <paramref name="fullPath"/> and determines whether any
        /// directory strictly below <paramref name="trustedDirectory"/> is an NTFS reparse point (such as a
        /// junction point or symbolic link).
        /// </summary>
        /// <param name="fullPath">The fully canonicalized absolute path to evaluate.</param>
        /// <param name="trustedDirectory">
        /// The directory at which the walk stops without inspecting it, such as the application directory the
        /// process was launched from. When <c>null</c>, empty, or not an ancestor of <paramref name="fullPath"/>,
        /// every ancestor is inspected, exactly as <see cref="HasAncestorReparsePoint(string)"/> does.
        /// </param>
        /// <returns>
        /// <c>true</c> if a directory between <paramref name="trustedDirectory"/> and <paramref name="fullPath"/>
        /// is a reparse point other than a volume mount point (see <see cref="IsVolumeMountPoint(DirectoryInfo)"/>);
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// A package manager such as Scoop launches the application through a junction (<c>apps\servy\current</c>),
        /// so the application directory itself, or one of its ancestors, may be a reparse point. That directory is
        /// already trusted, so neither it nor its ancestors are inspected; a junction or symbolic link that lies
        /// between it and the target is still reported.
        /// </remarks>
        public static bool HasAncestorReparsePoint(string fullPath, string? trustedDirectory)
        {
            var parentPath = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(parentPath))
                return false; // drive root or UNC share root - no ancestors to inspect

            string? trustedRoot = string.IsNullOrWhiteSpace(trustedDirectory)
                ? null
                : Path.GetFullPath(trustedDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            var current = new DirectoryInfo(parentPath);

            // Continue walking upward even if the immediate parent does not exist yet.
            // This ensures we don't bypass the check when evaluating paths inside
            // directories that are about to be created.
            while (current != null)
            {
                if (trustedRoot != null &&
                    string.Equals(current.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), trustedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return false; // reached the trusted directory: it and its ancestors are not inspected
                }

                if (current.Exists && !IsVolumeMountPoint(current))
                {
                    if (!string.IsNullOrEmpty(current.LinkTarget) ||
                        (current.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                    {
                        return true;
                    }
                }
                current = current.Parent;
            }
            return false;
        }

        /// <summary>
        /// Determines whether a character is disallowed for use in service names.
        /// </summary>
        /// <param name="c">The character to evaluate.</param>
        /// <returns>
        /// <c>true</c> if the character falls under Unicode control, format,
        /// line separator, or paragraph separator categories; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// This method blocks non-printable characters and structural separators (U+2028, U+2029)
        /// to ensure consistent behavior across file systems and service management APIs.
        /// </remarks>
        private static bool IsDisallowedNameChar(char c)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            return cat == UnicodeCategory.Control
                || cat == UnicodeCategory.Format
                || cat == UnicodeCategory.LineSeparator       // U+2028
                || cat == UnicodeCategory.ParagraphSeparator; // U+2029
        }
    }
}
