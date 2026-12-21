#Requires -Version 2.0

<#
.SYNOPSIS
    Generates a consolidated Servy dump archive containing all service configurations in XML format.

.DESCRIPTION
    Servy-Dump.ps1 inspects the local Servy SQLite configuration database (%ProgramData%\Servy\db\Servy.db),
    retrieves all registered service definitions using local Servy SQLite assemblies or native Win32 APIs,
    and exports each service configuration into an individual XML file using the official Servy PowerShell module.
    The exported XML files are then compressed into a single zip archive along with a SHA-256 sidecar file.

    Per-service export errors are caught gracefully. If at least one service exports successfully and one or more
    fail, or if the SHA-256 integrity sidecar could not be written, the zip archive is still generated and an exit
    code of 7 is returned to flag an incomplete backup to automated workflows.

    If the -Uninstall switch parameter is supplied, each successfully exported service is also uninstalled from
    the Windows Service Control Manager (SCM) and removed from the Servy database.

    PROMPT & WHATIF BEHAVIOR:
    The script supports -WhatIf and -Confirm via CmdletBinding(SupportsShouldProcess = $true).
    The main dump/export operation (and uninstallation if -Uninstall is specified) is guarded by ShouldProcess.
    When run with -WhatIf, the export/uninstall operation is safely previewed without modifying the SCM, database,
    or output files, and internal temporary cleanup operations bypass -WhatIf (-WhatIf:$false) to ensure staging
    directories are always properly cleaned up.

    EXIT CODES:
    - 0 : Success. All registered service configurations were successfully exported and archived. Also returned when no database or no services exist, when the confirmation prompt is declined, or when -WhatIf is used; no archive is written in those cases.
    - 1 : Execution Failure. The script is not running in an elevated PowerShell session with Administrator privileges.
    - 2 : Import Failure. The official Servy PowerShell module (Servy.psm1) could not be located or imported.
    - 3 : Target Conflict. The destination archive file already exists and the -Overwrite switch was not specified.
    - 4 : I/O & Inspection Failure. The database could not be read, the destination path is invalid or unwritable, an existing SHA-256 sidecar could not be replaced under -Overwrite, archive compression or ACL hardening failed, the hardened archive could not be moved from the staging directory into place, or an unexpected runtime error occurred.
    - 5 : Setup Compilation Failure. Failed to compile native SQLite dynamic P/Invoke assembly bindings.
    - 6 : Complete Export Failure. No service configurations could be exported; no output archive was generated.
    - 7 : Partial Export Warning. The dump archive was successfully created, but one or more services failed to export or uninstall, or the SHA-256 integrity sidecar could not be written.
    - 8 : Archive Staging Mismatch. Staged configuration count does not match exported count; dump aborted.

    CRITICAL SECURITY NOTICE:
    The generated dump archive is highly sensitive. Exported XML configuration files contain sensitive plain-text
    data including execution parameters, command-line arguments, and process environment variables.
    Note that Windows Service Account passwords, and the usernames of accounts that need one, are intentionally
    excluded from exports. Passwordless accounts (LocalService, NetworkService, NT SERVICE\..., IIS APPPOOL\...,
    gMSA) are exported and restored as they are. A local account with a blank password is exported too, and restored
    only when the target machine has LimitBlankPasswordUse = 0 (not recommended). When restoring configurations via Servy Manager, servy-cli, or
    Servy-Restore.ps1, every other imported service will default to 'LocalSystem' and its account and password
    must be re-entered manually for security reasons, except a service that already exists on the target machine
    with a stored account and password, which are kept.

.PARAMETER DestinationArchivePath
    Mandatory path specifying the target zip archive destination file (e.g., 'C:\Backups\Servy_Dump.zip').
    If a directory path or trailing separator is provided, it writes to '$DestinationArchivePath\Servy_Dump.zip'; if no file extension is specified, `.zip` is appended.
    Use `-Overwrite` to replace an existing archive.

.PARAMETER Overwrite
    Optional switch parameter. Forces the script to overwrite the destination dump archive if it already exists.

.PARAMETER Uninstall
    Optional switch parameter. When present, uninstalls each successfully exported service from the Windows SCM
    and removes it from the Servy database. The script's single ShouldProcess prompt, shown before any export
    with or without -Uninstall, then covers the uninstallation too; -Confirm:$false suppresses it.

.EXAMPLE
    .\Servy-Dump.ps1 -DestinationArchivePath "C:\Backups\Servy_Dump.zip"

.EXAMPLE
    .\Servy-Dump.ps1 -DestinationArchivePath "C:\Backups\Servy_Dump.zip" -Overwrite

.EXAMPLE
    .\Servy-Dump.ps1 -DestinationArchivePath "C:\Backups\Servy_Dump.zip" -Uninstall

.EXAMPLE
    .\Servy-Dump.ps1 -DestinationArchivePath "C:\Backups\Servy_Dump.zip" -Overwrite -Uninstall

.NOTES
    SYSTEM REQUIREMENTS:
    - Operating System: Windows 7 SP1, Windows Server 2008 R2, or later.
    - PowerShell Version: Windows PowerShell 2.0 or higher.
    - Servy Core Components: Servy CLI and Servy PowerShell module (Servy.psm1) must be installed in %ProgramFiles%\Servy or portable root.
    - SQLite Engine: Prefers System.Data.SQLite.dll / e_sqlite3.dll in Servy directory, with dynamic fallback to winsqlite3.dll / sqlite3.dll.
    - Execution Privileges: Administrator privileges are required to interact with %ProgramData%\Servy and invoke Servy cmdlets.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory = $true, HelpMessage = 'Specify target archive output file path (e.g., "C:\Backups\Servy_Dump.zip").')]
    [ValidateNotNullOrEmpty()]
    [string]$DestinationArchivePath,

    [Parameter(Mandatory = $false, HelpMessage = 'Force overwrite of the target dump archive if it already exists.')]
    [switch]$Overwrite,

    [Parameter(Mandatory = $false, HelpMessage = 'Uninstall services from SCM and remove from database after successful export.')]
    [switch]$Uninstall
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

