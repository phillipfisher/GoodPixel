# Good Pixel Privacy Policy

**Effective:** December 2026 · **Developer:** Phillip Fisher · Applies to the Good Pixel app for iPhone, iPad and Android.

Good Pixel is a free, all-ages pixel color-by-number game. It has no accounts, ads, purchases, subscriptions, analytics, trackers, social profiles or chat. This policy describes all of the data the app handles.

## 1. Data that stays on your device
- **Puzzles and progress.** Bundled, downloaded, imported and created puzzles, your coloring progress, and your settings are stored in Good Pixel's private app storage on your device.
- **Photos you choose.** When you create a puzzle from a photo, you pick a single image in the system photo picker. Good Pixel converts it into a pixel puzzle on the device. The original photo and its metadata (including location) are **not** stored; only the finished pixel puzzle is saved.
- Good Pixel never sends your photos, puzzles, progress, settings or any identifier to the developer or to anyone else. There is no developer server.

## 2. Network use
- Good Pixel works fully offline.
- **Official downloads** (optional, on by default) use HTTPS to read the public GitHub repository that hosts official Good Pixel puzzles (`api.github.com` and `raw.githubusercontent.com`). Like any website request, GitHub can see ordinary connection metadata such as your IP address; see GitHub's privacy statement. No account, token, device identifier, library contents or personal data is sent. Each puzzle is checked on your device against the repository's file hash and validated before it appears.
- You can turn automatic checks off in Settings → Downloads & Content; then the app contacts GitHub only when you tap "Check for New Puzzles Now" or restore a backup.
- By default, puzzle payloads download only on Wi-Fi; over cellular, only small metadata checks are made unless you allow cellular downloads in Settings.

## 3. Permissions
| Permission | Why | When |
|---|---|---|
| Photo picker (no library permission) | Pick one photo to turn into a puzzle | Only when you tap Create from photo |
| Add to Photos (iOS add-only; Android ≤ 9 storage write) | Save finished artwork | Only when you tap Save to Photos |
| Internet / network state (Android) | Official puzzle downloads | Only when official downloads are enabled |
| Vibration (Android) | Gameplay haptics | Can be turned off in Settings |

Good Pixel never asks for your camera, contacts, location, microphone or full photo library.

## 4. Sharing, exports and backups
Puzzle files (`.goodpixel`), artwork images and backups (`.goodpixelbackup`) are created only when you choose Share, Save or Export. Once shared or saved, they leave Good Pixel and may contain puzzles made from family photos, so share them only with people you trust. Restoring a backup happens only when you choose a file.

**Operating-system backup:** Android cloud backup and device transfer are disabled for Good Pixel's data. On iPhone and iPad, iCloud or computer device backups may include the app's data, depending on your device settings.

## 5. Children
Good Pixel is designed for all ages. It collects no personal information from anyone, including children. It has no chat, purchases, external advertising or social features.

## 6. Deleting your data
Delete puzzles in My Artwork or Settings → Manage Storage, or uninstall the app to remove all of its data. Files you exported yourself are not affected.

## 7. Changes
Changes to this policy are published with the Good Pixel source code in this file and on the [public privacy policy](https://phillipfisher.github.io/GoodPixel.Website/privacy/).

## 8. Contact
For support, privacy questions or requests about information you have voluntarily shared for support, email [admin@sournerd.com](mailto:admin@sournerd.com) or visit the [Good Pixel support page](https://phillipfisher.github.io/GoodPixel.Website/support/). Information you voluntarily provide by email is used to respond to and investigate your request.
