#Requires -Version 2.0

<#
.SYNOPSIS
    Servy PowerShell module to manage Windows services using the Servy CLI.

.DESCRIPTION
    PowerShell module to manage Windows services using the Servy CLI.
    See the module manifest (Servy.psd1) for full description.

.NOTES
    Author      : Akram El Assas
    Module Name : Servy
    Requires    : PowerShell 2.0 or later
    Repository  : https://github.com/aelassas/servy

.EXAMPLE
    See servy-module-examples.ps1 for complete usage examples.
#>

# ----------------------------------------------------------------
# Execution Settings
# ----------------------------------------------------------------
# Maximum time (in seconds) to wait for a CLI command to complete.
# This prevents the script from hanging indefinitely if the CLI blocks
# on I/O or network calls. Default is 10 minutes.
$script:ServyTimeoutSeconds = 600

# Retained for backward compatibility with previous versions (9.8 and below).
$script:ServyMaxBufferChars = 1048576

# Maximum length of sensitive values (e.g., parameters, environment variables). Values longer than this will trigger validation errors.
$script:ServySensitiveValueMaxLength = 28000

# Shared validation pattern for KEY=VALUE;KEY=VALUE environment-variable strings
# Uses Atomic Groups (?>...) to prevent Catastrophic Backtracking (ReDoS) on overlapping escape branches.
$script:EnvVarValidationPattern = '^\s*[^=;]+=(?>(?:\\=|\\;|\\"|\\\\|[^;])*)(;\s*[^=;]+=(?>(?:\\=|\\;|\\"|\\\\|[^;])*))*;?\s*$'

function Test-ServyLiteralPath {
    <#
        .SYNOPSIS
            Determines whether all elements of a path exist literally, avoiding wildcard expansion.

        .DESCRIPTION
            Evaluates literal file or directory paths without interpreting wildcard characters (such as '[' or ']').
            In PowerShell 3.0 and newer, it invokes 'Test-Path -LiteralPath'. In PowerShell 2.0, it falls back
            to native .NET framework methods ([System.IO.File]::Exists and [System.IO.Directory]::Exists) to safely
            test paths containing special characters.

        .PARAMETER Path
            Specifies the literal path to be tested.

        .PARAMETER PathType
            Specifies the type of the final path element. Valid values are 'Container' (directory) and 'Leaf' (file).
            If omitted, checks whether either a file or directory exists at the path.

        .OUTPUTS
            System.Boolean - Returns $true if the path exists; otherwise $false.

        .EXAMPLE
            Test-ServyLiteralPath -Path "C:\Logs[1]\app.log" -PathType Leaf
            # Returns $true if the file literally exists at 'C:\Logs[1]\app.log', ignoring the brackets as wildcards.
    #>
    param(
        [string]$Path,
        [string]$PathType
    )
    if ([string]::IsNullOrEmpty($Path)) { return $false }

    if ($PSVersionTable.PSVersion.Major -ge 3) {
        if ($PathType) {
            return Test-Path -LiteralPath $Path -PathType $PathType
        }
        return Test-Path -LiteralPath $Path
    }
    else {
        if ($PathType -eq 'Container') {
            return [System.IO.Directory]::Exists($Path)
        }
        elseif ($PathType -eq 'Leaf') {
            return [System.IO.File]::Exists($Path)
        }
        else {
            return [System.IO.File]::Exists($Path) -or [System.IO.Directory]::Exists($Path)
        }
    }
}

# Shared validation for output-path parameters: the parent directory must exist,
# or the path must be a bare filename (empty parent), per #2289.
$script:ParentDirectoryExists = {
    $parent = Split-Path $_ -Parent
    if ([string]::IsNullOrEmpty($parent)) { return $true }
    if (Test-ServyLiteralPath $parent -PathType Container) { return $true }
    throw "Parent directory does not exist: $parent"
}

# Specifies the name of the environment variables used to securely pass data from the CLI.
# Using environment variables prevents sensitive credentials and parameters from being exposed in plain text
# within command-line history, logs, or system process lists.
#
# SYNC WITH: src/Servy.Core/Config/AppConfig.cs
$script:ServyPasswordEnvVar = 'SERVY_PASSWORD'
$script:ServyProcessParametersEnvVar = 'SERVY_PROCESS_PARAMETERS'
$script:ServyEnvironmentVariablesEnvVar = 'SERVY_ENVIRONMENT_VARIABLES'
$script:ServyFailureProgramParametersEnvVar = 'SERVY_FAILURE_PROGRAM_PARAMETERS'
$script:ServyPreLaunchParametersEnvVar = 'SERVY_PRE_LAUNCH_PARAMETERS'
$script:ServyPreLaunchEnvironmentVariablesEnvVar = 'SERVY_PRE_LAUNCH_ENVIRONMENT_VARIABLES'
$script:ServyPostLaunchParametersEnvVar = 'SERVY_POST_LAUNCH_PARAMETERS'
$script:ServyPreStopParametersEnvVar = 'SERVY_PRE_STOP_PARAMETERS'
$script:ServyPostStopParametersEnvVar = 'SERVY_POST_STOP_PARAMETERS'
$script:ServyHeartbeatUrlEnvVar = 'SERVY_HEARTBEAT_URL'

$script:ServyPollIntervalMs = 50
$script:ServyDrainTimeoutMs = 5000

# ----------------------------------------------------------------
# Module Initialization
# ----------------------------------------------------------------

# Determine module folder
if ($PSVersionTable.PSVersion.Major -ge 3) {
    # PS3+ has automatic $PSScriptRoot
    $ModuleRoot = $PSScriptRoot
}
else {
    # PS2 does not have $PSScriptRoot
    $ModuleRoot = Split-Path -Parent $MyInvocation.MyCommand.Definition
}

# 1. Check local module folder
$script:ServyCliPath = Join-Path $ModuleRoot "servy-cli.exe"

# 2. Check 64-bit Program Files directory
# $env:ProgramW6432 explicitly points to 'C:\Program Files' on 64-bit Windows
# even if the current PowerShell session is 32-bit (x86).
$script:ServyProgramFilesPath = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
if (-not (Test-ServyLiteralPath $script:ServyCliPath)) {
    $script:ServyCliPath = Join-Path $script:ServyProgramFilesPath "Servy\servy-cli.exe"
}

# 3. Check system PATH
if (-not (Test-ServyLiteralPath $script:ServyCliPath)) {
    $pathSearch = Get-Command "servy-cli.exe" -CommandType Application -ErrorAction SilentlyContinue
    if ($pathSearch -and (Test-ServyLiteralPath $pathSearch.Definition)) {
        $script:ServyCliPath = $pathSearch.Definition
    }
}

$script:ServyCliFound = Test-ServyLiteralPath $script:ServyCliPath

# ----------------------------------------------------------------
# Private Helper Functions
# ----------------------------------------------------------------

