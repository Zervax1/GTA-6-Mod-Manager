#!/usr/bin/env bash
# Builds the installers into dist/ (no .NET install needed to run them).
#   ./build.sh               every platform, whichever OS this runs on
#   ./build.sh all           the same
#   ./build.sh windows       only Windows (x64)
#   ./build.sh linux         only Linux (x64 glibc: Ubuntu, Arch, Debian, Mint, SteamOS...)
#   ./build.sh linux-musl    Alpine and other musl distros
# Every platform is a single self-contained file, so any OS builds all of them.
# The installer is the app itself: a copy whose name contains "Setup" opens the install window,
# which copies the app into place, so there is nothing else to ship.
# The file names must not change: the self-updater and the release workflow look for them.
set -euo pipefail
cd "$(dirname "$0")"

# Resolve the SDK without requiring a shell startup file to modify PATH.
# DOTNET_ROOT supports custom SDK locations; ~/.dotnet is dotnet-install's default.
dotnet_cmd=$(command -v dotnet || true)
if [ -z "$dotnet_cmd" ]; then
  for sdk_dir in "${DOTNET_ROOT:-}" "$HOME/.dotnet"; do
    if [ -n "$sdk_dir" ] && [ -x "$sdk_dir/dotnet" ]; then
      dotnet_cmd="$sdk_dir/dotnet"
      break
    fi
  done
fi
if [ -z "$dotnet_cmd" ]; then
  echo "The .NET 11 SDK is required to build. Install it in ~/.dotnet, add dotnet to PATH, or set DOTNET_ROOT to its installation directory." >&2
  exit 1
fi

project=src/GTA6-Mod-Manager.App/GTA6-Mod-Manager.App.csproj
staging=src/GTA6-Mod-Manager.App/bin/publish   # git-ignored
targets=("$@")
if [ $# -eq 0 ] || [ "$1" = all ]; then
  targets=(windows linux linux-musl)
fi

build_installer() {
  local rid=$1 exe=$2 name=$3
  echo "==> $rid -> dist/$name"
  rm -rf "$staging/$rid"
  "$dotnet_cmd" publish "$project" -c Release -r "$rid" -o "$staging/$rid" --nologo
  mkdir -p dist
  cp "$staging/$rid/$exe" "dist/$name"
  chmod +x "dist/$name" 2>/dev/null || true   # no-op on Windows file systems
}

for target in "${targets[@]}"; do
  case $target in
    linux)      build_installer linux-x64 GTA6-Mod-Manager GTA6-Mod-Manager-Setup-linux-x64 ;;
    linux-musl) build_installer linux-musl-x64 GTA6-Mod-Manager GTA6-Mod-Manager-Setup-linux-musl-x64 ;;
    windows)    build_installer win-x64 GTA6-Mod-Manager.exe GTA6-Mod-Manager-Setup-win-x64.exe ;;
    *)
      echo "Unknown target '$target' (use windows, linux, linux-musl or all)" >&2
      exit 1
      ;;
  esac
done

echo
echo "Done:"
ls -lh dist/GTA6-Mod-Manager-* 2>/dev/null || true
