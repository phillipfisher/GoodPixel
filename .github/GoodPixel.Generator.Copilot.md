# GoodPixel.Generator — GitHub Copilot Implementation Instructions

**Status:** Proposed implementation brief for owner approval  
**Product:** Good Pixel  
**Application:** Headless puzzle-generation CLI (Windows, macOS, Linux)  
**Language:** C# / .NET  
**Distribution:** Public GitHub content repository; no Arweave dependency  
**Future consumers:** Good Pixel publisher GUI, Dot/Codex automation, GitHub Actions

## 1. Mission and scope

Build a production-quality command-line program that converts original, rights-cleared artwork into genuine, playable, immutable `.goodpixel` files. It must also validate, inspect, preview and batch-create those files; support a safe GitHub-based staging and review workflow; and be easy for a future human-operated GUI or AI agent such as Dot to integrate.

Good Pixel itself is nearly complete. **Do not rewrite the game.** Inspect the actual Good Pixel solution and reuse its existing file-format, pixel-processing, image encoding, and difficulty-classification implementations. Where necessary, extract portable functionality into shared libraries without changing behavior and add compatibility tests. The existing game's actual package reader is authoritative if it differs from the earlier design brief; report differences in the initial plan. Do not invent a competing file format or change previously published puzzle contents.

The generator is not an AI image-generation service. It receives source images created separately by humans or AI. No image API key, model, subscription, online generation, MCP server, database, or hosted application is required. The normal CLI is entirely usable offline. A GUI and the Dot skill are separate future tasks.

## 2. Copilot execution contract — exactly one approval gate

1. Inspect the existing repository, solution, format implementation, actual starter puzzles, tests, and SDK/dependency versions. Locate reusable code and identify any discrepancy from the spec below.
2. Present one consolidated set of implementation questions and one concrete plan for all work. Resolve only genuinely open issues: repository/project placement, package/tool name, exact content repo owner/name and branch, publishing authorization, confirmed app compatibility limits/classification, and desired defaults where not already defined. Include recommended answers. Confirm the plan once with Phillip.
3. After that single gate, implement **all** agreed phases; build, test, fix, repeat, document and deliver autonomously. No approval per phase. Do not stop after scaffolding or create incomplete placeholders. If an external dependency such as GitHub credentials is unavailable, finish the local CLI and test everything that can be tested; clearly report the blocked live operation and instructions.
4. Make conservative engineering decisions, record assumptions and discrepancies in IMPLEMENTATION-STATUS.md. Do not change the mobile app's experience, publish live content, spend money or expose credentials without explicit authorization. Use a review branch or PR for official content.
5. Deliver real code, actual runnable CLI, tests, documented install instructions, real examples, and a final validation report including actual commands and results.

## 3. Architecture

Prefer adding a portable project to the existing Good Pixel solution, with a reusable library independent of console presentation:

```text
GoodPixel.sln
src/
  GoodPixel.Core/                  # existing: puzzle/difficulty logic
  GoodPixel.Formats/               # existing: ZIP + JSON + PNG contract
  GoodPixel.Imaging/               # existing: image processing
  GoodPixel.Generator/             # public library: requests, results, pipeline
  GoodPixel.Generator.Cli/         # thin command-line adapter
tests/
  GoodPixel.Generator.Tests/
  GoodPixel.Generator.Cli.Tests/
  GoodPixel.Generator.Compatibility.Tests/
docs/
  generator/
```

Use actual existing project names if different. Prefer existing .NET SDK and supported stable dependencies (confirm installed compatible versions); do not require MAUI workloads merely to run the generator. Use SkiaSharp or the existing portable image stack where appropriate, with compatible native assets for Linux/macOS/Windows. Use a maintained command-line parser, source-generated JSON if appropriate, validated options, cancellation, no UI dependency. Produce both a reusable library and an installable .NET tool named `goodpixel` (package ID proposed `GoodPixel.Generator`), plus self-contained executable release artifacts where practical. Support CI invocation with standard dotnet commands without tool installation.

