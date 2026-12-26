#Requires -Version 5.1

<#
.SYNOPSIS
    Unit tests for Update-Year.ps1.

.DESCRIPTION
    Creates isolated temporary fixtures matching LICENSE.txt, Directory.Build.props,
    and src\Servy.CLI\Servy.psd1 and verifies year updates, BOM preservation,
    CRLF preservation, idempotency, DryRun, default machine year, error handling,
    and absence of Get-Content / Set-Content commands.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$targetScript = Join-Path $scriptDir 'Update-Year.ps1'

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Update-Year.ps1 Tests                      " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

if (-not (Test-Path -LiteralPath $targetScript)) {
    Write-Host "FAIL: Update-Year.ps1 was not found at path: $targetScript" -ForegroundColor Red
    exit 1
}

function Assert-Condition {
    param(
        [bool]$Condition,
        [string]$Message
    )

    if (-not $Condition) {
        Write-Host "FAIL: $Message" -ForegroundColor Red
        exit 1
    }
}

function New-FixtureRepo {
    param(
        [string]$Root,
        [string]$Year = '2026',
        [switch]$OmitLicense,
        [switch]$CorruptProps,
        [switch]$DuplicateLicenseLine
    )

    $cliDir = Join-Path $Root 'src\Servy.CLI'
    [void](New-Item -ItemType Directory -Path $cliDir -Force)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false, $true)
    $utf8Bom   = New-Object System.Text.UTF8Encoding($true, $true)

    if (-not $OmitLicense) {
        $licenseBody = "The MIT License (MIT)`r`n`r`nCopyright (c) $Year Akram El Assas`r`n"
        if ($DuplicateLicenseLine) {
            $licenseBody += "Copyright (c) $Year Akram El Assas`r`n"
        }
        $licenseBody += "`r`nPermission is hereby granted...`r`n"
        [System.IO.File]::WriteAllText((Join-Path $Root 'LICENSE.txt'), $licenseBody, $utf8NoBom)
    }

    $copyrightLine = if ($CorruptProps) {
        "    <Copyright>Some other text</Copyright>"
    } else {
        "    <Copyright>Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.</Copyright>"
    }
    $propsBody = "<Project>`r`n  <PropertyGroup>`r`n    <Company>Akram El Assas</Company>`r`n    <Version>11.3.0</Version>`r`n$copyrightLine`r`n  </PropertyGroup>`r`n</Project>`r`n"
    [System.IO.File]::WriteAllText((Join-Path $Root 'Directory.Build.props'), $propsBody, $utf8NoBom)

    $psd1Body = "@{`r`n    Author            = 'Akram El Assas'`r`n    Copyright         = 'Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.'`r`n    Description       = 'Released in 2025, maintained since.'`r`n}`r`n"
    [System.IO.File]::WriteAllText((Join-Path $cliDir 'Servy.psd1'), $psd1Body, $utf8Bom)
}

