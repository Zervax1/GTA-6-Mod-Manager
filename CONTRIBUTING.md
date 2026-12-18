# Contributing

Thanks for helping. Bug reports, ideas and pull requests are all welcome.

## Reporting bugs

Use the **Bug report** form under Issues. The most useful thing you can attach is the log:

1. In the app, open **Settings** and click **Open logs**.
2. Attach the newest `app-YYYY-MM-DD.log`.

For more detail, start the app with `--debug` (or set `GTA6MM_DEBUG=1`), reproduce the problem, and
attach that log. Logs contain folder paths and repository links but no passwords or tokens; read it
over before posting if you're unsure.

Security problems go through private reporting instead: see [SECURITY.md](SECURITY.md).

## Building

You need the [.NET SDK](https://dotnet.microsoft.com/download) the projects target (currently .NET 11).

```bash
dotnet build GTA6-Mod-Manager.slnx
dotnet run --project src/GTA6-Mod-Manager.App
./build.sh            # both self-contained installers (Linux and Windows), in dist/
```

If you already have the installed app running, the copy you start from source hands over to it
(only one copy runs at a time). Quit the installed app first.

## Pull requests

1. Fork the repository and create a branch from `main`.
2. Keep each pull request to one change, and describe what it does and how you tested it.
3. Make sure `dotnet build GTA6-Mod-Manager.slnx` passes with no new warnings. CI builds every pull
   request on Linux and Windows.
4. Add a line under **Unreleased** in [CHANGELOG.md](CHANGELOG.md) for anything users will notice.

Nothing is merged without review.

## Code style

- `src/GTA6-Mod-Manager.Core` has no UI code: file handling, installs, release clients and checks go
  there. `src/GTA6-Mod-Manager.App` is the Avalonia front end (MVVM with CommunityToolkit.Mvvm and
  compiled bindings).
- Any path built from outside data (archives, file names, configs, catalogue entries) goes through
  `PathGuard`. Never write or delete outside the folders the manager owns.
- Web links from outside data are opened with `ShellOpen.WebUrl`, never as files.
- Comments explain why, not what. Match the style of the surrounding code.
- UI text is plain and short, with no emojis.

## Licence

By contributing, you agree that your contributions are licensed under the
[GNU General Public License v3.0 or later](LICENSE), the same as the rest of the project.