function Add-Arg {
    <#
        .SYNOPSIS
            Adds a key-value argument or a standalone flag to a list of command-line arguments.

        .DESCRIPTION
            This helper function appends a command-line argument in the form:
                key="value"
            to an existing array of strings if a value is provided and not empty.
            If the -Flag switch is used, it simply appends the key as a standalone argument:
                key

        .PARAMETER list
            The existing array of arguments to which the new argument will be added.

        .PARAMETER key
            The name of the argument or option (e.g., "--startupDir" or "--enableHealth").

        .PARAMETER value
            The value associated with the argument. Only added if not null or empty and -Flag is not specified,
            unless -AllowEmpty is used.

        .PARAMETER Flag
            Switch indicating that this argument is a standalone flag without a value.

        .PARAMETER AllowEmpty
            Switch indicating that a blank value is passed on as an explicit empty string (key ""), which clears the
            stored value. Without it, a blank value adds no argument.

        .OUTPUTS
            Returns the updated array of arguments including the new argument.

        .EXAMPLE
            $argsList = @()
            $argsList = Add-Arg $argsList "--startupDir" "C:\MyApp"
            $argsList = Add-Arg $argsList "--enableHealth" -Flag
            # Result: $argsList contains '--startupDir="C:\MyApp"' and '--enableHealth'
    #>
    [CmdletBinding()]
    param(
        [array] $list,  # Existing array of arguments
        [string] $key,  # Argument key
        [string] $value,# Argument value
        [switch] $Flag, # Indicates a flag without a value
        [switch] $AllowEmpty # Passes a blank value on as ""
    )

    $key = $key.Trim()

    if ($Flag) {
        $list += $key
        return $list # CRITICAL: Exit immediately to prevent fall-through
    }

    # Note: [string]::IsNullOrWhiteSpace is not available in .NET 3.5 (PS 2.0 default)
    elseif ($null -ne $value -and $value.Trim() -ne "") {
        # Fast path: no escaping needed if no special characters
        if ($value.IndexOf('"') -lt 0 -and $value.IndexOf('\') -lt 0) {
            $list += "$($key)=`"$value`""
            return $list
        }

        # Escape backslashes before quotes (must be done BEFORE escaping quotes)
        $escapedValue = $value -replace '(\\+)"', '$1$1\"'
        # Then escape any remaining standalone quotes
        $escapedValue = $escapedValue -replace '(?<!\\)"', '\"'
        # Double trailing backslashes
        $escapedValue = $escapedValue -replace '(\\+)$', '$1$1'

        $list += "$($key)=`"$escapedValue`""
    }

    # The CLI parser rejects key="" but reads key "" as an empty string
    elseif ($AllowEmpty) {
        $list += "$($key) `"`""
    }

    return $list
}

function Resolve-SecureParameter {
    <#
        .SYNOPSIS
            Resolves a sensitive plain-text parameter by checking explicit CLI inputs first,
            then falling back to the system environment variables.

        .DESCRIPTION
            This function safely extracts sensitive configuration parameters (like connection strings
            or pre-launch variables) by prioritizing explicit user input via $PSBoundParameters.
            If the parameter was omitted from the command line, it gracefully falls back to checking
            the active process environment dictionary to ensure existing variables aren't ignored.
    #>
    param(
        [hashtable] $TargetEnv,
        [string] $ParamName,
        [string] $EnvVarName,
        [System.Collections.IDictionary] $BoundParams
    )

    if ($BoundParams.ContainsKey($ParamName)) {
        $TargetEnv[$EnvVarName] = $BoundParams[$ParamName]
    } else {
        $envValue = [System.Environment]::GetEnvironmentVariable($EnvVarName, 'Process')
        if (-not [string]::IsNullOrEmpty($envValue)) {
            $TargetEnv[$EnvVarName] = $envValue
        }
    }
}

function Get-ServyOptionArgs {
    <#
        .SYNOPSIS
            Builds the servy-cli arguments of the value parameters Install-ServyService and Update-ServyService share.

        .DESCRIPTION
            Adds one argument for each value parameter that was given. Switches and sensitive parameters are not
            included: the calling function handles its switches, and sensitive values are passed in environment
            variables (see Get-ServySecureEnvironment).

        .PARAMETER BoundParams
            The $PSBoundParameters of the calling function.

        .PARAMETER AllowEmpty
            Passes a parameter that was given as an empty string on as "", so that it clears the stored value.

        .OUTPUTS
            The arguments, one string each.
    #>
    param(
        [System.Collections.IDictionary] $BoundParams,
        [switch] $AllowEmpty
    )

    $argsList = @()

    # Explicit Parameter Mapping: CLI Flag => PowerShell Parameter Name
    # NOTE: Non-password sensitive parameters have been removed from the mapping and are
    # handled exclusively via environment variables to ensure memory safety and avoid CLI argument leaks.
    $paramMapping = @{
        "--name"                       = "Name"
        "--displayName"                = "DisplayName"
        "--path"                       = "Path"
        "--description"                = "Description"
        "--startupDir"                 = "StartupDir"
        "--startupType"                = "StartupType"
        "--preservedStartupType"       = "PreservedStartupType"
        "--priority"                   = "Priority"
        "--cpuAffinity"                = "CpuAffinity"
        "--stdout"                     = "Stdout"
        "--stderr"                     = "Stderr"
        "--startTimeout"               = "StartTimeout"
        "--stopTimeout"                = "StopTimeout"
        "--rotationSize"               = "RotationSize"
        "--dateRotationType"           = "DateRotationType"
        "--maxRotations"               = "MaxRotations"
        "--heartbeatInterval"          = "HeartbeatInterval"
        "--maxFailedChecks"            = "MaxFailedChecks"
        "--recoveryAction"             = "RecoveryAction"
        "--maxRestartAttempts"         = "MaxRestartAttempts"
        "--heartbeatUrlTimeoutSeconds" = "HeartbeatUrlTimeoutSeconds"
        "--failureProgramPath"         = "FailureProgramPath"
        "--failureProgramStartupDir"   = "FailureProgramStartupDir"
        "--deps"                       = "Deps"
        "--user"                       = "User"
        "--preLaunchPath"              = "PreLaunchPath"
        "--preLaunchStartupDir"        = "PreLaunchStartupDir"
        "--preLaunchStdout"            = "PreLaunchStdout"
        "--preLaunchStderr"            = "PreLaunchStderr"
        "--preLaunchTimeout"           = "PreLaunchTimeout"
        "--preLaunchRetryAttempts"     = "PreLaunchRetryAttempts"
        "--postLaunchPath"             = "PostLaunchPath"
        "--postLaunchStartupDir"       = "PostLaunchStartupDir"
        "--preStopPath"                = "PreStopPath"
        "--preStopStartupDir"          = "PreStopStartupDir"
        "--preStopTimeout"             = "PreStopTimeout"
        "--postStopPath"               = "PostStopPath"
        "--postStopStartupDir"         = "PostStopStartupDir"
    }

    # Iterate through mapping to build arguments
    foreach ($entry in $paramMapping.GetEnumerator()) {
        $cliFlag   = $entry.Key
        $paramName = $entry.Value

        # Use $BoundParams to ensure we only pass what the user explicitly provided
        if ($BoundParams.ContainsKey($paramName)) {
            $val = $BoundParams[$paramName]

            $argsList = Add-Arg $argsList $cliFlag $val -AllowEmpty:$AllowEmpty
        }
    }

    return $argsList
}

function Get-ServySecureEnvironment {
    <#
        .SYNOPSIS
            Collects the sensitive parameters of Install-ServyService and Update-ServyService as environment variables.

        .PARAMETER BoundParams
            The $PSBoundParameters of the calling function.

        .OUTPUTS
            System.Collections.Hashtable - The environment variables to set for servy-cli.
    #>
    param(
        [System.Collections.IDictionary] $BoundParams
    )

    $secureEnv = @{}

    # Safely inject the plain text string sensitive parameters into the environment array using the shared helper.
    # This guarantees that explicit parameters are used if provided, but if omitted, pre-existing environment
    # variables are not ignored.
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'Params' -EnvVarName $script:ServyProcessParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'EnvVars' -EnvVarName $script:ServyEnvironmentVariablesEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'FailureProgramParams' -EnvVarName $script:ServyFailureProgramParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'PreLaunchParams' -EnvVarName $script:ServyPreLaunchParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'PreLaunchEnv' -EnvVarName $script:ServyPreLaunchEnvironmentVariablesEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'PostLaunchParams' -EnvVarName $script:ServyPostLaunchParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'PreStopParams' -EnvVarName $script:ServyPreStopParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'PostStopParams' -EnvVarName $script:ServyPostStopParametersEnvVar -BoundParams $BoundParams
    Resolve-SecureParameter -TargetEnv $secureEnv -ParamName 'HeartbeatUrl' -EnvVarName $script:ServyHeartbeatUrlEnvVar -BoundParams $BoundParams

    # Passwords require specific unmanaged memory extraction directly from the SecureString struct.
    # If a CLI parameter wasn't provided, it cleanly falls back to extracting the active environment variable.
    $plainPassword = $null
    if ($BoundParams.ContainsKey('Password') -and $null -ne $BoundParams['Password']) {
        $password = $BoundParams['Password']

        # SecureString -> Unmanaged BSTR
        $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
        try {
            # Unmanaged BSTR -> Managed String
            $plainPassword = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)

            if ($null -ne $plainPassword -and $plainPassword.Length -gt 0) {
                $secureEnv[$script:ServyPasswordEnvVar] = $plainPassword
            }
            # If marshalling resulted in an empty string but the SecureString had data,
            # we treat this as a critical failure.
            elseif ($password.Length -gt 0) {
                throw "Password parameter was provided but marshalling produced an empty value; refusing to call CLI without the credential."
            }
        }
        finally {
            # CRITICAL: Ensure memory is freed even if the throw occurs
            [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
        }
    }
    else {
        # Fallback: manually grab the session's env var
        $envValue = [System.Environment]::GetEnvironmentVariable($script:ServyPasswordEnvVar, 'Process')
        if (-not [string]::IsNullOrEmpty($envValue)) {
            $secureEnv[$script:ServyPasswordEnvVar] = $envValue
        }
    }

    return $secureEnv
}

function Format-SecureLogMessage {
    <#
        .SYNOPSIS
            Masks sensitive command-line arguments in log text.

        .DESCRIPTION
            This function parses raw stderr or stdout strings from the Servy CLI and scrubs
            the values of known sensitive parameters. This prevents credentials, connection
            strings, and environment variables from leaking into the persistent PowerShell
            session $Error variable or local log files.

        .PARAMETER Text
            The raw string output (stdout, stderr, or exception message) to be scrubbed.

        .EXAMPLE
            $rawLog = 'Error 1: --password="MySecret" --user admin --preLaunchEnv "API_KEY=12345"'
            $safeLog = Format-SecureLogMessage -Text $rawLog
            # Returns: 'Error 1: --password="***" --user admin --preLaunchEnv "***"'
    #>
    param(
        [string]$Text
    )

    if ($null -eq $Text -or $Text.Trim() -eq "") {
        return $Text
    }

    # Define all CLI parameters that may contain sensitive data or injected variables
    # WARNING: This list must be kept in sync with the CLI sensitive options.
    # Any CLI option whose LongName ends in 'params', 'env' or 'envvars', or contains
    # 'password', MUST be decorated with the [Sensitive] attribute in Options/*.cs and
    # listed here. 'heartbeatUrl' matches none of those patterns but is a capability URL,
    # so it is marked [Sensitive] and listed here as well.
    # Both halves are enforced by tests: the attribute by
    # Servy.CLI.UnitTests SensitiveOptionsTests.SensitiveProperties_MustHaveSensitiveAttribute,
    # and this array by Servy.CLI.IntegrationTests
    # SensitiveOptionsTests.SensitiveOptions_MustBeListedInServyPsm1.
    $sensitiveFields = @(
        "params",
        "failureProgramParams",
        "password",
        "envVars",
        "preLaunchParams",
        "preLaunchEnv",
        "postLaunchParams",
        "preStopParams",
        "postStopParams",
        "heartbeatUrl"
    )

    # Construct the regex pattern dynamically
    # The alternation is built from $sensitiveFields only; three patterns share the same $1 prefix group:
    # (?i)                           : Case-insensitive evaluation
    # (--(?:password|envVars|...)[=\s]+) : Group $1 -> Matches the sensitive flag (e.g., --password= or --preLaunchEnv )
    $fieldsRegex = $sensitiveFields -join '|'

    # ROBUSTNESS: PowerShell 2.0 cannot implicitly cast a ScriptBlock to a MatchEvaluator.
    # To guarantee backwards compatibility across legacy server environments, the scrubbing
    # process is split into three discrete string-replacement passes.

    # 1. Double-quoted values (safely matching escaped internal quotes: \")
    $patternDouble = '(?i)(--(?:' + $fieldsRegex + ')[=\s]+)"(?:[^"\\]|\\.)*"'
    $Text = [regex]::Replace($Text, $patternDouble, '$1"***"')

    # 2. Single-quoted values
    $patternSingle = '(?i)(--(?:' + $fieldsRegex + ')[=\s]+)''[^'']*'''
    $Text = [regex]::Replace($Text, $patternSingle, '$1''***''')

    # 3. Unquoted positional values (using negative lookahead to prevent matching quote boundaries).
    # Consume multi-word segments until the next '--' parameter switch block or EOL.
    $patternUnquoted = '(?i)(--(?:' + $fieldsRegex + ')[=\s]+)(?![''"])(?:(?!\s+--|$).)+'
    $Text = [regex]::Replace($Text, $patternUnquoted, '$1"***"')

    return $Text
}

function Invoke-ServyCli {
    <#
        .SYNOPSIS
            Internal helper to execute the Servy CLI.

        .DESCRIPTION
            Builds and executes a Servy CLI command with the provided arguments.
            This function centralizes CLI invocation logic, including command
            construction, quiet mode handling, and error propagation.

            It ensures the Servy CLI path is validated before execution and throws
            a terminating error with contextual information if the command fails.

        .PARAMETER Command
            The Servy CLI command to execute (for example: install, uninstall, start).

        .PARAMETER Arguments
            An array of additional command-line arguments to pass to the Servy CLI.

        .PARAMETER Quiet
            When specified, adds the --quiet flag to suppress interactive output.

        .PARAMETER ErrorContext
            A contextual error message describing the operation being performed.
            This message is included in any thrown exception.

        .PARAMETER EnvironmentVariables
            Accept secure environment variables.

        .NOTES
            This function is intended for internal use within the Servy PowerShell
            module and is not exported.

            Compatible with PowerShell 2.0 and later across Windows 7 SP1 / Windows Server 2008 R2 and newer.

         .EXAMPLE
            Invoke-ServyCli -Command "start" -Arguments @("--name=MyService") -ErrorContext "Failed to start service"
    #>
    [CmdletBinding()]
    param(
        [string] $Command,
        [array]  $Arguments,
        [switch] $Quiet,
        [string] $ErrorContext,
        [hashtable] $EnvironmentVariables
    )

    # Validate command (single token)
    if ($Command -match '\s') {
        throw "Command must be a single word without spaces: '$Command'"
    }

    if ($script:ServyTimeoutSeconds -lt 1) {
        throw "ServyTimeoutSeconds must be >= 1 (current: $($script:ServyTimeoutSeconds))"
    }

    # Build argument list
    $finalArgs = @()
    if ($Command) { $finalArgs += $Command }
    if ($Arguments) { $finalArgs += $Arguments }
    if ($Quiet) { $finalArgs += "--quiet" }

    # Convert array to space-separated string to bypass PS argument mangling
    $argString = $finalArgs -join ' '

    # VALIDATE ARGUMENT LENGTH
    # Windows limit is 32,767 characters. We check against 32,000 to be safe
    # and account for the executable path length.
    if ($argString.Length -gt 32000) {
        throw "$($ErrorContext): Command-line arguments exceed Windows maximum length ($($argString.Length) characters). " +
        "To resolve this, shorten the path, directory and description arguments (-Path, -StartupDir, -Stdout, -Stderr, " +
        "-Description, -Deps and the pre/post-launch and pre/post-stop path parameters), or use the 'import' command " +
        "with a configuration file instead. Note that -Params, -EnvVars, -PreLaunchEnv and the other sensitive values " +
        "are passed via environment variables and do not count toward this limit."
    }

    $process = $null

    try {
        if (-not (Test-ServyLiteralPath $script:ServyCliPath)) {
            if ($script:ServyCliFound) {
                throw "Servy CLI was located at module load time but is no longer present at '$($script:ServyCliPath)'. The file may have been moved or deleted; re-import the module to re-probe."
            } else {
                throw "Servy CLI was not found at any of the probed locations (local module folder, Program Files, system PATH). Install Servy or add servy-cli.exe to PATH, then re-import the module."
            }
        }

        # Using .NET Process class is the most robust way in PS 2.0 to pass
        # complex raw argument strings WHILE retaining pipeline output capture.
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $script:ServyCliPath
        $psi.Arguments = $argString
        $psi.UseShellExecute = $false
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.CreateNoWindow = $true

        $encoding = [System.Text.Encoding]::UTF8
        if ($psi.PSObject.Properties.Match('StandardOutputEncoding').Count -gt 0) {
            $psi.StandardOutputEncoding = $encoding
            $psi.StandardErrorEncoding  = $encoding
        }

        # SECURITY: Inject environment variables securely directly into the child process block
        if ($EnvironmentVariables) {
            foreach ($key in $EnvironmentVariables.Keys) {
                $psi.EnvironmentVariables[$key] = [string]$EnvironmentVariables[$key]
            }
        }

        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $psi

        $stdoutLines = New-Object System.Collections.ArrayList
        $stderrLines = New-Object System.Collections.ArrayList

        try {
            $started = $process.Start()
        }
        catch [System.ComponentModel.Win32Exception] {
            throw "Failed to start Servy CLI: $($_.Exception.Message) (Win32 error $($_.Exception.NativeErrorCode)). Path: '$($script:ServyCliPath)'"
        }

        if (-not $started) {
            throw "Failed to start Servy CLI process '$($script:ServyCliPath)'. " +
            "Verify the file exists, is not locked, and the current user has execute permissions."
        }

        # Non-blocking, concurrent stream reading via BaseStream.BeginRead (.NET 2.0 / PS 2.0 compatible)
        # Avoids thread-block script delegates and prevents deadlocks on silent or stderr-heavy execution.
        $outStream = $process.StandardOutput.BaseStream
        $errStream = $process.StandardError.BaseStream

        $outBuf = New-Object byte[] 4096
        $errBuf = New-Object byte[] 4096
        $outCharBuf = New-Object char[] 4096
        $errCharBuf = New-Object char[] 4096

        # Stateful decoders maintain UTF-8 state across chunk boundaries
        $outDecoder = $encoding.GetDecoder()
        $errDecoder = $encoding.GetDecoder()

        $outSb = New-Object System.Text.StringBuilder
        $errSb = New-Object System.Text.StringBuilder

        $outAr = $outStream.BeginRead($outBuf, 0, $outBuf.Length, $null, $null)
        $errAr = $errStream.BeginRead($errBuf, 0, $errBuf.Length, $null, $null)

        $outEof = $false
        $errEof = $false
        $timedOut = $false

        $timeoutStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        $timeoutMilliseconds = $script:ServyTimeoutSeconds * 1000

        while (-not ($outEof -and $errEof)) {
            $activity = $false

            # Poll stdout stream
            if (-not $outEof -and $outAr.IsCompleted) {
                $read = $outStream.EndRead($outAr)
                if ($read -gt 0) {
                    $chars = $outDecoder.GetChars($outBuf, 0, $read, $outCharBuf, 0)
                    [void]$outSb.Append($outCharBuf, 0, $chars)
                    $activity = $true
                    $outAr = $outStream.BeginRead($outBuf, 0, $outBuf.Length, $null, $null)
                } else {
                    $outEof = $true
                }
            }

            # Poll stderr stream
            if (-not $errEof -and $errAr.IsCompleted) {
                $read = $errStream.EndRead($errAr)
                if ($read -gt 0) {
                    $chars = $errDecoder.GetChars($errBuf, 0, $read, $errCharBuf, 0)
                    [void]$errSb.Append($errCharBuf, 0, $chars)
                    $activity = $true
                    $errAr = $errStream.BeginRead($errBuf, 0, $errBuf.Length, $null, $null)
                } else {
                    $errEof = $true
                }
            }

            if ($timeoutStopwatch.ElapsedMilliseconds -ge $timeoutMilliseconds) {
                $timedOut = $true
                break
            }

            if (-not $activity -and -not ($outEof -and $errEof)) {
                Start-Sleep -Milliseconds $script:ServyPollIntervalMs
            }
        }

        # Synchronous wait for process termination or kill path execution
        while (-not $process.WaitForExit($script:ServyPollIntervalMs)) {
            if ($timeoutStopwatch.ElapsedMilliseconds -ge $timeoutMilliseconds) {
                $timedOut = $true
                break
            }
        }

        if (-not $process.HasExited) {
            $killed = $false
            try {
                $taskkillPath = Join-Path ([Environment]::GetFolderPath('System')) 'taskkill.exe'
                & $taskkillPath /T /F /PID $process.Id 2>&1 | Out-Null
                [void]$process.WaitForExit($script:ServyDrainTimeoutMs)
                $killed = $process.HasExited
            }
            catch {
                Write-Warning "Failed to kill process: $_"
            }

            if ($killed) {
                throw "Operation timed out after $($script:ServyTimeoutSeconds) seconds and was terminated."
            } else {
                throw "Operation timed out after $($script:ServyTimeoutSeconds) seconds. WARNING: Failed to terminate the process (PID: $($process.Id)) - it may still be running."
            }
        }

        # Full bounded final drain loop after process exit until EOF or drain timeout
        # WaitOne is capped to the budget REMAINING in the deadline (not the full window each time),
        # so a late-arriving chunk that re-arms the loop can't reset the wait back to the full timeout.
        $drainDeadline = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not $outEof -and $drainDeadline.ElapsedMilliseconds -lt $script:ServyDrainTimeoutMs) {
            $remaining = $script:ServyDrainTimeoutMs - $drainDeadline.ElapsedMilliseconds
            if ($remaining -gt 0 -and $outAr.AsyncWaitHandle.WaitOne([int]$remaining)) {
                $read = $outStream.EndRead($outAr)
                if ($read -gt 0) {
                    $chars = $outDecoder.GetChars($outBuf, 0, $read, $outCharBuf, 0)
                    [void]$outSb.Append($outCharBuf, 0, $chars)
                    $outAr = $outStream.BeginRead($outBuf, 0, $outBuf.Length, $null, $null)
                } else {
                    $outEof = $true
                }
            } else {
                break
            }
        }
        $chars = $outDecoder.GetChars($outBuf, 0, 0, $outCharBuf, 0, $true)
        if ($chars -gt 0) { [void]$outSb.Append($outCharBuf, 0, $chars) }

        $drainDeadline.Reset()
        $drainDeadline.Start()
        while (-not $errEof -and $drainDeadline.ElapsedMilliseconds -lt $script:ServyDrainTimeoutMs) {
            $remaining = $script:ServyDrainTimeoutMs - $drainDeadline.ElapsedMilliseconds
            if ($remaining -gt 0 -and $errAr.AsyncWaitHandle.WaitOne([int]$remaining)) {
                $read = $errStream.EndRead($errAr)
                if ($read -gt 0) {
                    $chars = $errDecoder.GetChars($errBuf, 0, $read, $errCharBuf, 0)
                    [void]$errSb.Append($errCharBuf, 0, $chars)
                    $errAr = $errStream.BeginRead($errBuf, 0, $errBuf.Length, $null, $null)
                } else {
                    $errEof = $true
                }
            } else {
                break
            }
        }
        $chars = $errDecoder.GetChars($errBuf, 0, 0, $errCharBuf, 0, $true)
        if ($chars -gt 0) { [void]$errSb.Append($errCharBuf, 0, $chars) }

        # Parse string buffers into discrete output lines
        if ($outSb.Length -gt 0) {
            # Trim trailing newlines before splitting to prevent an empty trailing element
            $cleanStdout = $outSb.ToString().TrimEnd("`r", "`n")
            if ($cleanStdout.Length -gt 0) {
                $parsedOutLines = $cleanStdout -split "\r?\n"
                foreach ($oLine in $parsedOutLines) {
                    [void]$stdoutLines.Add($oLine)
                }
            }
        }

        if ($errSb.Length -gt 0) {
            # Trim trailing newlines before splitting to prevent an empty trailing element
            $cleanStderr = $errSb.ToString().TrimEnd("`r", "`n")
            if ($cleanStderr.Length -gt 0) {
                $parsedErrLines = $cleanStderr -split "\r?\n"
                foreach ($eLine in $parsedErrLines) {
                    if ($eLine.Trim() -ne "") {
                        [void]$stderrLines.Add($eLine)
                    }
                }
            }
        }

        $exitCode = $process.ExitCode

        # Surface warning if execution loop exited due to timeout even if child exited during grace window
        if ($timedOut) {
            Write-Warning "Operation timed out after $($script:ServyTimeoutSeconds) seconds. Output may be truncated."
        }

        # Emit stdout lines sequentially in exact order
        if ($stdoutLines.Count -gt 0) {
            foreach ($line in $stdoutLines) {
                $scrubbedLine = Format-SecureLogMessage -Text $line
                Write-Output $scrubbedLine
            }
        }

        # Emit stderr lines as warnings
        if ($stderrLines.Count -gt 0) {
            $stderrText = $stderrLines -join [Environment]::NewLine
            $scrubbedStderr = Format-SecureLogMessage -Text $stderrText.TrimEnd()
            Write-Warning $scrubbedStderr
        }
    }
    catch {
        # $stdoutLines/$stderrLines are only populated on the success path (after the parse step below
        # the timeout throw), so fall back to the raw StringBuilder content for any exception raised
        # earlier (timeout, broken pipe EndRead, taskkill failure) - it's the only captured output there is.
        $partialOutput = ""
        $stdout = if ($null -ne $stdoutLines -and $stdoutLines.Count -gt 0) {
            $stdoutLines -join [Environment]::NewLine
        } elseif ($null -ne $outSb -and $outSb.Length -gt 0) {
            $outSb.ToString()
        } else { $null }
        if ($stdout) {
            $scrubbedStdout = Format-SecureLogMessage -Text $stdout.TrimEnd()
            $partialOutput += " Stdout: $scrubbedStdout"
        }
        $stderr = if ($null -ne $stderrLines -and $stderrLines.Count -gt 0) {
            $stderrLines -join [Environment]::NewLine
        } elseif ($null -ne $errSb -and $errSb.Length -gt 0) {
            $errSb.ToString()
        } else { $null }
        if ($stderr) {
            $scrubbedStderr = Format-SecureLogMessage -Text $stderr.TrimEnd()
            $partialOutput += " Stderr: $scrubbedStderr"
        }

        throw "$($ErrorContext): $($_.Exception.Message)`n$partialOutput".TrimEnd()
    }
    finally {
        if ($null -ne $process) {
            $process.Dispose()
        }
    }

    if ($exitCode -ne 0) {
        $stderrTextFinal = if ($null -ne $stderrLines -and $stderrLines.Count -gt 0) {
            $stderrLines -join [Environment]::NewLine
        } else { "" }
        $scrubbedStderrFinal = Format-SecureLogMessage -Text $stderrTextFinal
        $errorMessage = if ($null -ne $scrubbedStderrFinal -and $scrubbedStderrFinal.Trim() -ne "") { $scrubbedStderrFinal.TrimEnd() } else { "Unknown error" }

        throw "$($ErrorContext): Servy CLI exited with code $exitCode. Details: $errorMessage"
    }
}

function Assert-Administrator {
    <#
        .SYNOPSIS
            Verifies that the current PowerShell session is running with Administrator privileges.

        .DESCRIPTION
            Checks the security principal of the current Windows identity. If the user is not in
            the 'Administrator' role, the function throws a terminating error. This is used
            by Servy cmdlets that interact with the Service Control Manager (SCM).

        .EXAMPLE
            Assert-Administrator
            # Throws an error if not elevated; otherwise, allows the script to continue.

        .NOTES
            Requires the System.Security.Principal namespace.
    #>
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try {
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)

        if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw "This operation requires Administrator privileges. Run PowerShell as Administrator."
        }
    }
    finally {
        if ($identity -is [System.IDisposable]) {
            $identity.Dispose()
        }
    }
}

