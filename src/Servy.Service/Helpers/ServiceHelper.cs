using Servy.Core.Config;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using Servy.Core.NamedPipes;
using Servy.Core.Validation;
using Servy.Service.CommandLine;
using Servy.Service.ProcessManagement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;

namespace Servy.Service.Helpers
{
    /// <inheritdoc />
    public class ServiceHelper : IServiceHelper
    {
        #region Logging Security

        // Entries are matched with '_' or '-' as a word boundary on both sides, so a broad keyword
        // (SECRET, TOKEN, PASSWORD, API) already covers PREFIX_KEYWORD and KEYWORD_SUFFIX
        // (e.g. CLIENT_SECRET, APP_SECRET, SECRET_KEY, DATABASE_PASSWORD, API_KEY, TELEGRAM_TOKEN, DISCORD_TOKEN).
        // Only add a compound entry when neither of its constituent parts is listed (e.g. PRIVATE_KEY, SSH_KEY),
        // or when it is also written without a separator (secretKey, authKey).

        /// <summary>
        /// Long or unambiguous sensitive keywords where letter/digit prefixes are permitted
        /// (e.g., PGPASSWORD, DBPASSWORD, APITOKEN, APIKEY, MY_PASSWORD).
        /// </summary>
        private static readonly string[] LooseKeyWords = new string[]
        {
            // --- Core Credentials ---
            "PASSWORD", "PASSWD", "PASSCODE", "PASSPHRASE", "USERPWD",

            // --- Web & Mobile Auth (JWT/OAuth/Personal Tokens) ---
            "TOKEN", "CREDENTIAL",

            // --- Cloud & Infrastructure (AWS/Azure/GCP) ---
            "SECRET", "ACCOUNTKEY", "ACCESSKEY", "SIGNATURE",

            // --- Databases & Storage ---
            "CONNECTIONSTRING", "CONNSTR", "DATABASE_URL",
            "PROVIDER_CONNECTION_STRING",

            // --- Cryptography & Identity (Specific KEY variants) ---
            "PRIVATE_KEY", "SSH_KEY", "APIKEY", "ENCRYPTION_KEY", "SIGNING_KEY", "MASTER_KEY",
            "SECRET_KEY", "AUTH_KEY", "SESSION_KEY", "JWT_KEY", "SAS_KEY",
            "CERTIFICATE", "THUMBPRINT",

            // --- API & Integration Tokens ---
            "BROWSER_KEY", "WEBHOOK_URL",
            "KUBE_CONFIG"
        };

        /// <summary>
        /// Short or ambiguous sensitive keywords that require a strict leading word boundary
        /// to prevent false positives (e.g., COMPAT, CONCERT, ARKANSAS).
        /// </summary>
        private static readonly string[] StrictKeyWords = new string[]
        {
            // --- Short Core Credentials ---
            "PWD", "PASS", "PIN",

            // --- Web & Mobile Auth ---
            "AUTH", "AUTHORIZATION", "BEARER", "JWT", "SESSION", "COOKIE", "PAT",

            // --- Cloud & Infrastructure ---
            "SAS", "SIG", "SKEY", "TENANT_ID",

            // --- Databases & Storage ---
            "DSN",

            // --- Cryptography & Identity ---
            "CERT", "PFX", "PEM", "SALT", "PEPPER",

            // --- API Service Identifiers ---
            "API"
        };

        /// <summary>
        /// Converts a keyword to its regular expression: a hyphen counts as an underscore (<c>private-key</c>), a listed
        /// separator is optional (<c>privateKey</c>), and the compounds listed without a separator also match with one
        /// (<c>api-key</c>, <c>connection_string</c>).
        /// </summary>
        /// <param name="keyword">An entry of <see cref="LooseKeyWords"/> or <see cref="StrictKeyWords"/>.</param>
        /// <returns>The escaped sub-pattern for the keyword.</returns>
        private static string ToKeyPattern(string keyword)
            => Regex.Replace(
                Regex.Escape(keyword).Replace("_", @"[_\-]?"),
                "^(API|ACCESS|ACCOUNT|CONNECTION|CONN)(KEY|STRING|STR)$",
                @"$1[_\-]?$2",
                RegexOptions.None,
                AppConfig.InputRegexTimeout);

