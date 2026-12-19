#Requires -Version 5.0

$setupScript  = Join-Path $PSScriptRoot "..\..\setup\publish-res.ps1"
$targetFolder = Join-Path $PSScriptRoot "..\Servy.CLI\Resources"

# Servy.Host.Net48.exe: the Servy service host; a Debug build of this app extracts it next to the app's executable, not to %ProgramData%\Servy
& $setupScript -ProjectName "Servy.Host" -TargetResourcesFolder $targetFolder -Configuration "Debug" -IncludeDlls
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Servy.Service.CLI.Net48.exe: the service wrapper; a Debug build of this app extracts it next to the app's executable, not to %ProgramData%\Servy
& $setupScript -ProjectName "Servy.Service" -TargetResourcesFolder $targetFolder -Configuration "Debug" -OutputSuffix "CLI" -IncludeDlls
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Servy.Restarter.Net48.exe: the restart helper extracted next to the service wrapper
& $setupScript -ProjectName "Servy.Restarter" -TargetResourcesFolder $targetFolder -Configuration "Debug"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
