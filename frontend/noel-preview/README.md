# Decorex Noël — integrated UI reference (local only)

This branch is separate from `feat/core-verified-handover`. It contains the same core commit plus the experimental HTML/CSS/JavaScript Christmas UI in this folder. It is a design and integration reference, not the final Next.js UI or production deployment.

## Run from a clean clone

Requires .NET 10, PostgreSQL 16 (Docker Compose or existing local DB), Python 3 and curl. No provider credentials are required. From repository root:

```bash
docker compose up -d
bash frontend/noel-preview/scripts/launch-local.sh
```

Open http://127.0.0.1:3091/#/products. The API listens on 127.0.0.1:5088 and the proxy on 127.0.0.1:3091; the script aborts if either is already occupied. Alternate local development database: set `DECOREX_PREVIEW_CONNECTION` in your shell to the PostgreSQL connection string for a **synthetic** database before launching. The default uses the development settings in the core. No production or real customer data, no real payment or carrier, no email/AI egress. Password recovery OTP appears only in the explicitly local Development simulation for testing.

The file `api-contract.json` is derived from the tracked `openapi/openapi.v1.json` by `scripts/build-contract.py`. `dist/index.html` is generated from source scripts, CSS, synthetic fixtures and original concept assets by `scripts/build-preview.py`. The launcher re-builds both to keep the UI and API contract synchronized.

## Workflow

- Backend fixes: commit and test on `feat/core-verified-handover`.
- UI changes: commit on `feat/ui-noel-preview`; merge verified core updates into the UI branch, never merge UI into core-only.
- PostgreSQL runtime data and credentials are not versioned. Fresh clone uses synthetic Development seed, not another developer's local DB. The 280-product catalog spreadsheet is a snapshot and is not automatically imported or asserted to be live stock.

The intended showroom labels are **Có sẵn / Hết hàng** from actual backend availability and regular product catalog excludes CustomTemplate. The separate design-request route remains. A made-to-order item can explicitly be ordered when eligible, not falsely shown as in stock. Backend still validates availability, quote, money, and role permissions.

References: MotionSites Loopwell and Reelmark; holiday editorial motifs from Miu Miu Holiday Diary and Weekend Max Mara. Local concept art retained. Neither source code nor imagery from design inspirations is copied.

## Browser smoke tests

With the local preview running, set `DECOREX_CHROMIUM_PATH` to your Chromium/headless shell executable (or put `chromium` on PATH), then from this directory run:

```bash
node scripts/test-noel-filter.mjs
node scripts/test-noel-occasion-scope.mjs
node scripts/test-noel-commerce-design.mjs
node scripts/test-noel-auth-recovery.mjs
```

Tests require a seeded synthetic Development database. Auth test creates only a new random `.local` test user, resets that account, and never sends a real email. Screenshots, logs and test data are not committed. Catalog uses paginated API results (24 products per page); a bookmarked product outside the first page loads detail directly by slug.
