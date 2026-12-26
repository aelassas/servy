#Requires -Version 5.1

<#
.SYNOPSIS
    Updates the copyright year in LICENSE.txt, Directory.Build.props, and src\Servy.CLI\Servy.psd1.

.DESCRIPTION
    Updates the copyright year using strict [System.IO.File] I/O and Get-FileEncoding.ps1
    (no Get-Content or Set-Content). Preserves each file's detected encoding/BOM
    and line endings, fails loudly if a target file or expected copyright line is missing
    or duplicated, and skips writing files that are already up to date.

.PARAMETER Year
    Optional 4-digit target year (2000-9999). Defaults to the current year on the machine.

.PARAMETER BaseDir
    Optional repository root directory. Defaults to $PSScriptRoot.

.PARAMETER DryRun
    If specified, previews which files would be updated without modifying them on disk.

.EXAMPLE
    .\Update-Year.ps1

.EXAMPLE
    .\Update-Year.ps1 -Year 2027 -DryRun
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [ValidateRange(2000, 9999)]
    [int]$Year = (Get-Date).Year,

    [Parameter(Mandatory = $false)]
    [ValidateNotNullOrEmpty()]
    [string]$BaseDir = $PSScriptRoot,

    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Dot-source Get-FileEncoding.ps1 from the same directory as this script
$encodingHelperPath = Join-Path $PSScriptRoot 'Get-FileEncoding.ps1'
if (-not (Test-Path -LiteralPath $encodingHelperPath)) {
    throw "Critical dependency missing: 'Get-FileEncoding.ps1' was not found at '$encodingHelperPath'."
}
. $encodingHelperPath

# ProviderPath, not Path: the [System.IO.File] calls below cannot open a PSDrive or provider-qualified path
$resolvedBaseDir = (Resolve-Path -LiteralPath $BaseDir).ProviderPath

# Target files and exact single-match regex patterns
# Group 1 = prefix before year, Group 2 = 4-digit year, Group 3 = suffix after year
$targets = @(
    @{
        RelativePath = 'LICENSE.txt'
        Pattern      = '(?m)^(Copyright \(c\) )(\d{4})( Akram El Assas\r?)$'
    },
    @{
        RelativePath = 'Directory.Build.props'
        Pattern      = '(<Copyright>Copyright \u00A9 )(\d{4})( Akram El Assas\. All rights reserved\.</Copyright>)'
    },
    @{
        RelativePath = 'src\Servy.CLI\Servy.psd1'
        Pattern      = "(?m)^(\s*Copyright\s*=\s*'Copyright \u00A9 )(\d{4})( Akram El Assas\. All rights reserved\.'\r?)$"
    }
)

if ($DryRun) {
    Write-Host "DRY-RUN: Checking copyright year -> $Year in: $resolvedBaseDir" -ForegroundColor Yellow
} else {
    Write-Host "Updating copyright year -> $Year in: $resolvedBaseDir" -ForegroundColor Cyan
}

# Pre-validate all files and matches before writing anything (atomic-style guard)
$plan = New-Object System.Collections.Generic.List[object]

foreach ($target in $targets) {
    $fullPath = Join-Path $resolvedBaseDir $target.RelativePath
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "Target file not found: '$fullPath'."
    }

    $sourceEncoding = Get-FileEncoding -Path $fullPath
    $content = [System.IO.File]::ReadAllText($fullPath, $sourceEncoding)

    $regex = New-Object System.Text.RegularExpressions.Regex($target.Pattern)
    $matchesFound = $regex.Matches($content)

    if ($matchesFound.Count -eq 0) {
        throw "Expected copyright pattern not found in '$($target.RelativePath)'."
    }
    if ($matchesFound.Count -gt 1) {
        throw "Expected exactly 1 copyright match in '$($target.RelativePath)', found $($matchesFound.Count)."
    }

    $match = $matchesFound[0]
    $currentYear = $match.Groups[2].Value
    $updatedContent = $content

    if ($currentYear -ne [string]$Year) {
        $replacement = $match.Groups[1].Value + [string]$Year + $match.Groups[3].Value
        $updatedContent = $regex.Replace($content, $replacement, 1)
    }

    $plan.Add([PSCustomObject]@{
        RelativePath   = $target.RelativePath
        FullPath       = $fullPath
        CurrentYear    = $currentYear
        NeedsUpdate    = ($updatedContent -cne $content)
        UpdatedContent = $updatedContent
        TargetEncoding = $sourceEncoding
    })
}

$updatedCount = 0
$unchangedCount = 0

foreach ($item in $plan) {
    if (-not $item.NeedsUpdate) {
        Write-Host "  [UNCHANGED] $($item.RelativePath) (already $($item.CurrentYear))" -ForegroundColor Gray
        $unchangedCount++
        continue
    }

    if ($DryRun) {
        Write-Host "  [DRY-RUN]   $($item.RelativePath): $($item.CurrentYear) -> $Year" -ForegroundColor Yellow
    } else {
        [System.IO.File]::WriteAllText($item.FullPath, $item.UpdatedContent, $item.TargetEncoding)
        Write-Host "  [UPDATED]   $($item.RelativePath): $($item.CurrentYear) -> $Year" -ForegroundColor Green
    }
    $updatedCount++
}

$updatedLabel = if ($DryRun) { 'would be updated' } else { 'updated' }
Write-Host "`nSummary: $updatedCount $updatedLabel, $unchangedCount unchanged." -ForegroundColor Cyan
