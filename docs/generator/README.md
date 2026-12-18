# goodpixel: Good Pixel puzzle generator

`goodpixel` is an offline, cross-platform .NET command-line tool that turns images into validated, immutable
Good Pixel puzzle packages (`.goodpixel`). It also validates, inspects, previews, inventories and de-duplicates
packages, and stages them into the GitHub content repository for human review.

* It uses the game's own libraries (`GoodPixel.Core`, `GoodPixel.Formats`, `GoodPixel.Imaging`), so its output is
  exactly what the app reads. No MAUI, no network for generation, no telemetry.
* Nothing is published automatically. `stage` copies files into a local checkout. `submit` (explicit only) opens a
  **ready-for-review** pull request that a person reviews and merges.

Related documents:

| Document | Purpose |
|---|---|
| [AGENT-WORKFLOW.md](AGENT-WORKFLOW.md) | Step-by-step workflow and a ready-to-use recurring prompt for AI agents. |
| [APP-INTEGRATION.md](APP-INTEGRATION.md) | App-side design for GitHub discovery (implemented; see ../04-content.md). |
| [content-repo-template/](content-repo-template/) | Starter files for the `GoodPixel.Content` repository, including the CI workflow. |
| [schemas/](schemas/) | JSON Schemas for the batch manifest, CLI envelope and `withdrawn.json`. |
| [samples/](samples/) | Five sample generation requests (one per difficulty) with real outputs and previews. |

## Install and build

Requirements: .NET SDK 11 (see `global.json`). Windows, macOS or Linux (x64/arm64).

```bash
# Run from source
dotnet run --project src/GoodPixel.Generator.Cli -- --help

# Build an installable .NET tool package and install it locally
dotnet pack src/GoodPixel.Generator.Cli -c Release -o artifacts/tool
dotnet tool install --global GoodPixel.Generator --add-source artifacts/tool --version 1.0.0
goodpixel --version

# Or install into a folder (no global changes)
dotnet tool install GoodPixel.Generator --tool-path ./tools --add-source artifacts/tool --version 1.0.0
./tools/goodpixel --help

# Tests
dotnet test tests/GoodPixel.Generator.Tests
dotnet test tests/GoodPixel.Generator.Cli.Tests
dotnet test tests/GoodPixel.Generator.Compatibility.Tests
```

The tool's NuGet package ID is `GoodPixel.Generator`. The library project is `src/GoodPixel.Generator`, with
package ID `GoodPixel.Generator.Library` (not packed). The command name is `goodpixel`.

## Agent contract (all commands)

* `--json`: exactly **one** JSON document on stdout, in the envelope below. Logs, progress and human messages go
  to stderr. No ANSI colour codes, ever.
* `--quiet` / `-q`: suppress human success output and warnings (errors are still printed to stderr).
* `--non-interactive`: accepted for scripts. `goodpixel` never prompts, and git/gh are run with prompts disabled.
* `--help`, `--version`.
* Paths may contain spaces and Unicode, and both `/` and `\` are accepted on Windows. External tools are started
  with argument lists and never through a shell.
* Commands that change files support `--dry-run`: `generate`, `batch`, `stage` and `submit`.

```json
{
  "schemaVersion": "1.0",
  "command": "generate",
  "success": true,
  "result": { "...": "command-specific, see below" },
  "warnings": [ { "code": "hint.near_identical_colors", "message": "...", "path": "...", "field": null } ],
  "errors": []
}
```

Each diagnostic has a stable `code` and a `message`, plus optional `path`, `field` and `remediation`. Null
properties are omitted. Schema: [schemas/envelope.schema.json](schemas/envelope.schema.json).

### Exit codes

| Code | Meaning |
|---:|---|
| 0 | Success (warnings may be present). |
| 1 | Unexpected internal failure (`internal`). |
| 2 | Invalid command line, options or manifest (`usage.*`, `options.*`, `metadata.*`, `batch.*`). |
| 3 | Validation failure: invalid source image or package, difficulty mismatch with `--strict-difficulty`, content rules. |
| 4 | IO failure (`io.*`). |
| 5 | Duplicate or conflict: existing output with different bytes, UUID conflict, dirty content repo, modified published package. |
| 6 | External tool failure (`external.*`: git/gh missing, auth or push failure). |
| 130 | Cancelled (Ctrl+C). Temporary files are removed and no partial package is left. |

## Commands

### generate

```bash
goodpixel generate ./art/cow.png --name "Sunflower Highland Cow" --category Animals \
  --tags cow,flowers --tags farm --difficulty beginner --output-dir ./staged --preview-dir ./review --json
