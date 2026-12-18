using System.Text.Json;
using System.Text.Json.Serialization;
using GoodPixel.Generator.Batch;
using GoodPixel.Generator.Content;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Cli;

public sealed record PreviewResult(string Input, string PuzzleId, IReadOnlyList<PreviewFile> Files);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(GenerateResult))]
[JsonSerializable(typeof(ValidationReport))]
[JsonSerializable(typeof(PackageInfo))]
[JsonSerializable(typeof(InventoryReport))]
[JsonSerializable(typeof(DuplicateReport))]
[JsonSerializable(typeof(BatchResult))]
[JsonSerializable(typeof(StageResult))]
[JsonSerializable(typeof(SubmitResult))]
[JsonSerializable(typeof(ContentCheckResult))]
[JsonSerializable(typeof(PreviewResult))]
[JsonSerializable(typeof(Diagnostic))]
[JsonSerializable(typeof(List<Diagnostic>))]
internal sealed partial class CliJsonContext : JsonSerializerContext
{
}

/// <summary>The stable agent envelope: <c>{schemaVersion, command, success, result, warnings, errors}</c>.</summary>
internal static class Envelope
{
    public const string SchemaVersion = "1.0";

    private static readonly JsonSerializerOptions Output = new(CliJsonContext.Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Create(string command, bool success, System.Text.Json.Nodes.JsonNode? result, IReadOnlyList<Diagnostic> warnings, IReadOnlyList<Diagnostic> errors)
    {
        var ctx = CliJsonContext.Default;
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["schemaVersion"] = SchemaVersion,
            ["command"] = command,
            ["success"] = success,
            ["result"] = result,
            ["warnings"] = JsonSerializer.SerializeToNode(warnings.ToList(), ctx.ListDiagnostic),
            ["errors"] = JsonSerializer.SerializeToNode(errors.ToList(), ctx.ListDiagnostic),
        };
        return node.ToJsonString(Output);
    }
}