Implement a platform-neutral service, e.g. `IPuzzleGenerator.GenerateAsync(GenerateRequest, CancellationToken)`, compiled into the generator library. Separate image decoding/transform, quantization, metadata normalization, validation/package writing, preview rendering and Git operations. The future GUI should use the library rather than parse console text. Dot can call the CLI using machine-readable output.

## 4. Command interface

Examples are the proposed canonical contract; retain aliases only where useful. Use stable, documented names and flags, helpful `--help` and `--version`, consistent error responses, no color/terminal effects in noninteractive mode.

### 4.1 Generate

```bash
goodpixel generate \
  --source "./art/highland-cow.png" \
  --name "Sunflower Highland Cow" \
  --category "Animals" \
  --tag "cow" --tag "sunflower" --tag "farm" \
  --difficulty expert \
  --output "./output/highland-cow.goodpixel"
```

Required: source image, official title, one category, destination path (or output directory with safe generated filename). Tags may be provided as repeated flags or JSON manifest array; optional, default empty. Optional publication date, defaults UTC generation date; explicit ISO date or UTC instant. Optional UUID for controlled reproducibility; default new UUID; validate format and collisions. No automatically published file.

Preset alternative:

```bash
goodpixel generate --source fox.png --name "Forest Fox" \
  --category Nature --width 96 --height 64 --colors 24 \
  --fit contain --output forest-fox.goodpixel --json
```

Options:
- `--difficulty beginner|easy|medium|hard|expert`: use canonical game presets.
- `--width`, `--height`, `--colors`: custom target dimensions and maximum distinct palette colors. Width and height independent. Both required in custom mode; mutually exclusive with difficulty presets (permitted explicit override only if documented and unambiguous).
- `--fit crop|contain|stretch`: default crop centered to requested aspect ratio; contain uses transparent padding; stretch only explicitly requested. `--crop X,Y,W,H` explicit integer source pixel rectangle after EXIF orientation; optional focus position if useful. Never silently stretch.
- `--mode pixel-art|photo|auto`: pixel-art preserves crisp edges and uses nearest-neighbor where applicable; when exact grid and palette already meet requested limits preserve pixels exactly. Photo uses quality downsampling and deterministic color reduction. Auto must use documented deterministic heuristic; user can always override.
- `--alpha-threshold 128` (proposed default): source partial alpha must be flattened by threshold to transparent/opaque, or explicit `--background #RRGGBB` compositing. Preserve transparency by default. Result alpha exclusively 0 or 255.
- `--dither none|ordered` (none default, optional explicitly requested). Do not introduce speckle noise by default.
- `--seed` only if needed by quantizer, documented stable default.
- `--date-published`, `--id`, `--output`, `--dry-run`, `--json`, `--quiet`, `--non-interactive`, `--strict-difficulty` (optional; fail if actual achieved tier differs).
- `--preview-dir` optional generated review previews, not inside the puzzle ZIP. No silent overwrite. Existing exact result can be reported as unchanged; changed published files require new UUID, never overwrite or reuse old identity.

Return actual width/height, playable count, distinct palette count, computed difficulty, UUID, SHA-256, byte size, warnings and output path. Preset is a request, not a promise: if source has too few unique colors/opaque cells, actual tier may differ. Do not artificially manufacture extra colors to force a tier.

### 4.2 Validate

```bash
goodpixel validate ./output/highland-cow.goodpixel
goodpixel validate ./puzzles --recursive --json --non-interactive
goodpixel validate ./puzzles --recursive --against ./existing-content --json
```

Use the game's actual loader as canonical validator. File/path contents, archive security, image/metadata integrity, compatible dimensions and palette, ID conflicts, actual used colors, computed difficulty. For directory mode, validate files independently, deterministic ordering, aggregated summary, fail CI if any invalid. Check duplicate UUID and exact byte/hash across collection; optionally compare against an existing content directory. Output errors with stable codes, path, field and remediation. No destructive repair; if normalization required generate a new file/UUID explicitly.

