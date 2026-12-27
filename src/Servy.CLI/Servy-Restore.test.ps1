#Requires -Version 2.0

<#
.SYNOPSIS
    Unit test harness for Servy-Restore.ps1 helper functions on net48 branch.

.DESCRIPTION
    Tests path resolution, sidecar expected hash extraction, and archive entry validation guards
    (flat archive enforcement, path traversal defense, XML extension verification, and duplicate entry detection).
    Also tests the Import-ServyServiceConfig parameters built for each configuration, including -SkipPathValidation.
#>

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# Resolve script directory safely across PowerShell 2.0 ($MyInvocation) and PowerShell 3.0+ ($PSScriptRoot)
if ($PSVersionTable.PSVersion.Major -ge 3) {
    $scriptDir = $PSScriptRoot
}
else {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
}

# Dot-source test harness shared utilities
$testCommonPath = Join-Path $scriptDir 'TestCommon.ps1'
if (-not (Test-Path -Path $testCommonPath)) {
    Write-Host "FAILED: Could not find TestCommon.ps1 at '$testCommonPath'." -ForegroundColor Red
    exit 1
}
. $testCommonPath

# Dot-source Servy-Restore.ps1 to load its helper functions without executing the main script body.
# Pass dummy string for mandatory parameter to satisfy [ValidateNotNullOrEmpty()].
$scriptPath = Join-Path $scriptDir 'Servy-Restore.ps1'
if (-not (Test-Path -Path $scriptPath)) {
    Write-Host "FAILED: Could not find Servy-Restore.ps1 at '$scriptPath'." -ForegroundColor Red
    exit 1
}
try {
    . $scriptPath -DumpArchivePath "dummy"
}
catch {
    Write-Host "FAILED to dot-source Servy-Restore.ps1: $_" -ForegroundColor Red
    exit 1
}

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Servy-Restore.ps1 Tests (net48)            " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

# --- 1. Dump Path Resolution Tests ---
Write-Host "1. Testing Resolve-ServyRestoreDumpPath..." -ForegroundColor Yellow

$path1 = Resolve-ServyRestoreDumpPath -DumpArchivePath "C:\Backups\Servy_Dump.zip"
Assert-Equal "Absolute path resolution without PSCmdlet" $path1 "C:\Backups\Servy_Dump.zip"

$expectedRelativePath = Join-Path (Get-Location).ProviderPath "Servy_Dump.zip"
$path2 = Resolve-ServyRestoreDumpPath -DumpArchivePath "Servy_Dump.zip"
Assert-Equal "Relative path resolves against PowerShell location without PSCmdlet" $path2 $expectedRelativePath

# Verify production $PSCmdlet context path resolution via CmdletBinding wrapper
function Test-ResolveWithCmdletContext {
    [CmdletBinding()]
    param([string]$Path)

    return Resolve-ServyRestoreDumpPath -DumpArchivePath $Path -PSCmdletContext $PSCmdlet
}

$path3 = Test-ResolveWithCmdletContext -Path "Servy_Dump.zip"
Assert-Equal "Relative path resolves via PSCmdletContext" $path3 $expectedRelativePath

# A relative path follows the PowerShell location, not the process working directory (#6198)
# Arrange
Push-Location -Path ([System.IO.Path]::GetTempPath())
try {
    $expectedMovedPath = Join-Path (Get-Location).ProviderPath "Servy_Dump.zip"

    # Act
    $movedFallback = Resolve-ServyRestoreDumpPath -DumpArchivePath "Servy_Dump.zip"
    $movedCmdlet   = Test-ResolveWithCmdletContext -Path "Servy_Dump.zip"
}
finally {
    Pop-Location
}

# Assert
Assert-Equal "Relative path follows Set-Location without PSCmdlet" $movedFallback $expectedMovedPath
Assert-Equal "Relative path follows Set-Location via PSCmdletContext" $movedCmdlet $expectedMovedPath

# --- 2. Sidecar Expected Hash Extraction Tests ---
Write-Host "`n2. Testing Get-ServySidecarExpectedHash..." -ForegroundColor Yellow

