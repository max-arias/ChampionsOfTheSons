# Build entry point. Usage:
#   ./build.ps1            build + test the core (no game needed)
#   ./build.ps1 test       same
#   ./build.ps1 mod        build the RedLoader mod and copy it into the game's Mods folder
#   ./build.ps1 all        both
param([ValidateSet('test', 'mod', 'all')][string]$Target = 'test')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Use a dotnet whose SDK fits global.json: PATH first, then the local install in D:\dev\deps\dotnet.
# "dotnet --version" fails when none fits; --list-sdks also lists SDKs global.json refuses (a system-wide .NET 11).
function Find-Dotnet {
    $ErrorActionPreference = 'Continue' # Windows PowerShell turns a native command's error output into an exception otherwise
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) {
        & $cmd.Source --version 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { return $cmd.Source }
    }
    $local = 'D:\dev\deps\dotnet\dotnet.exe'
    if (Test-Path $local) { $env:DOTNET_ROOT = Split-Path $local; return $local }
    throw 'No .NET SDK found. Install the .NET 10 SDK (winget install Microsoft.DotNet.SDK.10).'
}
$dotnet = Find-Dotnet

# Translation tables: structural problems fail the build; missing or stale translations only warn (docs/translations.md).
function Test-Translations {
    $py = Get-Command python -ErrorAction SilentlyContinue
    if (-not $py) { Write-Warning 'python not found: skipping tools/check_translations.py'; return }
    & $py.Source -I tools/check_translations.py --lenient
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

if ($Target -in 'test', 'all') {
    Test-Translations
    & $dotnet test ChampionsOfTheSons.slnx -c Debug
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
if ($Target -in 'mod', 'all') {
    & $dotnet build src/ChampionsOfTheSons.Mod/ChampionsOfTheSons.Mod.csproj -c Debug
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
