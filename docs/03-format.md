# 03 — Open Good Pixel file formats v1

Publish documentation with examples and test vectors in the repository. Formats are open and implementation-independent; standard ZIP/UTF-8 JSON/PNG only. No proprietary compression, encryption, or app-level file signing. Original packages are immutable byte-for-byte. Width/height are independent, color count variable, and no hard fixed width/height/palette limit in the format (application safety limits must be configurable and explicitly reported).

## Puzzle packages (.goodpixel)
ZIP paths are relative, case-sensitive, forward slash:
```
manifest.json
puzzle.json
images/original.png
```
These three entries required exactly once; no separate catalog, signature.json, progress folder, executable content or arbitrary extras in v1. Future format versions can extend via documented changes. Reject unsupported major formats; accept supported versions according to documented compatibility policy. Local files unsigned; official provenance comes from the GitHub content repository listing (docs/04-content.md).

manifest.json (UTF-8 JSON):
```json
{
  "formatVersion": "1.0",
  "puzzleId": "550e8400-e29b-41d4-a716-446655440000"
}
```
puzzle.json:
```json
{
  "name": "Christmas Puppy",
  "category": "Animals",
  "tags": ["dog", "puppy", "Christmas", "winter"],
  "datePublished": "2026-12-15T00:00:00Z",
  "palette": ["#FFFFFF", "#000000", "#8B4513", "#FF0000", "#228B22"]
}
```
- UUID stable unique puzzle identity; parse canonical UUID case-insensitively, store consistent representation. Never silently replace same ID with different bytes. For corrections publish a new package/new UUID and optionally retire old one. Hash exact original ZIP bytes SHA-256 for local binding/dedup; store full raw bytes as downloaded/imported. Date published ISO 8601 UTC instant or YYYY-MM-DD (bundled fixtures use date-only, interpret as midnight UTC). Require nonempty title/category, exactly one category, tags array of strings (no arbitrary fixed count in file format), unique palette entries as #RRGGBB hex with case normalization. Unknown JSON properties may be ignored for forward minor compatibility only after strict known field validation; reject duplicate keys or ambiguous required fields.
- original.png: single-image lossless PNG; one image pixel per square; use raw 8-bit sRGB RGB(A) channel values, do not apply profile/gamma color transforms during game-state comparison. Accept indexed and RGB/RGBA PNG; reject animation, unsupported high-bit-depth/ambiguous partial alpha unless explicitly resolved by future version. Only alpha 0 or 255 accepted: alpha 0 is nonplayable, RGB ignored; alpha 255 must equal exactly one color of palette. Every listed color must be used by at least one playable pixel or document normalization at creation (v1 official/created files should enforce all used). At least one playable pixel. No image resampling when reading source; indexed PNG when <=256 total entries including transparency if encoder supports exact lossless output, otherwise RGBA PNG. Decoder may use RGBA bytes regardless of source encoding. RGB equality after decode must be exact; store wrong colors at full alpha.
- Dimensions derive from PNG header; counts, difficulty, completion and progress per color computed from image and progress. Palette order stable, number = 1-based array index.
- When users import photos use on-device crop/downsample/color quantization deterministically, unique palette, write once; original photo is not included. Don't expose raw source/exif/location. Sharing package shares only definition and target artwork, not user's colored state.
- ZIP validation before extract/decode: check relative exact allowed paths; reject duplicates, traversal, absolute paths, symlinks, nested archives, unsupported/encrypted entries, excessive number/size, suspicious compression ratio (allow highly compressible legitimate PNG if it passes hard byte budgets), malformed JSON, PNG bomb dimensions/chunks, invalid color bytes, malformed date/ID, optional CRC/integrity issues. Stream to bounded temporary storage; reject if safe limits exceeded; enforce actual decompressed bytes not metadata only. File format imposes no size ceiling; v1 client should support at least 256x256/100 and rectangular puzzles, set conservative runtime/disk/decoder limits (for example initial 4096 pixels in either dimension, 4M total pixels, 32 MiB package, 1 MiB JSON, 64 MiB decoded working budgets; tune with platform tests). Clearly message unsupported dimensions without corrupting anything. No extracting paths supplied by entries; use known paths/stream reads.

