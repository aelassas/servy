#Requires -Version 5.1
<#
.SYNOPSIS
    Unit test runner for setup/taskschd/Import-ServyDependencies.ps1.

.DESCRIPTION
    The notification scripts dot-source Import-ServyDependencies.ps1. When a dependency is missing it must
    write one Warning-level 3104 entry (the #3160 / #4038 loop guard) and stop the CALLER with a terminating
    error. An 'exit' would end only the dot-sourced script and the caller would run on (#8490).
    The suite also pins that present dependencies load into the caller (a .ps1 is dot-sourced, a .psm1 is
    imported), that an event log failure falls back to the error stream, and the caller-contract guards (#8491).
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

    # ----------------------------------------------------
    # Test 3: present dependencies load into the caller - a .ps1 is dot-sourced, a .psm1 is imported
    # ----------------------------------------------------
    # Arrange: one .ps1 and one .psm1 dependency, each defining a function, and an empty event log record
    Set-Content -LiteralPath (Join-Path $tempDir "Dep-Script.ps1") -Value 'function Get-DepScriptValue { "from-ps1" }' -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $tempDir "Dep-Module.psm1") -Value 'function Get-DepModuleValue { "from-psm1" }' -Encoding UTF8
    $eventLogWrites.Clear()
    $loadedScope = {
        $scriptDir = $tempDir
        $EVENT_ID_DEPENDENCY_ERROR = 3104
        $RequiredDependencies = @("Dep-Script.ps1", "Dep-Module.psm1")
        . $importPath
        @((Get-DepScriptValue), (Get-DepModuleValue))
    }

    # Act
    $values = @(& $loadedScope)

    # Assert: both functions were callable from the caller's scope and no event log entry was written
    if ($values.Count -ne 2 -or $values[0] -ne "from-ps1" -or $values[1] -ne "from-psm1") {
        Write-Host "FAIL: present dependencies were not loaded into the caller; got: $($values -join ', ')" -ForegroundColor Red
        exit 1
    }
    if ($eventLogWrites.Count -ne 0) {
        Write-Host "FAIL: a successful import wrote $($eventLogWrites.Count) event log entries." -ForegroundColor Red
        exit 1
    }
    Remove-Module Dep-Module -ErrorAction SilentlyContinue
    Write-Host "  [OK] A .ps1 dependency is dot-sourced and a .psm1 dependency is imported into the caller." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 4: when the event log write fails, the message still goes to the error stream and the caller still stops
    # ----------------------------------------------------
    # Arrange: a Write-EventLog stub that throws, as it does when the 'Servy' source is not registered
    function Write-EventLog {
        [CmdletBinding()]
        param($LogName, $Source, $EventId, $EntryType, $Message)
        throw "The source 'Servy' does not exist."
    }
    $fallbackScope = {
        $ErrorActionPreference = "Continue"
        $scriptDir = $tempDir
        $EVENT_ID_DEPENDENCY_ERROR = 3104
        $RequiredDependencies = @("Missing-Dependency.psm1")
        . $importPath
        $script:callerContinued = $true
    }
    $script:callerContinued = $false
    $thrown = $null
    $fallbackErrors = @()

    # Act
    try {
        & $fallbackScope 2>&1 | ForEach-Object { if ($_ -is [System.Management.Automation.ErrorRecord]) { $fallbackErrors += $_ } }
    }
    catch {
        $thrown = $_
    }

    # Assert: the fallback wrote the message as a non-terminating error, then the throw still stopped the caller
    if ($null -eq $thrown -or $thrown.Exception.Message -notmatch "Missing-Dependency\.psm1") {
        Write-Host "FAIL: the event log fallback path did not raise a terminating error naming the file." -ForegroundColor Red
        exit 1
    }
    if ($script:callerContinued) {
        Write-Host "FAIL: the caller ran on after the event log fallback path." -ForegroundColor Red
        exit 1
    }
    if (@($fallbackErrors | Where-Object { "$_" -match "Missing-Dependency\.psm1" }).Count -ne 1) {
        Write-Host "FAIL: expected the event log fallback to write the message to the error stream once, got $(@($fallbackErrors).Count) error record(s)." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] An event log failure falls back to the error stream and still stops the caller." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 5: each missing caller-scope variable is refused with a message naming it
    # ----------------------------------------------------
    # Arrange: three callers, each leaving out one of the three required variables
    $contractCases = @(
        @{ Name = 'RequiredDependencies';      Block = { $scriptDir = $tempDir; $EVENT_ID_DEPENDENCY_ERROR = 3104; $RequiredDependencies = @(); . $importPath } },
        @{ Name = 'scriptDir';                 Block = { $scriptDir = ' '; $EVENT_ID_DEPENDENCY_ERROR = 3104; $RequiredDependencies = @("X.ps1"); . $importPath } },
        @{ Name = 'EVENT_ID_DEPENDENCY_ERROR'; Block = { $scriptDir = $tempDir; $EVENT_ID_DEPENDENCY_ERROR = 0; $RequiredDependencies = @("X.ps1"); . $importPath } }
    )
    foreach ($case in $contractCases) {
        $thrown = $null

        # Act
        try { & $case.Block } catch { $thrown = $_ }

        # Assert: the guard threw, and its message names the variable the caller left out
        if ($null -eq $thrown -or $thrown.Exception.Message -notmatch ('\$' + $case.Name + ' before dot-sourcing')) {
            Write-Host "FAIL: a caller without `$$($case.Name) was not refused with a message naming it." -ForegroundColor Red
            exit 1
        }
    }
    Write-Host "  [OK] Each missing caller-scope variable is refused by name." -ForegroundColor Gray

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
