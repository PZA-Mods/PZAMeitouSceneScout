# PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
param(
    [string]$MeitouDir = "",
    [switch]$Check
)
$ErrorActionPreference = "Stop"
$modDir = $PSScriptRoot
$root = Split-Path -Parent $modDir
$buildArgs = @("build", "$modDir\PZAMeitouSceneScout.csproj", "-c", "Release")
if ($MeitouDir) { $buildArgs += "-p:MeitouDir=$MeitouDir" }
& dotnet @buildArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Stage out\PZASceneScout\ (the release path's install folder): the DLL, meitou.json, the Cat-Lon dance and the .mod. No .pdb.
# captured-scenes.json is added by the release package from mod\scenes (a dev install keeps the player's own).
$bin = Join-Path $modDir "bin\Release\net11.0"
$stage = Join-Path $modDir "out\PZASceneScout"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force (Join-Path $stage "anim") | Out-Null
Copy-Item (Join-Path $bin "PZAMeitouSceneScout.dll"), (Join-Path $bin "meitou.json"), (Join-Path $modDir "PZASceneScout.mod") $stage
Copy-Item (Join-Path $bin "anim\*") (Join-Path $stage "anim")
Copy-Item (Join-Path $modDir "locale") $stage -Recurse -Force

if ($Check) {
    $runArgs = @("run", "--project", "$root\tests\check\check.csproj", "-c", "Release")
    if ($MeitouDir) { $runArgs += "-p:MeitouDir=$MeitouDir" }
    & dotnet @runArgs
    exit $LASTEXITCODE
}
