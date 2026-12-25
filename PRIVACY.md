# Good Pixel Privacy Policy

**Effective:** December 2026 · **Developer:** Phillip Fisher · Applies to the Good Pixel app for iPhone, iPad and Android.

Good Pixel is a free, all-ages pixel color-by-number game. It has no accounts, ads, purchases, subscriptions, analytics, trackers, social profiles or chat. This policy describes all of the data the app handles.

## 1. Data that stays on your device
- **Puzzles and progress.** Bundled, downloaded, imported and created puzzles, your coloring progress, and your settings are stored in Good Pixel's private app storage on your device.
- **Photos you choose.** When you create a puzzle from a photo, you pick a single image in the system photo picker. Good Pixel converts it into a pixel puzzle on the device. The original photo and its metadata (including location) are **not** stored; only the finished pixel puzzle is saved.
- Good Pixel never sends your photos, puzzles, progress, settings or any identifier to the developer or to anyone else. There is no developer server.

### Shared family players (version 1.0.2 and later)
Good Pixel works on its own with a default player. It can also share players with the optional Good Family app and other Good Games titles from the same developer on the same device.

- **What Good Pixel reads:** player names, avatars and photos, game access, time limits and delete protection. It uses them to show players and apply the rules a parent sets.
- **What Good Pixel records there:** the play time, and any extra time a parent allows, needed for today's limits. Older days are removed. There is no history or report.
- **PINs:** Good Pixel checks a player's PIN, or the Family PIN when a parent has protected a player's progress from being deleted or restarted, or allows extra time. PINs are stored as readable text. They are a household convenience, not a security product, so do not reuse an important PIN.
- **Where it is kept:** on iPhone and iPad, in storage shared only by these apps. On Android, inside the Good Family app.
- **Separate progress:** each player has their own puzzles, progress and settings in Good Pixel's private storage. Progress from earlier versions moves to the first player.

Family information is never sent to the developer or to anyone else. See the [Good Family privacy policy](https://github.com/phillipfisher/Good.Family/blob/main/PRIVACY.md).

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

**Operating-system backup:** Android cloud backup and device transfer are disabled for Good Pixel's data. On iPhone and iPad, iCloud or computer device backups may include the app's data, depending on your device settings. Shared family data is left out of these backups; Good Family has its own backup.

## 5. Children
Good Pixel is designed for all ages. It collects no personal information from anyone, including children. It has no chat, purchases, external advertising or social features.

## 6. Deleting your data
Delete puzzles in My Artwork or Settings → Manage Storage, or uninstall the app to remove its puzzles, progress and settings. If a parent has protected a player's progress, deleting it in the game needs the Family PIN. Files you exported yourself are not affected.

Shared family data is removed separately:
- **iPhone and iPad:** when Good Pixel, Good Family and every other Good Games title that shares it are uninstalled.
- **Android:** when Good Family is uninstalled.

Deleting a player in Good Family does not delete that player's Good Pixel progress.

## 7. Changes
Changes to this policy are published with the Good Pixel source code in this file.
