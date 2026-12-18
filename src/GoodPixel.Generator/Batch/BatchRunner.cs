using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoodPixel.Generator.IO;

namespace GoodPixel.Generator.Batch;

public sealed record BatchOptions
{
    public required string OutputDirectory { get; init; }

    public string? PreviewDirectory { get; init; }

    /// <summary>Receipt file; defaults to <c>&lt;manifest&gt;.receipts.json</c> beside the manifest.</summary>
    public string? ReceiptPath { get; init; }

    public int Jobs { get; init; } = DefaultJobs;

    public bool ContinueOnError { get; init; }

    public bool DryRun { get; init; }

    public IReadOnlyList<string> CheckAgainst { get; init; } = [];

    public static int DefaultJobs => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
}

public sealed record BatchJobResult
{
    public required int Index { get; init; }

    public required string Name { get; init; }

    public required string Source { get; init; }

    /// <summary>created, unchanged, dry-run, failed or skipped (not run because of an earlier failure).</summary>
    public required string Status { get; init; }

    public string? Notes { get; init; }

    public GenerateResult? Result { get; init; }

    public Diagnostic? Error { get; init; }
}

public sealed record BatchResult
{
    public required string Manifest { get; init; }

    public required string OutputDirectory { get; init; }

    public string? ReceiptPath { get; init; }

    public required int Total { get; init; }

    public required int Created { get; init; }

    public required int Unchanged { get; init; }

    public required int Failed { get; init; }

    public required int Skipped { get; init; }

    public required IReadOnlyList<BatchJobResult> Jobs { get; init; }

    public bool Success => Failed == 0 && Skipped == 0;
}

/// <summary>A receipt records the identity chosen for a job so retries reuse the same UUID/date and never duplicate work.</summary>
public sealed record BatchReceipt(string Key, string PuzzleId, string DatePublished, string Output, string Sha256);

/// <summary>
/// Runs a batch with bounded parallelism. All jobs are parsed and checked before any write. Receipts (stored beside
/// the manifest, outside the package and the content repository) make retries idempotent: a job with a matching
/// receipt is regenerated deterministically with the recorded UUID, date and output path, and the existing output is
/// byte-compared ("unchanged"); a different existing file is a conflict and is never overwritten.
/// </summary>
public sealed class BatchRunner
{
    public const string ReceiptVersion = "1.0";

    private readonly IPuzzleGenerator _generator;
    private readonly Action<string>? _log;

    public BatchRunner(IPuzzleGenerator? generator = null, Action<string>? log = null)
    {
        _generator = generator ?? new PuzzleGenerator();
        _log = log;
    }

    public async Task<BatchResult> RunAsync(BatchManifest manifest, BatchOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Jobs is < 1 or > 64)
        {
            throw GeneratorException.Options("options.jobs_out_of_range", "--jobs must be between 1 and 64.", "jobs");
        }

        var outDir = Path.GetFullPath(options.OutputDirectory);
        var receiptPath = Path.GetFullPath(options.ReceiptPath ?? manifest.Path + ".receipts.json");
        if (IsInside(receiptPath, outDir))
        {
            throw GeneratorException.Options("batch.receipt_in_output", "Receipts must be stored outside the output directory so they never get staged as content.", "receipts");
        }

        foreach (var job in manifest.Jobs)
        {
            if (!File.Exists(job.Source))
            {
                throw new GeneratorException(ErrorKind.InvalidOptions, "source.not_found", $"puzzles[{job.Index}].source '{job.Source}' does not exist.", job.Source, $"puzzles[{job.Index}].source");
            }
        }

        var receipts = LoadReceipts(receiptPath);
        var keys = manifest.Jobs.ToDictionary(j => j.Index, j => ReceiptKey(j));
        var results = new BatchJobResult?[manifest.Jobs.Count];
        using var failFast = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var gate = new object();
        var anyFailure = false;

