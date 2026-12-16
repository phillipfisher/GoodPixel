using GoodPixel.Core.Library;
using GoodPixel.Imaging;
using SkiaSharp;

namespace GoodPixel.App.Services;

/// <summary>
/// Small LRU of rendered thumbnails keyed by puzzle, package hash and progress summary, so a tile only re-renders
/// when its puzzle or progress actually changed. Bitmaps are at puzzle resolution and drawn nearest-neighbor.
/// </summary>
public sealed class ThumbnailCache
{
    private const int Capacity = 160;
    private readonly Dictionary<string, LinkedListNode<(string Key, SKBitmap Bitmap)>> _map = [];
    private readonly LinkedList<(string Key, SKBitmap Bitmap)> _lru = new();
    private readonly SemaphoreSlim _renderGate = new(2, 2);

    public static string KeyFor(LibraryItem item) =>
        $"{item.PuzzleId:N}:{item.PackageHash}:{item.HasProgress}:{item.CorrectCount}:{item.LastPlayed?.UtcTicks}";

    public SKBitmap? TryGet(string key)
    {
        lock (_map)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Bitmap;
            }
        }

        return null;
    }

    public async Task<SKBitmap?> GetAsync(LibraryItem item, CancellationToken ct = default)
    {
        var key = KeyFor(item);
        if (TryGet(key) is { } hit)
        {
            return hit;
        }

        await _renderGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (TryGet(key) is { } again)
            {
                return again;
            }

            var lib = AppServices.Current.Library;
            if (!lib.IsPackageAvailable(item.PuzzleId))
            {
                return null;
            }

            var opened = await lib.OpenAsync(item.PuzzleId, ct).ConfigureAwait(false);
            var bmp = await Task.Run(
                () =>
                {
                    var img = ThumbnailRenderer.Render(opened.Board.Puzzle, item.HasProgress ? opened.Board.Painted : [], Math.Max(opened.Board.Puzzle.Width, opened.Board.Puzzle.Height));
                    return ToBitmap(img);
                },
                ct).ConfigureAwait(false);
            Put(key, bmp);
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or Formats.FormatValidationException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
        finally
        {
            _renderGate.Release();
        }
    }

    public static SKBitmap ToBitmap(Formats.Png.RgbaImage img)
    {
        var bmp = new SKBitmap(new SKImageInfo(img.Width, img.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var span = bmp.GetPixelSpan();
        img.Pixels.CopyTo(span);
        return bmp;
    }

    private void Put(string key, SKBitmap bmp)
    {
        lock (_map)
        {
            if (_map.ContainsKey(key))
            {
                return;
            }

            _map[key] = _lru.AddFirst((key, bmp));
            while (_lru.Count > Capacity)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _map.Remove(last.Value.Key);
            }
        }
    }
}
