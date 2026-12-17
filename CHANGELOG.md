# Changelog

All notable changes to GTA 6 Mod Manager are listed here. Versions follow
[Semantic Versioning](https://semver.org/), and each release on GitHub is tagged `vX.Y.Z`.

## [Unreleased]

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

[Unreleased]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.1.5...v0.2.0
[0.1.5]: https://github.com/Zervax1/GTA-6-Mod-Manager/compare/v0.1.0...v0.1.5
[0.1.0]: https://github.com/Zervax1/GTA-6-Mod-Manager/releases/tag/v0.1.0
