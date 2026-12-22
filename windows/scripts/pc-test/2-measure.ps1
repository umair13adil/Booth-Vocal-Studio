# Tonight's Booth test, step 2: what can be measured without Umair. FL Studio must be closed, and stay closed.
# Give it one or two real vocals as WAV. Run it BEFORE opening Booth: Booth reads the measured sound levels when it starts.
param([string[]]$Vocals = @(), [string]$Apps = "E:\Apps")
$ErrorActionPreference = "Stop"
if (Get-Process FL64, FL -ErrorAction SilentlyContinue) { throw "FL Studio is open. Ask Umair to save and close it." }
if (Get-Process Booth -ErrorAction SilentlyContinue) { throw "Close Booth first." }
foreach ($v in $Vocals) { if (-not (Test-Path $v)) { throw "Not found: $v" } }
$out = Join-Path $Apps "booth test out"   # the spaces are part of the test
New-Item -ItemType Directory -Force $out | Out-Null
Push-Location (Join-Path $Apps "booth-test\windows")
try {
    $ErrorActionPreference = "Continue"
    dotnet build tools\Booth.FlProbe -v q
    if ($LASTEXITCODE -ne 0) { throw "The probe didn't build." }
    $probe = "tools\Booth.FlProbe\bin\Debug\net8.0\Booth.FlProbe.dll"
    dotnet $probe sounds (Join-Path $out "sounds") --save 2>&1 | Tee-Object (Join-Path $out "sounds.txt")
    if ($LASTEXITCODE -ne 0) { throw "sounds stopped with an error, see sounds.txt" }
    dotnet $probe ideas (Join-Path $out "ideas") @Vocals 2>&1 | Tee-Object (Join-Path $out "ideas.txt")
    if ($LASTEXITCODE -ne 0) { throw "ideas stopped with an error, see ideas.txt" }
    dotnet $probe e2e (Join-Path $out "genres") Jazz Funk Rock House 2>&1 | Tee-Object (Join-Path $out "genres.txt")
    if ($LASTEXITCODE -ne 0) { throw "e2e stopped with an error, see genres.txt" }
} finally { Pop-Location }
Write-Host "Done. Look for: SILENT and 'not used' in sounds.txt, 'one launch' and the seconds in ideas.txt, -inf for a whole part in genres.txt."
