using System.Text.Json;
using System.Text.RegularExpressions;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// The version of a runner, read from the files it ships with:
//  - version.json   {"version": "v0.6.3"}          (larp-more-better, in bin/)
//  - BUILD.txt      a "version=v0.6.3" line         (larp-more-better)
//  - CHANGELOG.md   the first "## 0.7.0 - ..." heading (VODKA)
// The runner folder, its bin/ folder, and the folder above when the runner folder is bin/ are looked in.
// Falls back to the release tag saved when the manager installed the runner itself.
public static partial class RunnerVersion
{
    public static string? Of(ModRunner runner) => Detect(runner.RunnerDirectory) ?? Normalize(runner.InstalledVersion);

    public static string? Detect(string? runnerDirectory)
    {
        if (string.IsNullOrWhiteSpace(runnerDirectory) || !Directory.Exists(runnerDirectory))
            return null;

        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runnerDirectory));
        var folders = new List<string> { top, Path.Combine(top, "bin") };
        if (string.Equals(Path.GetFileName(top), "bin", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(top) is { } parent)
            folders.Add(parent);

        foreach (var folder in folders.Where(Directory.Exists))
        {
            if (FromVersionJson(Path.Combine(folder, "version.json")) is { } json) return json;
            if (FromBuildTxt(Path.Combine(folder, "BUILD.txt")) is { } build) return build;
            if (FromChangelog(Path.Combine(folder, "CHANGELOG.md")) is { } changelog) return changelog;
        }
        return null;
    }

    private static string? FromVersionJson(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 64 * 1024)
                return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("version", out var value) && value.ValueKind == JsonValueKind.String
                ? Normalize(value.GetString())
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? FromBuildTxt(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            foreach (var line in File.ReadLines(path).Take(50))
                if (line.StartsWith("version=", StringComparison.OrdinalIgnoreCase))
                    return Normalize(line["version=".Length..]);
        }
        catch
        {
        }
        return null;
    }

    private static string? FromChangelog(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            foreach (var line in File.ReadLines(path).Take(200))
                if (line.StartsWith("## ", StringComparison.Ordinal) && VersionToken().Match(line[3..].TrimStart('[')) is { Success: true } match)
                    return Normalize(match.Value);
        }
        catch
        {
        }
        return null;
    }

    // "0.7.0" and "v0.7.0" both read as "v0.7.0". Anything that isn't a version number is ignored.
    public static string? Normalize(string? version)
    {
        var text = version?.Trim();
        if (string.IsNullOrEmpty(text) || VersionToken().Match(text) is not { Success: true } match || match.Index != 0)
            return null;
        var value = match.Value;
        return char.IsDigit(value[0]) ? "v" + value : value;
    }

    [GeneratedRegex(@"^v?\d+(\.\d+){1,3}([-+][0-9A-Za-z.\-]+)?", RegexOptions.IgnoreCase)]
    private static partial Regex VersionToken();
}