function Invoke-ServyServiceCommand {
    <#
        .SYNOPSIS
            Executes a specific service management command via the Servy CLI.

        .DESCRIPTION
            Wraps the Servy CLI to perform actions such as start, stop, or restart on a
            specified service. It handles argument construction and provides context
            for error reporting.

        .PARAMETER Command
            The service command to execute (e.g., 'start', 'stop', 'restart').

        .PARAMETER Name
            The unique name of the service to target.

        .PARAMETER Quiet
            If set, suppresses non-essential output from the CLI.

        .PARAMETER SkipElevationCheck
            If set, skips the Administrator elevation assertion. Useful for read-only commands like 'status'.

        .PARAMETER ErrorContext
            Overrides the default "Failed to $Command service '$Name'" error message. Use this when
            $Command doesn't read as a verb in that template (e.g. 'status').

        .EXAMPLE
            Invoke-ServyServiceCommand -Command "start" -Name "Wexflow" -Quiet
            Starts the 'Wexflow' service silently.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Command,

        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name,

        [switch] $Quiet,

        [switch] $SkipElevationCheck,

        [string] $ErrorContext
    )
    if (-not $SkipElevationCheck) {
        Assert-Administrator
    }

    if (-not $ErrorContext) {
        $ErrorContext = "Failed to $Command service '$Name'"
    }

    $argsList = @()
    $argsList = Add-Arg $argsList "--name" $Name

    Invoke-ServyCli -Command $Command -Quiet:$Quiet -Arguments $argsList -ErrorContext $ErrorContext
}

