# Arweave content: implementation notes

> **Superseded (December 2026):** the owner has abandoned Arweave. Official content is moving to a public GitHub content repository produced by the `goodpixel` generator; see `.github/GoodPixel.Generator.Copilot.md`, `docs/generator/README.md` and `docs/generator/APP-INTEGRATION.md`. This document is kept because the app's Arweave sync code still exists (disabled, no publisher configured) until the GitHub integration replaces it.


This document describes what `src/GoodPixel.Content` actually verifies. It also covers how the owner publishes official
puzzles and where the test vectors come from. docs/04-arweave.md is the authoritative protocol. This file records the
implementation choices made within it.

## Status: disabled until a publisher address exists

No publisher wallet exists yet. The app ships with remote content **disabled**:

- `src/GoodPixel.Content/Sync/PublisherConfig.cs` → `OfficialPublisher.OwnerAddress` is `null`.
- With a null or empty address, `PublisherConfig.IsConfigured` is `false`, and `ContentSyncService.SyncAsync` returns
  `SyncStatus.NotConfigured` **without any network I/O**. A test asserts that zero HTTP requests are made.

To enable official content, set `OfficialPublisher.OwnerAddress` to the 43-character base64url wallet address (see the
walkthrough below) and rebuild. The constructor rejects anything that is not 43 strict base64url characters decoding to 32
bytes.

## What is verified (never trusting gateway claims)

GraphQL search results are *discovery hints only*. They supply candidate transaction IDs and their tags. Each candidate
then goes through the following steps, and only after all of them is anything stored or applied:

1. **Raw envelope.** `GET {gateway}/tx/{id}` returns the transaction JSON. It is parsed strictly by
   `ArweaveTransactionParser` and must meet these rules:
   - Size is ≤ 256 KiB.
   - `format` must be 2.
   - All fields use canonical base64url, and decimals are canonical.
   - The owner (the RSA modulus) is 256–1024 bytes.
   - The signature is the same length as the owner.
   - `last_tx` is 0, 32 or 48 bytes. `target` and `data_root` are 0 or 32 bytes.
   - There are ≤ 128 tags with ≤ 4096 total tag bytes.
   - `data_size` is 0 exactly when `data_root` is empty.

   Bundled ANS-104 data items are excluded. GraphQL filters with `bundledIn: null`, and a data-item ID does not produce a
   valid format-2 envelope.
2. **Transaction ID.** `id == base64url(SHA-256(signature))`, and it must equal the ID that was requested.
3. **Owner whitelist.** `address = base64url(SHA-256(owner modulus))` must equal the configured address.
4. **Signature.** RSA-PSS with SHA-256, MGF1-SHA-256 and e = 65537 is checked over the Arweave deep hash (SHA-384) of
   `["2", owner, target, quantity, reward, last_tx, [[tagName, tagValue]…], data_size, data_root]`.
   - The salt length is auto-detected per RFC 8017 §9.1.2. arweave-js on Node signs with the maximum salt (478 bytes for
     RSA-4096); WebCrypto and wallets use 32.
   - The platform RSA verifier is tried first for salt 32. Otherwise `RsaPssVerifier` performs EMSA-PSS-VERIFY with
     `BigInteger.ModPow`.
   - Rejected cases: signature ≥ n, wrong lengths, a trailer other than 0xBC, nonzero leftmost bits, a bad PS/0x01
     separator, an even modulus, and a modulus with a leading zero byte.
5. **Protocol tags**, read as exact UTF-8 bytes from the signed tags. Each must appear exactly once:

   | Tag | Value |
   |---|---|
   | `App-Name` | `GoodPixel` |
   | `GoodPixel-Protocol` | `1` |
   | `GoodPixel-Type` | `Puzzle`, `Withdraw` or `Reinstate` |
   | `Content-Type` | `application/zip` for `Puzzle`, `application/json` for notices |
   | `GoodPixel-Puzzle-Id` | canonical lowercase UUID |
6. **Confirmations.** `GET {gateway}/tx/{id}/status` must return the same `(block_height, block_indep_hash)` from at least
   two gateways, or from every gateway if fewer than two are configured.
   - The tip is the minimum `/info` height across the responding gateways.
   - confirmations = tip − height + 1, and must be **≥ 10**.
   - If the gateways disagree, the result is `ConfirmationUnavailable`. If the transaction is pending or not found, the
     result is `InsufficientConfirmations` (reported as `PendingConfirmation`), and the transaction is retried on the next
     check.
