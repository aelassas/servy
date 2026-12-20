#Requires -Version 5.0

param(
    [string]$Tfm     = "",
    [string]$Runtime = "win-x64"
)

$setupScript = Join-Path $PSScriptRoot "..\..\setup\publish-res.ps1"
$targetFolder = Join-Path $PSScriptRoot "Resources"

. (Join-Path $PSScriptRoot "..\..\setup\common-helpers.ps1")

# Servy.Host.exe: the Servy service host; a Debug build of this app extracts it next to the app's executable, not to %ProgramData%\Servy
& $setupScript -ProjectName "Servy.Host" -TargetResourcesFolder $targetFolder -Configuration "Debug" -Tfm $Tfm -Runtime $Runtime
Assert-LastExitCode "publish-res.ps1 failed for Servy.Host"

# Servy.Service.CLI.exe: the service wrapper; a Debug build of this app extracts it next to the app's executable, not to %ProgramData%\Servy
& $setupScript -ProjectName "Servy.Service" -TargetResourcesFolder $targetFolder -Configuration "Debug" -OutputSuffix "CLI" -Tfm $Tfm -Runtime $Runtime
Assert-LastExitCode "publish-res.ps1 failed for Servy.Service"

# Servy.Restarter.exe: the restart helper extracted next to the service wrapper
& $setupScript -ProjectName "Servy.Restarter" -TargetResourcesFolder $targetFolder -Configuration "Debug" -Tfm $Tfm -Runtime $Runtime
Assert-LastExitCode "publish-res.ps1 failed for Servy.Restarter"