# ----------------------------------------------------------------
# Public Functions
# ----------------------------------------------------------------

function Set-ServyConfig {
    <#
        .SYNOPSIS
            Configures module-level execution settings for the Servy CLI.

        .DESCRIPTION
            Updates internal module variables such as the execution timeout.
            This is useful for tuning the module for resource-constrained
            environments or exceptionally long-running operations.

        .PARAMETER TimeoutSeconds
            Maximum time (in seconds) to wait for a CLI command to complete.
            Default: 600 (10 minutes).

        .PARAMETER MaxBufferChars
            No longer used. The output reader introduced in 9.9 reads both streams in 4096-byte chunks
            and applies no character cap to what it buffers. The parameter is accepted so that
            caller scripts written against 9.8 and below continue to run unchanged.

        .EXAMPLE
            Set-ServyConfig -TimeoutSeconds 1200
    #>
    [CmdletBinding()]
    param(
        [ValidateRange(1, 86400)]
        [int] $TimeoutSeconds,

        [ValidateRange(1024, 2147483647)]
        [int] $MaxBufferChars
    )

    # Update the script-scoped variables only if the parameters were explicitly provided.
    # This pattern allows a user to update one setting without accidentally resetting the other.
    if ($PSBoundParameters.ContainsKey('TimeoutSeconds')) {
        $script:ServyTimeoutSeconds = $TimeoutSeconds
    }

    if ($PSBoundParameters.ContainsKey('MaxBufferChars')) {
        $script:ServyMaxBufferChars = $MaxBufferChars
    }
}

function Set-ServyHardenedFileAcl {
    <#
    .SYNOPSIS
        Hardens ACL permissions on a target file or directory by breaking inheritance,
        transferring ownership to Builtin Administrators, and enforcing strict Admin-only access.

    .DESCRIPTION
        Transfers object ownership to Builtin Administrators ($adminSid) to revoke implicit WRITE_DAC/READ_CONTROL
        rights from prior owners. Breaks permission inheritance ($isProtected = $true, $preserveInheritance = $false),
        purges all existing ACEs, and grants Full Control exclusively to Builtin Administrators and Local SYSTEM
        using language-agnostic Well-Known SIDs. Uses native .NET APIs on PS 2.0 to safely handle literal/bracketed paths.

    .PARAMETER Path
        Mandatory literal filesystem path of the target file or directory.

    .PARAMETER IsDirectory
        Optional switch indicating if the path is a directory (controls container/object inheritance flags).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $false)]
        [switch]$IsDirectory
    )

    $adminSid  = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, $null)
    $systemSid = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::LocalSystemSid, $null)

    # 1. Retrieve ACL object safely across PS 2.0 and PS 3.0+
    if ($PSVersionTable.PSVersion.Major -ge 3) {
        $acl = Get-Acl -LiteralPath $Path
    }
    else {
        # PowerShell 2.0 fallback: Use native .NET Security objects to bypass Get-Acl wildcard expansion
        if ($IsDirectory.IsPresent) {
            $acl = [System.IO.Directory]::GetAccessControl($Path)
        }
        else {
            $acl = [System.IO.File]::GetAccessControl($Path)
        }
    }

    # 2. Explicitly set owner to Builtin Administrators group to neutralize pre-existing non-admin ownership (#6692)
    $acl.SetOwner($adminSid)

    # 3. Break inheritance and discard the inherited rules ($isProtected = $true, $preserveInheritance = $false);
    #    explicit rules are not touched here, step 4 removes them
    $acl.SetAccessRuleProtection($true, $false)

    # 4. Remove all existing explicit rules to ensure a clean, deterministic ACL canvas
    $explicitRules = $acl.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier])
    foreach ($rule in $explicitRules) {
        [void]$acl.RemoveAccessRule($rule)
    }

    # 5. Explicitly grant Full Control exclusively to Administrators and SYSTEM
    if ($IsDirectory.IsPresent) {
        $adminRule  = New-Object System.Security.AccessControl.FileSystemAccessRule($adminSid, "FullControl", "ContainerInherit,ObjectInherit", "None", "Allow")
        $systemRule = New-Object System.Security.AccessControl.FileSystemAccessRule($systemSid, "FullControl", "ContainerInherit,ObjectInherit", "None", "Allow")
    }
    else {
        $adminRule  = New-Object System.Security.AccessControl.FileSystemAccessRule($adminSid, "FullControl", "Allow")
        $systemRule = New-Object System.Security.AccessControl.FileSystemAccessRule($systemSid, "FullControl", "Allow")
    }

    $acl.SetAccessRule($adminRule)
    $acl.SetAccessRule($systemRule)

    # 6. Apply ACL back to the target file/directory
    if ($PSVersionTable.PSVersion.Major -ge 3) {
        Set-Acl -LiteralPath $Path -AclObject $acl
    }
    else {
        # PowerShell 2.0 fallback: Use native .NET SetAccessControl
        if ($IsDirectory.IsPresent) {
            [System.IO.Directory]::SetAccessControl($Path, $acl)
        }
        else {
            [System.IO.File]::SetAccessControl($Path, $acl)
        }
    }
}

function Get-ServyVersion {
    <#
        .SYNOPSIS
            Displays the version of the Servy CLI.

        .DESCRIPTION
            Wraps the Servy CLI `--version` command to show the current version
            of the Servy tool installed on the system.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .EXAMPLE
            Get-ServyVersion
            # Displays the current version of Servy CLI.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet
    )

    Invoke-ServyCli -Command "--version" -Quiet:$Quiet -ErrorContext "Failed to get Servy CLI version"
}

function Get-ServyHelp {
    <#
        .SYNOPSIS
            Displays help information for the Servy CLI.

        .DESCRIPTION
            Wraps the Servy CLI `help` command to show usage information
            and details about all available commands and options.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Command
            Specific command to show help for. Optional.

        .EXAMPLE
            Get-ServyHelp
            # Displays help for the Servy CLI.

        .EXAMPLE
            Get-ServyHelp -Command "install"
            # Displays help for the install command.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [ValidateSet("install", "uninstall", "start", "stop", "restart", "status", "show", "export", "import", "update")]
        [string] $Command
    )

    $argsList = @()
    if ($Command) {
        $argsList = Add-Arg $argsList "--help" -Flag
        Invoke-ServyCli -Command $Command -Arguments $argsList -Quiet:$Quiet -ErrorContext "Failed to display Servy CLI help"
    }
    else {
        Invoke-ServyCli -Command "--help" -Quiet:$Quiet -ErrorContext "Failed to display Servy CLI help"
    }

}

