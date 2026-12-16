using System.Text.Json;
using GoodPixel.Core;
using GoodPixel.Core.Geometry;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Png;

namespace GoodPixel.Formats.Progress;

/// <summary>Contents of progress state.json (format v1).</summary>
public sealed record ProgressState
{
    public required Guid PuzzleId { get; init; }

    public required string PuzzleHash { get; init; }

    /// <summary>1-based palette number.</summary>
    public int SelectedColor { get; init; } = 1;

    public double Zoom { get; init; } = 1.0;

    public Vec2 CanvasPosition { get; init; } = new(0.5, 0.5);

    public required DateTimeOffset LastPlayed { get; init; }
}

/// <summary>Reads/writes the separate player-progress pair (state.json + colored.png).</summary>
public static class ProgressCodec
{
    public const string StateFile = "state.json";
    public const string ColoredFile = "colored.png";

    public static byte[] WriteState(ProgressState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("formatVersion", "1.0");
            w.WriteString("puzzleId", StrictJson.FormatUuid(state.PuzzleId));
            w.WriteString("puzzleHash", state.PuzzleHash);
            w.WriteNumber("selectedColor", state.SelectedColor);
            w.WriteNumber("zoom", Math.Round(state.Zoom, 4));
            w.WriteStartObject("canvasPosition");
            w.WriteNumber("x", Math.Round(state.CanvasPosition.X, 6));
            w.WriteNumber("y", Math.Round(state.CanvasPosition.Y, 6));
            w.WriteEndObject();
            w.WriteString("lastPlayed", StrictJson.FormatUtcInstant(state.LastPlayed));
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>Parses state.json, validating and clamping viewport values. Puzzle binding is checked by the caller.</summary>
    public static ProgressState ReadState(byte[] json, int paletteCount, FormatLimits? limits = null)
    {
        limits ??= FormatLimits.Default;
        using var doc = StrictJson.Parse(json, limits.MaxJsonBytes);
        var root = doc.RootElement;
        var (major, _) = StrictJson.ParseVersion(root.RequiredString("formatVersion"));
        if (major != 1)
        {
            throw new FormatValidationException(FormatError.UnsupportedVersion, "Unsupported progress format version.");
        }

        var hash = root.RequiredString("puzzleHash");
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, "Invalid puzzle hash.");
        }

        var selected = root.RequiredInteger("selectedColor");
        var zoom = root.RequiredFiniteNumber("zoom");
        var position = root.Required("canvasPosition", JsonValueKind.Object);
        var x = position.RequiredFiniteNumber("x");
        var y = position.RequiredFiniteNumber("y");
        return new ProgressState
        {
            PuzzleId = StrictJson.ParseUuid(root.RequiredString("puzzleId")),
            PuzzleHash = hash.ToLowerInvariant(),
            SelectedColor = (int)Math.Clamp(selected, 1, Math.Max(1, paletteCount)),
            Zoom = Math.Clamp(zoom, 1.0, 1000.0),
            CanvasPosition = new Vec2(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)),
            LastPlayed = StrictJson.ParseUtcDate(root.RequiredString("lastPlayed"), out _),
        };
    }

    /// <summary>Encodes painted state. Uncoloured = alpha 0; painted = full-alpha exact palette RGB.</summary>
    public static byte[] WriteColored(PuzzleImage puzzle, ReadOnlySpan<int> painted)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        if (painted.Length != puzzle.Target.Length)
        {
            throw new ArgumentException("Painted length mismatch.", nameof(painted));
        }

        var rgba = RgbaImage.Create(puzzle.Width, puzzle.Height);
        for (var i = 0; i < painted.Length; i++)
        {
            var p = painted[i];
            if (p == PaintBoard.Unpainted)
            {
                continue;
            }

            var c = puzzle.Palette[p];
            rgba.Pixels[i * 4] = c.R;
            rgba.Pixels[(i * 4) + 1] = c.G;
            rgba.Pixels[(i * 4) + 2] = c.B;
            rgba.Pixels[(i * 4) + 3] = 255;
        }

        return PngEncoder.Encode(rgba);
    }

    /// <summary>Decodes colored.png into painted indices, rejecting any invalid pixel or size.</summary>
    public static int[] ReadColored(PuzzleImage puzzle, byte[] png, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        var rgba = PngDecoder.Decode(png, limits);
        if (rgba.Width != puzzle.Width || rgba.Height != puzzle.Height)
        {
            throw new FormatValidationException(FormatError.ProgressMismatch, "Progress image size does not match the puzzle.");
        }

        var lookup = new Dictionary<int, int>();
        for (var i = 0; i < puzzle.Palette.Count; i++)
        {
            lookup[puzzle.Palette[i].Packed] = i;
        }

        var painted = new int[puzzle.Target.Length];
        var px = rgba.Pixels;
        for (var i = 0; i < painted.Length; i++)
        {
            var a = px[(i * 4) + 3];
            if (a == 0)
            {
                painted[i] = PaintBoard.Unpainted;
                continue;
            }

            if (a != 255)
            {
                throw new FormatValidationException(FormatError.PngPartialAlpha, "Progress image has partial alpha.");
            }

            if (puzzle.TargetAt(i) == PuzzleImage.Transparent)
            {
                throw new FormatValidationException(FormatError.ProgressMismatch, "Progress paints a transparent pixel.");
            }

            var packed = (px[i * 4] << 16) | (px[(i * 4) + 1] << 8) | px[(i * 4) + 2];
            if (!lookup.TryGetValue(packed, out var index))
            {
                throw new FormatValidationException(FormatError.PngColorNotInPalette, "Progress uses a colour outside the palette.");
            }

            painted[i] = index;
        }

        return painted;
    }
}