```

| Option | Default | Notes |
|---|---|---|
| `<source>` | (required) | PNG, JPEG, WebP, BMP or single-frame GIF. Limits: 64 MB, 16384 px per side, 40 MP. HEIC/AVIF are not supported; convert first. Animated GIF/WebP/APNG are rejected (`source.animated`). |
| `--name` | (required) | 1–80 characters after whitespace collapsing and NFC normalisation; no control characters. |
| `--category` | (required) | 1–40 characters. |
| `--tags` | none | Comma-separated and/or repeated. Lower-cased, de-duplicated, at most 20 tags of up to 32 characters. |
| `--difficulty` | | Preset: `beginner` 16×16/5 colours, `easy` 32×32/12, `medium` 64×64/24, `hard` 128×128/40, `expert` 256×256/75. |
| `--width --height --colors` | | Custom target (1–4096 per side, at most 4 Mi cells, 1–256 colours). Cannot be combined with `--difficulty`. Over 256 per side or over 100 colours produces a `compat.*_review` warning. |
| `--fit` | `crop` | `crop`: centred cover. `contain`: letterbox with transparent padding. `stretch`: ignore aspect ratio. |
| `--crop X,Y,W,H` | | Source rectangle, applied after EXIF orientation and before fitting. |
| `--mode` | `auto` | `pixel-art`: nearest neighbour with exact colours (auto-detects upscaled block size). `photo`: area-average downsample, then quantise. `auto` picks `pixel-art` when alpha is binary and there are at most 256 colours. |
| `--alpha-threshold` | 128 | Alpha at or above the threshold is opaque; below it is transparent. Partial alpha never reaches the package. |
| `--background #RRGGBB` | | Composite onto a solid colour first (the result has no transparency). |
| `--dither` | `none` | `ordered` applies a 4×4 Bayer matrix (photo mode only). |
| `--date-published` | today 00:00:00Z | `YYYY-MM-DD` or ISO 8601 UTC instant ending in `Z`. |
| `--id` | random v4 | Explicit UUID, used for reproducible output. |
| `--output` / `-o`, `--output-dir` | current directory | Mutually exclusive. File name: `<title-slug>--<uuid>.goodpixel`. |
| `--dry-run` | | Run everything, including the round-trip check, but write nothing. |
| `--strict-difficulty` | | Fail (exit 3) if the computed difficulty differs from `--difficulty`. Otherwise a `difficulty.mismatch` warning is produced. |
| `--preview-dir` | | Also write `<base>.solution.png`, `.uncolored.png`, `.numbered.png` and `.legend.png`. |
| `--against DIR` | | Fail with exit 5 if the UUID already exists in these collections. |

The result includes `puzzleId`, `name`, `category`, `tags`, `datePublished`, `status`
(`created`/`unchanged`/`dry-run`), `output`, `requestedDifficulty`, `actualDifficulty`, `mode`, `width`,
`height`, `playablePixels`, `transparentPixels`, `requestedColors`, `colors`, `sha256` (of the package file),
`fileSizeBytes`, `hints` and `previews`.

Safety guarantees:

* The package is written to a temporary file in the target folder, flushed, read back and verified, then moved
  into place without overwriting.
* Re-running with identical output bytes reports `unchanged`. Different bytes at the same path are a conflict
  (`output.conflict`, exit 5).
* Sources are never modified. EXIF and other source metadata never reach the package.
* Every package is re-read with the game's `PuzzlePackageReader` before it is written.

