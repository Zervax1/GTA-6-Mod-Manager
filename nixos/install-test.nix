# On x86_64 Linux: ./build.sh linux && nix-build nixos/install-test.nix
{ pkgs ? import <nixpkgs> { } }:
let
  installer = ../dist/GTA6-Mod-Manager-Setup-linux-x64;
  smoke = pkgs.writeShellScript "mod-manager-smoke" ''
    set -eu
    ${installer} --setup --silent
    app="$HOME/.local/share/GTA6-Mod-Manager"
    test -s "$app/icon.png"
    grep -Fx "Icon=$app/icon.png" "$HOME/.local/share/applications/GTA6-Mod-Manager.desktop"
    "$app/GTA6-Mod-Manager" &
    timeout 60 xdotool search --sync --onlyvisible --name '^Welcome to GTA 6 Mod Manager$'
    ${installer} --uninstall --silent
    test ! -e "$app/GTA6-Mod-Manager"
  '';
in
pkgs.testers.runNixOSTest {
  name = "gta6-mod-manager-install";
  nodes.machine = {
    imports = [ ./runtime.nix ];
    users.users.player.isNormalUser = true;
    environment.systemPackages = [ pkgs.dbus pkgs.xdotool pkgs.xvfb-run ];
    fonts.packages = [ pkgs.dejavu_fonts ];
  };
  testScript = ''
    machine.start()
    machine.wait_for_unit("multi-user.target")
    machine.succeed("su - player -c 'dbus-run-session -- xvfb-run -a ${smoke}'")
  '';
}
