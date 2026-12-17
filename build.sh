#!/usr/bin/env bash
# Builds the installers into dist/ (no .NET install needed to run them).
#   ./build.sh            the installer for this OS
#   ./build.sh linux      Linux (x64 glibc: Ubuntu, Fedora, Arch, Debian, openSUSE, Mint, SteamOS...)
#   ./build.sh windows    Windows (cross-builds fine from Linux)
#   ./build.sh linux-musl Alpine and other musl distros
#   ./build.sh all        Linux and Windows
# The installer is the app itself: a copy whose name contains "Setup" opens the install window,
# which copies the app into place, so there is nothing else to ship.
set -euo pipefail
cd "$(dirname "$0")"

project=src/GTA6-Mod-Manager.App/GTA6-Mod-Manager.App.csproj
staging=src/GTA6-Mod-Manager.App/bin/publish   # git-ignored
targets=("$@")
if [ $# -eq 0 ]; then
  case "$(uname -s)" in
    Linux)                         targets=(linux) ;;
    MINGW*|MSYS*|CYGWIN*)          targets=(windows) ;;   # Git Bash on Windows
    *) echo "Unsupported OS '$(uname -s)': pass a target (linux, windows, linux-musl, all)" >&2; exit 1 ;;
  esac
elif [ "$1" = all ]; then
  targets=(linux windows)
fi

build_installer() {
  local rid=$1 exe=$2 name=$3
  echo "==> $rid -> dist/$name"
  rm -rf "$staging/$rid"
  dotnet publish "$project" -c Release -r "$rid" -o "$staging/$rid" --nologo
  mkdir -p dist
  cp "$staging/$rid/$exe" "dist/$name"
  chmod +x "dist/$name"
}

for target in "${targets[@]}"; do
  case $target in
    linux)      build_installer linux-x64 GTA6-Mod-Manager GTA6-Mod-Manager-Setup-linux-x64 ;;
    linux-musl) build_installer linux-musl-x64 GTA6-Mod-Manager GTA6-Mod-Manager-Setup-linux-musl-x64 ;;
    windows)    build_installer win-x64 GTA6-Mod-Manager.exe GTA6-Mod-Manager-Setup-win-x64.exe ;;
    *)
      echo "Unknown target '$target' (use linux, windows, linux-musl or all)" >&2
      exit 1
      ;;
  esac
done

echo
echo "Done:"
ls -lh dist/GTA6-Mod-Manager-Setup-* 2>/dev/null || true
