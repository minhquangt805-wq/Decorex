# Frontend Integration Guide (Next.js + React + TypeScript)

Target Milestone: **`v0.2.0-backend-complete`** · Backend Stack: **ASP.NET Core Web API (.NET 10) + PostgreSQL 16 + EF Core + ASP.NET Core Identity + SignalR** · Security: **0 NuGet CVEs**, JWT revocation, magic-byte media upload validation, rate limiting, and real + simulation provider adapters.

This guide provides everything a frontend developer needs to clone `Decorex`, run the backend locally without external credentials, generate TypeScript types from OpenAPI, authenticate, and test all implemented business workflows.

---

## 1. Quick Start (Clean Clone → Running API)

```bash
git clone https://github.com/minhquangt805-wq/Decorex.git
cd Decorex

# 1. Start PostgreSQL 16 via Docker Compose
docker compose up -d

# 2. (Optional) Copy env template for local overrides
cp .env.example .env

# 3. Run the API (auto-applies EF Core migrations & reproducible Dev seed data in Development)
dotnet run --project src/Decorex.Api
```

- **Swagger UI:** `http://localhost:5188/swagger` (or the HTTP port printed by `dotnet run`)
- **Live OpenAPI 3.x JSON:** `http://localhost:5188/swagger/v1/swagger.json`
- **Committed OpenAPI Snapshot:** `openapi/openapi.v1.json`
- **Health Checks:** `GET /health/live` (liveness) and `GET /health/ready` (PostgreSQL connectivity)

---

## 2. TypeScript Client & Type Generation (OpenAPI)

Generate strict TypeScript types directly from the committed or live OpenAPI schema:

```bash
# Option A: From committed snapshot (works even before starting the backend)
npx openapi-typescript ./openapi/openapi.v1.json -o ./src/types/decorex-api.d.ts

# Option B: From live running backend
npx openapi-typescript http://localhost:5188/swagger/v1/swagger.json -o ./src/types/decorex-api.d.ts
```

Pair with `openapi-fetch` in Next.js:

```ts
import createClient from "openapi-fetch";
import type { paths } from "@/types/decorex-api";

export const api = createClient<paths>({
  baseUrl: process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5188",
  credentials: "include", // sends HttpOnly auth cookie when using cookie mode
});
```

---

## 3. Authentication, Sessions & CORS

The backend supports **both** authentication strategies via a smart policy scheme:

1. **JWT Bearer (`Authorization: Bearer <accessToken>`)** — returned by `POST /api/v1/auth/login` and `POST /api/v1/auth/register`. Ideal for Next.js Route Handlers (BFF), Swagger UI, and automated tests.
2. **ASP.NET Core Identity HttpOnly Cookie (`decorex.auth`, `SameSite=Lax`)** — issued automatically when `issueCookie: true` (default) on `POST /api/v1/auth/login`. Cleared via `POST /api/v1/auth/logout`.

- **Development CORS:** Configured in `appsettings.Development.json` (`Cors:AllowedOrigins`) for `http://localhost:3000` and `http://127.0.0.1:3000` with `AllowCredentials()`.
- **Important:** Never expose or persist JWTs in insecure storage in production; prefer Next.js BFF or `HttpOnly` cookies.

### Development-Only Seed Accounts (Blocked in Production)

| Role | Email | Password | Permissions |
|---|---|---|---|
| **Owner** | `owner@decorex.local` | `DevPassword@123` | Seller account administration (`/api/v1/owner/sellers/*`), `OwnerLegal` policies, read-only analytics & audit log. **Cannot** edit prices, stock, store commercial settings, or private custom threads (`403`). |
| **Seller** | `seller@decorex.local` | `DevPassword@123` | Full store settings, catalog/inventory, custom quotes/proofs, shipping/COD, refunds, vouchers, CMS, `SellerCommercial` policies. **Cannot** manage Seller accounts or view audit log (`403`). |
| **Customer 1** | `customer1@decorex.local` | `DevPassword@123` | Hanoi default address, seeded private Custom Design Request, notifications. |
| **Customer 2** | `customer2@decorex.local` | `DevPassword@123` | Ho Chi Minh City default address (use to verify cross-customer `403` isolation). |

---

## 4. Standardized Error Responses & `PREREQUISITE_MISSING`

All errors return RFC 7807 / 9457 `ProblemDetails` JSON with a machine-readable `code` and `traceId`:

```json
{
  "type": "https://decorex.local/errors/prerequisite_missing",
  "title": "PREREQUISITE_MISSING",
  "status": 409,
  "detail": "A valid Vietnam delivery address (Province/Ward) is required before checkout.",
  "code": "PREREQUISITE_MISSING",
  "traceId": "0HN...",
  "missingKeys": ["CustomerAddress"],
  "remediationRoute": "/account/addresses"
}
```