$sidecarContent = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855 *Servy_Dump.zip`n"
$hash1 = Get-ServySidecarExpectedHash -SidecarText $sidecarContent
Assert-Equal "Extracts hash from sidecar text" $hash1 "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855"

$hash2 = Get-ServySidecarExpectedHash -SidecarText "   ABCD1234EF   somefile.zip"
Assert-Equal "Trims leading whitespace and extracts hash" $hash2 "ABCD1234EF"

Assert-True "Whitespace-only sidecar yields null" ($null -eq (Get-ServySidecarExpectedHash -SidecarText "   `t`n"))

# Arrange, Act & Assert
Assert-True "Empty sidecar yields null" ($null -eq (Get-ServySidecarExpectedHash -SidecarText ""))

# --- 3. Archive Entry Security & Validation Guard Tests ---
Write-Host "`n3. Testing Test-ServyDumpArchiveEntry..." -ForegroundColor Yellow

$rootPath = [System.IO.Path]::GetFullPath("C:\Temp\ServyRestore_Staging\")
$seenEntries = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)

# Test 3.1: Directory entry (empty Name)
$e1 = Test-ServyDumpArchiveEntry -EntryName "" -EntryFullName "subfolder/" -RootPath $rootPath -SeenEntryNames $seenEntries
Assert-True "Directory entry skipped safely" ($e1.IsValid -and $e1.IsDirectory)

# Test 3.2: Valid XML entry
$e2 = Test-ServyDumpArchiveEntry -EntryName "MyService.xml" -EntryFullName "MyService.xml" -RootPath $rootPath -SeenEntryNames $seenEntries
Assert-Equal "Valid flat XML entry maps into the staging root" $e2.TargetPath ([System.IO.Path]::Combine($rootPath, "MyService.xml"))

# Test 3.3: Non-flat entry (subdirectory)
$e3 = Test-ServyDumpArchiveEntry -EntryName "MyService.xml" -EntryFullName "folder/MyService.xml" -RootPath $rootPath -SeenEntryNames $seenEntries
Assert-True "Non-flat archive entry rejected" (-not $e3.IsValid -and $e3.ErrorMessage.Contains("contains subdirectories"))

# Test 3.4: Duplicate entry detection
$e4 = Test-ServyDumpArchiveEntry -EntryName "MyService.xml" -EntryFullName "MyService.xml" -RootPath $rootPath -SeenEntryNames $seenEntries
Assert-True "Duplicate archive entry rejected" (-not $e4.IsValid -and $e4.ErrorMessage.Contains("duplicate entry"))

# Test 3.5: Path traversal attack
$seenEntries2 = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$e5 = Test-ServyDumpArchiveEntry -EntryName "..\..\Evil.xml" -EntryFullName "..\..\Evil.xml" -RootPath $rootPath -SeenEntryNames $seenEntries2
Assert-True "Path traversal entry rejected" (-not $e5.IsValid -and $e5.ErrorMessage.Contains("outside staging directory"))

# Test 3.6: Non-XML file extension
$seenEntries3 = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$e6 = Test-ServyDumpArchiveEntry -EntryName "Malware.exe" -EntryFullName "Malware.exe" -RootPath $rootPath -SeenEntryNames $seenEntries3
Assert-True "Non-XML archive entry rejected" (-not $e6.IsValid -and $e6.ErrorMessage.Contains("not an XML configuration file"))

# Test 3.7: Absolute-path entry
$seenEntries4 = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$e7 = Test-ServyDumpArchiveEntry -EntryName "C:\evil.xml" -EntryFullName "C:\evil.xml" -RootPath $rootPath -SeenEntryNames $seenEntries4
Assert-True "Absolute-path archive entry rejected" (-not $e7.IsValid -and $e7.ErrorMessage.Contains("outside staging directory"))

# Test 3.8: Upper-case extension
# Arrange
$seenEntries5 = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
# Act
$e8 = Test-ServyDumpArchiveEntry -EntryName "MyService.XML" -EntryFullName "MyService.XML" -RootPath $rootPath -SeenEntryNames $seenEntries5
# Assert
Assert-True "Upper-case .XML extension accepted" ($e8.IsValid -and -not $e8.IsDirectory -and $null -eq $e8.ErrorMessage)