7. **Payload.** `GET {gateway}/raw/{id}` is bounded by min(`data_size`, limit). The limit is
   `FormatLimits.MaxPackageBytes` for packages and 16 KiB for notices.
   - The byte count must equal the signed `data_size`.
   - `ArweaveMerkle.ComputeDataRoot` recomputes the Arweave Merkle root (arweave-js chunking: 256 KiB chunks, with the last
     two chunks rebalanced when the remainder would be under 32 KiB), and it must equal the signed `data_root`.
   - If the size or root does not match, the next gateway is tried.
8. **Content.**
   - **Puzzles:** `PuzzlePackageReader.Read` must succeed (full format validation). The package UUID must equal
     `GoodPixel-Puzzle-Id`, and if the `GoodPixel-Package-Sha256` tag is present, the package SHA-256 must equal it.
   - **Notices:** the JSON is parsed strictly. Its `puzzleId` must equal the tag, and its action must match the type:
     `retire`/`revoke` require `Withdraw` and `reinstate` requires `Reinstate`.

All requests use HTTPS only. Each request has a timeout, honours cancellation, and is limited both by `Content-Length` and
by the bytes actually read. GraphQL responses are capped at 2 MiB per page and 100 pages per gateway. No user data is ever
sent.

### Implementation additions within docs/04

These choices were not spelled out in docs/04:

- **Optional tag `GoodPixel-Package-Sha256`** (puzzles only; 64 lowercase hex characters). It is signed, so it lets the
  app detect a duplicate or same-UUID collision without downloading.
- **Optional notice fields** `packageSha256` and `packageTxId`. If they are present and differ from the local official
  package, a retire or reinstate notice is ignored (`NoticeTargetMismatch`). A **revoke always applies** (fail closed).
- **Notice JSON:**

  ```json
  {"version":"1.0","puzzleId":"<uuid>","action":"retire|revoke|reinstate","sequence":<1..2^53-1>}
  ```

  - Strict JSON: duplicate or unknown members are rejected, the major version must be 1, and the maximum size is 16 KiB.

## Notices and sequence rules (`NoticeReconciler`, pure and deterministic)

- Sequences are **per puzzle UUID**. The highest sequence wins, and lower sequences are `Stale`.
- **Gaps are allowed.** Gateways index late and out of order, and the signature is what authorizes a notice, not
  contiguity.
- At an equal sequence, a different transaction with a *more restrictive* action wins (revoke > retire > reinstate). An
  equally restrictive one is a `Duplicate`, and a less restrictive one is `ConflictLost`.
- **Retire:** hidden from Discover, not downloaded; existing packages and progress are kept.
- **Revoke:** the package **and that puzzle's progress** are deleted (`IContentStore.DeletePackageAndProgressAsync`), and
  the puzzle is never downloaded while revoked. A revoked puzzle that still has a package or progress is revoked again on
  every check (self-healing after an interruption).
- **Reinstate:** available again. It is re-downloaded if missing, and play starts fresh after a revoke.
- **Personal** (user-created) puzzles never receive any action.
- Persist order: effects, then state, then the "handled" mark. An interrupted check re-applies idempotently.

## Network policy (`INetworkPolicy`)

| Situation | Behaviour |
|---|---|
| Not configured / offline | No I/O (`NotConfigured` / `Offline`) |
| Automatic check, automatic downloads disabled | No I/O (`AutomaticChecksDisabled`) |
| Automatic check on cellular, cellular disallowed | No I/O (`WifiRequired`) |
| **Manual** check on cellular, cellular disallowed | Metadata only. Notices are fully processed (revokes delete). New puzzles are counted as `NewPuzzles` and `DeferredForWifi`, and no payload is downloaded. |
| Manual check, automatic downloads disabled | Full check |
| Insufficient storage (`HasSpaceForAsync`) | Notices processed; the package is `DeferredForQuota` |

Transactions are marked handled (never re-fetched) only when the outcome is final: stored, duplicate, collision,
signed-invalid content, signed oversize, signed invalid tags, or a processed notice. Network, envelope, confirmation and
policy deferrals are retried on the next check. Every check re-walks the full owner history, so late-indexed or reordered
transactions are picked up. `ContentCheckBackoff.NextDelay` provides bounded exponential backoff with jitter for the host
scheduler.

## Limitations

- A thin client cannot verify consensus. Confirmations rely on agreement between independent gateways, and a reorg deeper
  than 10 blocks is not handled.
- Gateways can withhold results. Fallback across several gateways mitigates this, but a suppressed notice might not be
  seen.
- Only native format-2 RSA (PS256) transactions are accepted. Bundles (ANS-104) and other key types fail closed.

## Publishing walkthrough (owner)