### 4.3 Inspect

```bash
goodpixel inspect ./puzzles/cow.goodpixel --json
```

Display metadata, ID/version, title/category/tags, publication date, dimensions, playable count, transparency count, palette in order with each color's index and count, actual tier, file size, SHA-256 and warnings. Validate first. Useful for selecting puzzles and inventory automation.

### 4.4 Preview

```bash
goodpixel preview cow.goodpixel --output ./review/cow.png --scale 8
goodpixel preview cow.goodpixel --variant numbered --output ./review/cow-grid.png --scale 24
```

Generate genuine PNG previews of actual stored solution:
- `solution`: finished original, nearest-neighbor enlarged square pixels.
- `uncolored`: monochrome/neutral image or numbered-neutral silhouette following game's discovery renderer if available, no chroma reveal.
- `numbered`: enlarged empty grid, exact 1-based target number, true square pixels, transparent area omitted; use adequate tile size for large palette labels.
- Optional palette legend saved separately with numbers and hex colors; previews can be shown in PR/CI artifact but never inserted into v1 package.
Respect output size limits and image bounds. No artificial original/preview image synthesis.

### 4.5 Batch generate

```bash
goodpixel batch ./batch.json --output-dir ./staged --preview-dir ./review --json --non-interactive
```

Versioned JSON input, no dependency on network, relative paths resolved against manifest location (not process working directory). Example:

```json
{
  "version": "1.0",
  "defaults": {
    "mode": "pixel-art",
    "fit": "crop",
    "datePublished": "2026-12-18"
  },
  "puzzles": [
    {
      "source": "art/highland-cow.png",
      "name": "Sunflower Highland Cow",
      "category": "Animals",
      "tags": ["cow", "flowers", "farm"],
      "difficulty": "beginner"
    },
    {
      "source": "art/forest-fox.png",
      "name": "Forest Fox",
      "category": "Nature",
      "tags": ["fox", "forest"],
      "width": 128,
      "height": 96,
      "colors": 30
    },
    {
      "source": "art/snowman.png",
      "name": "Winter Snowman",
      "category": "Holidays",
      "tags": ["winter", "snow"],
      "difficulty": "hard"
    }
  ]
}
```

Support explicit per-job output file, ID, preset/custom size, mode, crop, alpha options, dates and provenance notes for review; allow a source to intentionally produce multiple difficulty variants with separate IDs (use explicit jobs). Defaults overridden by job fields. Derive safe deterministic filenames from title + optional difficulty/ID; sanitization must prevent traversal and cross-platform collisions, limit path lengths. Unknown/invalid option fails before writes when feasible. Repeated identical jobs use an external local receipt keyed by source content/options/metadata/UUID and verify existing output hash; no duplicate generation on retries, no silent mutation. Store receipt/report outside the .goodpixel archive and outside the app's official content path if possible. Bounded parallelism (configurable `--jobs`; conservative default), cancellation and atomic temp output. Default fail-fast before publishing; `--continue-on-error` may produce independent successes but still exit nonzero when any failures. 
   
### 4.6 Inventory and duplicate discovery

```bash
goodpixel inventory ./puzzles --recursive --json
goodpixel duplicates ./puzzles --against ./staged --json
```

Produce local inventory records per package; not a manually maintained remote master catalog. Useful to Dot for counting themes, difficulty distribution and spotting missing content. Detect:
- Identical archive SHA-256, duplicate UUID (same bytes = shared identity; different bytes = hard conflict), identical canonical image dimensions+RGBA hash (possible reused art), normalized title/category collision.
- Optional perceptual comparison of downsampled images (pHash/dHash or equivalent documented), flag near duplicates for review; no automatic deletion, do not block intentional variants unless strict policy configured. Test similar and unrelated images.
Provide summary per category, difficulty, tag; file sizes; invalid entries clearly reported. May emit report JSON/CSV suitable for GitHub PR review.

### 4.7 GitHub staging / publishing (proposed integration)

