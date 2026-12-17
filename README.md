# GTA 6 Mod Manager

A cross-platform **GUI mod manager** for GTA 6 PC mods, focused on:

- `.asi` plugins
- `.dll` native mods
- script files (`.lua`, `.cs`, `.js`, `.ts`, `.xml`, `.ini`)

Built with **C# / .NET + Avalonia** so it can run on Windows and Linux with one codebase.

> Note: GTA 6 PC mod formats/loaders are not finalized. This manager provides a practical, safe foundation: a managed mod library with enable/disable behavior that copies files into (or out of) the configured game directory.

## Features

- Modern dark Avalonia UI
- Add mod files via file picker
- Browse/select the GTA 6 game directory (or Proton prefix game folder on Linux)
- Enable/disable individual mods or all mods at once
- Enable = copy managed mod into the game directory
- Disable = remove the manager-installed copy from the game directory
- Tracks installed files in `<game>/_gta6_mod_manager/managed-files.txt` to avoid deleting unrelated files
- Persists state in `Gta6ModManager/config.json` in the user app-data folder

## Project structure

- `src/Gta6ModManager.Core` - core logic (config, mod registry, enable/disable/install tracking)
- `src/Gta6ModManager.App` - Avalonia GUI application (MVVM via CommunityToolkit.Mvvm)

## Build & run

```bash
dotnet build Gta6ModManager.slnx
dotnet run --project src/Gta6ModManager.App
```

To publish a self-contained build for Linux/Windows:

```bash
dotnet publish src/Gta6ModManager.App -c Release -r linux-x64 --self-contained true
dotnet publish src/Gta6ModManager.App -c Release -r win-x64 --self-contained true
```

## Linux / Proton note

`.asi` and `.dll` mods are Windows-native binaries. On Linux they are typically loaded by running GTA under **Wine/Proton**, not as native Linux plugins. Use the GUI's **Browse Folder** button to point the manager at the correct game folder inside the Proton prefix.

## Current limitations / next steps

- No archive extraction yet (`.zip/.rar/.7z`)
- No profile or load-order system yet
- No dependency/conflict detection
- No automatic Steam/Proton game detection yet
- Mod type detection is extension-based
