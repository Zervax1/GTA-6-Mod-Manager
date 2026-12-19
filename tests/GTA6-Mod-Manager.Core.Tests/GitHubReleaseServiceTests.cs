using System.Net;
using Gta6ModManager.Core.Services;
using Xunit;

namespace Gta6ModManager.Core.Tests;

public sealed class GitHubReleaseServiceTests
{
    [Theory]
    [InlineData(".tar.gz")]
    [InlineData(".tgz")]
    [InlineData(".gz")]
    public void ExtractsGzipDownloads(string extension)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var archive = Path.Combine(root, "runner.exe" + extension);
            using (var file = File.Create(archive))
            using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Compress))
            {
                if (extension == ".gz")
                    gzip.Write("runner payload"u8);
                else
                {
                    using var writer = new System.Formats.Tar.TarWriter(gzip, leaveOpen: true);
                    using var data = new MemoryStream("runner payload"u8.ToArray());
                    writer.WriteEntry(new System.Formats.Tar.PaxTarEntry(System.Formats.Tar.TarEntryType.RegularFile, "runner.exe") { DataStream = data });
                }
            }
            Assert.True(GitHubReleaseService.IsArchive(archive));
            var files = new GitHubReleaseService(new HttpClient()).ExtractAllFiles(archive, Path.Combine(root, "out"));
            Assert.Equal("runner payload", File.ReadAllText(Assert.Single(files)));
            Assert.Equal("runner.exe", Path.GetFileName(files[0]));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private const string Releases = """
        [{"tag_name":"v2.0-beta","prerelease":true,"draft":false,"assets":[]},
         {"tag_name":"v1.9-draft","prerelease":false,"draft":true,"assets":[]},
         {"tag_name":"v1.8","prerelease":false,"draft":false,"assets":[]},
         {"tag_name":"v1.7","prerelease":false,"draft":false,"assets":[]}]
        """;

    private sealed class CountingHandler(string body) : HttpMessageHandler
    {
        public List<string> Urls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task LatestAndVersionsShareOneCachedRequest()
    {
        // A repo name no other test (or earlier run) has cached.
        var repo = "mod-" + Guid.NewGuid().ToString("N");
        var handler = new CountingHandler(Releases);
        var service = new GitHubReleaseService(new HttpClient(handler));

        var latest = await service.GetLatestStableReleaseAsync("someone", repo);
        var all = await service.ListReleasesAsync("someone", repo);

        Assert.Equal("v1.8", latest.Tag); // newest that is neither a draft nor a pre-release
        Assert.Equal(new[] { "v2.0-beta", "v1.8", "v1.7" }, all.Select(r => r.Tag));
        Assert.Single(handler.Urls);
        Assert.True(GitHubReleaseService.HasFreshLatestRelease(null, "someone", repo));
    }

    [Theory]
    [InlineData("https://github.com/someone/mod/releases/tag/v1.7", "github.com", "v1.7")]
    [InlineData("https://github.com/someone/mod/releases/tags/v1.7", "github.com", "v1.7")]
    [InlineData("https://github.com/someone/mod/releases/download/v1.7/mod.zip", "github.com", "v1.7")]
    [InlineData("https://codeberg.org/someone/mod/releases/tag/v1.7", "codeberg.org", "v1.7")]
    [InlineData("https://gitlab.com/someone/mod/-/releases/v1.7", "gitlab.com", "v1.7")]
    [InlineData("https://gitlab.com/someone/mod/-/tags/v1.7", "gitlab.com", "v1.7")]
    [InlineData("https://github.com/someone/mod", "github.com", null)]
    public void ReleaseLinksGiveTheirTag(string url, string host, string? tag)
    {
        Assert.True(GitHubReleaseParser.TryParseRepository(url, out var h, out var owner, out var repo, out var parsedTag));
        Assert.Equal(host, h);
        Assert.Equal("someone", owner);
        Assert.Equal("mod", repo);
        Assert.Equal(tag, parsedTag);
    }

    [Fact]
    public async Task ReleaseByTagComesFromTheCachedList()
    {
        var repo = "mod-" + Guid.NewGuid().ToString("N");
        var handler = new CountingHandler(Releases);
        var service = new GitHubReleaseService(new HttpClient(handler));

        var release = await service.GetReleaseByTagAsync("someone", repo, "v1.7");

        Assert.Equal("v1.7", release.Tag);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task OlderReleaseIsAskedForByTag()
    {
        var repo = "mod-" + Guid.NewGuid().ToString("N");
        var handler = new RoutingHandler(url => url.Contains("/releases/tags/v0.9", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"tag_name":"v0.9","prerelease":false,"draft":false,"assets":[]}""")
            : url.Contains("/releases/tags/", StringComparison.Ordinal)
                ? (HttpStatusCode.NotFound, """{"message":"Not Found"}""")
                : (HttpStatusCode.OK, Releases));
        var service = new GitHubReleaseService(new HttpClient(handler));

        Assert.Equal("v0.9", (await service.GetReleaseByTagAsync("someone", repo, "v0.9")).Tag);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetReleaseByTagAsync("someone", repo, "v0.1"));
        Assert.Contains("no release tagged 'v0.1'", missing.Message);
    }

    private sealed class RoutingHandler(Func<string, (HttpStatusCode Status, string Body)> route) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = route(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task OnlyPreReleasesIsAnError()
    {
        var repo = "mod-" + Guid.NewGuid().ToString("N");
        var service = new GitHubReleaseService(new HttpClient(new CountingHandler(
            """[{"tag_name":"v0.1-alpha","prerelease":true,"draft":false,"assets":[]}]""")));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetLatestStableReleaseAsync("someone", repo));
        Assert.Contains("only pre-releases", error.Message);
    }

    [Fact]
    public void ZipWithBackslashPathsExtractsIntoFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "gta6mm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zipPath = Path.Combine(root, "mod.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                zip.CreateEntry(@"MyMod\");
                using (var writer = new StreamWriter(zip.CreateEntry(@"MyMod\config\settings.ini").Open()))
                    writer.Write("a=1");
                using (var writer = new StreamWriter(zip.CreateEntry("MyMod/plugin.dll").Open()))
                    writer.Write("x");
            }

            var outDir = Path.Combine(root, "out");
            var files = new GitHubReleaseService(new HttpClient()).ExtractAllFiles(zipPath, outDir);

            Assert.Equal(2, files.Count);
            Assert.True(File.Exists(Path.Combine(outDir, "MyMod", "config", "settings.ini")));
            Assert.True(File.Exists(Path.Combine(outDir, "MyMod", "plugin.dll")));
            Assert.DoesNotContain(files, f => Path.GetFileName(f).Contains('\\'));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ZipWithParentPathIsRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "gta6mm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zipPath = Path.Combine(root, "evil.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
                zip.CreateEntry(@"..\escape.dll");

            Assert.Throws<InvalidDataException>(() =>
                new GitHubReleaseService(new HttpClient()).ExtractAllFiles(zipPath, Path.Combine(root, "out")));
            Assert.False(File.Exists(Path.Combine(root, "escape.dll")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