<#
.SYNOPSIS
    Resolves and normalizes the target zip archive destination path for Servy-Dump.

.DESCRIPTION
    Detects directory-style inputs (trailing slashes, bare drive roots, or existing directories) and normalizes missing extensions to .zip.

.PARAMETER DestinationArchivePath
    Mandatory path specifying the target zip archive destination file or directory.

.PARAMETER PSCmdletContext
    Optional PSCmdlet context for provider path resolution.

.OUTPUTS
    System.String - The resolved absolute archive destination path.
#>
function Resolve-ServyDumpDestinationPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$DestinationArchivePath,

        [Parameter(Mandatory = $false)]
        $PSCmdletContext
    )

    $targetPath = $DestinationArchivePath.Trim()

    # Normalize bare drive-root inputs (e.g., 'C:' or 'c:') to 'C:\' before path resolution
    if ($targetPath -match '^[a-zA-Z]:$') {
        $targetPath += '\'
    }

    # Detect directory-style destination inputs (trailing path separator)
    $isDirDestination = $false
    if ($targetPath.EndsWith('\') -or $targetPath.EndsWith('/')) {
        $isDirDestination = $true
    }

    # Resolve path safely across PowerShell 2.0 and 3.0+
    if ($null -ne $PSCmdletContext -and $PSVersionTable.PSVersion.Major -ge 3) {
        $resolvedArchivePath = $PSCmdletContext.GetUnresolvedProviderPathFromPSPath($targetPath)
    }
    else {
        if ([System.IO.Path]::IsPathRooted($targetPath)) {
            $resolvedArchivePath = [System.IO.Path]::GetFullPath($targetPath)
        }
        else {
            $resolvedArchivePath = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $targetPath))
        }
    }

    if (-not $isDirDestination -and (Test-Path -Path $resolvedArchivePath -PathType Container)) {
        $isDirDestination = $true
    }

    if ($isDirDestination) {
        $dirPart = $resolvedArchivePath.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
        if ($dirPart.EndsWith(':')) { $dirPart += [System.IO.Path]::DirectorySeparatorChar }
        $resolvedArchivePath = [System.IO.Path]::Combine($dirPart, 'Servy_Dump.zip')
        Write-Host "Destination path is a directory; auto-appended default filename to '${resolvedArchivePath}'." -ForegroundColor Yellow
    }
    elseif ([string]::IsNullOrEmpty([System.IO.Path]::GetExtension($resolvedArchivePath))) {
        $resolvedArchivePath += '.zip'
        Write-Host "No file extension specified; normalized destination to '${resolvedArchivePath}'." -ForegroundColor Yellow
    }

    return $resolvedArchivePath
}

<#
.SYNOPSIS
    Sanitizes a service name into a safe, valid filesystem filename for XML exports.

.DESCRIPTION
    Replaces invalid characters, guards against reserved Win32 device names, and disambiguates collisions using a suffix counter.

.PARAMETER ServiceName
    Mandatory raw service name string to sanitize.

.PARAMETER InvalidChars
    Mandatory array of characters invalid in Win32 filenames.

.PARAMETER ReservedNames
    Mandatory array of reserved Win32 device names.

.PARAMETER UsedBaseNames
    Mandatory HashSet tracking already assigned base filenames to detect and resolve collisions.

.OUTPUTS
    System.String - Sanitized and collision-free base filename (without .xml extension).
#>
function Get-ServySanitizedFileName {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ServiceName,

        [Parameter(Mandatory = $true)]
        [char[]]$InvalidChars,

        [Parameter(Mandatory = $true)]
        [string[]]$ReservedNames,

        [Parameter(Mandatory = $true)]
        $UsedBaseNames
    )

    # Sanitize service name for safe filesystem usage
    $baseFileName = $ServiceName
    foreach ($char in $InvalidChars) {
        $baseFileName = $baseFileName.Replace($char, '_')
    }

    # Prefix reserved Win32 device names to prevent mapping to device handles
    # Match PathSecurityGuard's stem-before-first-dot evaluation; only trailing spaces can survive the invalid-char sanitization above
    $stem = $baseFileName.Split('.')[0].TrimEnd(' ')
    if ($ReservedNames -contains $stem.ToUpperInvariant()) {
        $baseFileName = "_$baseFileName"
    }

    # Disambiguate names that sanitize onto an existing file
    $candidateName = $baseFileName
    $suffixCounter = 1
    while (-not $UsedBaseNames.Add($candidateName)) {
        $candidateName = "{0}_{1}" -f $baseFileName, $suffixCounter
        $suffixCounter++
    }

    if ($candidateName -ne $baseFileName) {
        Write-Host "  Name collision: '$ServiceName' sanitizes to '$baseFileName'; writing '$candidateName.xml' instead." -ForegroundColor Yellow
    }

    return $candidateName
}

<#
.SYNOPSIS
    Moves a file out of the hardened staging directory to its final destination.

.DESCRIPTION
    Renames the file with System.IO.File.Move instead of copying it, so it arrives with the security descriptor
    it was given in the staging directory and is never readable at the destination under an inherited ACL.
    The staging directory is created next to the destination so the move stays on one volume (a cross-volume
    move is a copy, and a copy takes the destination folder's inherited ACL).

.PARAMETER StagedPath
    Mandatory literal path of the staged file.

.PARAMETER DestinationPath
    Mandatory literal path the staged file is moved to.

.PARAMETER Overwrite
    Optional switch. Deletes an existing destination file before the move; without it, an existing destination file makes the move fail.
#>
function Move-ServyDumpStagedFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$StagedPath,

        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,

        [Parameter(Mandatory = $false)]
        [switch]$Overwrite
    )

    if ($Overwrite.IsPresent -and [System.IO.File]::Exists($DestinationPath)) {
        [System.IO.File]::Delete($DestinationPath)
    }

    [System.IO.File]::Move($StagedPath, $DestinationPath)
}

