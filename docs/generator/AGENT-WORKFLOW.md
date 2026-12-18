# Agent workflow: producing new Good Pixel puzzles

This workflow is for AI agents (or people) who add puzzles to `GoodPixel.Content`. It needs only the
`goodpixel` CLI, `git` and, for the final step, an authenticated `gh`. It never publishes on its own: a human
reviews and merges the regular pull request.

## Ground rules

* **Rights.** Use only artwork you created for this purpose or that is licensed for free, perpetual
  redistribution, including modification. No logos, trademarks, franchise characters, real people, or other
  artists' styles imitated on request. Record provenance (tool, prompt or author, licence) in each job's `notes`
  and in the PR body.
* **All ages.** No violence, scary or adult themes, alcohol or tobacco, politics, religion or personal data.
* **Legibility.** Bold silhouettes, few tiny details, clearly different colours. Prefer pixel art drawn at the
  target size, or large flat shapes.
* **Honesty.** Report only what actually happened. Never claim a puzzle was published unless the merge is
  confirmed, and never claim a PR exists unless `submit` returned its URL.

## Steps

```bash
# 0. Get the content repository (read-only use until the submit step)
git clone https://github.com/phillipfisher/GoodPixel.Content.git content && cd content && git pull --ff-only && cd ..

# 1. Find gaps
goodpixel inventory content/puzzles --recursive --json > inventory.json
#    Look at result.summary.byCategory / byDifficulty / byTag and pick under-represented themes and tiers.

# 2. Create artwork (separately, with authorised tools) into ./art and write ./batch.json
#    (schema: docs/generator/schemas/batch-manifest.schema.json). Use one job per difficulty variant.

# 3. Generate with previews
goodpixel batch batch.json --output-dir staged --preview-dir review --json --non-interactive > batch-report.json
#    Exit 0 = all jobs ok. Otherwise read errors[], fix the job or remove it, and re-run (re-runs are idempotent).

# 4. Validate and check for duplicates against published content
goodpixel validate staged --against content/puzzles --json > validate-report.json
goodpixel duplicates staged --against content/puzzles --json > duplicates-report.json

# 5. Review: open every review/*.solution.png and *.numbered.png. Drop weak puzzles (noisy, unreadable,
#    near-duplicates) by deleting them from ./staged. Check warnings (hint.*, difficulty.mismatch).

# 6. Stage into the checkout (dry run first)
goodpixel stage staged --repo-dir content --dry-run --json
goodpixel stage staged --repo-dir content --json

# 7. Open a regular PR (only when you are authorised: `gh auth status` succeeds and the owner asked for it)
goodpixel submit --repo-dir content --branch content/$(date +%Y-%m-%d)-batch \
  --title "Add N new puzzles" --body "Provenance and review notes ..." --dry-run --json
goodpixel submit --repo-dir content --branch content/$(date +%Y-%m-%d)-batch \
  --title "Add N new puzzles" --body "Provenance and review notes ..." --json
```

How to handle failures:

* Exit 2: fix the options or manifest.
* Exit 3: the image or package is invalid; fix the artwork or settings.
* Exit 5: conflict (UUID, existing file, dirty checkout). Investigate; never force.
* Exit 6: git/gh or authentication failure. Report it and stop.

Do not retry `submit` blindly: check whether the branch or PR already exists. If a recent authenticated gh supports attachments, add `--attach-previews` to both submit invocations to include a package-derived solution gallery inline in the PR. Otherwise submit normally and verify the official content repository’s automatic Publish inline review comment; do not commit PNGs into a content PR.

## Recurring task prompt (copy and paste)

> You maintain puzzle content for Good Pixel, a free, offline, all-ages colour-by-number game.
> Produce **{N=25}** new candidate puzzles following `docs/generator/AGENT-WORKFLOW.md` in the GoodPixel
> repository.
>
> 1. Clone/pull `GoodPixel.Content`, run `goodpixel inventory` and choose themes and tiers that are under-represented.
>    Aim for a mix: roughly 20% beginner, 25% easy, 25% medium, 20% hard, 10% expert.
> 2. Create original artwork you have the rights to share freely, suitable for all ages, with no brands, real
>    people or copyrighted characters. Record provenance for each image in the batch `notes`.
> 3. Write `batch.json` (schema in `docs/generator/schemas/`). Run `goodpixel batch --preview-dir review --json`,
>    then `goodpixel validate --against` and `goodpixel duplicates --against` the content repository.
> 4. Look at every preview. Remove weak, noisy or near-duplicate puzzles and fix failures. Keep only puzzles you
>    would be proud to ship.
> 5. `goodpixel stage --dry-run`, then `goodpixel stage`. If and only if I have authorised publishing for this
>    run, `goodpixel submit` to open a **ready-for-review** PR (never merge).
> 6. Report:
>    * Candidates generated, accepted and rejected, with reasons.
>    * Actual counts per difficulty and category from the JSON results.
>    * All warnings.
>    * The PR URL only if `submit` returned one.
>
>    Do not claim anything you did not verify from command output.

## Useful JSON fields

| Command | Fields |
|---|---|
| batch | `result.created`, `result.unchanged`, `result.failed`, `result.skipped`, `result.jobs[].status`, `result.jobs[].result.actualDifficulty`, `.sha256`, `.output` |
| validate | `result.summary.valid`, `.invalid`; `errors[]` |
| duplicates | `result.groups[].kind`, `.severity`, `.paths` |
| stage | `result.entries[].status` (`staged`, `would-stage`, `already-present`, `rejected`), `.destination`, `.sha256` |
| submit | `result.pullRequestUrl`, `result.commands`, `result.paths` |