1. **Create the wallet offline.** On an air-gapped or disconnected machine with Node.js:

   ```
   npm install arweave@1.15.7      (do this while online, then disconnect)
   node -e "const A=require('arweave');const a=A.init({});a.wallets.generate().then(async k=>{require('fs').writeFileSync('goodpixel-wallet.json',JSON.stringify(k));console.log(await a.wallets.jwkToAddress(k))})"
   ```

   - The script prints the **address** (43 characters). The address is public; the JWK file is the secret.
   - Keep `goodpixel-wallet.json` offline and backed up. Never commit it or put it in the app.
2. **Fund the address** with AR (only the address is needed for this).
3. **Upload a puzzle** as a *native* format-2 transaction. Do not use bundlers, Turbo or ArDrive's bundled upload; those
   create ANS-104 data items, which the app rejects.

   ```js
   // publish-puzzle.mjs  (node publish-puzzle.mjs wallet.json beginner.goodpixel <puzzle-uuid>)
   import Arweave from "arweave"; import fs from "fs";
   const [,, walletPath, file, uuid] = process.argv;
   const ar = Arweave.init({ host: "arweave.net", port: 443, protocol: "https" });
   const key = JSON.parse(fs.readFileSync(walletPath));
   const tx = await ar.createTransaction({ data: fs.readFileSync(file) }, key);
   for (const [n, v] of [["App-Name","GoodPixel"],["GoodPixel-Protocol","1"],["GoodPixel-Type","Puzzle"],
                         ["Content-Type","application/zip"],["GoodPixel-Puzzle-Id",uuid]]) tx.addTag(n, v);
   // optional: tx.addTag("GoodPixel-Package-Sha256", sha256HexLowercaseOfFile);
   await ar.transactions.sign(tx, key);
   const up = await ar.transactions.getUploader(tx);
   while (!up.isComplete) await up.uploadChunk();
   console.log(tx.id);
   ```

   - `GoodPixel-Puzzle-Id` must equal the package manifest UUID.
   - Validate the package with the app's format tooling before uploading. Uploads are permanent.
4. **Post notices** the same way, with data
   `{"version":"1.0","puzzleId":"<uuid>","action":"retire","sequence":1}`. Use these tags:
   - `Content-Type=application/json` and `GoodPixel-Puzzle-Id=<uuid>`.
   - `GoodPixel-Type=Withdraw` for `retire`/`revoke`, or `GoodPixel-Type=Reinstate` for `reinstate`.
   - Use a higher `sequence` for each later notice about the same puzzle, and keep a log of the sequences used.
5. **Configure the app:** set `OfficialPublisher.OwnerAddress` in `src/GoodPixel.Content/Sync/PublisherConfig.cs` to the
   address and rebuild. Transactions appear after 10 confirmations (about 20 minutes).
6. Optional live smoke check: query `https://arweave.net/graphql` for the owner, using the same query as
   `ArweaveGraphQlClient.Query`.

## Test vector provenance (`tests/GoodPixel.Content.Tests`)

- **Real mainnet format-2 transactions** were fetched from `https://arweave.net/tx/{id}` and `/raw/{id}`. They are stored
  in `Fixtures/` as `.tx.json` + `.data`, and arweave-js `transactions.verify` returned `true` for both:
  - `iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo` (398 bytes)
  - `YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw`

  Both have owner `wvzPvbiqAE1Bh80qTcQMuW552nAovnBGqNtiKXNMzCE` and were found with `Fixtures/reference-scripts/fetch-mainnet-fixtures.mjs`.
- **Deep hash, Merkle roots and the signature data** of the real transactions were generated with **arweave-js 1.15.7**
  (`reference-scripts/generate-vectors.mjs`) and hardcoded in `CryptoVectorTests`. The Merkle sizes tested are 0, 1,
  32 KiB, 256 KiB ± 1, 256 KiB + 32 KiB − 1 (rebalance), 2 × 256 KiB ± 1, 3,158,073 bytes and 5 MiB, all using the
  pattern `byte[i] = (i*31+7) % 251`.
- **arweave-js-signed protocol fixtures** (`arjs-puzzle.tx.json` = the `beginner.goodpixel` package, and
  `arjs-notice.*` = a retire notice) were produced by `reference-scripts/generate-signed-fixtures.mjs`. That script uses
  an **ephemeral wallet whose private key was never written to disk**; only its address is kept (`arjs-owner.txt`). They
  exercise the maximum salt (478).
- **In-test RSA-4096 keys** sign transactions with salt 32 (BCL), the maximum salt, and salt 0 (test-side
  EMSA-PSS-ENCODE plus the private operation). These are used for end-to-end `ContentSyncService` scenarios against an
  offline fake gateway (`Fakes.cs`).

The tests never access the network.

Run them with:

```
dotnet test --project tests\GoodPixel.Content.Tests\GoodPixel.Content.Tests.csproj
```
