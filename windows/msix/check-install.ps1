# After package-msix.ps1 -Install on a test machine: starts Booth from the package and checks where its settings go.
# It writes to %APPDATA%\Booth, so it refuses to run where Booth is already used.
$ErrorActionPreference = "Stop"
$old = Join-Path $env:APPDATA "Booth"
if (Test-Path $old) { throw "$old exists. This check is for a machine without Booth on it." }
$package = Get-AppxPackage "UmairAdil.BoothVocalStudio"
if (-not $package) { throw "The package isn't installed." }
if ($package.PackageFamilyName -ne "UmairAdil.BoothVocalStudio_mnx95e59h6788") { throw "The family name is $($package.PackageFamilyName), not the one Partner Center shows." }

# Settings of a Booth that was installed another way.
New-Item -ItemType Directory $old | Out-Null
'{ "AppMode": "quick", "QuickNudgeMs": 12.5 }' | Set-Content (Join-Path $old "settings.json") -Encoding ASCII

Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!Booth"
Start-Sleep 20
$booth = Get-Process Booth -ErrorAction SilentlyContinue
if (-not $booth) { throw "Booth isn't running 20 seconds after it was started from the package." }
if ($booth.Path -notlike "$($package.InstallLocation)*") { throw "The wrong Booth is running: $($booth.Path)" }
if ($booth.MainWindowHandle -eq 0) { throw "Booth runs but shows no window." }
Write-Host "Booth runs from the package. Window: $($booth.MainWindowTitle)"

$settings = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState\Booth\settings.json"
if (-not (Test-Path $settings)) { throw "The old settings weren't taken over to $settings" }
if ((Get-Content $settings -Raw) -notmatch '12\.5') { throw "The settings in $settings aren't the old ones." }
Write-Host "Settings were taken over to $settings"

$booth | Stop-Process
Get-AppxPackage "UmairAdil.BoothVocalStudio" | Remove-AppxPackage
Remove-Item $old -Recurse
Write-Host "The package installs, starts, keeps the old settings and uninstalls."
