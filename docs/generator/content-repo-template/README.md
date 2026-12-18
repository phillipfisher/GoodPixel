# GoodPixel.Content

Official puzzle packages for **Good Pixel**, the free, offline, all-ages colour-by-number game.

This repository is the publication channel. The game discovers packages from the protected `main` branch at a
pinned commit, downloads them over HTTPS, and validates every package with its own strict reader before
importing it. There is no server, catalog, account or tracking.

## Layout

```text
puzzles/
  <category-key>/
    <title-slug>--<uuid>.goodpixel   immutable puzzle package (ZIP + puzzle.json + puzzle.png)
withdrawn.json                       append-only retire / revoke / reinstate list
categories.json                      allowed categories (optional; enforced by staging and CI)
.github/workflows/validate-content.yml
```

* Category, title and tags live **inside** each package; the folder is only organisation. Folder and file names are
  derived by the generator (`goodpixel stage`) and checked by CI (`content.misplaced`).
* Packages are **immutable**. Never edit, rename or replace a published file. To fix a puzzle, publish a new package
  with a new UUID and retire the old one.
* **Deleting a file is not a withdrawal.** Offline players may keep copies. Use `withdrawn.json`.

## withdrawn.json

```json
{
  "version": "1.0",
  "entries": [
    { "sequence": 1, "puzzleId": "5a0d6b8e-6f1c-4b52-9c1e-0b7a1d2e3f01", "action": "retire", "date": "2027-01-04", "reason": "Replaced by a clearer version" }
  ]
}
```

| Field | Rule |
|---|---|
| `sequence` | Positive integer, strictly increasing. Entries are append-only (CI: `content.withdrawn_rewritten`). |
| `puzzleId` | Lowercase UUID of the package. |
| `action` | `retire`: stop offering it; players keep it and their progress. `revoke`: remove it from devices (rights, safety or legal problems). `reinstate`: undo the latest retire/revoke. |
| `date` | `YYYY-MM-DD` or ISO 8601 UTC instant. |
| `reason` | Optional, short, public. Never include personal data. |

The latest entry (highest sequence) for a UUID decides its state. A withdrawn UUID can never be re-staged.
A package file may be deleted only after its UUID is retired or revoked.

## Adding puzzles

Use the `goodpixel` CLI from the generator repository (see its `docs/generator/README.md` and `AGENT-WORKFLOW.md`):

```bash
goodpixel batch ./batch.json --output-dir ./staged --preview-dir ./review
goodpixel validate ./staged --against ./GoodPixel.Content/puzzles
goodpixel duplicates ./staged --against ./GoodPixel.Content/puzzles
goodpixel stage ./staged --repo-dir ./GoodPixel.Content --dry-run
goodpixel stage ./staged --repo-dir ./GoodPixel.Content
goodpixel submit --repo-dir ./GoodPixel.Content --branch content/2027-01-winter --title "Add winter puzzles"
```

`submit` opens a **ready-for-review** pull request and never merges.

## Review checklist (human reviewer)

- [ ] CI passed; open the `content-review` artifact and look at every solution and numbered preview.
- [ ] Artwork is original or properly licensed for free redistribution, and provenance is recorded in the PR.
- [ ] Suitable for all ages; no logos, trademarks, real people or private information.
- [ ] Title, category and tags are accurate and spelled correctly.
- [ ] Puzzle is enjoyable: recognisable silhouette, colours distinguishable, few isolated single cells.

## Repository settings

- Protect `main`: require pull requests, one approving review, the `Validate content` check, and linear history;
  disallow force pushes and deletions.
- Actions: "Read repository contents" as the default workflow permission; require approval for first-time contributors.
- Do not add secrets. CI needs none.