function Install-ServyService {
    <#
        .SYNOPSIS
            Installs a new Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `install` command to create a Windows service from any
            executable. This function allows configuring service name, description, process path,
            startup directory, parameters, startup type, process priority, logging, health monitoring,
            recovery actions, environment variables, dependencies, service account credentials,
            and optional pre-launch and post-launch executables.

            The Post-launch executable operates in a fire-and-forget mode, meaning it does not support
            the full range of configuration options such as stdout/stderr redirection or retry attempts
            that are available for the Pre-launch executable.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The unique name of the service to install. (Required)

        .PARAMETER DisplayName
            The display name of the service to install. Optional.
            The human-readable name shown in the Windows Services console (services.msc).
            If left empty, the service name will be used instead. The Display Name can be changed later.

        .PARAMETER Path
            Path to the executable process to run as the service. (Required)

        .PARAMETER Description
            Optional descriptive text about the service.

        .PARAMETER StartupDir
            The startup/working directory for the service process. Optional.

        .PARAMETER Params
            Additional parameters for the service process. Optional.

        .PARAMETER StartupType
            Startup type of the service. Options: Automatic, AutomaticDelayedStart, Manual, Disabled. Optional.

        .PARAMETER PreserveServiceState
            Switch to preserve the service state across system reboots. Optional.
            When enabled, starting or restarting the service through Servy sets its startup type to the one given by
            -PreservedStartupType, and stopping it through Servy sets it to Manual, so after a reboot the service runs
            only if it was running before. A new service is installed with the Manual startup type, and -StartupType is not used.
            Starts and stops from services.msc or sc.exe, crashes and OS shutdowns leave the startup type unchanged.

        .PARAMETER PreservedStartupType
            The automatic startup type applied when the service is started or restarted through Servy while
            -PreserveServiceState is enabled. Options: Automatic, AutomaticDelayedStart. Optional. Defaults to Automatic.

        .PARAMETER Priority
            Process priority. Options: Idle, BelowNormal, Normal, AboveNormal, High, RealTime. Optional.

        .PARAMETER CpuAffinity
            Logical CPUs the process may run on (e.g., '0-3,8' or '0xFF00'). Optional.

        .PARAMETER EnableConsoleUI
            Switch to enable the console user interface for the service. When enabled, stdout/stderr redirection is disabled.

        .PARAMETER Stdout
            File path for capturing standard output logs. Optional.

        .PARAMETER Stderr
            File path for capturing standard error logs. Optional.

        .PARAMETER StartTimeout
            Timeout in seconds to wait for the process to start successfully before considering the startup as failed.
            Must be >= 1 second. Optional.
            Defaults to 10 seconds.

        .PARAMETER StopTimeout
            Timeout in seconds to wait for the process to exit.
            Must be >= 1 second. Optional.
            Defaults to 5 seconds.

        .PARAMETER EnableRotation
            Deprecated. Switch to enable size-based log rotation.
            This switch is kept only for backward compatibility.
            Use -EnableSizeRotation instead.

        .PARAMETER EnableSizeRotation
            Switch to enable size-based log rotation. Optional.

        .PARAMETER RotationSize
            Maximum log file size in Megabytes (MB) before rotation. Must be >= 1 MB. Optional.

        .PARAMETER EnableDateRotation
            Enable date-based log rotation based on the date interval specified by -DateRotationType. Optional.
            When both size-based and date-based rotation are enabled, size rotation takes precedence.

        .PARAMETER DateRotationType
            Date rotation type. Options: Daily, Weekly, Monthly, None. Optional.
            None disables date-based rotation; use when only size rotation is desired.

        .PARAMETER MaxRotations
            Maximum rotated log files to keep. 0 for unlimited. Optional.

        .PARAMETER UseLocalTimeForRotation
            If this switch is present, log rotation will be calculated using the server's local time (e.g., rotating at local midnight).
            This is often preferred for manual log review and local troubleshooting.

            If this switch is omitted, the default behavior is to use Coordinated Universal Time (UTC).
            This ensures a consistent, 24-hour rotation cycle that is unaffected by Daylight Saving Time transitions.

        .PARAMETER EnableHealth
            Switch to enable health monitoring. Optional.

        .PARAMETER HeartbeatInterval
            Heartbeat interval in seconds for health checks. Must be >= 5. Optional.

        .PARAMETER MaxFailedChecks
            Maximum number of failed health checks before triggering recovery. Optional.

        .PARAMETER RecoveryAction
            Recovery action on failure. Options: None, RestartService, RestartProcess, RestartComputer. Optional.

        .PARAMETER RecoveryOnCleanExit
            Enable running recovery action even if the process exits successfully. Optional, default is false.

        .PARAMETER MaxRestartAttempts
            Maximum number of restart attempts after failure. Optional. Set to 0 for unlimited restart attempts.

        .PARAMETER HeartbeatUrl
            Optional absolute URL used to send out-of-band diagnostic heartbeat pings (e.g., dead man's switch platforms like healthchecks.io).
            Passed to the CLI through the SERVY_HEARTBEAT_URL environment variable, never on the command line.

        .PARAMETER HeartbeatUrlTimeoutSeconds
            Maximum time in seconds to wait for a response from the heartbeat URL. Optional. Must be between 2 and 30 seconds

        .PARAMETER EnableHeartbeatUrlFlags
            Switch to enable heartbeat URL flags ('/start', '/fail'). Optional.

        .PARAMETER FailureProgramPath
            Path to a failure program or script. Optional.

        .PARAMETER FailureProgramStartupDir
            Startup directory for the failure program. Optional.

        .PARAMETER FailureProgramParams
            Additional parameters for the failure program. Optional.

        .PARAMETER EnvVars
            Environment variables for the service process. Format: Name=Value;Name=Value. Optional.

        .PARAMETER AllowOverriddenRuntimeVars
            Switch to allow the service's environment variables to override protected runtime variables (e.g., JAVA_HOME, JAVA_OPTS, CATALINA_OPTS). Optional.

        .PARAMETER Deps
            Windows service dependencies (by service name, not display name). Optional.

        .PARAMETER User
            Service account username (e.g., .\username or DOMAIN\username). Optional.

        .PARAMETER Password
            Password for the service account. Optional.

        .PARAMETER PreLaunchPath
            Path to a pre-launch executable or script. Optional.

        .PARAMETER PreLaunchStartupDir
            Startup directory for the pre-launch executable. Optional.

        .PARAMETER PreLaunchParams
            Additional parameters for the pre-launch executable. Optional.

        .PARAMETER PreLaunchEnv
            Environment variables for the pre-launch executable. Optional.

        .PARAMETER PreLaunchStdout
            File path for capturing pre-launch stdout. Optional.

        .PARAMETER PreLaunchStderr
            File path for capturing pre-launch stderr. Optional.

        .PARAMETER PreLaunchTimeout
            Timeout (seconds) for the pre-launch executable. Must be >= 0.
            Set the timeout to 0 to run the pre-launch hook in fire-and-forget mode. When set to 0,
            the hook is started and the service is launched immediately without waiting for completion.
            Use this only for tasks that do not affect the service's ability to start or run correctly.
            Stdout/Stderr redirection and retries are not available in fire-and-forget mode.
            Optional.

        .PARAMETER PreLaunchRetryAttempts
            Number of retry attempts for the pre-launch executable. Optional.

        .PARAMETER PreLaunchIgnoreFailure
            Switch to ignore pre-launch failure and start service anyway. Optional.

        .PARAMETER PostLaunchPath
            Path to a post-launch executable or script. Optional.

        .PARAMETER PostLaunchStartupDir
            Startup directory for the post-launch executable. Optional.

        .PARAMETER PostLaunchParams
            Additional parameters for the post-launch executable. Optional.

        .PARAMETER EnableDebugLogs
            Switch to enable debug logs. Optional.
            When enabled, environment variables and process parameters are recorded in the Servy.Service.log file.
            Not recommended for production environments, as these logs may contain sensitive information.

        .PARAMETER PreStopPath
            Path to a pre-stop executable or script. Optional.

        .PARAMETER PreStopStartupDir
            Startup directory for the pre-stop executable. Optional.

        .PARAMETER PreStopParams
            Additional parameters for the pre-stop executable. Optional.

        .PARAMETER PreStopTimeout
            Timeout (seconds) for the pre-stop executable. Must be >= 0. Optional.
            Set to 0 for fire and forget.

        .PARAMETER PreStopLogAsError
            Switch to treat pre-stop failures as error. Optional.

        .PARAMETER PostStopPath
            Path to a post-stop executable or script. Optional.

        .PARAMETER PostStopStartupDir
            Startup directory for the post-stop executable. Optional.

        .PARAMETER PostStopParams
            Additional parameters for the post-stop executable. Optional.

        .EXAMPLE
            Install-ServyService -Name "MyService" `
                -Path "C:\Apps\MyApp\MyApp.exe" `
                -Description "My Service" `
                -StartupDir "C:\Apps\MyApp" `
                -Params "--port 8000" `
                -StartupType "Automatic" `
                -Priority "Normal" `
                -Stdout "C:\Logs\MyService.out.log" `
                -Stderr "C:\Logs\MyService.err.log" `
                -EnableSizeRotation `
                -RotationSize 10 `
                -MaxRotations 0 `
                -EnableHealth `
                -HeartbeatInterval 30 `
                -MaxFailedChecks 3 `
                -RecoveryAction RestartService `
                -MaxRestartAttempts 5

       .NOTES
            DEVELOPER NOTE: Parameter Naming Convention
            New value-bearing parameters must be added to the $paramMapping table (CLI-flag => PS-parameter-name)
            in Get-ServyOptionArgs. Switches are handled in the flags block; sensitive values in
            Get-ServySecureEnvironment. Add the parameter to Update-ServyService as well.

            Example:
            CLI Flag: "--startupDir" -> PS Parameter: "$StartupDir"

            If a CLI flag is added that does not match the PS parameter name (ignoring casing
            and leading dashes), the $PSBoundParameters.ContainsKey() check
            will fail, and the argument will not be passed to the executable.
    #>
    [CmdletBinding()]
    param(
        # Execution Settings
        [switch] $Quiet,

        # Basic Information
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 256)]
        [string] $Name,

        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 256)]
        [string] $DisplayName,

        [ValidateLength(0, 8192)]
        [string] $Description,

        # Process Configuration
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Executable not found: $_" }
          })]
        [string] $Path,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Startup directory not found: $_" }
          })]
        [string] $StartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $Params,

        # Service Lifecycle and Priority
        [ValidateSet("Automatic", "AutomaticDelayedStart", "Manual", "Disabled")]
        [string] $StartupType,

        [switch] $PreserveServiceState,

        [ValidateSet("Automatic", "AutomaticDelayedStart")]
        [string] $PreservedStartupType,

        [ValidateSet("Idle", "BelowNormal", "Normal", "AboveNormal", "High", "RealTime")]
        [string] $Priority,

        [string] $CpuAffinity,

        [switch] $EnableConsoleUI,

        # Logging
        [ValidateScript({ & $script:ParentDirectoryExists })]
        [string] $Stdout,

        [ValidateScript({ & $script:ParentDirectoryExists })]
        [string] $Stderr,

        # Timeouts
        [ValidateRange(1, 86400)]
        [int] $StartTimeout,

        [ValidateRange(1, 86400)]
        [int] $StopTimeout,

        # Log Rotation
        [switch] $EnableRotation,

        [switch] $EnableSizeRotation,

        [ValidateRange(1, 10240)]
        [int] $RotationSize,

        [switch] $EnableDateRotation,

        [ValidateSet("Daily", "Weekly", "Monthly", "None")]
        [string] $DateRotationType,

        [ValidateRange(0, 10000)]
        [int] $MaxRotations,

        [switch] $UseLocalTimeForRotation,

        # Health Monitoring
        [switch] $EnableHealth,

        [ValidateRange(5, 86400)]
        [int] $HeartbeatInterval,

        [ValidateRange(1, 100000)]
        [int] $MaxFailedChecks,

        # Recovery
        [ValidateSet("None", "RestartService", "RestartProcess", "RestartComputer")]
        [string] $RecoveryAction,

        [switch] $RecoveryOnCleanExit,

        [ValidateRange(0, 100000)]
        [int] $MaxRestartAttempts,

        [string] $HeartbeatUrl,

        [ValidateRange(2, 30)]
        [int] $HeartbeatUrlTimeoutSeconds,

        [switch] $EnableHeartbeatUrlFlags,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Failure program executable not found: $_" }
          })]
        [string] $FailureProgramPath,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Failure program startup directory not found: $_" }
          })]
        [string] $FailureProgramStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $FailureProgramParams,

        # Cap the value length to keep the injected environment variable well within the
        # per-variable Windows environment-block limit (~32,767 chars). NOTE: this value is
        # passed to the CLI via an environment variable (see Resolve-SecureParameter), not on
        # the command line, so it does not count against the command-line length budget.
        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [ValidateScript({
            if ([string]::IsNullOrEmpty($_) -or $_ -match $script:EnvVarValidationPattern) { $true }
            else { throw "Invalid -EnvVars format. Expected KEY=VALUE pairs separated by ';' (for example 'A=1; B=2'). Escape a literal ';', '=', '\' or '`"' inside a value as '\;', '\=', '\\' or '\`"'." }
        })]
        [string] $EnvVars,

        [switch] $AllowOverriddenRuntimeVars,

        [ValidatePattern('^[a-zA-Z0-9_.\s;$+-]+$')]
        [string] $Deps,

        # Identity
        [ValidateNotNullOrEmpty()]
        [string] $User,

        [ValidateNotNullOrEmpty()]
        [System.Security.SecureString]$Password,

        # Pre-launch
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Pre-launch executable not found: $_" }
          })]
        [string] $PreLaunchPath,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Pre-launch startup directory not found: $_" }
          })]
        [string] $PreLaunchStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PreLaunchParams,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [ValidateScript({
            if ([string]::IsNullOrEmpty($_) -or $_ -match $script:EnvVarValidationPattern) { $true }
            else { throw "Invalid -PreLaunchEnv format. Expected KEY=VALUE pairs separated by ';' (for example 'A=1; B=2'). Escape a literal ';', '=', '\' or '`"' inside a value as '\;', '\=', '\\' or '\`"'." }
        })]
        [string] $PreLaunchEnv,

        [ValidateScript({ & $script:ParentDirectoryExists })]
        [string] $PreLaunchStdout,

        [ValidateScript({ & $script:ParentDirectoryExists })]
        [string] $PreLaunchStderr,

        [ValidateRange(0, 86400)]
        [int] $PreLaunchTimeout,

        [ValidateRange(0, 100000)]
        [int] $PreLaunchRetryAttempts,

        [switch] $PreLaunchIgnoreFailure,

        # Post-launch
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Post-launch executable not found: $_" }
          })]
        [string] $PostLaunchPath,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Post-launch startup directory not found: $_" }
          })]
        [string] $PostLaunchStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PostLaunchParams,

        # Debug Logs
        [switch] $EnableDebugLogs,

        # Pre-stop
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Pre-stop executable not found: $_" }
          })]
        [string] $PreStopPath,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Pre-stop startup directory not found: $_" }
          })]
        [string] $PreStopStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PreStopParams,

        [ValidateRange(0, 86400)]
        [int] $PreStopTimeout,

        [switch] $PreStopLogAsError,

        # Post-stop
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Post-stop executable not found: $_" }
          })]
        [string] $PostStopPath,

        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container) { $true }
            else { throw "Post-stop startup directory not found: $_" }
          })]
        [string] $PostStopStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PostStopParams
    )

    Assert-Administrator

    $argsList = @(Get-ServyOptionArgs -BoundParams $PSBoundParameters)

    # 1. Handle standalone Flags/Switches separately
    if ($PreserveServiceState)                    { $argsList = Add-Arg $argsList "--preserveServiceState" -Flag }
    if ($EnableConsoleUI)                         { $argsList = Add-Arg $argsList "--enableConsoleUI" -Flag }
    if ($EnableRotation)                          { Write-Warning "-EnableRotation is deprecated. Use -EnableSizeRotation instead." }
    if ($EnableRotation -or $EnableSizeRotation)  { $argsList = Add-Arg $argsList "--enableSizeRotation" -Flag }
    if ($EnableDateRotation)                      { $argsList = Add-Arg $argsList "--enableDateRotation" -Flag }
    if ($UseLocalTimeForRotation)                 { $argsList = Add-Arg $argsList "--useLocalTimeForRotation" -Flag }
    if ($EnableHealth)                            { $argsList = Add-Arg $argsList "--enableHealth" -Flag }
    if ($RecoveryOnCleanExit)                     { $argsList = Add-Arg $argsList "--recoveryOnCleanExit" -Flag }
    if ($EnableHeartbeatUrlFlags)                 { $argsList = Add-Arg $argsList "--enableHeartbeatUrlFlags" -Flag }
    if ($PreLaunchIgnoreFailure)                  { $argsList = Add-Arg $argsList "--preLaunchIgnoreFailure" -Flag }
    if ($AllowOverriddenRuntimeVars)              { $argsList = Add-Arg $argsList "--allowOverriddenRuntimeVars" -Flag }
    if ($EnableDebugLogs)                         { $argsList = Add-Arg $argsList "--debug" -Flag }
    if ($PreStopLogAsError)                       { $argsList = Add-Arg $argsList "--preStopLogAsError" -Flag }

    # 2. Secure Parameter Marshaling (Memory Safety & Env Var Injection)
    $secureEnv = Get-ServySecureEnvironment -BoundParams $PSBoundParameters

    # 3. CLI Invocation with deterministic cleanup
    try {
        Invoke-ServyCli -Command "install" -Arguments $argsList -Quiet:$Quiet -EnvironmentVariables $secureEnv -ErrorContext "Failed to install service '$Name'"
    }
    finally {
        # Best effort: release our references so the GC can reclaim them sooner.
        # NOTE: managed strings are immutable and cannot be deterministically scrubbed;
        # copies of the plain-text password may persist in the heap until collected.
        # Clear sensitive environment variables from the hashtable structure
        foreach ($key in @($secureEnv.Keys)) {
            $secureEnv[$key] = $null
        }
    }
}