```bash
goodpixel stage ./staged --repo-dir ./GoodPixel.Content --dry-run --json
goodpixel stage ./staged --repo-dir ./GoodPixel.Content --json
```

`stage` validates all candidates and existing content; proposes or copies immutable puzzle packages into a local checkout under the controlled official `puzzles/` directory, organized by normalized category subdirectory. Does **not** commit, push, merge or publish by default. Refuse dirty/colliding destination writes unless explicitly safe; never alter existing puzzle bytes. Refuse unknown category/path escapes, revoked ID resurrection, symlinks escaping root, duplicate IDs, invalid content. Report staged paths and hashes.

Prefer existing Git/GitHub CLI or repository tooling for PR workflow, invoked without shell interpolation and with standard secure authentication. Optional `submit` command or documented script (choose at initial plan gate) creates a named review branch, commits *only* intended validated paths, opens a draft/pending-review PR; only on explicit command with authorized credentials and repo allowlist. Never merge automatically in v1. Support `--dry-run` before changes; avoid unrelated working tree changes. Do not require an embedded PAT, app secret, custom server or privileged account. Never pass secrets in command-line arguments, log credentials, or store them in generated package, receipt or config. 
   
**Important:** Updating the mobile game's Arweave download implementation to discover GitHub content is a separate integration; this generator brief must not assume the nearly completed app already supports GitHub. Provide an integration handoff describing expected public URL/branch, discovery and withdrawal semantics, but don't rewrite app networking here unless explicitly included in approved scope. No blockchain publishing.

## 5. Canonical .goodpixel format (v1)

Use the actual game format implementation, not a new schema. As specified in the original Good Pixel instructions, an immutable ZIP package contains exactly:
   
```text
manifest.json
puzzle.json
images/original.png
```

`manifest.json`:
```json
{
  "formatVersion": "1.0",
  "puzzleId": "550e8400-e29b-41d4-a716-446655440000"
}
```

`puzzle.json`:
```json
{
  "name": "Sunflower Highland Cow",
  "category": "Animals",
  "tags": ["cow", "sunflower", "farm"],
  "datePublished": "2026-12-18T00:00:00Z",
  "palette": ["#291D17", "#7C4830", "#BC854D", "#E9BE72", "#E9DCC0"]
}
```

Illustrative palette only; actual palette must match original.png exactly.
- ZIP standard compression, UTF-8 JSON; 3 required exact paths, no progress, original source photo, preview, EXIF, signatures, passwords, encrypted entries or proprietary serialization. No embedded author signing keys. Official origin is established by trusted GitHub distribution, separately from package validation.
- UUID unique. Package bytes/palette order immutable once created; correctness, progress and backups bind to identity/hash. Corrections use a new UUID. Accept earlier date-only fixture and ISO UTC dates.
- Palette is ordered list of unique exact 8-bit sRGB RGB colors formatted as `#RRGGBB` (number = 1-based array index). Every opaque PNG pixel belongs to palette; every palette entry is used. PNG single image lossless, one image pixel = one gameplay cell, alpha 0 or 255 only. Transparent pixels are nonplayable. No unused colors, duplicate colors, partial alpha, source metadata, animation.
- Dimensions and difficulty computed from actual image, not duplicated as stored metadata. Width and height independent, format open-ended; client memory/decoder safety limits must be enforced and configurable without redesigning schema.
- Prefer indexed PNG when lossless and fits ≤256 entries including transparency; RGBA/RGB PNG if needed. Do not introduce lossy encoding or transformations on roundtrip. Compare decoded exact color bytes. Retain existing game PNG requirements. Validate produced package through game reader before committing. 
- Store creation receipts, provenance/rights notes, visual review reports outside the immutable package. No personal or sensitive photos published. No content with unknown rights published automatically. 
   
## 6. Difficulty and imaging rules

Initial five presets from original product spec (actual shared game implementation authoritative, confirm at gate):
   
