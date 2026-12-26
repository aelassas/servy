using Servy.Core.Config;
using Servy.Core.EnvironmentVariables;
using Servy.Core.Helpers;
using Servy.Core.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Servy.Service.Helpers
{
    /// <summary>
    /// Provides helper methods for expanding system and custom environment variables.
    /// Supports expansion in values, process arguments, executable paths, and working directories,
    /// including cross-references between custom environment variables.
    /// </summary>
    /// <example>
    /// Example usage:
    /// <code>
    /// var customVars = new List&lt;EnvironmentVariable&gt;
    /// {
    ///     new EnvironmentVariable { Name = "LOG_DIR", Value = "%ProgramData%\\Servy\\logs" },
    ///     new EnvironmentVariable { Name = "APP_HOME", Value = "%LOG_DIR%\\bin" }
    /// };
    ///
    /// var expandedEnv = EnvironmentVariableHelper.ExpandEnvironmentVariables(customVars, allowOverriddenRuntimeVars: false);
    ///
    /// // expandedEnv["LOG_DIR"] = "C:\\ProgramData\\Servy\\logs"
    /// // expandedEnv["APP_HOME"] = "C:\\ProgramData\\Servy\\logs\\bin"
    ///
    /// string path = EnvironmentVariableHelper.ExpandEnvironmentVariables(
    ///     "%APP_HOME%\\myapp.exe",
    ///     expandedEnv);
    ///
    /// // path = "C:\\ProgramData\\Servy\\logs\\bin\\myapp.exe"
    /// </code>
    /// </example>
    public static class EnvironmentVariableHelper
    {
        /// <summary>
        /// A deterministic, reserved token used to temporarily protect '%%' escape sequences
        /// from being parsed during the fixed-point expansion loop. Uses the Unicode Replacement
        /// Character (\uFFFD) to guarantee no collisions with legitimate user input.
        /// </summary>
        internal const string PercentEscapeToken = "\uFFFD_SERVY_ESC_PERCENT_\uFFFD";

        /// <summary>
        /// Gets a read-only collection of immutable protected system variable names that should never be overridden by user configuration under any circumstance.
        /// </summary>
        internal static IReadOnlyCollection<string> ImmutableProtectedVariableNames => ImmutableProtectedVariables;

        /// <summary>
        /// Gets a read-only collection of overridable protected variable names that are blocked by default to prevent injection,
        /// but can be safely overridden when explicitly permitted by service policy.
        /// </summary>
        internal static IReadOnlyCollection<string> OverridableProtectedVariableNames => OverridableProtectedVariables;

        /// <summary>
        /// Gets a read-only collection of all protected system variable names (both immutable core system variables and default-blocked runtime variables).
        /// </summary>
        internal static IReadOnlyCollection<string> ProtectedVariableNames => AllProtectedVariables;

        /// <summary>
        /// Core system integrity, identity, and security variables that can NEVER be overridden
        /// under any circumstance to prevent privilege escalation, process hijacking, and system instability.
        /// </summary>
        private static readonly HashSet<string> ImmutableProtectedVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // --- System Integrity ---
            "PATH", "COMSPEC", "SYSTEMROOT", "WINDIR", "SYSTEMDRIVE", "TEMP", "TMP", "PATHEXT",
            "PROGRAMFILES", "PROGRAMFILES(X86)", "PROGRAMW6432",
            "COMMONPROGRAMFILES", "COMMONPROGRAMFILES(X86)", "COMMONPROGRAMW6432",

            // --- Profile / Identity Redirection ---
            "APPDATA", "LOCALAPPDATA", "PUBLIC",
            "HOMEDRIVE", "HOMEPATH", "HOME",
            "USERDOMAIN", "USERDOMAIN_ROAMINGPROFILE", "LOGONSERVER",

            // --- User & Profile Integrity ---
            "USERNAME", "USERPROFILE", "ALLUSERSPROFILE", "PROGRAMDATA", "PSMODULEPATH",

            // --- Windows AppCompat / Debugger Injection Vectors ---
            "__COMPAT_LAYER", "SHIM_FILE_LOG", "SHIM_DEBUG_LEVEL",
            "_NT_SYMBOL_PATH", "_NT_ALT_SYMBOL_PATH", "_NT_SOURCE_PATH",
            "MICROSOFT_TELEMETRY_ENV_OVERRIDE",

            // Global/Unix-like fallback (for MinGW/WSL/Cygwin contexts)
            "LD_PRELOAD", "LD_LIBRARY_PATH", "LD_AUDIT",

            // PowerShell Injection / Hardening Bypass
            "__PSLockDownPolicy",          // Forces a weaker LanguageMode at PS startup
            "PSExecutionPolicyPreference", // Overrides ExecutionPolicy at PS startup
        };

        /// <summary>
        /// Runtime application, framework, and diagnostic variables that are blocked by default to prevent injection,
        /// but can be overridden on a per-service basis if explicitly allowed by configuration policy.
        /// </summary>
        private static readonly HashSet<string> OverridableProtectedVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // --- Runtime Injection & Hijack Vectors ---

            // .NET & CLR Runtime Injection / Diagnostics (Legacy & Modern CoreCLR)
            "COR_ENABLE_PROFILING", "COR_PROFILER", "COR_PROFILER_PATH",
            "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER", "CORECLR_PROFILER_PATH",
            "DOTNET_STARTUP_HOOKS", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "DOTNET_HOST_PATH",
            "DOTNET_BUNDLE_EXTRACT_BASE_DIR", "DOTNET_ADDITIONAL_DEPS", "DOTNET_SHARED_STORE",

            // Modern Diagnostic Attach Surfaces
            "DOTNET_DiagnosticPorts",           "COMPlus_DiagnosticPorts",
            "DOTNET_EnableDiagnostics",         "COMPlus_EnableDiagnostics",
            "DOTNET_EnableDiagnostics_IPC",     "COMPlus_EnableDiagnostics_IPC",
            "DOTNET_EnableDiagnostics_Profiler","COMPlus_EnableDiagnostics_Profiler",
            "DOTNET_EnableEventPipe",           "COMPlus_EnableEventPipe",

            // Runtime Custom Component Loading & Assembly Layout Adjustments
            "DOTNET_GCName",                    "COMPlus_GCName",
            "DOTNET_GCPath",                    "COMPlus_GCPath",
            "DOTNET_LegacyHostPolicy",          "COMPlus_LegacyHostPolicy",
            "DOTNET_LegacyTransform",           "COMPlus_LegacyTransform",
            "DOTNET_PerfMapEnabled",            "COMPlus_PerfMapEnabled",
            "DOTNET_ZapDisable",                "COMPlus_ZapDisable",

            // MiniDump Storage Layout Targets (Prevents sensitive memory leakage redirection)
            "DOTNET_DbgEnableMiniDump",         "COMPlus_DbgEnableMiniDump",
            "DOTNET_DbgMiniDumpName",           "COMPlus_DbgMiniDumpName",
            "DOTNET_DbgMiniDumpType",           "COMPlus_DbgMiniDumpType",

            // Java Injection - Covers direct java.exe (TOOL_OPTIONS, JDK_JAVA_OPTIONS) and common shell-wrapper launchers (OPTS)
            "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "JAVA_OPTS", "JAVA_OPTIONS",
            "CATALINA_OPTS", "CATALINA_JAVA_OPTS",
            "MAVEN_OPTS", "M2_OPTS",
            "GRADLE_OPTS",
            "ANT_OPTS",
            "JBOSS_JAVA_OPTS", "WILDFLY_OPTS",
            "CLASSPATH", "JAVA_HOME", "JRE_HOME", "JDK_HOME",

            // Node.js & NPM Injection - Covers direct runtime, npm config wrappers, and rogue CA injection
            "NODE_OPTIONS", "NODE_PATH", "NODE_EXTRA_CA_CERTS",
            "NPM_CONFIG_PREFIX", "NPM_CONFIG_USERCONFIG", "NPM_CONFIG_GLOBALCONFIG",

            // TLS Trust Store & OpenSSL Configuration - Rogue CA injection, provider/engine module loading,
            // and outbound traffic redirection via a proxy of the attacker's choosing
            "OPENSSL_CONF", "OPENSSL_MODULES",
            "SSL_CERT_FILE", "SSL_CERT_DIR",
            "REQUESTS_CA_BUNDLE", "CURL_CA_BUNDLE",
            "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY",

            // Python Injection - Covers interpreters and package manager wrappers
            "PYTHONSTARTUP", "PYTHONPATH", "PYTHONHOME",
            "PYTHONUSERBASE", "PYTHONEXECUTABLE",

            // Ruby & Perl Injection
            "RUBYOPT", "RUBYLIB", "PERL5OPT", "PERL5LIB", "PERLLIB",

            // PHP Injection - Prevents loading malicious extensions or rogue php.ini files
            "PHPRC", "PHP_INI_SCAN_DIR",
        };

        /// <summary>
        /// Combined lookup set containing both immutable system core variables and default-blocked runtime variables.
        /// </summary>
        private static readonly HashSet<string> AllProtectedVariables = new HashSet<string>(
            ImmutableProtectedVariables.Concat(OverridableProtectedVariables),
            StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Indicates whether a configured value for the specified variable is ignored because the variable is protected.
        /// </summary>
        /// <param name="name">The name of the environment variable, exactly as configured.</param>
        /// <param name="allowOverriddenRuntimeVars">
        /// <c>true</c> if the service may override the protected runtime variables; it has no effect on the immutable system variables.
        /// </param>
        /// <returns><c>true</c> if the configured value is ignored; otherwise, <c>false</c>.</returns>
        internal static bool IsOverrideBlocked(string name, bool allowOverriddenRuntimeVars)
        {
            return ImmutableProtectedVariables.Contains(name)
                || (!allowOverriddenRuntimeVars && OverridableProtectedVariables.Contains(name));
        }

        /// <summary>
        /// Builds a dictionary of environment variables by merging the current system environment
        /// with the provided custom environment variables. All values are expanded so that system
        /// and custom variables can reference each other (e.g. %ProgramData%, %MY_CUSTOM_VAR%).
        /// Supports escaping '%' via '%%' (e.g. '100%%' resolves to '100%').
        /// </summary>
        /// <param name="environmentVariables">
        /// A list of custom environment variables to include. May be <c>null</c>.
        /// </param>
        /// <param name="allowOverriddenRuntimeVars">
        /// If set to <c>true</c>, permits overriding framework/runtime options (such as JAVA_OPTS or NODE_OPTIONS).
        /// Core OS system variables (such as PATH or SYSTEMROOT) remain strictly immutable regardless of this flag.
        /// </param>
        /// <returns>
        /// A dictionary containing system environment variables combined with the provided custom ones,
        /// with all values fully expanded using a multi-pass fixed-point resolution to safely handle cross-references.
        /// </returns>
        public static Dictionary<string, string> ExpandEnvironmentVariables(
            List<EnvironmentVariable> environmentVariables,
            bool allowOverriddenRuntimeVars)
        {
            return DecodePercentEscapes(ExpandEnvironmentVariablesEncoded(environmentVariables, allowOverriddenRuntimeVars));
        }

        /// <summary>
        /// Performs the same expansion as <see cref="ExpandEnvironmentVariables(List{EnvironmentVariable}, bool)"/>,
        /// but leaves every '%%' escape encoded as <see cref="PercentEscapeToken"/> instead of collapsing it to '%'.
        /// </summary>
        /// <remarks>
        /// <see cref="PercentEscapeToken"/> contains no '%', so a caller can audit the result for unexpanded
        /// placeholders without mistaking an escaped percent for one, then pass it to
        /// <see cref="DecodePercentEscapes(Dictionary{string, string})"/> to obtain the public result.
        /// </remarks>
        /// <param name="environmentVariables">
        /// A list of custom environment variables to include. May be <c>null</c>.
        /// </param>
        /// <param name="allowOverriddenRuntimeVars">
        /// If set to <c>true</c>, permits overriding framework/runtime options (such as JAVA_OPTS or NODE_OPTIONS).
        /// Core OS system variables (such as PATH or SYSTEMROOT) remain strictly immutable regardless of this flag.
        /// </param>
        /// <returns>
        /// A dictionary containing system environment variables combined with the provided custom ones,
        /// fully expanded, with '%%' escapes still encoded as <see cref="PercentEscapeToken"/>.
        /// </returns>
        internal static Dictionary<string, string> ExpandEnvironmentVariablesEncoded(
            List<EnvironmentVariable> environmentVariables,
            bool allowOverriddenRuntimeVars)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Isolate custom definitions from system environmental maps to prevent cross-contamination
            var customSnapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var systemEnv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1. Load System Environment. A service inherits the Service Control Manager's environment, built at boot;
            //    bring the process up to date with the System variables added, changed or removed since, so the child
            //    process and the expansion below see what a freshly started service would see (#7393).
            SystemEnvironmentHelper.RefreshProcessEnvironment();
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                string key = (string)entry.Key;
                string val = (string)entry.Value;

                result[key] = val;
                systemEnv[key] = val;
            }

            // 2. Merge Custom Variables with SECURITY CHECK & ESCAPE PROTECTION
            if (environmentVariables != null)
            {
                foreach (var envVar in environmentVariables)
                {
                    if (string.IsNullOrWhiteSpace(envVar.Name)) continue;

                    // Tier 1: Immutable Core System Variables - NEVER allowed to be overridden
                    if (ImmutableProtectedVariables.Contains(envVar.Name))
                    {
                        Logger.Warn($"Security: Blocked an attempt to override immutable system variable '{envVar.Name}'. Custom values for this variable are ignored to prevent core OS instability or privilege escalation.");
                        continue;
                    }

                    // Tier 2: Overridable Runtime Variables - Blocked by default unless explicitly allowed by policy
                    if (OverridableProtectedVariables.Contains(envVar.Name))
                    {
                        if (!allowOverriddenRuntimeVars)
                        {
                            Logger.Warn($"Security: Blocked an attempt to override protected runtime variable '{envVar.Name}'. Custom values for this variable are ignored to prevent runtime injection. Enable 'AllowOverriddenRuntimeVars' in service settings to allow this override.");
                            continue;
                        }

                        Logger.Info($"Security Audit: Override for protected runtime variable '{envVar.Name}' permitted by service policy configuration.");
                    }

                    // Encode '%%' into a temporary token to prevent the expansion engine
                    // from treating escaped percent signs as variable boundaries.
                    string sanitizedValue = envVar.Value?.Replace("%%", PercentEscapeToken);
                    result[envVar.Name] = sanitizedValue;
                    customSnapshot[envVar.Name] = sanitizedValue;
                }
            }

            // Direct-cycle diagnosis happens here, once per custom variable, because the token scan
            // inside ExpandWithDictionary is re-entered once per variable per pass and would repeat
            // the identical warning for every one of them.
            foreach (var key in customSnapshot.Keys)
            {
                string definition = customSnapshot[key];
                if (definition == null) continue;

                if (definition.IndexOf("%" + key + "%", StringComparison.OrdinalIgnoreCase) >= 0
                    && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                {
                    Logger.Warn($"Direct cycle detected for variable '{key}'; leaving literal placeholder.");
                }
            }

            // 3. Recursive Expansion (Multi-pass Fixed-Point Resolution)
            bool changed;
            int pass = 0;

            do
            {
                changed = false;

                // Create an isolated pass snapshot that strictly contains custom variable targets.
                // This ensures that ExpandWithDictionary won't evaluate system keys mid-pass.
                var passSnapshot = customSnapshot.ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);

                foreach (var key in customSnapshot.Keys.ToList())
                {
                    string original = result[key];
                    if (string.IsNullOrEmpty(original)) continue;

                    // Pass protectInjectedValues: true so literal '%' evaluated from custom variables
                    // is masked as PercentEscapeToken, blocking it from re-expansion on Pass 2.
                    string expanded = ExpandWithDictionary(original, passSnapshot, systemEnv, key, protectInjectedValues: true);

                    // Exponential growth guard
                    if (!string.IsNullOrEmpty(expanded) && expanded.Length > AppConfig.MaxEnvVarExpandedLength)
                    {
                        Logger.Warn($"Expansion of '{key}' exceeded {AppConfig.MaxEnvVarExpandedLength} characters. Truncating to prevent memory exhaustion.");

                        // Pass to the robust boundary trimmer to ensure no escape tokens are fragmented
                        expanded = TrimToSafeBoundary(expanded, AppConfig.MaxEnvVarExpandedLength);
                    }

                    if (!string.Equals(original, expanded, StringComparison.Ordinal))
                    {
                        result[key] = expanded;
                        customSnapshot[key] = expanded; // Keep isolation dictionary in sync
                        changed = true;
                    }
                }

                pass++;
            }
            while (changed && pass < AppConfig.MaxEnvVarExpansionPasses);

            // 4. Final layer: Apply System-level expansion for any remaining unmapped system placeholders
            foreach (var key in customSnapshot.Keys)
            {
                if (string.IsNullOrEmpty(result[key])) continue;

                // Safely expand remaining real system placeholders (e.g. %ProgramData%) without touching
                // protected tokens. We use protectInjectedValues: true to shelter any nested percentage content.
                string systemExpanded = ExpandWithDictionary(result[key], systemEnv, null, null, protectInjectedValues: true);
                result[key] = Environment.ExpandEnvironmentVariables(systemExpanded);
            }

            return result;
        }

        /// <summary>
        /// Collapses every <see cref="PercentEscapeToken"/> in the values of <paramref name="values"/> into a literal '%'.
        /// </summary>
        /// <param name="values">
        /// A dictionary returned by <see cref="ExpandEnvironmentVariablesEncoded(List{EnvironmentVariable}, bool)"/>. It is updated in place.
        /// </param>
        /// <returns>The same <paramref name="values"/> instance, with every escape decoded.</returns>
        internal static Dictionary<string, string> DecodePercentEscapes(Dictionary<string, string> values)
        {
            // 5. Decode escaped percentages: Collapse the protective token into a literal '%'
            foreach (var key in values.Keys.Where(k => !string.IsNullOrEmpty(values[k])).ToList())
            {
                values[key] = values[key].Replace(PercentEscapeToken, "%");
            }

            return values;
        }

        /// <summary>
        /// Expands environment variables in the given input string using both system and custom variables.
        /// Supports escaping '%' via '%%'.
        /// </summary>
        /// <param name="input">The string containing environment variable references (e.g. "%ProgramFiles%\\MyApp").</param>
        /// <param name="expandedEnv">
        /// A dictionary of environment variables previously built by <see cref="ExpandEnvironmentVariables(List{EnvironmentVariable}, bool)"/>.
        /// </param>
        /// <returns>
        /// The input string with all environment variable references expanded, and escaped '%%' collapsed to '%'.
        /// </returns>
        public static string ExpandEnvironmentVariables(string input, IDictionary<string, string> expandedEnv)
        {
            return DecodePercentEscapes(ExpandEnvironmentVariablesEncoded(input, expandedEnv));
        }

        /// <summary>
        /// Performs the same expansion as <see cref="ExpandEnvironmentVariables(string, IDictionary{string, string})"/>,
        /// but leaves every '%%' escape encoded as <see cref="PercentEscapeToken"/> instead of collapsing it to '%'.
        /// </summary>
        /// <remarks>
        /// <see cref="PercentEscapeToken"/> contains no '%', so a caller can audit the result for unexpanded
        /// placeholders without mistaking an escaped percent for one, then pass it to
        /// <see cref="DecodePercentEscapes(string)"/> to obtain the public result.
        /// </remarks>
        /// <param name="input">The string containing environment variable references (e.g. "%ProgramFiles%\\MyApp").</param>
        /// <param name="expandedEnv">
        /// A dictionary of environment variables previously built by <see cref="ExpandEnvironmentVariables(List{EnvironmentVariable}, bool)"/>.
        /// </param>
        /// <returns>
        /// The input string with all environment variable references expanded, and '%%' escapes still encoded
        /// as <see cref="PercentEscapeToken"/>.
        /// </returns>
        internal static string ExpandEnvironmentVariablesEncoded(string input, IDictionary<string, string> expandedEnv)
        {
            if (string.IsNullOrEmpty(input)) return input;

            // Encode '%%' to protect it during dictionary and OS expansion
            string encodedInput = input.Replace("%%", PercentEscapeToken);

            // Since 'expandedEnv' is already resolved to a fixed point by the dictionary builder,
            // only one pass is needed here. We pass 'protectInjectedValues: true' so that any literal
            // '%' characters injected from the dictionary aren't accidentally re-expanded by the OS.
            string result = ExpandWithDictionary(encodedInput, expandedEnv, null, null, protectInjectedValues: true);
            // The service inherits the Service Control Manager's environment, built at boot; the expansion first brings
            // the process up to date with the System variables in the registry (#7393)
            return SystemEnvironmentHelper.ExpandSystemEnvironmentVariables(result);
        }

        /// <summary>
        /// Collapses every <see cref="PercentEscapeToken"/> in <paramref name="value"/> into a literal '%'.
        /// </summary>
        /// <param name="value">A string returned by <see cref="ExpandEnvironmentVariablesEncoded(string, IDictionary{string, string})"/>.</param>
        /// <returns><paramref name="value"/> unchanged when it is <c>null</c> or empty; otherwise the decoded string.</returns>
        internal static string DecodePercentEscapes(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;

            // Decode '%%' protection token back to a single literal '%'
            return value.Replace(PercentEscapeToken, "%");
        }

        /// <summary>
        /// Protects literal percent characters in substituted values by converting them to <see cref="PercentEscapeToken"/>,
        /// while selectively preserving valid system environment variable placeholders (such as <c>%ProgramData%</c>) so they can be expanded downstream.
        /// </summary>
        /// <param name="value">The string value being substituted during environment variable expansion.</param>
        /// <param name="systemEnv">A dictionary of active system environment variables used to verify whether a percentage token represents a recognized OS variable.</param>
        /// <returns>
        /// The input string with non-system percent signs and unrecognized variable placeholders masked, and valid system placeholders preserved intact.
        /// </returns>
        private static string ProtectNonSystemPercents(string value, IDictionary<string, string> systemEnv)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('%') < 0) return value;

            // Matches %varName% where varName contains no percent sign, carriage return or line feed, or falls back to bare '%'
            return Regex.Replace(value, @"%([^%\r\n]+)%|%", m =>
            {
                if (m.Value == "%") return PercentEscapeToken;

                string varName = m.Groups[1].Value;
                if (systemEnv != null && systemEnv.ContainsKey(varName))
                {
                    return m.Value; // Preserve valid system placeholder like %ProgramData%
                }

                return PercentEscapeToken + varName + PercentEscapeToken;
            },
            RegexOptions.None,
            AppConfig.InputRegexTimeout);
        }

        /// <summary>
        /// Expands environment variables in a string using the provided dictionary of variables.
        /// Only the names in <paramref name="variables"/> are substituted. Windows built-in expansion of
        /// the remaining system-defined placeholders such as %SystemRoot% is applied afterwards by the callers.
        /// </summary>
        /// <param name="value">The string to expand.</param>
        /// <param name="variables">The dictionary of environment variables to use during expansion.</param>
        /// <param name="systemEnv">A dictionary of active system environment variables used to verify whether a percentage token represents a recognized OS variable.</param>
        /// <param name="currentKey">The specific variable key currently being expanded, if any.</param>
        /// <param name="protectInjectedValues">If true, encodes '%' in the substituted values to prevent later OS expansion.</param>
        /// <returns>The expanded string.</returns>
        internal static string ExpandWithDictionary(
            string value,
            IDictionary<string, string> variables,
            IDictionary<string, string> systemEnv = null,
            string currentKey = null,
            bool protectInjectedValues = false)
        {
            if (string.IsNullOrEmpty(value))
                return value;

            string expanded = value;

            foreach (var kvp in variables)
            {
                if (string.IsNullOrEmpty(kvp.Key)) continue;
                if (kvp.Value == null) continue;   // null means "no override" - skip

                string token = "%" + kvp.Key + "%";
                string replacement = kvp.Value; // empty string is a valid replacement

                // SELF-REFERENCE GUARD:
                // If the replacement value contains the token itself (e.g., MY_PATH=%MY_PATH%;bin),
                // we must resolve it to prevent exponential string growth during multi-pass expansion.
                // We substitute the current process's OS-level value of that variable for the token,
                // mimicking standard Windows "PATH-append" semantics.
                if (replacement.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string inheritedValue = Environment.GetEnvironmentVariable(kvp.Key);

                    // If there is no inherited OS value to append to, leave the placeholder
                    // intact so the user understands why the append operation did not occur.
                    // The warning for this case is emitted once per variable by
                    // ExpandEnvironmentVariablesEncoded(List<EnvironmentVariable>, bool); this scan runs once per
                    // variable per pass, so warning here would repeat the same line.
                    if (string.IsNullOrEmpty(inheritedValue))
                    {
                        continue;
                    }

                    // If we are currently expanding the self-referential variable's OWN definition,
                    // we substitute only the inherited OS value to avoid double-appending the suffix.
                    // If we are expanding a DIFFERENT variable or a raw string, we substitute the
                    // fully resolved replacement. Note: MatchEvaluator prevents parser issues with '$' signs.
                    if (string.Equals(currentKey, kvp.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        replacement = inheritedValue;
                    }
                    else
                    {
                        replacement = Regex.Replace(
                            replacement,
                            Regex.Escape(token),
                            m => inheritedValue,
                            RegexOptions.IgnoreCase,
                            AppConfig.InputRegexTimeout);
                    }
                }

                // If requested, protect literal '%' in the replacement value, while selectively preserving
                // genuine system placeholders (e.g. %ProgramData%) so they can expand in Step 4.
                string safeReplacement = protectInjectedValues
                    ? ProtectNonSystemPercents(replacement, systemEnv)
                    : replacement;

                int index = 0;
                while ((index = expanded.IndexOf(token, index, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    expanded = expanded.Substring(0, index) + safeReplacement + expanded.Substring(index + token.Length);
                    index += safeReplacement.Length; // move past the inserted value

                    // Inline length guard to prevent memory exhaustion
                    if (expanded.Length > AppConfig.MaxEnvVarExpandedLength)
                    {
                        Logger.Warn($"Inline expansion exceeded {AppConfig.MaxEnvVarExpandedLength} characters during token replacement. Truncating to prevent memory exhaustion.");
                        return TrimToSafeBoundary(expanded, AppConfig.MaxEnvVarExpandedLength);
                    }
                }
            }

            return expanded;
        }

        /// <summary>
        /// Truncates <paramref name="value"/> to <paramref name="maxLength"/> characters. If the cut would split a
        /// <see cref="PercentEscapeToken"/>, the cut is moved back to the start of that token so no partial token remains.
        /// </summary>
        /// <param name="value">The string to truncate.</param>
        /// <param name="maxLength">The maximum number of characters to keep.</param>
        /// <returns><paramref name="value"/> if it is already short enough; otherwise a prefix of at most
        /// <paramref name="maxLength"/> characters that does not end inside an escape token.</returns>
        private static string TrimToSafeBoundary(string value, int maxLength)
        {
            // Defensive: guards intentionally kept in case a future caller invokes this without
            // pre-checking length/emptiness. Both are unreachable from the current two call sites.
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.Length <= maxLength) return value;

            // We must check if the strict truncation boundary (maxLength) cuts directly through
            // a PercentEscapeToken. Since the token has a fixed length (PercentEscapeToken.Length),
            // we only need to inspect indices where a token could start and subsequently straddle the cut-line.
            int startBound = Math.Max(0, maxLength - PercentEscapeToken.Length + 1);

            for (int i = startBound; i < maxLength; i++)
            {
                // Ensure the remaining string is long enough to contain the full token for comparison
                if (value.Length - i >= PercentEscapeToken.Length)
                {
                    // If a complete token starts at index 'i' (before maxLength) but requires
                    // characters beyond 'maxLength' to finish, it straddles the boundary.
                    if (string.Compare(value, i, PercentEscapeToken, 0, PercentEscapeToken.Length, StringComparison.Ordinal) == 0)
                    {
                        Logger.Info($"Detected partial sentinel escape sequence split at boundary position {i}. Rolling back allocation window.");
                        return value.Substring(0, i);
                    }
                }
            }

            // If no token straddles the line, a standard hard truncation is perfectly safe.
            return value.Substring(0, maxLength);
        }
    }
}
