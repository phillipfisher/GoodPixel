using System.Globalization;
using System.Text;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Packages;
using GoodPixel.Generator.Preview;

namespace GoodPixel.Generator.Content;

/// <summary>Builds an attachment-only review gallery in a temporary folder, outside the Git checkout.</summary>
internal sealed class ReviewGallery : IDisposable
{
    public const int MaxAttachments = 50;
    private const int MaxImageBytes = 10 * 1024 * 1024;
    public string DirectoryPath { get; }
    public List<string> Files { get; } = [];

    private ReviewGallery(string directoryPath) => DirectoryPath = directoryPath;

    public static async Task<ReviewGallery> CreateAsync(string root, IReadOnlyList<string> paths, string body, CancellationToken ct)
    {
        var gallery = new ReviewGallery(Directory.CreateTempSubdirectory("goodpixel-review-").FullName);
        try
        {
            var rows = new List<(PackageInfo Info, string File)>();
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var info = PackageInspector.InspectFile(Path.Combine(root, path));
                if (!info.Valid || info.Package is null)
                {
                    throw new GeneratorException(ErrorKind.Validation, "submit.preview_invalid", "Cannot render an invalid package.", path);
                }

                var image = info.Package.Image;
                var scale = Math.Clamp(512 / Math.Max(image.Width, image.Height), 1, 32);
                var bytes = PngEncoder.Encode(PreviewRenderer.Render(image, PreviewVariant.Solution, scale));
                if (bytes.Length > MaxImageBytes)
                {
                    throw GeneratorException.Options("submit.preview_too_large", "A solution exceeds the GitHub image attachment limit.", "attach-previews");
                }

                var name = $"{info.Package.PuzzleId:D}.solution.png";
                await File.WriteAllBytesAsync(Path.Combine(gallery.DirectoryPath, name), bytes, ct).ConfigureAwait(false);
                gallery.Files.Add(name);
                rows.Add((info, name));
            }

            var markdown = new StringBuilder(body);
            markdown.Append("\n\n<!-- goodpixel-inline-gallery -->\n## Puzzle previews\n\n");
            foreach (var group in rows.GroupBy(r => r.Info.Package!.Image.Difficulty).OrderBy(g => g.Key))
            {
                markdown.Append(CultureInfo.InvariantCulture, $"### {group.Key}\n\n| Puzzle | Puzzle |\n| --- | --- |\n");
                foreach (var pair in group.Chunk(2))
                {
                    markdown.Append("| ").Append(Cell(pair[0])).Append(" | ");
                    if (pair.Length == 2)
                    {
                        markdown.Append(Cell(pair[1]));
                    }

                    markdown.Append(" |\n");
                }

                markdown.Append('\n');
            }

            markdown.Append("Images are rendered from the validated packages; numbered grids are available in the CI review artifact.\n");
            await File.WriteAllTextAsync(Path.Combine(gallery.DirectoryPath, "gallery.md"), markdown.ToString(), ct).ConfigureAwait(false);
            return gallery;
        }
        catch
        {
            gallery.Dispose();
            throw;
        }
    }

    private static string Cell((PackageInfo Info, string File) row) =>
        FormattableString.Invariant($"**{Escape(row.Info.Name!)}** — {row.Info.Width}×{row.Info.Height}, {row.Info.Colors} colors<br>![Solution](./{row.File})");

    private static string Escape(string text) => string.Concat(text.Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' ? c : ' ')).Trim();

    public void Dispose()
    {
        if (Directory.Exists(DirectoryPath))
        {
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