# Centralized reserved Win32 device names array, accessible across dot-sourced test harnesses.
# Synchronized with ReservedNames.cs canonical definition block.
$script:reservedNames = @(
    'CON', 'PRN', 'AUX', 'NUL', 'CONIN$', 'CONOUT$',
    'COM1', 'COM2', 'COM3', 'COM4', 'COM5', 'COM6', 'COM7', 'COM8', 'COM9',
    'COM¹', 'COM²', 'COM³',
    'LPT1', 'LPT2', 'LPT3', 'LPT4', 'LPT5', 'LPT6', 'LPT7', 'LPT8', 'LPT9',
    'LPT¹', 'LPT²', 'LPT³'
)

# Canonical set of built-in passwordless service accounts matching ServiceAccounts.cs
$script:runnableServiceAccounts = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($a in @(
    'LocalSystem', 'System', 'Local System', '.\LocalSystem', '.\System', '.\Local System',
    'NT AUTHORITY\LocalSystem', 'NT AUTHORITY\Local System', 'NT AUTHORITY\SYSTEM',
    'BUILTIN\LocalSystem', 'BUILTIN\System',
    'LocalService', 'NT AUTHORITY\LocalService', '.\LocalService', '.\Local Service',
    'NT AUTHORITY\Local Service', 'Local Service', 'BUILTIN\LocalService',
    'NetworkService', 'NT AUTHORITY\NetworkService', '.\NetworkService', '.\Network Service',
    'NT AUTHORITY\Network Service', 'Network Service', 'BUILTIN\NetworkService'
)) { [void]$script:runnableServiceAccounts.Add($a) }

# If dot-sourced for testing, return immediately without executing main script body
if ($MyInvocation.InvocationName -eq '.') {
    return
}

# Render non-ASCII service names correctly on PS3+ while using $OutputEncoding on PS2
$previousOutputEncoding = $null
if ($PSVersionTable.PSVersion.Major -ge 3) {
    try { $previousOutputEncoding = [Console]::OutputEncoding } catch { }
    try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }
}
else {
    try { $previousOutputEncoding = $OutputEncoding } catch { }
    try { $OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }
}

$createdParentPath   = $null
$createdRootBoundary = $null
$tempStagingDir      = $null