**Difficulty** is never stored. It is computed by the game from playable pixels N and used colours K: Beginner
N≤256 and K≤8; Easy N≤1024 and K≤15; Medium N≤4096 and K≤30; Hard N≤16384 and K≤50; otherwise Expert. The
requested and actual difficulties are both reported.

**Review hints** are warnings only:

* `hint.isolated_cells`: more than 15 % single-cell islands.
* `hint.near_identical_colors`: palette pairs closer than a weighted RGB distance of 12 levels (2ΔR²+4ΔG²+3ΔB² < 1296).
* `hint.dominant_color`: one colour covers more than 75 % of cells.
* `hint.mostly_transparent`: more than 85 % of cells are transparent.

### validate

```bash
goodpixel validate ./staged --recursive --against ./GoodPixel.Content/puzzles --json
```

Checks every package with the game's strict reader:

* ZIP structure, entry names, sizes and compression ratio.
* Strict `puzzle.json` (duplicate properties, unknown fields, UUID/date format, version).
* PNG: colour type, no animation, no partial alpha, palette match, unused or duplicate palette entries.

It also checks collection identity rules:

* Same UUID with identical bytes: `collection.duplicate_copy` warning.
* Same UUID with different bytes: `collection.uuid_conflict` error, exit 5.

Invalid packages exit with code 3. App-accepted metadata that the generator would not produce (for example
over-long tags) is reported as a `metadata_style.*` warning.

### inspect

```bash
goodpixel inspect ./staged/cow--<uuid>.goodpixel --json
```

Shows:

* Metadata, format version, size and transparency.
* Palette with 1-based numbers, hex colours and cell counts.
* Computed difficulty.
* SHA-256 of the package file and of the canonical image.
* A 64-bit dHash used for near-duplicate detection.

### preview

```bash
goodpixel preview ./staged/cow--<uuid>.goodpixel -o ./review/cow.png --variant numbered --scale 24 --legend ./review/cow.legend.png
```

Variants:

* `solution`: final colours.
* `uncolored`: the game's grey "not started" look.
* `numbered`: a grid with 1-based palette numbers. The scale is raised automatically so numbers are legible.
* `legend`: palette swatches and numbers.

Previews are rendered with nearest-neighbour scaling. Transparent cells stay transparent. Previews are review
artefacts and are never put inside packages.

### batch

```bash
goodpixel batch ./batch.json --output-dir ./staged --preview-dir ./review --jobs 4 --json --non-interactive
```

* The manifest is strict JSON (schema: [schemas/batch-manifest.schema.json](schemas/batch-manifest.schema.json)).
  Unknown fields are errors. A leading UTF-8 BOM is accepted. Relative `source` and `output` paths resolve against the manifest's folder.
* `defaults` may hold any option except `source`, `name`, `id` and `output`.
* A job that sets `difficulty` ignores default `width`/`height`/`colors`, and vice versa.
* Job fields:
  * Required: `source`, `name`, `category`.
  * Metadata: `tags`, `id`, `output`, `datePublished`, `notes` (provenance, kept only in reports).
  * Sizing: `difficulty`, `width`, `height`, `colors`.
  * Processing: `mode`, `fit`, `crop` (string `"X,Y,W,H"` or array), `alphaThreshold`, `background`, `dither`.
  * Checks: `strictDifficulty`.
* The whole manifest is validated before any image is processed (duplicate IDs or outputs, unsafe paths), and
  every job is pre-flighted before writing.
* Idempotency:
  * Receipts default to `<manifest>.receipts.json`, override with `--receipts`, and must be outside `--output-dir`.
  * Each receipt is keyed by the source SHA-256 plus all options and metadata.
  * A repeated job reuses its UUID and verifies the existing output hash (`unchanged`).
  * If the regenerated bytes differ from the existing file, the job fails with `output.conflict` (exit 5); files are
    never silently replaced. If they differ from the receipt but no file exists, the package is written with a
    `batch.receipt_hash_changed` warning (toolchain or source changed).
* Parallelism and failure handling:
  * `--jobs` sets parallelism (default half the CPU count, capped at 4).
  * Fail-fast by default: remaining jobs are reported as `skipped`.
  * `--continue-on-error` finishes the independent jobs but still exits non-zero.
  * Ctrl+C cancels cleanly.

