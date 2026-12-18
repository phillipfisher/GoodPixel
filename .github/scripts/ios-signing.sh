#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${APPLE_CERTIFICATE_BASE64:?Missing APPLE_CERTIFICATE_BASE64}"
: "${APPLE_CERTIFICATE_PASSWORD:?Missing APPLE_CERTIFICATE_PASSWORD}"
: "${APPLE_PROVISIONING_PROFILE_BASE64:?Missing APPLE_PROVISIONING_PROFILE_BASE64}"

dir="$RUNNER_TEMP/goodpixel-signing"
mkdir -p "$dir"
keychain="$dir/signing.keychain-db"
password=$(openssl rand -hex 32)
printf '::add-mask::%s\n' "$password"
printf '%s' "$APPLE_CERTIFICATE_BASE64" | base64 -D > "$dir/distribution.p12"
printf '%s' "$APPLE_PROVISIONING_PROFILE_BASE64" | base64 -D > "$dir/app.mobileprovision"

# A separate temporary keychain keeps the owner's identity out of the login keychain.
security create-keychain -p "$password" "$keychain"
security set-keychain-settings -lut 21600 "$keychain"
security unlock-keychain -p "$password" "$keychain"
security list-keychains -d user -s "$keychain"
security import "$dir/distribution.p12" -k "$keychain" -P "$APPLE_CERTIFICATE_PASSWORD" \
  -T /usr/bin/codesign -T /usr/bin/security -f pkcs12
security set-key-partition-list -S apple-tool:,apple: -s -k "$password" "$keychain" >/dev/null
rm -f "$dir/distribution.p12"

# Apple Distribution certificates use Apple's WWDR intermediate. Install from Apple
# if the runner cannot resolve a valid signing identity with its existing trust chain.
if ! security find-identity -v -p codesigning "$keychain" | grep -q 'Apple Distribution:'; then
  curl --fail --silent --show-error --location --retry 3 \
    https://www.apple.com/certificateauthority/AppleWWDRCAG3.cer -o "$dir/wwdr.cer"
  security import "$dir/wwdr.cer" -k "$keychain" -t cert
fi
security find-identity -v -p codesigning "$keychain" > "$dir/identities.txt"
security cms -D -i "$dir/app.mobileprovision" -o "$dir/profile.plist"

# Compare the supplied certificate with the exact App Store provisioning profile.
python3 - <<'PY'
import datetime
import hashlib
import os
from pathlib import Path
import plistlib
import re
import shutil

root = Path(os.environ["RUNNER_TEMP"]) / "goodpixel-signing"
p = plistlib.loads((root / "profile.plist").read_bytes())
team = os.environ["APPLE_TEAM_ID"]
bundle = os.environ["APP_BUNDLE_ID"]
e = p["Entitlements"]
def require(ok, reason):
    if not ok:
        raise SystemExit(reason)

expiry = p["ExpirationDate"]
require(expiry.replace(tzinfo=datetime.timezone.utc) > datetime.datetime.now(datetime.timezone.utc),
        "Provisioning profile has expired.")
require(team in p["TeamIdentifier"] and e.get("com.apple.developer.team-identifier") == team,
        "Provisioning profile is not from the expected Apple team.")
require(e.get("application-identifier") == f"{team}.{bundle}",
        "Provisioning profile does not match the registered explicit bundle ID.")
require(e.get("get-task-allow") is False and not p.get("ProvisionedDevices") and not p.get("ProvisionsAllDevices"),
        "Not an App Store distribution profile (development, ad hoc or enterprise).")
# SHA-1 here is Apple's identity fingerprint, not a security signature.
allowed = {hashlib.sha1(cert, usedforsecurity=False).hexdigest().upper() for cert in p["DeveloperCertificates"]}
matches = [(fingerprint, name) for fingerprint, name in
           re.findall(r'([0-9A-F]{40}) "([^"]+)"', (root / "identities.txt").read_text())
           if fingerprint in allowed and name.startswith("Apple Distribution:")]
require(len(matches) == 1, "Expected exactly one valid Apple Distribution private-key identity matching the profile.")
uuid = p["UUID"]
require(bool(re.fullmatch(r"[0-9a-fA-F-]{36}", uuid)), "Invalid provisioning profile UUID.")
(root / "profile-uuid.txt").write_text(uuid)
# Support both Xcode's current location and the .NET iOS provisioning-profile locator.
for directory in (Path.home() / "Library/MobileDevice/Provisioning Profiles",
                  Path.home() / "Library/Developer/Xcode/UserData/Provisioning Profiles"):
    directory.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "app.mobileprovision", directory / f"{uuid}.mobileprovision")
with open(os.environ["GITHUB_ENV"], "a", encoding="utf-8") as f:
    f.write(f"SIGNING_IDENTITY={matches[0][1]}\nPROFILE_UUID={uuid}\n")
print(f"Matched a valid Apple Distribution identity and App Store profile; expiration {expiry.date()}.")
PY
