# Implementation status

_Last updated: 2026-12-16. Owner gate decisions were recorded on 2026-12-15 (see "Gate decisions" below)._

Legend:
- ✅ implemented and verified, by automated tests and/or the Android emulator.
- 🟡 implemented but not verified on that platform or environment.
- ⛔ blocked by an external prerequisite.
- ➖ out of scope by specification.

## Environment actually used
- Windows 11, .NET SDK 11.0.101, MAUI 11.0.20, SkiaSharp 4.159.0, JDK 21.
- Android emulator `Medium_Phone`: Android 17 / API 37, x86_64, 1080×2400, software GPU (`-gpu swiftshader_indirect`).
- No Mac, iOS simulator, or physical iPhone, iPad or Android device was available to the agent.

## Automated tests
Run with the command in `docs/BUILD.md`. On 2026-12-16: **267 passed, 0 failed.**

| Project | Tests | Covers |
|---|---:|---|
| GoodPixel.Core.Tests | 47 | Paint engine (correct/wrong/locked/transparent/no-op/Smart Fill/strokes/completion/reset), gesture arbitration (tap, slop, 250 ms hold, pinch cancel), supercover lines, viewport geometry, library query/sort/filter policy, feedback rate limiting, tone synth |
| GoodPixel.Formats.Tests | 50 | `.goodpixel` v1 read/write, JSON validation, PNG codec (indexed/RGBA, exact round trip, alpha rules), ZIP safety (traversal, duplicates, encryption, bombs, size limits), progress state |
| GoodPixel.Imaging.Tests | 39 | Crop, resample, quantization (deterministic, ≤100 colours, lossless palette), puzzle generation, thumbnails (grayscale unstarted / partial / complete), PNG export without grid |
| GoodPixel.Storage.Tests | 25 | Atomic progress generations and crash recovery, 60 s autosave with a fake clock, library catalog, imports/duplicates/conflicts, quota, clear-completed, backup export/restore merge (best correct count, tie → most recent), rollback |
| GoodPixel.Content.Tests | 106 | Arweave native transaction parsing, RSA-PSS signature, data root/chunk proofs, owner whitelist, tag rules, confirmations, multi-gateway fallback, pagination, dedupe, notices (retire/revoke/reinstate/replay/conflict), network policy (Wi-Fi/cellular metadata-only), not-configured makes zero requests |

## Feature status
| Area | Status | Evidence / notes |
|---|---|---|
| Bundled five starter puzzles; offline first launch | ✅ | Loaded and classified (Beginner → Expert); Discover works with no publisher configured and no network requests |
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
| Downloads & Content page (truthful "not set up" state) | ✅ | Emulator |
| Manage Storage: breakdown, quota picker, Clear completed, remove downloads, My Creations (share/delete) | ✅ | Emulator |
| Backup export (`.goodpixelbackup`) and restore review/merge with optional settings | ✅ | Emulator round trip; manifest SHA-256 verified; storage tests |
| Sound and haptics without interrupting other audio | 🟡 | Android SoundPool with `USAGE_GAME` and no audio focus; iOS `Ambient` + `MixWithOthers`. Not tested with a podcast playing on a real device |
| Reduced motion, system text size, screen-reader labels | 🟡 | Implemented (semantic labels on controls, system reduced-motion respected). TalkBack/VoiceOver walk-through not performed |
| Official Arweave content (discovery, verification, downloads, notices) | ✅ library / ⛔ live | Fully implemented and tested with genuine signed vectors. Disabled in the app until the owner supplies a publisher address (`OfficialPublisher.OwnerAddress`). See `docs/arweave-implementation.md` |
| Android Release APK/AAB (R8, trimmed) | ✅ | Built; installed over Debug keeping data; smoke-tested Play/Settings/backup. Signed with the debug keystore only |
| iOS build | 🟡 | `net11.0-ios` simulator Debug and `ios-arm64` Release compile, trim and link managed code on Windows with 0 warnings. No `.app`/`.ipa` without a Mac. CI macOS job added |
| CI (GitHub Actions) | ✅ libraries + Android / ⛔ iOS | `.github/workflows/ci.yml`: library tests (267) and Android Release APK+AAB pass on hosted runners. The iOS job is non-blocking because hosted macOS images have only Xcode 26.x, while .NET for iOS 27.2 requires Xcode 27.2 |
| Privacy policy, notices, build docs | ✅ | `PRIVACY.md`, `THIRD-PARTY-NOTICES.md`, `docs/BUILD.md`; the in-app Privacy and Licenses pages match |

