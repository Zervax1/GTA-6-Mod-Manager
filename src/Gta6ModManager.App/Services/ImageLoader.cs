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
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Gta6ModManager/0.1");
        return client;
    }

    public static Task<Bitmap?> LoadAsync(string? url, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(url))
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

                bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (bytes.Length > MaxBytes)
                    return null;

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
