# Frontend Integration Guide (Next.js + React + TypeScript)

Target: **core-only integration handover** · Backend Stack: **ASP.NET Core Web API (.NET 10) + PostgreSQL 16 + EF Core + ASP.NET Core Identity + SignalR** · Security: **no vulnerable NuGet packages reported by the current audit sources**, JWT revocation, magic-byte media upload validation, rate limiting, and real + simulation provider adapters.

This guide provides everything a frontend developer needs to clone `Decorex`, run the backend locally without external credentials, generate TypeScript types from OpenAPI, authenticate, and test all implemented business workflows.

---

## 1. Quick Start (Clean Clone → Running API)

```bash
git clone --branch feat/core-verified-handover https://github.com/minhquangt805-wq/Decorex.git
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

1. **JWT Bearer (`Authorization: Bearer <accessToken>`)** — returned by `POST /api/v1/auth/login` and `POST /api/v1/auth/verify-email` after successful verification. Registration returns an OTP challenge, not an authenticated session. Ideal for Next.js Route Handlers (BFF), Swagger UI, and automated tests.
2. **ASP.NET Core Identity HttpOnly Cookie (`decorex.auth`, `SameSite=Lax`)** — issued automatically when `issueCookie: true` (default) on `POST /api/v1/auth/login`. Cleared via `POST /api/v1/auth/logout`.

- **Development CORS:** Configured in `appsettings.Development.json` (`Cors:AllowedOrigins`) for `http://localhost:3000` and `http://127.0.0.1:3000` with `AllowCredentials()`.
- **Cookie mutation:** fetch `GET /api/v1/auth/csrf-token`; send its `requestToken` as the `X-CSRF-TOKEN` header for authenticated unsafe HTTP requests, retain cookies, and reacquire after authentication changes.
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


## Core handover additions

Use the exported `openapi/openapi.v1.json` (168 paths, 209 schemas), not a previous UI prototype schema. The Noël visual reference remains separate.

- Registration: fetch current mandatory policy versions, register with explicit acceptances, then `verify-email` with six-digit code. `devVerificationOtp` exists only in simulation; never expect it with live SMTP. Honor resend cooldown, expiry and MFA challenges.
- Policy reacceptance: use the actual effective version and `contentHashSha256`; draft or stale acceptance cannot authorize new checkout. Show the remediation route while preserving selection.
- Order creation: reuse the same `idempotencyKey` only for the exact same checkout payload. Treat conflict as a state change, not permission to silently retry a modified order.
- Large quantity requests: accepted proposal version must match `expectedLargeQuantityProposalVersion`; pricing, capacity and payment amounts are server-owned. No stock allocation before confirmed conversion.
- Exchange: send the `expectedQuoteVersion` displayed to the customer; return cases require the specific `orderItemId` and `affectedQty`. Show refund pending/approved/unknown/failed as distinct from executed.
- Reviews: upload correct scoped media and send `mediaIds`; private custom evidence requires explicit public consent. Never link raw private upload URLs into a public product card.
- Membership: `currentTierCode` is a finalized assignment; `tierAssessmentPending` distinguishes the transition window from current spend progress. Zero-score inherited ranks do not earn rewards.
- Local providers are simulations; live bank polling, carrier status ingest, SMTP/AI activation and legal/production gates are not implied by this branch. See `DOT_ACCEPTANCE_STATUS.md`.


### Second-review contract changes
- `POST /api/v1/ai/ask` may include an explicit own-order `orderId` for local verified facts. Use a logged-in Customer token; never assume another order ID is accessible. `consentToExternalAi` defaults false; real provider processing requires a separate informed user action. An unavailable provider returns a read-only FAQ response, not a successful AI generation. Escalation must send only the chosen summary, optional selected media and authorized linked resource IDs.
- For custom orders `totalAmountVnd` and `immediateOnlinePaymentVnd` exclude pending estimated shipping; display `confirmedShippingFeeVnd` and `unconfirmedShippingEstimateVnd` visibly as separate amounts. Never render a payable QR for a PendingEstimateShipping obligation.
- Customer shipment fee projections deliberately return null for internal actual carrier fee and seller variance. Do not infer zeros from null.
- Return/exchange refund approval is subject to same-order case, inspection/eligibility and original line credit; rejected exchange paid differences can only enter explicit refund review.