        /// <summary>
        /// Centralized regular expression sub-pattern representing the optimized case-insensitive
        /// word boundaries and alternation maps for sensitive credential keys.
        /// </summary>
        /// <remarks>
        /// A run of words joined by '_' or '-' is tried once, from its first word, and the <c>key</c> group holds the run up to
        /// its end. Trying it again from every keyword inside it takes quadratic time (<c>PASSWORD-PASSWORD-...</c>).
        /// The group is atomic: every keyword in the run leads to the same end, so giving anything back cannot help.
        /// </remarks>
        private static readonly string KeywordBoundaryPattern =
            @"(?i)(?<![a-zA-Z0-9])(?<![a-zA-Z0-9][_\-])(?<key>(?>" +
                // The words before the first one that holds a keyword
                @"(?:[A-Za-z0-9]+[_\-])*?" +
                @"(?:" +
                    @"[A-Za-z0-9]*(?:" + string.Join("|", LooseKeyWords.Select(ToKeyPattern)) + @")S?[0-9]*" +
                    @"|" +
                    @"(?:" + string.Join("|", StrictKeyWords.Select(ToKeyPattern)) + @")S?" +
                @")" +
                // The rest of the run
                @"(?>(?:[_\-][A-Za-z0-9]+)*)(?![a-zA-Z0-9])))";

        /// <summary>
        /// A specialized regex for matching sensitive keys.
        /// Uses the same boundary logic as MaskingRegex to avoid false positives like 'APIPATH' or 'PRIVATELY'.
        /// </summary>
        private static readonly Regex KeyMatcherRegex = new Regex(
            KeywordBoundaryPattern,
            RegexOptions.Compiled,
            AppConfig.InputRegexTimeout);

        /// <summary>
        /// A double-quoted string: <c>\"</c> is an escaped quote, <c>\\</c> is a backslash, and a missing closing
        /// quote runs to the end of the text.
        /// </summary>
        /// <remarks>
        /// The value patterns are mirrored by <c>Protect-SensitiveString</c> in <c>setup/taskschd/ServySecurity.ps1</c>. Keep in sync.
        /// </remarks>
        private const string DoubleQuotedPattern = @"(?>""(?:\\[\s\S]?|[^""\\])*(?:""|\z))";

        /// <summary>
        /// A single-quoted string.
        /// </summary>
        private const string SingleQuotedPattern = "'[^']*'";

        /// <summary>
        /// The end of a quoted value: it is complete only when nothing is glued to its closing quote.
        /// </summary>
        private const string ValueEndPattern = @"(?=[\s,;}\]]|\z)";

        /// <summary>
        /// The position directly after another key and its separator inside a value (<c>"token": "-abc"</c>
        /// or <c>token "-abc"</c>): what follows is the value of that key, not a flag.
        /// </summary>
        private static readonly string AfterKeyPattern =
            "(?<=(?:" + string.Join("|", LooseKeyWords.Select(ToKeyPattern)) +
            "|(?<![a-zA-Z0-9])(?:" + string.Join("|", StrictKeyWords.Select(ToKeyPattern)) + @"))[A-Za-z0-9_\-]*(?:(?:\\?[""'])?\s*[:=]|(?=\s+[""'])))";

        /// <summary>
        /// One word, with any quotes inside it. After its first character an apostrophe is a plain character, and a
        /// double quote that ends the word closes an argument that was opened before the key (<c>"--password=abc"</c>).
        /// </summary>
        private const string WordPattern =
            "(?>(?:" + DoubleQuotedPattern + "|" + SingleQuotedPattern + @"|[^\s""])" +
            @"(?:""" + ValueEndPattern + "|" + DoubleQuotedPattern + @"|[^\s""])*)";

