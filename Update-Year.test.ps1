#Requires -Version 5.1

<#
.SYNOPSIS
    Unit tests for Update-Year.ps1 (net48 branch).

.DESCRIPTION
    Creates isolated temporary fixtures matching LICENSE.txt, src\Servy.CLI\Servy.psd1,
    and multiple AssemblyInfo.cs files, and verifies year updates, BOM/CRLF preservation,
    exclusion of build folders, idempotency, DryRun, default machine year, error handling,
    and absence of Get-Content / Set-Content commands.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$targetScript = Join-Path $scriptDir 'Update-Year.ps1'

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Update-Year.ps1 Tests (net48)              " -ForegroundColor Cyan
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
        [switch]$OmitAssemblyInfo,
        [switch]$CorruptAssemblyInfo,
        [switch]$DuplicateAssemblyInfoLine,
        [switch]$IncludeExcludedAssemblyInfo
    )

    $cliDir = Join-Path $Root 'src\Servy.CLI'
    $appPropsDir = Join-Path $Root 'src\Servy\Properties'
    $corePropsDir = Join-Path $Root 'src\Servy.Core\Properties'

    [void](New-Item -ItemType Directory -Path $cliDir -Force)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false, $true)
    $utf8Bom   = New-Object System.Text.UTF8Encoding($true, $true)

    if (-not $OmitLicense) {
        $licenseBody = "The MIT License (MIT)`r`n`r`nCopyright (c) $Year Akram El Assas`r`n`r`nPermission is hereby granted...`r`n"
        [System.IO.File]::WriteAllText((Join-Path $Root 'LICENSE.txt'), $licenseBody, $utf8NoBom)
    }

    $psd1Body = "@{`r`n    Author            = 'Akram El Assas'`r`n    Copyright         = 'Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.'`r`n    Description       = 'Released in 2025, maintained since.'`r`n}`r`n"
    [System.IO.File]::WriteAllText((Join-Path $cliDir 'Servy.psd1'), $psd1Body, $utf8Bom)

    if (-not $OmitAssemblyInfo) {
        [void](New-Item -ItemType Directory -Path $appPropsDir -Force)
        [void](New-Item -ItemType Directory -Path $corePropsDir -Force)

        $copyrightLine = if ($CorruptAssemblyInfo) {
            '[assembly: AssemblyCopyright("Some other copyright")]'
        } else {
            "[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.`")]"
        }

        $appInfoBody = "using System.Reflection;`r`n[assembly: AssemblyTitle(`"Servy`")]`r`n$copyrightLine`r`n"
        if ($DuplicateAssemblyInfoLine) {
            $appInfoBody += "$copyrightLine`r`n"
        }
        $appInfoBody += "[assembly: AssemblyVersion(`"11.3.0.0`")]`r`n"

        $coreInfoBody = "using System.Reflection;`r`n[assembly: AssemblyTitle(`"Servy.Core`")]`r`n[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.`")]`r`n// Note: originally created in 2024`r`n"

        [System.IO.File]::WriteAllText((Join-Path $appPropsDir 'AssemblyInfo.cs'), $appInfoBody, $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $corePropsDir 'AssemblyInfo.cs'), $coreInfoBody, $utf8NoBom)
    }

    if ($IncludeExcludedAssemblyInfo) {
        $objDir = Join-Path $Root 'src\Servy\obj\Release\Properties'
        [void](New-Item -ItemType Directory -Path $objDir -Force)
        $excludedBody = "[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) $Year Akram El Assas. All rights reserved.`")]`r`n"
        [System.IO.File]::WriteAllText((Join-Path $objDir 'AssemblyInfo.cs'), $excludedBody, $utf8NoBom)
    }
}

