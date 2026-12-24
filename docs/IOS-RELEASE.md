# Good Pixel iOS release automation

The owner has registered **com.phillipfisher.goodpixel** under the personal Apple Developer team **567HC2Y925**. Use the same bundle ID for TestFlight and the production App Store. The App Store listing must already exist. No app or account passwords are used in CI.

## GitHub configuration

Add these six **repository Actions secrets** under [Settings → Secrets and variables → Actions](https://github.com/phillipfisher/GoodPixel/settings/secrets/actions). Do not commit these files or paste them into a chat.

| Secret | Value |
|---|---|
| APP_STORE_CONNECT_ISSUER_ID | Team API key issuer UUID |
| APP_STORE_CONNECT_KEY_ID | Team API key ID, App Manager role |
| APP_STORE_CONNECT_PRIVATE_KEY | Original raw AuthKey_...p8 PEM text (not Base64) |
| APPLE_CERTIFICATE_BASE64 | Base64 of the Apple Distribution .p12 including its private key |
| APPLE_CERTIFICATE_PASSWORD | .p12 export password |
| APPLE_PROVISIONING_PROFILE_BASE64 | Base64 of the App Store Connect distribution .mobileprovision |

The app ID needs the App Groups capability with `group.com.phillipfisher.goodgames`, which shares players with Good Family. The profile must be generated after that was enabled, or signing fails.

Certificate and profile must match each other, the specified team and exact bundle ID. Keep backups of the private key and its password in secure storage; rotate expired/revoked certificates and profiles together. Store the API key securely and revoke/replace it if compromised. Protect main and release tags from untrusted writers. Never run the credentialed workflows against unreviewed pull requests.

## 1. TestFlight

- [**iOS TestFlight**](https://github.com/phillipfisher/GoodPixel/actions/workflows/ios-testflight.yml) is **manual only**. Select Run workflow on main and check `confirm_upload` to build, sign and upload. Ordinary pushes, merges and version tags do not upload anything. The CI workflow automatically tests and builds source/config/asset changes without signing or uploading. The CI workflow can also be run manually to verify changes to CI itself.
- Library tests must pass. The macOS Xcode-27 hosted runner installs the .NET 11 workloads, selects the matching Xcode, imports the certificate to a temporary keychain, verifies the profile, signs an arm64 IPA and verifies its compiled identifiers and signature. It uploads the IPA artifact and delivers it to App Store Connect via Apple's altool and the API key.
- ApplicationDisplayVersion in the app project controls the marketing version. The CI build number is GitHub run number dot run attempt (for example 12.1 or 12.2 for a rerun). This avoids duplicate uploads from retries. If an older manual upload used a greater number, increment/adjust the build numbering before retrying.
- Only an accepted delivery is reported as uploaded. Apple subsequently processes the build; it may still reject it or require compliance answers. GitHub's success is not proof that the app runs successfully on devices.
- If Apple's upload succeeded but the job failed afterward, check App Store Connect first. Retry with a new run/attempt if needed. The workflow never submits for public review.

### One-time internal tester setup

1. Open [Good Pixel in App Store Connect](https://appstoreconnect.apple.com/apps) → TestFlight. Wait for the new build to finish processing; Apple may email you. Complete any requested export compliance information truthfully (the source declares no non-exempt encryption).
2. Under Internal Testing, create a group named Good Pixel Internal, add your own App Store Connect user, then add the processed build. Enable automatic distribution to that group if desired so later builds become available to you without manually assigning them.
3. On your iPhone, install Apple's TestFlight app and accept the invite with the corresponding Apple Account. Install Good Pixel, verify the version/build and exercise the release on the device.
4. Test clean/upgrade install, bundled puzzles, Discover/download, offline play, pinch/pan/long-press coloring, progress persistence, audio with a podcast playing, Smart Fill/haptics/sound settings, Save to Photos, share/import/backup and restore. Report crashes and actual device/OS. Test iPad too before public release.
5. For family members who aren't App Store Connect users, use external testing and Apple's beta review process rather than giving them access to your developer account. TestFlight builds expire after 90 days.

## 2. Submit a tested build for public App Store review

Synchronize the managed listing text with the App Store Listing workflow described below. Complete screenshots from the actual app, age rating, app privacy, content rights, price/free availability, review contact, any export/trader declarations and agreements manually. Select the appropriate countries. Do not guess any legal/privacy answers. Prepare the version that matches the tested marketing version.

1. Open [**iOS Submit to App Store Review**](https://github.com/phillipfisher/GoodPixel/actions/workflows/ios-app-store.yml).
2. Choose Run workflow on main, enter the exact marketing version and tested build number, and check the explicit review confirmation box.
3. The workflow uses the same App Store Connect API key, fastlane 2.241.2, verifies that the requested editable version exists and that the exact build is processed/valid, sets the existing version's release method to manual, then submits it to Apple for review. It does not change listing text, screenshots, price, privacy answers or upload a second binary.
4. If Apple requires more information, correct the listing in App Store Connect. If reviewing/partially submitted already, inspect the existing state before retrying. The App Store review lane is not run by a merge or tag. After Apple approves, the owner releases it in App Store Connect.

## Troubleshooting

Check the specific failed Actions step: workload/Xcode mismatch, missing secret, invalid .p12 password, distribution certificate/profile mismatch or expiration, incorrect API issuer/key/private key, Apple processing or listing issue. Never print a secret, dump a keychain or upload the signing files as artifacts. Credentialed jobs run only on trusted push/explicit dispatch events, not pull requests. This is signing and delivery automation. App CI is separate from signing and metadata updates.

References: [Microsoft MAUI iOS command-line publishing](https://learn.microsoft.com/dotnet/maui/ios/deployment/publish-cli), [Apple upload builds](https://developer.apple.com/help/app-store-connect/manage-builds/upload-builds), [TestFlight internal testers](https://developer.apple.com/help/app-store-connect/test-a-beta-version/add-internal-testers), [fastlane deliver](https://docs.fastlane.tools/actions/deliver/).

## 3. Update the App Store listing without rebuilding

[**App Store Listing**](https://github.com/phillipfisher/GoodPixel/actions/workflows/app-store-listing.yml) uses the existing three App Store Connect API key secrets. Edit `appstore/listing.json` and merge or push to main. The workflow validates metadata and runs mocked API tests on pull requests without secrets. On main it checks the exact Good Pixel app ID, bundle ID, platform, editable marketing version and existing English (US) localization, then PATCHes only changed listing fields and verifies the response by reading back from Apple. It never installs MAUI, builds, signs, uploads, attaches a binary, creates a version, submits for review or releases anything.

The version string is the exact editable version displayed in App Store Connect (initially 1.0). Update it deliberately when preparing a new version. The manifest manages promotional text, description, keywords, marketing/support URLs, copyright and privacy policy URL. The optional `subtitle` property in `appMetadata` can be set deliberately; if omitted, the existing subtitle is preserved. Screenshots and creative artwork are now managed in appstore/assets/ through App Store Listing. Age-suitability URL, privacy declarations, pricing, rating and review settings remain manual. The media sync uses Apple Asset Library, resolves supported device groups against Apple reference data, reuses exact content-hash-named files, uploads and verifies placements. It never deletes assets or localizations, or replaces unrecognized placements. If Apple processing is still pending, rerun to resume. iPhone (1206 × 2622) and 13-inch iPad (2048 × 2732) portrait screenshots are managed independently in the iphone and ipad asset directories.

The JSON file is authoritative for fields it manages; manual edits to those fields may be overwritten the next time this workflow runs. It fails closed if a target is missing, ambiguous or no longer editable. To compare against Apple without modifying it, manually run with `apply_changes` unchecked; check the box to manually synchronize. Changes to listing code or manifest on main automatically synchronize. If a later Apple PATCH fails after an earlier one succeeds, review the message and rerun; the workflow compares current values and only writes differences. No private key is needed in chat.

### Trigger matrix

| Change / action | Automatic CI builds | Listing sync | TestFlight upload | Submit for review |
|---|---|---|---|---|
| App source, dependencies, assets, tests | Yes | No | No | No |
| Only appstore/listing.json or listing pipeline | No | Yes on main | No | No |
| Documentation only | No (generator fixtures/docs excepted) | No | No | No |
| Manual CI | Yes | No | No | No |
| Manual TestFlight with confirmation | Release validation | No | Yes | No |
| Manual review with confirmation and exact tested build | No | No | No | Yes |

If branch protection requires individual CI checks, note that path-filtered workflows are skipped for listing-only changes; configure branch rules accordingly, or run CI manually on code branches. Protect main and workflow files because credentialed workflows run from main. Metadata validation is not proof of Apple acceptance until the authenticated sync succeeds.
