using System.Text;
using System.Text.RegularExpressions;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.Core.Services;

// A repository's install instructions, as shown in the install dialog.
public sealed record ReadmeInstallSection(string Heading, string Text, string ReadmeUrl);

// Fetches a repository's README and pulls out its install section ("## Install", "## Installation",
// "## Setup", ...), as plain text. Raw file URLs are used, so on GitHub this doesn't count against
// the API's hourly limit. Everything here is best effort: no README, no section, or no network
// just means nothing is shown.
public sealed partial class ReadmeService
{
    private const int MaxReadmeBytes = 512 * 1024;
    private const int MaxSectionChars = 8000;
    private static readonly TimeSpan CacheAge = TimeSpan.FromHours(1);
    private static readonly string[] FileNames = { "README.md", "readme.md", "Readme.md", "README.MD", "README.markdown", "README" };
    private const string NoReadme = "\u0000none";

    private readonly HttpClient _httpClient;

    public ReadmeService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("GTA6-Mod-Manager/0.1");
    }

    public async Task<ReadmeInstallSection?> GetInstallSectionAsync(string? host, string owner, string repo, CancellationToken cancellationToken = default)
    {
        try
        {
            var markdown = await GetReadmeAsync(RepoHosts.Normalize(host), owner, repo, cancellationToken);
            if (markdown is null)
                return null;

            var section = ExtractInstallSection(markdown);
            return section is null
                ? null
                : new ReadmeInstallSection(section.Value.Heading, section.Value.Text, RepoHosts.WebUrl(host, owner, repo) + "#readme");
        }
        catch (Exception ex)
        {
            Log.Debug($"README for {RepoHosts.Label(host, owner, repo)} unavailable: {ex.Message}");
            return null;
        }
    }

    private static string RawUrl(string host, string owner, string repo, string file)
    {
        var o = Uri.EscapeDataString(owner);
        var r = Uri.EscapeDataString(repo);
        var f = Uri.EscapeDataString(file);
        return RepoHosts.KindOf(host) switch
        {
            RepoHostKind.GitLab => $"https://{host}/api/v4/projects/{Uri.EscapeDataString($"{owner}/{repo}")}/repository/files/{f}/raw?ref=HEAD",
            RepoHostKind.Forgejo => $"https://{host}/api/v1/repos/{o}/{r}/raw/{f}",
            _ => $"https://raw.githubusercontent.com/{o}/{r}/HEAD/{f}"
        };
    }

    private async Task<string?> GetReadmeAsync(string host, string owner, string repo, CancellationToken cancellationToken)
    {
        var cachePath = Path.Combine(AppCache.Directory("readmes"), AppCache.Key(RepoHosts.Key(host, owner, repo)) + ".md");
        if (AppCache.ReadText(cachePath, CacheAge) is { } cached)
            return cached == NoReadme ? null : cached;

        foreach (var file in FileNames)
        {
            using var response = await _httpClient.GetAsync(RawUrl(host, owner, repo, file), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                continue;
            if (response.Content.Headers.ContentLength > MaxReadmeBytes)
                return null;

            // Read with a cap, whatever the server claims.
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > MaxReadmeBytes)
                    return null;
                buffer.Write(chunk, 0, read);
            }

            var text = Encoding.UTF8.GetString(buffer.ToArray());
            AppCache.WriteText(cachePath, text);
            return text;
        }

        AppCache.WriteText(cachePath, NoReadme);
        return null;
    }

    // Headings that introduce install instructions, best first. "Uninstall" sections never count.
    private static readonly string[][] HeadingWords =
    {
        new[] { "install" },
        new[] { "setup", "set up", "getting started", "quick start", "quickstart" },
        new[] { "how to use", "usage" }
    };

    public static (string Heading, string Text)? ExtractInstallSection(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var headings = FindHeadings(lines);

        foreach (var words in HeadingWords)
        {
            var match = headings.FirstOrDefault(h =>
            {
                var text = h.Text.ToLowerInvariant();
                return !text.Contains("uninstall") && words.Any(text.Contains);
            });
            if (match.Text is null)
                continue;

            // The section runs to the next heading of the same or a higher level; subsections come along.
            var end = headings.FirstOrDefault(h => h.Line > match.Line && h.Level <= match.Level).Line;
            if (end == 0)
                end = lines.Length;

            var body = lines.Skip(match.Line + match.Span).Take(end - match.Line - match.Span);
            var text = ToPlainText(body);
            if (text.Length == 0)
                continue;

            if (text.Length > MaxSectionChars)
                text = text[..MaxSectionChars].TrimEnd() + "\n\n(The rest is in the README.)";

            return (CleanInline(match.Text), text);
        }

        return null;
    }

    // ATX ("## Install") and setext ("Install\n-------") headings, outside code blocks.
    private static List<(int Line, int Span, int Level, string Text)> FindHeadings(string[] lines)
    {
        var headings = new List<(int, int, int, string)>();
        var inCode = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal) || line.TrimStart().StartsWith("~~~", StringComparison.Ordinal))
            {
                inCode = !inCode;
                continue;
            }
            if (inCode)
                continue;

            var atx = AtxHeading().Match(line);
            if (atx.Success)
            {
                headings.Add((i, 1, atx.Groups[1].Length, atx.Groups[2].Value.Trim().TrimEnd('#').Trim()));
                continue;
            }

            var html = HtmlHeading().Match(line);
            if (html.Success)
            {
                headings.Add((i, 1, int.Parse(html.Groups[1].Value), StripTags(html.Groups[2].Value)));
                continue;
            }

            if (i + 1 < lines.Length && line.Trim().Length > 0 && !line.TrimStart().StartsWith('-') &&
                SetextUnderline().IsMatch(lines[i + 1]))
            {
                headings.Add((i, 2, lines[i + 1].Trim()[0] == '=' ? 1 : 2, line.Trim()));
                i++;
            }
        }

        return headings;
    }

    // Markdown to readable plain text: headings become plain lines, links keep their address,
    // images, HTML and badges are dropped, code is kept as it is.
    private static string ToPlainText(IEnumerable<string> lines)
    {
        var output = new StringBuilder();
        var inCode = false;
        var blank = 0;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCode = !inCode;
                continue;
            }

            string text;
            if (inCode)
            {
                text = "    " + line;
            }
            else
            {
                var atx = AtxHeading().Match(line);
                text = atx.Success
                    ? CleanInline(atx.Groups[2].Value.Trim().TrimEnd('#').Trim()).ToUpperInvariant()
                    : CleanInline(line);
                if (SetextUnderline().IsMatch(line) || HorizontalRule().IsMatch(trimmed))
                    text = string.Empty;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                if (output.Length > 0)
                    blank++;
                continue;
            }

            if (blank > 0)
                output.Append('\n');
            blank = 0;
            output.Append(text).Append('\n');
        }

        return output.ToString().Trim('\n');
    }

    private static string CleanInline(string line)
    {
        var text = HtmlComment().Replace(line, string.Empty);
        text = Image().Replace(text, string.Empty);
        text = Link().Replace(text, m =>
        {
            var label = m.Groups[1].Value.Trim();
            var url = m.Groups[2].Value.Trim();
            return url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !string.Equals(label, url, StringComparison.Ordinal)
                ? $"{label} ({url})"
                : label;
        });
        text = StripTags(text);
        text = text.Replace("**", string.Empty).Replace("__", string.Empty).Replace("`", string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text);
        return text.TrimEnd();
    }

    private static string StripTags(string text) => HtmlTag().Replace(text, string.Empty);

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.+)$")]
    private static partial Regex AtxHeading();

    [GeneratedRegex(@"^\s*<h([1-6])[^>]*>(.*?)</h\1>\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlHeading();

    [GeneratedRegex(@"^\s{0,3}(=+|-+)\s*$")]
    private static partial Regex SetextUnderline();

    [GeneratedRegex(@"^([-*_]\s*){3,}$")]
    private static partial Regex HorizontalRule();

    [GeneratedRegex(@"<!--.*?-->")]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)(?:\s+""[^""]*"")?\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTag();
}