function Test-Utf8Bom {
    param([string]$Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    return ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) "ServyUpdateYearTests_$([Guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory -Path $tempRoot -Force)

try {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false, $true)
    $utf8Bom   = New-Object System.Text.UTF8Encoding($true, $true)

    # 1. Verify via AST that no actual Get-Content / Set-Content commands are invoked
    $tokens = $null
    $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($targetScript, [ref]$tokens, [ref]$parseErrors)
    Assert-Condition ($parseErrors.Count -eq 0) "Update-Year.ps1 failed to parse: $($parseErrors -join '; ')"

    $forbiddenCommands = $ast.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.CommandAst] -and
        $node.GetCommandName() -in @('Get-Content', 'Set-Content')
    }, $true)

    Assert-Condition ($forbiddenCommands.Count -eq 0) 'Update-Year.ps1 must not call Get-Content or Set-Content.'
    Write-Host "  [OK] Script does not invoke Get-Content or Set-Content" -ForegroundColor Gray

    # 2. Explicit -Year update preserves BOM and CRLF
    $dir = Join-Path $tempRoot 'case_explicit'
    New-FixtureRepo -Root $dir -Year '2026'
    & $targetScript -BaseDir $dir -Year 2027

    $licensePath = Join-Path $dir 'LICENSE.txt'
    $propsPath   = Join-Path $dir 'Directory.Build.props'
    $psd1Path    = Join-Path $dir 'src\Servy.CLI\Servy.psd1'

    Assert-Condition (-not (Test-Utf8Bom -Path $licensePath)) 'LICENSE.txt must not have a UTF-8 BOM.'
    Assert-Condition (-not (Test-Utf8Bom -Path $propsPath))   'Directory.Build.props must not have a UTF-8 BOM.'
    Assert-Condition (Test-Utf8Bom -Path $psd1Path)           'Servy.psd1 must preserve its UTF-8 BOM.'

    $license = [System.IO.File]::ReadAllText($licensePath, $utf8NoBom)
    $props   = [System.IO.File]::ReadAllText($propsPath, $utf8NoBom)
    $psd1    = [System.IO.File]::ReadAllText($psd1Path, $utf8Bom)

    Assert-Condition ($license.Contains("Copyright (c) 2027 Akram El Assas`r`n")) 'LICENSE.txt year or CRLF mismatch.'
    Assert-Condition ($props.Contains("<Copyright>Copyright $([char]0x00A9) 2027 Akram El Assas. All rights reserved.</Copyright>`r`n")) 'Directory.Build.props year, symbol, or CRLF mismatch.'
    Assert-Condition ($psd1.Contains("Copyright         = 'Copyright $([char]0x00A9) 2027 Akram El Assas. All rights reserved.'`r`n")) 'Servy.psd1 year, symbol, or CRLF mismatch.'
    Assert-Condition ($psd1.Contains('Released in 2025')) 'Unrelated year in Servy.psd1 must not be modified.'
    Write-Host "  [OK] Updates all three files to explicit -Year and preserves BOM and CRLF" -ForegroundColor Gray

    # 3. Default machine year when -Year is omitted
    $dir = Join-Path $tempRoot 'case_default_year'
    New-FixtureRepo -Root $dir -Year '2020'
    $expectedYear = (Get-Date).Year
    & $targetScript -BaseDir $dir

    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    Assert-Condition ($license.Contains("Copyright (c) $expectedYear Akram El Assas")) "Expected default year $expectedYear."
    Write-Host "  [OK] Defaults to current machine year ($expectedYear) when -Year is omitted" -ForegroundColor Gray

    # 4. Idempotent re-run does not rewrite unchanged files
    $dir = Join-Path $tempRoot 'case_idempotent'
    New-FixtureRepo -Root $dir -Year '2028'
    $licensePath = Join-Path $dir 'LICENSE.txt'
    $fixedTime = [DateTime]::UtcNow.AddMinutes(-10)
    [System.IO.File]::SetLastWriteTimeUtc($licensePath, $fixedTime)
    $beforeTicks = [System.IO.File]::GetLastWriteTimeUtc($licensePath).Ticks

    & $targetScript -BaseDir $dir -Year 2028

    $afterTicks = [System.IO.File]::GetLastWriteTimeUtc($licensePath).Ticks
    Assert-Condition ($beforeTicks -eq $afterTicks) "Unchanged file should not be rewritten (before: $beforeTicks, after: $afterTicks)."
    Write-Host "  [OK] Idempotent re-run does not rewrite unchanged files" -ForegroundColor Gray

    # 5. -DryRun previews without modifying files
    $dir = Join-Path $tempRoot 'case_dryrun'
    New-FixtureRepo -Root $dir -Year '2026'
    & $targetScript -BaseDir $dir -Year 2030 -DryRun

    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    Assert-Condition ($license.Contains('Copyright (c) 2026 Akram El Assas')) 'DryRun must not modify LICENSE.txt.'
    Write-Host "  [OK] -DryRun previews changes without modifying files" -ForegroundColor Gray

    # 6. Throws when a target file is missing
    $dir = Join-Path $tempRoot 'case_missing'
    New-FixtureRepo -Root $dir -Year '2026' -OmitLicense
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when LICENSE.txt is missing.'
    Write-Host "  [OK] Throws when a target file is missing" -ForegroundColor Gray

    # 7. Throws when pattern is missing without modifying other files
    $dir = Join-Path $tempRoot 'case_bad_pattern'
    New-FixtureRepo -Root $dir -Year '2026' -CorruptProps
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when Directory.Build.props pattern is missing.'
    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    Assert-Condition ($license.Contains('Copyright (c) 2026 Akram El Assas')) 'LICENSE.txt must remain untouched on pre-validation failure.'
    Write-Host "  [OK] Throws when copyright pattern is missing without modifying other files" -ForegroundColor Gray

    # 8. Throws when copyright pattern appears more than once
    $dir = Join-Path $tempRoot 'case_duplicate'
    New-FixtureRepo -Root $dir -Year '2026' -DuplicateLicenseLine
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when LICENSE.txt has duplicate copyright lines.'
    Write-Host "  [OK] Throws when copyright pattern appears more than once" -ForegroundColor Gray

    # 9. Rejects out-of-range -Year parameter
    $dir = Join-Path $tempRoot 'case_invalid_year'
    New-FixtureRepo -Root $dir -Year '2026'
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 1999
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected parameter validation failure for year 1999.'
    Write-Host "  [OK] Rejects out-of-range -Year parameter" -ForegroundColor Gray

    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "SUCCESS: Update-Year.ps1 validated successfully!" -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan
}
catch {
    Write-Host "`n====================================================" -ForegroundColor Cyan
    Write-Host "FAIL: Unexpected error during execution: $_" -ForegroundColor Red
    Write-Host "====================================================" -ForegroundColor Cyan
    exit 1
}
finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force
    }
}
