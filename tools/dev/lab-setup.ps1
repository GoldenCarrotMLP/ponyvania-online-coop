# Developer lab: a full copy of the game in labgame\ running a lab build whose save folder is
# %LOCALAPPDATA%\PonyvaniaNetLab, so tests never touch the real game or the real saves.
# Run again after changing src\ or bin\netplay.dll to rebuild the lab. Then use run2.ps1 / step.ps1 / mash2.ps1.
param([string]$GameDir = "", [switch]$NoSaves)
$ErrorActionPreference = "Stop"
$n = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ($GameDir -eq "") { $GameDir = Split-Path -Parent $n }
if (-not (Test-Path -LiteralPath (Join-Path $GameDir "Ponyvania.exe"))) { throw "Ponyvania.exe not found in $GameDir (pass -GameDir)" }
$lab = Join-Path $n "labgame"
$work = Join-Path $n "work"
New-Item -ItemType Directory -Force -Path $lab, $work | Out-Null

# The patcher is the wizard exe (its embedded patch is rebuilt from src\ and bin\ by dotnet build).
& dotnet build (Join-Path $n "wizard\PonyvaniaOnlineCoop.csproj") -c Release -nologo -v quiet | Out-Null
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }
$exe = Join-Path $n "wizard\bin\Release\PonyvaniaOnlineCoop.exe"

# Game files (music, language files, runner) - everything except data.win, mod files, logs and the uninstaller.
Get-ChildItem -LiteralPath $GameDir -File |
    Where-Object { $_.Name -notmatch '^(data\.win.*|Uninstall\..*|netplay.*|.*\.bat|.*\.log)$' } |
    ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $lab -Force }

# The lab is built from the ORIGINAL data.win (data.win.original if the real game is already patched).
$orig = Join-Path $GameDir "data.win.original"
if (-not (Test-Path -LiteralPath $orig)) { $orig = Join-Path $GameDir "data.win" }
Remove-Item -LiteralPath (Join-Path $lab "data.win.original"), (Join-Path $lab "netplay.build") -ErrorAction SilentlyContinue
Copy-Item -LiteralPath $orig -Destination (Join-Path $lab "data.win") -Force
$out = Join-Path $lab "data.win.lab"
$log = Join-Path $work "lab-build.log"
$p = Start-Process -FilePath $exe -ArgumentList "--build `"$lab`" --output `"$out`" --lab --quiet --log `"$log`"" -Wait -PassThru
Get-Content -LiteralPath $log | Select-Object -Last 3
if ($p.ExitCode -ne 0) { throw "lab build failed (see $log)" }
Move-Item -LiteralPath $out -Destination (Join-Path $lab "data.win") -Force
Copy-Item -LiteralPath (Join-Path $n "bin\netplay.dll") -Destination $lab -Force

# Seed the lab save folder with copies of the real saves (only files that are not there yet).
if (-not $NoSaves) {
    $real = Join-Path $env:LOCALAPPDATA "Ponyvania"
    $labSaves = Join-Path $env:LOCALAPPDATA "PonyvaniaNetLab"
    New-Item -ItemType Directory -Force -Path $labSaves | Out-Null
    if (Test-Path -LiteralPath $real) {
        Get-ChildItem -LiteralPath $real -File | Where-Object { $_.Name -match '^(settings\.ini|saveData\.ini|ponySaveFile\d+|savePonyFile\d+)$' } |
            Where-Object { -not (Test-Path -LiteralPath (Join-Path $labSaves $_.Name)) } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $labSaves }
    }
}
"Lab ready: $lab  (saves and netplay logs: %LOCALAPPDATA%\PonyvaniaNetLab)"