function Update-ServyService {
    <#
        .SYNOPSIS
            Updates the configuration of an existing Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `update` command to change an existing service in place. Only the given parameters are
            changed; every omitted parameter keeps its stored value.
            Requires Administrator privileges.

            A switch turns a setting on, and the same switch with $false turns it off (e.g., -EnableHealth:$false).
            An empty or whitespace-only string clears an optional text parameter (e.g., -Description "").

            Windows service settings (display name, description, startup type, dependencies, service account and stop
            timeouts) are applied at once. Restart the service for the other changes to take effect.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The unique name of the service to update. (Required)

        .PARAMETER DisplayName
            The display name of the service. Optional.
            The human-readable name shown in the Windows Services console (services.msc).
            If left empty, the service name will be used instead.

        .PARAMETER Path
            Path to the executable process to run as the service. Optional.

        .PARAMETER Description
            Optional descriptive text about the service.

        .PARAMETER StartupDir
            The startup/working directory for the service process. Optional.

        .PARAMETER Params
            Additional parameters for the service process. Optional.

        .PARAMETER StartupType
            Startup type of the service. Options: Automatic, AutomaticDelayedStart, Manual, Disabled. Optional.

        .PARAMETER PreserveServiceState
            Switch to preserve the service state across system reboots. Optional.
            When enabled, starting or restarting the service through Servy sets its startup type to the one given by
            -PreservedStartupType, and stopping it through Servy sets it to Manual, so after a reboot the service runs
            only if it was running before. -StartupType cannot be used while it is enabled.
            Starts and stops from services.msc or sc.exe, crashes and OS shutdowns leave the startup type unchanged.

        .PARAMETER PreservedStartupType
            The automatic startup type applied when the service is started or restarted through Servy while
            -PreserveServiceState is enabled. Options: Automatic, AutomaticDelayedStart. Optional. Defaults to Automatic.

        .PARAMETER Priority
            Process priority. Options: Idle, BelowNormal, Normal, AboveNormal, High, RealTime. Optional.

        .PARAMETER CpuAffinity
            Logical CPUs the process may run on (e.g., '0-3,8' or '0xFF00'). Optional.

        .PARAMETER EnableConsoleUI
            Switch to enable the console user interface for the service. When enabled, stdout/stderr redirection is disabled.

        .PARAMETER Stdout
            File path for capturing standard output logs. Optional.

        .PARAMETER Stderr
            File path for capturing standard error logs. Optional.

        .PARAMETER StartTimeout
            Timeout in seconds to wait for the process to start successfully before considering the startup as failed.
            Must be >= 1 second. Optional.
            Defaults to 10 seconds.

        .PARAMETER StopTimeout
            Timeout in seconds to wait for the process to exit.
            Must be >= 1 second. Optional.
            Defaults to 5 seconds.

        .PARAMETER EnableRotation
            Deprecated. Switch to enable size-based log rotation.
            This switch is kept only for backward compatibility.
            Use -EnableSizeRotation instead.

        .PARAMETER EnableSizeRotation
            Switch to enable size-based log rotation. Optional.

        .PARAMETER RotationSize
            Maximum log file size in Megabytes (MB) before rotation. Must be >= 1 MB. Optional.

        .PARAMETER EnableDateRotation
            Enable date-based log rotation based on the date interval specified by -DateRotationType. Optional.
            When both size-based and date-based rotation are enabled, size rotation takes precedence.

        .PARAMETER DateRotationType
            Date rotation type. Options: Daily, Weekly, Monthly, None. Optional.
            None disables date-based rotation; use when only size rotation is desired.

        .PARAMETER MaxRotations
            Maximum rotated log files to keep. 0 for unlimited. Optional.

        .PARAMETER UseLocalTimeForRotation
            If this switch is present, log rotation will be calculated using the server's local time (e.g., rotating at local midnight).
            This is often preferred for manual log review and local troubleshooting.

            If this switch is omitted, the default behavior is to use Coordinated Universal Time (UTC).
            This ensures a consistent, 24-hour rotation cycle that is unaffected by Daylight Saving Time transitions.

        .PARAMETER EnableHealth
            Switch to enable health monitoring. Optional.

        .PARAMETER HeartbeatInterval
            Heartbeat interval in seconds for health checks. Must be >= 5. Optional.

        .PARAMETER MaxFailedChecks
            Maximum number of failed health checks before triggering recovery. Optional.

        .PARAMETER RecoveryAction
            Recovery action on failure. Options: None, RestartService, RestartProcess, RestartComputer. Optional.

        .PARAMETER RecoveryOnCleanExit
            Enable running recovery action even if the process exits successfully. Optional, default is false.

        .PARAMETER MaxRestartAttempts
            Maximum number of restart attempts after failure. Optional. Set to 0 for unlimited restart attempts.

        .PARAMETER HeartbeatUrl
            Optional absolute URL used to send out-of-band diagnostic heartbeat pings (e.g., dead man's switch platforms like healthchecks.io).
            Passed to the CLI through the SERVY_HEARTBEAT_URL environment variable, never on the command line.

        .PARAMETER HeartbeatUrlTimeoutSeconds
            Maximum time in seconds to wait for a response from the heartbeat URL. Optional. Must be between 2 and 30 seconds

        .PARAMETER EnableHeartbeatUrlFlags
            Switch to enable heartbeat URL flags ('/start', '/fail'). Optional.

        .PARAMETER FailureProgramPath
            Path to a failure program or script. Optional.

        .PARAMETER FailureProgramStartupDir
            Startup directory for the failure program. Optional.

        .PARAMETER FailureProgramParams
            Additional parameters for the failure program. Optional.

        .PARAMETER EnvVars
            Environment variables for the service process. Format: Name=Value;Name=Value. Optional.

        .PARAMETER AllowOverriddenRuntimeVars
            Switch to allow the service's environment variables to override protected runtime variables (e.g., JAVA_HOME, JAVA_OPTS, CATALINA_OPTS). Optional.

        .PARAMETER Deps
            Windows service dependencies (by service name, not display name). Optional.

        .PARAMETER User
            Service account username (e.g., .\username or DOMAIN\username). Optional.
            An empty string moves the service to the Local System account. An account that needs a password must be
            given with -Password: the password of the previous account is not kept.

        .PARAMETER Password
            Password for the service account. Optional.

        .PARAMETER PreLaunchPath
            Path to a pre-launch executable or script. Optional.

        .PARAMETER PreLaunchStartupDir
            Startup directory for the pre-launch executable. Optional.

        .PARAMETER PreLaunchParams
            Additional parameters for the pre-launch executable. Optional.

        .PARAMETER PreLaunchEnv
            Environment variables for the pre-launch executable. Optional.

        .PARAMETER PreLaunchStdout
            File path for capturing pre-launch stdout. Optional.

        .PARAMETER PreLaunchStderr
            File path for capturing pre-launch stderr. Optional.

        .PARAMETER PreLaunchTimeout
            Timeout (seconds) for the pre-launch executable. Must be >= 0.
            Set the timeout to 0 to run the pre-launch hook in fire-and-forget mode. When set to 0,
            the hook is started and the service is launched immediately without waiting for completion.
            Use this only for tasks that do not affect the service's ability to start or run correctly.
            Stdout/Stderr redirection and retries are not available in fire-and-forget mode.
            Optional.

        .PARAMETER PreLaunchRetryAttempts
            Number of retry attempts for the pre-launch executable. Optional.

        .PARAMETER PreLaunchIgnoreFailure
            Switch to ignore pre-launch failure and start service anyway. Optional.

        .PARAMETER PostLaunchPath
            Path to a post-launch executable or script. Optional.

        .PARAMETER PostLaunchStartupDir
            Startup directory for the post-launch executable. Optional.

        .PARAMETER PostLaunchParams
            Additional parameters for the post-launch executable. Optional.

        .PARAMETER EnableDebugLogs
            Switch to enable debug logs. Optional.
            When enabled, environment variables and process parameters are recorded in the Servy.Service.log file.
            Not recommended for production environments, as these logs may contain sensitive information.

        .PARAMETER PreStopPath
            Path to a pre-stop executable or script. Optional.

        .PARAMETER PreStopStartupDir
            Startup directory for the pre-stop executable. Optional.

        .PARAMETER PreStopParams
            Additional parameters for the pre-stop executable. Optional.

        .PARAMETER PreStopTimeout
            Timeout (seconds) for the pre-stop executable. Must be >= 0. Optional.
            Set to 0 for fire and forget.

        .PARAMETER PreStopLogAsError
            Switch to treat pre-stop failures as error. Optional.

        .PARAMETER PostStopPath
            Path to a post-stop executable or script. Optional.

        .PARAMETER PostStopStartupDir
            Startup directory for the post-stop executable. Optional.

        .PARAMETER PostStopParams
            Additional parameters for the post-stop executable. Optional.

        .EXAMPLE
            Update-ServyService -Name "MyService" -Description "New description" -StopTimeout 30
            # Changes the description and the stop timeout, and nothing else.

        .EXAMPLE
            Update-ServyService -Name "MyService" -EnableHealth:$false -Params ""
            # Turns health monitoring off and removes the process parameters.
    #>
    [CmdletBinding()]
    param(
        # Execution Settings
        [switch] $Quiet,

        # Basic Information
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 256)]
        [string] $Name,

        [ValidateLength(0, 256)]
        [string] $DisplayName,

        [ValidateLength(0, 8192)]
        [string] $Description,

        # Process Configuration
        [ValidateNotNullOrEmpty()]
        [ValidateScript({
            if (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf) { $true }
            else { throw "Executable not found: $_" }
          })]
        [string] $Path,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Startup directory not found: $_" }
          })]
        [string] $StartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $Params,

        # Service Lifecycle and Priority
        [ValidateSet("Automatic", "AutomaticDelayedStart", "Manual", "Disabled")]
        [string] $StartupType,

        [switch] $PreserveServiceState,

        [ValidateSet("Automatic", "AutomaticDelayedStart")]
        [string] $PreservedStartupType,

        [ValidateSet("Idle", "BelowNormal", "Normal", "AboveNormal", "High", "RealTime")]
        [string] $Priority,

        [string] $CpuAffinity,

        [switch] $EnableConsoleUI,

        # Logging
        [ValidateScript({ ([string]$_).Trim() -eq "" -or (& $script:ParentDirectoryExists) })]
        [string] $Stdout,

        [ValidateScript({ ([string]$_).Trim() -eq "" -or (& $script:ParentDirectoryExists) })]
        [string] $Stderr,

        # Timeouts
        [ValidateRange(1, 86400)]
        [int] $StartTimeout,

        [ValidateRange(1, 86400)]
        [int] $StopTimeout,

        # Log Rotation
        [switch] $EnableRotation,

        [switch] $EnableSizeRotation,

        [ValidateRange(1, 10240)]
        [int] $RotationSize,

        [switch] $EnableDateRotation,

        [ValidateSet("Daily", "Weekly", "Monthly", "None")]
        [string] $DateRotationType,

        [ValidateRange(0, 10000)]
        [int] $MaxRotations,

        [switch] $UseLocalTimeForRotation,

        # Health Monitoring
        [switch] $EnableHealth,

        [ValidateRange(5, 86400)]
        [int] $HeartbeatInterval,

        [ValidateRange(1, 100000)]
        [int] $MaxFailedChecks,

        # Recovery
        [ValidateSet("None", "RestartService", "RestartProcess", "RestartComputer")]
        [string] $RecoveryAction,

        [switch] $RecoveryOnCleanExit,

        [ValidateRange(0, 100000)]
        [int] $MaxRestartAttempts,

        [string] $HeartbeatUrl,

        [ValidateRange(2, 30)]
        [int] $HeartbeatUrlTimeoutSeconds,

        [switch] $EnableHeartbeatUrlFlags,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf)) { $true }
            else { throw "Failure program executable not found: $_" }
          })]
        [string] $FailureProgramPath,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Failure program startup directory not found: $_" }
          })]
        [string] $FailureProgramStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $FailureProgramParams,

        # Cap the value length to keep the injected environment variable well within the
        # per-variable Windows environment-block limit (~32,767 chars). NOTE: this value is
        # passed to the CLI via an environment variable (see Resolve-SecureParameter), not on
        # the command line, so it does not count against the command-line length budget.
        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or $_ -match $script:EnvVarValidationPattern) { $true }
            else { throw "Invalid -EnvVars format. Expected KEY=VALUE pairs separated by ';' (for example 'A=1; B=2'). Escape a literal ';', '=', '\' or '`"' inside a value as '\;', '\=', '\\' or '\`"'." }
        })]
        [string] $EnvVars,

        [switch] $AllowOverriddenRuntimeVars,

        [ValidatePattern('^[a-zA-Z0-9_.\s;$+-]*$')]
        [string] $Deps,

        # Identity
        [string] $User,

        [ValidateNotNullOrEmpty()]
        [System.Security.SecureString]$Password,

        # Pre-launch
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf)) { $true }
            else { throw "Pre-launch executable not found: $_" }
          })]
        [string] $PreLaunchPath,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Pre-launch startup directory not found: $_" }
          })]
        [string] $PreLaunchStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PreLaunchParams,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or $_ -match $script:EnvVarValidationPattern) { $true }
            else { throw "Invalid -PreLaunchEnv format. Expected KEY=VALUE pairs separated by ';' (for example 'A=1; B=2'). Escape a literal ';', '=', '\' or '`"' inside a value as '\;', '\=', '\\' or '\`"'." }
        })]
        [string] $PreLaunchEnv,

        [ValidateScript({ ([string]$_).Trim() -eq "" -or (& $script:ParentDirectoryExists) })]
        [string] $PreLaunchStdout,

        [ValidateScript({ ([string]$_).Trim() -eq "" -or (& $script:ParentDirectoryExists) })]
        [string] $PreLaunchStderr,

        [ValidateRange(0, 86400)]
        [int] $PreLaunchTimeout,

        [ValidateRange(0, 100000)]
        [int] $PreLaunchRetryAttempts,

        [switch] $PreLaunchIgnoreFailure,

        # Post-launch
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf)) { $true }
            else { throw "Post-launch executable not found: $_" }
          })]
        [string] $PostLaunchPath,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Post-launch startup directory not found: $_" }
          })]
        [string] $PostLaunchStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PostLaunchParams,

        # Debug Logs
        [switch] $EnableDebugLogs,

        # Pre-stop
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf)) { $true }
            else { throw "Pre-stop executable not found: $_" }
          })]
        [string] $PreStopPath,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Pre-stop startup directory not found: $_" }
          })]
        [string] $PreStopStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PreStopParams,

        [ValidateRange(0, 86400)]
        [int] $PreStopTimeout,

        [switch] $PreStopLogAsError,

        # Post-stop
        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Leaf)) { $true }
            else { throw "Post-stop executable not found: $_" }
          })]
        [string] $PostStopPath,

        [ValidateScript({
            if (([string]$_).Trim() -eq "" -or (Test-ServyLiteralPath ([Environment]::ExpandEnvironmentVariables($_)) -PathType Container)) { $true }
            else { throw "Post-stop startup directory not found: $_" }
          })]
        [string] $PostStopStartupDir,

        [ValidateScript({
            if ($_.Length -le $script:ServySensitiveValueMaxLength) { $true }
            else { throw "Value exceeds the maximum length of $script:ServySensitiveValueMaxLength characters (to stay within the Windows environment-block limit)." }
        })]
        [string] $PostStopParams
    )

    Assert-Administrator

    $argsList = @(Get-ServyOptionArgs -BoundParams $PSBoundParameters -AllowEmpty)

    # 1. Switches: PowerShell Parameter Name => CLI Flag that turns the setting on, CLI Flag that turns it off
    $switchMapping = @{
        "PreserveServiceState"       = @("--preserveServiceState", "--disablePreserveServiceState")
        "EnableConsoleUI"            = @("--enableConsoleUI", "--disableConsoleUI")
        "EnableSizeRotation"         = @("--enableSizeRotation", "--disableSizeRotation")
        "EnableDateRotation"         = @("--enableDateRotation", "--disableDateRotation")
        "UseLocalTimeForRotation"    = @("--useLocalTimeForRotation", "--disableUseLocalTimeForRotation")
        "EnableHealth"               = @("--enableHealth", "--disableHealth")
        "RecoveryOnCleanExit"        = @("--recoveryOnCleanExit", "--disableRecoveryOnCleanExit")
        "EnableHeartbeatUrlFlags"    = @("--enableHeartbeatUrlFlags", "--disableHeartbeatUrlFlags")
        "PreLaunchIgnoreFailure"     = @("--preLaunchIgnoreFailure", "--disablePreLaunchIgnoreFailure")
        "AllowOverriddenRuntimeVars" = @("--allowOverriddenRuntimeVars", "--disableAllowOverriddenRuntimeVars")
        "EnableDebugLogs"            = @("--debug", "--disableDebug")
        "PreStopLogAsError"          = @("--preStopLogAsError", "--disablePreStopLogAsError")
    }

    $switchValues = @{}
    foreach ($paramName in $switchMapping.Keys) {
        if ($PSBoundParameters.ContainsKey($paramName)) { $switchValues[$paramName] = [bool]$PSBoundParameters[$paramName] }
    }
    if ($PSBoundParameters.ContainsKey('EnableRotation')) {
        Write-Warning "-EnableRotation is deprecated. Use -EnableSizeRotation instead."
        if (-not $switchValues.ContainsKey('EnableSizeRotation')) { $switchValues['EnableSizeRotation'] = [bool]$EnableRotation }
    }

    foreach ($paramName in $switchValues.Keys) {
        if ($switchValues[$paramName]) { $flag = $switchMapping[$paramName][0] } else { $flag = $switchMapping[$paramName][1] }
        $argsList = Add-Arg $argsList $flag -Flag
    }

    # 2. Secure Parameter Marshaling (Memory Safety & Env Var Injection)
    $secureEnv = Get-ServySecureEnvironment -BoundParams $PSBoundParameters

    # A blank environment variable is ignored by the CLI, so clearing a sensitive value needs the option itself.
    # An empty string is not a secret, so it may be on the command line. The empty variable hides one set in this
    # session, which would win over the option.
    # PowerShell Parameter Name => CLI option, environment variable
    $sensitiveMapping = @{
        "Params"               = @("--params", $script:ServyProcessParametersEnvVar)
        "EnvVars"              = @("--envVars", $script:ServyEnvironmentVariablesEnvVar)
        "FailureProgramParams" = @("--failureProgramParams", $script:ServyFailureProgramParametersEnvVar)
        "PreLaunchParams"      = @("--preLaunchParams", $script:ServyPreLaunchParametersEnvVar)
        "PreLaunchEnv"         = @("--preLaunchEnv", $script:ServyPreLaunchEnvironmentVariablesEnvVar)
        "PostLaunchParams"     = @("--postLaunchParams", $script:ServyPostLaunchParametersEnvVar)
        "PreStopParams"        = @("--preStopParams", $script:ServyPreStopParametersEnvVar)
        "PostStopParams"       = @("--postStopParams", $script:ServyPostStopParametersEnvVar)
        "HeartbeatUrl"         = @("--heartbeatUrl", $script:ServyHeartbeatUrlEnvVar)
    }
    foreach ($paramName in $sensitiveMapping.Keys) {
        if ($PSBoundParameters.ContainsKey($paramName) -and ([string]$PSBoundParameters[$paramName]).Trim() -eq "") {
            $secureEnv[$sensitiveMapping[$paramName][1]] = ""
            $argsList = Add-Arg $argsList $sensitiveMapping[$paramName][0] "" -AllowEmpty
        }
    }
    # Spaces can be part of a password, so only an empty one clears it
    if ($PSBoundParameters.ContainsKey('Password') -and $Password.Length -eq 0) {
        $secureEnv[$script:ServyPasswordEnvVar] = ""
        $argsList = Add-Arg $argsList "--password" "" -AllowEmpty
    }

    # 3. CLI Invocation with deterministic cleanup
    try {
        Invoke-ServyCli -Command "update" -Arguments $argsList -Quiet:$Quiet -EnvironmentVariables $secureEnv -ErrorContext "Failed to update service '$Name'"
    }
    finally {
        # Best effort: release our references so the GC can reclaim them sooner (see Install-ServyService).
        foreach ($key in @($secureEnv.Keys)) {
            $secureEnv[$key] = $null
        }
    }
}