        try
        {
            await Parallel.ForEachAsync(
                manifest.Jobs,
                new ParallelOptions { MaxDegreeOfParallelism = options.Jobs, CancellationToken = failFast.Token },
                async (job, token) =>
                {
                    var key = keys[job.Index];
                    BatchReceipt? receipt;
                    lock (gate)
                    {
                        receipts.TryGetValue(key, out receipt);
                    }

                    try
                    {
                        _log?.Invoke($"[{job.Index + 1}/{manifest.Jobs.Count}] {job.Name}");
                        var result = await RunJobAsync(job, receipt, outDir, options, token).ConfigureAwait(false);
                        if (!options.DryRun)
                        {
                            lock (gate)
                            {
                                receipts[key] = new BatchReceipt(key, result.PuzzleId, result.DatePublished, Path.GetRelativePath(outDir, result.Output!).Replace('\\', '/'), result.Sha256);
                                SaveReceipts(receiptPath, receipts);
                            }
                        }

                        results[job.Index] = new BatchJobResult { Index = job.Index, Name = job.Name, Source = job.Source, Status = result.Status, Notes = job.Notes, Result = result };
                    }
                    catch (GeneratorException ex)
                    {
                        results[job.Index] = Failed(job, ex.ToDiagnostic() with { Path = ex.DiagnosticPath ?? job.Source });
                        lock (gate)
                        {
                            anyFailure = true;
                        }

                        if (!options.ContinueOnError)
                        {
                            await failFast.CancelAsync().ConfigureAwait(false);
                        }
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && anyFailure)
        {
            // Fail-fast stop; remaining jobs are reported as skipped below.
        }

        ct.ThrowIfCancellationRequested();
        var list = new List<BatchJobResult>(results.Length);
        foreach (var job in manifest.Jobs)
        {
            list.Add(results[job.Index] ?? new BatchJobResult { Index = job.Index, Name = job.Name, Source = job.Source, Status = "skipped", Notes = job.Notes });
        }

        return new BatchResult
        {
            Manifest = manifest.Path.Replace('\\', '/'),
            OutputDirectory = outDir.Replace('\\', '/'),
            ReceiptPath = options.DryRun ? null : receiptPath.Replace('\\', '/'),
            Total = list.Count,
            Created = list.Count(r => r.Status == "created"),
            Unchanged = list.Count(r => r.Status == "unchanged"),
            Failed = list.Count(r => r.Status == "failed"),
            Skipped = list.Count(r => r.Status == "skipped"),
            Jobs = list,
        };
    }

    private async Task<GenerateResult> RunJobAsync(BatchJob job, BatchReceipt? receipt, string outDir, BatchOptions options, CancellationToken ct)
    {
        var id = job.PuzzleId;
        var date = job.DatePublished;
        var dateOnly = job.DateIsDateOnly;
        string? output = job.Output is null ? null : Path.GetFullPath(Path.Combine(outDir, job.Output));
        if (receipt is not null)
        {
            id = Guid.Parse(receipt.PuzzleId);
            (var d, dateOnly) = PuzzleGenerator.ParseDate(receipt.DatePublished);
            date = d;
            output = Path.GetFullPath(Path.Combine(outDir, receipt.Output));
        }

        if (output is not null && !IsInside(output, outDir))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "batch.unsafe_output", "Output escapes the output directory.", output, "output");
        }

        id ??= Guid.NewGuid();
        output ??= Path.Combine(outDir, Names.PackageFileName(job.Name, id.Value));

        var request = new GenerateRequest
        {
            SourcePath = job.Source,
            Name = job.Name,
            Category = job.Category,
            Tags = job.Tags,
            Image = job.Image,
            DatePublished = date,
            DateIsDateOnly = dateOnly,
            PuzzleId = id,
            OutputPath = output,
            DryRun = options.DryRun,
            StrictDifficulty = job.StrictDifficulty,
            PreviewDirectory = options.PreviewDirectory,
            CheckAgainst = options.CheckAgainst,
        };

        var result = await _generator.GenerateAsync(request, ct).ConfigureAwait(false);
        if (receipt is not null && !string.Equals(receipt.Sha256, result.Sha256, StringComparison.Ordinal))
        {
            result = result with
            {
                Warnings = [.. result.Warnings, Diagnostic.Warn("batch.receipt_hash_changed", $"Regenerated bytes differ from the receipt ({receipt.Sha256}); the toolchain or source may have changed.", output)],
            };
        }

        return result;
    }

