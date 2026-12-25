# Implementation status

_Last updated: 2026-12-19. Owner gate decisions were recorded on 2026-12-15 (see "Gate decisions" below)._

Legend:
- ✅ implemented and verified, by automated tests and/or the Android emulator.
- 🟡 implemented but not verified on that platform or environment.
- ⛔ blocked by an external prerequisite.
- ➖ out of scope by specification.

## Windows desktop (WinUI 3)
Windows x64/ARM64 support is built from the shared app project (see [docs/WINDOWS.md](docs/WINDOWS.md)). ✅ Verified: Windows and Android builds, x64/ARM64 unpackaged publish, x64 MSIX build, x64 exe starts and idles, all test projects including the new `DesktopInputTests`. 🟡 Not verified: interactive play with mouse/touch/trackpad, file dialogs, audio, MSIX install, ARM64 execution, high-DPI, largest-puzzle performance, and the `windows.yml` workflow (not yet dispatched). The iOS target was not rebuilt on this Windows host.

## Environment actually used
- Windows 11, .NET SDK 11.0.101, MAUI 11.0.20, SkiaSharp 4.159.0, JDK 21.
- Android emulator `Medium_Phone`: Android 17 / API 37, x86_64, 1080×2400, software GPU (`-gpu swiftshader_indirect`).
- No Mac, iOS simulator, or physical iPhone, iPad or Android device was available to the agent.

## Automated tests
Run with the command in `docs/BUILD.md`. On 2026-12-16: **267 passed, 0 failed.** On 2026-12-19, after the switch to GitHub content: Core 48, Formats 50, Imaging 39, Storage 24, Content 35, Generator 126 + 16 + 8 — **346 passed, 0 failed** (Windows).

| Project | Tests | Covers |
|---|---:|---|
| GoodPixel.Core.Tests | 55 | Paint engine (correct/wrong/locked/transparent/no-op/Smart Fill/strokes/completion/reset, find unsolved), gesture arbitration (tap, slop, 250 ms hold, pinch cancel, triple-tap), supercover lines, viewport geometry (incl. focus on cell), library query/sort/filter policy, feedback rate limiting (incl. backwards clock), overflow-safe monotonic clock, tone synth |
| GoodPixel.Formats.Tests | 54 | `.goodpixel` v1 read/write, JSON validation, PNG codec (indexed/RGBA, exact round trip, alpha rules, streamed integer upscale), ZIP safety (traversal, duplicates, encryption, bombs, size limits), progress state |
| GoodPixel.Imaging.Tests | 39 | Crop, resample, quantization (deterministic, ≤100 colours, lossless palette), puzzle generation, thumbnails (grayscale unstarted / partial / complete), PNG export without grid (512 px max edge) |
| GoodPixel.Storage.Tests | 24 | Atomic progress generations and crash recovery, 60 s autosave with a fake clock, library catalog, imports/duplicates/conflicts, quota, clear-completed, backup export/restore merge (best correct count, tie → most recent), official items restored only when listed in the content repository, rollback, official content store (revoke/reinstate bookkeeping) |
| GoodPixel.Generator.Tests | 126 | Brief §10 matrix: presets, pixel-art/photo modes, crop/fit, quantization determinism, metadata rules, hints, previews, batch manifests/receipts/resume/conflicts, inventory, duplicates, staging, submit (fake gh), content checks against real temp git repos, performance |
| GoodPixel.Generator.Cli.Tests | 16 | Exit codes 0/2/3/5, one JSON envelope per command, diagnostics on stderr only, check-content |
| GoodPixel.Generator.Compatibility.Tests | 8 | Generated packages for all five presets read by the game reader and played to completion on PaintBoard; starter packages validate; byte-identical read/write round trip |
| GoodPixel.Content.Tests | 35 | GitHub sync against an in-memory GitHub: download + fast path, new commits, truncated tree, oversized files, git blob hash mismatch and retry, invalid package, file-name/UUID mismatch, non-canonical paths ignored, UUID collisions, retire/revoke/reinstate, stale sequences, deleted paths (no effect), personal puzzles untouched, rate limit/outage per request, off-host redirects, metadata-only cellular, quota deferral, gates make zero requests, git blob vectors |

