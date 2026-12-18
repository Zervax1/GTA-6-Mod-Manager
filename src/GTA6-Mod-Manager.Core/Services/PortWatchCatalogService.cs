using Gta6ModManager.Core.Infrastructure;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Gta6ModManager.Core.Services;

public sealed record CatalogMod(
    string Id,
    string Name,
    string? Repo,
    string? RepoUrl,
    string Forge,
    string Category,
    string? Summary,
    string? Body,
    string? IconUrl,
    string? BannerUrl,
    IReadOnlyList<string> Gallery,
    int Likes,
    DateTimeOffset? ListedAt,
    string? LatestVersion)
{
    public bool IsGitHub => string.Equals(Forge, "github", StringComparison.OrdinalIgnoreCase);

    // True when nothing the app shows has changed (a record's own equality would compare the gallery list by reference).
    public bool SameAs(CatalogMod? other) =>
        other is not null && Id == other.Id && Name == other.Name && Repo == other.Repo && RepoUrl == other.RepoUrl &&
        Forge == other.Forge && Category == other.Category && Summary == other.Summary && Body == other.Body &&
        IconUrl == other.IconUrl && BannerUrl == other.BannerUrl && Likes == other.Likes && ListedAt == other.ListedAt &&
        LatestVersion == other.LatestVersion && Gallery.SequenceEqual(other.Gallery);
}

// Reads the public mod catalogue at portwatch-vi.xyz/mods. The live Lab API is preferred;
// the static data/mods.json (refreshed by the site every 2 hours) is the fallback.
public sealed class PortWatchCatalogService
{
    public const string SiteUrl = "https://portwatch-vi.xyz/mods/";
    private const string LiveUrl = "https://portwatch-vi.xyz/api/lab/mods";
    private const string StaticUrl = "https://portwatch-vi.xyz/data/mods.json";

    private readonly HttpClient _httpClient;

    public PortWatchCatalogService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("GTA6-Mod-Manager/0.1");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    // The catalogue is cached on disk for this long; after that it is refetched, and the cached copy is
    // still used if the site can't be reached.
    public static readonly TimeSpan CacheAge = TimeSpan.FromMinutes(30);

    // The saved catalogue whatever its age, or null when there is none yet. Reading it never touches the network.
    public IReadOnlyList<CatalogMod>? GetCachedMods() =>
        TryParseCached(LiveUrl, null, ParseLive) ?? TryParseCached(StaticUrl, null, ParseStatic);

    private static string CachePath(string url) => Path.Combine(AppCache.Directory("portwatch"), AppCache.Key(url) + ".json");

    public async Task<IReadOnlyList<CatalogMod>> GetModsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!forceRefresh && TryParseCached(LiveUrl, CacheAge, ParseLive) is { } fresh)
            return fresh;

        try
        {
            var mods = ParseLive(await FetchJsonAsync(LiveUrl, cancellationToken));
            if (mods.Count > 0)
                return mods;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Fall through to the static copy, then to whatever was cached.
        }

        Exception? staticError = null;
        try
        {
            var mods = ParseStatic(await FetchJsonAsync(StaticUrl, cancellationToken));
            if (mods.Count > 0)
                return mods;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            staticError = ex;
        }

        // Offline (or the site is down): any cached copy, however old.
        return TryParseCached(LiveUrl, null, ParseLive)
               ?? TryParseCached(StaticUrl, null, ParseStatic)
               ?? throw (staticError ?? new InvalidOperationException("The PortWatch catalogue is empty."));
    }

    private static List<CatalogMod>? TryParseCached(string url, TimeSpan? maxAge, Func<JsonElement, List<CatalogMod>> parse)
    {
        if (AppCache.ReadText(CachePath(url), maxAge) is not { } text)
            return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var mods = parse(doc.RootElement);
            return mods.Count > 0 ? mods : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<JsonElement> FetchJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, cancellationToken);
        Log.Info($"Catalogue {Log.Url(url)}: {(int)response.StatusCode}");
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(text);
        AppCache.WriteText(CachePath(url), text);
        return doc.RootElement.Clone();
    }

    private static List<CatalogMod> ParseLive(JsonElement root)
    {
        var list = new List<CatalogMod>();
        if (!root.TryGetProperty("mods", out var mods) || mods.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var m in mods.EnumerateArray())
        {
            var status = Str(m, "status");
            if (status is not null && !string.Equals(status, "listed", StringComparison.OrdinalIgnoreCase))
                continue;

            var id = Str(m, "id");
            var name = Str(m, "name");
            if (id is null || name is null)
                continue;

            var gallery = new List<string>();
            if (m.TryGetProperty("gallery", out var g) && g.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in g.EnumerateArray())
                {
                    var url = item.ValueKind == JsonValueKind.String ? item.GetString() : Str(item, "url");
                    if (IsHttpUrl(url))
                        gallery.Add(url!);
                }
            }

            string? version = null;
            if (m.TryGetProperty("releases", out var rel) && rel.ValueKind == JsonValueKind.Array && rel.GetArrayLength() > 0)
                version = Str(rel[0], "version");

            list.Add(new CatalogMod(
                id,
                name,
                Str(m, "repo"),
                Str(m, "repoUrl"),
                Str(m, "forge") ?? "github",
                Str(m, "category") ?? "other",
                Str(m, "summary"),
                Str(m, "body"),
                HttpOrNull(Str(m, "iconUrl")),
                HttpOrNull(Str(m, "bannerUrl")),
                gallery,
                Int(m, "likes"),
                UnixMs(m, "listedAt"),
                version));
        }

        return list;
    }

    private static List<CatalogMod> ParseStatic(JsonElement root)
    {
        var list = new List<CatalogMod>();
        if (!root.TryGetProperty("mods", out var mods) || mods.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var m in mods.EnumerateArray())
        {
            var id = Str(m, "id");
            var name = Str(m, "name");
            var repo = Str(m, "repo");
            if (id is null || name is null)
                continue;

            m.TryGetProperty("gh", out var gh);
            var hasGh = gh.ValueKind == JsonValueKind.Object;
            string? version = null;
            if (hasGh && gh.TryGetProperty("release", out var rel) && rel.ValueKind == JsonValueKind.Object)
                version = Str(rel, "tag");

            DateTimeOffset? listedAt = DateTimeOffset.TryParse(Str(m, "listedAt"), out var parsed) ? parsed : null;

            list.Add(new CatalogMod(
                id,
                name,
                repo,
                repo is null ? null : $"https://github.com/{repo}",
                "github",
                Str(m, "category") ?? "other",
                hasGh ? Str(gh, "description") : null,
                hasGh ? Str(gh, "lead") : null,
                hasGh ? HttpOrNull(Str(gh, "avatar")) : null,
                hasGh ? HttpOrNull(Str(gh, "image")) : null,
                Array.Empty<string>(),
                Int(m, "likes"),
                listedAt,
                version));
        }

        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    private static DateTimeOffset? UnixMs(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string? HttpOrNull(string? url) => IsHttpUrl(url) ? url : null;
}