## Progress data (stored separately)
Directory by puzzle UUID; transactional generation scheme (see architecture):
```
progress/<uuid>/
  current.json
  <generation>/
    state.json
    colored.png
```
state.json proposal:
```json
{
  "formatVersion": "1.0",
  "puzzleId": "550e8400-e29b-41d4-a716-446655440000",
  "puzzleHash": "<lowercase sha256 of original package bytes>",
  "selectedColor": 3,
  "zoom": 2.5,
  "canvasPosition": { "x": 0.5, "y": 0.5 },
  "lastPlayed": "2026-12-15T02:30:00Z"
}
```
Coordinate convention normalized image point under viewport center (0..1 left/top to right/bottom), zoom relative to fit default 1.0, validate finite/range and clamp to valid visible bounds; adapt canvas position to changed size. selectedColor is 1-based known palette index. colored.png dimensions equal target. Alpha zero = uncolored, opaque exact target = correct/locked, opaque other allowed palette color = wrong. Check nonplayable target remains uncolored; invalid pixels/size/hash cause safe recoverable failure, not overwrite original. Use full opaque RGB for mistakes; 50% is visual only. Calculate all counters including completion from actual valid pixels, no redundant canonical percentages. Use indexed PNG if exact lossless including alpha, else RGBA. Do not write if not dirty. Commit generations atomically to avoid half-updated pair; keep one previous valid generation for crash recovery, garbage collect safely, no historical coloring playback. Save immediately on Back, app deactivation/background/lock and completion; 60 seconds while dirty, coalesce writes. Unexpected crash may lose up to approximately one minute of unsaved work; no guarantee when OS suspends/kills without allowing writes. Keep selected palette/viewport/last-played on deliberate exit.

Local metadata/index SQLite or equivalent transactional local storage: provenance (bundled, personal, official from the content repository), hashes/source paths and git blob SHAs, cached package locations, local derived search/display/progress info, withdrawal state, settings and schema migration. Index only, not remote catalog. It can be rebuilt from authoritative immutable files/progress/verified event records. Never let derived index claim a false completion.

## Backup (.goodpixelbackup or zip; owner may choose extension at gate)
Standard portable ZIP, versioned manifest. Recommended layout:
```
backup.json
settings.json
puzzles/<uuid>.goodpixel
progress/<uuid>/state.json
progress/<uuid>/colored.png
provenance/<txId>.json
content-events/<txId>.json
```
backup.json declares formatVersion, appVersion, createdAt UTC, entries with UUID, hash and source provenance, and digests/sizes of backup entries; JSON manifest cannot authenticate itself; validate every file. Bundled assets may be omitted when identifiable in recipient app; include immutable personal/downloaded packages for offline restore. Official packages are re-verified on restore against the git blob SHAs this device has seen listed in the content repository (not trusting source type in a user-controlled ZIP); withdrawals come from the repository, not the backup. Do not intentionally export revoked packages unless policy permits; do not reinstall revoked content. No private credentials. Native file picker/share; warn backup contains personal artwork/progress, user chooses destination. Backup snapshot consistent, stage restore transactionally, validate using same parser and safe aggregate resource budgets, no absolute directory paths. Show merge summary, disk needs and conflicts. Import/restored content may exceed auto-download quota only via user-confirmed restore if space; quota applies to new automatic official downloads.
- Same UUID and exact original hash: keep one valid puzzle and progress image with more correctly colored pixels; equal counts choose newest valid lastPlayed; exact tie keep local. Compare computed counts, not claimed percentages; do not merge wrong pixels or union progress. Preserve metadata from selected best progress. 
- Same UUID with different hash: never mix progress. Do not overwrite either silently; keep local and report conflict in restore summary; preserve incoming separately in a conflict staging/export for owner recovery or explicitly safe local re-ID (must preserve source package immutability, do not silently mutate it).
- Merge distinct puzzles; preserve local artwork and don't erase other progress if absent in backup. Restore compatible settings with a clearly documented policy (recommended restore imported settings with review; current device-specific permissions and trusted publisher config not replaced). Retain authoritative local/verified withdrawal rules, most recent validated event per puzzle. Recheck content after restore online. Failure/cancellation leaves original state intact. Report added, skipped, kept, conflicts. Explicit Clear Completed removes state entirely, not puzzle package; no lightweight completed records remain.

## Fixtures
Five real cow-themed unsigned packages in assets/puzzles/. Original files are read-only fixtures. Test exact ZIP paths, IDs, pixel sizes, palette counts, publication-date compatibility, difficulty for each, decode exact roundtrip, initialize/play/complete/restart. Add malformed fixtures through code. Document schema and reference validator; no signature file.