        /// <summary>
        /// A compiled regular expression designed to identify and mask sensitive credentials
        /// within raw command-line argument strings.
        /// </summary>
        /// <remarks>
        /// The value pattern handles both complete quoted strings and words with quotes inside them, including
        /// multi-word values that do not look like subsequent CLI flags. The key may be quoted, as in JSON.
        /// </remarks>
        private static readonly Regex MaskingRegex = new Regex(
             // 1. Unified Keyword Pattern
             KeywordBoundaryPattern +

             // 2. Separator: ':', '=' or '/' (':' and '=' also after the closing quote of a quoted key, " or \"), or whitespace before a non-flag
             @"(?>(?<sep>(?:\\?[""'])?\s*[:=]\s*|/)|(?<sep>\s+)(?![\-/]+[a-zA-Z]))" +

             // 3. Value: a complete quoted string, or every word up to the next CLI flag, with any quotes inside them
             // The flag may be quoted. Directly after another key and its separator it is not a flag but the value of that key.
             // The choice blocks are wrapped in atomic groups (?>...) to prevent catastrophic backtracking timeouts.
             "(?<val>(?>" +
                 DoubleQuotedPattern + ValueEndPattern + "|" +
                 SingleQuotedPattern + ValueEndPattern + "|" +
                 WordPattern + "(?:(?:" + AfterKeyPattern + @"\s+|\s+(?![""']?[\-/]+[a-zA-Z]))" + WordPattern + ")*))",
             RegexOptions.Compiled,
             AppConfig.InputRegexTimeout);

        /// <summary>
        /// Matches the credentials of a URL (<c>scheme://user:password@host</c>), which no key name announces.
        /// </summary>
        /// <remarks>
        /// Runs after the key-based pass, which must see the original text to find where a value ends.
        /// Mirrored by <c>Protect-SensitiveString</c> in <c>setup/taskschd/ServySecurity.ps1</c>. Keep in sync.
        /// </remarks>
        private static readonly Regex UrlUserInfoRegex = new Regex(
            @"://[^\s/?#""]*@",
            RegexOptions.Compiled,
            AppConfig.InputRegexTimeout);

        /// <summary>
        /// The replacement for a match of <see cref="UrlUserInfoRegex"/>: the scheme and the host stay readable.
        /// </summary>
        private const string MaskedUrlUserInfo = "://********@";

        #endregion

        #region Private Fields

        private readonly ICommandLineProvider _commandLineProvider;
        private readonly IProcessHelper _processHelper;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ServiceHelper"/> class.
        /// </summary>
        /// <param name="commandLineProvider">The provider used to access system command line arguments.</param>
        /// <param name="processHelper">The process helper used to resolve paths while parsing, to validate the configured paths, and to start the restarter and <c>shutdown.exe</c>.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if <paramref name="commandLineProvider"/> or <paramref name="processHelper"/> is null.
        /// </exception>
        public ServiceHelper(
            ICommandLineProvider commandLineProvider,
            IProcessHelper processHelper
            )
        {
            _commandLineProvider = commandLineProvider ?? throw new ArgumentNullException(nameof(commandLineProvider));
            _processHelper = processHelper ?? throw new ArgumentNullException(nameof(processHelper));
        }

        #endregion

        #region IServiceHelper implementation