function Test-Utf8Bom {
    param([string]$Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    return ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
}

function Get-UpdateYearError {
    # Runs Update-Year.ps1 and returns the error message, or an empty string when it did not throw
    param([hashtable]$Arguments)
    try {
        & $targetScript @Arguments
    }
    catch {
        return $_.Exception.Message
    }
    return ''
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) "ServyUpdateYearNet48Tests_$([Guid]::NewGuid().ToString('N'))"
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

    # 2. Explicit -Year updates LICENSE.txt, Servy.psd1, and all AssemblyInfo.cs files while skipping obj/
    $dir = Join-Path $tempRoot 'case_explicit'
    New-FixtureRepo -Root $dir -Year '2026' -IncludeExcludedAssemblyInfo
    & $targetScript -BaseDir $dir -Year 2027

    $licensePath  = Join-Path $dir 'LICENSE.txt'
    $psd1Path     = Join-Path $dir 'src\Servy.CLI\Servy.psd1'
    $appInfoPath  = Join-Path $dir 'src\Servy\Properties\AssemblyInfo.cs'
    $coreInfoPath = Join-Path $dir 'src\Servy.Core\Properties\AssemblyInfo.cs'
    $objInfoPath  = Join-Path $dir 'src\Servy\obj\Release\Properties\AssemblyInfo.cs'

    Assert-Condition (-not (Test-Utf8Bom -Path $licensePath))  'LICENSE.txt must not have a UTF-8 BOM.'
    Assert-Condition (Test-Utf8Bom -Path $psd1Path)            'Servy.psd1 must preserve its UTF-8 BOM.'
    Assert-Condition (-not (Test-Utf8Bom -Path $appInfoPath))  'Servy AssemblyInfo.cs must not have a UTF-8 BOM.'
    Assert-Condition (-not (Test-Utf8Bom -Path $coreInfoPath)) 'Servy.Core AssemblyInfo.cs must not have a UTF-8 BOM.'

    $license  = [System.IO.File]::ReadAllText($licensePath, $utf8NoBom)
    $psd1     = [System.IO.File]::ReadAllText($psd1Path, $utf8Bom)
    $appInfo  = [System.IO.File]::ReadAllText($appInfoPath, $utf8NoBom)
    $coreInfo = [System.IO.File]::ReadAllText($coreInfoPath, $utf8NoBom)
    $objInfo  = [System.IO.File]::ReadAllText($objInfoPath, $utf8NoBom)

    Assert-Condition ($license.Contains("Copyright (c) 2027 Akram El Assas`r`n")) 'LICENSE.txt year or CRLF mismatch.'
    Assert-Condition ($psd1.Contains("Copyright         = 'Copyright $([char]0x00A9) 2027 Akram El Assas. All rights reserved.'`r`n")) 'Servy.psd1 year, symbol, or CRLF mismatch.'
    Assert-Condition ($psd1.Contains('Released in 2025')) 'Unrelated year in Servy.psd1 must not be modified.'
    Assert-Condition ($appInfo.Contains("[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) 2027 Akram El Assas. All rights reserved.`")]`r`n")) 'Servy AssemblyInfo.cs year, symbol, or CRLF mismatch.'
    Assert-Condition ($coreInfo.Contains("[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) 2027 Akram El Assas. All rights reserved.`")]`r`n")) 'Servy.Core AssemblyInfo.cs year, symbol, or CRLF mismatch.'
    Assert-Condition ($coreInfo.Contains('originally created in 2024')) 'Unrelated year in AssemblyInfo.cs must not be modified.'
    Assert-Condition ($objInfo.Contains("Copyright $([char]0x00A9) 2026")) 'Excluded obj/ AssemblyInfo.cs must not be modified.'
    Write-Host "  [OK] Updates all targets to explicit -Year, preserves BOM/CRLF, and skips obj/" -ForegroundColor Gray

    # 3. Default machine year when -Year is omitted
    $dir = Join-Path $tempRoot 'case_default_year'
    New-FixtureRepo -Root $dir -Year '2020'
    $expectedYear = (Get-Date).Year
    & $targetScript -BaseDir $dir

    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    $appInfo = [System.IO.File]::ReadAllText((Join-Path $dir 'src\Servy\Properties\AssemblyInfo.cs'), $utf8NoBom)
    Assert-Condition ($license.Contains("Copyright (c) $expectedYear Akram El Assas")) "Expected default year $expectedYear in LICENSE.txt."
    Assert-Condition ($appInfo.Contains("Copyright $([char]0x00A9) $expectedYear Akram El Assas. All rights reserved.")) "Expected default year $expectedYear in AssemblyInfo.cs."
    Write-Host "  [OK] Defaults to current machine year ($expectedYear) when -Year is omitted" -ForegroundColor Gray

    # 4. Idempotent re-run does not rewrite unchanged files
    $dir = Join-Path $tempRoot 'case_idempotent'
    New-FixtureRepo -Root $dir -Year '2028'
    $appInfoPath = Join-Path $dir 'src\Servy\Properties\AssemblyInfo.cs'
    $fixedTime = [DateTime]::UtcNow.AddMinutes(-10)
    [System.IO.File]::SetLastWriteTimeUtc($appInfoPath, $fixedTime)
    $beforeTicks = [System.IO.File]::GetLastWriteTimeUtc($appInfoPath).Ticks

    & $targetScript -BaseDir $dir -Year 2028

    $afterTicks = [System.IO.File]::GetLastWriteTimeUtc($appInfoPath).Ticks
    Assert-Condition ($beforeTicks -eq $afterTicks) "Unchanged file should not be rewritten (before: $beforeTicks, after: $afterTicks)."
    Write-Host "  [OK] Idempotent re-run does not rewrite unchanged files" -ForegroundColor Gray

    # 5. -DryRun previews without modifying files
    $dir = Join-Path $tempRoot 'case_dryrun'
    New-FixtureRepo -Root $dir -Year '2026'
    & $targetScript -BaseDir $dir -Year 2030 -DryRun

    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    $appInfo = [System.IO.File]::ReadAllText((Join-Path $dir 'src\Servy\Properties\AssemblyInfo.cs'), $utf8NoBom)
    Assert-Condition ($license.Contains('Copyright (c) 2026 Akram El Assas')) 'DryRun must not modify LICENSE.txt.'
    Assert-Condition ($appInfo.Contains("Copyright $([char]0x00A9) 2026")) 'DryRun must not modify AssemblyInfo.cs.'
    Write-Host "  [OK] -DryRun previews changes without modifying files" -ForegroundColor Gray

    # 6. Throws when LICENSE.txt is missing
    $dir = Join-Path $tempRoot 'case_missing_license'
    New-FixtureRepo -Root $dir -Year '2026' -OmitLicense
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when LICENSE.txt is missing.'
    Write-Host "  [OK] Throws when LICENSE.txt is missing" -ForegroundColor Gray

    # 7. Throws when no AssemblyInfo.cs files exist
    $dir = Join-Path $tempRoot 'case_no_assemblyinfo'
    New-FixtureRepo -Root $dir -Year '2026' -OmitAssemblyInfo
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when no AssemblyInfo.cs files are found.'
    Write-Host "  [OK] Throws when no AssemblyInfo.cs files are found" -ForegroundColor Gray

    # 8. Throws when AssemblyInfo.cs pattern is missing without modifying other files
    $dir = Join-Path $tempRoot 'case_bad_assemblyinfo'
    New-FixtureRepo -Root $dir -Year '2026' -CorruptAssemblyInfo
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when AssemblyInfo.cs pattern is missing.'
    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    Assert-Condition ($license.Contains('Copyright (c) 2026 Akram El Assas')) 'LICENSE.txt must remain untouched on pre-validation failure.'
    Write-Host "  [OK] Throws when AssemblyInfo.cs pattern is missing without modifying other files" -ForegroundColor Gray

    # 9. Throws when AssemblyInfo.cs has duplicate copyright lines
    $dir = Join-Path $tempRoot 'case_duplicate'
    New-FixtureRepo -Root $dir -Year '2026' -DuplicateAssemblyInfoLine
    $threw = $false
    try {
        & $targetScript -BaseDir $dir -Year 2027
    }
    catch {
        $threw = $true
    }
    Assert-Condition $threw 'Expected exception when AssemblyInfo.cs has duplicate copyright lines.'
    Write-Host "  [OK] Throws when AssemblyInfo.cs has duplicate copyright lines" -ForegroundColor Gray

    # 10. Rejects out-of-range -Year parameter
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

    # 11. A BOM on LICENSE.txt and a missing BOM on Servy.psd1 are both kept, and so are LF line endings
    # Arrange
    $dir = Join-Path $tempRoot 'case_detected_encoding'
    New-FixtureRepo -Root $dir -Year '2026'
    $licensePath = Join-Path $dir 'LICENSE.txt'
    $psd1Path    = Join-Path $dir 'src\Servy.CLI\Servy.psd1'
    $licenseLf   = [System.IO.File]::ReadAllText($licensePath, $utf8NoBom).Replace("`r`n", "`n")
    $psd1Text    = [System.IO.File]::ReadAllText($psd1Path, $utf8Bom)
    [System.IO.File]::WriteAllText($licensePath, $licenseLf, $utf8Bom)
    [System.IO.File]::WriteAllText($psd1Path, $psd1Text, $utf8NoBom)

    # Act
    & $targetScript -BaseDir $dir -Year 2027

    # Assert
    Assert-Condition (Test-Utf8Bom -Path $licensePath)     'LICENSE.txt must keep the BOM it had.'
    Assert-Condition (-not (Test-Utf8Bom -Path $psd1Path)) 'Servy.psd1 must not gain a BOM it did not have.'
    $license = [System.IO.File]::ReadAllText($licensePath, $utf8Bom)
    Assert-Condition ($license -ceq $licenseLf.Replace('2026', '2027')) 'LICENSE.txt must change in the year only and keep LF line endings.'
    Write-Host "  [OK] Keeps the detected BOM and LF line endings of each file" -ForegroundColor Gray

    # 12. -DryRun and an up-to-date re-run leave every target byte-identical, and -DryRun says so in its summary
    foreach ($case in @(@{ Name = 'dryrun'; Year = 2030; DryRun = $true }, @{ Name = 'uptodate'; Year = 2026; DryRun = $false })) {
        # Arrange
        $dir = Join-Path $tempRoot "case_untouched_$($case.Name)"
        New-FixtureRepo -Root $dir -Year '2026'
        $files  = @('LICENSE.txt', 'src\Servy\Properties\AssemblyInfo.cs', 'src\Servy.CLI\Servy.psd1') | ForEach-Object { Join-Path $dir $_ }
        $stamp  = [DateTime]::UtcNow.AddMinutes(-10)
        $before = @($files | ForEach-Object { [System.IO.File]::SetLastWriteTimeUtc($_, $stamp); [System.IO.File]::GetLastWriteTimeUtc($_).Ticks })

        # Act
        $output = (& $targetScript -BaseDir $dir -Year $case.Year -DryRun:$case.DryRun 6>&1 | Out-String)

        # Assert
        $after = @($files | ForEach-Object { [System.IO.File]::GetLastWriteTimeUtc($_).Ticks })
        Assert-Condition (($before -join ',') -eq ($after -join ',')) "No target may be written in case '$($case.Name)'."
        Assert-Condition ($output.Contains('would be updated') -eq $case.DryRun) "Wrong summary wording in case '$($case.Name)'."
    }
    Write-Host "  [OK] -DryRun and an up-to-date re-run write none of the targets" -ForegroundColor Gray

    # 13. Each failure names its cause and leaves the other targets untouched
    $failureCases = @(
        @{ Name = 'missing_psd1'; File = 'src\Servy.CLI\Servy.psd1'; Edit = 'delete';    Expect = 'Target file not found' },
        @{ Name = 'no_match';     File = 'src\Servy\Properties\AssemblyInfo.cs'; Edit = 'corrupt';   Expect = 'Expected copyright pattern not found' },
        @{ Name = 'two_matches';  File = 'src\Servy\Properties\AssemblyInfo.cs'; Edit = 'duplicate'; Expect = 'Expected exactly 1 copyright match' }
    )
    foreach ($case in $failureCases) {
        # Arrange
        $dir = Join-Path $tempRoot "case_failure_$($case.Name)"
        New-FixtureRepo -Root $dir -Year '2026'
        $path = Join-Path $dir $case.File
        if ($case.Edit -eq 'delete') {
            Remove-Item -LiteralPath $path
        } else {
            $text = [System.IO.File]::ReadAllText($path, $utf8NoBom)
            $text = if ($case.Edit -eq 'corrupt') { $text.Replace('Akram El Assas. All', 'Someone Else. All') } else { $text + $text }
            [System.IO.File]::WriteAllText($path, $text, $utf8NoBom)
        }

        # Act
        $message = Get-UpdateYearError -Arguments @{ BaseDir = $dir; Year = 2027 }

        # Assert
        Assert-Condition ("$message".Contains($case.Expect)) "Case '$($case.Name)': expected '$($case.Expect)', got '$message'."
        $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
        Assert-Condition ($license.Contains('Copyright (c) 2026 Akram El Assas')) "Case '$($case.Name)': LICENSE.txt must remain untouched."
    }
    Write-Host "  [OK] Failures name their cause and leave the other targets untouched" -ForegroundColor Gray

    # 14. -Year accepts 2000 and 9999 and rejects the values just outside
    foreach ($case in @(@{ Year = 1999; Valid = $false }, @{ Year = 2000; Valid = $true }, @{ Year = 9999; Valid = $true }, @{ Year = 10000; Valid = $false })) {
        # Arrange
        $dir = Join-Path $tempRoot "case_range_$($case.Year)"
        New-FixtureRepo -Root $dir -Year '2026'

        # Act
        $message = Get-UpdateYearError -Arguments @{ BaseDir = $dir; Year = $case.Year }

        # Assert
        $expectedYear = if ($case.Valid) { $case.Year } else { 2026 }
        $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
        Assert-Condition ([string]::IsNullOrEmpty($message) -eq $case.Valid) "Year $($case.Year): unexpected result '$message'."
        Assert-Condition ($license.Contains("Copyright (c) $expectedYear Akram El Assas")) "Year $($case.Year): expected $expectedYear in LICENSE.txt."
    }
    Write-Host "  [OK] -Year accepts 2000-9999 only" -ForegroundColor Gray

    # 15. -BaseDir on a PSDrive resolves to the real file system path
    # Arrange
    $dir = Join-Path $tempRoot 'case_psdrive'
    New-FixtureRepo -Root $dir -Year '2026'
    [void](New-PSDrive -Name 'ServyYear' -PSProvider FileSystem -Root $dir)

    # Act
    try {
        $message = Get-UpdateYearError -Arguments @{ BaseDir = 'ServyYear:\'; Year = 2027 }
    }
    finally {
        Remove-PSDrive -Name 'ServyYear'
    }

    # Assert
    $license = [System.IO.File]::ReadAllText((Join-Path $dir 'LICENSE.txt'), $utf8NoBom)
    Assert-Condition ([string]::IsNullOrEmpty($message)) "A PSDrive -BaseDir must work, got '$message'."
    Assert-Condition ($license.Contains('Copyright (c) 2027 Akram El Assas')) 'LICENSE.txt must be updated through a PSDrive -BaseDir.'
    Write-Host "  [OK] Accepts a PSDrive path as -BaseDir" -ForegroundColor Gray

    # 16. Every excluded folder is skipped, but a repository that itself lives under such a folder is not
    # Arrange
    $dir = Join-Path $tempRoot 'packages\case_excluded'
    New-FixtureRepo -Root $dir -Year '2026'
    $excludedFiles = foreach ($name in @('bin', 'obj', '.git', 'packages', 'node_modules', 'artifacts')) {
        $excludedDir = Join-Path $dir "src\Servy\$name\Properties"
        [void](New-Item -ItemType Directory -Path $excludedDir -Force)
        $excludedFile = Join-Path $excludedDir 'AssemblyInfo.cs'
        [System.IO.File]::WriteAllText($excludedFile, "[assembly: AssemblyCopyright(`"Copyright $([char]0x00A9) 2026 Akram El Assas. All rights reserved.`")]`r`n", $utf8NoBom)
        $excludedFile
    }

    # Act
    & $targetScript -BaseDir $dir -Year 2027

    # Assert
    foreach ($excludedFile in $excludedFiles) {
        Assert-Condition ([System.IO.File]::ReadAllText($excludedFile, $utf8NoBom).Contains(' 2026 ')) "Excluded file must not be modified: $excludedFile"
    }
    $appInfo = [System.IO.File]::ReadAllText((Join-Path $dir 'src\Servy\Properties\AssemblyInfo.cs'), $utf8NoBom)
    Assert-Condition ($appInfo.Contains("Copyright $([char]0x00A9) 2027")) 'AssemblyInfo.cs must be updated when the repository is under a folder named packages.'
    Write-Host "  [OK] Skips every excluded folder below the repository root only" -ForegroundColor Gray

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
