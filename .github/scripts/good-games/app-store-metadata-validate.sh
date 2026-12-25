#!/usr/bin/env bash
set -euo pipefail
python3 - "$APP_STORE_VERSION" <<'PY'
import json, sys
v=json.load(open("appstore/listing.json"))["version"]
if v!=sys.argv[1]: raise SystemExit("Requested version does not match reviewed listing.")
PY
python3 .github/scripts/app-store-listing.py validate
python3 .github/scripts/test-app-store-listing.py
python3 .github/scripts/app-store-assets.py validate
python3 .github/scripts/test-app-store-assets.py
python3 .github/scripts/app-store-prepare-release.py validate
