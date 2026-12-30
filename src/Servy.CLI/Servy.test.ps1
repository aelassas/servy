#Requires -Version 2.0

<#
.SYNOPSIS
    Unit tests for Servy.psm1: environment variable validation, file ACL hardening, argument quoting, log masking and the servy-cli calls of its functions.

.DESCRIPTION
    Tests valid and invalid environment variable string formats against
    $script:EnvVarValidationPattern, including edge cases like spaces in keys,
    leading/trailing whitespace, multi-space separators, and escaped characters.
    Also tests Set-ServyHardenedFileAcl permission inheritance breaking,
    exclusive Administrators/SYSTEM FullControl access enforcement, bracketed path handling,
    and owner transfer to Builtin Administrators.
    Also tests that Install-ServyService forwards -PreserveServiceState and
    -PreservedStartupType to servy-cli (#8384).
    Also tests that Invoke-ServyCli returns non-ASCII output (European diacritics,
    the copyright sign, Chinese, Japanese and Korean text) intact from a stand-in
    CLI that writes UTF-8 when redirected, as servy-cli does (#8415).
    Also tests that Import-ServyServiceConfig forwards -SkipPathValidation to
    servy-cli import as --skipPathValidation, and only when it is given (#8462).
    Also tests that Install-ServyService passes its sensitive values through SERVY_*
    environment variables and never on the command line (#8809), and that it forwards
    every other value parameter and switch as the right servy-cli option (#8812).
    Also tests the argument quoting of Add-Arg (#8810), the masking of
    Format-SecureLogMessage (#8811), and the servy-cli command, arguments and elevation
    check of the other command wrappers (#8813).
    Also tests that Update-ServyService forwards only the given parameters to
    servy-cli update, turns switches off and clears text values (#8824), also
    when they are whitespace only or a SERVY_* variable is set (#8828).
    Also tests that the public functions pass -Quiet and their own error text
    to servy-cli, and Import-ServyServiceConfig its --config and --path (#8825).
    Also tests that Invoke-ServyCli passes the environment table and --quiet,
    masks sensitive output, and honors the exit code and the timeout (#8826), that
    it stops the process on a timeout and Set-ServyConfig -MaxBufferChars keeps the
    timeout (#8905), and that it returns every line of the output and names a file
    Windows cannot start (#8906).
    Also tests that Install-ServyService and Update-ServyService refuse a missing
    file or folder, a too long sensitive value and a malformed KEY=VALUE text before
    servy-cli runs, and the export and import functions a missing path (#8834), and
    that both ends of every numeric parameter range are accepted and the values just
    outside it refused (#8876).
    Also tests the checks Invoke-ServyCli makes before it starts servy-cli, and the
    deprecation warning and precedence of -EnableRotation (#8835).

.NOTES
    Compatible with PowerShell 2.0 and later.
#>

# ----------------------------------------------------------------
# Load Validation Pattern & ACL Function
# ----------------------------------------------------------------
$scriptRoot = if ($PSVersionTable.PSVersion.Major -ge 3) {
    $PSScriptRoot
} else {
    Split-Path -Parent $MyInvocation.MyCommand.Definition
}

$scriptPath = Join-Path $scriptRoot "Servy.psm1"

if (Test-Path -LiteralPath $scriptPath) {
    # Extract $script:EnvVarValidationPattern directly from Servy.psm1
    $patternLine = Get-Content -LiteralPath $scriptPath | Where-Object { $_ -match '\$script:EnvVarValidationPattern\s*=' }
    if ($patternLine) {
        Invoke-Expression ($patternLine -join "`n")
    }

    # Dot-source or load Set-ServyHardenedFileAcl from Servy.psm1
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
}

# Require the pattern to be loaded directly from Servy.psm1
if ([string]::IsNullOrEmpty($script:EnvVarValidationPattern)) {
    Write-Host ""
    Write-Host "======================================================================" -ForegroundColor Red
    Write-Host " FATAL ERROR: Failed to load `$script:EnvVarValidationPattern!" -ForegroundColor Red
    Write-Host " Could not locate or parse the pattern definition inside:" -ForegroundColor Red
    Write-Host " '$scriptPath'" -ForegroundColor Yellow
    Write-Host "======================================================================" -ForegroundColor Red
    Write-Host ""
    exit 1
}

# ----------------------------------------------------------------
# Test Harness Helper
# ----------------------------------------------------------------
$script:TotalTests = 0
$script:PassedTests = 0
$script:FailedTests = 0

function Test-EnvVarPattern {
    param (
        [string]$InputString,
        [bool]$ExpectedMatch,
        [string]$Description
    )

    $script:TotalTests++
    $isMatch = $InputString -match $script:EnvVarValidationPattern

    if ($isMatch -eq $ExpectedMatch) {
        $script:PassedTests++
        Write-Host "  [PASS] $Description" -ForegroundColor Green
    }
    else {
        $script:FailedTests++
        Write-Host "  [FAIL] $Description" -ForegroundColor Red
        Write-Host "         Input    : '$InputString'" -ForegroundColor Yellow
        Write-Host "         Expected : $ExpectedMatch" -ForegroundColor Yellow
        Write-Host "         Actual   : $isMatch" -ForegroundColor Yellow
    }
}

function Test-ExclusiveFullControlAcl {
    param (
        [System.Security.AccessControl.ObjectSecurity]$AclObject,
        [System.Security.Principal.SecurityIdentifier]$AdminSid,
        [System.Security.Principal.SecurityIdentifier]$SystemSid
    )

    $rules = $AclObject.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier])

    if ($rules.Count -ne 2) {
        return $false
    }

    $hasAdminFc = $false
    $hasSystemFc = $false

    foreach ($rule in $rules) {
        if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) {
            return $false
        }

        # Validate FullControl rights (FileSystemRights bitmask or string equality check)
        $isFullControl = ($rule.FileSystemRights -eq [System.Security.AccessControl.FileSystemRights]::FullControl)

        if (-not $isFullControl) {
            return $false
        }

        if ($rule.IdentityReference.Equals($AdminSid)) {
            $hasAdminFc = $true
        }
        elseif ($rule.IdentityReference.Equals($SystemSid)) {
            $hasSystemFc = $true
        }
    }

    return ($hasAdminFc -and $hasSystemFc)
}

# ----------------------------------------------------------------
# Test Suites
# ----------------------------------------------------------------

Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Servy EnvVarValidationPattern Tests      " -ForegroundColor Cyan
Write-Host " Pattern: $script:EnvVarValidationPattern" -ForegroundColor DarkGray
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

# --- 1. Basic Valid Strings ---
Write-Host "[1] Basic Valid Formats" -ForegroundColor Yellow
Test-EnvVarPattern -InputString "KEY=VALUE" -ExpectedMatch $true -Description "Single KEY=VALUE record"
Test-EnvVarPattern -InputString "A=1;B=2" -ExpectedMatch $true -Description "Multiple records with semicolon"
Test-EnvVarPattern -InputString "A=1;B=2;" -ExpectedMatch $true -Description "Trailing semicolon"
Test-EnvVarPattern -InputString "KEY=" -ExpectedMatch $true -Description "Key with empty value"
Write-Host ""

# --- 2. Whitespace & Spaces (Issue #5012 Fixes) ---
Write-Host "[2] Whitespace & Spaces Handling (Issue #5012)" -ForegroundColor Yellow
Test-EnvVarPattern -InputString "MY VAR=x" -ExpectedMatch $true -Description "Keys containing spaces (e.g. 'MY VAR=x')"
Test-EnvVarPattern -InputString " A=1" -ExpectedMatch $true -Description "Leading whitespace in string"
Test-EnvVarPattern -InputString "A=1 " -ExpectedMatch $true -Description "Trailing whitespace in string"
Test-EnvVarPattern -InputString "  KEY = VALUE ; OTHER = 123  " -ExpectedMatch $true -Description "Padded keys, values, and semicolons"
Test-EnvVarPattern -InputString 'A=1;   B=2' -ExpectedMatch $true -Description "Multi-space separator (e.g. ';   ')"
Test-EnvVarPattern -InputString "A=1; B=2; C=3" -ExpectedMatch $true -Description "Standard space after semicolon"
Write-Host ""

# --- 3. Escaped Characters ---
Write-Host "[3] Escaped Character Handling" -ForegroundColor Yellow
Test-EnvVarPattern -InputString 'KEY=VAL\;UE' -ExpectedMatch $true -Description 'Escaped semicolon in value (\;)'
Test-EnvVarPattern -InputString 'KEY=VAL\=UE' -ExpectedMatch $true -Description 'Escaped equals sign in value (\=)'
Test-EnvVarPattern -InputString 'KEY=VAL\"UE' -ExpectedMatch $true -Description 'Escaped quote in value (\")'
Test-EnvVarPattern -InputString 'KEY=VAL\\\\UE' -ExpectedMatch $true -Description 'Escaped backslash in value (\\\\)'
Test-EnvVarPattern -InputString 'K1=V1\;;K2=V2' -ExpectedMatch $true -Description "Escaped semicolon preceding record separator"
Test-EnvVarPattern -InputString 'K1=a\\;b' -ExpectedMatch $false -Description 'Escaped backslash then separator: key-less second record must be rejected'
Test-EnvVarPattern -InputString 'K1=a\\;K2=b' -ExpectedMatch $true -Description 'Escaped backslash immediately before a record separator'
Write-Host ""

# --- 4. Invalid Formats (Should Fail) ---
Write-Host "[4] Invalid Formats" -ForegroundColor Yellow
Test-EnvVarPattern -InputString "NO_EQUALS_SIGN" -ExpectedMatch $false -Description "String without equals sign"
Test-EnvVarPattern -InputString "=VALUE_WITHOUT_KEY" -ExpectedMatch $false -Description "Missing key before equals sign"
Test-EnvVarPattern -InputString "A=1;;B=2" -ExpectedMatch $false -Description "Double semicolon separator (;;)"
Test-EnvVarPattern -InputString ";A=1" -ExpectedMatch $false -Description "Leading unescaped semicolon"
Test-EnvVarPattern -InputString "A=1; B" -ExpectedMatch $false -Description "Second record missing equals sign"
Write-Host ""

# --- 5. Backtracking Guard (regression test for #1091) ---
Write-Host "[5] Catastrophic Backtracking Guard (#1091)" -ForegroundColor Yellow
$script:TotalTests++
if ($script:EnvVarValidationPattern -match '\(\?>') {
    $script:PassedTests++
    Write-Host "  [PASS] Atomic groups (?>...) present in regex pattern" -ForegroundColor Green
} else {
    $script:FailedTests++
    Write-Host "  [FAIL] Atomic groups (?>...) missing from regex pattern - potential ReDoS regression (#1091)" -ForegroundColor Red
}

# The tail must be UNMATCHABLE: ';;' is neither an escaped nor a record-separating semicolon,
# so a pattern without atomic groups re-splits the 40-backslash run against \\\\ and [^;] before
# failing. A matchable tail (formerly [char]1) succeeds on the first parse and never backtracks.
$evil = "KEY=" + ("\" * 40) + ";;x"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$null = $evil -match $script:EnvVarValidationPattern
$sw.Stop()

$script:TotalTests++
if ($sw.ElapsedMilliseconds -lt 1000) {
    $script:PassedTests++
    Write-Host "  [PASS] Pathological escape run evaluated in $($sw.ElapsedMilliseconds)ms" -ForegroundColor Green
} else {
    $script:FailedTests++
    Write-Host "  [FAIL] Pathological escape run took $($sw.ElapsedMilliseconds)ms - atomic groups may have been removed" -ForegroundColor Red
}
Write-Host ""

# --- 6. Set-ServyHardenedFileAcl Tests ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Set-ServyHardenedFileAcl Tests             " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$adminSid  = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, $null)
$systemSid = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::LocalSystemSid, $null)

$tempTestFile   = [System.IO.Path]::GetTempFileName()
$tempTestDir    = Join-Path ([System.IO.Path]::GetTempPath()) ("ServyAclTest_" + [System.IO.Path]::GetRandomFileName())
$bracketTestDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ServyAcl[Test]_" + [System.IO.Path]::GetRandomFileName())

try {
    [void][System.IO.Directory]::CreateDirectory($tempTestDir)

    # Test File ACL Hardening & Owner Neutralization
    $script:TotalTests++
    try {
        Set-ServyHardenedFileAcl -Path $tempTestFile
        $fileAcl = if ($PSVersionTable.PSVersion.Major -ge 3) { Get-Acl -LiteralPath $tempTestFile } else { Get-Acl -Path ([Management.Automation.WildcardPattern]::Escape($tempTestFile)) }

        $ownerSid = $fileAcl.GetOwner([System.Security.Principal.SecurityIdentifier])
        $hasExclusiveAccess = Test-ExclusiveFullControlAcl -AclObject $fileAcl -AdminSid $adminSid -SystemSid $systemSid

        if ($fileAcl.AreAccessRulesProtected -and $ownerSid.Equals($adminSid) -and $hasExclusiveAccess) {
            $script:PassedTests++
            Write-Host "  [PASS] Set-ServyHardenedFileAcl breaks inheritance, sets owner, and enforces exclusive Administrators/SYSTEM FullControl access on files" -ForegroundColor Green
        } else {
            $script:FailedTests++
            Write-Host "  [FAIL] Set-ServyHardenedFileAcl failed inheritance, owner, or exclusive access rules on files (Owner: $ownerSid, Exclusive: $hasExclusiveAccess)" -ForegroundColor Red
        }
    }
    catch {
        $script:FailedTests++
        Write-Host "  [FAIL] Set-ServyHardenedFileAcl threw exception on file: $_" -ForegroundColor Red
    }

    # Test Directory ACL Hardening & Owner Neutralization
    $script:TotalTests++
    try {
        Set-ServyHardenedFileAcl -Path $tempTestDir -IsDirectory
        $dirAcl = if ($PSVersionTable.PSVersion.Major -ge 3) { Get-Acl -LiteralPath $tempTestDir } else { Get-Acl -Path ([Management.Automation.WildcardPattern]::Escape($tempTestDir)) }

        $ownerSid = $dirAcl.GetOwner([System.Security.Principal.SecurityIdentifier])
        $hasExclusiveAccess = Test-ExclusiveFullControlAcl -AclObject $dirAcl -AdminSid $adminSid -SystemSid $systemSid

        if ($dirAcl.AreAccessRulesProtected -and $ownerSid.Equals($adminSid) -and $hasExclusiveAccess) {
            $script:PassedTests++
            Write-Host "  [PASS] Set-ServyHardenedFileAcl breaks inheritance, sets owner, and enforces exclusive Administrators/SYSTEM FullControl access on directories" -ForegroundColor Green
        } else {
            $script:FailedTests++
            Write-Host "  [FAIL] Set-ServyHardenedFileAcl failed inheritance, owner, or exclusive access rules on directories (Owner: $ownerSid, Exclusive: $hasExclusiveAccess)" -ForegroundColor Red
        }
    }
    catch {
        $script:FailedTests++
        Write-Host "  [FAIL] Set-ServyHardenedFileAcl threw exception on directory: $_" -ForegroundColor Red
    }

    # Test Bracketed / Literal Path ACL Hardening
    $script:TotalTests++
    try {
        [void][System.IO.Directory]::CreateDirectory($bracketTestDir)
        Set-ServyHardenedFileAcl -Path $bracketTestDir -IsDirectory

        $bracketAcl = if ($PSVersionTable.PSVersion.Major -ge 3) {
            Get-Acl -LiteralPath $bracketTestDir
        } else {
            [System.IO.Directory]::GetAccessControl($bracketTestDir)
        }

        $ownerSid = $bracketAcl.GetOwner([System.Security.Principal.SecurityIdentifier])
        $hasExclusiveAccess = Test-ExclusiveFullControlAcl -AclObject $bracketAcl -AdminSid $adminSid -SystemSid $systemSid

        if ($bracketAcl.AreAccessRulesProtected -and $ownerSid.Equals($adminSid) -and $hasExclusiveAccess) {
            $script:PassedTests++
            Write-Host "  [PASS] Set-ServyHardenedFileAcl safely hardens paths containing wildcard bracket characters with exclusive access rules" -ForegroundColor Green
        } else {
            $script:FailedTests++
            Write-Host "  [FAIL] Set-ServyHardenedFileAcl failed to harden bracketed path (Owner: $ownerSid, Exclusive: $hasExclusiveAccess)" -ForegroundColor Red
        }
    }
    catch {
        $script:FailedTests++
        Write-Host "  [FAIL] Set-ServyHardenedFileAcl threw exception on bracketed path: $_" -ForegroundColor Red
    }
}
finally {
    if (Test-Path -LiteralPath $tempTestFile) { Remove-Item -LiteralPath $tempTestFile -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $tempTestDir)  { Remove-Item -LiteralPath $tempTestDir -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $bracketTestDir) { Remove-Item -LiteralPath $bracketTestDir -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 7. Install-ServyService Preserve Service State Forwarding (#8384) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Install-ServyService Forwarding Tests      " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

function Assert-InstallForwarding {
    param (
        [bool]$Condition,
        [string]$Description,
        [array]$ActualArgs
    )

    $script:TotalTests++
    if ($Condition) {
        $script:PassedTests++
        Write-Host "  [PASS] $Description" -ForegroundColor Green
    }
    else {
        $script:FailedTests++
        Write-Host "  [FAIL] $Description" -ForegroundColor Red
        Write-Host "         Forwarded: $($ActualArgs -join ' ')" -ForegroundColor Yellow
    }
}

$servyModule = Get-Module Servy
$installTestExe = [System.IO.Path]::GetTempFileName()

try {
    # Stub the elevation check and the CLI call inside the module, so the test captures the
    # arguments Install-ServyService would pass to servy-cli without running it.
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestInstallCommand = $Command
            $global:ServyTestInstallArgs = @($Arguments)
        }
    }

    # Arrange
    $global:ServyTestInstallArgs = @()
    $global:ServyTestInstallCommand = $null

    # Act
    Install-ServyService -Name "ServyPreserveTest" -Path $installTestExe -PreserveServiceState

    # Assert
    Assert-InstallForwarding -Condition ($global:ServyTestInstallArgs -contains '--preserveServiceState') `
        -Description "-PreserveServiceState forwards --preserveServiceState as a bare flag" -ActualArgs $global:ServyTestInstallArgs
    Assert-InstallForwarding -Condition ($global:ServyTestInstallCommand -ceq 'install') `
        -Description "Install-ServyService runs the install command" -ActualArgs @($global:ServyTestInstallCommand)

    # Arrange
    $global:ServyTestInstallArgs = @()

    # Act
    Install-ServyService -Name "ServyPreserveTest" -Path $installTestExe -PreserveServiceState -PreservedStartupType "AutomaticDelayedStart"

    # Assert
    Assert-InstallForwarding -Condition ($global:ServyTestInstallArgs -contains '--preservedStartupType="AutomaticDelayedStart"') `
        -Description "-PreservedStartupType forwards --preservedStartupType with its value" -ActualArgs $global:ServyTestInstallArgs

    # Arrange
    $global:ServyTestInstallArgs = @()

    # Act
    Install-ServyService -Name "ServyPreserveTest" -Path $installTestExe

    # Assert
    $forwardedPreserveArg = @($global:ServyTestInstallArgs | Where-Object { $_ -like '--preserve*' })
    Assert-InstallForwarding -Condition ($forwardedPreserveArg.Count -eq 0) `
        -Description "Without -PreserveServiceState or -PreservedStartupType, neither option is forwarded (servy-cli defaults apply)" -ActualArgs $global:ServyTestInstallArgs

    # Arrange
    $global:ServyTestInstallArgs = @()
    $manualRejected = $false

    # Act
    try {
        Install-ServyService -Name "ServyPreserveTest" -Path $installTestExe -PreserveServiceState -PreservedStartupType "Manual"
    }
    catch {
        $manualRejected = $true
    }

    # Assert
    Assert-InstallForwarding -Condition ($manualRejected -and $global:ServyTestInstallArgs.Count -eq 0) `
        -Description "-PreservedStartupType rejects a non-automatic type (Manual) before servy-cli is called" -ActualArgs $global:ServyTestInstallArgs
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Install-ServyService forwarding tests threw an exception: $_" -ForegroundColor Red
}
finally {
    # Reload the module so the stubs do not outlive this section.
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestInstallArgs, ServyTestInstallCommand -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $installTestExe) { Remove-Item -LiteralPath $installTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 8. Invoke-ServyCli Non-ASCII Output (#8415) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Invoke-ServyCli Non-ASCII Output Tests     " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

function Assert-NonAsciiOutput {
    param (
        [bool]$Condition,
        [string]$Description,
        [string]$Actual
    )

    $script:TotalTests++
    if ($Condition) {
        $script:PassedTests++
        Write-Host "  [PASS] $Description" -ForegroundColor Green
    }
    else {
        $script:FailedTests++
        $codePoints = @()
        if ($null -ne $Actual) {
            foreach ($ch in $Actual.ToCharArray()) { $codePoints += ('{0:X4}' -f [int]$ch) }
        }
        Write-Host "  [FAIL] $Description" -ForegroundColor Red
        Write-Host "         Returned code points: $($codePoints -join ' ')" -ForegroundColor Yellow
    }
}

# European diacritics, the copyright sign, and Chinese, Japanese and Korean text
$nonAsciiText = "Serviceä ServiceÄ © 中文 日本語 한국어"

# 4095 ASCII bytes put the first byte of the 3-byte UTF-8 '中' at the end of Invoke-ServyCli's
# 4096-byte read buffer, so the character is split across two reads.
$splitText = ('a' * 4095) + "中文 日本語 한국어"

$standInDir = Join-Path ([System.IO.Path]::GetTempPath()) ("servy_8415_" + [System.IO.Path]::GetRandomFileName())
$originalCliPath = $null
$originalCliFound = $null

try {
    # Arrange
    # A stand-in for servy-cli.exe that writes UTF-8 (no BOM) the same way servy-cli does when its
    # output is redirected: Console.SetOut/SetError over the standard streams, with AutoFlush.
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $csc)) {
        $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $csc)) {
        throw "The .NET Framework C# compiler was not found under '$env:WINDIR\Microsoft.NET'."
    }

    [void][System.IO.Directory]::CreateDirectory($standInDir)
    $standInSource = Join-Path $standInDir "StandInCli.cs"
    $standInExe = Join-Path $standInDir "StandInCli.exe"
    $standInCode = @'
using System;
using System.IO;
using System.Text;

static class StandInCli
{
    static int Main(string[] args)
    {
        if (Console.IsOutputRedirected)
        {
            StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            output.AutoFlush = true;
            Console.SetOut(output);
        }

        if (Console.IsErrorRedirected)
        {
            StreamWriter error = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false));
            error.AutoFlush = true;
            Console.SetError(error);
        }

        string text = "Serviceä ServiceÄ © 中文 日本語 한국어";
        string mode = args.Length > 0 ? args[0] : "";

        if (mode == "split")
        {
            Console.WriteLine(new string('a', 4095) + "中文 日本語 한국어");
            return 0;
        }

        if (mode == "stderr")
        {
            Console.Error.WriteLine(text);
            return 1;
        }

        Console.WriteLine(text);
        return 0;
    }
}
'@
    [System.IO.File]::WriteAllText($standInSource, $standInCode, (New-Object System.Text.UTF8Encoding($true)))
    $cscOutput = & $csc /nologo /target:exe "/out:$standInExe" $standInSource 2>&1
    if (-not (Test-Path -LiteralPath $standInExe)) {
        throw "csc.exe could not compile the stand-in CLI: $($cscOutput -join ' ')"
    }

    $servyModule = Get-Module Servy
    $originalCliPath = & $servyModule { $script:ServyCliPath }
    $originalCliFound = & $servyModule { $script:ServyCliFound }
    & $servyModule { param($path) $script:ServyCliPath = $path; $script:ServyCliFound = $true } $standInExe

    # Act
    $plainLines = @(& $servyModule { Invoke-ServyCli -Command 'plain' -ErrorContext 'Non-ASCII test' })

    # Assert
    Assert-NonAsciiOutput -Condition ($plainLines.Count -eq 1 -and $plainLines[0] -ceq $nonAsciiText) `
        -Description "stdout keeps European diacritics, the copyright sign and Chinese, Japanese and Korean text intact" -Actual ($plainLines -join "`n")

    # Act
    $splitLines = @(& $servyModule { Invoke-ServyCli -Command 'split' -ErrorContext 'Non-ASCII test' })

    # Assert
    Assert-NonAsciiOutput -Condition ($splitLines.Count -eq 1 -and $splitLines[0] -ceq $splitText) `
        -Description "stdout keeps a multi-byte character split across the 4096-byte read buffer intact" -Actual ($splitLines -join "`n")

    # Act
    $stderrMessage = $null
    try {
        & $servyModule { $WarningPreference = 'SilentlyContinue'; Invoke-ServyCli -Command 'stderr' -ErrorContext 'Non-ASCII test' } | Out-Null
    }
    catch {
        $stderrMessage = $_.Exception.Message
    }

    # Assert
    $expectedStderrMessage = "Non-ASCII test: Servy CLI exited with code 1. Details: $nonAsciiText"
    Assert-NonAsciiOutput -Condition ($stderrMessage -ceq $expectedStderrMessage) `
        -Description "stderr keeps European diacritics, the copyright sign and Chinese, Japanese and Korean text intact" -Actual $stderrMessage
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Invoke-ServyCli non-ASCII output tests threw an exception: $_" -ForegroundColor Red
}
finally {
    $servyModule = Get-Module Servy
    if ($null -ne $servyModule) {
        & $servyModule { param($path, $found) $script:ServyCliPath = $path; $script:ServyCliFound = $found } $originalCliPath $originalCliFound
    }
    if (Test-Path -LiteralPath $standInDir) { Remove-Item -LiteralPath $standInDir -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 9. Import-ServyServiceConfig -SkipPathValidation Forwarding (#8462) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Import-ServyServiceConfig Forwarding Tests " -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$importTestFile = [System.IO.Path]::GetTempFileName()

try {
    # Stub the elevation check and the CLI call inside the module, so the test captures the
    # arguments Import-ServyServiceConfig would pass to servy-cli without running it.
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestImportCommand = $Command
            $global:ServyTestImportArgs = @($Arguments)
        }
    }

    # Arrange
    $global:ServyTestImportArgs = @()

    # Act
    Import-ServyServiceConfig -ConfigFileType "xml" -Path $importTestFile -SkipPathValidation

    # Assert
    Assert-InstallForwarding -Condition ($global:ServyTestImportCommand -eq 'import' -and $global:ServyTestImportArgs -contains '--skipPathValidation') `
        -Description "-SkipPathValidation forwards --skipPathValidation to servy-cli import as a bare flag" -ActualArgs $global:ServyTestImportArgs

    # Arrange
    $global:ServyTestImportArgs = @()

    # Act
    Import-ServyServiceConfig -ConfigFileType "json" -Path $importTestFile -Install

    # Assert
    $forwardedSkipArg = @($global:ServyTestImportArgs | Where-Object { $_ -like '--skipPathValidation*' })
    Assert-InstallForwarding -Condition ($forwardedSkipArg.Count -eq 0 -and $global:ServyTestImportArgs -contains '--install') `
        -Description "Without -SkipPathValidation, --skipPathValidation is not forwarded (strict path validation stays the default)" -ActualArgs $global:ServyTestImportArgs
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Import-ServyServiceConfig forwarding tests threw an exception: $_" -ForegroundColor Red
}
finally {
    # Reload the module so the stubs do not outlive this section.
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestImportArgs -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestImportCommand -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $importTestFile) { Remove-Item -LiteralPath $importTestFile -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 10. Install-ServyService Sensitive Value Forwarding (#8809) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Install-ServyService Sensitive Value Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$installTestExe = [System.IO.Path]::GetTempFileName()

# Arrange
# Every sensitive parameter with the environment variable that carries it to servy-cli, and a value of its own
$sensitiveCases = @(
    @{ Name = 'Params';               EnvVar = 'SERVY_PROCESS_PARAMETERS';               Value = 'secret-params' },
    @{ Name = 'EnvVars';              EnvVar = 'SERVY_ENVIRONMENT_VARIABLES';            Value = 'A=secret-env' },
    @{ Name = 'FailureProgramParams'; EnvVar = 'SERVY_FAILURE_PROGRAM_PARAMETERS';       Value = 'secret-failure' },
    @{ Name = 'PreLaunchParams';      EnvVar = 'SERVY_PRE_LAUNCH_PARAMETERS';            Value = 'secret-prelaunch' },
    @{ Name = 'PreLaunchEnv';         EnvVar = 'SERVY_PRE_LAUNCH_ENVIRONMENT_VARIABLES'; Value = 'A=secret-prelaunchenv' },
    @{ Name = 'PostLaunchParams';     EnvVar = 'SERVY_POST_LAUNCH_PARAMETERS';           Value = 'secret-postlaunch' },
    @{ Name = 'PreStopParams';        EnvVar = 'SERVY_PRE_STOP_PARAMETERS';              Value = 'secret-prestop' },
    @{ Name = 'PostStopParams';       EnvVar = 'SERVY_POST_STOP_PARAMETERS';             Value = 'secret-poststop' },
    @{ Name = 'HeartbeatUrl';         EnvVar = 'SERVY_HEARTBEAT_URL';                    Value = 'https://example.com/secret-url' },
    @{ Name = 'Password';             EnvVar = 'SERVY_PASSWORD';                         Value = 'secret-password' }
)

# The values of the caller's session, restored in the finally block (an absent variable stays null)
$savedEnv = @{}
foreach ($case in $sensitiveCases) { $savedEnv[$case.EnvVar] = [Environment]::GetEnvironmentVariable($case.EnvVar, 'Process') }

try {
    # The stub copies the environment table, because Install-ServyService clears it when the call returns.
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestInstallArgs = @($Arguments)
            $global:ServyTestInstallEnv = $EnvironmentVariables.Clone()
        }
    }

    # Arrange
    $global:ServyTestInstallArgs = @()
    $global:ServyTestInstallEnv = @{}
    $sensitiveParams = @{ Name = 'ServySensitiveTest'; Path = $installTestExe }
    foreach ($case in $sensitiveCases) { $sensitiveParams[$case.Name] = $case.Value }
    $sensitiveParams['Password'] = ConvertTo-SecureString 'secret-password' -AsPlainText -Force

    # Act
    Install-ServyService @sensitiveParams

    # Assert
    foreach ($case in $sensitiveCases) {
        Assert-InstallForwarding -Condition ($global:ServyTestInstallEnv[$case.EnvVar] -ceq $case.Value) `
            -Description "-$($case.Name) is passed in $($case.EnvVar)" -ActualArgs $global:ServyTestInstallArgs
    }
    Assert-InstallForwarding -Condition ($global:ServyTestInstallArgs.Count -gt 0 -and @($global:ServyTestInstallArgs | Where-Object { $_ -match 'secret-' }).Count -eq 0) `
        -Description "No sensitive value is on the servy-cli command line" -ActualArgs $global:ServyTestInstallArgs

    # Arrange
    $global:ServyTestInstallEnv = @{}
    foreach ($case in $sensitiveCases) { [Environment]::SetEnvironmentVariable($case.EnvVar, "session-$($case.Name)", 'Process') }

    # Act
    Install-ServyService @sensitiveParams

    # Assert
    foreach ($case in $sensitiveCases) {
        Assert-InstallForwarding -Condition ($global:ServyTestInstallEnv[$case.EnvVar] -ceq $case.Value) `
            -Description "-$($case.Name) wins over $($case.EnvVar) in the session" -ActualArgs $global:ServyTestInstallArgs
    }
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Install-ServyService sensitive value tests threw an exception: $_" -ForegroundColor Red
}
finally {
    foreach ($case in $sensitiveCases) {
        if ($null -eq $savedEnv[$case.EnvVar]) { Remove-Item -LiteralPath "Env:$($case.EnvVar)" -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($case.EnvVar, $savedEnv[$case.EnvVar], 'Process') }
    }
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestInstallArgs, ServyTestInstallEnv -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $installTestExe) { Remove-Item -LiteralPath $installTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 11. Add-Arg Quoting (#8810) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Add-Arg Quoting Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy

# Arrange
# Each value with the argument Add-Arg must build, so that Windows parses the original value back
$quotingCases = @(
    @{ Value = 'plain value';      Expected = '--key="plain value"' },
    @{ Value = 'C:\Apps\My App';   Expected = '--key="C:\Apps\My App"' },
    @{ Value = 'C:\Apps\My App\';  Expected = '--key="C:\Apps\My App\\"' },
    @{ Value = 'say "hi" now';     Expected = '--key="say \"hi\" now"' },
    @{ Value = 'C:\dir\" --quiet'; Expected = '--key="C:\dir\\\" --quiet"' },
    @{ Value = 'C:\dir\\" --quiet'; Expected = '--key="C:\dir\\\\\" --quiet"' }
)

foreach ($case in $quotingCases) {
    # Act
    $built = @(& $servyModule { param($value) Add-Arg @('first') '--key' $value } $case.Value)

    # Assert
    Assert-InstallForwarding -Condition ($built.Count -eq 2 -and $built[0] -ceq 'first' -and $built[1] -ceq $case.Expected) `
        -Description "Add-Arg quotes [$($case.Value)] as [$($case.Expected)]" -ActualArgs $built
}

# Arrange
$blankValue = '  '

# Act
$blank = @(& $servyModule { param($value) Add-Arg @('first') '--key' $value } $blankValue)

# Assert
Assert-InstallForwarding -Condition ($blank.Count -eq 1 -and $blank[0] -ceq 'first') `
    -Description "Add-Arg adds no argument for a blank value" -ActualArgs $blank

Write-Host ""

# --- 12. Format-SecureLogMessage Masking (#8811) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Format-SecureLogMessage Masking Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy

# Arrange
# Each line of servy-cli output with the text that may be shown to the user
$maskingCases = @(
    @{ Text = 'run --password="top secret" --user admin';        Expected = 'run --password="***" --user admin' },
    @{ Text = 'run --password "a\"tail" --user admin';           Expected = 'run --password "***" --user admin' },
    @{ Text = "run --envVars='A=1; B=2' --user admin";           Expected = "run --envVars='***' --user admin" },
    @{ Text = 'run --params one two three --user admin';         Expected = 'run --params "***" --user admin' },
    @{ Text = 'run --PASSWORD=secret';                           Expected = 'run --PASSWORD="***"' },
    @{ Text = 'run --user "admin" --name=Svc';                   Expected = 'run --user "admin" --name=Svc' }
)

foreach ($case in $maskingCases) {
    # Act
    $masked = & $servyModule { param($text) Format-SecureLogMessage -Text $text } $case.Text

    # Assert
    Assert-InstallForwarding -Condition ($masked -ceq $case.Expected) `
        -Description "Format-SecureLogMessage turns [$($case.Text)] into [$($case.Expected)]" -ActualArgs @($masked)
}

Write-Host ""

# --- 13. Install-ServyService Option Forwarding (#8812) ---
Write-Host "======================================================" -ForegroundColor Cyan
Write-Host " Running Install-ServyService Option Forwarding Tests" -ForegroundColor Cyan
Write-Host "======================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$optionTestExe = [System.IO.Path]::GetTempFileName()
$optionTestDir = Split-Path -Parent $optionTestExe

# Every value parameter that is passed on the command line, with a value of its own where the validation allows one
$optionValues = @{
    Name = 'ServyOptionTest'; DisplayName = 'Display text'; Path = $optionTestExe; Description = 'Description text'
    StartupDir = $optionTestDir; StartupType = 'Manual'; PreservedStartupType = 'AutomaticDelayedStart'
    Priority = 'High'; CpuAffinity = '0-3'; Stdout = 'out.log'; Stderr = 'err.log'; StartTimeout = 11; StopTimeout = 12
    RotationSize = 13; DateRotationType = 'Weekly'; MaxRotations = 14; HeartbeatInterval = 15; MaxFailedChecks = 16
    RecoveryAction = 'RestartProcess'; MaxRestartAttempts = 17; HeartbeatUrlTimeoutSeconds = 18
    FailureProgramPath = $optionTestExe; FailureProgramStartupDir = $optionTestDir; Deps = 'Tcpip;Dnscache'; User = '.\svc'
    PreLaunchPath = $optionTestExe; PreLaunchStartupDir = $optionTestDir; PreLaunchStdout = 'preout.log'
    PreLaunchStderr = 'preerr.log'; PreLaunchTimeout = 19; PreLaunchRetryAttempts = 20
    PostLaunchPath = $optionTestExe; PostLaunchStartupDir = $optionTestDir
    PreStopPath = $optionTestExe; PreStopStartupDir = $optionTestDir; PreStopTimeout = 21
    PostStopPath = $optionTestExe; PostStopStartupDir = $optionTestDir
}

# Every switch with the option it adds
$optionSwitches = @{
    PreserveServiceState = '--preserveServiceState'; EnableConsoleUI = '--enableConsoleUI'; EnableRotation = '--enableSizeRotation'
    EnableSizeRotation = '--enableSizeRotation'; EnableDateRotation = '--enableDateRotation'
    UseLocalTimeForRotation = '--useLocalTimeForRotation'; EnableHealth = '--enableHealth'
    RecoveryOnCleanExit = '--recoveryOnCleanExit'; EnableHeartbeatUrlFlags = '--enableHeartbeatUrlFlags'
    PreLaunchIgnoreFailure = '--preLaunchIgnoreFailure'; AllowOverriddenRuntimeVars = '--allowOverriddenRuntimeVars'
    EnableDebugLogs = '--debug'; PreStopLogAsError = '--preStopLogAsError'
}

try {
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestInstallArgs = @($Arguments)
        }
    }

    # Arrange
    $global:ServyTestInstallArgs = @()

    # Act
    Install-ServyService @optionValues

    # Assert
    # The option is the parameter name with a lower-case first letter; the value is quoted by Add-Arg (tested above)
    foreach ($name in $optionValues.Keys) {
        $flag = '--' + $name.Substring(0, 1).ToLowerInvariant() + $name.Substring(1)
        $expectedArg = @(& $servyModule { param($key, $value) Add-Arg @() $key $value } $flag $optionValues[$name])[0]
        Assert-InstallForwarding -Condition ($global:ServyTestInstallArgs -ccontains $expectedArg) `
            -Description "-$name is forwarded as $expectedArg" -ActualArgs $global:ServyTestInstallArgs
    }
    Assert-InstallForwarding -Condition ($global:ServyTestInstallArgs.Count -eq $optionValues.Count) `
        -Description "Only the $($optionValues.Count) given options are forwarded" -ActualArgs $global:ServyTestInstallArgs

    foreach ($name in $optionSwitches.Keys) {
        # Arrange
        $global:ServyTestInstallArgs = @()
        $switchParams = @{ Name = 'ServyOptionTest'; Path = $optionTestExe; $name = $true }

        # Act
        Install-ServyService @switchParams -WarningAction SilentlyContinue

        # Assert
        $switchArgs = @($global:ServyTestInstallArgs | Where-Object { $_ -notmatch '^--(name|path)=' })
        Assert-InstallForwarding -Condition ($switchArgs.Count -eq 1 -and $switchArgs[0] -ceq $optionSwitches[$name]) `
            -Description "-$name adds $($optionSwitches[$name]) and nothing else" -ActualArgs $global:ServyTestInstallArgs
    }
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Install-ServyService option tests threw an exception: $_" -ForegroundColor Red
}
finally {
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestInstallArgs -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $optionTestExe) { Remove-Item -LiteralPath $optionTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 14. Command Wrappers (#8813) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Command Wrapper Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy

# Each call with the servy-cli command, the arguments and the elevation check it must produce
$wrapperCases = @(
    @{ Call = { Start-ServyService -Name 'Svc' };                 Command = 'start';     Args = '--name="Svc"';            Admin = 1 },
    @{ Call = { Stop-ServyService -Name 'Svc' };                  Command = 'stop';      Args = '--name="Svc"';            Admin = 1 },
    @{ Call = { Restart-ServyService -Name 'Svc' };               Command = 'restart';   Args = '--name="Svc"';            Admin = 1 },
    @{ Call = { Uninstall-ServyService -Name 'Svc' };             Command = 'uninstall'; Args = '--name="Svc"';            Admin = 1 },
    @{ Call = { Get-ServyServiceStatus -Name 'Svc' };             Command = 'status';    Args = '--name="Svc"';            Admin = 0 },
    @{ Call = { Show-ServyService -Name 'Svc' };                  Command = 'show';      Args = '--name="Svc"';            Admin = 1 },
    @{ Call = { Show-ServyService -Name 'Svc' -Decrypt };         Command = 'show';      Args = '--name="Svc" --decrypt';  Admin = 1 },
    @{ Call = { Show-ServyServices };                             Command = 'show';      Args = '';                        Admin = 1 },
    @{ Call = { Show-ServyServices -Search 'web' };               Command = 'show';      Args = '--search="web"';          Admin = 1 },
    @{ Call = { Export-ServyServiceConfig -Name 'Svc' -ConfigFileType 'json' -Path 'svc.json' }; Command = 'export'; Args = '--name="Svc" --config="json" --path="svc.json"'; Admin = 1 },
    @{ Call = { Get-ServyVersion };                               Command = '--version'; Args = '';                        Admin = 0 },
    @{ Call = { Get-ServyHelp };                                  Command = '--help';    Args = '';                        Admin = 0 },
    @{ Call = { Get-ServyHelp -Command 'install' };               Command = 'install';   Args = '--help';                  Admin = 0 },
    @{ Call = { Get-ServyHelp -Command 'update' };                Command = 'update';    Args = '--help';                  Admin = 0 },
    @{ Call = { Update-ServyService -Name 'Svc' };                Command = 'update';    Args = '--name="Svc"';            Admin = 1 }
)

try {
    & $servyModule {
        function script:Assert-Administrator { $global:ServyTestAdminChecks++ }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestCall = @($Command, ($Arguments -join ' '), $Quiet.IsPresent)
        }
    }

    foreach ($case in $wrapperCases) {
        # Arrange
        $global:ServyTestCall = @()
        $global:ServyTestAdminChecks = 0

        # Act
        & $case.Call

        # Assert
        Assert-InstallForwarding -Condition ($global:ServyTestCall[0] -ceq $case.Command -and $global:ServyTestCall[1] -ceq $case.Args -and $global:ServyTestAdminChecks -eq $case.Admin) `
            -Description "$("$($case.Call)".Trim()) runs [$($case.Command) $($case.Args)] with $($case.Admin) elevation check(s), got $($global:ServyTestAdminChecks)" -ActualArgs $global:ServyTestCall
    }
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Command wrapper tests threw an exception: $_" -ForegroundColor Red
}
finally {
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestCall, ServyTestAdminChecks -Scope Global -ErrorAction SilentlyContinue
}

Write-Host ""

# --- 15. Update-ServyService Forwarding (#8824) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Update-ServyService Forwarding Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$optionTestExe = [System.IO.Path]::GetTempFileName()
$optionTestDir = Split-Path -Parent $optionTestExe
foreach ($name in @('Path', 'FailureProgramPath', 'PreLaunchPath', 'PostLaunchPath', 'PreStopPath', 'PostStopPath')) { $optionValues[$name] = $optionTestExe }

# Every switch with the option that turns the setting on and the one that turns it off
$updateSwitches = @{
    PreserveServiceState       = @('--preserveServiceState', '--disablePreserveServiceState')
    EnableConsoleUI            = @('--enableConsoleUI', '--disableConsoleUI')
    EnableRotation             = @('--enableSizeRotation', '--disableSizeRotation')
    EnableSizeRotation         = @('--enableSizeRotation', '--disableSizeRotation')
    EnableDateRotation         = @('--enableDateRotation', '--disableDateRotation')
    UseLocalTimeForRotation    = @('--useLocalTimeForRotation', '--disableUseLocalTimeForRotation')
    EnableHealth               = @('--enableHealth', '--disableHealth')
    RecoveryOnCleanExit        = @('--recoveryOnCleanExit', '--disableRecoveryOnCleanExit')
    EnableHeartbeatUrlFlags    = @('--enableHeartbeatUrlFlags', '--disableHeartbeatUrlFlags')
    PreLaunchIgnoreFailure     = @('--preLaunchIgnoreFailure', '--disablePreLaunchIgnoreFailure')
    AllowOverriddenRuntimeVars = @('--allowOverriddenRuntimeVars', '--disableAllowOverriddenRuntimeVars')
    EnableDebugLogs            = @('--debug', '--disableDebug')
    PreStopLogAsError          = @('--preStopLogAsError', '--disablePreStopLogAsError')
}

# Every text parameter an empty string clears; the sensitive ones are cleared on the command line as well
$clearableParams = @(
    'DisplayName', 'Description', 'StartupDir', 'CpuAffinity', 'Stdout', 'Stderr', 'FailureProgramPath', 'FailureProgramStartupDir',
    'Deps', 'User', 'PreLaunchPath', 'PreLaunchStartupDir', 'PreLaunchStdout', 'PreLaunchStderr', 'PostLaunchPath',
    'PostLaunchStartupDir', 'PreStopPath', 'PreStopStartupDir', 'PostStopPath', 'PostStopStartupDir',
    'Params', 'EnvVars', 'FailureProgramParams', 'PreLaunchParams', 'PreLaunchEnv', 'PostLaunchParams', 'PreStopParams',
    'PostStopParams', 'HeartbeatUrl'
)

# The values of the caller's session, restored in the finally block (an absent variable stays null)
$savedEnv = @{}
foreach ($case in $sensitiveCases) { $savedEnv[$case.EnvVar] = [Environment]::GetEnvironmentVariable($case.EnvVar, 'Process') }

try {
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestUpdateArgs = @($Command) + @($Arguments)
            $global:ServyTestUpdateEnv = $EnvironmentVariables.Clone()
        }
    }

    # Arrange
    $global:ServyTestUpdateArgs = @()

    # Act
    Update-ServyService @optionValues

    # Assert
    foreach ($name in $optionValues.Keys) {
        $flag = '--' + $name.Substring(0, 1).ToLowerInvariant() + $name.Substring(1)
        $expectedArg = @(& $servyModule { param($key, $value) Add-Arg @() $key $value } $flag $optionValues[$name])[0]
        Assert-InstallForwarding -Condition ($global:ServyTestUpdateArgs -ccontains $expectedArg) `
            -Description "Update-ServyService forwards -$name as $expectedArg" -ActualArgs $global:ServyTestUpdateArgs
    }
    Assert-InstallForwarding -Condition ($global:ServyTestUpdateArgs[0] -ceq 'update' -and $global:ServyTestUpdateArgs.Count -eq ($optionValues.Count + 1)) `
        -Description "Update-ServyService runs update with only the $($optionValues.Count) given options" -ActualArgs $global:ServyTestUpdateArgs

    foreach ($name in $updateSwitches.Keys) {
        foreach ($on in @($true, $false)) {
            # Arrange
            $global:ServyTestUpdateArgs = @()
            $switchParams = @{ Name = 'Svc'; $name = $on }
            if ($on) { $expectedFlag = $updateSwitches[$name][0] } else { $expectedFlag = $updateSwitches[$name][1] }

            # Act
            Update-ServyService @switchParams -WarningAction SilentlyContinue

            # Assert
            Assert-InstallForwarding -Condition (($global:ServyTestUpdateArgs -join ' ') -ceq "update --name=`"Svc`" $expectedFlag") `
                -Description "Update-ServyService -${name}:`$$on adds $expectedFlag and nothing else" -ActualArgs $global:ServyTestUpdateArgs
        }
    }

    # A SERVY_* variable of the session would win over the option, so clearing must hide it
    foreach ($case in $sensitiveCases) { [Environment]::SetEnvironmentVariable($case.EnvVar, "session-$($case.Name)", 'Process') }
    foreach ($name in $clearableParams) {
        $envVar = $null
        foreach ($case in $sensitiveCases) { if ($case.Name -eq $name) { $envVar = $case.EnvVar } }

        foreach ($blank in @('', '   ')) {
            # Arrange
            $global:ServyTestUpdateArgs = @()
            $global:ServyTestUpdateEnv = @{}
            $clearParams = @{ Name = 'Svc'; $name = $blank }
            $flag = '--' + $name.Substring(0, 1).ToLowerInvariant() + $name.Substring(1)

            # Act
            Update-ServyService @clearParams

            # Assert
            Assert-InstallForwarding -Condition ($global:ServyTestUpdateArgs.Count -eq 3 -and $global:ServyTestUpdateArgs -ccontains "$flag `"`"" -and $global:ServyTestUpdateArgs -ccontains '--name="Svc"') `
                -Description "Update-ServyService -$name `"$blank`" passes $flag as an empty string" -ActualArgs $global:ServyTestUpdateArgs
            if ($null -ne $envVar) {
                Assert-InstallForwarding -Condition ($global:ServyTestUpdateEnv.ContainsKey($envVar) -and $global:ServyTestUpdateEnv[$envVar] -ceq '') `
                    -Description "Update-ServyService -$name `"$blank`" hides $envVar of the session" -ActualArgs @($global:ServyTestUpdateEnv[$envVar])
            }
        }
    }
    foreach ($case in $sensitiveCases) { [Environment]::SetEnvironmentVariable($case.EnvVar, $null, 'Process') }

    # Arrange
    $global:ServyTestUpdateArgs = @()
    [Environment]::SetEnvironmentVariable('SERVY_PASSWORD', 'session-password', 'Process')

    # Act
    Update-ServyService -Name 'Svc' -Password (New-Object System.Security.SecureString)

    # Assert
    Assert-InstallForwarding -Condition (($global:ServyTestUpdateArgs -join ' ') -ceq 'update --name="Svc" --password ""' -and $global:ServyTestUpdateEnv['SERVY_PASSWORD'] -ceq '') `
        -Description "An empty -Password is passed as an empty string and hides SERVY_PASSWORD of the session" -ActualArgs $global:ServyTestUpdateArgs

    # Arrange
    $global:ServyTestUpdateArgs = @()
    $global:ServyTestUpdateEnv = @{}
    $sensitiveParams = @{ Name = 'Svc' }
    foreach ($case in $sensitiveCases) { $sensitiveParams[$case.Name] = $case.Value }
    $sensitiveParams['Password'] = ConvertTo-SecureString 'secret-password' -AsPlainText -Force

    # Act
    Update-ServyService @sensitiveParams

    # Assert
    foreach ($case in $sensitiveCases) {
        Assert-InstallForwarding -Condition ($global:ServyTestUpdateEnv[$case.EnvVar] -ceq $case.Value) `
            -Description "Update-ServyService passes -$($case.Name) in $($case.EnvVar)" -ActualArgs $global:ServyTestUpdateArgs
    }
    Assert-InstallForwarding -Condition (($global:ServyTestUpdateArgs -join ' ') -ceq 'update --name="Svc"') `
        -Description "Update-ServyService puts no sensitive value on the servy-cli command line" -ActualArgs $global:ServyTestUpdateArgs

    # Arrange
    $manifestPath = Join-Path (Split-Path -Parent $scriptPath) 'Servy.psd1'

    # Act
    $exported = @((Get-Module Servy).ExportedFunctions.Keys)
    $fromManifest = Import-Module -Name $manifestPath -Force -PassThru -ErrorAction Stop

    # Assert
    Assert-InstallForwarding -Condition ($exported -ccontains 'Update-ServyService' -and @($fromManifest.ExportedFunctions.Keys) -ccontains 'Update-ServyService') `
        -Description "Update-ServyService is exported by the module and its manifest" -ActualArgs @($fromManifest.ExportedFunctions.Keys)
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Update-ServyService forwarding tests threw an exception: $_" -ForegroundColor Red
}
finally {
    foreach ($case in $sensitiveCases) {
        if ($null -eq $savedEnv[$case.EnvVar]) { Remove-Item -LiteralPath "Env:$($case.EnvVar)" -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($case.EnvVar, $savedEnv[$case.EnvVar], 'Process') }
    }
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestUpdateArgs, ServyTestUpdateEnv -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $optionTestExe) { Remove-Item -LiteralPath $optionTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 16. -Quiet, Error Context and Import Arguments (#8825) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Quiet, Error Context and Import Argument Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$forwardingTestFile = [System.IO.Path]::GetTempFileName()

# Each call with the error context it must pass; $forward carries -Quiet, or nothing
$forwardingCases = @(
    @{ Call = { Install-ServyService -Name 'Svc' -Path $forwardingTestFile @forward };   Context = "Failed to install service 'Svc'" },
    @{ Call = { Start-ServyService -Name 'Svc' @forward };                               Context = "Failed to start service 'Svc'" },
    @{ Call = { Stop-ServyService -Name 'Svc' @forward };                                Context = "Failed to stop service 'Svc'" },
    @{ Call = { Restart-ServyService -Name 'Svc' @forward };                             Context = "Failed to restart service 'Svc'" },
    @{ Call = { Update-ServyService -Name 'Svc' @forward };                              Context = "Failed to update service 'Svc'" },
    @{ Call = { Uninstall-ServyService -Name 'Svc' @forward };                           Context = "Failed to uninstall service 'Svc'" },
    @{ Call = { Get-ServyServiceStatus -Name 'Svc' @forward };                           Context = "Failed to get status of service 'Svc'" },
    @{ Call = { Show-ServyService -Name 'Svc' @forward };                                Context = "Failed to show service 'Svc'" },
    @{ Call = { Show-ServyServices @forward };                                           Context = "Failed to list services" },
    @{ Call = { Export-ServyServiceConfig -Name 'Svc' -ConfigFileType 'xml' -Path 'svc.xml' @forward }; Context = "Failed to export configuration for service 'Svc'" },
    @{ Call = { Import-ServyServiceConfig -ConfigFileType 'xml' -Path $forwardingTestFile @forward };   Context = "Failed to import configuration from '$forwardingTestFile'" },
    @{ Call = { Get-ServyVersion @forward };                                             Context = "Failed to get Servy CLI version" },
    @{ Call = { Get-ServyHelp @forward };                                                Context = "Failed to display Servy CLI help" },
    @{ Call = { Get-ServyHelp -Command 'install' @forward };                             Context = "Failed to display Servy CLI help" }
)

try {
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestCall = @($Quiet.IsPresent, $ErrorContext, ($Arguments -join ' '))
        }
    }

    foreach ($case in $forwardingCases) {
        foreach ($quiet in @($true, $false)) {
            # Arrange
            $global:ServyTestCall = @()
            $forward = @{}
            if ($quiet) { $forward['Quiet'] = $true }

            # Act
            & $case.Call

            # Assert
            Assert-InstallForwarding -Condition ($global:ServyTestCall.Count -eq 3 -and $global:ServyTestCall[0] -eq $quiet -and $global:ServyTestCall[1] -ceq $case.Context) `
                -Description "$("$($case.Call)".Trim()) passes Quiet=$quiet and [$($case.Context)]" -ActualArgs $global:ServyTestCall
        }
    }

    # Arrange
    $global:ServyTestCall = @()

    # Act
    Import-ServyServiceConfig -ConfigFileType 'json' -Path $forwardingTestFile

    # Assert
    $expectedPathArg = @(& $servyModule { param($value) Add-Arg @() '--path' $value } $forwardingTestFile)[0]
    Assert-InstallForwarding -Condition ($global:ServyTestCall[2] -ceq "--config=`"json`" $expectedPathArg") `
        -Description "Import-ServyServiceConfig passes --config and --path and nothing else" -ActualArgs $global:ServyTestCall

    # Arrange
    $global:ServyTestCall = @()

    # Act
    Export-ServyServiceConfig -Name 'Svc' -ConfigFileType 'xml' -Path 'svc.xml'

    # Assert
    Assert-InstallForwarding -Condition ($global:ServyTestCall[2] -ceq '--name="Svc" --config="xml" --path="svc.xml"') `
        -Description "Export-ServyServiceConfig forwards -ConfigFileType 'xml' as --config=xml" -ActualArgs $global:ServyTestCall

    # Arrange
    $global:ServyTestCall = @()

    # Act
    Import-ServyServiceConfig -ConfigFileType 'xml' -Path $forwardingTestFile

    # Assert
    Assert-InstallForwarding -Condition ($global:ServyTestCall[2] -ceq "--config=`"xml`" $expectedPathArg") `
        -Description "Import-ServyServiceConfig forwards -ConfigFileType 'xml' as --config=xml" -ActualArgs $global:ServyTestCall
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Quiet and error context tests threw an exception: $_" -ForegroundColor Red
}
finally {
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestCall -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $forwardingTestFile) { Remove-Item -LiteralPath $forwardingTestFile -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 17. Invoke-ServyCli Process Handling (#8826) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Invoke-ServyCli Process Handling Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$originalCliPath = & $servyModule { $script:ServyCliPath }
$originalCliFound = & $servyModule { $script:ServyCliFound }

try {
    # Arrange
    # cmd.exe stands in for servy-cli: it echoes its arguments and a variable, and exits with any code
    & $servyModule { param($path) $script:ServyCliPath = $path; $script:ServyCliFound = $true } $env:ComSpec

    # Act
    $quietOutput = @(& $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', 'first') -Quiet -ErrorContext 'Process test' }) -join '|'
    $plainOutput = @(& $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', 'first') -ErrorContext 'Process test' }) -join '|'

    # Assert
    Assert-InstallForwarding -Condition ($quietOutput -ceq 'first --quiet') `
        -Description "Invoke-ServyCli -Quiet adds --quiet after the arguments" -ActualArgs @($quietOutput)
    Assert-InstallForwarding -Condition ($plainOutput -ceq 'first') `
        -Description "Without -Quiet, Invoke-ServyCli passes the arguments only" -ActualArgs @($plainOutput)

    # Arrange
    $sessionValue = [Environment]::GetEnvironmentVariable('SERVY_TEST_VALUE', 'Process')

    # Act
    $childValue = @(& $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', '%SERVY_TEST_VALUE%') -EnvironmentVariables @{ SERVY_TEST_VALUE = 'from-table' } -ErrorContext 'Process test' }) -join '|'

    # Assert
    Assert-InstallForwarding -Condition ($childValue -ceq 'from-table') `
        -Description "Invoke-ServyCli passes the environment table to the process" -ActualArgs @($childValue)
    $sessionValueAfter = [Environment]::GetEnvironmentVariable('SERVY_TEST_VALUE', 'Process')
    Assert-InstallForwarding -Condition (($null -eq $sessionValue) -eq ($null -eq $sessionValueAfter) -and [string]::Equals($sessionValue, $sessionValueAfter, [System.StringComparison]::Ordinal)) `
        -Description "The environment table does not reach the PowerShell session" -ActualArgs @()

    # Act
    $exitError = $null
    try { & $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('exit', '3') -ErrorContext 'Process test' } | Out-Null }
    catch { $exitError = $_.Exception.Message }

    # Assert
    Assert-InstallForwarding -Condition ($exitError -ceq 'Process test: Servy CLI exited with code 3. Details: Unknown error') `
        -Description "A non-zero exit code without output on stderr is an error" -ActualArgs @($exitError)

    # Act
    $maskedOutput = @(& $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', '--password=out-secret') -ErrorContext 'Process test' }) -join '|'
    $maskedWarning = @(& $servyModule {
        Invoke-ServyCli -Command '/c' -Arguments @('echo', '--password=warn-secret', '1>&2') -ErrorContext 'Process test' -WarningVariable cliWarnings -WarningAction SilentlyContinue | Out-Null
        $cliWarnings
    }) -join '|'
    $maskedError = $null
    try { & $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', '--password=error-secret', '1>&2', '&', 'exit', '3') -ErrorContext 'Process test' -WarningAction SilentlyContinue } | Out-Null }
    catch { $maskedError = $_.Exception.Message }

    # Assert
    Assert-InstallForwarding -Condition ($maskedOutput -ceq '--password="***"') `
        -Description "Invoke-ServyCli masks a sensitive value on stdout" -ActualArgs @($maskedOutput)
    Assert-InstallForwarding -Condition ($maskedWarning -ceq '--password="***"') `
        -Description "Invoke-ServyCli masks a sensitive value in the stderr warning" -ActualArgs @($maskedWarning)
    Assert-InstallForwarding -Condition ($maskedError -ceq 'Process test: Servy CLI exited with code 3. Details: --password="***"') `
        -Description "Invoke-ServyCli masks a sensitive value in the exit code error" -ActualArgs @($maskedError)

    # Act
    $lines = @(& $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo first&echo.&echo third') -ErrorContext 'Process test' })
    $linesWarning = @(& $servyModule {
        Invoke-ServyCli -Command '/c' -Arguments @('(echo first&echo.&echo third)1>&2') -ErrorContext 'Process test' -WarningVariable cliWarnings -WarningAction SilentlyContinue | Out-Null
        $cliWarnings
    }) -join '|'
    $linesError = $null
    try { & $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('(echo first&echo third)1>&2&exit 3') -ErrorContext 'Process test' -WarningAction SilentlyContinue } | Out-Null }
    catch { $linesError = $_.Exception.Message }

    # Assert
    $twoLines = 'first' + [Environment]::NewLine + 'third'
    Assert-InstallForwarding -Condition ($lines.Count -eq 3 -and ($lines -join '|') -ceq 'first||third') `
        -Description "Invoke-ServyCli returns one string per line of stdout, blank lines included" -ActualArgs $lines
    Assert-InstallForwarding -Condition ($linesWarning -ceq $twoLines) `
        -Description "Invoke-ServyCli writes every line of stderr in one warning, without blank lines" -ActualArgs @($linesWarning)
    Assert-InstallForwarding -Condition ($linesError -ceq "Process test: Servy CLI exited with code 3. Details: $twoLines") `
        -Description "The exit code error holds every line of stderr" -ActualArgs @($linesError)

    # Arrange
    $notAProgram = [System.IO.Path]::GetTempFileName()

    # Act
    $startError = $null
    try {
        & $servyModule { param($path) $script:ServyCliPath = $path } $notAProgram
        try { & $servyModule { Invoke-ServyCli -Command 'start' -ErrorContext 'Process test' } | Out-Null }
        catch { $startError = $_.Exception.Message }
    }
    finally {
        & $servyModule { param($path) $script:ServyCliPath = $path } $env:ComSpec
        Remove-Item -LiteralPath $notAProgram -Force -ErrorAction SilentlyContinue
    }

    # Assert
    Assert-InstallForwarding -Condition ("$startError" -match '^Process test: Failed to start Servy CLI: .+ \(Win32 error \d+\)\. Path: ' -and "$startError".EndsWith("Path: '$notAProgram'")) `
        -Description "Invoke-ServyCli names the file and the Win32 error when Windows cannot start it" -ActualArgs @($startError)

    # Arrange
    Set-ServyConfig -TimeoutSeconds 1

    # Act
    $timeoutError = $null
    try { & $servyModule { Invoke-ServyCli -Command '/c' -Arguments @('echo', '--password=out-secret', '&', 'echo', '--password=error-secret', '1>&2', '&', 'ping', '-n', '20', '127.0.0.1') -ErrorContext 'Process test' } | Out-Null }
    catch { $timeoutError = $_.Exception.Message }

    # Assert
    Assert-InstallForwarding -Condition ("$timeoutError" -like 'Process test: Operation timed out after 1 seconds and was terminated.*') `
        -Description "Set-ServyConfig -TimeoutSeconds limits how long Invoke-ServyCli waits, and the process is stopped" -ActualArgs @($timeoutError)
    Assert-InstallForwarding -Condition ("$timeoutError" -match 'Stdout: --password="\*\*\*"' -and "$timeoutError" -match 'Stderr: --password="\*\*\*"' -and "$timeoutError" -notmatch '-secret') `
        -Description "Invoke-ServyCli masks the partial output in the timeout error" -ActualArgs @($timeoutError)

    # Act
    Set-ServyConfig -MaxBufferChars 2048
    $timeoutAfterOtherSetting = & $servyModule { $script:ServyTimeoutSeconds }

    # Assert
    Assert-InstallForwarding -Condition ($timeoutAfterOtherSetting -eq 1) `
        -Description "Set-ServyConfig -MaxBufferChars keeps the timeout" -ActualArgs @($timeoutAfterOtherSetting)
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Invoke-ServyCli process tests threw an exception: $_" -ForegroundColor Red
}
finally {
    # The reload restores the default timeout; the path is probed again, as in section 8
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    $servyModule = Get-Module Servy
    if ($null -ne $servyModule) {
        & $servyModule { param($path, $found) $script:ServyCliPath = $path; $script:ServyCliFound = $found } $originalCliPath $originalCliFound
    }
}

Write-Host ""

# --- 18. Parameter Checks of Install-ServyService and Update-ServyService (#8834) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Parameter Check Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$checkTestExe = [System.IO.Path]::GetTempFileName()
$missingPath = Join-Path ([System.IO.Path]::GetTempPath()) ("servy_missing_" + [System.IO.Path]::GetRandomFileName())
$missingParentLog = Join-Path $missingPath 'out.log'

# Each parameter with a value both functions must refuse and the text the error must contain
$refusedCases = @(
    @{ Name = 'Path';                     Value = $missingPath;      Error = 'Executable not found: ' },
    @{ Name = 'StartupDir';               Value = $missingPath;      Error = 'Startup directory not found: ' },
    @{ Name = 'FailureProgramPath';       Value = $missingPath;      Error = 'Failure program executable not found: ' },
    @{ Name = 'FailureProgramStartupDir'; Value = $missingPath;      Error = 'Failure program startup directory not found: ' },
    @{ Name = 'PreLaunchPath';            Value = $missingPath;      Error = 'Pre-launch executable not found: ' },
    @{ Name = 'PreLaunchStartupDir';      Value = $missingPath;      Error = 'Pre-launch startup directory not found: ' },
    @{ Name = 'PostLaunchPath';           Value = $missingPath;      Error = 'Post-launch executable not found: ' },
    @{ Name = 'PostLaunchStartupDir';     Value = $missingPath;      Error = 'Post-launch startup directory not found: ' },
    @{ Name = 'PreStopPath';              Value = $missingPath;      Error = 'Pre-stop executable not found: ' },
    @{ Name = 'PreStopStartupDir';        Value = $missingPath;      Error = 'Pre-stop startup directory not found: ' },
    @{ Name = 'PostStopPath';             Value = $missingPath;      Error = 'Post-stop executable not found: ' },
    @{ Name = 'PostStopStartupDir';       Value = $missingPath;      Error = 'Post-stop startup directory not found: ' },
    @{ Name = 'Stdout';                   Value = $missingParentLog; Error = 'Parent directory does not exist: ' },
    @{ Name = 'Stderr';                   Value = $missingParentLog; Error = 'Parent directory does not exist: ' },
    @{ Name = 'PreLaunchStdout';          Value = $missingParentLog; Error = 'Parent directory does not exist: ' },
    @{ Name = 'PreLaunchStderr';          Value = $missingParentLog; Error = 'Parent directory does not exist: ' },
    @{ Name = 'EnvVars';                  Value = 'NO_EQUALS_SIGN';  Error = 'Invalid -EnvVars format' },
    @{ Name = 'PreLaunchEnv';             Value = 'NO_EQUALS_SIGN';  Error = 'Invalid -PreLaunchEnv format' }
)

# The sensitive text parameters with a length limit; a KEY=VALUE text is also valid for the two environment parameters
$maxLength = & $servyModule { $script:ServySensitiveValueMaxLength }
$longestValue = 'A=' + ('x' * ($maxLength - 2))
$limitedParams = @('Params', 'EnvVars', 'FailureProgramParams', 'PreLaunchParams', 'PreLaunchEnv', 'PostLaunchParams', 'PreStopParams', 'PostStopParams')

# The numeric parameters with the range both functions must enforce; kept here so a change to a [ValidateRange] attribute fails a check
$numericRanges = @{
    StartTimeout               = 1, 86400
    StopTimeout                = 1, 86400
    RotationSize               = 1, 10240
    MaxRotations               = 0, 10000
    HeartbeatInterval          = 5, 86400
    MaxFailedChecks            = 1, 100000
    MaxRestartAttempts         = 0, 100000
    HeartbeatUrlTimeoutSeconds = 2, 30
    PreLaunchTimeout           = 0, 86400
    PreLaunchRetryAttempts     = 0, 100000
    PreStopTimeout             = 0, 86400
}

try {
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestCliCalls++
        }
    }

    foreach ($function in @('Install-ServyService', 'Update-ServyService')) {
        foreach ($case in $refusedCases) {
            # Arrange
            $global:ServyTestCliCalls = 0
            $checkParams = @{ Name = 'Svc'; Path = $checkTestExe }
            $checkParams[$case.Name] = $case.Value

            # Act
            $checkError = $null
            try { & $function @checkParams } catch { $checkError = $_.Exception.Message }

            # Assert
            Assert-InstallForwarding -Condition ("$checkError".Contains($case.Error) -and $global:ServyTestCliCalls -eq 0) `
                -Description "$function refuses -$($case.Name) with [$($case.Error)] before servy-cli runs" -ActualArgs @($checkError)
        }

        foreach ($name in $limitedParams) {
            # Arrange
            $global:ServyTestCliCalls = 0
            $longestParams = @{ Name = 'Svc'; Path = $checkTestExe; $name = $longestValue }
            $tooLongParams = @{ Name = 'Svc'; Path = $checkTestExe; $name = ($longestValue + 'x') }

            # Act
            & $function @longestParams
            $callsForLongest = $global:ServyTestCliCalls
            $checkError = $null
            try { & $function @tooLongParams } catch { $checkError = $_.Exception.Message }

            # Assert
            Assert-InstallForwarding -Condition ($callsForLongest -eq 1 -and $global:ServyTestCliCalls -eq 1 -and "$checkError".Contains("exceeds the maximum length of $maxLength characters")) `
                -Description "$function accepts $maxLength characters in -$name and refuses one more" -ActualArgs @($checkError)
        }
        foreach ($rangeName in $numericRanges.Keys) {
            $low, $high = $numericRanges[$rangeName]
            foreach ($rangeValue in @(($low - 1), $low, $high, ($high + 1))) {
                # Arrange
                $global:ServyTestCliCalls = 0
                $rangeParams = @{ Name = 'Svc'; Path = $checkTestExe; $rangeName = $rangeValue }
                $isInRange = ($rangeValue -eq $low -or $rangeValue -eq $high)

                # Act
                $rangeFailure = $null
                try { & $function @rangeParams }
                catch [System.Management.Automation.ParameterBindingException] { $rangeFailure = $_.Exception }

                # Assert
                if ($isInRange) {
                    $rangeOk = ($null -eq $rangeFailure -and $global:ServyTestCliCalls -eq 1)
                    $rangeDescription = "$function accepts -$rangeName $rangeValue, the end of its range [$low, $high]"
                }
                else {
                    $rangeOk = ($null -ne $rangeFailure -and $rangeFailure.ParameterName -eq $rangeName -and $global:ServyTestCliCalls -eq 0)
                    $rangeDescription = "$function refuses -$rangeName $rangeValue, just outside its range [$low, $high], before servy-cli runs"
                }
                Assert-InstallForwarding -Condition $rangeOk -Description $rangeDescription -ActualArgs @($rangeValue, "$rangeFailure")
            }
        }
    }

    # Arrange
    $global:ServyTestCliCalls = 0

    # Act
    $exportError = $null
    try { Export-ServyServiceConfig -Name 'Svc' -ConfigFileType 'xml' -Path (Join-Path $missingPath 'svc.xml') } catch { $exportError = $_.Exception.Message }
    $importError = $null
    try { Import-ServyServiceConfig -ConfigFileType 'xml' -Path $missingPath } catch { $importError = $_.Exception.Message }

    # Assert
    Assert-InstallForwarding -Condition ("$exportError".Contains('Parent directory does not exist: ') -and $global:ServyTestCliCalls -eq 0) `
        -Description "Export-ServyServiceConfig refuses a file in a missing folder" -ActualArgs @($exportError)
    Assert-InstallForwarding -Condition ("$importError".Contains('Import configuration file not found: ') -and $global:ServyTestCliCalls -eq 0) `
        -Description "Import-ServyServiceConfig refuses a missing file" -ActualArgs @($importError)
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Parameter check tests threw an exception: $_" -ForegroundColor Red
}
finally {
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    Remove-Variable -Name ServyTestCliCalls -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $checkTestExe) { Remove-Item -LiteralPath $checkTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# --- 19. Invoke-ServyCli Guards and the Deprecated -EnableRotation (#8835) ---
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Running Invoke-ServyCli Guard Tests" -ForegroundColor Cyan
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host ""

$servyModule = Get-Module Servy
$originalCliPath = & $servyModule { $script:ServyCliPath }
$originalCliFound = & $servyModule { $script:ServyCliFound }
$guardTestExe = [System.IO.Path]::GetTempFileName()
$missingCli = Join-Path ([System.IO.Path]::GetTempPath()) ("servy_missing_" + [System.IO.Path]::GetRandomFileName())

# Each call Invoke-ServyCli must refuse, with the text the error must contain
$guardCases = @(
    @{ Command = 'start now'; Arguments = @();              Found = $false; Error = "Command must be a single word without spaces: 'start now'" },
    @{ Command = 'start';     Arguments = @('x' * 32001);   Found = $false; Error = 'Guard test: Command-line arguments exceed Windows maximum length (32007 characters)' },
    @{ Command = 'start';     Arguments = @('x' * 31994);   Found = $false; Error = 'Guard test: Servy CLI was not found at any of the probed locations' },
    @{ Command = 'start';     Arguments = @();              Found = $true;  Error = "Guard test: Servy CLI was located at module load time but is no longer present at '$missingCli'" }
)

try {
    foreach ($case in $guardCases) {
        # Arrange
        & $servyModule { param($path, $found) $script:ServyCliPath = $path; $script:ServyCliFound = $found } $missingCli $case.Found

        # Act
        $guardError = $null
        try { & $servyModule { param($command, $arguments) Invoke-ServyCli -Command $command -Arguments $arguments -ErrorContext 'Guard test' } $case.Command $case.Arguments | Out-Null }
        catch { $guardError = $_.Exception.Message }

        # Assert
        Assert-InstallForwarding -Condition ("$guardError".StartsWith($case.Error)) `
            -Description "Invoke-ServyCli stops with [$($case.Error)]" -ActualArgs @($guardError)
    }

    # Arrange
    & $servyModule {
        function script:Assert-Administrator { }
        function script:Invoke-ServyCli {
            param([string]$Command, [array]$Arguments, [switch]$Quiet, [string]$ErrorContext, [hashtable]$EnvironmentVariables)
            $global:ServyTestRotationArgs = @($Arguments | Where-Object { $_ -like '*SizeRotation' })
        }
    }
    $deprecationText = '-EnableRotation is deprecated. Use -EnableSizeRotation instead.'

    # Act
    Install-ServyService -Name 'Svc' -Path $guardTestExe -EnableRotation -WarningVariable installWarnings -WarningAction SilentlyContinue
    Install-ServyService -Name 'Svc' -Path $guardTestExe -EnableSizeRotation -WarningVariable plainWarnings -WarningAction SilentlyContinue
    Update-ServyService -Name 'Svc' -EnableRotation -EnableSizeRotation:$false -WarningVariable updateWarnings -WarningAction SilentlyContinue

    # Assert
    Assert-InstallForwarding -Condition ("$installWarnings" -ceq $deprecationText -and @($plainWarnings).Count -eq 0) `
        -Description "Install-ServyService warns about -EnableRotation only" -ActualArgs @("$installWarnings", "$plainWarnings")
    Assert-InstallForwarding -Condition ("$updateWarnings" -ceq $deprecationText) `
        -Description "Update-ServyService warns about -EnableRotation" -ActualArgs @("$updateWarnings")
    Assert-InstallForwarding -Condition (($global:ServyTestRotationArgs -join ' ') -ceq '--disableSizeRotation') `
        -Description "Update-ServyService lets -EnableSizeRotation win over -EnableRotation" -ActualArgs $global:ServyTestRotationArgs
}
catch {
    $script:TotalTests++
    $script:FailedTests++
    Write-Host "  [FAIL] Guard tests threw an exception: $_" -ForegroundColor Red
}
finally {
    Import-Module $scriptPath -Force -ErrorAction SilentlyContinue
    $servyModule = Get-Module Servy
    if ($null -ne $servyModule) {
        & $servyModule { param($path, $found) $script:ServyCliPath = $path; $script:ServyCliFound = $found } $originalCliPath $originalCliFound
    }
    Remove-Variable -Name ServyTestRotationArgs -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $guardTestExe) { Remove-Item -LiteralPath $guardTestExe -Force -ErrorAction SilentlyContinue }
}

Write-Host ""

# ----------------------------------------------------------------
# Summary Output
# ----------------------------------------------------------------
Write-Host "====================================================" -ForegroundColor Cyan
Write-Host " Test Summary" -ForegroundColor Cyan
Write-Host " Total   : $script:TotalTests" -ForegroundColor Gray
Write-Host " Passed  : $script:PassedTests" -ForegroundColor Green

if ($script:FailedTests -gt 0) {
    Write-Host " Failed  : $script:FailedTests" -ForegroundColor Red
    Write-Host "====================================================" -ForegroundColor Cyan
    exit 1
} else {
    Write-Host " Failed  : 0" -ForegroundColor Green
    Write-Host "====================================================" -ForegroundColor Cyan
    exit 0
}
