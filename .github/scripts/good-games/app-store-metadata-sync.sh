#!/usr/bin/env bash
set -euo pipefail
if [[ "$APPLY_CHANGES" == "true" ]]; then
  args=(apply)
  [[ "$UPLOAD_SCREENSHOTS" != "true" ]] || args+=(--reuse-existing-assets)
else
  args=(preview)
fi
python3 .github/scripts/app-store-prepare-release.py "${args[@]}"