| Preset | Target width × height | Requested maximum colors |
|---|---:|---:|
| Beginner | 16 × 16 | 5 |
| Easy | 32 × 32 | 12 |
| Medium | 64 × 64 | 24 |
| Hard | 128 × 128 | 40 |
| Expert | 256 × 256 | 75 |

Advanced/custom support at least 256×256 and 100 colors, and rectangular images. Format has no hard-coded limits; agree runtime safety bounds compatible with installed mobile app (e.g., 4096 per dimension, 4M total pixels and at least 100 color support, rather than unbounded allocations). Never publish a puzzle larger than the supported game configuration without explicit compatibility review.

Derived difficulty is from actual playable pixels N and unique used opaque colors K, via existing shared game code. Original draft classifier: Beginner N≤256 and K≤8; else Easy N≤1024 and K≤15; else Medium N≤4096 and K≤30; else Hard N≤16384 and K≤50; else Expert. Do not add a stored difficulty field or bypass actual classification. Return requested and actual separately.

Image pipeline:
1. Validate source type and size before decode; use portable maintained codecs. Minimum PNG/JPEG; WebP if supported reliably. Document HEIC/other codec limitations, no shelling out to unknown binaries. Reject animated files by default unless explicitly extracting a declared frame. Respect source orientation; strip EXIF/location/private metadata.
2. Crop/fit into target grid with deterministic scaling. Pixel artwork: preserve input grid if target and palette match, nearest-neighbor for pixel-art resizing. For photos/illustrations use quality downsample and stable quantization (existing algorithm preferred); unless explicitly requested, no dithering. Handle transparent edges to avoid halos.
3. Reduce colors to requested max, merge identical quantized RGBs, exclude transparent from palette. Deterministically order palette using canonical game logic; if generator-only ordering needed, document stable rule with deterministic tiebreak. Exactly map all playable pixels. Validate no empty playable images.
4. Optimize for legible artwork and enjoyable puzzles: recognizable silhouettes, clearly separated colors, avoid random isolated tiny regions when possible while respecting original style. Report isolated-cell proportion, near-identical palette colors, dominant-color share, transparency and effective size as informational review hints. Do not prohibit intentional detail; thresholds are warnings unless explicitly configured. No automatic image-content moderation or copyright certainty claimed.
5. Write package to temp path, validate roundtrip and checksum, atomic rename. No raw source image in package or external uploads. Require no network for generation.
6. Reproducibility: given fixed source/options, ID/date, deterministic image operations and pinned encoder, make same logical output and repeatable archive bytes on the same supported toolchain (fixed entry order and timestamps). Report any cross-platform encoder variance and actual SHA-256; don't promise identical compressed bytes across unrelated encoder versions. 

## 7. GitHub content repository contract

Recommended separate public repo `GoodPixel.Content` (owner/name determined at initial approval), dedicated protected publication branch (default `main`), and GitHub PR review:
   
```text
GoodPixel.Content/
  puzzles/
    animals/
      sunflower-highland-cow--<uuid>.goodpixel
    nature/
    holidays/
  withdrawn.json
  README.md
  .github/workflows/validate-content.yml
```

No separately maintained catalog initially. Game can recursively discover package blobs through Git Trees API and download the exact committed revision. Category/title/tags remain in each file; folder path only organization. Consider automatic generated index in future only if discovery/traffic requires it. Initial proposed external withdrawal list (confirm with game integration) records versioned UUID actions retire/revoke/reinstate and monotonic sequence or equivalent documented state. Deletion of a file alone should not be interpreted as revoke, since offline clients may still have a copy; avoid relying on accidental deletion. Maintain previous withdrawal rules, prohibit bypass by reimporting same revoked official UUID. Do not implement Arweave or native transaction signatures here. No independent signature inside ZIP. Trust HTTPS + designated GitHub repo, pinned revision/hash, protected branches and account security; not equivalent to Arweave signature guarantees.

