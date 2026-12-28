using Servy.Core.Config;
using System;
using System.Collections.Generic;

namespace Servy.CLI.UnitTests
{
    /// <summary>
    /// Unsets the SERVY_* variables the CLI reads option values from, so that a test does not inherit them from the
    /// test runner, and restores them when disposed. The variables belong to the whole process, so use it only in a
    /// test collection that does not run in parallel with other collections.
    /// </summary>
    internal sealed class SecureEnvVarScope : IDisposable
    {
        /// <summary>The SERVY_* variables the CLI reads option values from.</summary>
        private static readonly string[] Names =
        {
            AppConfig.PasswordEnvVarName,
            AppConfig.ProcessParametersEnvVarName,
            AppConfig.EnvironmentVariablesEnvVarName,
            AppConfig.FailureProgramParametersEnvVarName,
            AppConfig.PreLaunchParametersEnvVarName,
            AppConfig.PreLaunchEnvironmentVariablesEnvVarName,
            AppConfig.PostLaunchParametersEnvVarName,
            AppConfig.PreStopParametersEnvVarName,
            AppConfig.PostStopParametersEnvVarName,
            AppConfig.HeartbeatUrlEnvVarName,
        };

        /// <summary>The values the variables had when the scope was created.</summary>
        private readonly Dictionary<string, string> _saved = new Dictionary<string, string>();

        /// <summary>
        /// Saves the current value of each variable and unsets it.
        /// </summary>
        public SecureEnvVarScope()
        {
            foreach (var name in Names)
            {
                _saved[name] = Environment.GetEnvironmentVariable(name);
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        /// <summary>
        /// Gives each variable the value it had when the scope was created.
        /// </summary>
        public void Dispose()
        {
            foreach (var saved in _saved)
            {
                Environment.SetEnvironmentVariable(saved.Key, saved.Value);
            }
        }
    }
}
