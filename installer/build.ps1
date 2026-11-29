param([string]$Version = "1.0.0")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "publish\win-x64"

if (-not (Test-Path "$root\src\TimeQuest.App\appsettings.local.json")) {
    throw "src\TimeQuest.App\appsettings.local.json is missing; the installed app would have no Supabase URL/key."
}

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish "$root\src\TimeQuest.App\TimeQuest.App.csproj" -c Release -p:Platform=x64 -p:SelfContained=true `
    -p:SatelliteResourceLanguages=en -p:DebugType=none -p:Version=$Version -o $publish
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup not found. Install it: winget install JRSoftware.InnoSetup" }
& $iscc "/DAppVersion=$Version" "$PSScriptRoot\TimeQuest.iss"
