# Tonight's Booth test, step 1: back up, build the test version beside the current one, install the FL Studio script.
# Leaves E:\Apps\booth (and the Booth.exe in it) exactly as it is. Safe to run again after a fix: it updates and rebuilds.
param([string]$Apps = "E:\Apps", [string]$Branch = "main")
$ErrorActionPreference = "Stop"
$repo = Join-Path $Apps "booth"; $test = Join-Path $Apps "booth-test"
function Run([string]$what, [scriptblock]$cmd) {
    Write-Host "== $what"
    $ErrorActionPreference = "Continue"   # git and dotnet write normal messages to stderr
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)" }
}
if (Get-Process Booth -ErrorAction SilentlyContinue) { throw "Close Booth first." }

# 1. Backup, once: the current Booth.exe, its settings, and the songs.
$backup = Join-Path $Apps "booth-backup-2026-12-22"
if (Test-Path (Join-Path $backup "done.txt")) { Write-Host "Backup already made: $backup" }
else {
    New-Item -ItemType Directory -Force $backup | Out-Null
    $settings = Join-Path $env:APPDATA "Booth"
    $songs = Join-Path ([Environment]::GetFolderPath("MyMusic")) "Booth"
    $file = Join-Path $settings "settings.json"
    if (Test-Path $file) { $s = Get-Content $file -Raw | ConvertFrom-Json; if ($s.LibraryRoot) { $songs = $s.LibraryRoot } }
    $from = @{ exe = (Join-Path $repo "windows\publish"); settings = $settings; songs = $songs }
    if (-not (Test-Path (Join-Path $from.exe "Booth.exe"))) { throw "No Booth.exe in $($from.exe). Find the current one before going on." }
    $size = 0
    foreach ($p in $from.Values) { if (Test-Path $p) { $size += (Get-ChildItem $p -Recurse -File | Measure-Object Length -Sum).Sum } }
    $free = (Get-Item $Apps).PSDrive.Free
    Write-Host ("Backing up {0:0.0} GB, {1:0.0} GB free" -f ($size / 1GB), ($free / 1GB))
    if ($free -lt $size + 5GB) { throw "Not enough free space for the backup and the build." }
    foreach ($k in $from.Keys) { if (Test-Path $from[$k]) { Copy-Item $from[$k] (Join-Path $backup $k) -Recurse -Force } }
    if (-not (Test-Path (Join-Path $backup "exe\Booth.exe"))) { throw "The backup has no Booth.exe." }
    Set-Content (Join-Path $backup "done.txt") "songs from $songs"
}

# 2. The test version, in its own folder.
Run "Fetch" { git -C $repo fetch origin $Branch }
$commit = git -C $repo rev-parse FETCH_HEAD   # each worktree has its own FETCH_HEAD, so pass the commit itself
if (Test-Path $test) { Run "Update the test copy" { git -C $test checkout --detach $commit } }
else { Run "Make the test copy" { git -C $repo worktree add --detach $test $commit } }
Run "Version" { git -C $test log -1 --format="%h %s" }

# 3. Tests, then Booth.exe. (build.ps1 goes on after a failed test, so the two are run here one by one.)
$env:AVALONIA_TELEMETRY_OPTOUT = "1"; $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Push-Location (Join-Path $test "windows")
try {
    Run "Tests" { dotnet test tests\Booth.Core.Tests }
    Run "Build Booth.exe" { dotnet publish src\Booth.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish }
} finally { Pop-Location }

# 4. The FL Studio script.
$fl = Join-Path ([Environment]::GetFolderPath("MyDocuments")) "Image-Line\FL Studio\Settings"
if (-not (Test-Path $fl)) { throw "FL Studio's settings folder isn't at $fl. Look in FL: Options > File Settings > User data folder." }
$to = Join-Path $fl "Hardware\BoothTransport"
New-Item -ItemType Directory -Force $to | Out-Null
Copy-Item (Join-Path $test "windows\scripts\fl-studio\BoothTransport\*.py") $to -Force
Write-Host "FL script: $to"

$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath("Desktop")) "Booth test.lnk"))
$link.TargetPath = Join-Path $test "windows\publish\Booth.exe"
$link.Save()
Write-Host "Ready. The test version is 'Booth test' on the desktop; 'Booth' is still the current one."
