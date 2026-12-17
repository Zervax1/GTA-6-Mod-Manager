# GTA 6 Mod Manager

A cross-platform **GUI mod manager** for GTA 6 PC mods, focused on:

- `.asi` plugins and `.dll` native mods (Windows / Proton profiles)
- `.so` native libraries (Linux-native profiles)
- script files (`.lua`, `.cs`, `.js`, `.ts`, `.xml`, `.ini`)

Built with **C# / .NET + Avalonia** so it can run on Windows and Linux with one codebase.

> Note: GTA 6 PC mod formats/loaders are not finalized. This manager provides a practical, safe foundation for tracking, downloading, extracting, and installing mods.

## Features

### Library
- Each mod is a row with a coloured initials badge. Click a row to open it and see every file installed with it, where it went, and its size.
- **Tabs**: **Mods** (the runner's `mods/` folder), plus **Plugins** (`plugins/`, `.asi` on Windows / `.so` on Linux) and **Scripts** (`scripts/`, `.luau`) when VISE is installed or something has been installed there.
- The runner's `mods/`, `plugins/` and `scripts/` folders are scanned on startup, on **Refresh**, and when VISE is installed. Untracked files are adopted. `.ini` files and VISE's own components (`vise-*`, `libvise*`) are never adopted as mods on their own.
- **Enable All / Disable All / Check All Updates** sit above the list. Enable/Disable All act on the current tab.

### Adding mods
- **Add Mod** has two tabs, **GitHub Release** and **Manual Installation**.
- The display name fills in from the repository name as you type or paste the URL.
- Pasting the [VISE](https://github.com/letilav0/VISE) repository runs the VISE installer instead of installing it as a mod.
- **Manual Installation** takes files, folders, or `.zip`/`.tar` archives.
- Both paths open the **Install files** dialog:
  - It's a file-explorer tree of everything in the download. The wrapping root folder is hidden.
  - **Select all / Deselect all**, plus Ctrl/Shift multi-select: tick one selected row (or press Space) to tick them all.
  - A name for the mod and where to install it (`mods/`, `plugins/`, `scripts/`). Plugins and scripts need VISE to load; the dialog says so if it's missing.
  - "Recommended" marks the right file type for that folder (`.dll` for mods on Windows).
  - For GitHub mods, a link in the bottom-left corner opens the repository's README.
- **Bundled installers**: if the download or archive contains an installer for your OS (`install`/`setup` named `.bat`, `.cmd`, `.ps1`, `.exe` or `.msi` on Windows; `.sh` on Linux), you're asked whether to run it. It opens in a visible terminal so you can answer its questions. The mod is listed as **Installed** (no Enable/Disable). Files that appear in `mods/`, `plugins/` or `scripts/` while it runs are recorded as the mod's, and removing the mod deletes them. Say no to choose the files yourself instead.
- **Every ticked file is installed together as one mod.** Files are copied flat (without their folders). Only `.dll` files can be renamed.
- Duplicates are detected by file name and contents. Duplicate GitHub links are blocked; use the mod's **Update** button.

### Browse Mods
- **Browse Mods** switches the window to the catalogue at [portwatch-vi.xyz/mods](https://portwatch-vi.xyz/mods/), with banners, icons, gallery images, likes, versions and links to each mod's repository.
- Search, filter by category, and sort by most liked (default), newest, or name.
- GitHub-hosted mods can be installed straight from the details pane. Mods already in the profile are marked **Installed**.

### Profiles
- **First start** opens the profile setup in guided mode. A speech bubble beside each field says what to do (runner folder, name, system, Proton file type, optional VISE). The current step is highlighted and finished steps are marked done. **Skip for now** goes straight to the app.
- Each **profile** is one runner folder with its own platform and mod list. The name fills in from the folder name (editable).
- The **cog button** next to a profile (in the profile menu, or beside the profile picker) changes its runner folder, name and platform, and installs or **uninstalls VISE**. The **×** deletes the profile.
- Platforms: Windows, Linux (Proton), Linux (native). Proton profiles choose Windows (`.asi`/`.dll`) or Linux (`.so`) files, or **Not sure** for a short explanation and a choice.

### VISE runner
- Install or uninstall VISE from a profile's cog button. The manager downloads the latest VISE bundle for the platform (cached for later uninstalls) and runs its own `Install-VISE` script with `--install` / `--uninstall`.
- The script runs **hidden in the background** (no terminal window). Its output is saved to `logs/vise-*.log` in the app data folder. If it fails, a dialog shows the last lines and can open the log. The Plugins/Scripts tabs then refresh.
- VISE counts as installed when `vise_core.dll` or `libvise_core.so` is in the runner directory.

### Updates and GitHub limits
- Check one mod with **Check**, or everything with **Check All Updates**. Mods from the same repository share one API call. Check All always asks first, showing how many calls it will use, and warns if that passes 45 (or 60).
- **Hourly background check** while the app runs (window open or in the tray), only if it keeps the hour's calls under 45. The tray tooltip shows how many updates were found.
- **Versions** on a GitHub-linked mod lists its releases (newest first; pre-releases behind a checkbox) to install any version, older or newer. The mod then shows whether a newer stable release exists.
- Unauthenticated GitHub API use is limited to 60 calls per hour. The app counts its calls (across restarts) and **warns at 45 in the last hour**.
- GitHub answers are cached for 10 minutes, so repeat checks in that window cost nothing (Check All only counts repos that need a real call). Downloaded release files are cached, so reinstalling or switching back to a version doesn't download again.

### Storage (Settings)
- **Cache**: shows its size. **Clear cache** removes GitHub answers and release files, the PortWatch catalogue (cached 30 minutes, also used offline) and its images, VISE bundles and temporary extraction folders.
- **Delete all data** removes every profile, the settings, stored mod copies, logs and the cache, then closes the app. You choose whether the mods it installed are also removed from your runner folders.

### Background and tray
- The app shows a **system tray icon** on Windows and Linux (Open, Browse Mods, Settings, Quit).
- **Settings → When the window is closed**: keep running in the tray (default) or quit completely.
- **Settings → Installation**: update the installed copy, or **Uninstall** it.
- Only one copy runs at a time. Starting the app again brings the existing window back, which also works on desktops without a tray.

### Themes
- **Settings** shows a preview of each theme. **GTA VI** (hot pink) is the default. Dark: Midnight, Neon, Sunset, Obsidian. Light: Ice, Porcelain, Citrus, Rose, Sand.

## Project structure

- `src/Gta6ModManager.Core` - config, profiles, mod registry, duplicate detection, GitHub and catalogue services, install logic
- `src/Gta6ModManager.App` - Avalonia GUI (MVVM via CommunityToolkit.Mvvm)

## Build & run

```bash
dotnet build Gta6ModManager.slnx
dotnet run --project src/Gta6ModManager.App
```

### Installers

```bash
./build.sh              # the installer for this OS: dist/GTA6ModManager-Setup-linux-x64
./build.sh windows      # or: linux, linux-musl (Alpine), all
```

On Windows: `.\build.ps1` builds `dist\GTA6ModManager-Setup-win-x64.exe` (same targets as above). Either OS can build either installer.

The build output is just the installers. Each one contains the whole app: a copy whose name contains "Setup" (or that is started with `--setup`) opens the install window instead of the app, and installing copies the app into place. It installs for the current user, without admin rights:

- **Windows**: `%LOCALAPPDATA%\Programs\GTA 6 Mod Manager`, a Start menu shortcut, an optional desktop shortcut, and an entry in Settings → Apps whose Uninstall runs `Gta6ModManager.exe --uninstall`.
- **Linux**: `~/.local/share/gta6-mod-manager`, an app-launcher entry (`~/.local/share/applications`), an optional desktop shortcut and a `gta6-mod-manager` command in `~/.local/bin`.

Everything created is listed in `install.json` in the install folder, and uninstalling (Settings → Installation, or `--uninstall`) removes exactly that. It can also delete the app data. Updating or reinstalling keeps your profiles and mods. A running copy in the tray is asked to quit first. Scripted use: `--setup --silent [--desktop-shortcut]` and `--uninstall --silent [--delete-data]`.

Each build is a single self-contained file (~50 MB) that needs no .NET installed. The Linux build uses invariant globalization, so it doesn't depend on the distro's `libicu`. It runs on any x64 glibc distro (Ubuntu, Debian, Fedora, Arch, openSUSE, SteamOS…); use `linux-musl` for Alpine. On Linux it needs a desktop session (X11 or XWayland) with fontconfig, which every desktop install has.

## Linux / Proton note

`.asi` and `.dll` mods are Windows-native binaries. On Linux they are typically loaded by running GTA under **Wine/Proton**, not as native Linux plugins. Create a **Linux (Proton)** profile for that setup, or **Linux (native)** if your runner loads `.so` libraries, and point it at the correct runner folder.

## Current limitations / next steps

- `.7z` and `.rar` archives are not auto-extracted (`.zip`, `.tar`, `.tar.gz` are)
- Renaming in the install dialog is limited to `.dll` files
- Only GitHub-hosted catalogue mods can be installed from Browse Mods (GitLab/Codeberg ones link out)
- On Linux the tray icon needs a desktop with StatusNotifier support (KDE, most others; GNOME needs an extension)
- No profile load-order/dependency system yet
- Mod type detection is extension-based
- Files inside archive subfolders are installed flat; folder structure is not preserved
