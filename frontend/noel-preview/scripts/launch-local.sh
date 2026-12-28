#!/usr/bin/env bash
set -euo pipefail
BASE="$(cd "$(dirname "$0")/.." && pwd)"
REPO="$(cd "$BASE/../.." && pwd)"
if curl -fsS --max-time 1 http://127.0.0.1:3091/ >/dev/null 2>&1 || curl -fsS --max-time 1 http://127.0.0.1:5088/health/live >/dev/null 2>&1; then
  printf '%s\n' 'A local preview/API is already listening. Stop that preview first to avoid using an unverified backend.' >&2; exit 1
fi
python3 "$BASE/scripts/build-contract.py" "$REPO/openapi/openapi.v1.json"
python3 "$BASE/scripts/build-preview.py"
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5088
export DevSeed__Enabled=true Providers__PaymentMode=LocalSimulation Providers__ShippingMode=LocalSimulation Providers__EmailMode=LocalSimulation Providers__AiMode=LocalSimulation CloudflareAi__Enabled=false SePayPolling__Enabled=false
if [[ -n "${DECOREX_PREVIEW_CONNECTION:-}" ]]; then export ConnectionStrings__DefaultConnection="$DECOREX_PREVIEW_CONNECTION"; fi
LOG="${TMPDIR:-/tmp}/decorex-noel-backend-$$.log"
(cd "$REPO" && exec dotnet run --project src/Decorex.Api --configuration Release --no-launch-profile) > "$LOG" 2>&1 &
API_PID=$!
cleanup(){ kill "$API_PID" 2>/dev/null || true; }
trap cleanup EXIT
trap 'exit 130' INT TERM
for ((i=0;i<120;i++)); do if curl -fsS --max-time 1 http://127.0.0.1:5088/health/ready >/dev/null 2>&1; then break; fi; if ! kill -0 "$API_PID" 2>/dev/null; then echo "Backend failed; see $LOG" >&2; exit 1; fi; sleep 1; done
curl -fsS --max-time 3 http://127.0.0.1:5088/health/ready >/dev/null || { echo "Backend not ready; see $LOG" >&2; exit 1; }
echo 'Open http://127.0.0.1:3091/#/products (local simulation only).'
echo "Backend log: $LOG"
python3 "$BASE/scripts/serve-preview.py"
