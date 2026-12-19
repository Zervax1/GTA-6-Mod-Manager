# Repository instructions

## Local application data

Use these persistent, per-user local data folders for GTA6MM:

- Windows: `%LOCALAPPDATA%\GTA6MM` (normally `%USERPROFILE%\AppData\Local\GTA6MM`).
- Linux: `$HOME/.local/share/GTA6MM`.

Store user-created runner definitions in `custom-runners.json` in the appropriate local data folder. Keep user data outside the installation and release directories so installing a new release cannot overwrite it. Preserve existing data when migrating from older storage locations.

The bundled `authoritative-runners.json` supplies release-maintained runner definitions. Load runner definitions through `RunnerCatalog`, which merges the authoritative catalog with the user's custom catalog; do not maintain separate hardcoded runner or repository lists in the UI.

When posssible, do not hardcode or use limited functions, try to use object oriented programming. Look for previous implementations for your solutions.

Write any things left to do into TODO.md. Remove items from it as you finish and test them. Only write things that agents are responsible for, not me. Do not list testing things on different platforms for example.