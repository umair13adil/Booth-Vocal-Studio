# Builds the Microsoft Store package: windows\publish\BoothVocalStudio_<version>_x64.msix
#
#   .\package-msix.ps1                  tests, build, package. Upload the .msix in Partner Center.
#   .\package-msix.ps1 -Install         also installs it on this PC from publish\msix, to try it before the Store has it.
#                                       Needs Developer Mode (Settings > System > For developers). No certificate needed.
#   .\package-msix.ps1 -Uninstall       removes that test install again. Your songs stay.
#
# The package isn't signed: the Store signs it. It can't be opened with a double-click, so use -Install to try it.
# Needs the .NET 8 SDK. Uses the Windows SDK's makeappx if it's installed, else fetches Microsoft's build tools from NuGet.
param(
    [switch]$SkipTests,
    [switch]$Install,
    [switch]$Uninstall,
    [string]$SdkBin          # a folder with makeappx.exe and makepri.exe, to use instead of looking for one
)
$ErrorActionPreference = "Stop"
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
$name = "UmairAdil.BoothVocalStudio"

if ($Uninstall) {
    Get-AppxPackage $name | Remove-AppxPackage
    Write-Host "Removed the test install."
    return
}

function Run([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

function Find-SdkBin {
    if ($SdkBin) { return $SdkBin }
    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $kits) {
        $found = Get-ChildItem $kits -Directory -Filter "10.*" | Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName "x64" } |
            Where-Object { (Test-Path (Join-Path $_ "makeappx.exe")) -and (Test-Path (Join-Path $_ "makepri.exe")) } |
            Select-Object -First 1
        if ($found) { return $found }
    }
    $version = "10.0.28000.1839"
    $sha256 = "B9A0299EAC4CD2495745971939C989F3197A39B58F228DAFA7A61E5928BBCBDF"
    $folder = Join-Path $PSScriptRoot "publish\tools\sdk-$version"
    $bin = Join-Path $folder "bin\10.0.28000.0\x64"
    if (-not (Test-Path (Join-Path $bin "makeappx.exe"))) {
        Write-Host "Fetching Microsoft's packaging tools from NuGet..."
        New-Item -ItemType Directory -Force $folder | Out-Null
        $zip = "$folder.zip"
        $ProgressPreference = "SilentlyContinue"
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing -OutFile $zip `
            "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/$version/microsoft.windows.sdk.buildtools.$version.nupkg"
        if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $sha256) { Remove-Item $zip; throw "The packaging tools didn't download correctly. Try again." }
        Expand-Archive $zip $folder -Force
        Remove-Item $zip
    }
    return $bin
}

Push-Location $PSScriptRoot
try {
    $project = [xml](Get-Content (Join-Path "src" "Booth.App" | Join-Path -ChildPath "Booth.App.csproj") -Raw)
    $version = "$($project.Project.PropertyGroup.Version)".Trim()
    if ($version -notmatch '^[1-9]\d*\.\d+\.\d+$') { throw "The version in Booth.App.csproj must look like 1.2.3 and not start with 0. It is '$version'." }
    $version = "$version.0"      # the Store keeps the fourth number for itself
    $bin = Find-SdkBin

    if (-not $SkipTests) { Run "The tests" { dotnet test (Join-Path "tests" "Booth.Core.Tests") } }

    # A folder of files, not one Booth.exe: the package is one file already, and a single exe would unpack itself at every start.
    $publish = Join-Path $PSScriptRoot "publish"
    $layout = Join-Path $publish "msix"
    if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
    Run "The build" { dotnet publish (Join-Path "src" "Booth.App") -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -p:DebugType=none -o $layout }

    Copy-Item (Join-Path "msix" "Assets") $layout -Recurse
    Copy-Item (Join-Path ".." "LICENSE") (Join-Path $layout "LICENSE.txt")
    Copy-Item "THIRD-PARTY-NOTICES.txt" $layout
    $manifest = Get-Content (Join-Path "msix" "AppxManifest.xml") -Raw -Encoding UTF8
    if (-not $manifest.Contains('Version="0.0.0.0"')) { throw "msix\AppxManifest.xml no longer has the version placeholder." }
    [IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest.Replace('Version="0.0.0.0"', "Version=""$version"""))

    # resources.pri tells Windows which size of each picture to use.
    $config = Join-Path (Join-Path $PSScriptRoot "msix") "priconfig.xml"
    Run "makepri" { & (Join-Path $bin "makepri.exe") new /pr $layout /cf $config /mn (Join-Path $layout "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o }

    $msix = Join-Path $publish "BoothVocalStudio_${version}_x64.msix"
    Run "makeappx" { & (Join-Path $bin "makeappx.exe") pack /d $layout /p $msix /o }
    Write-Host "Built $msix"

    if ($Install) {
        Add-AppxPackage -Register (Join-Path $layout "AppxManifest.xml") -ForceApplicationShutdown
        Write-Host "Installed from $layout (keep that folder while you test). Booth Vocal Studio is in the Start menu."
    }
}
finally { Pop-Location }