        /// <inheritdoc />
        public void LogStartupArguments(StartOptions options, IServyLogger logger)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            // 1. PUBLIC DATA: Logged to both Local Log and Windows Event Log (logger?.Info)
            logger?.Report(
                  LogLevel.Info,
                  "[Startup Parameters]",
                  $"Servy version: {AppConfig.Version}\n\n" +

                  "--------Main-------------------\n" +
                  $"- serviceName: {options.ServiceName}\n" +
                  $"- realExePath: {options.ExecutablePath}\n" +
                  $"- startupDirectory: {options.StartupDirectory}\n" +
                  $"- priority: {options.Priority}\n" +
                  $"- cpuAffinity: {options.CpuAffinity}\n" +
                  $"- startTimeoutInSeconds: {options.StartTimeoutInSeconds}\n" +
                  $"- stopTimeoutInSeconds: {options.StopTimeoutInSeconds}\n" +
                  $"- enableConsoleUI: {options.EnableConsoleUI}\n" +
                  $"- preserveServiceState: {options.PreserveServiceState}\n" +
                  $"- preservedStartupType: {options.PreservedStartupType}\n\n" +

                  "--------Logging----------------\n" +
                  $"- stdoutFilePath: {options.StdoutPath}\n" +
                  $"- stderrFilePath: {options.StderrPath}\n" +
                  $"- enableSizeRotation: {options.EnableSizeRotation}\n" +
                  $"- rotationSizeInBytes: {options.RotationSizeInBytes}\n" +
                  $"- enableDateRotation: {options.EnableDateRotation}\n" +
                  $"- dateRotationType: {options.DateRotationType}\n" +
                  $"- maxRotations: {options.MaxRotations}\n" +
                  $"- useLocalTimeForRotation: {options.UseLocalTimeForRotation}\n" +
                  $"- enableDebugLogs: {options.EnableDebugLogs}\n\n" +

                  "--------Recovery---------------\n" +
                  $"- enableHealthMonitoring: {options.EnableHealthMonitoring}\n" +
                  $"- heartbeatInterval: {options.HeartbeatIntervalInSeconds}\n" +
                  $"- maxFailedChecks: {options.MaxFailedChecks}\n" +
                  $"- recoveryAction: {options.RecoveryAction}\n" +
                  $"- recoveryOnCleanExit: {options.RecoveryOnCleanExit}\n" +
                  $"- maxRestartAttempts: {options.MaxRestartAttempts}\n" +
                  $"- heartbeatUrl: {MaskUrl(options.HeartbeatUrl)}\n" +
                  $"- heartbeatUrlTimeoutSeconds: {options.HeartbeatUrlTimeoutInSeconds}\n" +
                  $"- enableHeartbeatUrlFlags: {options.EnableHeartbeatUrlFlags}\n" +
                  $"- failureProgramPath: {options.FailureProgramPath}\n" +
                  $"- failureProgramStartupDirectory: {options.FailureProgramStartupDirectory}\n\n" +

                  "--------Advanced---------------\n" +
                  $"- allowOverriddenRuntimeVars: {options.AllowOverriddenRuntimeVars}\n\n" +

                  "--------Pre-Launch-------------\n" +
                  $"- preLaunchExecutablePath: {options.PreLaunchExecutablePath}\n" +
                  $"- preLaunchStartupDirectory: {options.PreLaunchStartupDirectory}\n" +
                  $"- preLaunchStdoutPath: {options.PreLaunchStdoutPath}\n" +
                  $"- preLaunchStderrPath: {options.PreLaunchStderrPath}\n" +
                  $"- preLaunchTimeout: {options.PreLaunchTimeoutInSeconds}\n" +
                  $"- preLaunchRetryAttempts: {options.PreLaunchRetryAttempts}\n" +
                  $"- preLaunchIgnoreFailure: {options.PreLaunchIgnoreFailure}\n\n" +

                  "--------Post-Launch------------\n" +
                  $"- postLaunchExecutablePath: {options.PostLaunchExecutablePath}\n" +
                  $"- postLaunchStartupDirectory: {options.PostLaunchStartupDirectory}\n\n" +

                  "--------Pre-Stop---------------\n" +
                  $"- preStopExecutablePath: {options.PreStopExecutablePath}\n" +
                  $"- preStopStartupDirectory: {options.PreStopStartupDirectory}\n" +
                  $"- preStopTimeout: {options.PreStopTimeoutInSeconds}\n" +
                  $"- preStopLogAsError: {options.PreStopLogAsError}\n\n" +

                  "--------Post-Stop--------------\n" +
                  $"- postStopExecutablePath: {options.PostStopExecutablePath}\n" +
                  $"- postStopStartupDirectory: {options.PostStopStartupDirectory}\n"
            );

