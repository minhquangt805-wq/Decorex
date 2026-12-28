# Decorex Noël — branch preview for local testing

This is the approved Noël HTML/CSS/JavaScript integration reference. It uses the actual ASP.NET Core API, not a mock frontend. It is a local test build, not a production deployment or final Next.js architecture.

## 1. Prepare the API

Follow the repository root README and [handoff guide](../../handoff/README.md) to start the **isolated synthetic demo API** on `http://127.0.0.1:5099`. Do not point the preview at a production database or enable live providers.

The public Git branch contains the UI's original concept artwork and synthetic test catalog. It intentionally **does not contain** the merchant's private 280-product workbook, 256 published real-catalog snapshot, real product media, customer data, provider credentials, or local database runtime. The demo product names/images/counts may therefore differ from today's reviewed local catalog, while the approved layout, animations and API behavior are the same. A separately authorized, privately delivered catalog may be imported later; do not commit it to this branch.

## 2. Run the UI (Mac, Linux or Windows)

Python 3.10+ is sufficient; no npm install, third-party Python packages, credentials or internet connection are needed for the frontend itself. From repository root:

**macOS / Linux**
```bash
python3 frontend/noel-preview/scripts/start-ui.py
```

**Windows PowerShell**
```powershell
py -3 frontend/noel-preview/scripts/start-ui.py
```

Open **http://127.0.0.1:3092/#/products** in your own browser. The launcher checks the actual API readiness and published demo catalog before opening the loopback-only same-origin proxy. It refuses to start if the API is unreachable or has no published products. No external origin is used. Ctrl+C stops only the UI server. Stop the API separately using its handoff instructions.

If testing on a machine already running Decorex, the isolated alternate API and UI ports are 15199/13092:
```bash
python3 frontend/noel-preview/scripts/start-ui.py --api-port 15199 --ui-port 13092
```
Open `http://127.0.0.1:13092/#/products`. Use the backend guide's isolated alternate DB/runtime; never reuse another developer's data or credentials. The alternate port requires a local proxy configuration marker and will not run on an arbitrary external host.

For a readiness-only check:
```bash
python3 frontend/noel-preview/scripts/start-ui.py --verify-only
```
Optionally pass `--expect-catalog N --expect-occasions N` when checking a known separately imported dataset. Do not assume the public synthetic seed has the private catalog's 256 products/11 occasions.

## 3. What to test

- Open Bộ sưu tập / Theo dịp / Đặt thiết kế riêng / Câu chuyện. Search, sort, filter and select variants using actual local API results.
- Theo dịp: larger woven Noël gift cards, smooth circular arrows, dragging, auto rotation, full-image inspector, exact occasion CTA, close via X/Esc/backdrop and reduced-motion support.
- Product details display the selected SKU's actual stock. An in-stock product opens an available SKU by default; explicitly selecting an unavailable SKU disables add/purchase. A guest can add to cart, choose/remove lines, change permitted quantities and reload the browser without signing in. The browser retains only anonymous catalog/cart fields; opening the basket checks product prices and stock again.
- The deliberate **Đăng nhập để mua hàng** button opens the real login flow and retains exact selected intent. Actual purchase/checkout remains deliberately disabled because the carrier has not been selected. There must be no real payment, order placement or shipping dispatch.
- Use only the synthetic test accounts documented in the backend handoff to inspect Customer/Seller/Owner spaces. Never paste API keys, real payment details or actual customer data.

## 4. Rebuild or verify source

The bundled `dist/index.html` is a self-contained version of the approved UI with the original seasonal artwork embedded. The live catalog is fetched through the local API; the small bundled synthetic fixtures are not the real catalog.

Source is in `dist/*.js`, `dist/*.css`, `dist/assets` and `src/index.template.html`. To regenerate the same UI from its checked-in source:

```bash
python3 frontend/noel-preview/scripts/build-preview.py
```

If the backend OpenAPI evolves, regenerate the contract with `python3 frontend/noel-preview/scripts/build-contract.py openapi/openapi.v1.json` before rebuilding. No downloaded artwork or runtime credentials are required. The older `scripts/launch-local.sh` is a compatibility alias for the UI-only launcher; it no longer starts an arbitrary database or backend.

A portable read-only browser smoke test is provided below; older specific workflow tests were written for earlier development fixtures and should not be interpreted as a guarantee that their old product/account names exist in the new synthetic seed.

## 5. Browser smoke test (optional)

Requires Node.js 22+ and a local Chromium executable. Set `DECOREX_CHROMIUM_PATH` to your own Chromium/Chrome/headless executable, and run from repository root:

```bash
DECOREX_CHROMIUM_PATH=/path/to/chromium node frontend/noel-preview/scripts/test-handoff-ui.mjs
```

On PowerShell use `$env:DECOREX_CHROMIUM_PATH = 'C:\Path\To\chrome.exe'`, then the Node command. If using alternate UI port 13092, set `DECOREX_UI_PORT=13092` (PowerShell: `$env:DECOREX_UI_PORT='13092'`).

The smoke test reads only the published demo catalog and uses an isolated browser's anonymous cart. It does not send login, order, payment, carrier, email, or other real mutating API requests. Its counts reflect the actual demo seed. No production readiness claim is implied.
