#requires -Version 5.1
<#
.SYNOPSIS
    Unit test runner for setup/taskschd/Servy-Watermark.psm1 module.
#>

$ErrorActionPreference = "Stop"
$scriptDir = $PSScriptRoot
$modulePath = Join-Path $scriptDir "Servy-Watermark.psm1"

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Servy-Watermark.psm1 Tests                 " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

if (-not (Test-Path -LiteralPath $modulePath)) {
    Write-Host "FAIL: Servy-Watermark.psm1 was not found at path: $modulePath" -ForegroundColor Red
    exit 1
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) "ServyWatermarkTests_$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    # Import target module
    Import-Module $modulePath -Force -ErrorAction Stop
    Write-Host "  [OK] Successfully imported Servy-Watermark module." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 1: ConvertFrom-WatermarkString & Read-Watermark
    # ----------------------------------------------------
    $testDate = [DateTime]::UtcNow
    $isoString = $testDate.ToString("o")
    $parsedDate = ConvertFrom-WatermarkString -Value $isoString

    if ($null -eq $parsedDate -or [Math]::Abs(($parsedDate - $testDate).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: ConvertFrom-WatermarkString failed to roundtrip UTC DateTime. Expected '$isoString', got '$parsedDate'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] ConvertFrom-WatermarkString correctly parses ISO-8601 strings." -ForegroundColor Gray

    $timestampFile = Join-Path $tempDir "watermark.txt"
    Set-Content -Path $timestampFile -Value $isoString -Encoding UTF8
    $readResult = Read-Watermark -TimestampFile $timestampFile

    if ($null -eq $readResult -or [Math]::Abs(($readResult - $testDate).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: Read-Watermark failed to read expected timestamp from file." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Read-Watermark reads existing valid watermark file." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 2: ConvertFrom-ServyEventMessage
    # ----------------------------------------------------
    $rawMsg = "[MyTestService] Service crashed unexpectedly.`nStack trace line 1"
    $parsedMsg = ConvertFrom-ServyEventMessage -Message $rawMsg

    if ($parsedMsg.ServiceName -ne "MyTestService" -or $parsedMsg.LogText -notmatch "Service crashed unexpectedly") {
        Write-Host "FAIL: ConvertFrom-ServyEventMessage failed to parse service name or log text." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] ConvertFrom-ServyEventMessage parses bracketed service message format." -ForegroundColor Gray

    $rawMsg = "[MyTestService] [EventID: 3003] Service crashed unexpectedly.`nStack trace line 1"
    $parsedMsg = ConvertFrom-ServyEventMessage -Message $rawMsg

    if ($parsedMsg.ServiceName -ne "MyTestService" -or $parsedMsg.LogText -ne $rawMsg) {
        Write-Host "FAIL: ConvertFrom-ServyEventMessage failed to parse service name or retain complete log text." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] ConvertFrom-ServyEventMessage parses service name and retains full bracketed message body." -ForegroundColor Gray

    $unbracketedMsg = "General error without service header"
    $parsedUnbracketed = ConvertFrom-ServyEventMessage -Message $unbracketedMsg

    if ($parsedUnbracketed.ServiceName -ne "Unknown Service" -or $parsedUnbracketed.LogText -ne $unbracketedMsg) {
        Write-Host "FAIL: ConvertFrom-ServyEventMessage fallback state failed." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] ConvertFrom-ServyEventMessage handles unbracketed fallback messages." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 3: Update-Watermark Basic Flow
    # ----------------------------------------------------
    # Arrange: a watermark file that holds an OLDER timestamp than the one being committed
    $olderTime = [DateTime]::UtcNow.AddMinutes(-10)
    $newerTime = $olderTime.AddMinutes(5)
    $advanceFile = Join-Path $tempDir "advance.txt"
    Set-Content -Path $advanceFile -Value $olderTime.ToString("o") -Encoding UTF8

    # Act
    Update-Watermark -TimestampFile $advanceFile -TimeCreated $newerTime -ScriptDir $tempDir
    $updatedVal = Read-Watermark -TimestampFile $advanceFile

    # Assert: the file now holds the NEWER timestamp (1 s tolerance for the ISO round-trip only)
    if ($null -eq $updatedVal -or [Math]::Abs(($updatedVal - $newerTime).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: Update-Watermark failed to advance the timestamp file. Expected '$($newerTime.ToString("o"))', got '$updatedVal'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Update-Watermark advances watermark file to new timestamp." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 4: Update-Watermark Race / Stale Write Prevention
    # ----------------------------------------------------
    # Scenario: File currently holds T2 (newer). A process attempts to commit T1 (older).
    # Arrange
    $t1 = $olderTime.AddMinutes(2)
    $t2 = $olderTime.AddMinutes(5)
    $staleFile = Join-Path $tempDir "stale.txt"
    Update-Watermark -TimestampFile $staleFile -TimeCreated $t2 -ScriptDir $tempDir
    $seeded = Read-Watermark -TimestampFile $staleFile
    if ($null -eq $seeded -or [Math]::Abs(($seeded - $t2).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: Update-Watermark did not seed the first-run watermark with T2." -ForegroundColor Red
        exit 1
    }

    # Act: attempt the stale write with T1 < T2
    Update-Watermark -TimestampFile $staleFile -TimeCreated $t1 -ScriptDir $tempDir
    $finalVal = Read-Watermark -TimestampFile $staleFile

    # Assert: T2 survives (the tolerance must stay far below the 3-minute T2-T1 gap)
    if ($null -eq $finalVal -or [Math]::Abs(($finalVal - $t2).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: Update-Watermark allowed a stale write ($t1) to overwrite a newer watermark ($t2)." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Update-Watermark guards against stale-write regressions." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 4b: Update-Watermark heals a corrupt watermark file
    # ----------------------------------------------------
    # Arrange
    $corruptFile = Join-Path $tempDir "corrupt.txt"
    Set-Content -Path $corruptFile -Value "not-a-timestamp" -Encoding UTF8
    $healTime = [DateTime]::UtcNow.AddMinutes(-3)

    # Act
    Update-Watermark -TimestampFile $corruptFile -TimeCreated $healTime -ScriptDir $tempDir
    $healed = Read-Watermark -TimestampFile $corruptFile

    # Assert
    if ($null -eq $healed -or [Math]::Abs(($healed - $healTime).TotalMilliseconds) -gt 1000) {
        Write-Host "FAIL: Update-Watermark did not overwrite a corrupt watermark file (got '$healed')." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Update-Watermark heals a corrupt watermark file." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 4c: Update-Watermark leaves no staging or backup file behind
    # ----------------------------------------------------
    # Arrange: an isolated directory, so files left by the earlier tests cannot mask or fake a leftover
    $cleanupDir = Join-Path $tempDir "cleanup"
    New-Item -ItemType Directory -Path $cleanupDir -Force | Out-Null
    $cleanupFile = Join-Path $cleanupDir "watermark.txt"
    $cleanupBase = [DateTime]::UtcNow.AddMinutes(-10)

    # Act: a first-run write (File.Move), an advance (File.Replace with a backup) and a stale write (staging discarded)
    Update-Watermark -TimestampFile $cleanupFile -TimeCreated $cleanupBase -ScriptDir $cleanupDir
    Update-Watermark -TimestampFile $cleanupFile -TimeCreated $cleanupBase.AddMinutes(5) -ScriptDir $cleanupDir
    Update-Watermark -TimestampFile $cleanupFile -TimeCreated $cleanupBase.AddMinutes(1) -ScriptDir $cleanupDir
    $leftNames = @(Get-ChildItem -LiteralPath $cleanupDir -Force | ForEach-Object { $_.Name })

    # Assert: only the watermark itself remains
    if ($leftNames.Count -ne 1 -or $leftNames[0] -ne "watermark.txt") {
        Write-Host "FAIL: Update-Watermark left staging or backup files behind: '$($leftNames -join ', ')'; expected only 'watermark.txt'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Update-Watermark removes its staging and backup files." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 4d: Update-Watermark gives up after its retries and records the lost update locally only
    # ----------------------------------------------------
    # Arrange: a watermark held open with FileShare.None, so every attempt to read it fails with an
    # IOException, and a global Write-EventLog stub that records any write to the Application log
    $lostDir = Join-Path $tempDir "lost"
    New-Item -ItemType Directory -Path $lostDir -Force | Out-Null
    $lostFile = Join-Path $lostDir "watermark.txt"
    $lostBase = [DateTime]::UtcNow.AddMinutes(-10)
    Update-Watermark -TimestampFile $lostFile -TimeCreated $lostBase -ScriptDir $lostDir
    $global:WatermarkTestLostWrites = New-Object System.Collections.ArrayList
    function global:Write-EventLog {
        param($LogName, $Source, $EventId, $EntryType, $Message)
        [void]$global:WatermarkTestLostWrites.Add($Message)
    }
    $lock = [System.IO.File]::Open($lostFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)

    # Act
    $lostError = $null
    try {
        $lostWarnings = @(Update-Watermark -TimestampFile $lostFile -TimeCreated $lostBase.AddMinutes(5) -ScriptDir $lostDir 3>&1)
    } catch {
        $lostError = $_
    } finally {
        $lock.Dispose()
        Remove-Item -Path Function:\global:Write-EventLog
    }
    $lostLog = Join-Path $lostDir "ServyWatermarkErrors.log"
    $lostEntries = @(if (Test-Path -LiteralPath $lostLog) { Get-Content -LiteralPath $lostLog | Where-Object { $_ -match 'CRITICAL: Watermark update lost' } })
    $lostValue = Read-Watermark -TimestampFile $lostFile
    $lostNames = @(Get-ChildItem -LiteralPath $lostDir -Force | ForEach-Object { $_.Name } | Sort-Object)

    # Assert: no exception reaches the caller, the lost update is recorded once in ServyWatermarkErrors.log
    # and once on the console, nothing goes to the event log (#1533), and the watermark is unchanged
    if ($null -ne $lostError) { Write-Host "FAIL: Update-Watermark threw on a locked watermark file: $lostError" -ForegroundColor Red; exit 1 }
    if ($lostEntries.Count -ne 1) { Write-Host "FAIL: expected one 'CRITICAL: Watermark update lost' entry in ServyWatermarkErrors.log; found $($lostEntries.Count)." -ForegroundColor Red; exit 1 }
    if ($lostWarnings.Count -ne 1 -or "$($lostWarnings[0])" -notmatch '^ServyWatermark: CRITICAL: Watermark update lost') { Write-Host "FAIL: expected one console warning for the lost update; got $($lostWarnings.Count)." -ForegroundColor Red; exit 1 }
    if ($global:WatermarkTestLostWrites.Count -ne 0) { Write-Host "FAIL: Update-Watermark wrote $($global:WatermarkTestLostWrites.Count) event log entries for a lost update; expected none." -ForegroundColor Red; exit 1 }
    if ($null -eq $lostValue -or [Math]::Abs(($lostValue - $lostBase).TotalMilliseconds) -gt 1000) { Write-Host "FAIL: the locked watermark changed (got '$lostValue')." -ForegroundColor Red; exit 1 }
    if (($lostNames -join ',') -ne "ServyWatermarkErrors.log,watermark.txt") { Write-Host "FAIL: unexpected files after a lost update: '$($lostNames -join ', ')'." -ForegroundColor Red; exit 1 }
    Write-Host "  [OK] Update-Watermark records a lost update locally after its retries." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 5: Write-FallbackError & Fallback Logging
    # ----------------------------------------------------
    $fallbackMsg = "Test fallback logging message"
    Write-FallbackError -Message $fallbackMsg -ScriptDir $tempDir -FallbackFileName "CustomFallback.log"
    $customLogFile = Join-Path $tempDir "CustomFallback.log"

    if (-not (Test-Path $customLogFile) -or (Get-Content $customLogFile -Raw) -notmatch $fallbackMsg) {
        Write-Host "FAIL: Write-FallbackError did not write expected log entry to disk." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Write-FallbackError writes message to local fallback log." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 5b: Write-FallbackError reports at Warning level with event ID 3103, and on the console
    # ----------------------------------------------------
    # Arrange: a global Write-EventLog stub (the module resolves commands through the global scope),
    # recording each write instead of touching the real Application log
    $global:WatermarkTestFallbackWrites = New-Object System.Collections.ArrayList
    function global:Write-EventLog {
        param($LogName, $Source, $EventId, $EntryType, $Message)
        [void]$global:WatermarkTestFallbackWrites.Add([PSCustomObject]@{ LogName = $LogName; Source = $Source; EventId = $EventId; EntryType = $EntryType; Message = $Message })
    }
    $eventMsg = "Test fallback event message"

    # Act: capture the warning stream alongside the call
    $warnings = @(Write-FallbackError -Message $eventMsg -ScriptDir $tempDir -FallbackFileName "CustomFallback.log" 3>&1)
    Remove-Item -Path Function:\global:Write-EventLog

    # Assert: exactly one Warning-level (never Error, which re-triggers the Level 2 task subscription, #3160)
    # Application / Servy / 3103 entry carrying the message, and one console warning
    $w = $global:WatermarkTestFallbackWrites
    if ($w.Count -ne 1 -or $w[0].EntryType -ne 'Warning' -or $w[0].EventId -ne 3103 -or $w[0].LogName -ne 'Application' -or $w[0].Source -ne 'Servy' -or $w[0].Message -ne $eventMsg) {
        Write-Host "FAIL: Write-FallbackError wrote $($w.Count) event(s); expected one Application/Servy Warning entry with ID 3103 and the message." -ForegroundColor Red
        exit 1
    }
    if ($warnings.Count -ne 1 -or "$($warnings[0])" -ne "Servy Notification Error: $eventMsg") {
        Write-Host "FAIL: Write-FallbackError emitted $($warnings.Count) console warning(s); expected 'Servy Notification Error: $eventMsg'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Write-FallbackError writes one Warning-level 3103 event and one console warning." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 6: Get-EventsToProcess
    # ----------------------------------------------------
    # Arrange: stub returns events in a deliberately non-chronological order. The events travel
    # in a global because the stub scriptblock runs later, outside this scope, and cannot see local variables.
    $base = [DateTime]::UtcNow
    $global:WatermarkTestEvents = @(
        [PSCustomObject]@{ Message = "[Svc2] Error 2"; TimeCreated = $base.AddMinutes(-1) },
        [PSCustomObject]@{ Message = "ServyToast: Notification feedback loop"; TimeCreated = $base.AddMinutes(-2) },
        [PSCustomObject]@{ Message = "ServyFailureEmail: Notification feedback loop"; TimeCreated = $base.AddMinutes(-3) },
        [PSCustomObject]@{ Message = "Servy Notification Error: Notification feedback loop"; TimeCreated = $base.AddMinutes(-4) },
        [PSCustomObject]@{ Message = "[Svc1] Error 1"; TimeCreated = $base.AddMinutes(-5) }
    )
    # Forcefully overwrite the internal function definition inside the module's function drive
    $module = Get-Module Servy-Watermark
    & $module {
        Set-Item -Path "Function:\Get-ServyLastErrors" -Value {
            param(
                $LastProcessed,
                [int]$EventLogErrorId = 3103
            )
            return $global:WatermarkTestEvents
        }
    }

    # Act: normal run with a valid watermark
    $validWatermark = $base.AddMinutes(-10)
    $processedEvents = @(Get-EventsToProcess -ScriptDir $tempDir -LastProcessed $validWatermark)

    # Assert: both genuine events survive, the feedback event is dropped, oldest first
    $names = ($processedEvents | ForEach-Object { $_.Message }) -join '|'
    if ($names -ne "[Svc1] Error 1|[Svc2] Error 2") {
        Write-Host "FAIL: Get-EventsToProcess returned '$names'; expected '[Svc1] Error 1|[Svc2] Error 2' (feedback event dropped, chronological order)." -ForegroundColor Red
        exit 1
    }

    # Act: first run (no watermark)
    $firstRun = @(Get-EventsToProcess -ScriptDir $tempDir -LastProcessed $null)

    # Assert: only the newest valid event is returned
    if ($firstRun.Count -ne 1 -or $firstRun[0].Message -ne "[Svc2] Error 2") {
        Write-Host "FAIL: Get-EventsToProcess first run should return only '[Svc2] Error 2'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-EventsToProcess correctly pre-filters feedback loops and sorts events." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 7: Get-ServyLastErrors event-ID filter (#7539)
    # ----------------------------------------------------
    # Arrange: load the real query function into this scope and shadow Get-WinEvent with a stub that
    # returns Level 2 'Servy' events on both sides of each edge of the 3000-3199 error ranges.
    . (Join-Path $scriptDir "Get-ServyLastErrors.ps1")
    $global:WatermarkTestWinEvents = @(
        [PSCustomObject]@{ Id = 0;    Message = "[Svc] id 0";    TimeCreated = $base.AddMinutes(-8) },
        [PSCustomObject]@{ Id = 2999; Message = "[Svc] id 2999"; TimeCreated = $base.AddMinutes(-7) },
        [PSCustomObject]@{ Id = 3000; Message = "[Svc] id 3000"; TimeCreated = $base.AddMinutes(-6) },
        [PSCustomObject]@{ Id = 3001; Message = "[Svc] id 3001"; TimeCreated = $base.AddMinutes(-5) },
        [PSCustomObject]@{ Id = 3103; Message = "[Svc] id 3103"; TimeCreated = $base.AddMinutes(-4) },
        [PSCustomObject]@{ Id = 3199; Message = "[Svc] id 3199"; TimeCreated = $base.AddMinutes(-3) },
        [PSCustomObject]@{ Id = 3200; Message = "[Svc] id 3200"; TimeCreated = $base.AddMinutes(-2) },
        [PSCustomObject]@{ Id = 1;    Message = "[Svc] id 1";    TimeCreated = $base.AddMinutes(-1) }
    )
    function Get-WinEvent {
        [CmdletBinding()]
        param([hashtable]$FilterHashtable, [int]$MaxEvents)
        return $global:WatermarkTestWinEvents
    }

    # Act: a normal run (watermark set) and a first run (no watermark)
    $normalIds = (@(Get-ServyLastErrors -LastProcessed $base.AddMinutes(-10)) | ForEach-Object { $_.Id }) -join ','
    $firstRunIds = (@(Get-ServyLastErrors -LastProcessed $null) | ForEach-Object { $_.Id }) -join ','

    # Assert: only the IDs inside 3000-3199 are returned, on both paths
    if ($normalIds -ne "3000,3001,3103,3199" -or $firstRunIds -ne "3000,3001,3103,3199") {
        Write-Host "FAIL: Get-ServyLastErrors returned event IDs '$normalIds' (normal run) and '$firstRunIds' (first run); expected '3000,3001,3103,3199' for both." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-ServyLastErrors keeps only the Servy error event IDs (3000-3199)." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 7b: Get-ServyLastErrors drops the event the watermark already covers (#7884)
    # ----------------------------------------------------
    # Arrange: the event log's StartTime filter is inclusive, so the event the watermark was taken
    # from comes back on every run. The stub returns it (as local time, like a real event record),
    # one event a tick older and one a tick newer.
    $watermark = $base.AddMinutes(-5)
    $global:WatermarkTestWinEvents = @(
        [PSCustomObject]@{ Id = 3001; Message = "[Svc] one tick older";  TimeCreated = $watermark.AddTicks(-1).ToLocalTime() },
        [PSCustomObject]@{ Id = 3002; Message = "[Svc] at the watermark"; TimeCreated = $watermark.ToLocalTime() },
        [PSCustomObject]@{ Id = 3003; Message = "[Svc] one tick newer";  TimeCreated = $watermark.AddTicks(1).ToLocalTime() }
    )

    # Act
    $afterWatermarkIds = (@(Get-ServyLastErrors -LastProcessed $watermark) | ForEach-Object { $_.Id }) -join ','

    # Assert: only the strictly newer event is returned, so the last delivered one is not notified again
    if ($afterWatermarkIds -ne "3003") {
        Write-Host "FAIL: Get-ServyLastErrors returned event IDs '$afterWatermarkIds' for a watermark equal to event 3002; expected only '3003'." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-ServyLastErrors returns only events strictly newer than the watermark." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 7c: Get-ServyLastErrors asks the event log for Servy's Level 2 events only
    # ----------------------------------------------------
    # Arrange: a Get-WinEvent stub that records the query it receives instead of ignoring it
    $global:WatermarkTestWinEvents = @()
    $global:WatermarkTestQueries = New-Object System.Collections.ArrayList
    function Get-WinEvent {
        [CmdletBinding()]
        param([hashtable]$FilterHashtable, [int]$MaxEvents)
        [void]$global:WatermarkTestQueries.Add([PSCustomObject]@{ Filter = $FilterHashtable.Clone(); MaxEvents = $MaxEvents })
        return $global:WatermarkTestWinEvents
    }
    $queryWatermark = $base.AddMinutes(-10)

    # Act: a normal run (watermark set), then a first run (no watermark)
    $null = Get-ServyLastErrors -LastProcessed $queryWatermark
    $null = Get-ServyLastErrors -LastProcessed $null

    # Assert: both queries target the Application log, the 'Servy' provider and Level 2 (Error);
    # the normal run starts at the watermark and is unbounded, the first run is bounded to 20 events
    $normalQuery = $global:WatermarkTestQueries[0]
    $firstQuery  = $global:WatermarkTestQueries[1]
    foreach ($q in @($normalQuery, $firstQuery)) {
        if ($q.Filter.LogName -ne 'Application' -or $q.Filter.ProviderName -ne 'Servy' -or $q.Filter.Level -ne 2) {
            Write-Host "FAIL: Get-ServyLastErrors queried LogName='$($q.Filter.LogName)' ProviderName='$($q.Filter.ProviderName)' Level='$($q.Filter.Level)'; expected Application / Servy / 2." -ForegroundColor Red
            exit 1
        }
    }
    if ($normalQuery.Filter.StartTime -ne $queryWatermark.ToLocalTime() -or $normalQuery.MaxEvents -ne 0) {
        Write-Host "FAIL: the normal-run query used StartTime '$($normalQuery.Filter.StartTime)' and MaxEvents $($normalQuery.MaxEvents); expected the watermark as local time and no event bound." -ForegroundColor Red
        exit 1
    }
    if ($firstQuery.Filter.ContainsKey('StartTime') -or $firstQuery.MaxEvents -ne 20) {
        Write-Host "FAIL: the first-run query used StartTime '$($firstQuery.Filter.StartTime)' and MaxEvents $($firstQuery.MaxEvents); expected no StartTime and 20 events." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-ServyLastErrors queries only the Application log's Level 2 'Servy' events, bounded on a first run." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 7d: Get-ServyLastErrors treats "no matching events" as empty and rethrows any other query failure
    # ----------------------------------------------------
    # Arrange: a Get-WinEvent stub that fails the way the cmdlet does, and a Write-EventLog stub that records
    # the fallback warning instead of writing to the real Application log
    $global:WatermarkTestWinEventErrorId = 'NoMatchingEventsFound'
    function Get-WinEvent {
        [CmdletBinding()]
        param([hashtable]$FilterHashtable, [int]$MaxEvents)
        Write-Error -Message "No events were found that match the specified selection criteria." -ErrorId $global:WatermarkTestWinEventErrorId
    }
    $global:WatermarkTestEventLogWrites = New-Object System.Collections.ArrayList
    function Write-EventLog {
        param($LogName, $Source, $EventId, $EntryType, $Message)
        [void]$global:WatermarkTestEventLogWrites.Add([PSCustomObject]@{ EventId = $EventId; EntryType = $EntryType })
    }

    # Act: an empty result, then a genuine query failure
    $emptyResult = @(Get-ServyLastErrors -LastProcessed $base.AddMinutes(-10))
    $global:WatermarkTestWinEventErrorId = 'AccessDenied'
    $queryError = $null
    try { $null = Get-ServyLastErrors -LastProcessed $base.AddMinutes(-10) } catch { $queryError = $_ }

    # Assert: "no matching events" is an empty result with no warning; any other failure is logged at
    # Warning with the 3103 event ID and rethrown to the caller
    if ($emptyResult.Count -ne 0) {
        Write-Host "FAIL: Get-ServyLastErrors returned $($emptyResult.Count) events when Get-WinEvent reported NoMatchingEventsFound; expected none." -ForegroundColor Red
        exit 1
    }
    if ($null -eq $queryError -or "$queryError" -notmatch 'Failed to query Windows event log') {
        Write-Host "FAIL: Get-ServyLastErrors did not rethrow a non-empty-result query failure (got '$queryError')." -ForegroundColor Red
        exit 1
    }
    if ($global:WatermarkTestEventLogWrites.Count -ne 1 -or $global:WatermarkTestEventLogWrites[0].EntryType -ne 'Warning' -or $global:WatermarkTestEventLogWrites[0].EventId -ne 3103) {
        Write-Host "FAIL: expected exactly one Warning-level event 3103 for the query failure and none for the empty result; got $($global:WatermarkTestEventLogWrites.Count)." -ForegroundColor Red
        exit 1
    }
    Remove-Item -Path Function:\Write-EventLog
    Write-Host "  [OK] Get-ServyLastErrors returns no events on NoMatchingEventsFound and rethrows other query failures." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 7e: Get-ServyLastErrors falls back to its local log file when the event log write fails
    # ----------------------------------------------------
    # Arrange: a Get-WinEvent stub that fails with a genuine query error, and a Write-EventLog stub that fails
    # the way the cmdlet does when the 'Servy' source is not registered. The fallback file sits beside the
    # script, so any copy left by an earlier run is removed first.
    $global:WatermarkTestWinEventErrorId = 'AccessDenied'
    function Write-EventLog {
        param($LogName, $Source, $EventId, $EntryType, $Message)
        throw "The source 'Servy' is not registered."
    }
    $fallbackQueryLog = Join-Path $scriptDir "Get-ServyLastErrors.log"
    if (Test-Path -LiteralPath $fallbackQueryLog) { Remove-Item -LiteralPath $fallbackQueryLog -Force }

    # Act
    $fallbackError = $null
    try { $null = Get-ServyLastErrors -LastProcessed $base.AddMinutes(-10) } catch { $fallbackError = $_ }
    $fallbackLogged = (Test-Path -LiteralPath $fallbackQueryLog) -and ((Get-Content -LiteralPath $fallbackQueryLog -Raw) -match 'Failed to query Windows event log')
    if (Test-Path -LiteralPath $fallbackQueryLog) { Remove-Item -LiteralPath $fallbackQueryLog -Force }
    Remove-Item -Path Function:\Write-EventLog

    # Assert: the query failure is written to Get-ServyLastErrors.log and still rethrown to the caller
    if (-not $fallbackLogged) {
        Write-Host "FAIL: Get-ServyLastErrors did not write the query failure to $fallbackQueryLog when Write-EventLog failed." -ForegroundColor Red
        exit 1
    }
    if ($null -eq $fallbackError -or "$fallbackError" -notmatch 'Failed to query Windows event log') {
        Write-Host "FAIL: Get-ServyLastErrors did not rethrow the query failure after the file fallback (got '$fallbackError')." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-ServyLastErrors logs a query failure to its local file when the event log is unavailable." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 8: Get-EventsToProcess per-run cap (#7539)
    # ----------------------------------------------------
    # Arrange: thirteen genuine events, three over the default cap of 10, served newest first by the
    # Get-ServyLastErrors stub installed in Test 6.
    $global:WatermarkTestEvents = @(1..13 | Sort-Object -Descending | ForEach-Object {
        [PSCustomObject]@{ Message = "[Svc$_] Error $_"; TimeCreated = $base.AddMinutes(-20 + $_) }
    })
    $capLogFile = Join-Path $tempDir "ServyWatermarkErrors.log"
    if (Test-Path -LiteralPath $capLogFile) { Remove-Item -LiteralPath $capLogFile -Force }

    # Act
    $capped = @(Get-EventsToProcess -ScriptDir $tempDir -LastProcessed $base.AddMinutes(-30) 3>$null)
    $explicitCap = @(Get-EventsToProcess -ScriptDir $tempDir -LastProcessed $base.AddMinutes(-30) -MaxEventsPerRun 2 3>$null)

    # Assert: the newest ten survive, oldest first, the three oldest are skipped and the skip is logged
    $cappedNames = ($capped | ForEach-Object { $_.Message }) -join '|'
    $expectedNames = (4..13 | ForEach-Object { "[Svc$_] Error $_" }) -join '|'
    if ($cappedNames -ne $expectedNames) {
        Write-Host "FAIL: Get-EventsToProcess returned '$cappedNames'; expected the newest ten events oldest first: '$expectedNames'." -ForegroundColor Red
        exit 1
    }
    if (-not (Test-Path -LiteralPath $capLogFile) -or (Get-Content -LiteralPath $capLogFile -Raw) -notmatch 'skipping the 3 oldest') {
        Write-Host "FAIL: Get-EventsToProcess did not record the three skipped events in ServyWatermarkErrors.log." -ForegroundColor Red
        exit 1
    }
    # Assert: the skip entry names the skipped range, oldest ([Svc1]) to newest skipped ([Svc3])
    $expectedRange = "(created $($base.AddMinutes(-19).ToString('o')) to $($base.AddMinutes(-17).ToString('o')))"
    if (-not (Get-Content -LiteralPath $capLogFile -Raw).Contains($expectedRange)) {
        Write-Host "FAIL: the skip entry does not name the skipped range $expectedRange (oldest [Svc1] to newest skipped [Svc3])." -ForegroundColor Red
        exit 1
    }
    if ((($explicitCap | ForEach-Object { $_.Message }) -join '|') -ne "[Svc12] Error 12|[Svc13] Error 13") {
        Write-Host "FAIL: Get-EventsToProcess -MaxEventsPerRun 2 did not return only the newest two events." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-EventsToProcess caps a run at the newest events and logs the skipped ones." -ForegroundColor Gray

    # ----------------------------------------------------
    # Test 8b: Get-EventsToProcess at exactly the cap skips nothing (#7539)
    # ----------------------------------------------------
    # Arrange: exactly ten genuine events, equal to the default cap, so none may be skipped.
    $global:WatermarkTestEvents = @(1..10 | Sort-Object -Descending | ForEach-Object {
        [PSCustomObject]@{ Message = "[Svc$_] Error $_"; TimeCreated = $base.AddMinutes(-20 + $_) }
    })
    if (Test-Path -LiteralPath $capLogFile) { Remove-Item -LiteralPath $capLogFile -Force }

    # Act
    $atCap = @(Get-EventsToProcess -ScriptDir $tempDir -LastProcessed $base.AddMinutes(-30) 3>$null)

    # Assert: all ten are delivered and no skip is recorded (a '-ge' cap would log 'skipping the 0 oldest')
    if ($atCap.Count -ne 10 -or (Test-Path -LiteralPath $capLogFile)) {
        Write-Host "FAIL: Get-EventsToProcess with exactly 10 events returned $($atCap.Count) and wrote a skip log; expected all 10 and no skip entry." -ForegroundColor Red
        exit 1
    }
    Write-Host "  [OK] Get-EventsToProcess at exactly the cap delivers every event and logs no skip." -ForegroundColor Gray

    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "SUCCESS: Servy-Watermark.psm1 validated successfully!" -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan
}
catch {
    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "FAIL: Unexpected error during execution: $_" -ForegroundColor Red
    Write-Host "====================================================" -ForegroundColor Cyan
    exit 1
}
finally {
    Remove-Variable -Name WatermarkTestEvents -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestWinEvents -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestQueries -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestWinEventErrorId -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestEventLogWrites -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestFallbackWrites -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name WatermarkTestLostWrites -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path $tempDir) {
        Remove-Item $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
