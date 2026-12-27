#Requires -Version 5.1

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Write-ServyLog.ps1 Tests                   " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

# Locate Write-ServyLog.ps1 next to this script; each worker and Phase 2 dot-source it later
$ScriptDir = $PSScriptRoot
$LogScriptPath = Join-Path $ScriptDir "Write-ServyLog.ps1"

if (-not (Test-Path -LiteralPath $LogScriptPath)) {
    Write-Host "Error: Could not find Write-ServyLog.ps1 at $LogScriptPath" -ForegroundColor Red
    exit 1
}

# Define centralized test workload dimensions to eliminate magic number duplication
$WorkerCount      = 5
$WritesPerWorker  = 100

# Define test file boundaries
$TestLogPath = Join-Path $ScriptDir "test_output.log"
$MaxLogSize = 10240 # Force rotation quickly at a tiny 10 KB threshold
$DirRoot = Join-Path $ScriptDir "test_logdir_[1]" # Phase 4 creates it; the brackets are wildcard characters

# All seven phases write their artifacts into $ScriptDir, so removing them is the suite's own
# responsibility on every exit path, not only before the next run starts.
function Remove-TestArtifacts {
    if (Test-Path -LiteralPath $TestLogPath) { Remove-Item -LiteralPath $TestLogPath -Force -ErrorAction SilentlyContinue }
    Get-ChildItem -LiteralPath $ScriptDir -Filter "test_output_*.log" -ErrorAction SilentlyContinue | Remove-Item -Force
    Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune*.log"   -ErrorAction SilentlyContinue | Remove-Item -Force
    if (Test-Path -LiteralPath $DirRoot) { Remove-Item -LiteralPath $DirRoot -Recurse -Force -ErrorAction SilentlyContinue }
}

# Returns the log mutex name Write-ServyLog derives from a log path, without its Global\ or Local\ prefix.
function Get-LogMutexName {
    param([Parameter(Mandatory = $true)][string]$LogPath)

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes([System.IO.Path]::GetFullPath($LogPath).ToLowerInvariant()))
    } finally {
        $sha.Dispose()
    }
    return "ServyLog_" + [System.BitConverter]::ToString($bytes).Replace('-', '')
}

# Clear anything a previous run left behind before starting.
Write-Host "Preparing test environment..." -ForegroundColor Cyan
Remove-TestArtifacts

