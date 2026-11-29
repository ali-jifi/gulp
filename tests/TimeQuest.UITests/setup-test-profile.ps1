# Opens TimeQuest with the UI-test data folder so you can sign in with a test account and finish onboarding once.
# Signed-in UI tests reuse this session afterwards. Your normal TimeQuest data is not touched.
$root = Resolve-Path "$PSScriptRoot\..\.."
$exe = if ($env:TIMEQUEST_EXE) { $env:TIMEQUEST_EXE } else { "$root\src\TimeQuest.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\TimeQuest.exe" }
if (-not (Test-Path $exe)) { throw "Build the app first: dotnet build src/TimeQuest.App" }

Stop-Process -Name TimeQuest -ErrorAction SilentlyContinue
$env:TIMEQUEST_DATA_DIR = "$env:LOCALAPPDATA\TimeQuest.UITests\signed-in"
Start-Process $exe -Wait
Write-Host "Test profile saved to $env:TIMEQUEST_DATA_DIR"