GitHub Actions CI validates every changed package plus cross-collection ID conflicts using pinned compatible CLI (no installing untrusted PR code or invoking workflow with privileged secrets against untrusted changes). Build and test CLI on Windows/macOS/Linux; actions must be read-only by default; attach review report and optional previews. PR reviewer sees actual artwork and metadata, validates rights and all-age suitability before merging. Initial pipeline does not upload raw source photos or user data. Package SHA-256 computed by CLI and recorded in reports; GitHub file blob SHA is not same as SHA-256 package hash. No live publishing in tests.

## 8. Agent-compatible command contract

This CLI must be predictable for future Dot/Codex use.
- All mutating commands support `--dry-run` where appropriate, `--non-interactive` never prompts, and `--json` emits precisely one JSON result to stdout; logs and progress go to stderr. Human output by default. No ANSI in piped output. Machine-format schema version and documented stable properties. Use stable exit codes on all OSes.
- Sample generation success:
   
```json
{
  "schemaVersion": "1.0",
  "command": "generate",
  "success": true,
  "result": {
    "puzzleId": "550e8400-e29b-41d4-a716-446655440000",
    "name": "Sunflower Highland Cow",
    "output": "output/cow.goodpixel",
    "requestedDifficulty": "beginner",
    "actualDifficulty": "beginner",
    "width": 16,
    "height": 16,
    "playablePixels": 256,
    "colors": 5,
    "sha256": "<actual lowercase hex>",
    "fileSizeBytes": 0
  },
  "warnings": [],
  "errors": []
}
```

Numbers illustrative only; actual successful output must be nonzero and verified. Failure JSON includes stable error codes, field, path and explanation, no secret/private data. Recommended exit codes: 0 success, 1 unexpected runtime failure, 2 invalid CLI/manifest options, 3 validation failure, 4 IO/encoding/resource failure, 5 duplicate/conflict, 6 external Git/GitHub/auth failure, 130 cancelled when supported. Choose exact mapping and document.
- All commands accept paths with spaces, Unicode names, cross-platform path separators; never interpolate untrusted names into shell commands. Safe sanitized filenames cannot escape allowed directories.
- Use idempotent, rerunnable batch jobs and stage operations. Keep results and diagnostics available for review. Do not assume Dot can use a particular image generation tool or has access to GitHub credentials. 
- Include a concise `docs/generator/AGENT-WORKFLOW.md` describing art sourcing requirements; review, generation, validation, preview, inventory/duplicates, stage, draft PR; a ready-to-use recurring-task prompt. Do not install a ChatGPT skill or create an MCP server as part of the generator.

Example agent flow:
1. Inspect actual existing puzzle inventory for gaps.
2. Create original, rights-cleared artwork separately using available authorized image tools; record provenance for review.
3. Write batch JSON for 25 candidate puzzles (number adjustable by user), varied themes and tiers.
4. Run batch generation, validate, check duplicate ID/artwork, inspect outputs and review previews; fix failures or omit weak puzzles.
5. Stage only validated packages and submit PR; approval/merge performed by human by default.
6. Report generated/accepted/rejected candidates, actual counts per tier, warnings and PR link only when truly created. Never falsely claim publication.

## 9. Implementation phases (no further approval gates)

1. **Discovery and compatibility:** Inspect app/package reader; verify five fixtures (16×16/8, 32×32/12, 64×64/18, 96×96/24, 160×160/32). Set SDK and shared-library boundaries. Produce regression tests proving generator output is actually playable by existing engine.
2. **Core generator:** Image decode/crop/scale/quantize, metadata, deterministic palette, immutable ZIP, safety guards, atomic output and canonical validation.
3. **CLI:** Implement generate, validate, inspect, preview with help/JSON/error contracts. Provide preview images of actual test artwork and correct numeric grids.
4. **Bulk processing:** Batch JSON, bounded parallelism, inventory, duplicate detection, receipt/idempotency, summary reports.
5. **GitHub workflow:** Local stage, independent GitHub Actions validation workflow template, optional explicitly authorized PR submit pathway, game integration handoff. No real uploads required to test.
6. **Build, QA, documentation:** CI on supported OS/architecture combinations, installable .NET tool plus executable where feasible, agent instructions, fix bugs, final report. Complete all independently after owner gate.

