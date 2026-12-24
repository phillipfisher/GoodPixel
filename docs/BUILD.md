# Building, testing and releasing Good Pixel

All commands are run from the repository root and were run as written on Windows 11 (December 2026) unless marked *unverified*.

## Toolchain
| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 11.0.101 (`global.json`, rollForward latestFeature) | |
| .NET workloads | `android` 37.2, `ios` 27.2, `maccatalyst` 27.2 (manifests 11.0.100) | `dotnet workload install maui-android maui-ios` |
| .NET MAUI | 11.0.20 | pinned in `Directory.Packages.props` |
| SkiaSharp | 4.159.0 | |
| JDK | Microsoft OpenJDK 21 | pass `-p:JavaSdkDirectory=...` if it isn't auto-detected |
| Android SDK | platforms android-35/36, build-tools 35.0.0/36.0.0 (installed here) | |
| Xcode | the version required by the iOS 27.2 workload | Mac only |

**Targets:** iOS/iPadOS 15.0+, Android 8.0 (API 26)+, target SDK = latest supported by the workload. App ID `com.phillipfisher.goodpixel`, version 1.0.0 (1).

**Upgrade policy:** stay on the current supported .NET/MAUI major version. Bump pinned versions in `Directory.Packages.props` together, then rerun the full test and build matrix below.

## Pure .NET libraries (any OS)
```powershell
foreach ($p in Get-ChildItem tests -Filter *.Tests.csproj -Recurse) { dotnet test $p.FullName }
```
Result on 2026-12-16: 267 tests passed, 0 failed (Content 106, Core 47, Formats 50, Imaging 39, Storage 25). Tests are deterministic: fixed clocks and seeds, with no network access.

## Android
```powershell
# Debug build + install on a running emulator/device
dotnet build src\GoodPixel.App -f net11.0-android -t:Install -p:JavaSdkDirectory="C:\Program Files\Microsoft\jdk-21.0.13.103-hotspot"

# Release APK + AAB (R8, partial trimming)
dotnet publish src\GoodPixel.App -f net11.0-android -c Release -o artifacts\android -p:JavaSdkDirectory="C:\Program Files\Microsoft\jdk-21.0.13.103-hotspot"
```
Without signing properties, the Release `*-Signed.apk/aab` files are signed with the local **debug** keystore and are for testing only. For store builds, provide the owner's upload keystore through environment variables, never committed:
```powershell
dotnet publish src\GoodPixel.App -f net11.0-android -c Release -o artifacts\android `
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$env:GP_KEYSTORE" -p:AndroidSigningKeyAlias="$env:GP_KEY_ALIAS" `
  -p:AndroidSigningKeyPass="env:GP_KEY_PASS" -p:AndroidSigningStorePass="env:GP_STORE_PASS"
```
Verified on the Android 17 (API 37) `Medium_Phone` emulator (x86_64): the Release APK installs over the Debug build and keeps the player's data. Discover, Play (160×160, 32 colours), Settings and backup export were checked.

## iOS / iPadOS
```bash
# Simulator (Mac with Xcode)
dotnet build src/GoodPixel.App -f net11.0-ios -c Debug -p:RuntimeIdentifier=iossimulator-arm64 -t:Run

# Device archive/IPA (owner's Apple Developer signing identity + provisioning profile installed in the keychain)
dotnet publish src/GoodPixel.App -f net11.0-ios -c Release -p:RuntimeIdentifier=ios-arm64 \
  -p:ArchiveOnBuild=true -p:CodesignKey="Apple Distribution: <owner>" -p:CodesignProvision="<profile name>"
```
On Windows, both `-f net11.0-ios` builds (simulator Debug and `ios-arm64` Release) compile, trim and link the managed code with 0 warnings. No `.app` or `.ipa` is produced on Windows: bundling, native linking, signing and running need a Mac. **Not yet run on a Mac, simulator or iPhone/iPad.**

Entitlements and permissions: `NSPhotoLibraryAddUsageDescription` only (add-only, for Save to Photos), plus a privacy manifest (`Platforms/iOS/Resources/PrivacyInfo.xcprivacy`). Exported document types are `.goodpixel` and `.goodpixelbackup`.

## Continuous integration
`.github/workflows/ci.yml`:
- **libraries** (ubuntu): runs every test project.
- **android** (ubuntu): unsigned/debug-signed Release APK+AAB, uploaded as an artifact (each runner uses a different debug key; for sharing use the Android release workflow below).
- **ios** (`xcode-27` hosted image; Xcode 27 is a separate image, not part of `macos-26`): installs the iOS workload, selects the Xcode matching the installed `Microsoft.iOS.Sdk.net11.0_<xcode>` pack (27.3 as of 2026-12-18) and builds a Debug simulator app. Required to pass. This unsigned simulator job remains independent of signed releases.

The regular CI workflow never signs or publishes. The separate [iOS release automation](IOS-RELEASE.md) signs device builds and uploads to TestFlight from trusted main/tag events.

### Android release (GitHub Release APK)
`.github/workflows/android-release.yml` is manual only (Actions → Android Release → Run workflow on `main`, tick the confirmation). It runs the library tests, publishes a Release APK signed with the owner's keystore, refuses a debug-signed result, checks the package ID and version, and creates a GitHub Release `android-v<ApplicationDisplayVersion>-<run>` with `GoodPixel-<version>-android.apk` and its SHA-256. The Android `versionCode` is the workflow run number + 1, so each release installs over the previous one and keeps progress. Existing releases are never replaced. Nothing is uploaded to Google Play.

One-time owner setup: create a keystore outside the repository and keep a backup (losing it means users must uninstall to take later releases), then add four repository secrets:
```powershell
keytool -genkeypair -keystore goodpixel-release.keystore -alias goodpixel -keyalg RSA -keysize 4096 -validity 10000
[Convert]::ToBase64String([IO.File]::ReadAllBytes("goodpixel-release.keystore")) | gh secret set ANDROID_KEYSTORE_BASE64
gh secret set ANDROID_KEYSTORE_PASSWORD
gh secret set ANDROID_KEY_ALIAS      # goodpixel
gh secret set ANDROID_KEY_PASSWORD
```
APKs signed by a different key (local debug builds, CI artifacts) cannot update a release install; uninstall first.

## Release checklist
1. Bump `ApplicationDisplayVersion` when preparing a new App Store version in `src/GoodPixel.App/GoodPixel.App.csproj`. The iOS CI workflow derives unique build numbers automatically; the project default `ApplicationVersion` remains for local builds.
2. Run the library tests, then the Android Release publish and the iOS archive (on a Mac).
3. Clean-install and upgrade-install on a physical iPhone, iPad and Android phone. Check Play gestures, audio non-interference with a podcast playing, Save to Photos, Share, Backup/Restore, and open a `.goodpixel` file from another app.
4. Use the signed [iOS TestFlight workflow](IOS-RELEASE.md), test the specific processed build, and explicitly dispatch the App Store review workflow only when the listing and build are ready.
5. Store listing: name "Good Pixel"; category Games › Puzzle; free; no ads or in-app purchases; data collection "None" (see `PRIVACY.md`). Take screenshots from the actual app.

