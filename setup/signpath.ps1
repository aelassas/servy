#Requires -Version 5.0

<#
.SYNOPSIS
    Signs a file using SignPath when SIGN=true is set in a .signpath configuration file.

.DESCRIPTION
    This script performs code signing only when:
        - A .signpath or .signpath.env file exists, and
        - The file contains SIGN=true

    It uses the official SignPath PowerShell module to:
        - Submit a signing request
        - Wait for completion
        - Download the signed artifact
        - Replace the original file with the signed version

    SECURITY: The script prioritizes the SIGNPATH_API_TOKEN environment variable.
    Falling back to an API_TOKEN defined in a configuration file requires the explicit
    -AllowPlaintextToken switch to prevent accidental credential exposure.

.PARAMETER Path
    Path to the file that should be signed.

.PARAMETER AllowPlaintextToken
    If specified, permits falling back to an API_TOKEN defined in a plaintext configuration file
    when $env:SIGNPATH_API_TOKEN is absent.

.EXAMPLE
    PS> .\signpath.ps1 "C:\build\Servy.Manager.exe"

.EXAMPLE
    PS> .\signpath.ps1 "C:\build\Servy.Manager.exe" -AllowPlaintextToken
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Path,

    [switch]$AllowPlaintextToken
)

# ----------------------------------------------------------
# CONFIGURATION & VERSION PINNING
# ----------------------------------------------------------
$RequiredSignPathVersion = '4.4.1' # Pinned known-good version

# ----------------------------------------------------------
# LOCATE CONFIG FILE
# ----------------------------------------------------------
$scriptDir = $PSScriptRoot
$configCandidates = @(
    (Join-Path $scriptDir ".signpath"),
    (Join-Path $scriptDir ".signpath.env"),
    ".signpath",
    ".signpath.env"
)

$configPath = $configCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

if (-not $configPath) {
    Write-Host ".signpath not found. Skipping signing."
    return
}

Write-Host "Loading config from $configPath"

# ----------------------------------------------------------
# LOAD CONFIG
# ----------------------------------------------------------
$config = @{}
Get-Content -LiteralPath $configPath | ForEach-Object {
    if ($_ -match "^\s*#") { return }
    if ($_ -match "^\s*$") { return }
    if ($_ -match "^\s*([^=]+)=(.*)$") {
        $key = $matches[1].Trim().ToUpperInvariant()
        # Trim first: the quote patterns below are anchored, so a space next to a quote would keep the quotes.
        $val = $matches[2].Trim()

        # CONFIG PARSER: strip surrounding quotes and any trailing inline comment.
        # A quoted value may contain '#' safely; only an unquoted value has its
        # inline comment stripped, and only when the '#' is preceded by whitespace.
        if ($val -match '^"([^"]*)"(?:\s*#.*)?$') {
            $val = $matches[1]
        }
        elseif ($val -match "^'([^']*)'(?:\s*#.*)?$") {
            $val = $matches[1]
        }
        else {
            # Fallback for completely unquoted values: safe to strip inline comments normally.
            $val = ($val -replace '\s+#.*$', '').Trim()
        }

        $config[$key] = $val
    }
}

# ----------------------------------------------------------
# CHECK SIGN FLAG
# ----------------------------------------------------------
$signFlag = $config["SIGN"]
Write-Host "signFlag=$signFlag"

if ($signFlag -ne "true") {
    Write-Host "SIGN is not true in $configPath. Skipping signing."
    return
}

Write-Host "SIGN=true detected. Proceeding with code signing."

# ----------------------------------------------------------
# ENSURE SIGNPATH MODULE EXISTS & LOAD CORRECT VERSION
# ----------------------------------------------------------
$availableModule = Get-Module -ListAvailable -Name SignPath |
                   Where-Object { $_.Version -eq $RequiredSignPathVersion }

if (-not $availableModule) {
    Write-Host "SignPath module (v$RequiredSignPathVersion) not found. Installing..."
    # Explicitly pin PSGallery as repository to prevent supply-chain attacks from higher-priority internal feeds.
    # -SkipPublisherCheck bypasses Authenticode publisher verification in CI runner environments where
    # pre-installed or side-loaded module versions may have mismatched catalog signatures.
    Install-Module -Name SignPath -RequiredVersion $RequiredSignPathVersion -Repository PSGallery -Force -Scope CurrentUser -AllowClobber -SkipPublisherCheck
}

# 1. Clean up the current session to prevent version "pollution"
# We remove ALL loaded SignPath modules so we start with a clean slate.
# Added attempt limit and error tracking to prevent infinite CI hangs.
$attempts = 0
$maxAttempts = 5
while ((Get-Module -Name SignPath) -and $attempts -lt $maxAttempts) {
    Remove-Module -Name SignPath -Force -ErrorVariable rmError -ErrorAction SilentlyContinue
    if ($rmError) {
        Write-Warning "Failed to remove loaded SignPath module on attempt $($attempts+1): $($rmError | Out-String)"
    }
    $attempts++
}

if (Get-Module -Name SignPath) {
    throw "Could not unload pre-existing SignPath module after $attempts attempts. Aborting to avoid version pollution."
}

# 2. Explicitly import the pinned version
Import-Module SignPath -RequiredVersion $RequiredSignPathVersion -Force

