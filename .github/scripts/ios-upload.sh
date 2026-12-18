#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${APP_STORE_CONNECT_ISSUER_ID:?Missing APP_STORE_CONNECT_ISSUER_ID}"
: "${APP_STORE_CONNECT_KEY_ID:?Missing APP_STORE_CONNECT_KEY_ID}"
: "${APP_STORE_CONNECT_PRIVATE_KEY:?Missing APP_STORE_CONNECT_PRIVATE_KEY}"
if [[ ! "$APP_STORE_CONNECT_KEY_ID" =~ ^[A-Za-z0-9]+$ ]]; then
  echo "::error::Invalid App Store Connect key ID."; exit 1
fi
export API_PRIVATE_KEYS_DIR="$HOME/.appstoreconnect/private_keys"
mkdir -p "$API_PRIVATE_KEYS_DIR"
key="$API_PRIVATE_KEYS_DIR/AuthKey_${APP_STORE_CONNECT_KEY_ID}.p8"
trap 'rm -f "$key"' EXIT
printf '%s\n' "$APP_STORE_CONNECT_PRIVATE_KEY" | tr -d '\r' > "$key"
chmod 600 "$key"
openssl pkey -in "$key" -noout >/dev/null
unset APP_STORE_CONNECT_PRIVATE_KEY
# No beta-only flag: the same processed build can later be selected for public review.
xcrun altool --upload-app --type ios --file artifacts/ios/GoodPixel.ipa \
  --apiKey "$APP_STORE_CONNECT_KEY_ID" --apiIssuer "$APP_STORE_CONNECT_ISSUER_ID" \
  --output-format json
