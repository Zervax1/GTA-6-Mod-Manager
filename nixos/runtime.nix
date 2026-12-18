{ pkgs, ... }:
{
  programs.nix-ld = {
    enable = true;
    libraries = with pkgs; [
      fontconfig freetype libGL libice libsm
      libx11 libxcb libxcursor libxext libxi libxrandr libxrender
      openssl zlib stdenv.cc.cc.lib
    ];
  };
}