## Feature status
| Area | Status | Evidence / notes |
|---|---|---|
| Bundled five starter puzzles; offline first launch | ✅ | Loaded and classified (Beginner → Expert); Discover works fully offline |
| Discover: search, category chips, difficulty dots, sort, adaptive grid, thumbnails | ✅ | Emulator vs `design/approved/discover.png`; LibraryQuery tests |
| Play: tap, pan, hold-to-paint stroke, pinch zoom, nearest-neighbour pixels, low-zoom grid/number hiding, highlights, wrong colour at 50%, locked correct cells | ✅ | Emulator (adb motion events); engine and gesture tests |
| Palette: 2×5 pages, finger-following snap paging (native CarouselView; Android settles slow drags to the nearest page), small gear + dots, Quick Settings (Sound/Haptics/Smart Fill), inset per-colour progress, no overall progress | ✅ | Emulator: 10, 12 and 32 colour puzzles |
| Landscape layout (palette on the side) | ✅ | Emulator rotation vs `boards/dark-and-landscape.png` |
| Autosave / resume (Back, background, 60 s, completion) | ✅ | Survives force-stop and reinstall on the emulator; storage tests |
| Completion screen, Save to Photos, Share PNG | ✅ Android / 🟡 iOS | Android MediaStore save (no permission) and share sheet verified |
| My Artwork: All/In Progress/Completed, sort, real %, partial thumbnails, card menu, delete confirm | ✅ | Emulator vs `boards/artwork-and-completion.png` |
| Create from photo: system picker, EXIF orientation, crop, 5 presets, advanced resolution/colours, live preview, optional title, create → Play | ✅ Android / 🟡 iOS | Emulator; HEIC fallback via platform decoder is implemented but not exercised (the emulator has no HEIC sample) |
| Import/open `.goodpixel` (picker, VIEW intent warm/cold, duplicate, invalid) | ✅ Android / 🟡 iOS | iOS document types and scene URL handling compile only |
| Settings: appearance (light/dark/system), gameplay, accessibility (high-contrast grid preview), about, format, licenses, privacy | ✅ | Emulator vs boards, light and dark |
| Downloads & Content page (status, last check, Check for New Puzzles Now) | ✅ library / 🟡 app | Strings and status mapping updated for GitHub; Android build passes. Not yet re-checked on the emulator after the switch |
| Manage Storage: breakdown, quota picker, Clear completed, remove downloads, My Creations (share/delete) | ✅ | Emulator |
| Backup export (`.goodpixelbackup`) and restore review/merge with optional settings | ✅ | Emulator round trip; manifest SHA-256 verified; storage tests |
| Sound and haptics without interrupting other audio | 🟡 | Android SoundPool with `USAGE_GAME` and no audio focus; iOS `Ambient` + `MixWithOthers`. Not tested with a podcast playing on a real device |
| Reduced motion, system text size, screen-reader labels | 🟡 | Implemented (semantic labels on controls, system reduced-motion respected). TalkBack/VoiceOver walk-through not performed |
| Official content from GitHub (`phillipfisher/GoodPixel.Content`: discovery, blob-hash verification, downloads, withdrawals) | ✅ | Content tests above. Live smoke test on 2026-12-19 against the real repository: all 10 published puzzles downloaded, matched their git blob SHAs and validated, 0 failures. Enabled in the app by default; verified on the Android emulator: a fresh launch downloads them and they appear in Discover with their categories and difficulties. See `docs/04-content.md` |
| Android Release APK/AAB (R8, trimmed) | ✅ | Built; installed over Debug keeping data; smoke-tested Play/Settings/backup. Signed with the debug keystore only |
| iOS build | 🟡 | `net11.0-ios` simulator Debug and `ios-arm64` Release compile, trim and link managed code on Windows with 0 warnings. No `.app`/`.ipa` without a Mac. CI macOS job added |
| CI (GitHub Actions) | ✅ | `.github/workflows/ci.yml`: library tests, generator on ubuntu/windows/macos, Android Release APK+AAB, and the iOS Debug simulator build on the hosted `xcode-27` image all pass (run 50341536068, 2026-12-18) |
| Privacy policy, notices, build docs | ✅ | `PRIVACY.md`, `THIRD-PARTY-NOTICES.md`, `docs/BUILD.md`; the in-app Privacy and Licenses pages match, except that the in-app Privacy page doesn't describe shared family players yet |