The result has `total`, `created`, `unchanged`, `failed`, `skipped` and per-job `jobs[]` entries with
`index`, `name`, `status`, `result` and `error`.

### inventory

```bash
goodpixel inventory ./GoodPixel.Content/puzzles --recursive --csv ./inventory.csv --json
```

Builds per-package records and summaries by category, difficulty and tag, plus total size. The data comes from
the files themselves; there is no catalog to maintain. The CSV escapes formula-like cells (`=`, `+`, `-`, `@`) so
it is safe to open in spreadsheets. Invalid packages are listed with their errors.

### duplicates

```bash
goodpixel duplicates ./staged --against ./GoodPixel.Content/puzzles --threshold 10 --json
```

Finding kinds:

* `identical-archive`: same SHA-256.
* `uuid`: an error (exit 5) when the bytes differ.
* `identical-artwork`: same canonical RGBA and dimensions.
* `title-category`: normalised title and category match.
* `perceptual`: 9×8 dHash Hamming distance ≤ threshold, for review.

Nothing is deleted. Intentional variants (for example the same art at two difficulties) are only warnings.

### stage

```bash
goodpixel stage ./staged --repo-dir ./GoodPixel.Content --dry-run --json
goodpixel stage ./staged --repo-dir ./GoodPixel.Content --json
```

Copies validated new packages to `puzzles/<category-key>/<title-slug>--<uuid>.goodpixel`. It never commits,
pushes or overwrites. It refuses when:

* The checkout is dirty under `puzzles/`, `withdrawn.json` or `categories.json` (`content.dirty`).
* There are symlinks, or path escapes or paths over 180 characters.
* Existing content is invalid or conflicting.
* A UUID is withdrawn (`content.withdrawn_id`). Revoked puzzles cannot be resurrected.
* A category is not in `categories.json`, if that file exists.
* A path or UUID collides.

A package that is already present with identical bytes reports `already-present`. A dry run reports
`would-stage` for each package.

### submit

```bash
goodpixel submit --repo-dir ./GoodPixel.Content --branch content/2027-01-winter \
  --title "Add 25 winter puzzles" --body "Provenance: ..." --attach-previews --dry-run
```

1. Checks that the `origin` remote is an allow-listed GitHub repository (`--allow-repo`, default
   `phillipfisher/GoodPixel.Content`).
2. Accepts only **new** `puzzles/**/*.goodpixel` files plus `withdrawn.json`. Modified packages are refused
   (`submit.package_modified`). Unrelated changes are left untouched and reported.
3. Validates everything again.
4. Runs `git switch -c`, `git add -- <paths>`, `git commit`, `git push -u` and `gh pr create`.

With `--attach-previews`, submit renders the exact validated new packages to a temporary directory and gives modern GitHub CLI (test `gh pr create --help` for `--attach`) a Markdown solution gallery and up to 50 PNG attachments. The gallery appears directly in the regular PR; images are not committed or included in packages. Dry runs report the planned attachment count without rendering or uploading. Old CLI versions fail before git changes when attachment mode is requested. An upload/PR error may occur after push or partial PR creation, so inspect the branch and PR before retrying. Without attachment support, submit normally and rely on GoodPixel.Content's automated PR review gallery.

It never merges. Authentication uses your existing git credential helper and `gh auth login`. No token is ever
passed on the command line or stored, and command output is redacted.

### check-content

```bash
goodpixel check-content ./GoodPixel.Content --base origin/main --json
```

Validates a whole content-repository checkout. Used by the content repository's CI.

* Every file under `puzzles/` must be a valid package at its canonical path (`content.misplaced`,
  `content.unexpected_file`).
* No symlinks, no UUID conflicts, valid `withdrawn.json` and `categories.json`.
* With `--base`:
  * Published packages may not be modified (`content.package_modified`).
  * Published packages may not be deleted unless withdrawn (`content.package_deleted`).
  * `withdrawn.json` must be append-only (`content.withdrawn_rewritten`).
  * Lists the packages added since the base.

