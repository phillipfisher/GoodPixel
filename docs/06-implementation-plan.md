# 06 — Autonomous delivery plan and acceptance criteria

> **Historical plan.** Items about Arweave (publisher address, transactions, gateways, confirmations) are superseded: official content now comes from the GitHub repository `phillipfisher/GoodPixel.Content` as described in [04-content.md](04-content.md). Do not implement them.

The following is a suggested implementation sequence, not a collection of owner approval gates. Ask only the initial consolidated questions and plan approval. After approval continue across each phase, fixing failures before accumulating debt, until definition of done. Use repository status log; if an external prerequisite prevents one action, complete unrelated implementation/test work. Do not create empty stub screens, fake data paths, mocked production crypto, or TODOs instead of implementable features. Tests run on actual code; a test failure requires diagnosis, fixes and rerun. Keep a living traceability list mapping requirements to code/tests/evidence.

## Initial one-time gate
Read all docs and references, inspect repo/environment, verify supported current .NET MAUI/SkiaSharp and SDKs, report concrete plan, estimated complexity and risks. Ask one consolidated set of genuinely needed questions with sensible defaults, e.g.:
- public Arweave publisher wallet address and direct transaction account type; confirm version tags/confirmation and cellular-manual-check policy; never ask for private key.
- target bundle/application IDs (owner's personal namespace), platform minimums, SDK baseline and physical devices/CI/Mac/Xcode availability; initial distribution only build vs submission authorized.
- any unresolved ambiguity: initial 5 bundled puzzles vs more rights-cleared content; personal import auto naming, icon concept default; confirm proposed technical defaults (difficulty algorithm, safety limits, backup extension, keep local settings vs apply backup settings, revocation semantics) without reasking decisions already confirmed.
- identify any external credentials requiring secure CI or platform tooling; do not store in repo. Propose offline config if publisher address unavailable.
Present one complete plan for explicit approval. Then no other planned approvals or questions. Document defaults not challenged.

## Phase 0 — Repo foundation and proof of feasibility
- Create .NET solution/projects, CI independent core test runner, package version pins, style, SDK/workload docs; preserve assets and spec. Establish logging with no private information or network analytics.
- Build minimal MAUI+SkiaSharp rendering spike on iOS and Android release-capable targets. Demonstrate 256x256/100-color grid, pinch focal-point stability, pan vs hold vs tap, palette pagination, orientation and release/AOT viability. Profile and fix before scaling. If no iOS build host available, implement cross-platform project and CI Mac job with commands; explicitly label unexecuted.
- Establish shared render/gesture/input architecture. Acceptance: actual engine tests, reproducible app build on available platforms, evidence for performance/limitations.

## Phase 1 — Core and formats
- Real puzzle loader/validator, immutable package store, palette/target/progress decoding; derived difficulty and counts; paint state and gesture math. Crop/quantization and exports reside outside UI. Build format docs with machine-readable examples, test fixtures, manifest validation.
- Validate bundled five packages. Test PNG indexed/RGBA exact roundtrip, date-only compatibility, malformed/large data and transparency. No app-level signature. Acceptance: all engine and format tests green; five packages valid and classified correctly; complete/restart behavior deterministic.

## Phase 2 — Persistence and application shell
- MAUI branding, navigational hierarchy, localization resources, responsive light/dark themes; local catalog/search/sort/filter; library UI and thumbnails derived from actual stored puzzles. First launch offline uses bundled assets. Real progress store with atomic checkpoint and autosave, quota accounting, settings sync, app lifecycle saves. 
- My Artwork long-press menus and confirmation; source-specific delete; completed view. Acceptance: reopen/resume pixel for pixel, correct/wrong/uncolored state, palette/viewport restore, 60-second dirty timer; no app-level overall Play progress bar; crashes recover prior complete generation; no private data loss on failed saves.

## Phase 3 — Complete gameplay and celebration
- Implement every gesture, selected-color highlights, incorrect display, locked correct pixels, optional Smart Fill, 2x5 palette and settings page with dots+small gear, adaptive landscape/tablet. Native sound/haptic implementation and no focus interference. Completion animation with accessibility fallbacks, native save PNG/share.
- Acceptance: real 16x16 through 256x256 sessions, rapid stroke without missed cells, correct/no-op/mistake feedback, independent toggles; manual palette selection, checkmark persistence; app rotation, low-zoom visibility and screen-reader functionality. Verify no audio interruption with external audio on both platforms if available.

## Phase 4 — Photo creation, file import/export and storage
- On-device photo selection, square crop, difficulty presets/advanced controls/live preview, exact quantization, save new immutable puzzle, native .goodpixel share/open. Include My Creations management, storage breakdown/quota, Clear Completed, delete downloads with retained progress, explicit confirmations and free-space reporting.
- Backup/restore portable ZIP with staged merge, validation and progress best version; privacy-local. Acceptance: input large/rotated photos, no network, preview counts correct, no photo metadata retained; exported package opens offline on another platform; backups roundtrip identical, conflicts and low disk recover safely.

## Phase 5 — Arweave verified content

> Superseded (December 2026): Arweave was abandoned; official content comes from a GitHub repository. See docs/04-content.md.
- Actual gateway search, native transaction verification including signed data root, whitelisted address, confirmation checks, pagination, dedup, retries, multi-gateway fallback, signed withdrawals/reinstatements. Configure public address legitimately or explicit disabled state; no remote catalog or separate signing.
- Automatic download and network policy, check-now UI, last successful check, stop at quota, no eviction. Acceptance: tests using cryptographically genuine fixtures, reject fake/tampered packages/events; no unauthorized official content; signed notices applied; no dependency on publisher app or server. When no valid publisher data supplied, run fixtures and report live smoke blocked, not fake.

## Phase 6 — Polish, release validation, and handoff
- Reconcile each route with design board and written behavior; run app in supported orientations/themes/text sizes; verify localization, ownership rights, permissions, storage and backup, crash/removal states, high contrast and reduced motion. Improve visual polish, no mockups in runtime UI. Release assets, docs, privacy disclosures, versioning and store checklists. 
- Build Release Android APK/AAB and iOS simulator/device archive with available correct tooling and signing; do not publish. Test clean install, upgrade and rollback. Review package dependencies/licensing. Run all automated suites and integration tests repeatedly after fixes. 
- Finish IMPLEMENTATION-STATUS.md, release artifacts/build scripts and report all tests including unavailable device/credential checks, issue severity and follow-up. No claim of completion if material requirements unimplemented; clearly separate implemented/verified, implemented/unverified, blocked and out of scope.

## Test matrix (minimum)
| Area | Cases & expected results |
|---|---|
| Starter packages | Five unique IDs/load; 16²/8, 32²/12, 64²/18, 96²/24, 160²/32; all used palette matches actual pixels; respective computed difficulty. |
| Engine | Correct lock; incorrect full-alpha storage 50% render/number; change wrong; correct wrong; correct immutable; empty/transparent; repeated no-op; Smart Fill on/off tap and long drag; all counts per color and global accurate; completion once; reset. |
| Touch | Quick tap release, touch outside, slop before 250ms pan, hold then drag initial cell, fast diagonal/supercover, pinch cancel, zoom anchor, rotation, background, native cancellation and palette scroll isolation. |
| Render | True pixel nearest neighbor, readable contrasting numbers, grid threshold, selected highlights including mistakes, no highlight on locked, transparent ignored, 100-color paging, 2x5 portrait, small gear/dots and hidden quick settings, no overall Play bar. |
| Save/resume | Fake clock 60-second dirty autosave, no writes when idle, Back, background, completion, app killed at each commit step, retry low-space, concurrent save, restart/delete during pending save, full loss limited to uncommitted changes. |
| Package | Exact v1 paths/JSON/version, date-only/UTC, transparent indexed/RGBA PNG, rectangular, unique palette, invalid CRC/JSON/palette/alpha, path traversal/duplicates/encrypted ZIP, oversize/dimension bomb, unsupported major, same UUID different hash; no mutation. |
| Import/export | Native picker/cancel/limited permission, rotated EXIF/HEIC, huge source bounded, square crop pinch, five presets/advanced, async preview stale/cancel, lossless generated palette, private metadata absent; share/receive .goodpixel, completed PNG no grid/watermark. |
| Library | Offline launch, new grayscale/partial/complete thumbnails, search by title category tags, case/partial match, combined filters and deterministic sort, progress percentage only list, recently played, empty state, gestures on card. |
| Feedback | Correct vs wrong distinct, rate-limit rapid paints, no feedback on locked/no-op, independent toggles across relaunch, platform no-interrupt audio with podcast ongoing, respect system reduced motion and device silent/haptic limits. |
| Storage | Correct breakdown, quota boundary, no automatic eviction, manual removal confirm/estimate, retain progress, local imports excluded, clear completed removes progress + records, original preserved, low disk and restart. |
| Backup | Export/read across both platforms, valid immutable packages and state, best correct-count merge/tie recent, UUID collision, invalid hash/truncated ZIP/oversize, interrupted restore rollback, preserve local progress and verified revocation, no upload. |
| Network | Owner spoof, bad signature, valid signature but wrong root/bytes/tags, tx ID/size mismatch, unauthorized content, format unsupported, confirmations, page cursor interrupted, retries and fallback, dedupe, collisions, networking disabled/cellular policy, offline-first. |
| Lifecycle notices | Retire excludes Discover but started playable; revoke disables all views/active play; reinstate newer, replay/conflict/ordering, offline then reconnect, restored notices cannot bypass trust. |
| Accessibility | Large text, voice labels, contrast numbers/swatches, accessible long-press alternatives, no color-only progress, reduced motion, light/dark/system, phone/tablet and landscape. |
| Security/privacy | No wallet secret, no third-party trackers/ads, no personal network traffic, no hidden uploads, minimal permissions, safe sharing, no sensitive logs, malformed input limits. |
| Performance | 256x256 100-color 30min paint/zoom, palette scrolling, 1000+ local records, memory stable; capture frame/input latency and device specs. |
| Release | Real Debug/Release builds, simulator/emulator/device as available, clean install/upgrade, signed build only with valid owner credentials, docs reproducible. |

## Definition of done
All committed v1 features actually implemented and wired, no placeholders, project builds and tests green on available targets, cross-platform behavior validated as much as environment allows, core tests run in CI, startup bundled functionality available without internet, no privacy/monetization violations, all known high-severity defects addressed. Any unmet external device/live publisher/signing prerequisites are explicitly identified and exact verification steps given; do not mark unrun checks as passed. 
