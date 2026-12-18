#!/usr/bin/env bash
# Used inside disposable distro containers by the Linux installer workflow.
set -euo pipefail
case "$1" in
  apt)
    apt-get update
    DEBIAN_FRONTEND=noninteractive apt-get install -y xvfb xdotool xauth libice6 libsm6 libfontconfig1 libgl1 libxrandr2 libxi6 libxcursor1 fonts-dejavu-core openssl ca-certificates
    ;;
  dnf)
    dnf install -y xorg-x11-server-Xvfb xdotool libICE libSM fontconfig libglvnd-glx libXrandr libXi libXcursor dejavu-sans-fonts shadow-utils
    ;;
  pacman)
    pacman -Syu --noconfirm xorg-server-xvfb xdotool libice libsm fontconfig libglvnd libxrandr libxi libxcursor ttf-dejavu
    ;;
  zypper)
    zypper --non-interactive install xorg-x11-server-Xvfb xdotool libICE6 libSM6 fontconfig libGL1 libXrandr2 libXi6 libXcursor1 dejavu-fonts shadow
    ;;
  *) exit 2 ;;
esac
useradd --create-home player
su - player -s /bin/bash <<'SMOKE'
set -euo pipefail
export DISPLAY=:99
Xvfb "$DISPLAY" -screen 0 1280x900x24 -nolisten tcp &
for ((i=0; i<100; i++)); do
    if xdotool getdisplaygeometry >/dev/null 2>&1; then break; fi
    sleep 0.1
done
xdotool getdisplaygeometry
setup=/repo/dist/GTA6-Mod-Manager-Setup-linux-x64
app="$HOME/.local/share/GTA6-Mod-Manager"
launcher="$HOME/.local/share/applications/GTA6-Mod-Manager.desktop"
"$setup" --setup --silent
test -x "$app/GTA6-Mod-Manager"
test -s "$app/icon.png"
grep -Fx "Icon=$app/icon.png" "$launcher"
"$HOME/.local/bin/gta6-mod-manager" &
welcome=$(timeout 60 xdotool search --sync --onlyvisible --name '^Welcome to GTA 6 Mod Manager$' | head -1)
xdotool windowfocus --sync "$welcome" key Escape
timeout 15 bash -c 'while xdotool search --onlyvisible --name "^Welcome to GTA 6 Mod Manager$" >/dev/null; do sleep .1; done'
main=$(xdotool search --onlyvisible --name '^GTA 6 Mod Manager$' | head -1)
xdotool windowfocus --sync "$main" key ctrl+n
timeout 30 xdotool search --sync --onlyvisible --name '^Add a Mod$'
"$setup" --uninstall --silent
test ! -e "$app/GTA6-Mod-Manager"
test ! -e "$launcher"
test ! -L "$HOME/.local/bin/gta6-mod-manager"
SMOKE
