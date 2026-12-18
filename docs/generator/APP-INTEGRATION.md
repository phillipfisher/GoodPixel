# App integration hand-off: Arweave → GitHub content

Official Good Pixel content is moving from Arweave transactions to the public GitHub repository
`GoodPixel.Content` (default `phillipfisher/GoodPixel.Content`, branch `main`; final owner/name to be confirmed).

**Unchanged:** the package format. `.goodpixel` stays an immutable ZIP containing `puzzle.json` and
`puzzle.png`, read by the existing `PuzzlePackageReader`. No signature is added to the ZIP. The five bundled
starter puzzles and all player data stay as they are.

> **Implemented (December 2026).** The app now syncs from `phillipfisher/GoodPixel.Content` and all Arweave code
> has been removed. The authoritative description of the shipped behaviour is [../04-content.md](../04-content.md);
> this file is kept as the original design note. Differences from the plan below: the sync replaced
> `ContentSyncService` in place, the git blob SHA check is mandatory, and backups verify official packages against
> the set of blob SHAs seen in the repository.

## Trust model (what changes)

| Arweave design | GitHub design |
|---|---|
| Signed transactions, whitelisted owner address, data root, gateway never trusted | HTTPS to `api.github.com` / `raw.githubusercontent.com`, one designated repository, protected `main`, PR review, account security |
| Notice transactions (retire/revoke/reinstate with sequence) | `withdrawn.json` entries (same three actions, same monotonic `sequence` semantics) |
| Transaction ID per package | Commit SHA + path per package; package SHA-256 recorded locally |

This is weaker than signature verification: whoever controls the GitHub account or repository controls
content. Mitigations:

* Strict package validation on device (already implemented).
* Pinning to a commit SHA, so one sync reads one consistent snapshot.
* Rejecting packages whose UUID is already known with different bytes.
* Never letting remote content touch personal puzzles.
* Branch protection and two-factor authentication on the account.

Record this in `docs/01-product.md` and `PRIVACY.md`. No user data is sent to GitHub beyond ordinary HTTPS
requests; there are no tokens or accounts.

## Discovery algorithm (per check)

1. `GET https://api.github.com/repos/{owner}/{repo}/commits/main` with header
   `Accept: application/vnd.github.sha` returns the 40-character commit SHA as plain text.
   * Stop early if it equals the last fully processed SHA.
   * Unauthenticated limit: 60 requests per hour per IP. The hourly foreground check uses 1–2 requests.
2. `GET https://api.github.com/repos/{owner}/{repo}/git/trees/{sha}?recursive=1`, accepting
   `application/vnd.github+json`.
   * Cap the response at 8 MB.
   * If `truncated` is true, treat the check as incomplete and do not apply deletions-by-absence (there are
     none anyway).
   * Keep entries where `type == "blob"`, `path` matches `^puzzles/[a-z0-9-]{1,60}/[a-z0-9-]{1,60}--[0-9a-f-]{36}\.goodpixel$`,
     and `size` is at most the existing package byte limit.
   * The UUID in the file name is only a hint. The package's own `puzzle.json` is authoritative.
3. Fetch `withdrawn.json` at the same SHA:
   `https://raw.githubusercontent.com/{owner}/{repo}/{sha}/withdrawn.json`.
   * Cap at 4 MB.
   * Parse strictly; the rules match `GoodPixel.Generator.Content.WithdrawalList`.
   * Ignore entries with `sequence` ≤ the stored sequence for that UUID.
   * Apply new ones with the existing `NoticeReconciler` semantics: retire hides it, revoke deletes the package
     and progress, reinstate restores it.
   * Map `sequence` to `PuzzleNoticeState.Sequence`. Use the commit SHA in place of `TransactionId`; there is no
     block height, so use 0.
4. For each candidate path not yet handled at that blob SHA, and not withdrawn:
   1. Download `https://raw.githubusercontent.com/{owner}/{repo}/{sha}/{path}` through the existing bounded
      HTTP helper (size cap, timeout, no redirects off `raw.githubusercontent.com`).
   2. Optionally check the git blob SHA: `sha1("blob {len}\0" + bytes)` must equal the tree entry's `sha`.
      This is cheap and detects tampering in transit.
   3. Validate with `PuzzlePackageReader`.
   4. Decide by UUID:
      * Unknown UUID: save as an official package (read-only).
      * Same UUID, same bytes: mark handled.
      * Same UUID, different bytes: reject and keep the existing copy (immutability).
      * A UUID that belongs to a personal or bundled puzzle: reject.
5. Mark the commit SHA processed only after every step succeeded. Record the check time as today.

Keep the existing rules unchanged:

* Network policy: Wi-Fi only by default, metadata-only on cellular, manual "Check for New Puzzles Now".
* Download quota and disk-space checks.
* Hourly foreground and launch triggers.
* Backup and restore behaviour for official puzzles: re-download by UUID and path instead of by transaction ID.

**A deleted file is not a revoke.** If a path disappears from the tree, do nothing: keep local copies and
progress. Only `withdrawn.json` changes availability.

## Code changes (suggested)

* `src/GoodPixel.Content`:
  * Add `Network/GitHubContentClient.cs` (commit SHA, tree, raw blob), using `BoundedHttp`.
  * Add `Sync/GitHubContentSyncService.cs`, implementing the algorithm above against the existing
    `IContentStore` and `INetworkPolicy`.
  * Rename `Arweave`-specific fields: `TransactionId` becomes `SourceRevision`/`SourcePath`, and the database
    migration maps old columns.
  * Delete `Crypto/*`, `Transactions/*`, `Protocol/ProtocolTags.cs` and `Network/ArweaveGatewayClients.cs`
    once nothing references them.
* `PublisherConfig` becomes `ContentRepositoryConfig { Owner, Repository, Branch }`. It is a compile-time
  constant; there is no user-entered URL.
* Tests: replace gateway fakes with a fake `HttpMessageHandler` serving a commit, tree, `withdrawn.json` and
  blobs. Reuse the generator's sample packages in `docs/generator/samples/puzzles/` as fixtures. Cover:
  * Truncated tree.
  * Oversized blob.
  * Same-UUID different bytes.
  * Revoke deleting progress.
  * Reinstate.
  * Stale sequence.
  * Deleted path (no effect).
  * Rate-limit `403`/`429` reported as an incomplete check.
* Strings: update the Settings and About texts that mention Arweave (localisation resources).

## Open owner decisions

* Final repository owner/name (organisation "Sour Nerd" vs personal account) and whether to use a GitHub
  organisation with mandatory two-factor authentication.
* Whether to add an optional generated `index.json` later. It is not needed until there are thousands of
  packages, because the Trees API returns up to 100,000 entries per call.
