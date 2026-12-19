#Requires -Version 5.1
<#
.SYNOPSIS
    Unit test runner for setup/taskschd/Import-ServyDependencies.ps1.

.DESCRIPTION
    The notification scripts dot-source Import-ServyDependencies.ps1. When a dependency is missing it must
    write one Warning-level 3104 entry (the #3160 / #4038 loop guard) and stop the CALLER with a terminating
    error. An 'exit' would end only the dot-sourced script and the caller would run on (#8490).
#>

$ErrorActionPreference = "Stop"
$scriptDir = $PSScriptRoot
$importPath = Join-Path $scriptDir "Import-ServyDependencies.ps1"

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Import-ServyDependencies.ps1 Tests         " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

if (-not (Test-Path -LiteralPath $importPath)) {
    Write-Host "FAIL: Import-ServyDependencies.ps1 was not found at path: $importPath" -ForegroundColor Red
    exit 1
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) "ServyImportDepsTests_$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    # ----------------------------------------------------
    # Test 1: a missing dependency throws into the caller and writes exactly one Warning 3104 entry
    # ----------------------------------------------------
    # Arrange: the three caller-scope variables, a dependency that does not exist, and a Write-EventLog stub
    $eventLogWrites = New-Object System.Collections.Generic.List[object]
    function Write-EventLog {
        [CmdletBinding()]
        param($LogName, $Source, $EventId, $EntryType, $Message)
        $eventLogWrites.Add([pscustomobject]@{ LogName = $LogName; Source = $Source; EventId = $EventId; EntryType = $EntryType })
    }
    $callerScope = {
        $scriptDir = $tempDir
        $EVENT_ID_DEPENDENCY_ERROR = 3104
        $RequiredDependencies = @("Missing-Dependency.psm1")
        . $importPath
        $script:callerContinued = $true
    }
    $script:callerContinued = $false
    $thrown = $null

    # Act
    try {
        & $callerScope
    }
    catch {
        $thrown = $_
    }

    # Assert: a terminating error reached the caller, the caller stopped, and the loop guard wrote one Warning entry
    if ($null -eq $thrown -or $thrown.Exception.Message -notmatch "Missing-Dependency\.psm1") {
        Write-Host "FAIL: a missing dependency did not raise a terminating error naming the file in the caller." -ForegroundColor Red
        exit 1
    }
    if ($script:callerContinued) {
        Write-Host "FAIL: the caller ran on past the dot-source after a missing dependency." -ForegroundColor Red
        exit 1
    }
    $matching = @($eventLogWrites | Where-Object { $_.LogName -eq "Application" -and $_.Source -eq "Servy" -and $_.EventId -eq 3104 -and $_.EntryType -eq "Warning" })
    if ($eventLogWrites.Count -ne 1 -or $matching.Count -ne 1) {
        Write-Host "FAIL: expected exactly one Application/Servy/3104/Warning event log write, got $($eventLogWrites.Count) write(s), $($matching.Count) matching." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] A missing dependency throws into the caller and writes one Warning 3104 entry." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 2: a caller run with -File stops at the dot-source and exits non-zero
    # ----------------------------------------------------
    # Arrange: a caller script shaped like ServyFailureEmail.ps1, run by the same PowerShell host as this suite
    $callerPath = Join-Path $tempDir "Caller.ps1"
    $callerText = @(
        '$scriptDir = $PSScriptRoot'
        '$EVENT_ID_DEPENDENCY_ERROR = 3104'
        'function Write-EventLog { [CmdletBinding()] param($LogName, $Source, $EventId, $EntryType, $Message) }'
        '$RequiredDependencies = @("Missing-Dependency.psm1")'
        ". '$($importPath.Replace("'", "''"))'"
        'Write-Output "CALLER CONTINUED"'
    ) -join [Environment]::NewLine
    Set-Content -LiteralPath $callerPath -Value $callerText -Encoding UTF8
    $hostPath = (Get-Process -Id $PID).Path

    # Act
    $output = & $hostPath -NoProfile -NonInteractive -File $callerPath 2>&1 | Out-String
    $exitCode = $LASTEXITCODE

    # Assert: the run ended with a failure exit code and never reached the statement after the dot-source
    if ($exitCode -eq 0 -or $output -match "CALLER CONTINUED") {
        Write-Host "FAIL: the -File caller exited $exitCode after a missing dependency; expected a non-zero exit before 'CALLER CONTINUED'. Output: $output" -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] A -File caller stops at the dot-source and exits $exitCode." -ForegroundColor Gray

    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "SUCCESS: Import-ServyDependencies.ps1 validated successfully!" -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan
}
catch {
    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "FAIL: Unexpected error during execution: $_" -ForegroundColor Red
    Write-Host "====================================================" -ForegroundColor Cyan
    exit 1
}
finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