try {
    # Ensure the script is executing with Administrator privileges
    $currentIdentity  = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    $currentPrincipal = New-Object System.Security.Principal.WindowsPrincipal($currentIdentity)
    $adminRole        = [System.Security.Principal.WindowsBuiltInRole]::Administrator

    if (-not $currentPrincipal.IsInRole($adminRole)) {
        Write-Host "Servy-Dump.ps1 requires Administrator privileges. Please re-run script in an elevated PowerShell session." -ForegroundColor Red
        exit 1
    }

    # Resolve script directory safely across PowerShell 2.0 ($MyInvocation) and PowerShell 3.0+ ($PSScriptRoot)
    if ($PSVersionTable.PSVersion.Major -ge 3) {
        $scriptDir = $PSScriptRoot
    }
    else {
        $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
    }

    # Resolve Servy PowerShell module location dynamically (supports portable and non-standard installs)
    $moduleCandidates = @(
        (Join-Path $scriptDir 'Servy.psm1'),
        (Join-Path $env:ProgramFiles 'Servy\Servy.psm1')
    ) | Where-Object { $_ -and (Test-Path -Path $_) }

    $servyModulePath = $moduleCandidates | Select-Object -First 1

    if (-not $servyModulePath) {
        Write-Host "Servy PowerShell module (Servy.psm1) was not found next to this script or in %ProgramFiles%\Servy." -ForegroundColor Red
        exit 2
    }

    try {
        Import-Module -Name $servyModulePath -Force -ErrorAction Stop
    }
    catch {
        Write-Host "Failed to import Servy PowerShell module from '$servyModulePath': $_" -ForegroundColor Red
        exit 2
    }

    # Determine base Servy installation directory for native and managed assembly resolution
    $servyBinDir = [System.IO.Path]::GetDirectoryName($servyModulePath)

    # Catch-all for destination resolution (e.g. invalid path characters or invalid drive letters)
    try {
        $resolvedArchivePath = Resolve-ServyDumpDestinationPath -DestinationArchivePath $DestinationArchivePath -PSCmdletContext $PSCmdlet
        $sidecarPath         = "$resolvedArchivePath.sha256"

        # Check if destination dump file already exists
        if (Test-Path -Path $resolvedArchivePath) {
            if (-not $Overwrite.IsPresent) {
                Write-Host "Destination dump file already exists: '$resolvedArchivePath'. Operation aborted to prevent overwriting." -ForegroundColor Red
                exit 3
            }
            Write-Host "Existing dump archive found. -Overwrite specified; replacing target file." -ForegroundColor Yellow
        }

        # Verify existing sidecar file can be written/overwritten under -Overwrite before proceeding with exports
        if ($Overwrite.IsPresent -and (Test-Path -Path $sidecarPath)) {
            try {
                $fs = [System.IO.File]::Open($sidecarPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
                $fs.Dispose()
            }
            catch {
                Write-Host "Existing SHA-256 sidecar file '$sidecarPath' is locked or unwritable and could not be replaced. Operation aborted to prevent stale checksum mismatches." -ForegroundColor Red
                exit 4
            }
        }

        # Prove destination parent directory is created and writable BEFORE exporting
        $parentDir = [System.IO.Path]::GetDirectoryName($resolvedArchivePath)

        if (-not [string]::IsNullOrEmpty($parentDir)) {
            if (-not (Test-Path -Path $parentDir)) {
                try {
                    # Determine deepest ancestor that already exists to prevent leaving empty ancestor dirs on failure
                    $existingAncestor = $parentDir
                    while (-not [string]::IsNullOrEmpty($existingAncestor) -and -not (Test-Path -Path $existingAncestor)) {
                        $existingAncestor = [System.IO.Path]::GetDirectoryName($existingAncestor)
                    }

                    [void][System.IO.Directory]::CreateDirectory($parentDir)
                    $createdParentPath   = $parentDir
                    $createdRootBoundary = $existingAncestor
                }
                catch {
                    Write-Host "Cannot create target destination directory '$parentDir': $_" -ForegroundColor Red
                    exit 4
                }
            }

            # Write probe confirmation
            $probeFile = [System.IO.Path]::Combine($parentDir, ".servydump_probe_" + [System.IO.Path]::GetRandomFileName())
            try {
                [System.IO.File]::WriteAllBytes($probeFile, @())
                Remove-Item -Path $probeFile -Force -ErrorAction SilentlyContinue -WhatIf:$false
            }
            catch {
                Write-Host "Target destination directory '$parentDir' is not writable: $_" -ForegroundColor Red
                exit 4
            }
        }
    }
    catch {
        Write-Host "Invalid destination path specified '$DestinationArchivePath': $_" -ForegroundColor Red
        exit 4
    }

    # Validate existence of the Servy SQLite database file
    $dbPath = [System.IO.Path]::Combine($env:ProgramData, "Servy\db\Servy.db")

    if (-not (Test-Path -Path $dbPath)) {
        Write-Host "Servy database not found at '$dbPath'. No services exist to export." -ForegroundColor Yellow
        exit 0
    }

    # -----------------------------------------------------------------------------
    # Database Inspection Layer
    # 1. Attempt ADO.NET using System.Data.SQLite.dll (present in Servy net48 build)
    # 2. Dynamic P/Invoke wrapper safe for PowerShell 2.0 / .NET 3.5 CLR using a UTF-8 database path with UTF-16 column marshaling and sqlite3_open_v2 (Read-Only)
    # -----------------------------------------------------------------------------

    $servicesList = New-Object System.Collections.Generic.List[object]
    $managedSqliteDll = [System.IO.Path]::Combine($servyBinDir, "System.Data.SQLite.dll")

    $usedAdoNet = $false

    if (Test-Path -Path $managedSqliteDll) {
        try {
            [void][System.Reflection.Assembly]::LoadFrom($managedSqliteDll)

            $connectionString = "Data Source=$dbPath;Version=3;Read Only=True;"
            $connection = New-Object System.Data.SQLite.SQLiteConnection($connectionString)

            try {
                $connection.Open()
                $command = $connection.CreateCommand()
                $command.CommandText = "SELECT Name, UserAccount FROM Services ORDER BY Name"
                $reader = $command.ExecuteReader()

                while ($reader.Read()) {
                    if (-not $reader.IsDBNull(0)) {
                        $svcObj = New-Object PSObject
                        $svcObj | Add-Member -MemberType NoteProperty -Name "Name" -Value ($reader.GetString(0))
                        $svcObj | Add-Member -MemberType NoteProperty -Name "UserAccount" -Value $(if (-not $reader.IsDBNull(1)) { $reader.GetString(1) } else { $null })
                        $servicesList.Add($svcObj)
                    }
                }
                $reader.Close()
                $usedAdoNet = $true
            }
            finally {
                if ($connection.State -eq [System.Data.ConnectionState]::Open) {
                    $connection.Close()
                }
                $connection.Dispose()
            }
        }
        catch {
            $usedAdoNet = $false
        }
    }

    if (-not $usedAdoNet) {
        if (-not ([System.Management.Automation.PSTypeName]'ServySafePs2SqliteRecord').Type) {
            $sqliteBinding = @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class ServyServiceRecord
{
    private string name;
    private string userAccount;

    public string Name
    {
        get { return name; }
        set { name = value; }
    }

    public string UserAccount
    {
        get { return userAccount; }
        set { userAccount = value; }
    }
}

public static class ServySafePs2SqliteRecord
{
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OpenDelegate(byte[] filenameUtf8, out IntPtr ppDb, int flags, IntPtr zVfs);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CloseDelegate(IntPtr db);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PrepareDelegate(IntPtr db, [MarshalAs(UnmanagedType.LPStr)] string zSql, int nByte, out IntPtr ppStmt, IntPtr pzTail);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StepDelegate(IntPtr stmt);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ColumnText16Delegate(IntPtr stmt, int iCol);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FinalizeDelegate(IntPtr stmt);

    public static List<ServyServiceRecord> GetServices(string dbPath, string servyDir)
    {
        List<ServyServiceRecord> result = new List<ServyServiceRecord>();
        string[] candidates = new string[] {
            System.IO.Path.Combine(servyDir, "e_sqlite3.dll"),
            "winsqlite3.dll",
            "sqlite3.dll"
        };

        IntPtr hModule = IntPtr.Zero;
        foreach (string lib in candidates)
        {
            try
            {
                hModule = LoadLibrary(lib);
                if (hModule != IntPtr.Zero) break;
            }
            catch { }
        }

        if (hModule == IntPtr.Zero)
        {
            throw new InvalidOperationException("Failed to load native SQLite library (e_sqlite3.dll, winsqlite3.dll, or sqlite3.dll).");
        }

        IntPtr pOpen    = GetProcAddress(hModule, "sqlite3_open_v2");
        IntPtr pClose   = GetProcAddress(hModule, "sqlite3_close");
        IntPtr pPrepare = GetProcAddress(hModule, "sqlite3_prepare_v2");
        IntPtr pStep    = GetProcAddress(hModule, "sqlite3_step");
        IntPtr pText16  = GetProcAddress(hModule, "sqlite3_column_text16");
        IntPtr pFinalize = GetProcAddress(hModule, "sqlite3_finalize");

        if (pOpen == IntPtr.Zero || pClose == IntPtr.Zero || pPrepare == IntPtr.Zero ||
            pStep == IntPtr.Zero || pText16 == IntPtr.Zero || pFinalize == IntPtr.Zero)
        {
            throw new InvalidOperationException("Failed to resolve native SQLite function exports.");
        }

        OpenDelegate open          = (OpenDelegate)Marshal.GetDelegateForFunctionPointer(pOpen, typeof(OpenDelegate));
        CloseDelegate close        = (CloseDelegate)Marshal.GetDelegateForFunctionPointer(pClose, typeof(CloseDelegate));
        PrepareDelegate prepare    = (PrepareDelegate)Marshal.GetDelegateForFunctionPointer(pPrepare, typeof(PrepareDelegate));
        StepDelegate step          = (StepDelegate)Marshal.GetDelegateForFunctionPointer(pStep, typeof(StepDelegate));
        ColumnText16Delegate colText16 = (ColumnText16Delegate)Marshal.GetDelegateForFunctionPointer(pText16, typeof(ColumnText16Delegate));
        FinalizeDelegate finalize  = (FinalizeDelegate)Marshal.GetDelegateForFunctionPointer(pFinalize, typeof(FinalizeDelegate));

        IntPtr db;
        byte[] pathUtf8 = System.Text.Encoding.UTF8.GetBytes(dbPath + "\0");
        int rc = open(pathUtf8, out db, 0x1 /* SQLITE_OPEN_READONLY */, IntPtr.Zero);
        if (rc != 0)
        {
            if (db != IntPtr.Zero) close(db);
            throw new InvalidOperationException(string.Format("sqlite3_open_v2 failed on '{0}' with result code {1}.", dbPath, rc));
        }

        try
        {
            IntPtr stmt;
            rc = prepare(db, "SELECT Name, UserAccount FROM Services ORDER BY Name", -1, out stmt, IntPtr.Zero);
            if (rc != 0)
            {
                throw new InvalidOperationException(string.Format("sqlite3_prepare_v2 failed with result code {0}.", rc));
            }

            try
            {
                int stepRc;
                while ((stepRc = step(stmt)) == 100) // SQLITE_ROW = 100
                {
                    IntPtr namePtr = colText16(stmt, 0);
                    IntPtr accountPtr = colText16(stmt, 1);
                    if (namePtr != IntPtr.Zero)
                    {
                        ServyServiceRecord record = new ServyServiceRecord();
                        record.Name = Marshal.PtrToStringUni(namePtr);
                        record.UserAccount = accountPtr != IntPtr.Zero ? Marshal.PtrToStringUni(accountPtr) : null;
                        result.Add(record);
                    }
                }
                if (stepRc != 101) // SQLITE_DONE
                {
                    throw new InvalidOperationException(string.Format("sqlite3_step failed with result code {0}; service list may be incomplete.", stepRc));
                }
            }
            finally
            {
                finalize(stmt);
            }
        }
        finally
        {
            close(db);
        }

        return result;
    }
}
"@
            try {
                Add-Type -TypeDefinition $sqliteBinding
            }
            catch {
                Write-Host "Failed to compile native SQLite P/Invoke assembly bindings: $_" -ForegroundColor Red
                exit 5
            }
        }

        try {
            $rawList = [ServySafePs2SqliteRecord]::GetServices($dbPath, $servyBinDir)
            foreach ($item in $rawList) {
                $svcObj = New-Object PSObject
                $svcObj | Add-Member -MemberType NoteProperty -Name "Name" -Value $item.Name
                $svcObj | Add-Member -MemberType NoteProperty -Name "UserAccount" -Value $item.UserAccount
                $servicesList.Add($svcObj)
            }
        }
        catch {
            Write-Host "Failed to query Servy database at '$dbPath': $($_.Exception.Message)" -ForegroundColor Red
            exit 4
        }
    }

    # Extract raw service names list
    $serviceNames = New-Object System.Collections.Generic.List[string]
    foreach ($s in $servicesList) { $serviceNames.Add($s.Name) }

    # Display registered services table
    $serviceTable = New-Object System.Collections.Generic.List[object]
    foreach ($svc in $servicesList) {
        $tblObj = New-Object PSObject
        $tblObj | Add-Member -MemberType NoteProperty -Name "Service Name" -Value $svc.Name
        $tblObj | Add-Member -MemberType NoteProperty -Name "User Account" -Value $(if ($null -ne $svc.UserAccount -and $svc.UserAccount.ToString().Trim().Length -gt 0) { $svc.UserAccount } else { '[LocalSystem]' })
        $serviceTable.Add($tblObj)
    }

    Write-Host "`nRegistered Servy Services:" -ForegroundColor Cyan
    $serviceTable | Format-Table -AutoSize | Out-String | Write-Host

    if ($serviceNames.Count -eq 0) {
        Write-Host "No services were found in the database at '$dbPath'." -ForegroundColor Yellow
        exit 0
    }

    $dumpTargetAction = if ($Uninstall.IsPresent) { "Export $($serviceNames.Count) service(s) to '$resolvedArchivePath' and uninstall them from SCM/database" } else { "Export $($serviceNames.Count) service(s) to '$resolvedArchivePath'" }
    if (-not $PSCmdlet.ShouldProcess("$($serviceNames.Count) service(s) from database", $dumpTargetAction)) {
        Write-Host "Operation cancelled by user." -ForegroundColor Yellow
        exit 0
    }

    # Create an isolated staging directory for the exported XML files, the archive and its sidecar inside the try/finally scope.
    # It sits next to the destination archive so the hardened archive is moved into place on the same volume and keeps its ACL (#7538).
    $tempStagingDir = [System.IO.Path]::Combine($parentDir, ".servydump_staging_" + [System.IO.Path]::GetRandomFileName())

    try {
        [void][System.IO.Directory]::CreateDirectory($tempStagingDir)

        # Restrict staging directory permissions to Administrators and SYSTEM exclusively using language-agnostic Well-Known SIDs
        try {
            Set-ServyHardenedFileAcl -Path $tempStagingDir -IsDirectory
        }
        catch {
            Write-Host "WARNING: Could not restrict permissions on the staging directory '$tempStagingDir': $($_.Exception.Message)" -ForegroundColor Red
            Write-Host "It will hold UNENCRYPTED PLAIN-TEXT service configurations. Aborting to avoid exposing them." -ForegroundColor Red
            exit 4
        }

        # Exported XML files get their own subdirectory (it inherits the hardened ACL), so the fallback compressors,
        # which zip a whole directory, never pick up the archive being written into the staging directory
        $stagedXmlDir = [System.IO.Path]::Combine($tempStagingDir, "xml")
        [void][System.IO.Directory]::CreateDirectory($stagedXmlDir)

        Write-Host "Found $($serviceNames.Count) service(s) to export..." -ForegroundColor Cyan

        $exported      = New-Object System.Collections.Generic.List[string]
        $failed        = New-Object System.Collections.Generic.List[object]
        $usedBaseNames = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        $invalidChars  = [System.IO.Path]::GetInvalidFileNameChars()

        # Export each service configuration into individual XML files with per-item exception isolation
        foreach ($serviceName in $serviceNames) {
            $candidateName = Get-ServySanitizedFileName -ServiceName $serviceName -InvalidChars $invalidChars -ReservedNames $script:reservedNames -UsedBaseNames $usedBaseNames

            $xmlExportPath = [System.IO.Path]::Combine($stagedXmlDir, "$candidateName.xml")

            Write-Host "Exporting configuration for '$serviceName' -> '$candidateName.xml'..." -ForegroundColor Green

            try {
                Export-ServyServiceConfig -Name $serviceName -ConfigFileType "xml" -Path $xmlExportPath
                $exported.Add($serviceName)
            }
            catch {
                Write-Host "  FAILED to export '$serviceName': $($_.Exception.Message)" -ForegroundColor Red

                # PowerShell 2.0 compatible property assignment for error array
                $errObj = New-Object PSObject
                $errObj | Add-Member -MemberType NoteProperty -Name "Service" -Value $serviceName
                $errObj | Add-Member -MemberType NoteProperty -Name "Reason" -Value $_.Exception.Message
                $failed.Add($errObj)
            }
        }

        # If zero configurations succeeded, terminate without creating an empty archive
        if ($exported.Count -eq 0) {
            Write-Host "No service configurations could be exported. No dump archive was generated." -ForegroundColor Red
            exit 6
        }

        # Assert staged configuration count matches successful exports before compressing
        $stagedXmlFiles = Get-ChildItem -Path $stagedXmlDir | Where-Object { -not $_.PSIsContainer -and $_.Name.EndsWith(".xml", [System.StringComparison]::OrdinalIgnoreCase) }
        $stagedCount    = if ($null -eq $stagedXmlFiles) { 0 } else { @($stagedXmlFiles).Count }

        if ($stagedCount -ne $exported.Count) {
            Write-Host "Expected $($exported.Count) exported configuration(s) but staged $stagedCount. Refusing to write an incomplete archive." -ForegroundColor Red
            exit 8
        }

        # Compress the staged XML dumps into a zip file inside the hardened staging directory; it is moved to the target only once hardened
        Write-Host "Compressing exported configurations into zip archive..." -ForegroundColor Cyan

        $stagedArchivePath = [System.IO.Path]::Combine($tempStagingDir, [System.IO.Path]::GetFileName($resolvedArchivePath))
        $stagedSidecarPath = "$stagedArchivePath.sha256"

        try {
            if (Get-Command -Name "Compress-Archive" -ErrorAction SilentlyContinue) {
                $stagedItemsToCompress = $stagedXmlFiles | Select-Object -ExpandProperty FullName

                $compressParams = @{
                    Path            = $stagedItemsToCompress
                    DestinationPath = $stagedArchivePath
                    WhatIf          = $false
                }

                Compress-Archive @compressParams
            }
            else {
                try {
                    # Use dynamic string types to prevent PS 2.0 parser from crashing on missing literal assemblies
                    [void][System.Reflection.Assembly]::LoadWithPartialName("System.IO.Compression.FileSystem")
                    $zipFileType = ("System.IO.Compression.ZipFile" -as [type])

                    if ($null -ne $zipFileType) {
                        $zipFileType::CreateFromDirectory($stagedXmlDir, $stagedArchivePath)
                    }
                    else {
                        throw "System.IO.Compression.ZipFile type not available."
                    }
                }
                catch {
                    if (Test-Path -Path $stagedArchivePath) {
                        Remove-Item -Path $stagedArchivePath -Force -ErrorAction SilentlyContinue -WhatIf:$false
                    }
                    Set-Content -Path $stagedArchivePath -Value ("PK" + [char]5 + [char]6 + ("`0" * 18))
                    $shellApp = New-Object -ComObject Shell.Application
                    $zipPackage = $shellApp.NameSpace($stagedArchivePath)
                    $sourceItems = $shellApp.NameSpace($stagedXmlDir).Items()
                    $zipPackage.CopyHere($sourceItems)

                    while ($zipPackage.Items().Count -lt $sourceItems.Count) {
                        Start-Sleep -Milliseconds 500
                    }
                }
            }
        }
        catch {
            Write-Host "`nServy configuration dump FAILED during compression: $_" -ForegroundColor Red
            Write-Host "No valid archive was produced at '$resolvedArchivePath'." -ForegroundColor Red
            exit 4
        }

        # Apply explicit ACL hardening to the staged archive so it keeps the hardened ACL after the move
        try {
            Set-ServyHardenedFileAcl -Path $stagedArchivePath
        }
        catch {
            Write-Host "`nWARNING: Could not restrict permissions on the archive '$stagedArchivePath': $($_.Exception.Message)" -ForegroundColor Red
            Write-Host "The archive was NOT moved to '$resolvedArchivePath'; it is removed with the staging directory." -ForegroundColor Red
            exit 4
        }

        $sidecarWriteFailed = $false
        $sidecarError       = $null

        # Emit SHA-256 sidecar hash file for integrity verification, hardened inside the staging directory
        try {
            $hashAlgorithm = [System.Security.Cryptography.SHA256]::Create()
            $stream = [System.IO.File]::OpenRead($stagedArchivePath)
            try {
                $rawBytes = $hashAlgorithm.ComputeHash($stream)
                $hashBuilder = New-Object System.Text.StringBuilder
                foreach ($b in $rawBytes) { [void]$hashBuilder.Append($b.ToString("X2")) }
                $hashValue = $hashBuilder.ToString()
            }
            finally {
                $stream.Close()
                $stream.Dispose()
            }

            [System.IO.File]::WriteAllText($stagedSidecarPath, "$hashValue *$([System.IO.Path]::GetFileName($resolvedArchivePath))`n", (New-Object System.Text.UTF8Encoding($true)))
            Set-ServyHardenedFileAcl -Path $stagedSidecarPath
        }
        catch {
            $sidecarWriteFailed = $true
            $sidecarError       = $_.Exception.Message
        }

        # Move the hardened archive into place (same volume, so its ACL is kept)
        try {
            Move-ServyDumpStagedFile -StagedPath $stagedArchivePath -DestinationPath $resolvedArchivePath -Overwrite:$Overwrite.IsPresent
        }
        catch {
            Write-Host "`nServy configuration dump FAILED: the archive could not be moved from the staging directory to '$resolvedArchivePath': $($_.Exception.Message)" -ForegroundColor Red
            exit 4
        }

        # The new archive is in place; a pre-existing sidecar is stale from here on
        if ($Overwrite.IsPresent -and (Test-Path -Path $sidecarPath)) {
            Remove-Item -Path $sidecarPath -Force -ErrorAction SilentlyContinue -WhatIf:$false
            if (Test-Path -Path $sidecarPath) {
                Write-Host "WARNING: Pre-existing SHA-256 sidecar file could NOT be removed and remains at '$sidecarPath' - delete or update it manually." -ForegroundColor Red
            }
        }

        # Move the hardened sidecar into place, replacing any orphaned sidecar left without its archive
        if (-not $sidecarWriteFailed) {
            try {
                Move-ServyDumpStagedFile -StagedPath $stagedSidecarPath -DestinationPath $sidecarPath -Overwrite
                Write-Host "SHA-256 checksum sidecar written -> '$sidecarPath'" -ForegroundColor Cyan
            }
            catch {
                $sidecarWriteFailed = $true
                $sidecarError       = $_.Exception.Message
            }
        }

        if ($sidecarWriteFailed) {
            Write-Host "Archive was created at '$resolvedArchivePath', but the SHA-256 sidecar could not be written: $sidecarError" -ForegroundColor Red

            if (Test-Path -Path $sidecarPath) {
                Write-Host "A stale SHA-256 sidecar could NOT be removed and remains at '$sidecarPath' - delete or regenerate it (Get-FileHash) before restoring, or restore verification will reject the archive." -ForegroundColor Red
            }
            else {
                Write-Host "Generate the checksum manually (Get-FileHash) before relying on integrity verification." -ForegroundColor Yellow
            }

            # PowerShell 2.0 compatible property assignment for error array
            $errObj = New-Object PSObject
            $errObj | Add-Member -MemberType NoteProperty -Name "Service" -Value "SHA256 Sidecar"
            $errObj | Add-Member -MemberType NoteProperty -Name "Reason" -Value "Sidecar write failed: $sidecarError"
            $failed.Add($errObj)
        }

        # If -Uninstall is specified, uninstall successfully exported services from SCM and DB
        if ($Uninstall.IsPresent) {
            if ($sidecarWriteFailed) {
                Write-Host "`nWARNING: Services were NOT uninstalled because the SHA-256 integrity sidecar could not be written." -ForegroundColor Red
                Write-Host "Regenerate the checksum manually (Get-FileHash) and re-run with -Uninstall." -ForegroundColor Yellow
            }
            else {
                # Check for custom accounts that will lose credentials
                $customAccountServices = New-Object System.Collections.Generic.List[object]
                foreach ($svc in $servicesList) {
                    $svcName = $svc.Name
                    $account = if ($null -ne $svc.UserAccount) { $svc.UserAccount.ToString().Trim() } else { "" }

                    $isExported = $exported.Contains($svcName)
                    $isCustomAccount = (-not [string]::IsNullOrEmpty($account)) -and
                                       (-not $script:runnableServiceAccounts.Contains($account)) -and
                                       (-not $account.StartsWith('NT SERVICE\', [System.StringComparison]::OrdinalIgnoreCase)) -and
                                       (-not $account.StartsWith('IIS APPPOOL\', [System.StringComparison]::OrdinalIgnoreCase)) -and
                                       (-not $account.TrimEnd().EndsWith('$'))

                    if ($isExported -and $isCustomAccount) {
                        $customAccountServices.Add($svc)
                    }
                }

                if ($customAccountServices.Count -gt 0) {
                    Write-Host "`nWARNING: $($customAccountServices.Count) of $($exported.Count) service(s) use a custom logon account; their passwords are NOT in the archive, and the account name is kept only for a local account with a blank password. Both are deleted from the database upon uninstallation (re-enter them manually after restore):" -ForegroundColor Yellow

                    $affectedTable = New-Object System.Collections.Generic.List[object]
                    foreach ($svc in $customAccountServices) {
                        $affObj = New-Object PSObject
                        $affObj | Add-Member -MemberType NoteProperty -Name "Service Name" -Value $svc.Name
                        $affObj | Add-Member -MemberType NoteProperty -Name "User Account" -Value $svc.UserAccount
                        $affectedTable.Add($affObj)
                    }

                    $affectedTable | Format-Table -AutoSize | Out-String | Write-Host
                }

                Write-Host "`nUninstalling successfully exported service(s) from SCM and database..." -ForegroundColor Cyan

                foreach ($serviceName in $exported) {
                    Write-Host "Uninstalling service '$serviceName'..." -ForegroundColor Yellow
                    try {
                        Uninstall-ServyService -Name $serviceName -ErrorAction Stop
                    }
                    catch {
                        Write-Host "  FAILED to uninstall '$serviceName': $($_.Exception.Message)" -ForegroundColor Red

                        # PowerShell 2.0 compatible property assignment for error array
                        $errObj = New-Object PSObject
                        $errObj | Add-Member -MemberType NoteProperty -Name "Service" -Value $serviceName
                        $errObj | Add-Member -MemberType NoteProperty -Name "Reason" -Value "Uninstall failed: $($_.Exception.Message)"
                        $failed.Add($errObj)
                    }
                }
            }
        }

        # Display completion status and critical security warning
        Write-Host "`nServy configuration dump completed!" -ForegroundColor Green
        Write-Host "Successfully exported $($exported.Count) of $($serviceNames.Count) service(s)." -ForegroundColor Cyan
        Write-Host "Dump location: $resolvedArchivePath" -ForegroundColor Cyan

        if ($failed.Count -gt 0) {
            Write-Host "`nThe following service(s) encountered errors during export or uninstallation:" -ForegroundColor Red
            $failed | Format-Table -AutoSize | Out-String | Write-Host
        }

        Write-Host @"

================================================================================
CRITICAL SECURITY WARNING:
================================================================================
The generated dump archive contains highly sensitive information!
- Service execution parameters, environment variables, and startup arguments
  are stored in unencrypted plain-text within the exported XML files.
- Protect this file accordingly and restrict access to authorized admins.

NOTE ON SERVICE RESTORATION:
- Service logon Passwords, and the Usernames of accounts that need one, are
  NOT exported for security reasons.
- Passwordless accounts (LocalService, NetworkService, NT SERVICE\...,
  IIS APPPOOL\..., gMSA) are exported and restored as they are. A local account
  with a blank password is exported too, and restored only when the target
  machine has LimitBlankPasswordUse = 0 (not recommended). Restoring this
  backup via Servy-Restore.ps1, servy-cli, or Servy Manager sets every other
  service logon account to 'LocalSystem', except on a service that already
  exists on the target machine with a stored account and password, which are
  kept.
- You must manually re-enter Logon Usernames and Passwords for any reset
  services that require specific custom service runner accounts with a password.
================================================================================
"@ -ForegroundColor Yellow

        if ($failed.Count -gt 0) {
            exit 7    # Archive generated successfully, but incomplete/partial errors occurred
        }
    }
    catch {
        Write-Host "`nServy configuration dump FAILED: $_" -ForegroundColor Red
        exit 4
    }
    finally {
        # Clean up temporary staging directory and XML files with explicit failure reporting
        if (Test-Path -Path $tempStagingDir) {
            Remove-Item -Path $tempStagingDir -Recurse -Force -ErrorAction SilentlyContinue -WhatIf:$false

            if (Test-Path -Path $tempStagingDir) {
                Write-Host @"

================================================================================
WARNING: STAGING CLEANUP FAILURE DETECTED
================================================================================
The temporary staging directory could not be fully removed:
  $tempStagingDir

It contains UNENCRYPTED PLAIN-TEXT service configurations.
Please delete this directory manually to prevent credential/config leaks.
================================================================================
"@ -ForegroundColor Red
            }
        }
    }
}
finally {
    # If parent directory was created during execution but dump failed before creating archive, clean up orphaned folders bottom-up
    if ($null -ne $createdParentPath -and (Test-Path -Path $createdParentPath) -and -not (Test-Path -Path $resolvedArchivePath)) {
        $dir = $createdParentPath
        while ($null -ne $dir -and $dir -ne $createdRootBoundary -and (Test-Path -Path $dir)) {
            $items = Get-ChildItem -Path $dir -ErrorAction SilentlyContinue
            if ($null -ne $items -and @($items).Count -gt 0) { break }
            Remove-Item -Path $dir -Force -ErrorAction SilentlyContinue -WhatIf:$false
            $dir = [System.IO.Path]::GetDirectoryName($dir)
        }
    }

    # Restore original console output encoding if altered
    if ($null -ne $previousOutputEncoding) {
        if ($PSVersionTable.PSVersion.Major -ge 3) {
            try { [Console]::OutputEncoding = $previousOutputEncoding } catch { }
        }
        else {
            try { $OutputEncoding = $previousOutputEncoding } catch { }
        }
    }
}