## Content pipeline: GitHub hosting and the `goodpixel` generator (2026-12-18)
Official puzzles are hosted in the public GitHub content repository `phillipfisher/GoodPixel.Content` (owner decision 2026-12-18). The brief is `.github/GoodPixel.Generator.Copilot.md`, and the full reference is `docs/generator/README.md`. The owner was unavailable, so every decision below is an agent assumption for review.

| Area | Status | Evidence / notes |
|---|---|---|
| `src/GoodPixel.Generator` library + `src/GoodPixel.Generator.Cli` (.NET tool `GoodPixel.Generator`, command `goodpixel`) | ✅ | Packages are written through the game's own `GoodPixel.Formats` writer and validated with the game's reader before an atomic write. Pixel-art mode is lossless; photo mode area-averages and quantizes. Output is deterministic and reproducible from the same inputs. |
| Commands: generate, validate, inspect, preview, batch, inventory (`--csv`), duplicates, stage, submit, check-content | ✅ | Smoke tested on Windows with the debug exe and with the packed tool installed via `dotnet tool install --tool-path`. Every command supports `--json` stable envelopes and documented exit codes (0 ok, 1 internal, 2 usage, 3 validation, 4 I/O, 5 content/conflict, 130 cancelled). |
| Batch manifests + receipts (resume, idempotent reruns, conflict detection) | ✅ | 30-puzzle batch across all five presets: 0.55 s; rerun is a no-op with the same IDs. Single 256×256/100-colour generate: 0.37 s (Windows, Release tool). A UTF-8 BOM in the manifest is accepted. |
| Content repo contract (`puzzles/<category>/<uuid>.goodpixel`, `categories.json`, append-only `withdrawn.json`) + `check-content` for PR CI | ✅ | Tested end to end in a throwaway local git repo: stage, then `check-content --base`, then `submit --dry-run`. Modifying or deleting a published package fails with exit 5. |
| `submit` (branch, commit, draft PR via `gh`) | 🟡 | Dry run verified only. The agent did not create a live repository or PR. It allows only `--allow-repo` (default `phillipfisher/GoodPixel.Content`), opens draft PRs only and never merges. |
| Content repo template + CI (`docs/generator/content-repo-template/`) | 🟡 | `check-content` passes on the template. The GitHub Actions workflow itself has not run, because the repository does not exist yet. |
| Samples (`docs/generator/samples/`) | ✅ | Five original procedural artworks, five packages (one per difficulty) and 20 previews. Rebuilt byte-for-byte from `batch.json`. |
| Generator CI (`.github/workflows/ci.yml` job `generator`) | ✅ | ubuntu, windows and macos matrix: tests, pack, tool install and smoke. All three passed on GitHub Actions run 50243384644 (2026-12-18). |
| App GitHub content discovery | ✅ (2026-12-19) | The app reads the commit-pinned tree, verifies git blob SHAs, validates packages, and applies `withdrawn.json` (parsed by the shared `GoodPixel.Formats.Content.WithdrawalDocument`, also used by the generator). `PRIVACY.md` and the in-app privacy/format texts updated. See `docs/04-content.md` |

Assumptions made without the owner (please confirm):
- The generator lives in this repository. The tool package ID is `GoodPixel.Generator`; the library's is `GoodPixel.Generator.Library`.
- The content repository is `phillipfisher/GoodPixel.Content`, branch `main`. Change it with `--repo` / `--allow-repo` if it moves to a Sour Nerd organisation.
- Auto mode chooses pixel-art when alpha is binary and there are ≤ 256 colours, otherwise photo.
- The default `datePublished` is today (UTC). Receipts are stored next to the manifest. HEIC sources are unsupported; convert them to PNG or JPEG first.
- Withdrawals are append-only entries in `withdrawn.json` (format: `docs/generator/schemas/withdrawn.schema.json`). Published files are never edited or deleted.

