# 04 — Official content delivery (GitHub)

Official puzzles are plain `.goodpixel` packages (see [03-format.md](03-format.md)) stored in the public GitHub
repository **`phillipfisher/GoodPixel.Content`**, branch `main`. There is no app server, no catalog service, no
account, no token and no wallet. The repository location is a compile-time constant
(`GoodPixel.Content.Sync.OfficialContent.Repository`); nothing user-supplied, restored or downloaded can change it.

Packages are produced by the `goodpixel` generator and land in the content repository through reviewed pull
requests; see [generator/README.md](generator/README.md) and the repository template in
`generator/content-repo-template/`. Arweave was abandoned in December 2026 and all of its code was removed.

## Repository contract

```text
puzzles/<category>/<slug>--<uuid>.goodpixel   immutable once merged
withdrawn.json                                 append-only retire/revoke/reinstate list
categories.json                                generator-side metadata (ignored by the app)
```

* Only paths matching `^puzzles/[a-z0-9-]{1,60}/[a-z0-9-]{1,60}--<lowercase uuid>\.goodpixel$` are considered.
  Everything else is ignored. The UUID in the file name must equal the package's `puzzle.json` id.
* `withdrawn.json` (`version` `"1.0"`, max 4 MB) is parsed strictly by
  `GoodPixel.Formats.Content.WithdrawalDocument`, the same parser the generator uses. Entries have a strictly
  increasing positive `sequence`, a lowercase `puzzleId`, an `action` (`retire`, `revoke`, `reinstate`), a
  `date` and an optional `reason`. Unknown fields, duplicates or a BOM reject the whole file.

## Trust model

The trust anchor is the GitHub account and repository, not a signature. Whoever controls the repository controls
official content. Mitigations:

* Two-factor authentication on the owner account and branch protection on `main` (required `validate-content`
  check, pull-request review). These are owner responsibilities.
* Each check reads one immutable snapshot: everything is fetched at the head **commit SHA**, never at a moving
  branch name.
* Every downloaded file must hash to the git blob SHA-1 listed for it in that commit's tree
  (`sha1("blob <len>\0" + bytes)`), which detects truncation or tampering in transit.
* Every package is then validated strictly on device (`PuzzlePackageReader`: ZIP structure, JSON schema,
  PNG decode, limits) before it is stored read-only.
* Immutability: a package whose UUID is already present locally with different bytes is rejected and the local
  copy is kept. Remote content never replaces or affects personal or bundled puzzles.
* Only HTTPS to `api.github.com` and `raw.githubusercontent.com`, bounded sizes and timeouts; responses that
  were redirected off-host or off HTTPS are rejected (where the platform handler reports the final URI; the
  blob hash check protects integrity regardless).

## Check algorithm (`ContentSyncService`)

1. **Gates** (no network request if any fails): content enabled, device online, automatic checks enabled (for
   automatic triggers), Wi-Fi for automatic checks. A manual "Check for New Puzzles Now" on cellular runs
   **metadata-only**: it reads the commit, tree and `withdrawn.json`, applies withdrawals and records known
   packages, but downloads no packages.
2. `GET api.github.com/repos/{owner}/{repo}/commits/{branch}` with `Accept: application/vnd.github.sha`. If the
   SHA equals the last fully processed revision, the check is complete (one API request).
3. `GET api.github.com/repos/{owner}/{repo}/git/trees/{sha}?recursive=1` (max 8 MB). A truncated listing is
   processed but reported as incomplete.
4. `withdrawn.json` from `raw.githubusercontent.com/{owner}/{repo}/{sha}/withdrawn.json` if listed (absent =
   empty). Invalid content stops the check with `InvalidWithdrawalList` and changes nothing.
5. Withdrawals are reconciled (below). Every candidate blob SHA is recorded as a **known official blob** (used
   to verify backups).
6. Each candidate, in path order, unless its blob was already handled or its UUID is withdrawn: size check,
   quota check, download at the commit SHA, blob hash check, package validation, file-name/UUID check, collision
   check, then atomic save as an official read-only package.
7. The revision is recorded as processed only if the listing was complete, nothing failed and nothing was
   deferred (cellular, quota). Otherwise the next check redoes the remaining work; handled blobs are never
   downloaded twice. Transfer and blob-hash failures are retried; invalid packages, path mismatches and
   collisions are recorded once and not retried.

**A file deleted from the repository is not a withdrawal.** Local copies and progress are kept. Only
`withdrawn.json` changes availability.

### Withdrawals

Per puzzle, the highest `sequence` wins; at an equal sequence the more severe action wins
(revoke > retire > reinstate). A stored state is never regressed by a lower sequence (for example after a
force-push), and a revocation that was interrupted is re-applied on the next check.

* **Retire** — hidden from Discover; artwork already started stays in My Artwork and can be finished.
* **Revoke** — the package, thumbnail and progress are deleted and the puzzle disappears everywhere.
* **Reinstate** — availability is restored; a revoked package is downloaded again on the next check.

Withdrawals only ever apply to official puzzles, never to personal or bundled ones.

## Scheduling, limits and network policy

* Automatic checks: at launch when due and about hourly while in the foreground; plus manual checks from
  Settings → Storage & Downloads. No background work is promised.
* Unauthenticated GitHub API access allows 60 requests per hour per IP address. A check costs one API request
  when nothing changed and two when it did; raw downloads do not count. HTTP 403/429 is reported as
  `RateLimited` and the check is retried later.
* Default download quota 500 MB for official downloads (bundled, personal and progress data are not counted);
  packages over the quota are deferred, never evicting existing content.
* The tree API returns up to 100,000 entries per call, enough for the foreseeable catalog.

## Backups

Official packages in a `.goodpixelbackup` are restored as official only if their git blob SHA is in the set of
blobs this device has seen listed in the content repository (`OfficialCatalogVerifier`). Before reading a
backup the app runs a best-effort manual check so a fresh device learns the current listing. Revoked puzzles
are never restored. When the listing is unavailable (offline), official items are skipped; personal puzzles and
progress still restore.

## Privacy

Requests carry no account, token, identifier, library contents or personal data; the User-Agent is
`GoodPixel/<version>`. GitHub sees ordinary connection metadata such as the IP address. See
[../PRIVACY.md](../PRIVACY.md).

## Tests

`tests/GoodPixel.Content.Tests` uses an in-memory GitHub (`FakeGitHub`) serving commits, trees, raw files and
forced status codes. It covers the happy path and fast path, new commits, truncated listings, oversized files,
blob-hash mismatch and retry, invalid packages, file-name/UUID mismatch, ignored non-canonical paths, collisions,
retire/revoke/reinstate, stale sequences, deleted paths, rate limiting and outages per request, metadata-only
cellular checks, quota deferral, gating with zero requests, and git blob hash vectors.