function Uninstall-ServyService {
    <#
        .SYNOPSIS
            Uninstalls a Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `uninstall` command.
            Requires Administrator privileges.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to uninstall.

        .EXAMPLE
            Uninstall-ServyService -Name "MyService"
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name
    )

    Invoke-ServyServiceCommand -Command "uninstall" -Name $Name -Quiet:$Quiet
}

function Start-ServyService {
    <#
        .SYNOPSIS
            Starts a Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `start` command to start a service by its name.
            Requires Administrator privileges.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to start. (Required)

        .EXAMPLE
            Start-ServyService -Name "MyService"
            # Starts the service named 'MyService'.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name
    )

    Invoke-ServyServiceCommand -Command "start" -Name $Name -Quiet:$Quiet
}

function Stop-ServyService {
    <#
        .SYNOPSIS
            Stops a Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `stop` command to stop a service by its name.
            Requires Administrator privileges.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to stop. (Required)

        .EXAMPLE
            Stop-ServyService -Name "MyService"
            # Stops the service named 'MyService'.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name
    )

    Invoke-ServyServiceCommand -Command "stop" -Name $Name -Quiet:$Quiet
}

function Restart-ServyService {
    <#
        .SYNOPSIS
            Restarts a Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `restart` command to restart a service by its name.
            Requires Administrator privileges.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to restart. (Required)

        .EXAMPLE
            Restart-ServyService -Name "MyService"
            # Restarts the service named 'MyService'.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name
    )

    Invoke-ServyServiceCommand -Command "restart" -Name $Name -Quiet:$Quiet
}