Gaps:
- The content repository exists and the app reads it live; `submit` against it and the repository's own Actions run have not been exercised by the agent.
- macOS and Linux are verified only through the CI matrix, not run locally.
- The game's ZIP reader accepts trailing bytes after the archive (pre-existing leniency, seen during tamper testing). The content check still flags any modified package via git.
## Gate decisions (owner, 2026-12-15)
App ID `com.phillipfisher.goodpixel`; iOS 15+, Android API 26+; five bundled cow puzzles only; optional creation title (owner-approved deviation); default difficulty thresholds and limits; `.goodpixelbackup` (restore also accepts `.zip`); restore-settings checkbox on by default; revoke also deletes progress; metadata-only over cellular; icon concept 1; no support contact or policy URL yet; commits to `main`.

## Owner feedback after delivery (2026-12-16)
- Selected-colour highlight uses one uniform darker grey for every remaining target cell (replaces the two-shade checker that `docs/01-product.md` allowed).
- Sound reported silent on the Android emulator. Verified on the emulator: SoundPool players start on each paint, STREAM_MUSIC is at max on the speaker, and ringer mode is normal, so the silence is host/emulator audio output, not the app. Hardening: the low mistake tone now carries harmonics so small phone speakers reproduce it; the clip cache moved to `sounds-v2` so updated tones replace the old ones. Audible output still needs checking on a physical device.
- Palette paging follows the finger and snaps to the nearest page (or the next page on a flick), like iPhone home-screen pages. Implemented as a native `CarouselView`; on Android a listener also settles slow drags. Verified on the Android emulator, including rotation; iOS compile-checked only.
- Fixed garbled characters in the storage list separator ("•").
- App ID changed to `com.sournerd.goodpixel` (publishing under Sour Nerd, 2026-12-17); iOS document type IDs followed it. Reverted to `com.phillipfisher.goodpixel` on 2026-12-18 (owner decision); document type IDs are now `com.phillipfisher.goodpixel.puzzle` / `.backup`.
- First run on a physical iPhone (iPhone 17, iOS 27.2.1, Debug, free provisioning) crashed at launch: `SceneDelegate.WillConnect` iterated `UrlContexts`, which iOS passes as nil on a normal launch. Fixed by null-guarding it (and `OpenUrl`). Confirmed running on the device.
- iOS edge-swipe back gesture disabled (owner decision 2026-12-17): back is only the toolbar back button and Android's system back. Done by turning off the navigation controller's `InteractivePopGestureRecognizer` and, on iOS 26+, the full-screen `InteractiveContentPopGestureRecognizer` in `App.CreateWindow` (iOS only). Compile-checked; awaiting the owner's device check.
- Long-press reset fixed (owner feedback 2026-12-17): long-press now uses MAUI's native `LongPressGestureRecognizer` (reliable on iOS touch; cancels on scroll movement) instead of the pointer timer. Started puzzles on Discover also get the Continue/View Artwork, Restart, Delete menu (unstarted ones just open); My Artwork keeps the long-press plus its visible '...' button. Verified on the Android emulator: long-press -> Restart -> confirm -> 0%.
- Export Puzzle added to the long-press menu (owner request 2026-12-18): Discover and My Artwork menus share the puzzle's stored `.goodpixel` (copied under a friendly file name, puzzle only, no progress) via the system share sheet; unstarted puzzles now get a Play / Export Puzzle menu instead of opening directly. My Creations uses the same export code. Verified on the Android emulator (share sheet shows `Aurora over the Pines.goodpixel`).
- Save to Photos / Share were slow (owner feedback 2026-12-19): the export upscaled to a 4096 px edge and ran a max-compression managed PNG encode of up to 16M pixels. The export is now at most a 512 px edge (owner decision; largest integer nearest-neighbour scale, 1x for larger art). `PngEncoder.EncodeScaled` streams the enlarged rows without materialising them, and the completion page pre-encodes once on appear and reuses the bytes for both buttons.
- Discover category chips now scroll horizontally, freely, with no snapping (owner feedback 2026-12-19). The search/chips/sort header moved out of `CollectionView.Header`, where the horizontal ScrollView was measured to its full content width. Verified on the Android emulator with 8 categories.
- Easier to spot numbers (owner request 2026-12-18): unfilled cells on the play board are 25% lighter than the thumbnail neutral grey, and the selected-colour highlight is 25% darker. Thumbnails are unchanged.
- Sound and haptics went permanently silent mid-puzzle until the app was killed (owner bug 2026-12-18, iOS). Cause: `SystemClock.Now` computed `timestamp * TicksPerSecond / Frequency`; with the nanosecond timestamps of iOS/Android this overflows after about 15 minutes of device uptime, so the monotonic clock jumped back about 30 minutes. The feedback rate limiter then treated every event as too soon until the clock caught up, which only a fresh process reset. The 60 s autosave timer was affected the same way. The conversion is now overflow-safe, and the limiter ignores a backwards clock. Regression tests cover both.
- Palette progress bars showed as empty white tracks after resuming or rotating until the tile was tapped (owner bug 2026-12-19, iOS). The fill width was set from `SizeChanged` as a layout request, which the native carousel cell did not re-lay out. The bar is now `ColorProgressBar`, a `GraphicsView` that draws track and fill from its current bounds at draw time, so no relayout is needed. Verified on the Android emulator (resume, landscape, back to portrait); the iOS build compiles, and the owner should confirm on a device.
- Find a pixel (owner request 2026-12-18; a deliberate exception to "no hints"): a quick triple-tap on a palette colour selects it, zooms the board until numbers are legible and centres on an unfilled pixel of that colour, with a fading pulsed ring. Repeating the triple-tap moves to the next unfilled pixel in reading order, wrapping around. Instant (no zoom animation) when Reduce Motion is on; screen readers hear an announcement. Core: `PaintBoard.FindUnsolved`, `Viewport.FocusOn`, `TapCounter` (unit-tested). Verified on the Android emulator.
- Prevent In-Game Deletes (owner request 2026-12-24): Restart, Delete, Clear completed artwork and Start over ask for the Family PIN when a parent has protected the player in Good Family. The buttons stay visible, and one PIN allows one action. Uses Good.Frame and Good.Family.* 0.1.0-preview.3; games on older packages ignore the setting.

