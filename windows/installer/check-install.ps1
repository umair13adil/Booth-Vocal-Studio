# On a test machine: installs the installer that build-installer.ps1 made, starts Booth, and uninstalls it again.
$ErrorActionPreference = "Stop"
$setup = Get-ChildItem (Join-Path $PSScriptRoot "..\publish") -Filter "BoothVocalStudio-*-setup.exe" | Select-Object -First 1
$app = Join-Path $env:LOCALAPPDATA "Programs\Booth Vocal Studio"
if (Test-Path $app) { throw "$app exists. This check is for a machine without Booth on it." }

$p = Start-Process $setup.FullName "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "The installer ended with $($p.ExitCode)." }
$guid = [regex]::Match((Get-Content (Join-Path $PSScriptRoot "Booth.iss") -Raw), 'AppId=\{(\{[0-9A-F-]+\})').Groups[1].Value
$entry = Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\${guid}_is1"
Write-Host "Installed: $($entry.DisplayName), $($entry.DisplayVersion), $($entry.Publisher)"
if ("$($entry.PSChildName)" -ne "${guid}_is1") { throw "Unexpected uninstall entry" }
if ((Get-Content (Join-Path $PSScriptRoot "winget\UmairAdil.BoothVocalStudio.installer.yaml") -Raw) -notmatch [regex]::Escape("${guid}_is1")) { throw "The WinGet draft has another ProductCode." }

Start-Process (Join-Path $app "Booth.exe")
Start-Sleep 20
$booth = Get-Process Booth -ErrorAction SilentlyContinue
if (-not $booth) { throw "Booth isn't running 20 seconds after it was started." }
if ($booth.MainWindowHandle -eq 0) { throw "Booth runs but shows no window." }

# What it looks like on a real Windows.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$picture = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
[System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
$picture.Save((Join-Path $PSScriptRoot "..\publish\booth-on-windows.png"))
$booth | Stop-Process
Start-Sleep 2

$p = Start-Process (Join-Path $app "unins000.exe") "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -Wait -PassThru
Start-Sleep 5     # the uninstaller finishes from a copy of itself
if (Test-Path (Join-Path $app "Booth.exe")) { throw "Booth.exe is still there after uninstalling." }
Write-Host "The installer installs, Booth starts, and uninstalling removes it."