## Current contract changes — custom agreement commitment clock

- Custom request DTO adds nullable `commitmentSatisfiedAtUtc` and `committedDeadlineUtc` (UTC ISO 8601). `desiredDate` remains the customer's original requested date, never the confirmed promise. Display actual deadline in VN timezone; the persisted deadline is the exclusive next VN midnight after the promised date. Null means not verified/legacy unknown, not “today”.
- The backend begins the clock from the exact approved design, accepted quote and verified deposit (or eligible confirmed zero-deposit agreement), not by clicking Start production. Accepted changes update the committed deadline, not the commitment-start timestamp. Never infer payment from a screenshot or a UI badge.
- If checkout rejects a stale selection or unpublished product, refresh the cart; do not silently substitute products. If late payment, changed voucher terms or duplicate custom conversion requires review, show the server's Action Center state rather than “paid/confirmed”.
- Use the current OpenAPI snapshot, migration 028, separate test accounts and LocalSimulation for frontend work. Provider-hosted smoke evidence and activation limits are recorded in [LIVE_PROVIDER_VERIFICATION.md](LIVE_PROVIDER_VERIFICATION.md); actual provider roles/credentials are not part of the clone. Do not display or ship real customer information or activate production from the UI reference.
- See [CORE_ADVERSARIAL_GATE.md](CORE_ADVERSARIAL_GATE.md) for invariant-based acceptance, known boundaries and regression evidence.

## Current contract: password recovery via email OTP

Use the current exported OpenAPI snapshot (172 paths, 214 schemas). All paths below are POST and anonymous, under `/api/v1/auth/password-reset`:

1. `/request` or `/resend`: `{ "email": "customer@example.invalid" }`. A generic 200 response has `sent: true`, `otpExpiresAtUtc`, `nextResendAtUtc`, and optional `devOtp`. Show “If this account is eligible, a verification code will be sent” rather than confirming an account exists or delivery succeeded. Disable resend for 60 seconds; server independently suppresses requests in cooldown. Public timestamps are UI timer hints, not proof that a new challenge was issued. The code is valid for ten minutes from issuance and has at most five failed attempts. Never rely on `devOtp` outside development simulation, or expose it to live users.
2. `/verify`: `{ "email": "...", "code": "012345" }` (six ASCII digits, string preserving leading zeros). Successful 200 returns `resetToken` and `expiresAtUtc` for a five-minute grant. A wrong, unknown, expired, exhausted or replayed challenge returns generic `INVALID_OTP` (400); rate limiter may return 429. Keep the grant only in ephemeral component memory, not localStorage, URL, telemetry or console logs. It is not a login token or password.
3. `/complete`: `{ "email": "...", "resetToken": "...", "newPassword": "..." }` -> 204, then direct user to sign in again; do not assume a session is issued. Invalid/expired/used grants -> `INVALID_RESET_TOKEN` 400; password rule failure -> `PASSWORD_RESET_FAILED` 400. Confirm the new password client-side, then send one password. Identity requires at least eight characters including uppercase, lowercase and digit; symbol optional. The reset does not disable enrolled authenticator MFA. Successful reset revokes existing sessions. Resending after the cooldown issues a new challenge and invalidates the older code/grant.

Registration still has its own `/auth/register`, `/auth/verify-email`, `/auth/resend-verification` routes; the register DTO has one password and the UI compares confirmation locally. Login with enabled authenticator MFA first returns `MFA_REQUIRED` (401) only after correct credentials, then submit the same login request with `totpCode` or `recoveryCode`; never send or display it as an email code. Legacy `/auth/forgot-password` and `/auth/reset-password` remain available for clients using the opaque Identity-token flow, not the numeric-code UI.

