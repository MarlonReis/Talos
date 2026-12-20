#!/usr/bin/env bash
set -euo pipefail
: "${TALOSSTEP_ATTEMPT_ID:?Missing attempt ID}"
[[ $TALOSSTEP_ATTEMPT_ID =~ ^[0-9A-Fa-f]{32}$ ]] || exit 2
marker="./.talosstep-$TALOSSTEP_ATTEMPT_ID.ready"
# Write only the marker for this attempt in the demo directory.
( set -o noclobber; printf '%s\n' "$TALOSSTEP_ATTEMPT_ID" > "$marker" )