function Get-ServyServiceStatus {
    <#
        .SYNOPSIS
            Retrieves the current status of a Windows service using Servy.

        .DESCRIPTION
            Wraps the Servy CLI `status` command to get the status of a service by its name.
            Possible status results: Stopped, StartPending, StopPending, Running, ContinuePending, PausePending, Paused, NotInstalled, Unknown.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to check. (Required)

        .EXAMPLE
            Get-ServyServiceStatus -Name "MyService"
            # Retrieves the current status of the service named 'MyService'.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name
    )

    Invoke-ServyServiceCommand -Command "status" -Name $Name -Quiet:$Quiet -SkipElevationCheck -ErrorContext "Failed to get status of service '$Name'"
}

function Show-ServyService {
    <#
        .SYNOPSIS
            Shows the full configuration of a Servy Windows service in a human-readable form.

        .DESCRIPTION
            Wraps the Servy CLI `show` command to print every stored setting of one service,
            grouped by category and starting with the service name, its live status and its
            process id. Use Export-ServyServiceConfig instead when the configuration is needed
            as XML or JSON.

            The fields Servy encrypts at rest - the parameter, environment-variable and heartbeat
            URL fields - are masked by default and are not even decrypted; pass -Decrypt to read
            them in clear text. The stored password is masked either way and is never printed.

            Requires Administrator privileges, because the configuration is read from the Servy
            database under %ProgramData%\Servy.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Name
            The name of the service to show. (Required)

        .PARAMETER Decrypt
            Show the encrypted parameter, environment-variable and heartbeat URL fields in clear
            text instead of masked. Optional. The stored password stays masked.

        .EXAMPLE
            Show-ServyService -Name "MyService"
            # Prints the configuration of 'MyService' with the encrypted fields masked.

        .EXAMPLE
            Show-ServyService -Name "MyService" -Decrypt
            # Prints the same configuration with the parameters, environment variables and heartbeat URL in clear text.

        .NOTES
            The function calls Assert-Administrator to ensure the session has the
            necessary permissions to access the Servy ProgramData directory.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name,

        [switch] $Decrypt
    )

    # Enforce elevation to allow CLI access to %ProgramData%\Servy
    Assert-Administrator

    $argsList = @()
    $argsList = Add-Arg $argsList "--name" $Name
    if ($Decrypt) { $argsList = Add-Arg $argsList "--decrypt" -Flag }

    Invoke-ServyCli -Command "show" -Arguments $argsList -Quiet:$Quiet -ErrorContext "Failed to show service '$Name'"
}

function Show-ServyServices {
    <#
        .SYNOPSIS
            Lists every Servy Windows service stored in the database.

        .DESCRIPTION
            Wraps the Servy CLI `show` command with no service name, printing one line per
            service with its name, display name, description, startup type, status and process id.
            Use the Search parameter to narrow the list by a keyword matched against the service
            name or description, the same way the Servy Manager search box does.

            Requires Administrator privileges, because the configuration is read from the Servy
            database under %ProgramData%\Servy.

        .PARAMETER Quiet
            Suppress spinner and run in non-interactive mode. Optional.

        .PARAMETER Search
            A keyword used to filter the list by service name or description. Optional;
            when omitted, every service is listed.

        .EXAMPLE
            Show-ServyServices
            # Lists every service stored in the Servy database.

        .EXAMPLE
            Show-ServyServices -Search "web"
            # Lists the services whose name or description contains 'web'.

        .NOTES
            The function calls Assert-Administrator to ensure the session has the
            necessary permissions to access the Servy ProgramData directory.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,

        [Parameter(Mandatory = $false)]
        [string] $Search
    )

    # Enforce elevation to allow CLI access to %ProgramData%\Servy
    Assert-Administrator

    # Add-Arg drops a null or empty value, so an omitted -Search adds no argument. Testing it
    # here with [string]::IsNullOrWhiteSpace would break PS 2.0, whose .NET 3.5 lacks it.
    $argsList = @()
    $argsList = Add-Arg $argsList "--search" $Search

    Invoke-ServyCli -Command "show" -Arguments $argsList -Quiet:$Quiet -ErrorContext "Failed to list services"
}

function Export-ServyServiceConfig {
    <#
        .SYNOPSIS
            Exports a Servy Windows service configuration to a file.

        .DESCRIPTION
            Wraps the Servy CLI `export` command to export the configuration of a service
            to a file. Supports XML and JSON file types. Requires Administrator privileges
            to read the service database.

        .PARAMETER Quiet
            Suppress the spinner and run the CLI in non-interactive mode. Optional.

        .PARAMETER Name
            The unique internal name of the service to export. This name is used to
            locate the record in the database. (Required)

        .PARAMETER ConfigFileType
            The format of the export file. Valid values are 'xml' or 'json'. (Required)

        .PARAMETER Path
            The full destination path where the configuration file will be saved.
            The parent directory must exist and be writable. (Required)

        .EXAMPLE
            Export-ServyServiceConfig -Name "MyService" -ConfigFileType "json" -Path "C:\Configs\MyService.json"
            # Exports the configuration of 'MyService' to a JSON file at the specified path.

        .NOTES
            The function calls Assert-Administrator to ensure the session has the
            necessary permissions to access the Servy ProgramData directory.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,

        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [string] $Name,

        [Parameter(Mandatory = $true)]
        [ValidateSet("xml", "json")]
        [string] $ConfigFileType,

        # Export: Validate that the target directory is writable/exists
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [ValidateScript({ & $script:ParentDirectoryExists })]
        [string] $Path
    )

    # Enforce elevation to allow CLI access to %ProgramData%\Servy
    Assert-Administrator

    $argsList = @()
    $argsList = Add-Arg $argsList "--name" $Name
    $argsList = Add-Arg $argsList "--config" $ConfigFileType
    $argsList = Add-Arg $argsList "--path" $Path

    Invoke-ServyCli -Command "export" -Arguments $argsList -Quiet:$Quiet -ErrorContext "Failed to export configuration for service '$Name'"
}

function Import-ServyServiceConfig {
    <#
        .SYNOPSIS
            Imports a Windows service configuration into Servy's database.

        .DESCRIPTION
            Wraps the Servy CLI `import` command to import a service configuration file
            (XML or JSON) into Servy's database. If the service already exists, it
            will be updated. Requires Administrator privileges to write to the
            service database and potentially modify Windows services.

        .PARAMETER Quiet
            Suppress the spinner and run the CLI in non-interactive mode. Optional.

        .PARAMETER ConfigFileType
            The configuration file type being imported. Valid values are 'xml' or 'json'. (Required)

        .PARAMETER Path
            The full path of the source configuration file to import. The file
            must exist and be readable. (Required)

        .PARAMETER Install
            If specified, the service will be automatically installed (or updated in the SCM)
            immediately after the database import. Optional.

        .PARAMETER SkipPathValidation
            If specified, the configuration is imported even if its executables or startup
            directories do not exist on this machine, for example before the binaries are
            deployed on a new server. The paths are saved as they are and servy-cli prints a
            warning listing the ones that do not exist. Only starting the service checks
            them: with -Install the service is installed, but it does not start until the
            files exist. Optional.

        .EXAMPLE
            Import-ServyServiceConfig -ConfigFileType "json" -Path "C:\Configs\MyService.json" -Install
            # Imports the configuration file into Servy's database and updates the Windows service.

        .EXAMPLE
            Import-ServyServiceConfig -ConfigFileType "xml" -Path "C:\Configs\MyService.xml" -SkipPathValidation
            # Imports a configuration exported on another server before its binaries are deployed here.

        .NOTES
            The service name is derived from the content of the configuration file.
            The function calls Assert-Administrator to ensure the session is elevated.
    #>
    [CmdletBinding()]
    param(
        [switch] $Quiet,

        [Parameter(Mandatory = $true)]
        [ValidateSet("xml", "json")]
        [string] $ConfigFileType,

        # Import: Validate that the source file actually exists
        [Parameter(Mandatory = $true)]
        [ValidateNotNullOrEmpty()]
        [ValidateScript({
            if (Test-ServyLiteralPath $_ -PathType Leaf) { $true }
            else { throw "Import configuration file not found: $_" }
          })]
        [string] $Path,

        [switch] $Install,

        [switch] $SkipPathValidation
    )

    # Enforce elevation to allow CLI to write to the database and manage services
    Assert-Administrator

    $argsList = @()
    $argsList = Add-Arg $argsList "--config" $ConfigFileType
    $argsList = Add-Arg $argsList "--path" $Path
    if ($Install) { $argsList = Add-Arg $argsList "--install" -Flag }
    if ($SkipPathValidation) { $argsList = Add-Arg $argsList "--skipPathValidation" -Flag }

    Invoke-ServyCli -Command "import" -Arguments $argsList -Quiet:$Quiet -ErrorContext "Failed to import configuration from '$Path'"
}

# PS 2.0 Compatible Alias declaration
# We MUST use Export-ModuleMember in PS 2.0 to ensure
# the aliases actually leave the module scope.

# 1. Define all public functions
$publicFunctions = @(
    'Set-ServyConfig',
    'Set-ServyHardenedFileAcl',
    'Get-ServyVersion',
    'Get-ServyHelp',
    'Install-ServyService',
    'Update-ServyService',
    'Uninstall-ServyService',
    'Start-ServyService',
    'Stop-ServyService',
    'Restart-ServyService',
    'Get-ServyServiceStatus',
    'Show-ServyService',
    'Show-ServyServices',
    'Export-ServyServiceConfig',
    'Import-ServyServiceConfig'
)

# 2. Define all aliases (including the legacy Show- ones)
$publicAliases = @(
    'Show-ServyVersion',
    'Show-ServyHelp'
)

# 3. Create the actual Aliases pointing to the new Get- functions
New-Alias -Name 'Show-ServyVersion' -Value 'Get-ServyVersion' -ErrorAction SilentlyContinue
New-Alias -Name 'Show-ServyHelp'    -Value 'Get-ServyHelp'    -ErrorAction SilentlyContinue

# 4. Export the public functions and aliases from the module
Export-ModuleMember -Function $publicFunctions -Alias $publicAliases
# --- End of Servy.psm1 ---
