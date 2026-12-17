# Builds the installers into dist\ (no .NET install needed to run them).
#   .\build.ps1                 the installer for this OS
#   .\build.ps1 windows         Windows
#   .\build.ps1 linux           Linux
#   .\build.ps1 linux-musl      Alpine and other musl distros
#   .\build.ps1 all             Windows and Linux
# The installer is the app itself: a copy whose name contains "Setup" opens the install window,
# which copies the app into place, so there is nothing else to ship.
param([string[]]$Targets = @())
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if ($Targets.Count -eq 0) {
    # PowerShell 7 also runs on Linux; Windows PowerShell 5 has no $IsLinux (treated as Windows).
    $Targets = if ($IsLinux) { @("linux") } else { @("windows") }
} elseif ($Targets -contains "all") {
    $Targets = @("windows", "linux")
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

Get-ChildItem dist\GTA6-Mod-Manager-Setup-* -ErrorAction SilentlyContinue | Format-Table Name, Length
