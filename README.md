# GTA 6 Mod Manager

A desktop mod manager for GTA 6 PC runners, for Windows and Linux. It installs mods from code-hosting
sites and the PortWatch catalogue, keeps track of every file it puts in your runner folder, checks for
updates, and removes mods cleanly.

Built with C#, .NET and Avalonia: one codebase, one self-contained executable per platform.

> GTA 6 PC modding is young and its formats are still settling. The manager stays conservative: it
> only touches the runner's `mods/`, `plugins/` and `scripts/` folders and its own storage.

## What it does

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
  reverse), you're told why it can't be installed automatically.
- **Browse Mods**: the [PortWatch](https://portwatch-vi.xyz/mods/) catalogue with search, categories and
  sorting. Launchers are listed but can't be installed from here.
- **Updates**: check one mod or all of them, and get an hourly background check. GitHub's limit of 60
  anonymous requests an hour is tracked, with a warning before you reach it.
- **VISE**: install or uninstall the VISE plugin loader from a profile, quietly in the background.
- **Runs in the tray**, one copy at a time. Built-in themes, plus a custom theme from any colours
  (picker or hex codes), starting from any built-in theme.
- **Small cache**: downloads are reused rather than copied, temporary folders are deleted after each
  install, and old or excess cached files are dropped automatically.
- **Logs** for debugging, opened from Settings.
- **Updates itself** from this repository's releases, by hand or automatically.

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
./build.sh              # the installer for the OS you're on
./build.sh linux        # dist/GTA6-Mod-Manager-Setup-linux-x64
./build.sh windows      # dist/GTA6-Mod-Manager-Setup-win-x64.exe
./build.sh linux-musl   # for Alpine and other musl distros
./build.sh all
```

On Windows, `.\build.ps1` takes the same targets. Either OS can build either installer. Each one is a
single self-contained file (about 50 MB) that needs no .NET installed. The Linux build runs on any x64
glibc distribution.

The installer is the app itself: run it, choose where it goes, and it copies itself into place.
Installing doesn't need admin rights.

- **Windows**: `%LOCALAPPDATA%\Programs\GTA6-Mod-Manager`, a Start menu shortcut, an optional desktop
  shortcut, and an entry in Settings → Apps.
- **Linux**: `~/.local/share/GTA6-Mod-Manager`, an app-launcher entry, an optional desktop shortcut
  and a `gta6-mod-manager` command in `~/.local/bin`.

To uninstall, use Settings → Installation → Uninstall, or Settings → Apps on Windows. Uninstall can
also delete the app's data, and optionally the mods it installed. For scripts:
`--setup --silent [--desktop-shortcut] [--launch]` and `--uninstall --silent [--delete-data]`.

### Publishing an update

The app updates itself from the latest stable release of
[Zervax1/GTA-6-Mod-Manager](https://github.com/Zervax1/GTA-6-Mod-Manager). To publish a version:

1. Bump `<Version>` in `src/GTA6-Mod-Manager.App/GTA6-Mod-Manager.App.csproj`.
2. Run `./build.sh all`.
3. Create a GitHub release tagged with the version (e.g. `v0.2.0`), and attach the files from `dist/`
   without renaming them.

GitHub publishes a SHA-256 checksum for every attached file, and the app refuses an update whose
checksum doesn't match. The repository only holds source code; installers belong in releases, not in
commits.

## Using it

1. **First start**: pick the runner folder, name the profile, and say how the runner is run. Speech
   bubbles beside each field explain what's needed. VISE can be installed now or later.
2. **Add Mod**: paste a repository link, or choose files, folders or archives.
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
| Downloaded release files | up to 100 MB, none older than 14 days (least recently used go first) |
| Mod pictures | up to 30 MB, none older than 30 days |
| API answers and READMEs | refreshed after an hour |
| Temporary downloads and extraction | deleted after the install dialog closes; leftovers after 12 hours |

Nothing used in the last hour is trimmed. Clear cache in Settings empties all of it.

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

Each mod's files are stored once in the manager's folder and copied into the runner when enabled.
Disabling or removing a mod deletes exactly those copies, plus any folders left empty.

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
- With a Proton runner, the profile decides whether Windows (`.asi`, `.dll`) or Linux (`.so`) files
  are recommended.

## Project layout

- `src/GTA6-Mod-Manager.Core`: no UI. Config and profiles, the mod store and install logic, release
  clients for each host, the PortWatch catalogue, archives and path checks.
- `src/GTA6-Mod-Manager.App`: the Avalonia app (MVVM with CommunityToolkit.Mvvm): windows, view
  models, the installer, the updater, tray and theming.
- `build.sh` / `build.ps1`: publish the self-contained installers to `dist/`.

## Credits

- [Avalonia](https://avaloniaui.net/), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)
  and [SharpCompress](https://github.com/adamhathcock/sharpcompress) (7z and RAR).
- [JetBrains Mono Nerd Font](https://www.nerdfonts.com/), bundled under the SIL Open Font License
  (`src/GTA6-Mod-Manager.App/Assets/Fonts/OFL.txt`).
- Mod listings from [PortWatch](https://portwatch-vi.xyz/mods/). [VISE](https://github.com/letilav0/VISE)
  by its authors.