## Known deviations from the design boards (written spec wins)
- Accessibility rows are informational (no chevrons) because they reflect system settings.
- Restore review shows a single "Progress to merge" count rather than separate completed and in-progress counts.
- Restored creations sort first in My Artwork because their added date is the restore time.
- On Android, the photo picker may show the OS multi-select UI, which needs a "Done" tap.

## External blockers and owner follow-up
1. **Content repository security.** `phillipfisher/GoodPixel.Content` is now the trust anchor for official content (there is no signature). Keep two-factor authentication on the account and protect `main` (required `validate-content` check, PR review, no force-push). Unauthenticated GitHub API access allows 60 requests/hour per IP; a check costs 1–2.
2. **iOS on a Mac with Xcode 27.2.** CI builds the iOS simulator app on the hosted `xcode-27` image; signed archives still need your Mac. Archive with your signing identity (`docs/BUILD.md`). Test on iPhone and iPad: gestures, haptics, Save to Photos (add-only prompt), Share, opening `.goodpixel` from Files/AirDrop, and audio mixing with a podcast.
3. **Physical Android device.** Check haptics, audio mixing, photo picker and HEIC photos, and performance on a 256×256 / 100-colour creation over a long session.
4. **Signing.** Supply the Android upload keystore and Apple distribution credentials via environment/keychain. Store submission is manual.
5. **Accessibility pass.** Do a TalkBack and VoiceOver walk-through and test the largest system text size on a small phone.

## Out of scope (by specification)
Publishing/editor app UI (the CLI content pipeline is now built, see above), accounts, cloud sync, multiplayer, daily puzzles, background music, hints (other than the owner-requested triple-tap find), undo, achievements, favourites, tutorial, pixel editor, replay, ads and purchases.
