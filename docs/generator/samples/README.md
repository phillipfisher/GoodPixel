# Generator samples

These are five real generation requests, one per difficulty preset, with the packages and review previews the
CLI produced from them. They demonstrate the generator end to end. They are **not** the app's starter puzzles,
which are unchanged in `assets/puzzles/`.

| Puzzle | Category | Grid | Playable cells | Colours | Bytes | SHA-256 (prefix) |
|---|---|---|---:|---:|---:|---|
| Smiling Sun (beginner) | Sky | 16×16 | 184 | 5 | 754 | `dfadbb2d1279cf63` |
| Little Sailboat (easy) | Ocean | 32×32 | 1024 | 10 | 816 | `a717614e4fd9aa2a` |
| Mushroom Cottage (medium) | Fantasy | 64×64 | 4096 | 24 | 1249 | `79706bfe800f31ac` |
| Hot Air Balloons (hard) | Sky | 128×128 | 16384 | 40 | 2040 | `efee4f8060f44ff1` |
| Mountain Lake Sunset (expert) | Nature | 256×256 | 65536 | 75 | 3851 | `0c65592de3e8d043` |

All five were generated with `--strict-difficulty`, so the computed difficulty equals the requested preset.

## What each sample exercises

* **Smiling Sun:** pixel-art mode on an 8× upscale, with exact colours and transparent corners.
* **Little Sailboat:** auto mode detecting a 6× pixel-art block size.
* **Mushroom Cottage:** photo mode on a gradient illustration.
* **Hot Air Balloons:** photo mode with a centred crop of a 4:3 source.
* **Mountain Lake Sunset:** an explicit crop plus ordered dithering.

## Reproduce

From the repository root:

```bash
# 1. Draw the source art (procedural, deterministic)
dotnet run docs/generator/samples/tools/draw-sample-art.cs

# 2. Generate packages and previews (fixed ids and date, so the bytes are reproducible)
dotnet run --project src/GoodPixel.Generator.Cli -- batch docs/generator/samples/batch.json \
  --output-dir docs/generator/samples/puzzles --preview-dir docs/generator/samples/previews \
  --receipts ./sample.receipts.json

# 3. Check
dotnet run --project src/GoodPixel.Generator.Cli -- validate docs/generator/samples/puzzles --against assets/puzzles
```

Re-running step 2 reports `unchanged` for every job. Because the packages already exist, any byte difference
would be reported as a conflict.

## Rights

All five source images in `art/` are **original works created procedurally** by
[`tools/draw-sample-art.cs`](tools/draw-sample-art.cs), which is part of this repository. No external images,
fonts, photographs, AI image models or third-party assets were used. The artwork, packages and previews are
covered by the repository licence (see `LICENSE`) and may be used as test fixtures and examples.
