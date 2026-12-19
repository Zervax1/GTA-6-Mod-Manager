using System.Runtime.InteropServices;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.Services;

// Headless commands: `gta6-mod-manager list`, `enable <mod>`, `check` and so on. Runs instead of the window.
internal static class CommandLine
{
    private static readonly string[] Commands = { "runners", "list", "enable", "disable", "pin", "unpin", "check", "help", "version" };

    public static bool IsCommand(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h" or "/?" or "--version"))
            return true;
        var first = Positionals(args).FirstOrDefault();
        return first is not null && Commands.Contains(first, StringComparer.OrdinalIgnoreCase);
    }

    public static int Run(string[] args)
    {
        AttachParentConsole();
        try
        {
            return RunAsync(args).GetAwaiter().GetResult();
        }
        catch (CliUsageException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine("Run 'gta6-mod-manager help' for the commands.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Log.Error("Command line failed.", ex);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args.Any(a => a is "--version"))
        {
            Console.WriteLine(AppInstaller.Version);
            return 0;
        }

        var positionals = Positionals(args);
        var command = positionals.FirstOrDefault()?.ToLowerInvariant() ?? "help";
        if (args.Any(a => a is "--help" or "-h" or "/?") || command is "help")
        {
            PrintHelp();
            return 0;
        }

        if (command == "version")
        {
            Console.WriteLine(AppInstaller.Version);
            return 0;
        }

        var names = positionals.Skip(1).ToList();
        var manager = new ModManager();
        await manager.LoadAsync();

        if (command == "runners")
        {
            foreach (var p in manager.ListRunners())
                Console.WriteLine($"{(p.Id == manager.ActiveRunner.Id ? "*" : " ")} {p.Name}  [{p.Id}]  {p.RunnerDirectory ?? "(no runner folder)"}");
            return 0;
        }

        // --runner applies to this run only: the saved active runner is put back before anything is written.
        var originalRunner = manager.ActiveRunner.Id;
        var runnerArg = OptionValue(args, "--runner");
        if (runnerArg is not null)
        {
            var runnerEntry = manager.ListRunners().FirstOrDefault(p => string.Equals(p.Id, runnerArg, StringComparison.OrdinalIgnoreCase))
                          ?? manager.ListRunners().FirstOrDefault(p => string.Equals(p.Name, runnerArg, StringComparison.OrdinalIgnoreCase))
                          ?? throw new CliUsageException($"No runner named '{runnerArg}'. Run 'gta6-mod-manager runners' to see them.");
            manager.SwitchRunner(runnerEntry.Id);
        }

        try
        {
            switch (command)
            {
                case "list":
                    PrintMods(manager);
                    return 0;
                case "enable":
                case "disable":
                case "pin":
                case "unpin":
                    return await ChangeModsAsync(manager, command, names, originalRunner);
                case "check":
                    return await CheckAsync(manager, names, originalRunner);
                default:
                    throw new CliUsageException($"Unknown command '{command}'.");
            }
        }
        finally
        {
            manager.SwitchRunner(originalRunner);
        }
    }

    private static void PrintMods(ModManager manager)
    {
        Console.WriteLine($"Runner: {manager.ActiveRunner.Name}");
        var mods = manager.ListMods();
        if (mods.Count == 0)
        {
            Console.WriteLine("No mods.");
            return;
        }

        foreach (var m in mods)
        {
            var state = m.ManagedByInstaller ? "installed" : m.Enabled ? "enabled" : "disabled";
            var flags = new List<string>();
            if (m.VersionPinned) flags.Add("pinned");
            else if (m.UpdateStatus == GitHubUpdateStatus.UpdateAvailable) flags.Add($"update: {m.LatestTag}");
            Console.WriteLine($"{m.Name,-32} {state,-9} {m.DownloadedTag ?? "-",-14} {string.Join(", ", flags)}");
        }
    }

    private static async Task<int> ChangeModsAsync(ModManager manager, string command, List<string> names, string originalRunner)
    {
        if (names.Count == 0)
            throw new CliUsageException($"'{command}' needs at least one mod name or id. Use '--all' for every mod.");

        var targets = IsAll(names) ? manager.ListMods().ToList() : names.Select(n => Resolve(manager, n)).ToList();
        var failures = 0;
        foreach (var mod in targets)
        {
            try
            {
                switch (command)
                {
                    case "enable":
                        if (mod.ManagedByInstaller) throw new InvalidOperationException("was installed by its own installer, so it can't be enabled or disabled here");
                        if (!mod.Enabled) manager.EnableMod(mod.Id);
                        break;
                    case "disable":
                        if (mod.ManagedByInstaller) throw new InvalidOperationException("was installed by its own installer, so it can't be enabled or disabled here");
                        if (mod.Enabled) manager.DisableMod(mod.Id);
                        break;
                    case "pin":
                        if (!mod.HasGitHubLink || string.IsNullOrWhiteSpace(mod.DownloadedTag)) throw new InvalidOperationException("has no repository version to pin");
                        manager.SetVersionPinned(mod.Id, true);
                        break;
                    case "unpin":
                        manager.SetVersionPinned(mod.Id, false);
                        break;
                }

                Console.WriteLine($"{command}: {mod.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"{command}: {mod.Name}: {ex.Message}");
            }
        }

        await SaveKeepingRunnerAsync(manager, originalRunner);
        return failures == 0 ? 0 : 1;
    }

    private static async Task<int> CheckAsync(ModManager manager, List<string> names, string originalRunner)
    {
        var all = IsAll(names) || names.Count == 0;
        var mods = all ? manager.ListMods().ToList() : names.Select(n => Resolve(manager, n)).ToList();
        var linked = mods.Where(m => m.HasGitHubLink).ToList();
        var skipped = linked.Count(m => m.VersionPinned);
        var targets = linked.Where(m => !m.VersionPinned).ToList();
        if (targets.Count == 0)
        {
            Console.WriteLine(skipped > 0 ? $"Nothing to check ({skipped} pinned)." : "No mods are linked to a repository.");
            return 0;
        }

        var github = new GitHubReleaseService();
        var failed = 0;
        foreach (var group in targets.GroupBy(m => RepoHosts.Key(m.RepoHost, m.GitHubOwner!, m.GitHubRepo!), StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First();
            try
            {
                var release = await github.GetLatestStableReleaseAsync(first.GitHubOwner!, first.GitHubRepo!, host: first.RepoHost);
                foreach (var mod in group)
                    manager.ApplyLatestReleaseInfo(mod.Id, release);
            }
            catch (Exception ex)
            {
                failed++;
                foreach (var mod in group)
                    manager.ApplyGitHubError(mod.Id, ex.Message);
                Console.Error.WriteLine($"{RepoHosts.Label(first.RepoHost, first.GitHubOwner!, first.GitHubRepo!)}: {ex.Message}");
            }
        }

        await SaveKeepingRunnerAsync(manager, originalRunner);

        var updates = targets.Where(m => m.UpdateStatus == GitHubUpdateStatus.UpdateAvailable).ToList();
        foreach (var m in updates)
            Console.WriteLine($"{m.Name}: {m.DownloadedTag} -> {m.LatestTag}");
        Console.WriteLine(updates.Count == 0
            ? $"All {targets.Count - failed} checked mod(s) are up to date." + (skipped > 0 ? $" {skipped} pinned mod(s) skipped." : "")
            : $"{updates.Count} update(s) available. Open the app to install them." + (skipped > 0 ? $" {skipped} pinned mod(s) skipped." : ""));
        return failed == 0 ? 0 : 1;
    }

    // Saves with the stored active runner, so --runner doesn't switch it for good.
    private static async Task SaveKeepingRunnerAsync(ModManager manager, string originalRunner)
    {
        var current = manager.ActiveRunner.Id;
        manager.SwitchRunner(originalRunner);
        try { await manager.SaveAsync(); }
        finally { manager.SwitchRunner(current); }
    }

    private static bool IsAll(List<string> names) => names.Count == 1 && names[0].Equals("all", StringComparison.OrdinalIgnoreCase);

    // Exact id or name first, then a name that contains the text; more than one match is an error.
    private static ModEntry Resolve(ModManager manager, string text)
    {
        var mods = manager.ListMods();
        var exact = mods.Where(m => m.Id.Equals(text, StringComparison.OrdinalIgnoreCase) || m.Name.Equals(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
            return exact[0];

        var partial = exact.Count > 1 ? exact : mods.Where(m => m.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (partial.Count == 1)
            return partial[0];
        if (partial.Count == 0)
            throw new CliUsageException($"No mod matches '{text}'. Run 'gta6-mod-manager list'.");
        throw new CliUsageException($"'{text}' matches more than one mod: {string.Join(", ", partial.Select(m => $"{m.Name} [{m.Id}]"))}. Use the id.");
    }

    // Arguments that aren't options or option values, in order.
    private static List<string> Positionals(string[] args)
    {
        var result = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--runner", StringComparison.OrdinalIgnoreCase))
                i++;
            else if (!args[i].StartsWith('-') && args[i] != "/?")
                result.Add(args[i]);
        }

        return result;
    }

    private static string? OptionValue(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
            return null;
        return i + 1 < args.Length ? args[i + 1] : throw new CliUsageException($"{name} needs a value.");
    }

    private static void PrintHelp() => Console.WriteLine(
        """
        GTA 6 Mod Manager command line

        Usage: gta6-mod-manager <command> [mods...] [--runner <name or id>]

        Commands
          runners                  List runners (* marks the active one)
          list                      List the runner's mods, their state and version
          enable <mod>...           Enable mods
          disable <mod>...          Disable mods
          pin <mod>...              Keep mods on their current version (skipped by update checks)
          unpin <mod>...            Allow updates again
          check [<mod>...]          Check linked mods for updates (pinned mods are skipped)
          help                      Show this text

        A <mod> is its id or its name (or part of the name, if only one mod matches). 'all' means every mod.
        --runner applies to this command only and doesn't change the active runner.
        Installing updates and adding mods are done in the app. Exit code: 0 ok, 1 an error, 2 bad usage.
        The app reads its settings at start, so close it first, or restart it to see changes made here.
        """);

    private static void AttachParentConsole()
    {
        // The app has no console of its own on Windows; borrow the one it was started from.
        if (OperatingSystem.IsWindows())
            AttachConsole(uint.MaxValue);
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(uint processId);

    private sealed class CliUsageException : Exception
    {
        public CliUsageException(string message) : base(message) { }
    }
}
