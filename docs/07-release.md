# 07 — Release readiness and handoff

## Product constraints for all-ages release
No ads, tracking, analytics, accounts, user-to-user online chat, in-app purchases, subscriptions, public publishing UI, cryptocurrency interaction, adult/inappropriate artwork, or background music. Curate bundled content so rights are established; the publisher reviews each package pull request to the content repository. No external paywalls. Children can play without tutorial/account. Photo import, share and backup are explicit native actions; use appropriate platform photo permission description and privacy disclosures, no full-library permissions if picker suffices. Because store target audiences and kids/family policies can change and affect features (including outbound share links), review current official Apple App Store and Google Play policies at implementation/release; owner makes storefront category decisions at initial approval gate or preapproved external submission is handled later. Do not claim compliance without testing and review. 
   
## Privacy and licenses
Local only photos/puzzles/progress/settings, no secret wallet or PII sent. Official content checks make minimal HTTPS requests to GitHub (ordinary IP/connection metadata visible to GitHub). Explain explicit exports can contain personal artwork. Document OS backup/restore behavior and sharing. Provide in-app privacy page and release-ready plain text privacy policy. No invented public policy URL, developer identity or support contact; ask owner once at gate if needed; store submission can remain external. List all third-party library licenses plus source/art/audio attribution. Use original or licensed assets only; use brand concepts as references, not screenshots or existing game assets.

## Build assets / setup
- Generate correct app icon master (opaque full-bleed 1024x1024 for iOS, platform mask-safe/adaptive assets for Android), splash/branding from supplied logo. Preserve originals and provide source/derivation notes. Not a full mock phone screenshot as app icon. App-specific label Good Pixel, localizable; bundle IDs from owner.
- Document .NET SDK/workloads, Mac/Xcode and provisioning (iOS), Android SDK/JDK tools, minimum OS/API targets, MAUI support upgrade policy, platform entitlements/permissions and package versions. Provide portable core test command, platform build commands (Debug and Release where possible), GitHub Actions workflow or equivalent; Mac runner for iOS, compatible Android build runner. Confirm actual commands against installed SDK/project, not placeholders.
- Owner supplies store memberships/signing certificates/keystore through secure tooling/environment variables, never source code or backup. Use explicit safe defaults; do not sign with invented identities or publish automatically. Build release artifacts where credentials permit (AAB/APK; iOS archive/IPA as appropriate). If unavailable, produce unsigned/platform-specific builds where permitted and exact next steps. User may distribute via personal account; no price/subscription configured in app.
- Prepare release notes, screenshots from actual app, app name availability and store listing draft, accessibility status, privacy/policy checklist. No actual submission unless explicit owner authorization in single gate.

## Final engineering deliverables
A complete repository with code, assets, resources (English first), actual starter packages, test projects+fixtures, CI, versioned schema docs, content delivery/verification walkthrough (docs/04-content.md), security/privacy docs, build/run/release instructions, original brand sources and design reference directory, and IMPLEMENTATION-STATUS.md. Include release builds if available. Final report with:
1. Implemented functionality mapped to requirements; no fake completeness.
2. Exact commands run and test counts/results, build targets and physical device OS/version.
3. Performance observed, UI review for all pages, accessibility and audio/non-interference evidence.
4. Security checks performed (parser, backup, content git blob hash + package validation); no personal network traffic.
5. Open defects/unverified environments/external dependencies (content repository/signing/account/physical tests), what to do and how to verify.
6. Explicit scope exclusions: separate publishing app/Dot pipeline, future content production, multiplayer/account/cloud sync, daily puzzle, background music, hints (beyond the owner-requested triple-tap find), achievements/favorites, tutorial, undo, pixel editor or replay. 
   
One initial approval gate only during this implementation run. Do not ask additional phase approval or stop for arbitrary decisions. Final status must be honest and concrete.
