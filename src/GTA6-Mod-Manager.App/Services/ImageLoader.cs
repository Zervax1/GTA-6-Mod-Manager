using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App.Services;

// Downloads and decodes web images (catalogue banners, icons, galleries), a few at a time,
// scaled down to the width they're shown at and cached in memory for the session.
public static class ImageLoader
{
    private const int MaxBytes = 15 * 1024 * 1024;

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(6);
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GTA6-Mod-Manager/0.1");
        return client;
    }

    public static Task<Bitmap?> LoadAsync(string? url, int decodeWidth)
    {
        if (url is null || !ShellOpen.IsWebUrl(url))
            return Task.FromResult<Bitmap?>(null);

        return Cache.GetOrAdd($"{decodeWidth}|{url}", _ => LoadCoreAsync(url, decodeWidth));
    }

    static ImageLoader()
    {
        AppCache.Cleared += Cache.Clear;
    }

    // Image bytes are kept on disk between sessions (Settings → Clear cache removes them).
    private static string DiskPath(string url) => Path.Combine(AppCache.Directory("images"), AppCache.Key(url));

    private static async Task<Bitmap?> LoadCoreAsync(string url, int decodeWidth)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var diskPath = DiskPath(url);
            byte[] bytes;
            if (File.Exists(diskPath))
            {
                bytes = await File.ReadAllBytesAsync(diskPath).ConfigureAwait(false);
            }
            else
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
                    return null;

                // Read with a cap: a missing or false Content-Length can't push an unbounded body into memory.
                await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(chunk).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > MaxBytes)
                        return null;
                    buffer.Write(chunk, 0, read);
                }
                bytes = buffer.ToArray();

                try { await File.WriteAllBytesAsync(diskPath, bytes).ConfigureAwait(false); }
                catch { /* caching is best effort */ }
            }

            // Decoding happens off the UI thread; SVGs and other unsupported formats just give no image.
            using var stream = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(stream, decodeWidth, BitmapInterpolationMode.MediumQuality);
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}
