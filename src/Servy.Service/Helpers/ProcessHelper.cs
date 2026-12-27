using Servy.Core.Config;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Logging;
using Servy.Core.RegexWrapper;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Servy.Service.Helpers
{
    /// <summary>
    /// Helper methods for processes.
    /// </summary>
    public static class ProcessHelper
    {
        #region Static Fields

        /// <summary>
        /// Compiled regex to identify standard environment variable placeholders.
        /// Includes a match timeout to prevent ReDoS attacks.
        /// </summary>
        internal static IRegexWrapper EnvVarRegex = new RegexWrapper(new Regex(
            @"(%[^%=\r\n]+%)",
            RegexOptions.Compiled,
            AppConfig.InputRegexTimeout)); // AppConfig.InputRegexTimeout is generous for this pattern

        #endregion

        /// <summary>
        /// Recursively kills the specified process and all of its child processes.
        /// This method is intended for .NET Framework 4.8 where <c>Process.Kill(true)</c>
        /// is not available.
        /// </summary>
        /// <param name="process">The root process to terminate.</param>
        /// <remarks>
        /// Uses WMI (<c>Win32_Process</c>) to enumerate child processes by <c>ParentProcessId</c>.
        /// Children are killed first, followed by the parent process, to avoid leaving orphaned processes.
        /// <c>ParentProcessId</c> is a number that Windows reuses, so a process that started before its supposed
        /// parent (beyond <see cref="AppConfig.PidReuseToleranceSeconds"/>) is an unrelated process and is skipped.
        /// A child whose start time cannot be read is skipped too.
        /// Any exceptions (e.g., process already exited) are caught and ignored.
        /// </remarks>
        public static void KillProcessTree(Process process)
        {
            KillProcessTree(process, QueryChildPids, p => p.StartTime);
        }

        /// <summary>
        /// Recursively kills the specified process and all of its child processes, using the given
        /// child enumerator and start time reader.
        /// </summary>
        /// <param name="process">The root process to terminate.</param>
        /// <param name="getChildPids">Returns the PIDs whose recorded parent is the given PID.</param>
        /// <param name="getStartTime">Returns the start time of a process; may throw when it cannot be read.</param>
        /// <remarks>
        /// This is a seam over the WMI query and <see cref="Process.StartTime"/>, so that tests can offer
        /// a recycled parent PID and an unreadable start time. <see cref="KillProcessTree(Process)"/> forwards
        /// to it with the real ones.
        /// </remarks>
        internal static void KillProcessTree(Process process, Func<int, IEnumerable<int>> getChildPids, Func<Process, DateTime> getStartTime)
        {
            try
            {
                if (process == null || process.HasExited)
                    return;

                // Without the parent's start time no child can be verified: kill only the process itself.
                var parentStart = TryGetStartTimeUtc(process, getStartTime);
                if (parentStart != null)
                {
                    foreach (var childPid in getChildPids(process.Id))
                    {
                        try
                        {
                            using (var childProc = Process.GetProcessById(childPid))
                            {
                                var childStart = TryGetStartTimeUtc(childProc, getStartTime);
                                if (childStart == null)
                                    continue;

                                // Older than its parent: the parent PID was recycled, this is not our child.
                                if (childStart < parentStart.Value.AddSeconds(-AppConfig.PidReuseToleranceSeconds))
                                    continue;

                                KillProcessTree(childProc, getChildPids, getStartTime); // recursively kill children
                            }
                        }
                        catch
                        {
                            // child may have already exited
                        }
                    }
                }

                // Kill the main process last
                process.Kill();
                process.WaitForExit(30_000); // safety timeout
            }
            catch
            {
                // ignore errors (access denied, already exited, etc.)
            }
        }

        /// <summary>
        /// Enumerates the PIDs of the processes whose recorded parent is the given PID, using WMI.
        /// </summary>
        /// <param name="parentPid">The parent PID to look up.</param>
        /// <returns>The PIDs of the candidate children.</returns>
        private static IEnumerable<int> QueryChildPids(int parentPid)
        {
            using (var searcher = new System.Management.ManagementObjectSearcher(
                       $"Select * From Win32_Process Where ParentProcessId={parentPid}"))
            {
                foreach (var obj in searcher.Get())
                {
                    yield return Convert.ToInt32(obj["ProcessId"]);
                }
            }
        }

        /// <summary>
        /// Reads the start time of a process without throwing.
        /// </summary>
        /// <param name="process">The process to inspect.</param>
        /// <param name="getStartTime">Returns the start time of a process; may throw when it cannot be read.</param>
        /// <returns>The start time in UTC, or <c>null</c> when it cannot be read (process exited, access denied).</returns>
        private static DateTime? TryGetStartTimeUtc(Process process, Func<Process, DateTime> getStartTime)
        {
            try
            {
                return getStartTime(process).ToUniversalTime();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Expands environment variables and command-line arguments, auditing both for unexpanded placeholders.
        /// </summary>
        /// <param name="vars">The list of environment variables to expand.</param>
        /// <param name="allowOverriddenRuntimeVars">If set to <c>true</c>, allows runtime environment variables to be overridden; if <c>false</c>, preserves existing runtime variables.</param>
        /// <param name="rawArgs">The raw command-line arguments to expand.</param>
        /// <param name="logger">The logger instance for logging messages.</param>
        /// <param name="contextPrefix">An optional prefix for logging (e.g., "Pre-Launch", "Post-Stop").</param>
        /// <returns>A tuple containing the expanded environment dictionary and the expanded arguments string.</returns>
        public static (Dictionary<string, string> env, string expandedArgs) ExpandAndAudit(
            List<EnvironmentVariable> vars, bool allowOverriddenRuntimeVars,
            string rawArgs, IServyLogger logger, string contextPrefix = "")
        {
            string prefix = string.IsNullOrWhiteSpace(contextPrefix) ? string.Empty : $"[{contextPrefix}] ";

            // 1. Expand environment variables list, keeping '%%' escapes encoded until the audit has run
            var expandedEnv = EnvironmentVariableHelper.ExpandEnvironmentVariablesEncoded(vars, allowOverriddenRuntimeVars);

            // 2. Audit the user-configured variables (system entries were inherited, not configured).
            // A blocked override is skipped too: the dictionary then holds the inherited value, not the configured one.
            // The escape token contains no '%', so a correctly escaped '%%' cannot match as a placeholder.
            foreach (var name in vars.Select(v => v.Name).Where(n => !string.IsNullOrWhiteSpace(n)
                && !EnvironmentVariableHelper.IsOverrideBlocked(n, allowOverriddenRuntimeVars)))
            {
                if (expandedEnv.TryGetValue(name, out var value))
                {
                    LogUnexpandedPlaceholders(value ?? string.Empty, $"{prefix}Environment Variable '{name}'", logger);
                }
            }

            EnvironmentVariableHelper.DecodePercentEscapes(expandedEnv);

            // 3. Expand command-line arguments using the expanded environment, escapes still encoded
            var encodedArgs = EnvironmentVariableHelper.ExpandEnvironmentVariablesEncoded(rawArgs, expandedEnv);

            // 4. Audit arguments for leftover placeholders, then decode the escapes
            LogUnexpandedPlaceholders(encodedArgs, $"{prefix}Arguments", logger);
            var expandedArgs = EnvironmentVariableHelper.DecodePercentEscapes(encodedArgs);

            return (expandedEnv, expandedArgs);
        }

        /// <summary>
        /// Logs a warning for any unexpanded environment variable placeholders found in the given string.
        /// </summary>
        /// <param name="input">The string to inspect.</param>
        /// <param name="context">The descriptive context (e.g., "Arguments").</param>
        /// <param name="logger">The logger instance for logging messages.</param>
        private static void LogUnexpandedPlaceholders(string input, string context, IServyLogger logger)
        {
            if (string.IsNullOrEmpty(input))
                return;

            try
            {
                foreach (string placeholder in EnvVarRegex.MatchValues(input))
                {
                    logger?.Warn($"Unexpanded environment variable {placeholder} in {context}");
                }
            }
            catch (RegexMatchTimeoutException ex)
            {
                // Log that the check itself timed out to avoid silent failure
                logger?.Error($"Regex timeout while inspecting placeholders in {context}. Input length: {input.Length}", ex);
            }
        }
    }
}
