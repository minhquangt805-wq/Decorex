#!/usr/bin/env bash
# Compatibility alias. Backend setup is separate, isolated and explicit.
set -euo pipefail
BASE="$(cd "$(dirname "$0")/.." && pwd)"
exec python3 "$BASE/scripts/start-ui.py" "$@"
