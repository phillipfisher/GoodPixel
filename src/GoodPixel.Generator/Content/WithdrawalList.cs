using System.Text.Json;
using GoodPixel.Formats;
using GoodPixel.Formats.Content;
using GoodPixel.Formats.Json;

namespace GoodPixel.Generator.Content;

/// <summary>
/// The content repository's <c>withdrawn.json</c>, parsed by the shared <see cref="WithdrawalDocument"/> contract the app
/// also uses. Entries are append-only with strictly increasing <c>sequence</c>; the highest-sequence entry for a UUID
/// determines its state. Deleting a package file is never a withdrawal.
/// </summary>
public sealed class WithdrawalList
{
    public const string FileName = WithdrawalDocument.FileName;
    public const string Version = WithdrawalDocument.CurrentVersion;

    private readonly WithdrawalDocument _doc;

    private WithdrawalList(WithdrawalDocument doc) => _doc = doc;

    public IReadOnlyList<WithdrawalEntry> Entries => _doc.Entries;

    public static WithdrawalList Empty { get; } = new(WithdrawalDocument.Empty);

    /// <summary>Latest action for an ID, or null when it was never withdrawn.</summary>
    public WithdrawalAction? StateOf(Guid id) => _doc.StateOf(id);

    public bool IsWithdrawn(Guid id) => _doc.IsWithdrawn(id);

    public static WithdrawalList Load(string path)
    {
        if (!File.Exists(path))
        {
            return Empty;
        }

        return Parse(File.ReadAllBytes(path), path);
    }

    public static WithdrawalList Parse(byte[] utf8, string path)
    {
        try
        {
            return new WithdrawalList(WithdrawalDocument.Parse(utf8));
        }
        catch (FormatValidationException ex)
        {
            throw new GeneratorException(ErrorKind.Validation, "content.withdrawn_invalid", "withdrawn.json: " + ex.Message, path, "withdrawn.json", "Fix withdrawn.json; entries are append-only with increasing sequence numbers.");
        }
    }
}
/// <summary>Optional <c>categories.json</c>: when present, only listed categories may be staged.</summary>
public sealed class CategoryList
{
    public const string FileName = "categories.json";

    private CategoryList(IReadOnlyList<string> categories) => Categories = categories;

    public IReadOnlyList<string> Categories { get; }

    public bool Allows(string category)
    {
        var key = MetadataRules.CategoryKey(category);
        return Categories.Any(c => MetadataRules.CategoryKey(c) == key);
    }

    public static CategoryList? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = StrictJson.Parse(File.ReadAllBytes(path), 1024 * 1024);
            var root = doc.RootElement;
            if (StrictJson.ParseVersion(root.RequiredString("version")).Major != 1)
            {
                throw new FormatValidationException(FormatError.UnsupportedVersion, "Unsupported categories.json version.");
            }

            var list = new List<string>();
            foreach (var c in root.Required("categories", JsonValueKind.Array).EnumerateArray())
            {
                list.Add(c.ValueKind == JsonValueKind.String ? c.GetString()! : throw new FormatValidationException(FormatError.JsonFieldInvalid, "Categories must be strings."));
            }

            return new CategoryList(list);
        }
        catch (FormatValidationException ex)
        {
            throw new GeneratorException(ErrorKind.Validation, "content.categories_invalid", "categories.json: " + ex.Message, path, "categories.json");
        }
    }
}