## 10. Mandatory test matrix

| Area | Minimum acceptance |
|---|---|
| Existing app compatibility | Load all 5 original starter files via real shared reader; create files via generator and load with real app engine; sample paint/correct pixel and completion. No format drift. |
| Generation | Exact target dims, rectangular inputs, presets/custom, distinct palette ≤ requested, transparency valid, original source metadata absent, deterministic shape/colors/IDs under fixed input, correct palette indices. |
| Pixel art | Already compatible image preserves exact target pixels; nearest-neighbor edges crisp; no accidental smoothing; no default dither. |
| Photos/crop | EXIF rotation, center/explicit crop, contain/transparent padding, explicit stretch, partial alpha normalization, all-transparent failure, huge/invalid sources bounded. |
| Validation/security | Valid indexed/RGBA PNG; color mismatch, unused/duplicate palette entry, malformed UUID/date, duplicate JSON props, unsupported version, unknown ZIP entries, path traversal, duplicates, zip bomb/oversized PNG, animation, partial alpha, corrupted ZIP or PNG, same ID different bytes. |
| Atomicity | Read-only directory, no space failure (simulate), cancellation while writing, existing output conflicts, temp file clean-up, no modifications to source or prior output. |
| Batch | Relative paths, defaults/overrides, conflicting filenames, multiple difficulties, bounded jobs, repeat idempotency, invalid manifest, partial failure nonzero, JSON report. |
| Inventory | Real counts per category/tier, duplicate IDs/exact art and distinct IDs; optional perceptual warning tested for similar vs unrelated. |
| Preview | Correct original colors, nearest-neighbor, numbered cells use correct 1-based index, transparent excluded, no changes to source. |
| CLI | Help/version, stable JSON stdout and stderr separation, exit codes, noninteractive no prompts, malformed options, paths with spaces/Unicode, repeated calls. |
| GitHub staging | Dry-run zero changes, path traversal and symlink rejection, no accidental overwrite/dirty mutation, only intended staged files; mock/local Git for PR workflow and auth failure. No unauthorized live merges. |
| Cross-platform | Build/test on Windows, macOS, Linux where environments available, no MAUI requirement for CLI; output loads on actual game; install tool/release smoke. |
| Performance | Batch representative set (25+ mixed sizes) with documented memory/time, no unbounded decoded image buffers, cancellation, 256×256 100-color output. |

## 11. Definition of done and deliverables

- Real portable C# generator library, working CLI and documented CLI reference (examples matching tested commands).
- Validated .goodpixel output interoperable with the game, not a screenshot or mock.
- Five sample generation requests (one each difficulty); actual generated puzzles from rights-cleared fixture artwork, with previews; do not replace existing five starter packages.
- Machine-readable batch/CLI schemas, local staging workflow and GitHub Actions validation template; integration note explaining transition away from Arweave without changing file format.
- Unit, integration, CLI, compatibility and security tests. CI plus actual test/build commands and results; clearly distinguish unexecuted platforms or external credentials. No sample credentials.
- Install/install-tool, build, usage and future GUI/agent instructions; dependency licenses and sample asset rights notes.
- IMPLEMENTATION-STATUS.md with final assumptions, actual successes/failures, verification gaps, performance evidence and next steps.

**Out of scope:** mobile UI redesign, AI model/API integration, host/service, MCP server, permanent blockchain storage, app-store publishing, auto-merging content, Dot skill installation, GUI, social or account infrastructure. Keep the generator useful without any of these.

### Source reference

Original Good Pixel project brief: GoodPixel-Copilot-Instructions.zip, especially docs/03-format.md (immutable ZIP/JSON/PNG), docs/01-product.md (presets/classification), and docs/05-architecture.md (shared processing). Use current code to verify any implementation difference. This generator proposal updates the *distribution* direction to GitHub, not the immutable package contract.