    private static BatchJobResult Failed(BatchJob job, Diagnostic error) =>
        new() { Index = job.Index, Name = job.Name, Source = job.Source, Status = "failed", Notes = job.Notes, Error = error };

    /// <summary>SHA-256 over source content, every option, metadata and explicit identity. Paths are not part of the key.</summary>
    public static string ReceiptKey(BatchJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        var sourceHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(job.Source)));
        var i = job.Image;
        var node = new JsonObject
        {
            ["source"] = sourceHash,
            ["name"] = job.Name,
            ["category"] = job.Category,
            ["tags"] = new JsonArray([.. job.Tags.Select(t => (JsonNode)JsonValue.Create(t))]),
            ["difficulty"] = i.Difficulty is { } d ? Names.Difficulty(d) : null,
            ["width"] = i.Width,
            ["height"] = i.Height,
            ["colors"] = i.Colors,
            ["fit"] = i.Fit.ToString(),
            ["crop"] = i.Crop is { } c ? $"{c.X},{c.Y},{c.Width},{c.Height}" : null,
            ["mode"] = i.Mode.ToString(),
            ["alpha"] = i.AlphaThreshold,
            ["background"] = i.Background?.ToHex(),
            ["dither"] = i.Dither.ToString(),
            ["id"] = job.PuzzleId?.ToString("D"),
            ["date"] = job.DatePublished is { } dt ? PuzzleGenerator.FormatDate(dt, job.DateIsDateOnly) : null,
            ["output"] = job.Output?.Replace('\\', '/'),
            ["strict"] = job.StrictDifficulty,
        };
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(node.ToJsonString())));
    }

    internal static Dictionary<string, BatchReceipt> LoadReceipts(string path)
    {
        var map = new Dictionary<string, BatchReceipt>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.GetProperty("version").GetString() != ReceiptVersion)
            {
                throw new GeneratorException(ErrorKind.Validation, "batch.receipt_version", "Unsupported receipt file version.", path);
            }

            foreach (var e in root.GetProperty("receipts").EnumerateArray())
            {
                var r = new BatchReceipt(
                    e.GetProperty("key").GetString()!,
                    PuzzleGenerator.ParseId(e.GetProperty("puzzleId").GetString()!).ToString("D"),
                    e.GetProperty("datePublished").GetString()!,
                    e.GetProperty("output").GetString()!,
                    e.GetProperty("sha256").GetString()!);
                BatchManifestParser.ValidateRelativeOutput(r.Output, "receipt");
                map[r.Key] = r;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new GeneratorException(ErrorKind.Validation, "batch.receipt_corrupt", $"Receipt file is corrupt: {ex.Message}", path, remediation: "Fix or move the receipt file; it is only used to make retries idempotent.");
        }

        return map;
    }

    private static void SaveReceipts(string path, Dictionary<string, BatchReceipt> receipts)
    {
        var arr = new JsonArray();
        foreach (var r in receipts.Values.OrderBy(r => r.Output, StringComparer.Ordinal))
        {
            arr.Add((JsonNode)new JsonObject
            {
                ["key"] = r.Key,
                ["puzzleId"] = r.PuzzleId,
                ["datePublished"] = r.DatePublished,
                ["output"] = r.Output,
                ["sha256"] = r.Sha256,
            });
        }

        var json = new JsonObject { ["version"] = ReceiptVersion, ["receipts"] = arr }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        PuzzleGenerator.WriteReplaceableAsync(path, Encoding.UTF8.GetBytes(json + "\n"), CancellationToken.None).GetAwaiter().GetResult();
    }

    internal static bool IsInside(string path, string dir)
    {
        var d = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Path.GetFullPath(path).StartsWith(d, comparison);
    }

    internal static string Invariant(long v) => v.ToString(CultureInfo.InvariantCulture);
}