| HTTP Status | `code` | Frontend Action |
|---|---|---|
| `400` | Validation / `INVALID_LOCALITY` / `INSUFFICIENT_CAPACITY` / `REFUND_EXCEEDS_PAID_BALANCE` | Show field or banner error |
| `401` | `INVALID_CREDENTIALS` / Unauthenticated | Redirect to login with `returnUrl` |
| `403` | `FORBIDDEN` | Show unauthorized state (never rely on hiding buttons alone) |
| `404` | `NOT_FOUND` | Show not-found state |
| `409` | `PREREQUISITE_MISSING` | Show banner/CTA linking to `remediationRoute` with safe `returnUrl` |
| `503` | `EXTERNAL_PROVIDER_UNAVAILABLE` | Show degraded/retryable state (`retryable: true`) |

---

## 5. Pagination, Filtering & Sorting Contract

Paginated endpoints (`GET /api/v1/catalog/products`, `GET /api/v1/orders`, `GET /api/v1/reviews/product/{productId}`, `GET /api/v1/audit-events`) return:

```json
{
  "items": [],
  "page": 1,
  "pageSize": 20,
  "totalCount": 4,
  "totalPages": 1
}
```

- `GET /api/v1/catalog/products` supports `?search=&category=&occasion=&sortBy=price_asc|price_desc|oldest|newest&page=1&pageSize=20`.
- All monetary fields are **integer VND (`number` / `int64`)** — never floats.

---

## 6. Real-Time Communication Contract (SignalR)

- **Hub Endpoint:** `/hubs/commerce`
- **Auth:** Pass JWT via `?access_token=<jwt>` or send the `decorex.auth` cookie.
- **Client → Server Methods:** `JoinCustomRequestGroup(customRequestId: string)`
- **Server → Client Events:**
  - `NotificationReceived`
  - `CustomMessageReceived` (`CustomDesignMessageDto`)
  - `OrderStatusChanged` (`{ id, orderNumber, status }`)

---

## 7. Testing Simulated External Providers Locally

- **SePay Payment Webhook Simulation:** After `POST /api/v1/orders`, copy `obligations[0].paymentReference` and `amountVnd`, then send:
  ```bash
  curl -X POST http://localhost:5188/api/v1/webhooks/sepay \
    -H "Authorization: Apikey dev-sepay-webhook-secret" \
    -H "Content-Type: application/json" \
    -d '{"id":"SIM-EVT-001","transferType":"in","transferAmount":105000,"content":"CK <PAYMENT_REF>","gateway":"SIM","accountNumber":"000"}'
  ```
- **GHN Shipping Simulation:** Automatically computes deterministic integer-VND rates and generates `GHN-SIM-*` tracking codes.

---

## 8. Capability Maturity Matrix (Honest Status)

| Capability | Status | Notes |
|---|---|---|
| Identity, Roles (`Owner`/`Seller`/`Customer`), Invites, Lock/Unlock, Authz Matrix | **Implemented & Tested** | Verified via xUnit + PostgreSQL |
| Onboarding Checklists, Seller StoreSettings, Two-Tier Vietnam Locality (`Province` → `Ward`) | **Implemented & Tested** | Strict server-side ward-in-province validation |
| Catalog, Occasions, Stocked/Backorder/Custom, Inventory Adjustment | **Implemented & Tested** | Availability badge derived server-side |
| Custom Design Requests, Private Thread, Revisions, Quotes, Proofs, Commercialization Consent | **Implemented & Tested** | Strictly isolated to owning Customer + Seller |
| Mixed Cart, Split/Combined Checkout, Voucher Largest-Remainder, Orders | **Implemented & Tested** | Integer VND `BIGINT` arithmetic |
| SePay VietQR & Webhook Idempotency / Unmatched Preservation | **Simulated (`LocalSimulation`)** | Real SePay Sandbox/Live credentials NOT yet verified (Gate G4) |
| GHN Shipping Quotes, Dispatch, Q04 Custom Adjustment, Q08 Seller Variance, COD Settlement | **Simulated (`LocalSimulation`)** | Real GHN Staging/Live credentials NOT yet verified (Gate G4) |
| After-Sales Cases, Inspection-Gated Restock, Refund Cap & Idempotency | **Implemented & Tested** | Manual/simulated refund execution; no live bank payout |
| Verified Reviews, Membership Tiers, Vouchers, Masked Leaderboard, Notifications, CMS, Policies, Analytics, Audit | **Implemented & Tested** | `PolicyAuthorityScope` enforced server-side |
| Free Read-Only AI Support | **Simulated (`LocalSimulation`)** | Read-only; no live AI API key configured yet |
| Visual Frontend (Next.js / React / TypeScript) | **Deferred** | To be built separately against this backend foundation |
