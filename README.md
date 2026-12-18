<div align="center">

<img src="src/GTA6-Mod-Manager.App/Assets/icon.png" alt="GTA 6 Mod Manager icon" width="112" />

# GTA 6 Mod Manager

**Install, update and switch GTA 6 PC mods from one place, on Windows and Linux.**

[![Latest release](https://img.shields.io/github/v/release/Zervax1/GTA-6-Mod-Manager?label=release)](https://github.com/Zervax1/GTA-6-Mod-Manager/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/Zervax1/GTA-6-Mod-Manager/ci.yml?branch=main&label=build)](https://github.com/Zervax1/GTA-6-Mod-Manager/actions/workflows/ci.yml)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)
![Platforms](https://img.shields.io/badge/platforms-Windows%20%7C%20Linux-informational)
![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)

[Download](https://github.com/Zervax1/GTA-6-Mod-Manager/releases/latest) ·
[Report a bug](https://github.com/Zervax1/GTA-6-Mod-Manager/issues/new/choose) ·
[Changelog](CHANGELOG.md)

</div>

<p align="center">
  <img src="docs/screenshots/library.png" alt="The mod library" width="32%" />
  <img src="docs/screenshots/browse.png" alt="Browse Mods" width="32%" />
  <img src="docs/screenshots/install.png" alt="Choosing files to install" width="32%" />
</p>

> [!IMPORTANT]
> GTA 6 Mod Manager is an unofficial, fan-made tool. It is not affiliated with, endorsed by or
> sponsored by Rockstar Games or Take-Two Interactive. Grand Theft Auto and GTA are trademarks of
> Take-Two Interactive Software, Inc. No game files are included or distributed.

A desktop mod manager for GTA 6 PC runners, for Windows and Linux. It installs mods from code-hosting
sites and the PortWatch catalogue, keeps track of every file it puts in your runner folder, checks for
updates, and removes mods cleanly.

Built with C#, .NET and Avalonia: one codebase, one self-contained executable per platform.

> GTA 6 PC modding is young and its formats are still settling. The manager stays conservative: it
> only touches the runner's `mods/`, `plugins/` and `scripts/` folders and its own storage.

## What it does

- **Launcher-style layout**: a banner for the active profile with the other profiles as chips to switch
  to, the Add Mod (+) button and the profile's options on the right, and tabs for My Mods, Browse and Settings.
- **Backups**: Settings, Backup, Export saves profiles, settings and every mod's files in one `.zip`.
  Import restores them as new profiles, offline, without touching what you already have.
- **Profiles**: one per runner folder, each with its own platform (Windows, Linux with Proton, Linux
  native) and mod list. A guided setup on first start walks through creating one.
- **A library per folder**: tabs for `mods/`, and for VISE's `plugins/` and `scripts/` once VISE is
  installed. Files already in those folders are picked up automatically. Type anywhere to search.
- **Install from a repository**: paste a link from GitHub, GitLab, Codeberg or git.gtahub.st. The
  manager fetches the latest stable release, or any older version or pre-release you pick.
- **Install from files**: single files, folders, or `.zip`, `.7z`, `.rar`, `.tar` and `.tar.gz`
  archives.
- **Choose what gets installed**: a file tree of the download. Tick files, rename any file or folder,
  and search by typing. Ticked files keep their folders. If the repository's README has an install
  section (Install, Setup, Getting started, Usage), it's shown above the files.
- **Bundled installers**: if a mod ships an `install`/`setup` script for your system, you can run it
  instead. If it only has one for the other system (an `install.cmd` but no `install.sh`, or the
  reverse), you're told why it can't be installed automatically. When you update a mod that ships an
  `update` script for your system (`update.sh`, `update.cmd`), that's offered instead of the installer.
- **Browse Mods**: the [PortWatch](https://portwatch-vi.xyz/mods/) catalogue with search, categories and
  sorting. Launchers are listed but can't be installed from here.
- **Updates**: check one mod or all of them, and get an hourly background check. GitHub's limit of 60
  anonymous requests an hour is tracked, with a warning before you reach it.
- **Pin a version**: the pin icon beside a mod's version keeps it as is. Pinned mods are skipped by
  update checks and never shown as outdated.
- **Edit configuration files**: open a mod's row and press Edit beside an `.ini`, `.cfg`, `.conf`,
  `.json`, `.xml`, `.toml` or `.yaml` file. Reset to original puts back the file the mod shipped with.
- **Command line**: `gta6-mod-manager list | enable | disable | pin | unpin | check`, optionally with
  `--profile <name>`. Run `gta6-mod-manager help`. Installing updates stays in the app.
- **VISE**: install or uninstall the VISE plugin loader from a profile, quietly in the background.
- **Runs in the tray**, one copy at a time. Built-in themes, plus a custom theme from any colours
  (picker or hex codes), starting from any built-in theme.
- **Small cache**: downloads are reused rather than copied, temporary folders are deleted after each
  install, and cached files you haven't used for a set time (14 days by default) are deleted
  automatically.
- **Logs** for debugging, opened from Settings.
- **Updates itself** from this repository's releases, by hand or automatically.

## How to install

Get the latest installer from this repository's GitHub Releases page. The installers are self-contained
and do not require the .NET runtime.

- **Windows**: run `GTA6-Mod-Manager-Setup-win-x64.exe` and follow the setup prompts.
- **Linux (x64, glibc)**: make `GTA6-Mod-Manager-Setup-linux-x64` executable with `chmod +x`, then run
  it from a terminal. It installs for your user account and adds an app-launcher entry; no admin rights
  are needed.
- **NixOS (x86_64)** uses the same Linux installer. Copy [runtime.nix](nixos/runtime.nix) beside
  your `configuration.nix` and add `./runtime.nix` to its `imports` list. Run
  `sudo nixos-rebuild switch`, then sign out and back into an X11 or XWayland-enabled desktop
  before running the installer as your normal user. The module provides the ELF loader and
  libraries for both setup and subsequent launches. See the [NixOS nix-ld guide](https://wiki.nixos.org/wiki/Nix-ld).

## Sharing profiles and rolling back updates

Use **Mod list → Export profile mod list** to share the active profile's platform, mod names,
repository links, versions, and enabled states. Import into a matching profile to review linked
downloads and supply local-only files. Use a backup when you also want to transfer the files.

For manager-installed files, the destination review identifies conflicting owners. **Keep existing**
skips those files. After updating, open the mod's options to roll back or confirm a successful
game launch. The saved version remains available across restarts and further updates until you
confirm or roll back. External installer scripts manage their own files.

## Supported code hosts

| Host | Links accepted |
| --- | --- |
| GitHub | `https://github.com/owner/repo`, release tag links, or just `owner/repo` |
| GitLab | `https://gitlab.com/group/project` (subgroups too) and `/-/releases/<tag>` links |
| Codeberg | `https://codeberg.org/owner/repo` and release tag links |
| git.gtahub.st | `https://git.gtahub.st/owner/repo` and release tag links |

Codeberg and git.gtahub.st run Forgejo and share one API client. Only release files attached to a
release are offered: GitLab's automatic source-code archives aren't, because they contain the
source, not a built mod. Only GitHub counts against the hourly request limit.

## Building

You need the [.NET SDK](https://dotnet.microsoft.com/download) (the version the projects target,
currently .NET 11).

```bash
dotnet build GTA6-Mod-Manager.slnx                 # build
dotnet run --project src/GTA6-Mod-Manager.App      # run from source
```

### Installers

```bash
./build.sh              # every platform: Windows, Linux and Linux musl
./build.sh linux        # only dist/GTA6-Mod-Manager-Setup-linux-x64
./build.sh windows      # only dist/GTA6-Mod-Manager-Setup-win-x64.exe
./build.sh linux-musl   # for Alpine and other musl distros
```

Any OS builds every platform. The file names carry no version, because the self-updater and the release
workflow look for them. The version is inside the executable (its file properties on Windows).

On Windows, `.\build.ps1` takes the same targets (`.\build.ps1 -Targets linux,windows`) and builds every
platform by default. Each installer is a
single self-contained file (about 25 MB) that needs no .NET installed. The Linux build runs on any x64
glibc distribution with the required desktop libraries and ELF loader (see the NixOS steps above).

The installer is the app itself: run it, choose where it goes, and it copies itself into place.
Installing doesn't need admin rights.

You can pick the install folder (by default the one below); updates keep it, and picking another
folder later moves the installation.

- **Windows**: `%LOCALAPPDATA%\Programs\GTA6-Mod-Manager`, a Start menu shortcut, an optional desktop
  shortcut, and an entry in Settings → Apps.
- **Linux**: `~/.local/share/GTA6-Mod-Manager`, an app-launcher entry, an optional desktop shortcut
  and a `gta6-mod-manager` command in `~/.local/bin`.

To uninstall, use Settings → Installation → Uninstall, or Settings → Apps on Windows. You choose what
else goes with the app, each on its own: settings and profiles, stored mod copies, the cache, and the
mods it put in your runner folders. Nothing is deleted unless ticked. For scripts (`--delete-data`
deletes everything except the mods in your runner folders):
`--setup --silent [--install-dir <folder>] [--desktop-shortcut] [--launch]` and `--uninstall --silent [--delete-data]`.

### Publishing an update

The app updates itself from the latest stable release of
[Zervax1/GTA-6-Mod-Manager](https://github.com/Zervax1/GTA-6-Mod-Manager). Releases are built by
GitHub Actions:

1. Bump `<Version>` in `src/GTA6-Mod-Manager.App/GTA6-Mod-Manager.App.csproj`.
2. Move the **Unreleased** notes in `CHANGELOG.md` under a heading for the new version.
3. Commit, then tag and push: `git tag v0.3.3 && git push origin main v0.3.3`.

The Release workflow checks that the tag matches `<Version>`, builds both installers, and publishes a
release with the changelog section as its notes plus a `SHA256SUMS.txt`. A tag with a suffix
(`v0.3.3-beta.1`) becomes a pre-release, which the app doesn't offer as an update.

To publish by hand instead, run `./build.sh all` and attach the files from `dist/` to a release
without renaming them.

GitHub publishes a SHA-256 checksum for every attached file, and the app refuses an update whose
checksum doesn't match. The repository only holds source code; installers belong in releases, not in
commits.

## Using it

1. **First start**: pick the runner folder, name the profile, and say how the runner is run. Speech
   bubbles beside each field explain what's needed. VISE can be installed now or later.
2. **Add Mod** (the + button): paste a repository link, or choose files, folders or archives.
3. **Choose files**: tick what to install, choose `mods/`, `plugins/` or `scripts/`, and rename
   anything (the Rename button, F2, or double-click the name). Recommended files for the chosen
   folder are ticked for you.
4. **Manage**: enable, disable, update, switch versions or remove each mod from its row. Open a row
   to see every file it installed and where.

Settings has the app update controls, what closing the window does (tray or quit), themes and the
custom theme editor, the cache (size, Clear cache), logs (Open logs) and installation.

### Cache limits

| What | Kept |
| --- | --- |
| Downloaded release files | kept after extraction (Settings, Storage, "Keep downloaded mods in storage"; on by default) and reused for the same release; deleted right after extraction when that is off |
| Catalogue images | memory only; not saved to disk |
| API answers and READMEs | refreshed after an hour |
| Temporary downloads and extraction | deleted after the install dialog closes; leftovers after 12 hours |
| Anything in the cache not used for a while | deleted automatically after 14 days by default (Settings, Storage: Never, 1, 7, 14 or 30 days); checked at startup and hourly |

Clear cache in Settings empties all of it at once.

### Logs

The manager writes a log per day to `logs/app-YYYY-MM-DD.log` in its folder (see below). Logs older
than 14 days are deleted, and a log over 5 MB rolls over. For more detail (cache hits, every file
removed), start it with `--debug` or set `GTA6MM_DEBUG=1`. Attach the log when reporting a problem.

## Where things are kept

| | Linux | Windows |
| --- | --- | --- |
| Settings, profiles, stored mods, logs, cache | `~/.config/GTA6-Mod-Manager` | `%APPDATA%\GTA6-Mod-Manager` |
| Temporary downloads and extraction | inside the folder above, `tmp/` | `%TEMP%\GTA6-Mod-Manager` |
| Files the manager placed in a runner | listed in `<runner>/_GTA6-Mod-Manager/managed-files.txt` | same |
| Disabled mods' files | `<runner>/.disabled/mods`, `plugins`, `scripts` | same |

Each mod's files are stored once in the manager's folder and copied into the runner when enabled.
Disabling a mod moves its files from the runner's folders into `<runner>/.disabled/`, beside `mods/`
rather than inside it so nothing there gets loaded. Enabling moves them back as they were, keeping any
config you edited. Removing or updating a mod deletes its files from both places, plus any folders
left empty.

## Security

- **Downloads**: HTTPS only, from the supported hosts. GitHub files must match GitHub's size and
  SHA-256 checksum, when downloaded and when reused from the cache.
- **App updates**: only an asset named exactly `GTA6-Mod-Manager-Setup-<platform>` from this
  repository's releases, with a matching checksum, is ever run.
- **Archives and file names**: every path from an archive, a rename, `config.json` or the runner's
  index is checked, so nothing is written or deleted outside its folder. Archives that would unpack to
  more than 8 GB are refused, and password-protected 7z and RAR archives are reported as such.
- **Links**: catalogue links only open if they're web addresses.
- **Linux**: app data and temp files are private to your account (not in the shared `/tmp`), and only
  your account can talk to the running app.
- **Not covered**: mod installers and the VISE install script are other people's programs. They only
  run when you agree, but they run with your permissions. The builds aren't code-signed, so Windows
  SmartScreen warns the first time.

## Linux notes

- Works on X11, and on Wayland through XWayland (Plasma, GNOME and others run it by default).
- The tray icon uses StatusNotifierItem: native on KDE Plasma, and on GNOME with the AppIndicator
  extension. Without a tray, starting the app again brings its window back.
- Proton runners use Windows mod files (`.asi`, `.dll`); only Linux (native) runners use Linux (`.so`)
  files.

## Project layout

- `src/GTA6-Mod-Manager.Core`: no UI. Config and profiles, the mod store and install logic, release
  clients for each host, the PortWatch catalogue, archives and path checks.
- `src/GTA6-Mod-Manager.App`: the Avalonia app (MVVM with CommunityToolkit.Mvvm): windows, view
  models, the installer, the updater, tray and theming.
- `build.sh` / `build.ps1`: publish the self-contained installers to `dist/`.

## Contributing

Bug reports, ideas and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). Please
report security problems privately, as described in [SECURITY.md](SECURITY.md).

## Licence

GTA 6 Mod Manager is free software, released under the [GNU General Public License v3.0 or
later](LICENSE). You can use, study, share and change it; versions you distribute must be released
under the same licence, with their source code.

## Credits

- [Avalonia](https://avaloniaui.net/), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)
  and [SharpCompress](https://github.com/adamhathcock/sharpcompress) (7z and RAR).
- The [Inter](https://rsms.me/inter/) typeface, via the Avalonia.Fonts.Inter package (SIL Open Font
  License).
- Their licences and copyright notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Mod listings from [PortWatch](https://portwatch-vi.xyz/mods/). [VISE](https://github.com/letilav0/VISE)
  by its authors.
