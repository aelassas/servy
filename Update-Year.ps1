#Requires -Version 5.1

<#
.SYNOPSIS
    Updates the copyright year in LICENSE.txt, src\Servy.CLI\Servy.psd1, and all AssemblyInfo.cs files.

.DESCRIPTION
    Updates the copyright year across the net48 branch using strict [System.IO.File] I/O
    and Get-FileEncoding.ps1. Preserves each file's encoding/BOM and line endings,
    pre-validates every target before writing, and skips files that are already up to date.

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

# Exclude build, VCS, and dependency folders when scanning for AssemblyInfo.cs
$excludedDirRegex = '[\\/](bin|obj|\.git|packages|node_modules|artifacts)([\\/]|$)'

$assemblyInfoPattern = '(?m)^(\s*\[assembly:\s*AssemblyCopyright\("Copyright \u00A9 )(\d{4})( Akram El Assas\. All rights reserved\."\)\]\r?)$'

# Fixed targets
$targets = New-Object System.Collections.Generic.List[hashtable]
$targets.Add(@{
    RelativePath = 'LICENSE.txt'
    FullPath     = Join-Path $resolvedBaseDir 'LICENSE.txt'
    Pattern      = '(?m)^(Copyright \(c\) )(\d{4})( Akram El Assas\r?)$'
})
$targets.Add(@{
    RelativePath = 'src\Servy.CLI\Servy.psd1'
    FullPath     = Join-Path $resolvedBaseDir 'src\Servy.CLI\Servy.psd1'
    Pattern      = "(?m)^(\s*Copyright\s*=\s*'Copyright \u00A9 )(\d{4})( Akram El Assas\. All rights reserved\.'\r?)$"
})

# Discover all AssemblyInfo.cs files in the repository
$assemblyInfoFiles = @(
    Get-ChildItem -LiteralPath $resolvedBaseDir -Recurse -File -Filter 'AssemblyInfo.cs' -ErrorAction Stop |
        Where-Object {
            $rel = $_.FullName.Substring($resolvedBaseDir.Length).TrimStart([char]92, [char]47)
            $rel -notmatch $excludedDirRegex
        } |
        Sort-Object -Property FullName
)

if ($assemblyInfoFiles.Count -eq 0) {
    throw "No 'AssemblyInfo.cs' files were found under '$resolvedBaseDir'."
}

foreach ($file in $assemblyInfoFiles) {
    $relativePath = $file.FullName.Substring($resolvedBaseDir.Length).TrimStart([char]92, [char]47)
    $targets.Add(@{
        RelativePath = $relativePath
        FullPath     = $file.FullName
        Pattern      = $assemblyInfoPattern
    })
}

if ($DryRun) {
    Write-Host "DRY-RUN: Checking copyright year -> $Year in: $resolvedBaseDir" -ForegroundColor Yellow
} else {
    Write-Host "Updating copyright year -> $Year in: $resolvedBaseDir" -ForegroundColor Cyan
}

# Pre-validate all files and matches before writing anything (atomic-style guard)
$plan = New-Object System.Collections.Generic.List[object]

foreach ($target in $targets) {
    if (-not (Test-Path -LiteralPath $target.FullPath -PathType Leaf)) {
        throw "Target file not found: '$($target.FullPath)'."
    }

    $sourceEncoding = Get-FileEncoding -Path $target.FullPath
    $content = [System.IO.File]::ReadAllText($target.FullPath, $sourceEncoding)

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
        FullPath       = $target.FullPath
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
