#!/usr/bin/env bash
set -euo pipefail
dir="$RUNNER_TEMP/goodpixel-signing"
if [[ -f "$dir/profile-uuid.txt" ]]; then
  uuid=$(cat "$dir/profile-uuid.txt")
  if [[ "$uuid" =~ ^[0-9A-Fa-f-]{36}$ ]]; then
    rm -f "$HOME/Library/MobileDevice/Provisioning Profiles/$uuid.mobileprovision"
    rm -f "$HOME/Library/Developer/Xcode/UserData/Provisioning Profiles/$uuid.mobileprovision"
  fi
fi
security delete-keychain "$dir/signing.keychain-db" 2>/dev/null || true
rm -rf "$dir" "$RUNNER_TEMP/goodpixel-ipa-check"
