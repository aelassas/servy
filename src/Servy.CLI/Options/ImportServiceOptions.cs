using CommandLine;

namespace Servy.CLI.Options
{
    /// <summary>
    /// Defines command-line options for the <c>import</c> verb, enabling the ingestion
    /// of Windows service configurations from JSON or XML files into the Servy
    /// database and optional registration with the Windows Service Control Manager.
    /// </summary>
    /// <remarks>
    /// This command requires administrative privileges for every import, with or without
    /// <c>--install</c>: the elevation check runs before the configuration file is read.
    /// It ensures that imported configuration files are validated against
    /// path-security policies and schema constraints.
    /// </remarks>
    [Verb("import", HelpText = "Import a Windows service configuration into the Servy database and optionally install the service.")]
    public class ImportServiceOptions : GlobalOptionsBase
    {
        /// <summary>
        /// Gets or sets the configuration file type.
        /// Possible values: xml, json.
        /// </summary>
        [Option('c', "config", Required = true, HelpText = "Configuration file type (xml or json).")]
        public string? ConfigFileType { get; set; }

        /// <summary>
        /// Gets or sets the path of the configuration file to import.
        /// </summary>
        [Option('p', "path", Required = true, HelpText = "Path of the configuration file to import.")]
        public string? Path { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to install the service after import.
        /// If the service is already installed, restarting it is required for changes to take effect.
        /// </summary>
        [Option('i', "install",
            Required = false,
            HelpText = "Install the service after import. If the service is already installed, restarting it is required for changes to take effect.")]
        public bool InstallService { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to import the configuration even when its executables or startup
        /// directories do not exist on this machine. Defaults to <c>false</c>: every configured path must exist.
        /// </summary>
        /// <remarks>
        /// When set, the configured path strings are saved as they are and a warning lists the ones that do not exist.
        /// A required path that is empty, and a path that is not absolute, are still rejected. Only starting the service
        /// checks the paths: with <c>--install</c> the service is installed, but it does not start until the files exist.
        /// </remarks>
        [Option("skipPathValidation",
            Required = false,
            HelpText = "Import the configuration even if its executables or startup directories do not exist on this machine, for example before the binaries are deployed on a new server. The paths are saved as they are and a warning lists the ones that do not exist. The service can be installed, but it does not start until they exist. Default is false.")]
        public bool SkipPathValidation { get; set; }
    }
}
