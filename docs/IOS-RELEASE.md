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

Certificate and profile must match each other, the specified team and exact bundle ID. Keep backups of the private key and its password in secure storage; rotate expired/revoked certificates and profiles together. Store the API key securely and revoke/replace it if compromised. Protect main and release tags from untrusted writers. Never run the credentialed workflows against unreviewed pull requests.

## 1. TestFlight

- [**iOS TestFlight**](https://github.com/phillipfisher/GoodPixel/actions/workflows/ios-testflight.yml) runs automatically after relevant app/config/test changes reach main. It can also be dispatched manually from main. A version tag such as v1.0.0 pointing to a commit on main uploads a new signed build with the matching marketing version; it does not submit or release the app.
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

Complete the App Store Connect listing manually (screenshots from the actual app, support/privacy URLs, description, age rating, app privacy, content rights, price/free availability, review contact, any export/trader declarations and agreements). Select the appropriate countries. Do not guess any legal/privacy answers. Prepare the version that matches the tested marketing version.

1. Open [**iOS Submit to App Store Review**](https://github.com/phillipfisher/GoodPixel/actions/workflows/ios-app-store.yml).
2. Choose Run workflow on main, enter the exact marketing version and tested build number, and check the explicit review confirmation box.
3. The workflow uses the same App Store Connect API key, fastlane 2.241.2, verifies that the requested editable version exists and that the exact build is processed/valid, sets the existing version's release method to manual, then submits it to Apple for review. It does not change listing text, screenshots, price, privacy answers or upload a second binary.
4. If Apple requires more information, correct the listing in App Store Connect. If reviewing/partially submitted already, inspect the existing state before retrying. The App Store review lane is not run by a merge or tag. After Apple approves, the owner releases it in App Store Connect.

## Troubleshooting

Check the specific failed Actions step: workload/Xcode mismatch, missing secret, invalid .p12 password, distribution certificate/profile mismatch or expiration, incorrect API issuer/key/private key, Apple processing or listing issue. Never print a secret, dump a keychain or upload the signing files as artifacts. Credentialed jobs run only on trusted push/explicit dispatch events, not pull requests. This is signing and delivery automation; unrelated app CI remains unchanged.

References: [Microsoft MAUI iOS command-line publishing](https://learn.microsoft.com/dotnet/maui/ios/deployment/publish-cli), [Apple upload builds](https://developer.apple.com/help/app-store-connect/manage-builds/upload-builds), [TestFlight internal testers](https://developer.apple.com/help/app-store-connect/test-a-beta-version/add-internal-testers), [fastlane deliver](https://docs.fastlane.tools/actions/deliver/).