# 3. Verify exactly ONE module is loaded and it matches the version
# We filter Get-Module to ensure we are looking at the version we just asked for.
$loadedModule = Get-Module -Name SignPath | Where-Object { $_.Version -eq $RequiredSignPathVersion }

if ($null -eq $loadedModule) {
    # If we get here, the import failed or another version is blocking it
    $currentVersions = (Get-Module -Name SignPath).Version -join ', '
    throw "Failed to load the correct SignPath module version. Expected: $RequiredSignPathVersion, Found Loaded: [$currentVersions]"
}

Write-Host "SignPath module v$($loadedModule.Version) loaded and verified for build provenance." -ForegroundColor Green

# ----------------------------------------------------------
# EXTRACT REQUIRED FIELDS & SECURITY CHECK
# ----------------------------------------------------------
$organizationId            = $config["ORGANIZATION_ID"]
$projectSlug               = $config["PROJECT_SLUG"]
$signingPolicySlug         = $config["SIGNING_POLICY_SLUG"]
$artifactConfigurationSlug = $config["ARTIFACT_CONFIGURATION_SLUG"]  # optional

# API Token Resolution: Environment Variable > Config File (only if -AllowPlaintextToken is set)
$apiToken = $env:SIGNPATH_API_TOKEN
if ([string]::IsNullOrWhiteSpace($apiToken)) {
    $candidateToken = $config["API_TOKEN"]

    if (-not [string]::IsNullOrWhiteSpace($candidateToken)) {
        if ($AllowPlaintextToken) {
            $apiToken = $candidateToken
            Write-Warning "SECURITY: Using API_TOKEN from plaintext config file ($configPath) because -AllowPlaintextToken switch was specified."
            Write-Warning "Ensure this file has strict ACLs applied (read/write only for the build user) and is excluded from source control."
            Write-Warning "Recommendation: Inject the token via the `$env:SIGNPATH_API_TOKEN environment variable instead."
        }
        else {
            throw "SECURITY: SIGNPATH_API_TOKEN environment variable is missing and plaintext API_TOKEN fallback in $configPath was rejected. " +
                  "Set the SIGNPATH_API_TOKEN environment variable, or pass -AllowPlaintextToken if plaintext config token usage is explicitly intended."
        }
    }
}

if (!$apiToken -or !$organizationId -or !$projectSlug -or !$signingPolicySlug) {
    throw "Missing required SignPath configuration values (API Token, Organization ID, Project Slug, or Signing Policy Slug)."
}

if (-not (Test-Path -LiteralPath $Path)) {
    throw "File not found: $Path"
}

$fileName = Split-Path $Path -Leaf
Write-Host "Submitting signing job for $fileName..."

# ----------------------------------------------------------
# SUBMIT SIGNING REQUEST
# ----------------------------------------------------------
$signedPath = "$Path.signed"

try {
    $commonParams = @{
        OrganizationId     = $organizationId
        ApiToken           = $apiToken
        ProjectSlug        = $projectSlug
        SigningPolicySlug  = $signingPolicySlug
        InputArtifactPath  = $Path
        WaitForCompletion  = $true
        OutputArtifactPath = $signedPath
    }

    $commitId   = $env:GITHUB_SHA
    $branchName = $env:GITHUB_REF_NAME
    $repository = $env:GITHUB_REPOSITORY
    $runId      = $env:GITHUB_RUN_ID

    if ($commitId -and $branchName -and $repository -and $runId) {
        $repoUrl  = "https://github.com/$repository.git"

        # BuildData.Url must point to the RUN URL - NOT the job URL
        $buildUrl = "https://github.com/$repository/actions/runs/$runId"

        $commonParams.Origin = @{
            RepositoryData = @{
                SourceControlManagementType = "git"
                Url         = $repoUrl
                CommitId    = $commitId
                BranchName  = $branchName
            }
            BuildData = @{
                Url = $buildUrl
            }
        }

        Write-Host "Setting origin info:"
        Write-Host "  Repo      = $repoUrl"
        Write-Host "  Commit    = $commitId"
        Write-Host "  Branch    = $branchName"
        Write-Host "  Build URL = $buildUrl"
    }
    else {
        Write-Warning "Could not retrieve Git origin information from GitHub environment variables."
    }

    if ($artifactConfigurationSlug) {
        $commonParams.ArtifactConfigurationSlug = $artifactConfigurationSlug
    }

    if (Test-Path -LiteralPath $signedPath) {
        Write-Warning "Removing stale artifact from previous run: $signedPath"
        Remove-Item -Force -LiteralPath $signedPath
    }

    $signingRequestId = Submit-SigningRequest @commonParams
    Write-Host "Signing request completed: $signingRequestId"
}
catch {
    throw "Failed to submit signing request: $_"
}

# ----------------------------------------------------------
# REPLACE ORIGINAL FILE WITH SIGNED VERSION
# ----------------------------------------------------------
try {
    if (-not (Test-Path -LiteralPath $signedPath)) {
        throw "SignPath did not produce the expected output file: $signedPath"
    }
    Move-Item -Force -LiteralPath $signedPath -Destination $Path
    Write-Host "Signing complete: $Path"
}
catch {
    throw "Failed to replace the original file: $_"
}
