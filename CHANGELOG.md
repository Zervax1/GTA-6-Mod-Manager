# Changelog

All notable changes to GTA 6 Mod Manager are listed here. Versions follow
[Semantic Versioning](https://semver.org/), and each release on GitHub is tagged `vX.Y.Z`.

## [Unreleased]

## [0.4.2] - 2026-12-18

### Changed
- Your settings (theme, custom theme colours, effects, tray and cache options) are now kept in
  `settings.json` in the local data folder (`~/.local/share/GTA6MM` on Linux,
  `%LOCALAPPDATA%\GTA6MM` on Windows), so installing a new version keeps them. They're moved over
  from the old settings on the first start.
- A runner's operating system is no longer a choice in the runner form: it follows the computer.
  Runners play through Proton on Linux and directly on Windows, and runners saved with the other
  platform are switched when the app starts.
- Deleting a runner with its files now moves the runner's folder to the Trash (the Recycle Bin on
  Windows) instead of deleting it permanently, so it can be restored from the file manager. If the
  folder can't be moved to the trash, nothing is deleted and the runner is kept.

### Fixed
- VODKA starts from its executable on Windows. Play now asks VODKA's launcher for the game folder
  and settings it would use, instead of starting vodka.exe with none.
- Saving a runner no longer asks for Proton settings while they're hidden.
- The runner side panel had two delete buttons; only the one in the panel's header is left.

## [0.4.1] - 2026-12-18

### Fixed
- The app no longer blocks logging out or shutting down while it's running. With "close to tray"
  on, the desktop's request to quit was treated like closing the window, so the app hid in the tray
  instead of exiting.

## [0.4.0] - 2026-12-18

Profiles are now runners: each runner is one game folder with its own platform, launch settings and
mod list, managed from a new Runners tab.

### Added
- Runners tab: one card per runner, a "+" card to add one, and a side panel with the runner's
  settings (rename, game folder, executable, VISE, platform, Proton). Runners you added can be
  deleted from there.
- Known runners (larp-more-better, VODKA) come from a bundled catalogue. A card offers to install
  a known runner that isn't installed yet, or to browse for an existing copy, and the executable is
  filled in from the game folder. Custom runners you add are kept in `custom-runners.json` in the
  app's data folder.
- Play starts the runner, Stop asks it to close, and every session is logged. A new Logs tab shows
  the manager's log and each session's log files (`larp.log`, and an optional Proton debug log).
- Linux runners use Proton: a Proton version per runner (detected automatically), the
  umu-launcher command and extra environment variables.
- VODKA on Linux: the native `vodka-launcher` is detected and started without Proton. Executable
  mode plays through VODKA's own `linux/run.sh` with the runner's paths and the launcher's saved
  settings.
- VODKA: Play explains when the Microsoft shader compiler is missing, and the side panel can install
  it with VODKA's setup script once you accept the Windows SDK license.
- Larp settings window for larp-more-better.
- The runner's version (from `version.json`, `BUILD.txt` or `CHANGELOG.md`) is shown beside its
  name on the Runners and My Mods tabs.
- A mod owns the folder it installs into: files it writes there later move with it on disable and
  enable, and remove or update keep its settings files for a reinstall while deleting its logs.
- Settings: the game installation folder, with a button that browses for it or opens it.
- Settings: animation options (background effects, cursor effects, parallax, particles, speed,
  density and glow) with presets and a preview.
- Theme previews, a command palette, and dropping a ZIP on the window to install it.
- Context menus on mods and runners, and a sortable library table (enabled, name, status, updated)
  that remembers its sort.
- Desktop notifications.

### Changed
- Custom window controls replace the system title bar, and the app icon in the top bar is larger.
- New palm tree app and tray icons, a purple-pink-orange GTA VI theme, and three-colour palettes
  for every theme.
- Tabs, the mods list and runner cards slide and fade between states.
- The My Mods runner buttons follow the order of the cards on the Runners tab.
- Runners that keep their files in `bin/` (larp-more-better) find their mods, plugins, scripts and
  VISE there, and every runner's folders are scanned for mods at startup.
- Mods can only be added once a runner with a game folder is selected.
- The first start opens the library straight away instead of a guided setup window.
- "Game exe" is now "Executable" in the Start with toggle.

