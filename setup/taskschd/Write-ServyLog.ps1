#Requires -Version 5.1

<#
.SYNOPSIS
    Safely writes log messages with UTF-8 encoding and performs size-based rotation.
#>
function Write-ServyLog {
    param(
        [Parameter(Mandatory=$true)][string]$FilePath,
        [Parameter(Mandatory=$true)][string]$Message,
        [int]$MaxSizeBytes   = 10485760, # 10 MB limit, matches AppConfig.DefaultRotationSizeMB
        [int]$MaxBackupFiles = 10
    )

    try {
        # Normalize the path for consistent Mutex hashing
        $absPath = [System.IO.Path]::GetFullPath($FilePath)

        # Create a deterministic, valid system Mutex name from the file path.
        # We use a SHA256 hash to ensure the Mutex name is unique to the file but avoids Win32
        # invalid Mutex characters (like backslashes) or path length limits.
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hashBytes  = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($absPath.ToLowerInvariant()))
            $hashString = [System.BitConverter]::ToString($hashBytes).Replace('-', '')
        } finally {
            $sha.Dispose()
        }

        try {
            $opened = New-ServyLogMutex -Name "Global\ServyLog_$hashString"
        } catch [System.UnauthorizedAccessException] {
            # Creating a Global\ mutex needs no privilege, but opening one that another account created first is refused
            # when its default DACL does not admit this user; fall back to a per-session name.
            $opened = New-ServyLogMutex -Name "Local\ServyLog_$hashString"
        }
        $mutex = $opened.Mutex
        $hasLock = $false

        try {
            # The name is predictable from the log path, so any local user can create the mutex first and hold it to make
            # every entry time out (#8409). Only wait on a mutex this call created, or one owned by Local System,
            # Administrators or the current user; whichever name was opened above, Global\ or Local\.
            $untrustedOwner = $null
            if (-not $opened.CreatedNew) {
                try {
                    $ownerSid = Get-ServyLogMutexOwnerSid -Mutex $mutex
                } catch {
                    # A creator can withhold READ_CONTROL from its DACL; an owner that cannot be read is not a trusted one.
                    $ownerSid = 'an unreadable owner'
                }
                if ($null -ne $ownerSid -and @('S-1-5-18', 'S-1-5-32-544') -notcontains $ownerSid) {
                    $currentSid = $null
                    try {
                        $currentSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
                    } catch [System.PlatformNotSupportedException] {
                        # Windows identities exist only on Windows; no SID matches the owner then.
                        $currentSid = $null
                    }
                    if ($ownerSid -ne $currentSid) {
                        $untrustedOwner = $ownerSid
                    }
                }
            }

            if ($null -ne $untrustedOwner) {
                # Do not wait on a lock someone else controls: write without it, and skip rotation, which is the only
                # step that needs the cross-process lock (the FileShare.None open below still prevents interleaving).
                Write-Warning "Servy Logging: the log mutex for $absPath is owned by $untrustedOwner, not Local System, Administrators or the current user. Writing without the cross-process lock and skipping rotation."
            } else {
                # Wait up to 10 seconds for the lock to clear high-contention traffic jams
                try {
                    $hasLock = $mutex.WaitOne(10000)
                }
                catch [System.Threading.AbandonedMutexException] {
                    # Previous owner was killed mid-write; we now own the mutex. Proceed.
                    $hasLock = $true
                    Write-Warning "Servy Logging: recovered an abandoned log mutex for $absPath."
                }
                if (-not $hasLock) {
                    # Fail gracefully: log a warning to the console so the admin knows
                    # why the file was skipped, but allow the calling task to proceed.
                    Write-Warning "Servy Logging: Mutex timeout after 10s for $absPath. Log entry dropped to prevent service stall."
                    return
                }
            }

            $logDir = Split-Path $absPath
            if (-not [string]::IsNullOrEmpty($logDir) -and -not (Test-Path -LiteralPath $logDir)) {
                New-Item -ItemType Directory -Path $logDir -Force | Out-Null
            }

            $inv = [System.Globalization.CultureInfo]::InvariantCulture

            # Handle log rotation if it exceeds max size (Now safely inside the Mutex; skipped without it)
            if ($hasLock -and (Test-Path -LiteralPath $absPath)) {
                $fileInfo = Get-Item -LiteralPath $absPath
                if ($fileInfo.Length -gt $MaxSizeBytes) {
                    # Rotate using local time to maintain chronologic consistency
                    # Format string matches RotatingStreamWriter.RotationTimestampFormat (yyyyMMdd_HHmmss)
                    $localTime = (Get-Date).ToString('yyyyMMdd_HHmmss', $inv)
                    $ext = [System.IO.Path]::GetExtension($absPath)
                    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($absPath)

                    # Format: FileName_20260501_062849.log
                    $rotatedFileName = "{0}_{1}{2}" -f $baseName, $localTime, $ext
                    $target = Join-Path $logDir $rotatedFileName

                    if ([System.IO.File]::Exists($target)) {
                        $attempt = 0
                        do {
                            Start-Sleep -Milliseconds 100
                            $localTime = (Get-Date).ToString('yyyyMMdd_HHmmss', $inv)
                            $rotatedFileName = "{0}_{1}{2}" -f $baseName, $localTime, $ext
                            $target = Join-Path $logDir $rotatedFileName
                            $attempt++
                        } while ([System.IO.File]::Exists($target) -and $attempt -lt 100)
                    }

                    # Use .NET IO for atomic renaming; Rename-Item can exhibit quirky behavior under load
                    [System.IO.File]::Move($absPath, $target)

                    if ($MaxBackupFiles -gt 0) {
                        $rotatedPattern = "${baseName}_*${ext}"
                        $stampRe = '^' + [regex]::Escape($baseName) + '_\d{8}_\d{6}' + [regex]::Escape($ext) + '$'
                        Get-ChildItem -LiteralPath $logDir -Filter $rotatedPattern -ErrorAction SilentlyContinue |
                            Where-Object { $_.Name -match $stampRe } |
                            Sort-Object LastWriteTime -Descending |
                            Select-Object -Skip $MaxBackupFiles |
                            Remove-Item -Force -ErrorAction SilentlyContinue
                    }
                }
            }

            # Enforce consistent UTF-8 logging with no BOM/UTF-16LE mix-ups
            $useLocal = $false   # mirrors AppConfig.DefaultUseLocalTimeForRotation
            $now      = if ($useLocal) { Get-Date } else { (Get-Date).ToUniversalTime() }
            $tz       = if ($useLocal) { $now.ToString('zzz', $inv) } else { 'Z' }
            $timestampedMsg = "[$($now.ToString('yyyy-MM-dd HH:mm:ss.fff', $inv))$tz] $Message"

            # Use FileStream with FileShare.None inside the Mutex lock.
            # This completely eliminates interleaved lines or swallowed "file in use" exceptions.
            # Without the lock another writer can hold the file for a moment, so a sharing violation is retried a few
            # times, 15 ms apart (#8409); under the lock the first open is the only one.
            $openAttempts = if ($hasLock) { 1 } else { 5 }
            for ($openAttempt = 1; ; $openAttempt++) {
                try {
                    $fs = New-Object System.IO.FileStream($absPath, [System.IO.FileMode]::Append, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
                    break
                } catch [System.IO.IOException] {
                    if ($openAttempt -ge $openAttempts) {
                        throw
                    }
                    Start-Sleep -Milliseconds 15
                }
            }
            try {
                $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
                $sw = New-Object System.IO.StreamWriter($fs, $utf8NoBom)
                try {
                    $sw.WriteLine($timestampedMsg)
                    $sw.Flush()
                } finally {
                    $sw.Dispose()
                }
            } finally {
                $fs.Dispose()
            }
        }
        finally {
            if ($hasLock) {
                $mutex.ReleaseMutex()
            }
            $mutex.Dispose()
        }
    }
    catch {
        # Silent fail-safe for the ultimate fallback layer to avoid crashing the caller
        Write-Warning "Servy Critical Logging Failure: $_"
    }
}