try {
    Write-Host "Spawning concurrent log writers via background jobs..." -ForegroundColor Cyan
    Write-Host "Target Log Path: $TestLogPath" -ForegroundColor DarkGray

    # Definition block passed directly down into the isolated background processes
    $WorkerScript = {
        param([string]$LogScript, [string]$FilePath, [int]$MaxSize, [int]$WorkerId, [int]$WritesCount)

        # Dot-source the logging mechanism inside each worker process
        . $LogScript

        # Rapidly blast messages to stress test locking and trigger rotation races
        $rng = [System.Random]::new()
        for ($i = 1; $i -le $WritesCount; $i++) {
            $Msg = "Worker {0:D2} | Payload Sequence {1:D3} | Testing Mutex Integrity" -f $WorkerId, $i
            Write-ServyLog -FilePath $FilePath -Message $Msg -MaxSizeBytes $MaxSize -MaxBackupFiles 0

            # Micro-sleep to vary execution interleaving slightly
            [System.Threading.Thread]::Sleep($rng.Next(1, 5))
        }
    }

    # Launch concurrent workers simultaneously based on centralized configurations
    $Jobs = @()
    for ($id = 1; $id -le $WorkerCount; $id++) {
        $Jobs += Start-Job -ScriptBlock $WorkerScript -ArgumentList $LogScriptPath, $TestLogPath, $MaxLogSize, $id, $WritesPerWorker
    }

    Write-Host "Waiting for all concurrent workers to complete processing..." -ForegroundColor Yellow
    $finished = $Jobs | Wait-Job -Timeout 120
    $finishedCount = 0
    if ($null -ne $finished) {
        $finishedCount = $finished.Count
    }

    if ($null -eq $finished -or $finishedCount -lt $Jobs.Count) {
        $runningCount = $Jobs.Count - $finishedCount
        Write-Host "FAIL: $runningCount worker job(s) still running after 120s - probable mutex deadlock in Write-ServyLog." -ForegroundColor Red
        $Jobs | Stop-Job
        $Jobs | Remove-Job -Force
        exit 1
    }

    # --- EVALUATION AND AUDIT PASS ---
    Write-Host "Analyzing log files for multi-process safety exceptions..." -ForegroundColor Cyan

    # Merge ALL background streams (Success, Error, Warning, etc.) into our data pipeline.
    # Job warnings are re-emitted on the host and do not survive *>&1 (measured on pwsh 7.6),
    # so collect them through -WarningVariable and append their messages to the audited set.
    $JobWarnings = @()
    $CapturedOutput = @($Jobs | Receive-Job *>&1 -WarningVariable JobWarnings -WarningAction SilentlyContinue) +
                      @($JobWarnings | ForEach-Object { $_.Message })

    # Extract warnings or errors matching our criteria
    $Warnings = $CapturedOutput | Where-Object { $_ -match "Servy Critical Logging Failure|Mutex timeout|abandoned log mutex" }

    if ($Warnings) {
        Write-Host "FAIL: Swallowed I/O exceptions or Mutex timeouts detected:" -ForegroundColor Red
        $Warnings | ForEach-Object { Write-Host "  $_" -ForegroundColor DarkRed }
    } else {
        Write-Host "PASS: Zero unhandled or swallowed I/O serialization errors encountered." -ForegroundColor Green
    }

    # Clean up background jobs safely now that data collection has concluded
    $Jobs | Remove-Job -Force
    Write-Host "All background writers finished execution." -ForegroundColor Green
    Write-Host "--------------------------------------------------" -ForegroundColor Gray

    # Count total successfully written entries across active and rotated segments
    Write-Host "Auditing total written line counts..." -ForegroundColor Cyan
    $ActiveLines = 0
    if (Test-Path -LiteralPath $TestLogPath) {
        $ActiveLines = (Get-Content -LiteralPath $TestLogPath).Count
    }

    $RotatedLines = 0
    $RotatedFiles = Get-ChildItem -LiteralPath $ScriptDir -Filter "test_output_*.log"
    foreach ($file in $RotatedFiles) {
        $RotatedLines += (Get-Content -LiteralPath $file.FullName).Count
    }

    $TotalLines = $ActiveLines + $RotatedLines
    $ExpectedLines = $WorkerCount * $WritesPerWorker # Derived cleanly from centralized configuration variables

    Write-Host "  Active Log Lines:  $ActiveLines" -ForegroundColor Gray
    Write-Host "  Rotated Log Lines: $RotatedLines (Spread across $($RotatedFiles.Count) historical files)" -ForegroundColor Gray
    Write-Host "  Total Written:     $TotalLines / $ExpectedLines expected lines." -ForegroundColor White

    if ($TotalLines -ne $ExpectedLines -or $Warnings) {
        $Deficit = $ExpectedLines - $TotalLines
        if ($Deficit -gt 0) {
            Write-Host "FAIL: Missing data detected! Lost $Deficit log frames due to un-serialized write collisions." -ForegroundColor Red
        } elseif ($Deficit -lt 0) {
            Write-Host "FAIL: $(-$Deficit) more lines than the $ExpectedLines written - a write was duplicated." -ForegroundColor Red
        } else {
            Write-Host "FAIL: Total line count matches, but tracking execution warnings were emitted." -ForegroundColor Red
        }
        exit 1
    }

    Write-Host "SUCCESS: 100% of concurrent log entries were structurally preserved without line drops!" -ForegroundColor Green

    # --- PHASE 2: RETENTION PRUNING VERIFICATION ---
    Write-Host "`nTesting log retention pruning..." -ForegroundColor Cyan
    $PrunePath = Join-Path $ScriptDir "test_prune.log"

    . $LogScriptPath

    # Each write carries its iteration number, so the retained set can be identified rather than
    # only counted. Rotation N moves the file holding payload N, so the rotated segments carry
    # PRUNE-01..PRUNE-07 and the active file keeps PRUNE-08.
    # Arrange: a sibling log that matches the pruning glob (test_prune_*.log) but carries no rotation
    # stamp. It is by far the oldest file, so a prune that trusted the glob alone would delete it first (#4994).
    $SiblingPath = Join-Path $ScriptDir "test_prune_sibling.log"
    Set-Content -LiteralPath $SiblingPath -Value "sibling live log" -Encoding UTF8
    (Get-Item -LiteralPath $SiblingPath).LastWriteTime = (Get-Date).AddDays(-1)

    # Arrange: a rotated segment of that sibling log. Its name ends in a valid stamp, so only the part between the
    # log's own name and the stamp shows that it belongs to another log.
    $SiblingSegment = Join-Path $ScriptDir "test_prune_sibling_20200101_000000.log"
    Set-Content -LiteralPath $SiblingSegment -Value "sibling rotated segment" -Encoding UTF8
    (Get-Item -LiteralPath $SiblingSegment).LastWriteTime = (Get-Date).AddDays(-1)

    $PruneWrites   = 8
    $PruneBackups  = 3
    # Act: eight writes; every write after the first forces a rotation, then a prune down to $PruneBackups backups
    for ($i = 1; $i -le $PruneWrites; $i++) {
        $payload = ("PRUNE-{0:D2} " -f $i) + ("X" * 48)
        Write-ServyLog -FilePath $PrunePath -Message $payload -MaxSizeBytes 1 -MaxBackupFiles $PruneBackups

        # Keep LastWriteTime strictly increasing: the pruning sort is on LastWriteTime, so equal
        # stamps would make which-three-survive ambiguous and this assertion flaky.
        Start-Sleep -Milliseconds 120
    }

    # Assert: the sibling is not a rotated segment of test_prune.log, so pruning must leave it alone
    if (-not (Test-Path -LiteralPath $SiblingPath)) {
        Write-Host "FAIL: Retention pruning deleted 'test_prune_sibling.log', a file that only shares the log's name prefix and is not one of its rotated segments." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }
    Remove-Item -LiteralPath $SiblingPath -Force

    # Assert: a rotated segment of the sibling log is not one of this log's backups either
    if (-not (Test-Path -LiteralPath $SiblingSegment)) {
        Write-Host "FAIL: Retention pruning deleted 'test_prune_sibling_20200101_000000.log', a rotated segment of another log." -ForegroundColor Red
        exit 1
    }
    Remove-Item -LiteralPath $SiblingSegment -Force

    # The rotated filename embeds yyyyMMdd_HHmmss, so lexical order is chronological order.
    $backups = Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_*.log" | Sort-Object Name
    if ($backups.Count -ne $PruneBackups) {
        Write-Host "FAIL: Expected $PruneBackups retained backups for pruning test, found $($backups.Count)." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Retention must keep the NEWEST segments. Counting alone cannot see an inverted sort:
    # dropping -Descending in Write-ServyLog.ps1 keeps the three OLDEST and still leaves three files.
    $kept = $backups | ForEach-Object {
        $raw = Get-Content -LiteralPath $_.FullName -Raw
        if ($raw -match '(PRUNE-\d{2})') { $Matches[1] } else { "<no-payload:$($_.Name)>" }
    }
    $expected = @(($PruneWrites - $PruneBackups)..($PruneWrites - 1) | ForEach-Object { "PRUNE-{0:D2}" -f $_ })
    if (Compare-Object $kept $expected) {
        Write-Host "FAIL: Retention kept [$($kept -join ', ')] but should have kept the newest three [$($expected -join ', ')]." -ForegroundColor Red
        Write-Host "      A retention policy that keeps the oldest segments discards exactly the history an operator needs after an incident." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # The active log must survive pruning and hold the final payload; nothing else asserts that
    # the live file is not itself a pruning candidate.
    $activeRaw = if (Test-Path -LiteralPath $PrunePath) { Get-Content -LiteralPath $PrunePath -Raw } else { "" }
    $lastPayload = "PRUNE-{0:D2}" -f $PruneWrites
    if ($activeRaw -notmatch [regex]::Escape($lastPayload)) {
        Write-Host "FAIL: Active log '$([System.IO.Path]::GetFileName($PrunePath))' should hold $lastPayload after pruning." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    Write-Host "PASS: Retention pruning kept the newest $PruneBackups backups [$($expected -join ', ')] and preserved the active log." -ForegroundColor Green

    # --- PHASE 3: LINE FORMAT, ENCODING AND CULTURE VERIFICATION ---
    Write-Host "`nTesting log line format, encoding and culture invariance..." -ForegroundColor Cyan

    # Arrange: a fresh log, written under a culture whose default calendar is not Gregorian (#3920)
    $FormatPath = Join-Path $ScriptDir "test_prune_format.log"
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $originalCulture = [System.Threading.Thread]::CurrentThread.CurrentCulture
    $utcBefore = (Get-Date).ToUniversalTime()
    try {
        [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo('th-TH')

        # Act: one plain write, then one size-forced write so exactly one rotated segment exists
        Write-ServyLog -FilePath $FormatPath -Message "FORMAT-PROBE"
        $formatBytes = [System.IO.File]::ReadAllBytes($FormatPath)
        Write-ServyLog -FilePath $FormatPath -Message "FORMAT-ROTATE" -MaxSizeBytes 1 -MaxBackupFiles 0
    }
    finally {
        [System.Threading.Thread]::CurrentThread.CurrentCulture = $originalCulture
    }
    $utcAfter = (Get-Date).ToUniversalTime()

    # Assert: UTF-8 without a byte order mark (#2057)
    if ($formatBytes.Length -ge 3 -and $formatBytes[0] -eq 0xEF -and $formatBytes[1] -eq 0xBB -and $formatBytes[2] -eq 0xBF) {
        Write-Host "FAIL: The log file starts with a UTF-8 byte order mark; Write-ServyLog must write UTF-8 without one." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: one line, '[yyyy-MM-dd HH:mm:ss.fffZ] <message>' (#5880)
    $formatLine = [System.Text.Encoding]::UTF8.GetString($formatBytes).TrimEnd("`r", "`n")
    if ($formatLine -notmatch '^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3})Z\] FORMAT-PROBE$') {
        Write-Host "FAIL: Log line '$formatLine' is not '[yyyy-MM-dd HH:mm:ss.fffZ] FORMAT-PROBE'." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: the stamp is the UTC time of the write, in the Gregorian calendar whatever the culture
    $stampStyles = [System.Globalization.DateTimeStyles]::AssumeUniversal -bor [System.Globalization.DateTimeStyles]::AdjustToUniversal
    $stamp = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss.fff', $inv, $stampStyles)
    if ($stamp -lt $utcBefore.AddSeconds(-1) -or $stamp -gt $utcAfter.AddSeconds(1)) {
        Write-Host "FAIL: Log stamp '$($Matches[1])Z' is not the UTC time of the write (between $($utcBefore.ToString('o', $inv)) and $($utcAfter.ToString('o', $inv)))." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: the rotated segment's name carries the Gregorian local date as well
    $expectedPrefix = "test_prune_format_" + (Get-Date).ToString('yyyy', $inv)
    $rotated = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_format_*.log")
    if ($rotated.Count -ne 1 -or -not $rotated[0].Name.StartsWith($expectedPrefix, [System.StringComparison]::Ordinal)) {
        Write-Host "FAIL: Expected one rotated segment named '$expectedPrefix...', found [$($rotated.Name -join ', ')]." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    Write-Host "PASS: Log lines are '[yyyy-MM-dd HH:mm:ss.fffZ] message' in UTC, UTF-8 without BOM, and culture-invariant." -ForegroundColor Green

    # --- NON-ASCII TEXT ---
    # Arrange: characters that neither ASCII nor Latin-1 can hold, written as code points so this script stays ASCII
    $Utf8Log = Join-Path $ScriptDir "test_prune_utf8.log"
    $utf8Message = "UTF8-PROBE caf$([char]0x00E9) $([char]0x65E5)$([char]0x672C)"

    # Act
    Write-ServyLog -FilePath $Utf8Log -Message $utf8Message

    # Assert: a decoder that refuses invalid UTF-8 reads the same text back
    $strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
    try { $utf8Line = $strictUtf8.GetString([System.IO.File]::ReadAllBytes($Utf8Log)).TrimEnd("`r", "`n") }
    catch { $utf8Line = "<not valid UTF-8>" }
    if (-not $utf8Line.EndsWith("] $utf8Message", [System.StringComparison]::Ordinal)) {
        Write-Host "FAIL: A non-ASCII message should be written as UTF-8, got '$utf8Line'." -ForegroundColor Red
        exit 1
    }

    # --- DEFAULT LIMITS ---
    # Arrange: a log of exactly the 10 MB default, beside 11 older segments, one more than the default keeps
    $DefaultLog = Join-Path $ScriptDir "test_prune_default.log"
    $defaultStream = [System.IO.File]::Create($DefaultLog)
    try { $defaultStream.SetLength(10MB) } finally { $defaultStream.Dispose() }
    foreach ($n in 1..11) {
        $oldSegment = Join-Path $ScriptDir ("test_prune_default_20200101_0000{0:D2}.log" -f $n)
        [System.IO.File]::WriteAllText($oldSegment, "OLD-$n")
        [System.IO.File]::SetLastWriteTime($oldSegment, [datetime]::new(2020, 1, 1).AddMinutes($n))
    }

    # Act: two writes without -MaxSizeBytes and -MaxBackupFiles, one at the limit and one over it
    Write-ServyLog -FilePath $DefaultLog -Message "DEFAULT-01"
    $atLimit = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_default_*.log").Count
    Write-ServyLog -FilePath $DefaultLog -Message "DEFAULT-02"
    $overLimit = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_default_*.log").Count
    $defaultLines = @(Get-Content -LiteralPath $DefaultLog)

    # Assert: the first write did not rotate; the second rotated and pruned down to 10 segments
    if ($atLimit -ne 11 -or $overLimit -ne 10 -or $defaultLines.Count -ne 1 -or $defaultLines[0] -notmatch 'DEFAULT-02$') {
        Write-Host "FAIL: The default limits should be 10 MB and 10 backups; got $atLimit segments at the limit, $overLimit over it, and $($defaultLines.Count) active line(s)." -ForegroundColor Red
        exit 1
    }

    # --- ROTATION NAME COLLISION LIMIT ---
    # Arrange: a log over its limit, with a rotated segment already present for every second the write can pick.
    # The Start-Sleep stand-in skips the 100 ms pauses, counts them, and stops a loop that never gives up.
    $CollideLog = Join-Path $ScriptDir "test_prune_collide.log"
    [System.IO.File]::WriteAllText($CollideLog, "COLLIDE-ACTIVE")
    $collideStart = Get-Date
    foreach ($n in 0..60) {
        $segment = "test_prune_collide_{0}.log" -f $collideStart.AddSeconds($n).ToString('yyyyMMdd_HHmmss', $inv)
        [System.IO.File]::WriteAllText((Join-Path $ScriptDir $segment), "COLLIDE-SEGMENT")
    }
    $script:CollidePauses = 0
    function Start-Sleep {
        param([int]$Milliseconds)
        $script:CollidePauses++
        if ($script:CollidePauses -gt 200) { throw "a rotated name was retried more than 200 times" }
    }

    # Act: one write that needs a rotation but finds no free name
    try {
        $collideWarnings = @()
        Write-ServyLog -FilePath $CollideLog -Message "COLLIDE-PROBE" -MaxSizeBytes 1 -MaxBackupFiles 0 -WarningVariable +collideWarnings -WarningAction SilentlyContinue
    }
    finally {
        Remove-Item -LiteralPath Function:\Start-Sleep
    }

    # Assert: the search ended after 100 pauses with one failure warning, and no existing file was changed
    $collideText = @($collideWarnings | ForEach-Object { "$_" })
    $collideActive = [System.IO.File]::ReadAllText($CollideLog)
    $collideChanged = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_collide_*.log" |
        Where-Object { [System.IO.File]::ReadAllText($_.FullName) -ne "COLLIDE-SEGMENT" })
    if ($script:CollidePauses -ne 100 -or $collideText.Count -ne 1 -or $collideText[0] -notmatch '^Servy Critical Logging Failure: ' -or $collideActive -ne "COLLIDE-ACTIVE" -or $collideChanged.Count -ne 0) {
        Write-Host "FAIL: A rotation without a free name should give up after 100 pauses and change no file; got $($script:CollidePauses) pause(s), warnings [$($collideText -join '; ')], active log '$collideActive' and $($collideChanged.Count) changed segment(s)." -ForegroundColor Red
        exit 1
    }
    Write-Host "PASS: A rotation that finds no free name gives up after 100 pauses and overwrites no segment." -ForegroundColor Green

    # --- PHASE 4: LOG DIRECTORY VERIFICATION ---
    Write-Host "`nTesting a missing log directory with wildcard characters in its name..." -ForegroundColor Cyan

    # Arrange: a log directory that does not exist yet and whose name holds wildcard characters (#7013)
    $DirLog    = Join-Path (Join-Path $DirRoot "logs") "nested.log"
    $DirLogDir = Split-Path $DirLog

    # Act: the first write has to create the directory; each later write forces a rotation,
    # then a prune down to one backup
    $dirWarnings = @()
    for ($i = 1; $i -le 4; $i++) {
        Write-ServyLog -FilePath $DirLog -Message ("DIR-{0:D2}" -f $i) -MaxSizeBytes 1 -MaxBackupFiles 1 -WarningVariable +dirWarnings -WarningAction SilentlyContinue
        Start-Sleep -Milliseconds 120
    }

    # Assert: no write was dropped (a missing directory surfaces as 'Servy Critical Logging Failure')
    if ($dirWarnings.Count -gt 0) {
        Write-Host "FAIL: Writing into a new log directory raised: $($dirWarnings -join '; ')" -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: rotation ran inside the bracketed directory, so the active log holds only the last write
    $dirActive = if (Test-Path -LiteralPath $DirLog) { Get-Content -LiteralPath $DirLog -Raw } else { "" }
    if ($dirActive -notmatch 'DIR-04' -or $dirActive -match 'DIR-0[123]') {
        Write-Host "FAIL: Active log in '$DirLogDir' should hold only DIR-04 but holds [$($dirActive.Trim())] - rotation did not run." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: pruning ran inside the bracketed directory, so exactly the newest backup is left
    $dirBackups = @(Get-ChildItem -LiteralPath $DirLogDir -Filter "nested_*.log")
    if ($dirBackups.Count -ne 1 -or (Get-Content -LiteralPath $dirBackups[0].FullName -Raw) -notmatch 'DIR-03') {
        Write-Host "FAIL: Expected one backup holding DIR-03 in '$DirLogDir', found [$($dirBackups.Name -join ', ')] - pruning did not run." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    Write-Host "PASS: A missing, bracketed log directory is created, rotated in and pruned." -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan

    # --- PHASE 5: MUTEX TIMEOUT VERIFICATION ---
    Write-Host "`nTesting the mutex timeout path (waits about 10 seconds)..." -ForegroundColor Cyan

    # Arrange: another process holds this log's mutex for longer than Write-ServyLog waits for it
    $BusyLog   = Join-Path $ScriptDir "test_prune_busy.log"
    $busyName = Get-LogMutexName -LogPath $BusyLog
    $HolderSeconds = 25
    $holder = Start-Job -ArgumentList $busyName, $HolderSeconds -ScriptBlock {
        param([string]$Name, [int]$Seconds)
        try { $m = New-Object System.Threading.Mutex($false, "Global\$Name") }
        catch [System.UnauthorizedAccessException] { $m = New-Object System.Threading.Mutex($false, "Local\$Name") }
        [void]$m.WaitOne()
        "HELD"
        Start-Sleep -Seconds $Seconds
        $m.ReleaseMutex()
        $m.Dispose()
    }
    try {
        $held = $false
        for ($i = 0; $i -lt 150 -and -not $held; $i++) {
            if (@(Receive-Job $holder -Keep) -contains "HELD") { $held = $true } else { Start-Sleep -Milliseconds 200 }
        }
        if (-not $held) {
            Write-Host "FAIL: The helper job never acquired the log mutex, so the timeout path could not be arranged." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        # Act: one write while the mutex is held elsewhere
        $busyWarnings = @()
        $busyWatch = [System.Diagnostics.Stopwatch]::StartNew()
        Write-ServyLog -FilePath $BusyLog -Message "BUSY-PROBE" -WarningVariable +busyWarnings -WarningAction SilentlyContinue
        $busyWatch.Stop()
    }
    finally {
        $holder | Stop-Job
        $holder | Remove-Job -Force
    }

    # Assert: exactly the timeout warning, and no failure from releasing a mutex that was never acquired
    $busyText = @($busyWarnings | ForEach-Object { "$_" })
    if ($busyText.Count -ne 1 -or $busyText[0] -notmatch 'Mutex timeout after 10s') {
        Write-Host "FAIL: Expected one 'Mutex timeout after 10s' warning, got [$($busyText -join '; ')]." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: the entry was dropped, not written without the lock
    if (Test-Path -LiteralPath $BusyLog) {
        Write-Host "FAIL: '$([System.IO.Path]::GetFileName($BusyLog))' was written although the mutex was never acquired." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: the caller got control back after the 10 s wait, well before the holder let go
    $busySeconds = $busyWatch.Elapsed.TotalSeconds
    if ($busySeconds -lt 9 -or $busySeconds -gt 20) {
        Write-Host ("FAIL: Write-ServyLog returned after {0:N1}s; the wait for the mutex should be about 10s." -f $busySeconds) -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    Write-Host "PASS: A held mutex drops the entry after about 10s with one warning and leaves the caller running." -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan

    # --- PHASE 6: ABANDONED MUTEX AND FAIL-SAFE VERIFICATION ---
    Write-Host "`nTesting recovery from an abandoned mutex and the fail-safe catch..." -ForegroundColor Cyan

    # Arrange: a helper process takes this log's mutex and is killed while it holds it (#2253).
    # The suite keeps its own handle open, so the mutex outlives the helper and is left abandoned.
    $AbandonLog = Join-Path $ScriptDir "test_prune_abandon.log"
    $abandonName = Get-LogMutexName -LogPath $AbandonLog
    try { $keeper = New-Object System.Threading.Mutex($false, "Global\$abandonName") }
    catch [System.UnauthorizedAccessException] { $keeper = New-Object System.Threading.Mutex($false, "Local\$abandonName") }
    try {
        $victim = Start-Job -ArgumentList $abandonName -ScriptBlock {
            param([string]$Name)
            try { $m = New-Object System.Threading.Mutex($false, "Global\$Name") }
            catch [System.UnauthorizedAccessException] { $m = New-Object System.Threading.Mutex($false, "Local\$Name") }
            [void]$m.WaitOne()
            "HELD"
            Start-Sleep -Seconds 600
        }
        $held = $false
        for ($i = 0; $i -lt 150 -and -not $held; $i++) {
            if (@(Receive-Job $victim -Keep) -contains "HELD") { $held = $true } else { Start-Sleep -Milliseconds 200 }
        }
        $victim | Stop-Job
        $victim | Remove-Job -Force
        if (-not $held) {
            Write-Host "FAIL: The helper job never acquired the log mutex, so the abandoned state could not be arranged." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        # Act: one write that meets the abandoned mutex
        $abandonWarnings = @()
        Write-ServyLog -FilePath $AbandonLog -Message "ABANDON-PROBE" -WarningVariable +abandonWarnings -WarningAction SilentlyContinue
    }
    finally {
        $keeper.Dispose()
    }

    # Assert: the recovery is announced once, and nothing else is reported
    $abandonText = @($abandonWarnings | ForEach-Object { "$_" })
    if ($abandonText.Count -ne 1 -or $abandonText[0] -notmatch 'recovered an abandoned log mutex') {
        Write-Host "FAIL: Expected one 'recovered an abandoned log mutex' warning, got [$($abandonText -join '; ')]." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Assert: the entry that met the abandoned mutex was written, not dropped
    $abandonLines = @(if (Test-Path -LiteralPath $AbandonLog) { Get-Content -LiteralPath $AbandonLog })
    if ($abandonLines.Count -ne 1 -or $abandonLines[0] -notmatch 'ABANDON-PROBE$') {
        Write-Host "FAIL: Expected one ABANDON-PROBE line in '$([System.IO.Path]::GetFileName($AbandonLog))', got [$($abandonLines -join ' | ')]." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    # Arrange: a log path that cannot be opened for writing - the directory Phase 4 created
    $failWarnings = @()
    $failError    = $null

    # Act: the write fails inside the lock
    try {
        Write-ServyLog -FilePath $DirLogDir -Message "FAILSAFE-PROBE" -WarningVariable +failWarnings -WarningAction SilentlyContinue
    } catch {
        $failError = $_
    }

    # Assert: the failure is reported as one warning and never reaches the caller as an error
    $failText = @($failWarnings | ForEach-Object { "$_" })
    if ($null -ne $failError -or $failText.Count -ne 1 -or $failText[0] -notmatch '^Servy Critical Logging Failure: ') {
        Write-Host "FAIL: Expected one 'Servy Critical Logging Failure' warning and no error, got error [$failError] and warnings [$($failText -join '; ')]." -ForegroundColor Red
        Write-Host "====================================================" -ForegroundColor Cyan
        exit 1
    }

    Write-Host "PASS: An abandoned mutex is recovered with one warning and the entry is written, and a failed write is reported without reaching the caller." -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan

    # --- MUTEX OWNER LOOKUP ---
    # Phase 7 replaces this lookup, so its real result is checked here. Named objects have an owner on Windows only.
    if ($IsWindows -or $PSVersionTable.PSEdition -eq 'Desktop') {
        # Arrange: a mutex this process owns
        $ownedMutex = New-Object System.Threading.Mutex($false, "Local\ServyLogOwner_$([guid]::NewGuid().ToString('N'))")
        $expectedOwner = [System.Security.Principal.WindowsIdentity]::GetCurrent().Owner.Value

        # Act
        try { $actualOwner = Get-ServyLogMutexOwnerSid -Mutex $ownedMutex }
        finally { $ownedMutex.Dispose() }

        # Assert
        if ($actualOwner -ne $expectedOwner) {
            Write-Host "FAIL: The owner of a new mutex should be '$expectedOwner', got '$actualOwner'." -ForegroundColor Red
            exit 1
        }
    }

    # --- PHASE 7: UNTRUSTED MUTEX OWNER VERIFICATION (#8409) ---
    Write-Host "`nTesting log mutexes created first by an untrusted account..." -ForegroundColor Cyan

    # The owner lookup reads a Windows ACL, so these cases replace it: with a standard user's SID, the owner a
    # squatter's mutex carries, then with a throw and with each trusted SID. The real lookup is restored when the
    # phase ends; the real New-ServyLogMutex as soon as the Local\ fallback case is done.
    $SquatSid       = 'S-1-5-21-1004336348-1177238915-682003330-1001'
    $realOwnerSid   = ${function:Get-ServyLogMutexOwnerSid}
    $realNewMutex   = ${function:New-ServyLogMutex}
    $SquatLog       = Join-Path $ScriptDir "test_prune_squat.log"
    $SquatLocalLog  = Join-Path $ScriptDir "test_prune_squatlocal.log"
    $SquatRetryLog  = Join-Path $ScriptDir "test_prune_squatretry.log"
    $squatNames = @{}
    foreach ($squatPath in @($SquatLog, $SquatLocalLog, $SquatRetryLog)) {
        $squatNames[$squatPath] = Get-LogMutexName -LogPath $squatPath
    }
    function Get-ServyLogMutexOwnerSid { param($Mutex) return $SquatSid }
    try {
        # Arrange: another process creates this log's Global\ mutex first and holds it; the log already has
        # an entry and a 1-byte limit, so a write that rotated would leave a test_prune_squat_*.log segment
        [System.IO.File]::WriteAllText($SquatLog, "SQUAT-EXISTING`n")
        $squatter = Start-Job -ArgumentList $squatNames[$SquatLog] -ScriptBlock {
            param([string]$Name)
            try { $m = New-Object System.Threading.Mutex($false, "Global\$Name") }
            catch [System.UnauthorizedAccessException] { $m = New-Object System.Threading.Mutex($false, "Local\$Name") }
            [void]$m.WaitOne()
            "HELD"
            Start-Sleep -Seconds 60
            $m.ReleaseMutex()
            $m.Dispose()
        }
        try {
            $held = $false
            for ($i = 0; $i -lt 150 -and -not $held; $i++) {
                if (@(Receive-Job $squatter -Keep) -contains "HELD") { $held = $true } else { Start-Sleep -Milliseconds 200 }
            }
            if (-not $held) {
                Write-Host "FAIL: The helper job never acquired the log mutex, so the squatted mutex could not be arranged." -ForegroundColor Red
                Write-Host "====================================================" -ForegroundColor Cyan
                exit 1
            }

            # Act: one write while the squatter holds the mutex
            $squatWarnings = @()
            $squatWatch = [System.Diagnostics.Stopwatch]::StartNew()
            Write-ServyLog -FilePath $SquatLog -Message "SQUAT-GLOBAL-PROBE" -MaxSizeBytes 1 -MaxBackupFiles 0 -WarningVariable +squatWarnings -WarningAction SilentlyContinue
            $squatWatch.Stop()
        }
        finally {
            $squatter | Stop-Job
            $squatter | Remove-Job -Force
        }

        # Assert: one warning naming the squatter's SID, and the caller was not held for the 10 s wait
        $squatText = @($squatWarnings | ForEach-Object { "$_" })
        if ($squatText.Count -ne 1 -or $squatText[0] -notmatch [regex]::Escape("owned by $SquatSid") -or $squatWatch.Elapsed.TotalSeconds -gt 5) {
            Write-Host ("FAIL: [SquatGlobalCase] A squatted Global\ mutex should give one warning naming {0} without the 10s wait; got [{1}] after {2:N1}s." -f $SquatSid, ($squatText -join '; '), $squatWatch.Elapsed.TotalSeconds) -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        # Assert: the entry was appended without the lock, and rotation was skipped
        $squatLines = @(Get-Content -LiteralPath $SquatLog)
        $squatRotated = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_squat_*.log")
        if ($squatLines.Count -ne 2 -or $squatLines[0] -ne 'SQUAT-EXISTING' -or $squatLines[1] -notmatch 'SQUAT-GLOBAL-PROBE$' -or $squatRotated.Count -ne 0) {
            Write-Host "FAIL: [SquatGlobalCase] Expected the probe appended to the unrotated log, got [$($squatLines -join ' | ')] and segments [$($squatRotated.Name -join ', ')]." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        Write-Host "PASS: A Global\ mutex owned by an untrusted SID is not waited on; the entry is written, unrotated, with one warning naming the owner." -ForegroundColor Green

        # Arrange: the Global\ name is refused, so the Local\ fallback opens a mutex the suite created first
        function New-ServyLogMutex {
            param([string]$Name)
            if ($Name -like 'Global\*') { throw [System.UnauthorizedAccessException]::new("Access to the mutex '$Name' is denied.") }
            return & $realNewMutex -Name $Name
        }
        $localKeeper = New-Object System.Threading.Mutex($false, "Local\$($squatNames[$SquatLocalLog])")
        try {
            # Act: one write that falls back to the squatted Local\ mutex
            $localWarnings = @()
            Write-ServyLog -FilePath $SquatLocalLog -Message "SQUAT-LOCAL-PROBE" -WarningVariable +localWarnings -WarningAction SilentlyContinue
        }
        finally {
            $localKeeper.Dispose()
            ${function:New-ServyLogMutex} = $realNewMutex
        }

        # Assert: the fallback mutex gets the same owner check, and the entry is written
        $localText = @($localWarnings | ForEach-Object { "$_" })
        $localLines = @(if (Test-Path -LiteralPath $SquatLocalLog) { Get-Content -LiteralPath $SquatLocalLog })
        if ($localText.Count -ne 1 -or $localText[0] -notmatch [regex]::Escape("owned by $SquatSid") -or $localLines.Count -ne 1 -or $localLines[0] -notmatch 'SQUAT-LOCAL-PROBE$') {
            Write-Host "FAIL: [SquatLocalCase] A squatted Local\ fallback mutex should give one warning naming $SquatSid and write the entry; got warnings [$($localText -join '; ')] and lines [$($localLines -join ' | ')]." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        Write-Host "PASS: The Local\ fallback mutex gets the same owner check." -ForegroundColor Green

        # Arrange: a squatted mutex, and another writer holding the log open with FileShare.None until the
        # first retry pause, which this Start-Sleep stand-in uses to let go of the file
        $retryKeeper = New-Object System.Threading.Mutex($false, "Global\$($squatNames[$SquatRetryLog])")
        $script:RetryHeldStream = New-Object System.IO.FileStream($SquatRetryLog, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $script:RetryPauses = 0
        function Start-Sleep {
            param([int]$Milliseconds)
            $script:RetryPauses++
            if ($null -ne $script:RetryHeldStream) {
                $script:RetryHeldStream.Dispose()
                $script:RetryHeldStream = $null
            }
        }
        try {
            # Act: one unlocked write that meets the held file
            $retryWarnings = @()
            Write-ServyLog -FilePath $SquatRetryLog -Message "SQUAT-RETRY-PROBE" -WarningVariable +retryWarnings -WarningAction SilentlyContinue
        }
        finally {
            Remove-Item -LiteralPath Function:\Start-Sleep
            if ($null -ne $script:RetryHeldStream) { $script:RetryHeldStream.Dispose() }
            $retryKeeper.Dispose()
        }

        # Assert: the open was retried after one pause and the entry was written, with only the owner warning
        $retryText = @($retryWarnings | ForEach-Object { "$_" })
        $retryLines = @(if (Test-Path -LiteralPath $SquatRetryLog) { Get-Content -LiteralPath $SquatRetryLog })
        if ($script:RetryPauses -ne 1 -or $retryText.Count -ne 1 -or $retryText[0] -notmatch [regex]::Escape("owned by $SquatSid") -or $retryLines.Count -ne 1 -or $retryLines[0] -notmatch 'SQUAT-RETRY-PROBE$') {
            Write-Host "FAIL: [SquatRetryCase] An unlocked write that meets a held file should retry once and write the entry; got $($script:RetryPauses) pause(s), warnings [$($retryText -join '; ')] and lines [$($retryLines -join ' | ')]." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        Write-Host "PASS: Without the lock, a sharing violation on the log is retried and the entry is written." -ForegroundColor Green

        # Arrange: a log that another writer keeps open for the whole write, once without the lock (an untrusted mutex
        # owner) and once with it (no other mutex). That writer shares the file, so only an exclusive open is refused. The
        # Start-Sleep stand-in counts the pauses, checks their length and stops a retry loop that never gives up.
        foreach ($heldCase in @(@{ Squatted = $true; Pauses = 4; Warnings = 2 }, @{ Squatted = $false; Pauses = 0; Warnings = 1 })) {
            $HeldLog = Join-Path $ScriptDir "test_prune_held.log"
            $heldKeeper = $null
            if ($heldCase.Squatted) {
                $heldKeeper = New-Object System.Threading.Mutex($false, "Global\$(Get-LogMutexName -LogPath $HeldLog)")
            }
            $heldStream = New-Object System.IO.FileStream($HeldLog, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::ReadWrite)
            $script:HeldPauses = 0
            function Start-Sleep {
                param([int]$Milliseconds)
                $script:HeldPauses++
                if ($Milliseconds -ne 15) { throw "a pause of $Milliseconds ms instead of 15 ms" }
                if ($script:HeldPauses -gt 20) { throw "the open was retried more than 20 times" }
            }
            try {
                # Act: one write to a log that never becomes free
                $heldWarnings = @()
                Write-ServyLog -FilePath $HeldLog -Message "HELD-PROBE" -WarningVariable +heldWarnings -WarningAction SilentlyContinue
            }
            finally {
                Remove-Item -LiteralPath Function:\Start-Sleep
                $heldStream.Dispose()
                if ($null -ne $heldKeeper) { $heldKeeper.Dispose() }
            }

            # Assert: the open gave up after its attempts, and the failure is the last warning
            $heldText = @($heldWarnings | ForEach-Object { "$_" })
            if ($script:HeldPauses -ne $heldCase.Pauses -or $heldText.Count -ne $heldCase.Warnings -or $heldText[-1] -notmatch '^Servy Critical Logging Failure: ') {
                Write-Host "FAIL: [HeldFileCase] A log that stays locked (squatted mutex: $($heldCase.Squatted)) should be given up after $($heldCase.Pauses) pause(s) with a failure warning; got $($script:HeldPauses) pause(s) and warnings [$($heldText -join '; ')]." -ForegroundColor Red
                Write-Host "====================================================" -ForegroundColor Cyan
                exit 1
            }
        }

        Write-Host "PASS: A log that stays locked is given up after five attempts without the lock and one attempt with it." -ForegroundColor Green

        # Arrange: a mutex the suite created first, whose owner cannot be read, as when its creator withholds
        # READ_CONTROL from the DACL
        $SquatUnreadableLog = Join-Path $ScriptDir "test_prune_squatunreadable.log"
        $unreadableName = Get-LogMutexName -LogPath $SquatUnreadableLog
        function Get-ServyLogMutexOwnerSid { param($Mutex) throw [System.UnauthorizedAccessException]::new("Attempted to perform an unauthorized operation.") }
        $unreadableKeeper = New-Object System.Threading.Mutex($false, "Global\$unreadableName")
        try {
            # Act: one write that cannot read the owner of the existing mutex
            $unreadableWarnings = @()
            Write-ServyLog -FilePath $SquatUnreadableLog -Message "SQUAT-UNREADABLE-PROBE" -WarningVariable +unreadableWarnings -WarningAction SilentlyContinue
        }
        finally {
            $unreadableKeeper.Dispose()
        }

        # Assert: an unreadable owner is treated as untrusted - one warning, and the entry is written
        $unreadableText = @($unreadableWarnings | ForEach-Object { "$_" })
        $unreadableLines = @(if (Test-Path -LiteralPath $SquatUnreadableLog) { Get-Content -LiteralPath $SquatUnreadableLog })
        if ($unreadableText.Count -ne 1 -or $unreadableText[0] -notmatch 'owned by an unreadable owner' -or $unreadableLines.Count -ne 1 -or $unreadableLines[0] -notmatch 'SQUAT-UNREADABLE-PROBE$') {
            Write-Host "FAIL: [SquatUnreadableCase] A mutex whose owner cannot be read should give one 'unreadable owner' warning and write the entry; got warnings [$($unreadableText -join '; ')] and lines [$($unreadableLines -join ' | ')]." -ForegroundColor Red
            Write-Host "====================================================" -ForegroundColor Cyan
            exit 1
        }

        Write-Host "PASS: A mutex whose owner cannot be read is treated as untrusted and the entry is written." -ForegroundColor Green

        # Arrange: a mutex the suite created first, owned by each SID Write-ServyLog trusts; the log already has
        # an entry and a 1-byte limit, so a write that took the lock rotates it into one segment
        $trustedOwners = @('S-1-5-18', 'S-1-5-32-544')
        if ($IsWindows -or $PSVersionTable.PSEdition -eq 'Desktop') {
            $trustedOwners += [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        }
        foreach ($trustedSid in $trustedOwners) {
            $TrustedLog = Join-Path $ScriptDir "test_prune_trusted.log"
            $trustedName = Get-LogMutexName -LogPath $TrustedLog
            [System.IO.File]::WriteAllText($TrustedLog, "TRUSTED-EXISTING`n")
            Set-Item -Path Function:\Get-ServyLogMutexOwnerSid -Value ([scriptblock]::Create("param(`$Mutex) return '$trustedSid'"))
            $trustedKeeper = New-Object System.Threading.Mutex($false, "Global\$trustedName")
            try {
                # Act: one write that finds the existing mutex owned by a trusted SID
                $trustedWarnings = @()
                Write-ServyLog -FilePath $TrustedLog -Message "TRUSTED-PROBE" -MaxSizeBytes 1 -MaxBackupFiles 1 -WarningVariable +trustedWarnings -WarningAction SilentlyContinue
            }
            finally {
                $trustedKeeper.Dispose()
            }

            # Assert: no warning, and the write took the lock - rotation ran, so the active log holds only the probe
            $trustedText = @($trustedWarnings | ForEach-Object { "$_" })
            $trustedLines = @(Get-Content -LiteralPath $TrustedLog)
            $trustedRotated = @(Get-ChildItem -LiteralPath $ScriptDir -Filter "test_prune_trusted_*.log")
            if ($trustedText.Count -ne 0 -or $trustedLines.Count -ne 1 -or $trustedLines[0] -notmatch 'TRUSTED-PROBE$' -or $trustedRotated.Count -ne 1) {
                Write-Host "FAIL: [TrustedOwnerCase] A mutex owned by $trustedSid should be waited on and the log rotated; got warnings [$($trustedText -join '; ')], lines [$($trustedLines -join ' | ')] and segments [$($trustedRotated.Name -join ', ')]." -ForegroundColor Red
                Write-Host "====================================================" -ForegroundColor Cyan
                exit 1
            }
            Remove-Item -LiteralPath $TrustedLog -Force
            $trustedRotated | Remove-Item -Force
        }

        Write-Host "PASS: A mutex owned by Local System, Administrators or the current user is waited on and the log is rotated." -ForegroundColor Green
    }
    finally {
        ${function:Get-ServyLogMutexOwnerSid} = $realOwnerSid
    }
    Write-Host "====================================================" -ForegroundColor Cyan

}
finally {
    # Runs on the success path and on every exit above, so the source tree is left clean.
    Remove-TestArtifacts
}

exit 0