## Error and warning codes

| Prefix | Codes |
|---|---|
| `usage.` | `invalid` (command-line parse error, exit 2) |
| `options.` | `preset_and_custom`, `target_missing`, `size_out_of_range`, `colors_out_of_range`, `invalid_difficulty`, `invalid_mode`, `invalid_fit`, `invalid_dither`, `invalid_crop`, `crop_out_of_bounds`, `invalid_background`, `alpha_threshold`, `invalid_date`, `invalid_id`, `output_conflict`, `output_extension`, `output_missing`, `invalid_variant`, `jobs_out_of_range`, `threshold`, `invalid_base` |
| `metadata.` | `name_missing`, `name_too_long`, `name_invalid`, `category_*`, `tags_missing`, `tags_too_long`, `tags_invalid`, `too_many_tags` |
| `source.` | `not_found`, `invalid_path`, `too_large`, `unreadable`, `animated`, `unsupported`, `corrupt`; warning `orientation_applied` |
| `package.` | Reader failures in snake case, for example `not_a_zip`, `unknown_entry`, `json_duplicate_property`, `png_palette_mismatch`, `unsupported_version` |
| `generate.` | `no_playable_pixels`, `roundtrip_mismatch` |
| `difficulty.` | `strict_mismatch` (error), `mismatch` (warning) |
| `output.` / `io.` | `output.conflict`; `io.not_found`, `io.read_failed`, `io.write_failed`, `io.create_directory`, `io.verify_failed` |
| `batch.` | `not_found`, `too_large`, `malformed_json`, `version_missing`, `unsupported_version`, `unknown_field`, `field_missing`, `invalid_field`, `invalid_default`, `no_puzzles`, `too_many_jobs`, `duplicate_id`, `duplicate_output`, `unsafe_output`, `receipt_in_output`, `receipt_corrupt`, `receipt_version`; warning `receipt_hash_changed` |
| `collection.` | `uuid_conflict` (error), `duplicate_copy`, `already_present` |
| `content.` | `repo_missing`, `not_git`, `dirty`, `symlink`, `path_escape`, `path_too_long`, `path_collision`, `unknown_category`, `withdrawn_id`, `withdrawn_invalid`, `categories_invalid`, `no_puzzles_dir`, `unexpected_file`, `misplaced`, `package_modified`, `package_deleted`, `withdrawn_rewritten`; warnings `withdrawn_missing`, `withdrawn_present` |
| `submit.` | `invalid_branch`, `branch_is_base`, `invalid_title`, `no_allowlist`, `not_github`, `repo_not_allowed`, `nothing_to_submit`, `package_modified`, `validation_failed`; warning `ignored_change` |
| `external.` | `tool_missing`, `git_failed`, `gh_failed` |
| Warnings | `hint.*`, `compat.size_review`, `compat.colors_review`, `pixelart.non_integer_scale`, `preview.scale_raised`, `preview.skipped`, `metadata_style.*`, `duplicates.*`, `inventory.invalid_package` |

## Reproducibility

For a fixed source, options, `--id` and `--date-published`, the output is byte-for-byte identical with the same
toolchain:

* Fixed ZIP entry order and timestamps, and a deterministic palette order.
* The repository's own pinned PNG encoder and DEFLATE.
* Source decoding uses SkiaSharp 4.159.0. Different decoder versions may decode JPEG/WebP slightly differently;
  PNG sources are exact.

This is verified by the tests and by regenerating the samples. The package SHA-256 is computed by the CLI. It is
not the same as the GitHub blob SHA.

## Dependencies and licences

| Package | Licence | Use |
|---|---|---|
| System.CommandLine 3.0.1 | MIT | CLI parsing |
| SkiaSharp 4.159.0 (+ NativeAssets.Linux.NoDependencies) | MIT | Decoding PNG, JPEG, WebP, BMP and GIF sources |
| .NET 11 runtime and libraries | MIT | |

Everything else, including the PNG encoder, ZIP writer, quantiser and validators, is part of this repository.
See `THIRD-PARTY-NOTICES.md`.