### Removed
- UI sounds.
- Linux native runners. Linux runners use Proton.
- The shared mod list export.

### Fixed
- The app was laggy: hover effects now update once per screen frame, the animated background runs
  at a lower frame rate and pauses while the window is in the background, and effects no longer
  create new brushes every frame.
- A custom runner that duplicated a bundled one was listed twice.
- Creating a runner didn't add its card to the Runners tab.
- Windows: the silent installer failed while creating the Start menu shortcut, and the VISE
  installer failed to start.

## [0.3.6] - 2026-12-18

### Added
- A yellow question mark beside a mod's checkbox when it isn't linked to a repository. Click it to link one, or tick "This mod has no repository" in the mod's options to hide it.

### Changed
- Browse Mods no longer lists launchers from the PortWatch catalogue.

### Fixed
- Linux and macOS: zips made on Windows that store folders with `\` now extract into real folders. Before, each file came out with a name like `MyMod\config.ini`, which the install dialog wouldn't let you rename.

## [0.3.5] - 2026-12-17

### Added
- Pin a mod's version with the pin icon beside its version. Pinned mods are skipped by single, all and hourly update checks and never show as outdated.
- Edit a mod's configuration files (`.ini`, `.cfg`, `.conf`, `.json`, `.xml`, `.toml`, `.yaml`) from its opened row. The original stays stored, so Reset to original is available, and updates carry your edits forward.
- Command line: `profiles`, `list`, `enable`, `disable`, `pin`, `unpin` and `check`, with `--profile`. Run `gta6-mod-manager help`.
- A clear message when antivirus blocks or removes a mod's `.dll`, `.asi` or `.exe`, pointing to Protection history.
- Settings, Storage: a folder button and a trash button for the cache, the app data and the logs. The app data trash asks first, deletes everything the manager stores, then closes the app.
- Settings, Storage: "Keep downloaded mods in storage" (on by default). Downloaded release files stay in the cache after extraction and are reused when the same release is installed again. Turn it off to delete them as soon as they are extracted.
- Settings, Storage: "Clear the cache automatically" (Never, 1, 7, 14 or 30 days; 14 by default). Cache files and stored downloads that haven't been used for that long are deleted at startup and hourly. Reusing a stored download or VISE bundle counts as using it.
- Build scripts (`build.sh`, `build.ps1`) now build every platform from any OS, including Linux musl.

### Changed
- The main window has no title bar of its own: the top bar is the drag area and the system's close, minimise and maximise buttons sit on it.
- The profile's settings and delete buttons now sit beside the profile name and appear when the pointer is near them. The big buttons are ordered add, reload, folder.
- The mod list menu button and Check All Updates are the same height.

## [0.3.4] - 2026-12-17

### Fixed
- Fixed a Windows startup crash that could leave the main window blank when it gained focus
  before profiles finished loading.

## [0.3.3] - 2026-12-17

### Added
- THIRD-PARTY-NOTICES.md and a licenses folder with the licences and copyright notices of the
  open-source components the installers include. Release notes link to them.

### Fixed
- The main window and the installer open centred on the primary monitor. They used to open on
  whichever screen starts at the top-left corner of the desktop, which isn't always the primary.

## [0.3.1] - 2026-12-17

### Added
- A mod installed from a repository is checked for updates right away, so an older version (from a
  release link or Install version) shows its update without waiting for the next check.
- Mod rows: a refresh button before the cog checks that mod for updates (mods linked to a
  repository, shown on hover). Once an update is found, the update arrow takes its place.
- Updating a mod that ships an update script for your system (`update.sh`, `update.cmd` and so on)
  offers to run that instead of its installer. New installs still use the installer.

### Changed
- The installers are about half the size (Linux 51 to 22 MB, Windows 54 to 24 MB): release builds
  now leave out the parts of .NET the app doesn't use. Settings, backups and install records are
  read and written by code generated at build time, in the same format as before.
- Choose Files: the README heading no longer has a second arrow beside it.
- Settings measures the cache size again each time it's opened, so it shows what's there now.
- The Add Mod button is a plus icon.
- Profile banner: Add Mod and the profile's buttons sit on the right, level with the profile name,
  and the profile chips use the full width. When there are more than fit, they scroll sideways
  (a slim scrollbar, or the mouse wheel).
- The My Mods, Browse and Settings tabs sit on the right of the top bar.
- Browse: the mod counter above the catalogue is gone (it now only shows while loading, on errors,
  or when nothing matches), and Open PortWatch is a globe icon.
- Mods list: a checkbox at the left of the tabs enables or disables every mod in the tab (a dash
  when some are on), replacing the Enable All and Disable All buttons.
- Choose Files: Select all and Deselect all are one checkbox above the file tree (a dash when some
  files are ticked; while searching it covers the shown files).
- Choose Files: the "X of Y file(s) selected" counter is gone.
- Uninstall: "Also delete" is a heading above the box, and the Select all button is now a
  "Select:" checkbox at the top of the box, separated from the items by a line (a dash when some
  are ticked).
- Profile banner: "New profile" is a plus icon button, and the "Active profile" heading and the
  platform and file-type line under the name are gone.
- Profile setup: the runner folder's Browse button is a folder icon.
- Renaming a file (double-click or F2) selects its name but not its extension.
- Lists in the release asset and version dialogs use the app's card background instead of gray.

### Removed
- Unused code and resources: an old footer colour, an unused icon, catalogue reload command, profile
  labels and several unused helper methods. The tray icon's source drawing is no longer bundled.
- Profile setup: the Proton mod files section. Proton runners use Windows mod files; only Linux
  (native) runners use Linux files.

## [0.3.0] - 2026-12-17

A client overhaul: a cleaner mods list with checkboxes and a per-mod options dialog, a reworked
Browse tab, a simpler Settings page, a choosable install folder, and fixes to file selection and
release lookups.

### Added
- Browse: a profile picker at the top left, and a dropdown beside Install with "Install latest" and "Install version..." (pick any release of the mod).
- Choose Install Folders: double-click a file or folder name (or press F2) to rename it; renaming a
  folder changes where everything inside it installs.
- The installer can install to a folder of your choice (Browse, or type a path; Default goes back to
  the standard one). Updates keep that folder, and choosing another one moves the installation.
  Silent installs take `--install-dir <folder>`.
- Backups: export profiles, settings and every mod's files to one `.zip`, and restore them as new
  profiles (Settings, Installation, Backup).

### Changed
- Mod rows: the version sits next to the name, in place of the green dot and "Enabled" (the checkbox shows that).
- Browse: the "Open on GitHub" button is now a GitHub icon (an open-link icon for other hosts), and "Open website" reads "Open PortWatch".
- Settings: Clear cache, Open folder, Open logs and Check for updates are icon buttons (trash, folder, folder, refresh).
- Mod rows: a checkbox on the left enables or disables each mod (replacing the Enable/Disable button
  and the expand arrow; clicking the row still shows its files). Versions, Check for updates, the
  repository page and Link repository moved into a mod options dialog behind a cog button beside
  the trash can, along with the mod's initials badge, type, files and repository. Rows show just the
  name, status and version; the cog and trash appear while a row is hovered, and an up arrow beside
  them (always shown) installs an available update.
- The uninstall dialog has Select all, which turns into Deselect all once anything is ticked.
- `build.sh` and `build.ps1` build both installers (Linux and Windows) by default, on either OS.
- A faint palm tree silhouette in the bottom-right of the window background, in every theme's colours.
- Settings: app updates (with the current version), automatic updates and what closing the window
  does now live in the Installation card, and the theme picker sits at the top. The card shows the
  folder the app is installed in instead of "Installed here".
- The theme picker is an even 4 x 3 grid of larger previews that fills the card.
- Disabling a mod moves its files into `<runner>/.disabled/` instead of deleting them; enabling moves
  them back, keeping any edits.
- A launcher-style layout: a top bar with section tabs, and a banner for the active profile holding the
  profile switcher, the profile's options and a large Add Mod button. Panels and buttons are flatter
  and squarer, including the platform choices in the profile dialog.
- Choose Install Folders shows a folder tree, collapsed by default, and a folder's destination can be
  set for everything inside it at once.
- The active profile's runner folder and Refresh are now icon buttons beside its settings, and Check
  All Updates sits at the right of the Mods / Plugins / Scripts tabs.
- Uninstall lets you choose what to delete, each on its own: settings and profiles, stored mod
  copies, the cache, and the mods in your runner folders.
- The new app icon is used in the top bar and the README.
- New theme, Nightfall: deep navy with a bright blue accent. GTA VI stays the default.
- A new window background: a soft accent glow from the top-left, a sunset haze along the bottom and
  darker edges, in every theme's own colours.
- The desktop shortcut and command-line launcher options moved out of Settings; the installer still
  offers them, and reinstalling keeps the previous choice.

### Removed

- The unused JetBrains Mono font files (the app uses Inter), along with leftover styles and handlers
  from the old sidebar layout.

### Fixed

- Adding a mod from a release link (`.../releases/tag/v1.2`, `.../releases/download/v1.2/...` or
  GitLab's `.../-/releases/v1.2` and `.../-/tags/v1.2`) installs that release instead of the latest.
- The search boxes (My Mods, Browse and Choose Files) are always shown again, each with "Type to
  search" as its placeholder. Typing anywhere still goes into them.
- Versions no longer asks the repository again right after a mod was added, downloaded or checked:
  the latest release now comes from the same cached release list, so one request per repository
  (every 10 minutes at most) covers all of them.
- Choose Files only ticks files inside a `mods/`, `plugins/` or `scripts/` folder at the top of the
  download by default (including the mod's own `.dll`, `.asi` and `.ini` files, but never `.txt`,
  `.md` or install scripts such as `.cmd`, `.ps1` and `.sh`); everything else starts unticked.
  Folders with those names deeper inside a mod (like Menyoo's `menyooStuff/scripts/`) are no longer
  mistaken for the runner's folders, so their files keep their path instead of being moved. The Rename buttons are gone: double-click a name, or press F2, to rename it.
- The Cancel and Continue labels in Choose Install Folders are centered.
- Uninstalling on Windows only removes the app's own files from its folder, never the whole folder.
- Clicking the tray icon now brings the window to the front and focuses it on Linux, including on
  KDE Plasma, where it used to stay behind other windows.

## [0.2.0] - 2026-12-17

### Added

- Assign selected files and folders to Mods, Plugins or Scripts in the install dialog.
- Optionally flatten installed files instead of preserving their folder structure.

### Changed

- Browse Mods now sits beside Add Mod in the main window.
- App updates install and relaunch without an extra confirmation after clicking Update.
- The install dialog links only the word README to the mod repository.

### Fixed

- Search fields lose their typing caret when clicking elsewhere.
- Linux uninstall removes the app launcher from the user's applications directory.

## [0.1.5] - 2026-12-17

### Added

- Install mods from GitLab, Codeberg and git.gtahub.st releases, as well as GitHub.
- `.7z` and `.rar` archives are extracted automatically.
- Choose Files: rename any file or folder (Rename button, F2 or double-click), and search by typing.
- The install section of a mod's README is shown above the files when installing from a repository.
- A message when a mod only ships an installer for the other operating system.
- Daily log files, an Open logs button in Settings, and a `--debug` switch.

### Changed

- Installed files keep the folder structure they had in the archive.
- Switching the destination folder in Choose Files is instant; file sizes and folder item counts
  were removed from the tree.
- The cache stays small: downloads are reused instead of copied, temporary folders are deleted after
  each install, and cached files are trimmed by size and age.
- Launchers in the PortWatch catalogue can no longer be installed as mods.

### Fixed

- The theme editor's "Start from" picker now works.

## [0.1.0] - 2026-12-17

First release.

- Profiles, one per runner folder, with a guided first-run setup.
- Libraries for `mods/`, and for VISE's `plugins/` and `scripts/`.
- Install from GitHub releases or from local files, folders and archives, with a file picker.
- Update checks, version switching, enable, disable and uninstall per mod.
- Browse Mods: the PortWatch catalogue with search, categories and sorting.
- VISE install and uninstall.
- Tray icon, built-in themes and a custom theme editor.
- Self-installing builds for Windows and Linux, with automatic app updates from GitHub releases.

[Unreleased]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.6...HEAD
[0.3.6]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.5...v0.3.6
[0.3.5]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.4...v0.3.5
[0.3.4]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.3...v0.3.4
[0.3.3]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.1...v0.3.3
[0.3.1]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.1.5...v0.2.0
[0.1.5]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.1.0...v0.1.5
[0.1.0]: https://github.com/Zervax1/GTA-6-Mod-Manager/releases/tag/v0.1.0