            // 2. SENSITIVE DATA: Logged to Local Text Logs ONLY (Servy.Service.log)
            // This is only triggered if EnableDebugLogs is true.
            if (options.EnableDebugLogs)
            {
                string envVarsFormatted = EnvironmentVariablesToString(options.EnvironmentVariables);
                string preLaunchEnvVarsFormatted = EnvironmentVariablesToString(options.PreLaunchEnvironmentVariables);

                Logger.Report(
                    LogLevel.Info,
                    "[Startup Parameters - SENSITIVE DATA]",
                    "NOTE: This section contains sensitive parameters including executable arguments and environment variables.\n" +
                    "--------Main (Sensitive)-------\n" +
                    $"- realArgs: {MaskRawArguments(options.ExecutableArgs)}\n\n" +

                    "--------Recovery (Sensitive)---\n" +
                    $"- failureProgramArgs: {MaskRawArguments(options.FailureProgramExecutableArgs)}\n\n" +

                    "--------Advanced (Sensitive)---\n" +
                    $"- environmentVariables: {envVarsFormatted}\n\n" +

                    "--------Pre-Launch (Sensitive)-\n" +
                    $"- preLaunchExecutableArgs: {MaskRawArguments(options.PreLaunchExecutableArgs)}\n" +
                    $"- preLaunchEnvironmentVariables: {preLaunchEnvVarsFormatted}\n\n" +

                    "--------Post-Launch (Sensitive)\n" +
                    $"- postLaunchExecutableArgs: {MaskRawArguments(options.PostLaunchExecutableArgs)}\n\n" +

                    "--------Pre-Stop (Sensitive)---\n" +
                    $"- preStopExecutableArgs: {MaskRawArguments(options.PreStopExecutableArgs)}\n\n" +

                    "--------Post-Stop (Sensitive)--\n" +
                    $"- postStopExecutableArgs: {MaskRawArguments(options.PostStopExecutableArgs)}\n"
                );
            }
        }

        /// <inheritdoc />
        public void EnsureValidStartupDirectory(StartOptions options, IServyLogger logger)
        {
            // Check if the current directory is missing, malformed, or physically non-existent
            if (string.IsNullOrWhiteSpace(options.StartupDirectory) ||
                !Helper.IsValidPath(options.StartupDirectory) ||
                !Directory.Exists(options.StartupDirectory))
            {
                // 1. Capture original value
                string originalValue = string.IsNullOrWhiteSpace(options.StartupDirectory)
                    ? "[Empty]"
                    : options.StartupDirectory;

                // 2. Establish the absolute floor (System32)
                string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

                // 3. derive fallback from ExecutablePath with explicit guards
                // This avoids ArgumentNullException on older runtimes and handles malformed roots
                string exeDir = string.IsNullOrEmpty(options.ExecutablePath)
                    ? null
                    : Path.GetDirectoryName(options.ExecutablePath);

                // 4. Final safety check: if GetDirectoryName returned null or empty, use System32
                options.StartupDirectory = string.IsNullOrEmpty(exeDir) ? system32 : exeDir;

                // 5. Diagnostic logging with full context
                logger?.Warn($"Working directory '{originalValue}' is invalid or inaccessible. Falling back to '{options.StartupDirectory}'.");
            }
        }

        /// <inheritdoc />
        public string[] GetArgs()
            => _commandLineProvider.GetArgs();

        /// <inheritdoc />
        public StartOptions ParseOptions(INamedPipesService namedPipesService, string[] fullArgs)
            => StartOptionsParser.Parse(namedPipesService, _processHelper, fullArgs);

        /// <inheritdoc />
        public bool ValidateAndLog(StartOptions options, IServyLogger logger)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            LogStartupArguments(options, logger);