<#
.SYNOPSIS
    Opens or creates the named log mutex and says whether this call created it.
.DESCRIPTION
    Wraps the System.Threading.Mutex(bool, string, out bool) constructor and forwards its result unchanged;
    the test suite replaces it to reach the Local\ fallback in Write-ServyLog.
.PARAMETER Name
    The full mutex name, including its Global\ or Local\ prefix.
.OUTPUTS
    PSCustomObject. Mutex (the unowned System.Threading.Mutex) and CreatedNew (true when this call created it).
#>
function New-ServyLogMutex {
    param(
        [Parameter(Mandatory=$true)][string]$Name
    )

    $createdNew = $false
    $mutex = [System.Threading.Mutex]::new($false, $Name, [ref]$createdNew)
    return [pscustomobject]@{ Mutex = $mutex; CreatedNew = $createdNew }
}

<#
.SYNOPSIS
    Returns the owner SID of a log mutex, or $null where named objects carry no ACL.
.DESCRIPTION
    Wraps the mutex's GetAccessControl().GetOwner() and forwards the owner unchanged. Windows PowerShell 5.1
    exposes GetAccessControl() on the mutex itself; PowerShell 7 exposes it as
    System.Threading.ThreadingAclExtensions.GetAccessControl, which throws PlatformNotSupportedException off
    Windows. The test suite replaces this function to stand in for a mutex another account created.
.PARAMETER Mutex
    The open log mutex.
.OUTPUTS
    System.String. The owner SID, for example S-1-5-18, or $null when the platform has no object ACLs.
#>
function Get-ServyLogMutexOwnerSid {
    param(
        [Parameter(Mandatory=$true)][System.Threading.Mutex]$Mutex
    )

    try {
        if ($Mutex.PSObject.Methods['GetAccessControl']) {
            $security = $Mutex.GetAccessControl()
        } else {
            $security = [System.Threading.ThreadingAclExtensions]::GetAccessControl($Mutex)
        }
    } catch [System.PlatformNotSupportedException] {
        return $null
    }
    return $security.GetOwner([System.Security.Principal.SecurityIdentifier]).Value
}