# --- 4. Import Parameter Tests (#8462) ---
Write-Host "`n4. Testing New-ServyRestoreImportParams..." -ForegroundColor Yellow

# Test 4.1: Default restore imports with strict path validation
# Arrange
$xmlPath = "C:\Restore\MyService.xml"
# Act
$p1 = New-ServyRestoreImportParams -Path $xmlPath
# Assert
Assert-Equal "Default import parameters are the XML type and the path only" (@($p1.Keys | Sort-Object)) @('ConfigFileType', 'Path')
Assert-True "Default import parameters carry the XML type and the file path" ($p1['ConfigFileType'] -eq 'xml' -and $p1['Path'] -eq $xmlPath)

# Test 4.2: -SkipPathValidation and -Install are both handed to Import-ServyServiceConfig
# Arrange & Act
$p2 = New-ServyRestoreImportParams -Path $xmlPath -Install -SkipPathValidation
# Assert
Assert-Equal "-Install -SkipPathValidation add both keys" (@($p2.Keys | Sort-Object)) @('ConfigFileType', 'Install', 'Path', 'SkipPathValidation')
Assert-True "-SkipPathValidation sets SkipPathValidation to true" ($p2['SkipPathValidation'] -eq $true -and $p2['Install'] -eq $true)

# Test 4.3: -Install alone keeps strict path validation
# Arrange & Act
$p3 = New-ServyRestoreImportParams -Path $xmlPath -Install
# Assert
Assert-Equal "-Install alone adds Install but not SkipPathValidation" (@($p3.Keys | Sort-Object)) @('ConfigFileType', 'Install', 'Path')

# Test 4.4: -SkipPathValidation alone does not install
# Arrange & Act
$p4 = New-ServyRestoreImportParams -Path $xmlPath -SkipPathValidation
# Assert
Assert-Equal "-SkipPathValidation alone adds SkipPathValidation but not Install" (@($p4.Keys | Sort-Object)) @('ConfigFileType', 'Path', 'SkipPathValidation')

# Test 4.5: Every key is a real Import-ServyServiceConfig parameter, so the splat cannot half-bind
# Arrange: load Servy.psm1 and read the parameter names of Import-ServyServiceConfig (PowerShell 2.0 has no syntax tree API)
$modulePath = Join-Path (Split-Path -Parent $scriptPath) 'Servy.psm1'
Import-Module -Name $modulePath -Force -ErrorAction Stop
$importParameters = @((Get-Command -Name Import-ServyServiceConfig -ErrorAction Stop).Parameters.Keys)
# Act
$unknownKeys = @($p2.Keys | Where-Object { $importParameters -notcontains $_ })
# Assert
Assert-True "Import-ServyServiceConfig was found in Servy.psm1 with its parameters" ($importParameters -contains 'Path' -and $importParameters -contains 'SkipPathValidation')
Assert-Equal "Every restore import key binds to an Import-ServyServiceConfig parameter" $unknownKeys.Count 0

# --- 5. Dump Path Check Of The Script Itself ---
# The script body needs an elevated Windows session, which the CI runners have
$isElevatedWindows = $false
if ($env:OS -eq 'Windows_NT') {
    $testPrincipal = New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())
    $isElevatedWindows = $testPrincipal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
}
if ($isElevatedWindows) {
    Write-Host "`n5. Testing the dump path check of Servy-Restore.ps1..." -ForegroundColor Yellow

    # Arrange: a folder, which Servy-Dump.ps1 accepts as a destination but which is no archive
    $folderPath = [System.IO.Path]::GetTempPath().TrimEnd('\')

    # Act
    & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $scriptPath -DumpArchivePath $folderPath | Out-Null

    # Assert
    Assert-Equal "A folder as the dump path exits with code 3" $LASTEXITCODE 3
}
else {
    Write-Host "`n5. Skipped: the dump path check needs an elevated Windows session." -ForegroundColor Yellow
}

Invoke-TestSummary
