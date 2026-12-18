# Builds the installers into dist\ (no .NET install needed to run them).
#   .\build.ps1                 every platform, whichever OS this runs on
#   .\build.ps1 all             the same
#   .\build.ps1 windows         only Windows
#   .\build.ps1 linux           only Linux
#   .\build.ps1 linux-musl      Alpine and other musl distros
# Every platform is a single self-contained file, so any OS builds all of them.
# The installer is the app itself: a copy whose name contains "Setup" opens the install window,
# which copies the app into place, so there is nothing else to ship.
# The file names must not change: the self-updater and the release workflow look for them.
param([string[]]$Targets = @())
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if ($Targets.Count -eq 0 -or $Targets -contains "all") {
    $Targets = @("windows", "linux", "linux-musl")
}

$project = "src\GTA6-Mod-Manager.App\GTA6-Mod-Manager.App.csproj"
$staging = "src\GTA6-Mod-Manager.App\bin\publish"   # git-ignored

function Build-Installer($rid, $exe, $name) {
    Write-Host "==> $rid -> dist\$name"
    $out = "$staging\$rid"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish $project -c Release -r $rid -o $out --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }
    New-Item -ItemType Directory -Force dist | Out-Null
    Copy-Item "$out\$exe" "dist\$name" -Force
}

foreach ($target in $Targets) {
    switch ($target) {
        "windows"    { Build-Installer "win-x64" "GTA6-Mod-Manager.exe" "GTA6-Mod-Manager-Setup-win-x64.exe" }
        "linux"      { Build-Installer "linux-x64" "GTA6-Mod-Manager" "GTA6-Mod-Manager-Setup-linux-x64" }
        "linux-musl" { Build-Installer "linux-musl-x64" "GTA6-Mod-Manager" "GTA6-Mod-Manager-Setup-linux-musl-x64" }
        default      { throw "Unknown target '$target' (use windows, linux, linux-musl or all)" }
    }
}

Get-ChildItem dist\GTA6-Mod-Manager-* -ErrorAction SilentlyContinue | Format-Table Name, Length