            if (!ValidateStartupOptions(logger, options))
            {
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        public void RestartProcess(
                    IProcessWrapper process,
                    StartProcessCallback startProcess,
                    string realExePath,
                    string realArgs,
                    string workingDir,
                    List<EnvironmentVariable> environmentVariables,
                    bool allowOverriddenRuntimeVars,
                    IServyLogger logger,
                    int stopTimeoutMs,
                    CancellationToken cancellationToken = default)
        {
            if (startProcess == null) throw new ArgumentNullException(nameof(startProcess));

            try
            {
                logger?.Info("Restarting child process...");

                if (process != null)
                {
                    try
                    {
                        // Capture lineage BEFORE stopping
                        var parentPid = 0;
                        var parentStartTime = DateTime.MinValue;
                        try
                        {
                            parentPid = process.Id;
                            parentStartTime = process.StartTime;
                        }
                        catch (Exception ex)
                        {
                            logger?.Warn($"RestartProcess error while getting process PID and StartTime: {ex.Message}");
                        }

                        if (!process.HasExited)
                        {
                            process.Stop(stopTimeoutMs);
                        }

                        // Always sweep descendants -- orphans persist even after the parent exits.
                        try
                        {
                            process.StopDescendants(parentPid, parentStartTime, stopTimeoutMs);
                        }
                        catch (Exception ex)
                        {
                            logger?.Warn($"RestartProcess descendant cleanup failed: {ex.Message}");
                        }
                    }
                    catch (Exception ex)
                    {
                        logger?.Error("Failed to stop old child process; proceeding with launch anyway to avoid restart loop.", ex);
                    }
                }

                if (startProcess.Invoke(realExePath, realArgs, workingDir, environmentVariables, allowOverriddenRuntimeVars, cancellationToken))
                {
                    logger?.Info("Process restarted.");
                }
            }
            catch (Exception ex)
            {
                logger?.Error($"Failed to restart process '{realExePath}'.", ex);
            }
            finally
            {
                // Ensure the old process wrapper is disposed to prevent
                // handle leaks during repeated recovery cycles.
                process?.Dispose();
            }
        }

        /// <inheritdoc />
        public void RestartService(string serviceName, IServyLogger logger)
        {
            try
            {
                // Same resolution rules as the other shipped executables: AppConfig owns the
                // DEBUG/RELEASE split for all three, so the validation and the launch cannot drift.
                var restarter = AppConfig.GetServyRestarterPath();

                if (!File.Exists(restarter))
                {
                    logger?.Error($"{AppConfig.ServyRestarterExe} not found.");
                    return;
                }

                // The restarter runs under this service account, so it logs in the service's own log folder, the only
                // one the account can write
                var psi = new ProcessStartInfo
                {
                    FileName = restarter,
                    Arguments = Helper.Quote(serviceName) + " " + Helper.Quote(ServiceLogPaths.GetFolderPath(serviceName)),
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                using (var process = _processHelper.Start(psi))
                {
                    if (process == null)
                    {
                        logger?.Error($"Failed to start {AppConfig.ServyRestarterExe}.");
                        return;
                    }

                    int restarterExeMaxWaitMs = GetRestarterExeMaxWaitMs();
                    int restarterKillGracePeriodMs = GetRestarterKillGracePeriodMs();

                    // 1. Wait for the restarter to complete the Stop/Start cycle
                    if (!WaitForProcessExit(process, restarterExeMaxWaitMs))
                    {
                        logger?.Error($"{AppConfig.ServyRestarterExe} timed out after {restarterExeMaxWaitMs / (double)AppConfig.MillisecondsPerMinute} minutes. Forcing termination to prevent orphan conflicts.");

                        try
                        {
                            // 2. Kill the orphaned restarter
                            KillProcess(process);

                            // 3. Brief wait to ensure kernel cleanup is complete before we return control
                            if (!WaitForProcessExit(process, restarterKillGracePeriodMs))
                            {
                                logger?.Warn($"Restarter killed, but kernel cleanup is taking longer than {restarterKillGracePeriodMs / (double)AppConfig.MillisecondsPerSecond} seconds.");
                            }
                        }
                        catch (Exception killEx)
                        {
                            logger?.Error($"Failed to kill orphaned restarter: {killEx.Message}");
                        }

                        return;
                    }

                    if (process.ExitCode == 0)
                    {
                        logger?.Info($"{AppConfig.ServyRestarterExe} exited with code {process.ExitCode}.");
                    }
                    else
                    {
                        logger?.Error($"{AppConfig.ServyRestarterExe} exited with non-zero code {process.ExitCode}; the service restart likely failed.");
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.Error("Failed to launch restarter.", ex);
            }
        }

        /// <summary>
        /// Seam to retrieve the maximum wait time for the restarter process exit.
        /// </summary>
        protected virtual int GetRestarterExeMaxWaitMs()
            => AppConfig.RestarterExeMaxWaitMs;

        /// <summary>
        /// Seam to retrieve the grace period wait time after killing the restarter process.
        /// </summary>
        protected virtual int GetRestarterKillGracePeriodMs()
            => AppConfig.RestarterKillGracePeriodMs;

        /// <summary>
        /// Seam to wrap <see cref="Process.WaitForExit(int)"/> for unit testing.
        /// </summary>
        protected virtual bool WaitForProcessExit(Process process, int milliseconds)
            => process.WaitForExit(milliseconds);

        /// <summary>
        /// Seam to wrap <see cref="Process.Kill()"/> for unit testing.
        /// </summary>
        protected virtual void KillProcess(Process process)
            => process.Kill();

        /// <inheritdoc />
        public void RestartComputer(IServyLogger logger)
        {
            try
            {
                var shutdownExe = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "shutdown.exe");

                using (var process = _processHelper.Start(new ProcessStartInfo
                {
                    FileName = shutdownExe,
                    Arguments = "/r /t 0 /f",
                    CreateNoWindow = true,
                    UseShellExecute = false
                }))
                {
                    // The using block ensures the native process handle is closed
                    // immediately after the process is launched, preventing a
                    // handle leak in the calling application.
                    if (process == null)
                    {
                        logger?.Error("Failed to launch shutdown.exe for RestartComputer; no process was started.");
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.Error("Failed to restart computer.", ex);
            }
        }

        /// <inheritdoc />
        public void RequestAdditionalTime(ServiceBase service, int milliseconds, IServyLogger logger)
        {
            if (service == null) return;

            try
            {
                RequestAdditionalTimeCore(service, milliseconds);
                logger?.Debug($"Requested additional {milliseconds} ms for service operation.");
            }
            catch (InvalidOperationException)
            {
                // SCM no longer accepts wait hints (service likely exiting)
            }
            catch (Exception ex)
            {
                // Last-resort safety: never let SCM signaling crash the service
                logger?.Error($"RequestAdditionalTime failed for service '{service.ServiceName}'.", ex);
            }
        }

        /// <summary>
        /// Forwards the wait hint to <see cref="ServiceBase.RequestAdditionalTime(int)"/>.
        /// </summary>
        /// <remarks>
        /// Seam only. <see cref="ServiceBase.RequestAdditionalTime(int)"/> succeeds solely for a
        /// service actually running under the SCM, so a test subclass overrides this to reach the
        /// success path and the last-resort catch of <see cref="RequestAdditionalTime"/>.
        /// </remarks>
        /// <param name="service">The service hosting the operation that needs more time.</param>
        /// <param name="milliseconds">The additional time to request, in milliseconds.</param>
        protected virtual void RequestAdditionalTimeCore(ServiceBase service, int milliseconds)
        {
            service.RequestAdditionalTime(milliseconds);
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Converts a collection of environment variables into a single formatted string,
        /// automatically masking values for keys recognized as sensitive and any secret named inside another value.
        /// </summary>
        /// <param name="vars">The collection of environment variables to process.</param>
        /// <returns>A semicolon-separated string of key-value pairs, or "None" if the collection is null or empty.</returns>
        private static string EnvironmentVariablesToString(IEnumerable<EnvironmentVariable> vars)
        {
            if (vars == null || !vars.Any()) return "None";

            return string.Join("; ", vars.Select(v =>
                $"{v.Name}={MaskSensitiveValue(v.Name, v.Value)}"));
        }

        /// <summary>
        /// Evaluates a key-value pair and returns a masked string if the key matches
        /// known sensitive patterns. Otherwise the value is masked like command-line arguments: the secrets it names itself
        /// (<c>-Ddb.password=...</c>, a connection string) and the credentials of its URLs.
        /// </summary>
        /// <param name="key">The name of the variable or setting.</param>
        /// <param name="value">The raw value to potentially mask.</param>
        /// <returns>The value with the secrets inside it masked, or "********" if the key is deemed sensitive.</returns>
        private static string MaskSensitiveValue(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return value;
            if (string.IsNullOrWhiteSpace(key)) return value;

            try
            {
                // Use the strict key matcher to avoid greedy substring matches
                if (KeyMatcherRegex.IsMatch(key)) return "********";

                // The value may name a secret itself (JAVA_OPTS=-Ddb.password=..., a connection string)
                return MaskRawArguments(value);
            }
            catch (RegexMatchTimeoutException)
            {
                Logger.Warn($"Regex timeout while masking the value of key '{key}'. Defaulting to masked.");
                return "********";
            }
        }

        /// <summary>
        /// Uses a timed regular expression to identify and mask sensitive credentials
        /// within a raw command-line argument string.
        /// </summary>
        /// <param name="args">The raw string of executable arguments.</param>
        /// <returns>A string with masked credentials, or the original string if no sensitive patterns are found.</returns>
        internal static string MaskRawArguments(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return args;

            try
            {
                string masked = MaskingRegex.Replace(args, m =>
                {
                    string key = m.Groups["key"].Value;
                    string sep = m.Groups["sep"].Value;

                    // Redact the entire captured value regardless of quotes or spaces to guarantee no credential leaks.
                    return $"{key}{sep}********";
                });

                return UrlUserInfoRegex.Replace(masked, MaskedUrlUserInfo);
            }
            catch (RegexMatchTimeoutException)
            {
                Logger.Warn("Regex timeout occurred while masking arguments. Output has been fully masked for security.");
                return "[MASKED DUE TO TIMEOUT]";
            }
        }

        /// <summary>
        /// Masks the dynamic segments of a URL for logging purposes, preserving the scheme, the host and the first
        /// 5 characters of the path as a hint. Explicitly strips out embedded credentials (UserInfo), query parameters,
        /// the fragment and the rest of the path.
        /// </summary>
        /// <param name="url">The URL to mask.</param>
        /// <returns>The fully scrubbed and masked URL.</returns>
        internal static string MaskUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return string.Empty;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return "[INVALID URL]";
            }

            // Keep only scheme://host plus a 5-character path hint; strips user:pass, the query string, and the fragment
            string baseSecuredUri = $"{uri.Scheme}://{uri.Host}";
            string localPath = uri.LocalPath;

            if (localPath.Length > 6)
            {
                // localPath.Length > 6 guarantees at least 5 characters after the leading '/'
                string dynamicSegment = localPath.Substring(1, 5);
                return $"{baseSecuredUri}/{dynamicSegment}... [MASKED]";
            }

            return $"{baseSecuredUri}/... [MASKED]";
        }

        /// <summary>
        /// Validates the critical configuration paths and service identity within the startup options.
        /// Uses reflection to automatically validate any property decorated with ServicePathAttribute.
        /// </summary>
        /// <remarks>
        /// This method performs a series of integrity checks on:
        /// <list type="bullet">
        /// <item><description>Required fields (Service Name and Main Executable Path).</description></item>
        /// <item><description>The existence and validity of primary, failure, pre-launch, post-launch, pre-stop, and post-stop executable paths.</description></item>
        /// <item><description>The validity of associated working directories for all configured processes.</description></item>
        /// </list>
        /// Any validation failure is logged as an error to the provided <paramref name="logger"/>.
        /// </remarks>
        /// <param name="logger">The logger instance used to report specific validation errors.</param>
        /// <param name="options">The <see cref="StartOptions"/> instance containing the configuration to validate.</param>
        /// <returns>
        /// <c>true</c> if all mandatory paths and directories are valid; otherwise, <c>false</c>.
        /// </returns>
        private bool ValidateStartupOptions(IServyLogger logger, StartOptions options)
        {
            // 1. Explicit check for ServiceName (not a path field)
            if (string.IsNullOrWhiteSpace(options.ServiceName))
            {
                logger?.Error("Service name empty");
                return false;
            }

            // 2. Reflective path evaluation using shared validator
            var violation = ServicePathValidator.FindFirstViolation(options, _processHelper.ValidatePath);
            if (violation != null)
            {
                if (violation.IsMissing)
                {
                    logger?.Error($"{violation.Attribute.Label} not provided.");
                }
                else
                {
                    logger?.Error($"{violation.Attribute.Label} {violation.Value} is invalid.");
                }

                return false;
            }

            return true;
        }

        #endregion
    }
}
