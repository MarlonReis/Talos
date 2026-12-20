#!/usr/bin/env bash
set -euo pipefail
: "${TALOSSTEP_ATTEMPT_ID:?Missing attempt ID}"
[[ $TALOSSTEP_ATTEMPT_ID =~ ^[0-9A-Fa-f]{32}$ ]] || exit 2
marker="./.talosstep-$TALOSSTEP_ATTEMPT_ID.ready"
[[ -f $marker && ! -L $marker && $(<"$marker") == "$TALOSSTEP_ATTEMPT_ID" ]] || exit 3
rm -- "$marker"
