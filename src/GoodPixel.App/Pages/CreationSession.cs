using GoodPixel.Formats.Png;
using GoodPixel.Imaging;

namespace GoodPixel.App.Pages;

/// <summary>
/// One photo-to-puzzle session: the decoded photo, its square crop and a small cache of generated results so
/// switching presets back and forth is instant. Generation is deterministic, runs off the UI thread and is
/// cancelled whenever a newer request supersedes it.
/// </summary>
public sealed class CreationSession
{
    private const int CacheLimit = 8;
    private readonly Dictionary<(int Size, int Colors), GeneratedPuzzle> _cache = [];
    private readonly Queue<(int, int)> _order = new();
    private CancellationTokenSource? _cts;

    public CreationSession(RgbaImage photo, CropRect crop)
    {
        Photo = photo;
        Crop = crop;
    }

    public RgbaImage Photo { get; }

    public CropRect Crop { get; }

    public GeneratedPuzzle? TryGetCached(int size, int colors)
    {
        lock (_cache)
        {
            return _cache.GetValueOrDefault((CreationPresets.ClampSize(size), CreationPresets.ClampColors(colors)));
        }
    }

    /// <summary>Returns the generated puzzle, or null when superseded by a newer request or cancelled.</summary>
    public async Task<GeneratedPuzzle?> GenerateAsync(int size, int colors, TimeSpan debounce = default)
    {
        var key = (CreationPresets.ClampSize(size), CreationPresets.ClampColors(colors));
        _cts?.Cancel();
        if (TryGetCached(key.Item1, key.Item2) is { } hit)
        {
            return hit;
        }

        var cts = _cts = new CancellationTokenSource();
        try
        {
            if (debounce > TimeSpan.Zero)
            {
                await Task.Delay(debounce, cts.Token);
            }

            var result = await Task.Run(() => PhotoPuzzleGenerator.Generate(Photo, Crop, key.Item1, key.Item2, cts.Token), cts.Token);
            lock (_cache)
            {
                if (_cache.TryAdd(key, result))
                {
                    _order.Enqueue(key);
                    while (_order.Count > CacheLimit)
                    {
                        _cache.Remove(_order.Dequeue());
                    }
                }
            }

            return cts.IsCancellationRequested ? null : result;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Cancel() => _cts?.Cancel();
}
