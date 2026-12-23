# Builds the installer for GitHub Releases, and WinGet manifests that match it:
#   windows\publish\BoothVocalStudio-<version>-setup.exe
#   windows\publish\winget\manifests\u\UmairAdil\BoothVocalStudio\<version>\
#
# Needs the .NET 8 SDK and Inno Setup 6.3 or newer (winget install JRSoftware.InnoSetup).
param(
    [switch]$SkipTests,
    [string]$Iscc            # path to ISCC.exe, when it isn't in the usual place
)
$ErrorActionPreference = "Stop"
$env:AVALONIA_TELEMETRY_OPTOUT = "1"

function Run([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

if (-not $Iscc) {
    $places = foreach ($root in $env:LOCALAPPDATA, ${env:ProgramFiles(x86)}, $env:ProgramFiles) {
        foreach ($v in 7, 6) {
            if ($root) { Join-Path $root "Programs\Inno Setup $v\ISCC.exe"; Join-Path $root "Inno Setup $v\ISCC.exe" }
        }
    }
    $Iscc = $places | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $Iscc) { throw "Inno Setup isn't installed. Run: winget install JRSoftware.InnoSetup" }
}

Push-Location $PSScriptRoot
try {
    $project = [xml](Get-Content (Join-Path "src" "Booth.App" | Join-Path -ChildPath "Booth.App.csproj") -Raw)
    $version = "$($project.Project.PropertyGroup.Version)".Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "The version in Booth.App.csproj must look like 1.2.3. It is '$version'." }

    if (-not $SkipTests) { Run "The tests" { dotnet test (Join-Path "tests" "Booth.Core.Tests") } }

    $publish = Join-Path $PSScriptRoot "publish"
    $app = Join-Path $publish "app"
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    Run "The build" { dotnet publish (Join-Path "src" "Booth.App") -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -p:DebugType=none -o $app }
    Run "Inno Setup" { & $Iscc /Qp "/DAppVersion=$version" (Join-Path "installer" "Booth.iss") }

    $setup = Join-Path $publish "BoothVocalStudio-$version-setup.exe"
    $hash = (Get-FileHash $setup -Algorithm SHA256).Hash
    $folder = $publish
    foreach ($part in "winget", "manifests", "u", "UmairAdil", "BoothVocalStudio", $version) { $folder = Join-Path $folder $part }
    New-Item -ItemType Directory -Force $folder | Out-Null
    foreach ($file in Get-ChildItem (Join-Path "installer" "winget") -Filter "*.yaml") {
        $text = (Get-Content $file.FullName -Raw -Encoding UTF8).Replace("`r`n", "`n").Replace("{VERSION}", $version).Replace("{SHA256}", $hash).Replace("{DATE}", (Get-Date -Format "yyyy-MM-dd"))
        [IO.File]::WriteAllText((Join-Path $folder $file.Name), $text)
    }
    Write-Host "Built $setup"
    Write-Host "SHA-256 $hash"
    Write-Host "WinGet manifests are in $folder"
    Write-Host "Upload exactly this installer to the GitHub release v$version. Another build has another SHA-256."
}
finally { Pop-Location }