Local mail is simulated. Live SMTP credentials, provider delivery and production operation remain separate verification gates.

### Showroom physical-stock filter (separate from fulfillment)

For the public showroom/collection, use optional `showroomStock` on `GET /api/v1/catalog/products`:

- `showroomStock=all`: regular catalog products with at least one active variant; excludes `CustomTemplate`.
- `showroomStock=inStock`: regular products with an active variant having positive available stock (`OnHandQty - ReservedQty - CommittedQty`). This same active variant must match selected color, size, price and any existing `availability` filters.
- `showroomStock=outOfStock`: regular products with active variants and **no** active variant having positive available physical stock. Includes both `MadeToOrder` and `Unavailable`; selected color/size/price/availability still match a single active variant. An inactive stocked variant cannot make the product physically available.
- Values are case-insensitive. An unsupported nonempty value returns 400 `INVALID_SHOWROOM_STOCK`. All filters apply on the server before page count/pagination. Omitting `showroomStock` leaves the existing `availability` filter semantics unchanged, including custom templates and per-variant fulfillment statuses.

Use `all` even for an unfiltered showroom (do not omit the parameter). Do not model out-of-stock as `availability=MadeToOrder,Unavailable`: a mixed-variant product could match that legacy filter while retaining its aggregate InStock badge. Physical out-of-stock is not synonymous with unpurchasable: a variant with enabled remaining backorder capacity can still be added to cart or ordered as made-to-order; choose the buy CTA from the selected variant and revalidate capacity at checkout. Custom designs use their separate quote flow. This does not change catalog facets, inventory/checkout semantics or permissions.

### Local follow-up: cart while purchasing is paused

- Cart GET/add/remove/PATCH quantity/guest merge remain available to an authenticated Customer while purchasing is paused. Cart does not reserve stock, generate an order/QR or quote shipping. Checkout/Buy Now order creation remains blocked by the existing store/provider readiness gate; show a clear unavailable/paused state.
- Add and merge enforce a cumulative maximum of 100 units per SKU line (same bound as existing request DTOs). Duplicate entries in a guest merge are grouped and the aggregate is checked. `400 CART_QUANTITY_LIMIT` means reduce quantity and retry; merge is atomic, never silently partially saved on a quantity error. The merge continues to skip invalid/unavailable/draft/hidden/discontinued/custom-template SKUs. Previously added hidden/discontinued/inactive items are returned as `Unavailable`, cannot be increased, and can still be reduced or removed.
- Server uses the same PostgreSQL commerce transaction lock for cart creation/mutation and selected-cart checkout; simultaneous requests do not create duplicate carts or lose increments. Existing API routes and DTO shape are unchanged; stock, payment and shipping state transitions are unchanged. Test database only, no live provider calls or public host update.

### Catalog displayed-price sorting

`sortBy=price_asc` and `sortBy=price_desc` both order by the `ProductSummaryDto.minPriceVnd` displayed by catalog cards: the minimum price among active variants, independent of optional variant matching filters. Inactive variants never affect displayed price; legacy no-active-variant summary uses zero, while showroom filtering excludes such products entirely. Equal price ties are ordered by product ID before pagination. Same-variant filtering semantics and product availability remain unchanged.


### Public homepage best sellers

`GET /api/v1/catalog/best-sellers` — anonymous, read-only, no parameters. A JSON array of up to three `{ rank, soldQuantity, product }` entries where `product` is the existing `ProductSummaryDto`. Rankings are lifetime retained delivered units (net of confirmed return/exchange; settled return refunds), aggregated across variants; simulation payments, unfinished orders and hidden/non-catalog products do not qualify. Render an editorial discovery group without rank labels when the array is empty, or omit the group. Never invent sales, rank or product count. Handle a failed fetch as unavailable rankings, not zero sales, and use real public catalog links.