## Gate decisions (owner, 2026-12-15)
App ID `com.sournerd.goodpixel`; iOS 15+, Android API 26+; five bundled cow puzzles only; optional creation title (owner-approved deviation); default difficulty thresholds and limits; `.goodpixelbackup` (restore also accepts `.zip`); restore-settings checkbox on by default; revoke also deletes progress; 10 confirmations; metadata-only over cellular; icon concept 1; no support contact or policy URL yet; commits to `main`.

## Owner feedback after delivery (2026-12-16)
- Selected-colour highlight uses one uniform darker grey for every remaining target cell (replaces the two-shade checker that `docs/01-product.md` allowed).
- Sound reported silent on the Android emulator. Verified on the emulator: SoundPool players start on each paint, STREAM_MUSIC is at max on the speaker, and ringer mode is normal, so the silence is host/emulator audio output, not the app. Hardening: the low mistake tone now carries harmonics so small phone speakers reproduce it; the clip cache moved to `sounds-v2` so updated tones replace the old ones. Audible output still needs checking on a physical device.
- Palette paging follows the finger and snaps to the nearest page (or the next page on a flick), like iPhone home-screen pages. Implemented as a native `CarouselView`; on Android a listener also settles slow drags. Verified on the Android emulator, including rotation; iOS compile-checked only.
- Fixed garbled characters in the storage list separator ("•").
- App ID changed to `com.sournerd.goodpixel` (publishing under Sour Nerd, 2026-12-17); iOS document type IDs follow it (`com.sournerd.goodpixel.puzzle` / `.backup`).
- First run on a physical iPhone (iPhone 17, iOS 27.2.1, Debug, free provisioning) crashed at launch: `SceneDelegate.WillConnect` iterated `UrlContexts`, which iOS passes as nil on a normal launch. Fixed by null-guarding it (and `OpenUrl`). Confirmed running on the device.
- iOS edge-swipe back gesture disabled (owner decision 2026-12-17): back is only the toolbar back button and Android's system back. Done by turning off the navigation controller's `InteractivePopGestureRecognizer` and, on iOS 26+, the full-screen `InteractiveContentPopGestureRecognizer` in `App.CreateWindow` (iOS only). Compile-checked; awaiting the owner's device check.
- Long-press reset fixed (owner feedback 2026-12-17): long-press now uses MAUI's native `LongPressGestureRecognizer` (reliable on iOS touch; cancels on scroll movement) instead of the pointer timer. Started puzzles on Discover also get the Continue/View Artwork, Restart, Delete menu (unstarted ones just open); My Artwork keeps the long-press plus its visible '...' button. Verified on the Android emulator: long-press -> Restart -> confirm -> 0%.

## Known deviations from the design boards (written spec wins)
- Accessibility rows are informational (no chevrons) because they reflect system settings.
- Restore review shows a single "Progress to merge" count rather than separate completed and in-progress counts.
- Restored creations sort first in My Artwork because their added date is the restore time.
- On Android, the photo picker may show the OS multi-select UI, which needs a "Done" tap.

## External blockers and owner follow-up
1. **Arweave publisher address.** Create the wallet offline (walkthrough in `docs/arweave-implementation.md`), set `OfficialPublisher.OwnerAddress`, rebuild, then run a live smoke check. Until then, official downloads are intentionally off.
2. **iOS on a Mac with Xcode 27.2.** Hosted CI cannot build iOS yet (no Xcode 27 image). Run the simulator build, then archive with your signing identity (`docs/BUILD.md`). Test on iPhone and iPad: gestures, haptics, Save to Photos (add-only prompt), Share, opening `.goodpixel` from Files/AirDrop, and audio mixing with a podcast.
3. **Physical Android device.** Check haptics, audio mixing, photo picker and HEIC photos, and performance on a 256×256 / 100-colour creation over a long session.
4. **Signing.** Supply the Android upload keystore and Apple distribution credentials via environment/keychain. Store submission is manual.
5. **Accessibility pass.** Do a TalkBack and VoiceOver walk-through and test the largest system text size on a small phone.

## Out of scope (by specification)
Publishing/editor app and content pipeline, accounts, cloud sync, multiplayer, daily puzzles, background music, hints, undo, achievements, favourites, tutorial, pixel editor, replay, ads and purchases.
