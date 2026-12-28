# Local Noël test handoff (public-safe)

This branch contains the approved Noël UI and reviewed backend. It is **not a hosted or real purchasing release**. The local catalog reproduced by this guide consists of 280 wholly artificial products, 2,944 artificial SKU variants, 256 published products, 24 drafts, eight categories and 11 occasion tags. It is deliberately not the merchant’s actual product names, prices, stock, supplier photos, product rights or contact data. Original concept art illustrates the demo. Availability, mixed variant stock, sorting/pagination, selected cart persistence and role separation are testable. No direct checkout, real payment or delivery is enabled. Do not connect real accounts or providers.

**Manual Vietnamese UAT:** [Sổ tay kiểm thử từng vai Guest, Customer, Seller, Owner và đơn hàng mô phỏng](UAT-VI.md).

## Prerequisites
- Git, .NET **10 SDK** (`dotnet --version` starts with 10), Python **3.10+**.
- Docker Desktop/Engine with Compose v2 running. The dedicated PostgreSQL 16 container binds only to **127.0.0.1:55441**, and first startup downloads the official Postgres image if it is not already present.
- Your local machine needs ports 5099 and 3092 free. No npm install is needed for the bundled HTML UI.

## Recommended first launch — one terminal

Use a NEW clone directory and a fresh dedicated demo database/volume. If an earlier demo is running, stop its API/UI and the old Compose project with `docker compose -p decorex-noel-handoff -f handoff/compose.yml stop` (no volume deletion). This release uses the new Compose project `decorex-noel-ready-handoff` to preserve the old test data. Never reuse its database without the corresponding local runtime marker; the launcher intentionally refuses unknown existing databases.

From a fresh clone run `python3 handoff/run-local.py` (Windows: `py -3 handoff/run-local.py`). Keep this terminal open; it supervises PostgreSQL setup, API readiness, synthetic catalog import if empty, and UI. Open the printed loopback URL. Ctrl+C stops its API/UI while retaining the DB.

Set `DECOREX_CHROMIUM_PATH` and add `--smoke` for the read-only browser smoke; `--verify-full` additionally runs synthetic-only mutating browser regression on the guarded handoff database. Use `--existing-postgres` only for documented isolated PG 55440/15199/13092. No provider credentials or production launch.

## Alternative first launch — three terminals
Clone:
```bash
git clone --branch feat/noel-ready-test-handover --single-branch https://github.com/minhquangt805-wq/Decorex.git
cd Decorex
docker compose -f handoff/compose.yml up -d --wait
```
Keep terminal 1 running the API:
```bash
python3 handoff/start-api.py
```
On Windows PowerShell use `py -3 handoff/start-api.py` (or `python` if Python is installed under that name). The startup helper builds Release, checks its dedicated database, migrates the fresh database and creates the synthetic Owner, with Development and LocalSimulation only. Wait until the API is ready at http://127.0.0.1:5099/health/ready (Healthy).

In terminal 2, from the same clone directory, generate/import the synthetic data, including the Seller and verified Customer:
```bash
python3 handoff/import-demo.py
```
Windows: `py -3 handoff/import-demo.py`. Keep the API running until the script prints READY. This is a one-time seed (a complete rerun verifies unchanged rows; after testing Seller edits, an intentionally changed seed will fail comparison rather than silently overwrite user edits). Each run checks the media bytes and public totals. Do not pass any external bundle unless the owner supplies it privately with redistribution rights; such a bundle is not part of this branch. Never commit it or point this importer at a production API.

In terminal 3 start the local frontend:
```bash
python3 frontend/noel-preview/scripts/start-ui.py --expect-catalog 256 --expect-occasions 11
```
Windows: `py -3 frontend/noel-preview/scripts/start-ui.py --expect-catalog 256 --expect-occasions 11`.
Open **http://127.0.0.1:3092/** in your browser. The same-origin loopback proxy serves the approved UI and local API. It refuses external hosts.

## Synthetic accounts (only this demo)
| Role | Email | Password |
|---|---|---|
| Customer | customer-demo@example.invalid | NoelCustomerDemo!123 |
| Seller | seller-demo@example.invalid | NoelSellerDemo!123 |
| Owner | owner-demo@example.invalid | NoelOwnerDemo!123 |

These publicly documented passwords are intentionally synthetic demo values, not credentials for the deployed shop, real accounts, provider accounts, or another developer's environment. All three roles are distinct. Registration, forgot-password verification codes and reset use Development simulation, not real email. AI is simulated, no live AI request. Payment and shipping remain unverified and store paused.

## Verify and stop
The API health is at http://127.0.0.1:5099/health/ready, Swagger at http://127.0.0.1:5099/swagger. Follow [frontend preview guide](../frontend/noel-preview/README.md) for UI workflows. To stop, use Ctrl+C in each of the API and UI terminals, then `docker compose -f handoff/compose.yml stop`. The isolated database is retained. Restart: Compose up, start API, start UI; no re-import required. Local runtime including random generated JWT/webhook secrets is ignored in `handoff/.runtime/`. Never publish runtime files. Do not use these demo scripts or defaults for production. The dedicated PostgreSQL volume persists until you intentionally delete it.

Automated core test (separate disposable `decorex_test`, NOT the catalog database):
```bash
DECOREX_TEST_CONNECTION="Host=127.0.0.1;Port=55441;Database=decorex_test;Username=postgres;Password=postgres_dev_only" dotnet test Decorex.slnx -c Release
```
PowerShell:
```powershell
$env:DECOREX_TEST_CONNECTION = "Host=127.0.0.1;Port=55441;Database=decorex_test;Username=postgres;Password=postgres_dev_only"
dotnet test Decorex.slnx -c Release
```
Backend can build without the frontend and API test fixture remains isolated. See [production readiness backlog](../docs/PRODUCTION_READINESS_BACKLOG.md). The handoff is not a new hosting release.

Developer alternative for isolation when existing approved loopback PostgreSQL is on 55440: `python3 handoff/start-api.py --pg-port 55440 --api-port 15199 --ui-port 13092` from a fresh handoff folder; default friend setup uses 55441 and dedicated Compose. This alternative creates a new exact `decorex_noel_handoff` database, refuses an existing one without a matching local marker, and never reuses another catalog database. Use `--api-port 15199 --ui-port 13092` on the UI launcher too.
