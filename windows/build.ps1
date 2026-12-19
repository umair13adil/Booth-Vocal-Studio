# Builds Booth for Windows as one self-contained Booth.exe in windows\publish\.
# Needs the .NET 8 SDK (winget install Microsoft.DotNet.SDK.8).
$ErrorActionPreference = "Stop"
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
Set-Location $PSScriptRoot
dotnet test tests\Booth.Core.Tests
dotnet publish src\Booth.App -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
Write-Host "Built $PSScriptRoot\publish\Booth.exe"
