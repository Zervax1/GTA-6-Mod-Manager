namespace Gta6ModManager.Core.Services;

// The kinds of release API the app speaks. Codeberg and git.gtahub.st run Forgejo, whose API is Gitea's.
public enum RepoHostKind
{
    GitHub,
    Forgejo,
    GitLab
}

// The code hosts mods can be linked to. Only these are contacted, so a pasted link can't point the
// app's API calls at an arbitrary server.
public static class RepoHosts
{
    public const string GitHub = "github.com";
    public const string GitLab = "gitlab.com";
    public const string Codeberg = "codeberg.org";
    public const string GtaHub = "git.gtahub.st";

    private static readonly Dictionary<string, (RepoHostKind Kind, string Name)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [GitHub] = (RepoHostKind.GitHub, "GitHub"),
        [GitLab] = (RepoHostKind.GitLab, "GitLab"),
        [Codeberg] = (RepoHostKind.Forgejo, "Codeberg"),
        [GtaHub] = (RepoHostKind.Forgejo, "GTAHub")
    };

    public static IReadOnlyCollection<string> All => Known.Keys;

    // Lower-case, without "www."; empty (older configs) means GitHub.
    public static string Normalize(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return GitHub;

        var value = host.Trim().ToLowerInvariant();
        return value.StartsWith("www.", StringComparison.Ordinal) ? value[4..] : value;
    }

    public static bool IsSupported(string? host) => Known.ContainsKey(Normalize(host));

    public static RepoHostKind KindOf(string? host) =>
        Known.TryGetValue(Normalize(host), out var info) ? info.Kind : throw new NotSupportedException($"{host} isn't a supported code host.");

    public static string DisplayName(string? host) =>
        Known.TryGetValue(Normalize(host), out var info) ? info.Name : Normalize(host);

    public static bool IsGitHub(string? host) => Normalize(host) == GitHub;

    public static string WebUrl(string? host, string owner, string repo) => $"https://{Normalize(host)}/{owner}/{repo}";

    public static string ReleasesUrl(string? host, string owner, string repo) =>
        KindOf(host) == RepoHostKind.GitLab
            ? $"{WebUrl(host, owner, repo)}/-/releases"
            : $"{WebUrl(host, owner, repo)}/releases";

    // "owner/repo" on GitHub, "codeberg.org/owner/repo" elsewhere: short, and unambiguous across hosts.
    public static string Label(string? host, string owner, string repo) =>
        IsGitHub(host) ? $"{owner}/{repo}" : $"{Normalize(host)}/{owner}/{repo}";

    // Identifies a repository for caching and duplicate checks.
    public static string Key(string? host, string owner, string repo) =>
        $"{Normalize(host)}/{owner}/{repo}".ToLowerInvariant();
}
