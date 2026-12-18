using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Batch;
using GoodPixel.Generator.Content;
using GoodPixel.Generator.Packages;
using GoodPixel.Generator.Preview;

namespace GoodPixel.Generator.Cli;

/// <summary>
/// The <c>goodpixel</c> command line. Exactly one JSON document is written to stdout with <c>--json</c>; logs,
/// warnings and progress go to stderr. Exit codes are documented in <see cref="ExitCodes"/>.
/// </summary>
public static class GoodPixelCli
{
    public const string DefaultContentRepository = "phillipfisher/GoodPixel.Content";

    private static readonly Option<bool> JsonOption = new("--json") { Description = "Write exactly one JSON result document to stdout (logs go to stderr).", Recursive = true };
    private static readonly Option<bool> QuietOption = new("--quiet", "-q") { Description = "Suppress human-readable success output and warnings.", Recursive = true };
    private static readonly Option<bool> NonInteractiveOption = new("--non-interactive") { Description = "Never prompt (goodpixel never prompts; accepted for agent scripts).", Recursive = true };

    public static Task<int> RunAsync(string[] args, CancellationToken ct = default) => RunAsync(args, Console.Out, Console.Error, ct);

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        var root = BuildRoot(stdout, stderr);
        var config = new ParserConfiguration { ResponseFileTokenReplacer = null };
        var parse = root.Parse(args, config);
        var helpOrVersion = args.Any(a => a is "-h" or "--help" or "-?" or "/?" or "--version");
        if (parse.Errors.Count > 0 && !helpOrVersion)
        {
            var errors = parse.Errors.Select(e => new Diagnostic { Code = "usage.invalid", Message = e.Message, Remediation = "Run 'goodpixel <command> --help' for usage." }).ToList();
            var command = parse.CommandResult.Command == root ? "goodpixel" : parse.CommandResult.Command.Name;
            if (args.Contains("--json"))
            {
                await stdout.WriteLineAsync(Envelope.Create(command, false, null, [], errors).AsMemory(), CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                foreach (var e in errors)
                {
                    await stderr.WriteLineAsync($"error [{e.Code}]: {e.Message}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
                }

                await stderr.WriteLineAsync("Run 'goodpixel --help' for usage.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            }

            return ExitCodes.InvalidOptions;
        }

        var invocation = new InvocationConfiguration { Output = stdout, Error = stderr, EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null };
        return await parse.InvokeAsync(invocation, ct).ConfigureAwait(false);
    }

    internal static RootCommand BuildRoot(TextWriter stdout, TextWriter stderr)
    {
        var root = new RootCommand("goodpixel: create and validate Good Pixel puzzle packages (.goodpixel) for the GitHub content repository. Offline; never publishes without an explicit 'submit'.");
        root.Options.Add(JsonOption);
        root.Options.Add(QuietOption);
        root.Options.Add(NonInteractiveOption);
        root.Subcommands.Add(Generate(stdout, stderr));
        root.Subcommands.Add(Validate(stdout, stderr));
        root.Subcommands.Add(Inspect(stdout, stderr));
        root.Subcommands.Add(PreviewCommand(stdout, stderr));
        root.Subcommands.Add(BatchCommand(stdout, stderr));
        root.Subcommands.Add(InventoryCommand(stdout, stderr));
        root.Subcommands.Add(Duplicates(stdout, stderr));
        root.Subcommands.Add(Stage(stdout, stderr));
        root.Subcommands.Add(Submit(stdout, stderr));
        root.Subcommands.Add(CheckContent(stdout, stderr));
        return root;
    }

    private sealed record Outcome(int ExitCode, JsonNode? Result, IReadOnlyList<Diagnostic> Warnings, IReadOnlyList<Diagnostic> Errors, string? Human);

    private sealed record Ctx(bool Json, bool Quiet, TextWriter Out, TextWriter Err)
    {
        public void Log(string message)
        {
            if (!Quiet)
            {
                Err.WriteLine(message);
            }
        }
    }

    private static void Bind(Command cmd, TextWriter stdout, TextWriter stderr, Func<ParseResult, Ctx, CancellationToken, Task<Outcome>> run)
    {
        cmd.SetAction(async (pr, ct) =>
        {
            var ctx = new Ctx(pr.GetValue(JsonOption), pr.GetValue(QuietOption), stdout, stderr);
            Outcome o;
            try
            {
                o = await run(pr, ctx, ct).ConfigureAwait(false);
            }
            catch (GeneratorException ex)
            {
                o = new Outcome(ExitCodes.For(ex.Kind), null, [], [ex.ToDiagnostic()], null);
            }
            catch (OperationCanceledException)
            {
                o = new Outcome(ExitCodes.Cancelled, null, [], [new Diagnostic { Code = "cancelled", Message = "The operation was cancelled. No partial packages were left behind." }], null);
            }
#pragma warning disable CA1031 // Top-level boundary: every failure must become a documented exit code and envelope.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                o = new Outcome(ExitCodes.Unexpected, null, [], [new Diagnostic { Code = "internal", Message = ex.GetType().Name + ": " + ex.Message }], null);
            }

            Emit(cmd.Name, o, ctx);
            return o.ExitCode;
        });
    }

    private static void Emit(string command, Outcome o, Ctx ctx)
    {
        var success = o.ExitCode == ExitCodes.Success;
        if (ctx.Json)
        {
            ctx.Out.WriteLine(Envelope.Create(command, success, o.Result, o.Warnings, o.Errors));
            return;
        }

        if (o.Human is not null && !ctx.Quiet)
        {
            ctx.Out.Write(o.Human);
        }

        if (!ctx.Quiet)
        {
            foreach (var w in o.Warnings)
            {
                ctx.Err.WriteLine($"warning [{w.Code}]: {w.Message}{(w.Path is null ? string.Empty : $" ({w.Path})")}");
            }
        }

        foreach (var e in o.Errors)
        {
            ctx.Err.WriteLine($"error [{e.Code}]: {e.Message}{(e.Path is null ? string.Empty : $" ({e.Path})")}");
            if (e.Remediation is not null)
            {
                ctx.Err.WriteLine($"  hint: {e.Remediation}");
            }
        }
    }

    private static JsonNode? Node<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) => JsonSerializer.SerializeToNode(value, info);

    private static string Inv(long v) => v.ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- generate
    private static Command Generate(TextWriter stdout, TextWriter stderr)
    {
        var source = new Argument<string>("source") { Description = "Source image (PNG, JPEG, WebP, BMP or single-frame GIF)." };
        var name = new Option<string>("--name") { Description = "Puzzle title (1-80 characters).", Required = true };
        var category = new Option<string>("--category") { Description = "Category, e.g. Animals (1-40 characters).", Required = true };
        var tags = new Option<string[]>("--tags") { Description = "Tags, comma-separated and/or repeated (max 20).", AllowMultipleArgumentsPerToken = true };
        var difficulty = new Option<string?>("--difficulty") { Description = "Preset: beginner|easy|medium|hard|expert. Mutually exclusive with --width/--height/--colors." };
        var width = new Option<int?>("--width") { Description = "Custom grid width in cells (1-4096)." };
        var height = new Option<int?>("--height") { Description = "Custom grid height in cells (1-4096)." };
        var colors = new Option<int?>("--colors") { Description = "Custom maximum palette colours (1-256)." };
        var fit = new Option<string>("--fit") { Description = "crop (default, centred) | contain (transparent padding) | stretch.", DefaultValueFactory = _ => "crop" };
        var crop = new Option<string?>("--crop") { Description = "Source rectangle X,Y,W,H in pixels after EXIF orientation, applied before fitting." };
        var mode = new Option<string>("--mode") { Description = "auto (default) | pixel-art (nearest neighbour, exact pixels) | photo (area average + quantize).", DefaultValueFactory = _ => "auto" };
        var alpha = new Option<int>("--alpha-threshold") { Description = "Alpha >= threshold becomes opaque, below becomes transparent (1-255).", DefaultValueFactory = _ => 128 };
        var background = new Option<string?>("--background") { Description = "Composite onto this #RRGGBB colour; the puzzle becomes fully opaque." };
        var dither = new Option<string>("--dither") { Description = "none (default) | ordered.", DefaultValueFactory = _ => "none" };
        var date = new Option<string?>("--date-published") { Description = "YYYY-MM-DD or ISO 8601 UTC instant (…Z). Default: today 00:00:00Z UTC." };
        var id = new Option<string?>("--id") { Description = "Explicit puzzle UUID (default: new random UUID)." };
        var output = new Option<string?>("--output", "-o") { Description = "Output .goodpixel file. Never overwritten." };
        var outputDir = new Option<string?>("--output-dir") { Description = "Output directory; file name is <title-slug>--<uuid>.goodpixel." };
        var dryRun = new Option<bool>("--dry-run") { Description = "Process and validate but write nothing." };
        var strict = new Option<bool>("--strict-difficulty") { Description = "Fail if the computed difficulty differs from --difficulty." };
        var previewDir = new Option<string?>("--preview-dir") { Description = "Write solution/uncolored/numbered/legend review PNGs here (never inside the package)." };
        var against = new Option<string[]>("--against") { Description = "Fail if the UUID is already used in these directories.", AllowMultipleArgumentsPerToken = true };

        var cmd = new Command("generate", "Create one validated .goodpixel package from an image.")
        {
            source, name, category, tags, difficulty, width, height, colors, fit, crop, mode, alpha, background, dither, date, id, output, outputDir, dryRun, strict, previewDir, against,
        };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var image = ParseImageOptions(pr.GetValue(difficulty), pr.GetValue(width), pr.GetValue(height), pr.GetValue(colors), pr.GetValue(fit), pr.GetValue(crop), pr.GetValue(mode), pr.GetValue(alpha), pr.GetValue(background), pr.GetValue(dither));
            DateTimeOffset? published = null;
            var dateOnly = false;
            if (pr.GetValue(date) is { } d)
            {
                (var parsed, dateOnly) = PuzzleGenerator.ParseDate(d);
                published = parsed;
            }

            if (pr.GetValue(output) is not null && pr.GetValue(outputDir) is not null)
            {
                throw GeneratorException.Options("options.output_conflict", "Use either --output or --output-dir, not both.", "output");
            }

            var request = new GenerateRequest
            {
                SourcePath = pr.GetValue(source)!,
                Name = pr.GetValue(name)!,
                Category = pr.GetValue(category)!,
                Tags = MetadataRules.SplitTags(pr.GetValue(tags)),
                Image = image,
                DatePublished = published,
                DateIsDateOnly = dateOnly,
                PuzzleId = pr.GetValue(id) is { } idText ? PuzzleGenerator.ParseId(idText) : null,
                OutputPath = pr.GetValue(output),
                OutputDirectory = pr.GetValue(outputDir),
                DryRun = pr.GetValue(dryRun),
                StrictDifficulty = pr.GetValue(strict),
                PreviewDirectory = pr.GetValue(previewDir),
                CheckAgainst = pr.GetValue(against) ?? [],
            };
            var r = await new PuzzleGenerator().GenerateAsync(request, ct).ConfigureAwait(false);
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"{Capitalize(r.Status)}: {r.Output ?? "(dry run, nothing written)"}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  {r.Name} [{r.Category}] id {r.PuzzleId}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  {r.Width}x{r.Height}, {r.PlayablePixels} playable cells, {r.Colors} colours (max {r.RequestedColors}), {r.Mode}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  difficulty {r.ActualDifficulty}{(r.RequestedDifficulty is null ? string.Empty : $" (requested {r.RequestedDifficulty})")}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  sha256 {r.Sha256}, {r.FileSizeBytes} bytes\n");
            foreach (var p in r.Previews)
            {
                sb.Append(CultureInfo.InvariantCulture, $"  preview {p.Variant}: {p.Path}\n");
            }

            return new Outcome(ExitCodes.Success, Node(r with { Warnings = [] }, CliJsonContext.Default.GenerateResult), r.Warnings, [], sb.ToString());
        });
        return cmd;
    }

    internal static ImageOptions ParseImageOptions(string? difficulty, int? width, int? height, int? colors, string? fit, string? crop, string? mode, int alpha, string? background, string? dither)
    {
        Difficulty? preset = null;
        if (difficulty is not null)
        {
            preset = Names.TryParseDifficulty(difficulty, out var d) ? d : throw GeneratorException.Options("options.invalid_difficulty", "--difficulty must be beginner, easy, medium, hard or expert.", "difficulty");
        }

        SourceRect? rect = null;
        if (crop is not null)
        {
            rect = Names.TryParseCrop(crop, out var r) ? r : throw GeneratorException.Options("options.invalid_crop", "--crop must be X,Y,W,H with non-negative integers and positive size.", "crop");
        }

        Rgb? bg = null;
        if (background is not null)
        {
            bg = Rgb.TryParseHex(background, out var c) ? c : throw GeneratorException.Options("options.invalid_background", "--background must be #RRGGBB.", "background");
        }

        var options = new ImageOptions
        {
            Difficulty = preset,
            Width = width,
            Height = height,
            Colors = colors,
            Fit = Names.TryParseFit(fit ?? "crop", out var f) ? f : throw GeneratorException.Options("options.invalid_fit", "--fit must be crop, contain or stretch.", "fit"),
            Crop = rect,
            Mode = Names.TryParseMode(mode ?? "auto", out var m) ? m : throw GeneratorException.Options("options.invalid_mode", "--mode must be auto, pixel-art or photo.", "mode"),
            AlphaThreshold = alpha,
            Background = bg,
            Dither = Names.TryParseDither(dither ?? "none", out var di) ? di : throw GeneratorException.Options("options.invalid_dither", "--dither must be none or ordered.", "dither"),
        };
        Imaging.PuzzleBuilder.ResolveTarget(options);
        if (alpha is < 1 or > 255)
        {
            throw GeneratorException.Options("options.alpha_threshold", "--alpha-threshold must be between 1 and 255.", "alphaThreshold");
        }

        return options;
    }

    // ---------------------------------------------------------------- validate
    private static Command Validate(TextWriter stdout, TextWriter stderr)
    {
        var path = new Argument<string>("path") { Description = "A .goodpixel file or a directory of packages." };
        var recursive = new Option<bool>("--recursive", "-r") { Description = "Include subdirectories." };
        var against = new Option<string[]>("--against") { Description = "Also check UUID conflicts against these directories (always recursive).", AllowMultipleArgumentsPerToken = true };
        var cmd = new Command("validate", "Validate packages with the game's own reader plus collection identity rules.") { path, recursive, against };
        Bind(cmd, stdout, stderr, (pr, ctx, ct) =>
        {
            var report = PackageValidator.Validate(pr.GetValue(path)!, pr.GetValue(recursive), pr.GetValue(against), ct: ct);
            var errors = report.Packages.SelectMany(p => p.Errors).Concat(report.CollectionErrors).ToList();
            var warnings = report.Packages.SelectMany(p => p.Warnings).Concat(report.CollectionWarnings).ToList();
            var sb = new StringBuilder();
            foreach (var p in report.Packages)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{(p.Valid ? "ok     " : "INVALID")} {p.Path}{(p.Valid ? $"  {p.Width}x{p.Height} {p.Colors} colours {p.Difficulty}" : string.Empty)}\n");
            }

            sb.Append(CultureInfo.InvariantCulture, $"{report.Summary.Valid}/{report.Summary.Total} valid, {report.CollectionErrors.Count} collection error(s), {report.Summary.Warnings} warning(s)\n");
            var exit = report.Success ? ExitCodes.Success : report.Summary.Invalid == 0 ? ExitCodes.Conflict : ExitCodes.ValidationFailed;
            return Task.FromResult(new Outcome(exit, Node(report, CliJsonContext.Default.ValidationReport), warnings, errors, sb.ToString()));
        });
        return cmd;
    }

    // ---------------------------------------------------------------- inspect
    private static Command Inspect(TextWriter stdout, TextWriter stderr)
    {
        var file = new Argument<string>("file") { Description = "A .goodpixel package." };
        var cmd = new Command("inspect", "Validate and describe one package: metadata, size, palette counts, difficulty, SHA-256.") { file };
        Bind(cmd, stdout, stderr, (pr, ctx, ct) =>
        {
            var path = pr.GetValue(file)!;
            if (!File.Exists(path))
            {
                throw new GeneratorException(ErrorKind.InvalidOptions, "io.not_found", $"'{path}' does not exist.", path);
            }

            var info = PackageInspector.InspectFile(path, displayPath: path.Replace('\\', '/'));
            if (!info.Valid)
            {
                return Task.FromResult(new Outcome(ExitCodes.ValidationFailed, Node(info, CliJsonContext.Default.PackageInfo), [], info.Errors, null));
            }

            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"{info.Name}  [{info.Category}]  tags: {string.Join(", ", info.Tags!)}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  id {info.PuzzleId}  format {info.FormatVersion}  published {info.DatePublished}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  {info.Width}x{info.Height}, {info.PlayablePixels} playable, {info.TransparentPixels} transparent, {info.Colors} colours, {info.Difficulty}\n");
            sb.Append(CultureInfo.InvariantCulture, $"  {info.FileSizeBytes} bytes  sha256 {info.Sha256}\n");
            foreach (var p in info.Palette!)
            {
                sb.Append(CultureInfo.InvariantCulture, $"  {p.Number,4}  {p.Hex}  {p.Count}\n");
            }

            return Task.FromResult(new Outcome(ExitCodes.Success, Node(info, CliJsonContext.Default.PackageInfo), info.Warnings, [], sb.ToString()));
        });
        return cmd;
    }

    // ---------------------------------------------------------------- preview
    private static Command PreviewCommand(TextWriter stdout, TextWriter stderr)
    {
        var file = new Argument<string>("file") { Description = "A .goodpixel package." };
        var output = new Option<string>("--output", "-o") { Description = "Output PNG path (replaced if it exists).", Required = true };
        var variant = new Option<string>("--variant") { Description = "solution (default) | uncolored | numbered | legend.", DefaultValueFactory = _ => "solution" };
        var scale = new Option<int>("--scale") { Description = "Pixels per cell (1-64). Numbered previews are raised to fit labels.", DefaultValueFactory = _ => 8 };
        var legend = new Option<string?>("--legend") { Description = "Also write the palette legend PNG to this path." };
        var cmd = new Command("preview", "Render review PNGs from the stored package image (never placed inside packages).") { file, output, variant, scale, legend };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var path = pr.GetValue(file)!;
            if (!File.Exists(path))
            {
                throw new GeneratorException(ErrorKind.InvalidOptions, "io.not_found", $"'{path}' does not exist.", path);
            }

            if (!Enum.TryParse<PreviewVariant>(pr.GetValue(variant), ignoreCase: true, out var v) || !Enum.IsDefined(v))
            {
                throw GeneratorException.Options("options.invalid_variant", "--variant must be solution, uncolored, numbered or legend.", "variant");
            }

            var info = PackageInspector.InspectFile(path);
            if (!info.Valid)
            {
                return new Outcome(ExitCodes.ValidationFailed, null, [], info.Errors, null);
            }

            var warnings = new List<Diagnostic>();
            var files = new List<PreviewFile>();
            var img = PreviewRenderer.Render(info.Package!.Image, v, pr.GetValue(scale), warnings);
            await WritePngAsync(pr.GetValue(output)!, img, ct).ConfigureAwait(false);
            files.Add(new PreviewFile(v.ToString().ToLowerInvariant(), pr.GetValue(output)!.Replace('\\', '/'), img.Width, img.Height));
            if (pr.GetValue(legend) is { } legendPath)
            {
                var l = PreviewRenderer.Render(info.Package.Image, PreviewVariant.Legend, 1, warnings);
                await WritePngAsync(legendPath, l, ct).ConfigureAwait(false);
                files.Add(new PreviewFile("legend", legendPath.Replace('\\', '/'), l.Width, l.Height));
            }

            var result = new PreviewResult(path.Replace('\\', '/'), info.PuzzleId!, files);
            var human = string.Concat(files.Select(f => $"Wrote {f.Variant} preview {f.Path} ({f.Width}x{f.Height})\n"));
            return new Outcome(ExitCodes.Success, Node(result, CliJsonContext.Default.PreviewResult), warnings, [], human);
        });
        return cmd;
    }

    private static Task WritePngAsync(string path, RgbaImage image, CancellationToken ct) =>
        PuzzleGenerator.WriteReplaceableAsync(path, PngEncoder.Encode(image), ct);

    // ---------------------------------------------------------------- batch
    private static Command BatchCommand(TextWriter stdout, TextWriter stderr)
    {
        var manifest = new Argument<string>("manifest") { Description = "Batch manifest JSON (version 1.0). Relative paths resolve against its folder." };
        var outputDir = new Option<string>("--output-dir") { Description = "Directory for generated packages.", Required = true };
        var previewDir = new Option<string?>("--preview-dir") { Description = "Directory for review previews." };
        var receipts = new Option<string?>("--receipts") { Description = "Receipt file (default: <manifest>.receipts.json). Must be outside --output-dir." };
        var jobs = new Option<int>("--jobs", "-j") { Description = "Maximum parallel jobs (1-64).", DefaultValueFactory = _ => BatchOptions.DefaultJobs };
        var continueOnError = new Option<bool>("--continue-on-error") { Description = "Keep going after a failed job (exit code is still non-zero)." };
        var dryRun = new Option<bool>("--dry-run") { Description = "Process and validate every job but write nothing." };
        var against = new Option<string[]>("--against") { Description = "Fail jobs whose UUID is already used in these directories.", AllowMultipleArgumentsPerToken = true };
        var cmd = new Command("batch", "Generate many packages from a versioned JSON manifest, idempotently.") { manifest, outputDir, previewDir, receipts, jobs, continueOnError, dryRun, against };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var m = BatchManifestParser.Load(pr.GetValue(manifest)!);
            var runner = new BatchRunner(log: ctx.Json ? (s => ctx.Log(s)) : ctx.Log);
            var result = await runner.RunAsync(m, new BatchOptions
            {
                OutputDirectory = pr.GetValue(outputDir)!,
                PreviewDirectory = pr.GetValue(previewDir),
                ReceiptPath = pr.GetValue(receipts),
                Jobs = pr.GetValue(jobs),
                ContinueOnError = pr.GetValue(continueOnError),
                DryRun = pr.GetValue(dryRun),
                CheckAgainst = pr.GetValue(against) ?? [],
            }, ct).ConfigureAwait(false);

            var errors = result.Jobs.Where(j => j.Error is not null).Select(j => j.Error!).ToList();
            var warnings = result.Jobs.Where(j => j.Result is not null).SelectMany(j => j.Result!.Warnings.Select(w => w with { Path = w.Path ?? j.Result.Output })).ToList();
            var sb = new StringBuilder();
            foreach (var j in result.Jobs)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{j.Status,-9} {j.Name}{(j.Result is { } r ? $"  {r.Output}  {r.Width}x{r.Height} {r.Colors} colours {r.ActualDifficulty}" : string.Empty)}\n");
            }

            sb.Append(CultureInfo.InvariantCulture, $"{result.Created} created, {result.Unchanged} unchanged, {result.Failed} failed, {result.Skipped} skipped of {result.Total}\n");
            var exit = result.Success ? ExitCodes.Success : BatchExit(errors);
            return new Outcome(exit, Node(result, CliJsonContext.Default.BatchResult), warnings, errors, sb.ToString());
        });
        return cmd;
    }

    private static int BatchExit(IReadOnlyList<Diagnostic> errors)
    {
        if (errors.Count == 0)
        {
            return ExitCodes.ValidationFailed;
        }

        var code = errors[0].Code;
        return code switch
        {
            "output.conflict" or "collection.uuid_conflict" => ExitCodes.Conflict,
            _ when code.StartsWith("io.", StringComparison.Ordinal) => ExitCodes.IoFailure,
            _ when code.StartsWith("options.", StringComparison.Ordinal) => ExitCodes.InvalidOptions,
            _ => ExitCodes.ValidationFailed,
        };
    }

    // ---------------------------------------------------------------- inventory
    private static Command InventoryCommand(TextWriter stdout, TextWriter stderr)
    {
        var path = new Argument<string>("path") { Description = "Directory of packages." };
        var recursive = new Option<bool>("--recursive", "-r") { Description = "Include subdirectories." };
        var csv = new Option<string?>("--csv") { Description = "Also write a CSV report to this path." };
        var cmd = new Command("inventory", "Summarise packages by category, difficulty and tag (derived locally; no catalog).") { path, recursive, csv };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var report = Inventory.Build(pr.GetValue(path)!, pr.GetValue(recursive), ct);
            if (pr.GetValue(csv) is { } csvPath)
            {
                await PuzzleGenerator.WriteReplaceableAsync(csvPath, Encoding.UTF8.GetBytes(Inventory.ToCsv(report)), ct).ConfigureAwait(false);
            }

            var s = report.Summary;
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"{s.Total} packages ({s.Valid} valid, {s.Invalid} invalid), {s.TotalBytes} bytes\n");
            sb.Append("By difficulty: ").AppendJoin(", ", s.ByDifficulty.Select(e => $"{e.Key} {e.Count}")).Append('\n');
            sb.Append("By category:   ").AppendJoin(", ", s.ByCategory.Select(e => $"{e.Key} {e.Count}")).Append('\n');
            sb.Append("Top tags:      ").AppendJoin(", ", s.ByTag.Take(15).Select(e => $"{e.Key} {e.Count}")).Append('\n');
            var warnings = report.Packages.Where(p => !p.Valid).Select(p => Diagnostic.Warn("inventory.invalid_package", p.Errors[0].Message, p.Path)).ToList();
            return new Outcome(ExitCodes.Success, Node(report, CliJsonContext.Default.InventoryReport), warnings, [], sb.ToString());
        });
        return cmd;
    }

    // ---------------------------------------------------------------- duplicates
    private static Command Duplicates(TextWriter stdout, TextWriter stderr)
    {
        var path = new Argument<string>("path") { Description = "Candidate directory (recursive) or file." };
        var against = new Option<string[]>("--against") { Description = "Existing collections to compare against.", AllowMultipleArgumentsPerToken = true };
        var threshold = new Option<int>("--threshold") { Description = "dHash Hamming distance (0-64) for near-duplicate review.", DefaultValueFactory = _ => DuplicateFinder.NearDuplicateDistance };
        var cmd = new Command("duplicates", "Find identical archives, UUID reuse, reused artwork, title collisions and visually similar puzzles.") { path, against, threshold };
        Bind(cmd, stdout, stderr, (pr, ctx, ct) =>
        {
            var t = pr.GetValue(threshold);
            if (t is < 0 or > 64)
            {
                throw GeneratorException.Options("options.threshold", "--threshold must be 0-64.", "threshold");
            }

            var report = DuplicateFinder.Find(pr.GetValue(path)!, pr.GetValue(against), true, t, ct);
            var sb = new StringBuilder();
            foreach (var g in report.Groups)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{g.Severity,-7} {g.Kind}: {g.Detail}\n");
                foreach (var p in g.Paths)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"          {p}\n");
                }
            }

            sb.Append(CultureInfo.InvariantCulture, $"{report.Scanned} scanned, {report.Groups.Count} finding(s)\n");
            var errors = report.Groups.Where(g => g.Severity == "error").Select(g => new Diagnostic { Code = "collection.uuid_conflict", Message = g.Detail, Path = g.Paths[0] }).ToList();
            var warnings = report.Groups.Where(g => g.Severity == "warning").Select(g => Diagnostic.Warn("duplicates." + g.Kind, g.Detail, g.Paths[0])).ToList();
            return Task.FromResult(new Outcome(report.HasConflicts ? ExitCodes.Conflict : ExitCodes.Success, Node(report, CliJsonContext.Default.DuplicateReport), warnings, errors, sb.ToString()));
        });
        return cmd;
    }

    // ---------------------------------------------------------------- stage
    private static Command Stage(TextWriter stdout, TextWriter stderr)
    {
        var candidates = new Argument<string>("candidates") { Description = "Directory (recursive) or file of new packages." };
        var repoDir = new Option<string>("--repo-dir") { Description = "Local clone of the GitHub content repository.", Required = true };
        var dryRun = new Option<bool>("--dry-run") { Description = "Validate and report the plan without copying." };
        var cmd = new Command("stage", "Copy validated new packages into puzzles/<category>/ of a local content repository checkout. Never commits or pushes.") { candidates, repoDir, dryRun };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var result = await new ContentRepository(pr.GetValue(repoDir)!).StageAsync(pr.GetValue(candidates)!, pr.GetValue(dryRun), ct).ConfigureAwait(false);
            var errors = result.Errors.Concat(result.Entries.Where(e => e.Error is not null).Select(e => e.Error!)).ToList();
            var sb = new StringBuilder();
            foreach (var e in result.Entries)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{e.Status,-15} {e.Source}{(e.Destination is null ? string.Empty : " -> " + e.Destination)}\n");
            }

            int exit;
            if (result.Success)
            {
                exit = ExitCodes.Success;
            }
            else
            {
                string[] conflicts = ["collection.uuid_conflict", "output.conflict", "content.path_collision", "content.withdrawn_id"];
                exit = errors.Any(e => conflicts.Contains(e.Code)) ? ExitCodes.Conflict : ExitCodes.ValidationFailed;
            }

            return new Outcome(exit, Node(result, CliJsonContext.Default.StageResult), result.Warnings, errors, sb.ToString());
        });
        return cmd;
    }

    // ---------------------------------------------------------------- submit
    private static Command Submit(TextWriter stdout, TextWriter stderr)
    {
        var repoDir = new Option<string>("--repo-dir") { Description = "Local clone of the content repository with staged packages.", Required = true };
        var branch = new Option<string>("--branch") { Description = "New review branch name, e.g. content/2026-12-winter.", Required = true };
        var title = new Option<string>("--title") { Description = "Commit and pull request title.", Required = true };
        var body = new Option<string?>("--body") { Description = "Pull request description." };
        var remote = new Option<string>("--remote") { Description = "Git remote to push to.", DefaultValueFactory = _ => "origin" };
        var baseBranch = new Option<string>("--base") { Description = "Protected publication branch.", DefaultValueFactory = _ => "main" };
        var allow = new Option<string[]>("--allow-repo") { Description = $"Allowed owner/name target(s). Default: {DefaultContentRepository}.", AllowMultipleArgumentsPerToken = true };
        var dryRun = new Option<bool>("--dry-run") { Description = "Show the exact git/gh steps without running them." };
        var attachPreviews = new Option<bool>("--attach-previews") { Description = "Render and attach a solution gallery to the review PR (requires gh with --attach support). Previews are not committed." };
        var cmd = new Command("submit", "Commit staged packages to a new branch and open a ready-for-review pull request with gh. Never merges.") { repoDir, branch, title, body, remote, baseBranch, allow, dryRun, attachPreviews };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var allowed = pr.GetValue(allow) is { Length: > 0 } a ? a : [DefaultContentRepository];
            var options = new SubmitOptions
            {
                RepoDir = pr.GetValue(repoDir)!,
                Branch = pr.GetValue(branch)!,
                Title = pr.GetValue(title)!,
                Remote = pr.GetValue(remote)!,
                Base = pr.GetValue(baseBranch)!,
                AllowedRepositories = allowed,
                DryRun = pr.GetValue(dryRun),
                AttachPreviews = pr.GetValue(attachPreviews),
            };
            if (pr.GetValue(body) is { } b)
            {
                options = options with { Body = b };
            }

            var result = await new SubmitService().SubmitAsync(options, ct).ConfigureAwait(false);
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"{(result.DryRun ? "Would submit" : "Submitted")} {result.Paths.Count} path(s) to {result.Repository} on branch {result.Branch}\n");
            foreach (var c in result.Commands)
            {
                sb.Append(CultureInfo.InvariantCulture, $"  {c}\n");
            }

            if (result.PullRequestUrl is not null)
            {
                sb.Append(CultureInfo.InvariantCulture, $"Pull request: {result.PullRequestUrl}\n");
            }

            var warnings = result.IgnoredChanges.Select(p => Diagnostic.Warn("submit.ignored_change", "Not part of the submission (left untouched).", p)).ToList();
            return new Outcome(ExitCodes.Success, Node(result, CliJsonContext.Default.SubmitResult), warnings, [], sb.ToString());
        });
        return cmd;
    }

    // ---------------------------------------------------------------- check-content
    private static Command CheckContent(TextWriter stdout, TextWriter stderr)
    {
        var repoDir = new Argument<string>("repo-dir") { Description = "Content repository checkout (default: current directory).", DefaultValueFactory = _ => "." };
        var baseRef = new Option<string?>("--base") { Description = "Git base revision (e.g. origin/main): also refuse modified/deleted packages and rewritten withdrawn.json." };
        var cmd = new Command("check-content", "Validate a whole content repository against the publication contract (used by its pull-request CI).") { repoDir, baseRef };
        Bind(cmd, stdout, stderr, async (pr, ctx, ct) =>
        {
            var result = await new ContentChecker().CheckAsync(pr.GetValue(repoDir)!, pr.GetValue(baseRef), ct).ConfigureAwait(false);
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"{result.Packages} package(s), {result.WithdrawalEntries} withdrawal entr(ies)\n");
            if (result.BaseRef is not null)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{result.Added.Count} added since {result.BaseRef}:\n");
            }

            foreach (var p in result.BaseRef is null ? [] : result.Added)
            {
                sb.Append(CultureInfo.InvariantCulture, $"  + {p.Path}  {p.Name} [{p.Category}] {p.Width}x{p.Height} {p.Colors} colours {p.Difficulty}  sha256 {p.Sha256}\n");
            }

            sb.Append(result.Success ? "Content check passed.\n" : $"Content check FAILED with {result.Errors.Count} error(s).\n");
            string[] conflicts = ["collection.uuid_conflict", "content.package_modified", "content.package_deleted", "content.withdrawn_rewritten"];
            var exit = result.Success ? ExitCodes.Success : result.Errors.All(e => conflicts.Contains(e.Code)) ? ExitCodes.Conflict : ExitCodes.ValidationFailed;
            return new Outcome(exit, Node(result, CliJsonContext.Default.ContentCheckResult), result.Warnings, result.Errors, sb.ToString());
        });
        return cmd;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    internal static string Invariant(int v) => Inv(v);
}
