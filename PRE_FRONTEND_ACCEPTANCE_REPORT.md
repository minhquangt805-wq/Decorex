# Pre-Frontend Acceptance Test Report (`v0.2.0-backend-complete` → `v0.2.1-pre-frontend-accepted`)

**Date:** 2026-12-27  
**Backend Under Test:** `Decorex.Api` (`.NET 10` ASP.NET Core Web API + PostgreSQL 16 + EF Core 10 + ASP.NET Core Identity + SignalR)  
**Final Verdict:** **`READY FOR UI`**

---

## 1. Requirement-to-Test Traceability

| Requirements / Decisions | Test Method(s) | Status |
|---|---|---|
| `FR-01`, `FR-02`, `B09`, `ADR-08` (Identity, Dual Auth, Owner/Seller/Customer separation, JWT revocation, password recovery) | `AuthorizationBoundaries_OwnerSellerCustomer_AreEnforcedServerSide`, `Onboarding_SellerInvite_LockUnlock_...`, `SecurityAndOperations_JwtRevocation_...`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-03`, `FR-04`, `B02`, `B03` (Catalog, Occasions, PackingProfiles, Stocked/Backorder/Custom, availability badges) | `EndToEnd_MixedOrder_...`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-05`, `FR-06`, `B08`, `Q07`, `A06` (Stock/backorder reservations, concurrency oversell prevention, global cap, expiry release) | `Concurrency_StockOversellGuard_And_SingleUseVoucher_AreEnforcedUnderParallelLoad`, `StateTransitions_...ExpiredHold_...` | **PASS** |
| `FR-07`–`FR-11`, `B04`–`B06`, `Q10`, `ADR-06` (Private custom design, revisions, quotes, proofs, commercialization consent -> draft product, private media isolation & magic-byte validation) | `CustomDesignFlow_CommercializationConsent_And_Q04ShippingAdjustment_Work`, `PrivateMediaGateway_EnforcesResourceIsolation_PerAdr06`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-12`, `FR-13`, `B07`, `B11`, `Q03` (Cart update, guest cart merge, mixed orders, split/combined delivery, item preparation status, voucher largest-remainder integer VND) | `EndToEnd_MixedOrder_...`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-14`, `FR-15`, `A10` (SePay VietQR, Apikey webhook auth, partial payment, concurrent duplicate webhook idempotency, unmatched payment preservation & Seller reconciliation) | `EndToEnd_MixedOrder_...`, `Payments_PartialSettlement_ConcurrentDuplicateWebhooks_And_Q11ManualRefundLifecycle`, `SecurityAndOperations_...UnmatchedReconciliation_...` | **PASS** |
| `FR-16`–`FR-21`, `Q01`, `Q04`, `Q05`, `Q08`, `Q09` (GHN v2 contract, Q04 custom shipping approval & dispatch guard, Q08 Seller variance, COD collection vs remittance, Q05 auto-complete) | `EndToEnd_MixedOrder_...`, `StateTransitions_...PendingQ04Dispatch_...`, `LiveProviderContracts_Ghn_SePay_And_FreeAi_VerifiedAgainstMockedHttp` | **PASS** |
| `FR-22`, `FR-23`, `Q06`, `Q11`, `A05` (After-sales cases, Q06 delay accept & reject, inspection-gated restock, refund cap, Q11 two-step manual refund payout confirmation) | `EndToEnd_MixedOrder_...`, `Payments_...Q11ManualRefundLifecycle`, `StateTransitions_...Q06DelayReject_...`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-24`, `FR-25`, `B12`, `B13`, `A11`, `A13` (Verified reviews, summary/moderation, monthly membership snapshots, voucher tier gating & single-use concurrency, weekly + monthly leaderboard) | `EndToEnd_MixedOrder_...`, `Concurrency_...SingleUseVoucher_...`, `SecurityAndOperations_...VoucherTier_...`, `FrontendReadiness_CompleteWorkflows_...` | **PASS** |
| `FR-26`–`FR-37`, `B14`–`B18`, `A08`, `A09`, `A12` (CMS, Policy `AuthorityScope`, Notifications/Outbox, Seller Action Center, Analytics/Audit, Read-only Free AI, Onboarding, `PREREQUISITE_MISSING`, Two-tier Vietnam locality, Config non-retroactivity) | `Localities_Validation_And_PrerequisiteMissing_Contract_Work`, `ExternalProviderFailure_Returns503_And_AiIsReadOnly_And_ProductionGuardBlocksMocks`, `StateTransitions_...ConfigNonRetroactivity`, `SecurityAndOperations_...` | **PASS** |
| `NFR-03`, `NFR-05`, `NFR-09`, `AT-17` (Read latency p95 < 500ms, Rate limiting `429`, Restart recovery, 0 NuGet CVEs, Production safety guard, PostgreSQL backup/restore) | `Performance_Nfr03_ReadEndpoints_MeetP95Under500ms`, `Security_RateLimiting_Returns429_And_ApplicationRestart_PreservesPostgreSqlState`, Cold Backup/Restore Drill | **PASS** |

---

## 2. Actual Test Execution Results

- **Command:** `dotnet test Decorex.slnx --logger "console;verbosity=minimal"` against real PostgreSQL (`decorex_test`, clean `EnsureDeleted` → `Migrate` (`001` + `002`) → `Seed`)
- **Result:** **Passed: 16 / 16 · Failed: 0 · Skipped: 0 · Duration: 4s**
- **Build & Security Scan:** `0 Warning(s), 0 Error(s)`, `dotnet list Decorex.slnx package --vulnerable --include-transitive` → **0 vulnerable packages** (`Decorex.Api` & `Decorex.Tests`).
- **OpenAPI & TypeScript Codegen (Clean Clone):** `openapi/openapi.v1.json` (92 `/api/v1/*` paths, 213,313 bytes) → `npx openapi-typescript` generated **5,305 lines** of strict TypeScript definitions in `80.2ms` with 0 errors.
- **PostgreSQL Cold Backup & Restore Drill (`AT-17`):**
  - Stopped PostgreSQL (`55440`), archived `decorex-pgdata` (`13,289,035 bytes`), restored into isolated `/tmp/decorex-pgdata-restored` on port `55441`, booted `Decorex.Api` with `DevSeed__Enabled=false`.
  - Verified `GET /health/ready` → `Healthy` and `GET /api/v1/orders` → **10 persisted orders** intact after restore.

---

## 3. Measured Performance Results (`NFR-03`)

- **Test Conditions:** Local macOS Apple Silicon host, real PostgreSQL 16 (isolated local instance), `WebApplicationFactory` in-process HTTP client, 3 warmup requests followed by **60 measured requests** cycling `GET /api/v1/catalog/products`, `GET /api/v1/catalog/products/sunflower-crochet-bouquet`, and `GET /api/v1/localities/provinces`.
- **Measured Latency:**
  - `min`: **0.67 ms**
  - `p50`: **1.49 ms**
  - `p95`: **7.06 ms** (target: `< 500 ms` — **PASS**)
  - `max`: **9.06 ms**

---

## 4. Defects Discovered During Pre-Frontend Acceptance & Resolved

| # | Defect Discovered | Root Cause | Resolution & Regression Verification |
|---|---|---|---|
| 1 | **Concurrent stock & single-use voucher race** | `PlaceOrderAsync` ran under default `ReadCommitted` without locking variant/voucher rows (`ADR-02`). | Added transaction-scoped PostgreSQL advisory lock (`pg_advisory_xact_lock(9042001)`) inside `PlaceOrderAsync`; verified by `Concurrency_StockOversellGuard_And_SingleUseVoucher_AreEnforcedUnderParallelLoad` (4 simultaneous checkouts for 2 units & 1 voucher → max 2 orders, `UsedCount <= 1`, non-negative stock). |
| 2 | **Concurrent duplicate SePay webhooks threw HTTP 500 (`23505`)** | Simultaneous identical webhooks bypassed the initial `FirstOrDefaultAsync` check and collided on the unique `(ProviderName, ExternalEventId)` index. | Caught `DbUpdateException` (`PostgresException.SqlState == "23505"`) in `ProcessSePayWebhookAsync` and returned HTTP `200 OK` with `DuplicateIgnored: true`; verified with 5 parallel duplicate webhooks (`Assert.All == 200 OK`, zero double-credit). |
| 3 | **Missing dispatch & double-COD state guards** | `DispatchShipmentAsync` allowed dispatching `PendingPayment`/`Cancelled` orders or re-dispatching; `RecordCodCollectionAsync` could double-credit `PaidAmountVnd`. | Added `ORDER_NOT_READY_FOR_DISPATCH`, `SHIPMENT_ALREADY_DISPATCHED`, and `COD_ALREADY_COLLECTED` guards in `CheckoutPaymentShippingService.cs`. |
| 4 | **Q06 delay rejection leaked reservations** | `RespondDeadlineDelayAsync(AcceptDelay: false)` cancelled the order without releasing `StockReservations` or expiring `PaymentObligations`, and allowed re-responding. | Added reservation release, obligation expiration, and `DELAY_ALREADY_RESPONDED` / `INVALID_ORDER_STATE` guards in `FrontendCompletionService.cs`. |
| 5 | **Duplicate-insert 500s in Cart Merge & Draft Product** | Duplicate `VariantId`s in `MergeGuestCartAsync` or calling `DraftProductFromCustomRequestAsync` twice hit DB unique constraints (500). | Grouped `MergeGuestCartAsync` items by `VariantId` and added `409 DUPLICATE_DRAFT_PRODUCT` check in `FrontendCompletionService.cs`. |
| 6 | **Parallel xUnit fixture collision on `decorex_test`** | Two test classes using separate `IClassFixture<DecorexApiFactory>` ran `EnsureDeletedAsync()` simultaneously. | Unified under `[Collection("DecorexPostgres")]` (`ICollectionFixture<DecorexApiFactory>`); all 16/16 tests run deterministically in 4s. |

---

## 5. Remaining Limitations (Non-Blocking for Frontend Integration)

1. **Full Vietnam Locality Dataset:** Development seed includes 3 provinces / 5 wards + GHN mappings; bulk import of the complete national two-tier province/ward dataset + GHN mappings is a data-load step before launch (no schema/API changes required).
2. **GitHub UI Settings:** Repository visibility (`public` → `private`) and `main` branch protection must be configured in GitHub Settings UI (`gh` CLI not installed locally).
3. **Open Business Decisions (`O01–O10`):** Remain fenced in Seller self-service `StoreSettings` (`PUT /api/v1/store/settings`).

---

## 6. Tests That Genuinely Require a Frontend (Deferred to Next.js Phase)

- Responsive layout verification (`1440px` / `1280px` / `768px` / `375px`) and zero horizontal overflow (`docs/10-ui-ux-specification.md`).
- WCAG 2.2 AA contrast, keyboard navigation, focus states, and localized VI/EN UI rendering.
- Browser cookie + CSRF + CORS interactive flows from `http://localhost:3000`, SignalR WebSocket reconnect UX, and client-side `PREREQUISITE_MISSING` `returnUrl` navigation.

---

## 7. Tests That Genuinely Require External Credentials (Deferred to Gate G4)

- Live SePay Sandbox/Production VietQR scan & real bank webhook delivery (`SePayPaymentAdapter` contract verified with unit tests; live delivery pending credentials).
- Live GHN Staging/Production fee calculation & order creation (`GhnShippingAdapter` HTTP request/response contract verified via mocked `HttpMessageHandler`; live API pending `Token` & `ShopId`).
- Live SMTP inbox delivery & live Free-tier AI provider response (`OpenAiCompatibleFreeAiAdapter` verified via mocked HTTP; live key pending).

---

## 8. Empty Store Operational Acceptance Test (`v0.2.2-empty-store-verified`)

Executed `EmptyStoreOperationalTests.EmptyStore_Full9StepOperationalWorkflow_And_MediaSeparation_PassEndToEnd` against a **completely empty PostgreSQL database (`decorex_empty_test`, `DevSeed:Enabled=false`)** with ONLY `CoreBootstrapSeeder` (Roles, Vietnam reference localities, and initial `BootstrapOwner`) — **zero** sample products, categories, occasions, packing profiles, commercial settings, or transactions:

1. Confirmed fresh bootstrap exposes **0 sample products, 0 categories, 0 occasions** (guaranteeing dev sample data never appears in fresh production installs).
2. Owner invited Seller (`POST /api/v1/owner/sellers/invite`) → Seller accepted invitation (`POST /api/v1/auth/accept-seller-invitation`).
3. Seller created Category, Occasion, PackingProfile, uploaded a **PublicCatalog** PNG image (`POST /api/v1/media`), and saved a **Draft** product (`IsPublished=false`).
4. Verified Guest can download `PublicCatalog` media (`200 OK`), Draft product is hidden from Guest (`404`), and `POST /api/v1/catalog/products/{id}/publish` before store setup is blocked (`409 PREREQUISITE_MISSING`).
5. Seller configured Store Settings (`PUT /api/v1/store/settings`) & verified providers (`POST /api/v1/store/verify-providers`) → Seller published product (`200 OK`) & onboarding checklist reached `Completed=true`.
6. Customer registered, verified `PublicCatalog` upload denied (`403`), uploaded `PrivateCustomRequest` media (Guest `401`, Owner `403`, owning Customer & Seller `200`), discovered published product, added Vietnam address, placed order, and settled via simulated SePay webhook.
7. Seller updated item preparation status, dispatched via simulated GHN, adjusted stock/price, edited product, hid product (`404` for Guest), republished (`200`), and discontinued (`404` for Guest, cannot republish `400`, cannot add to cart) while existing order snapshots (`390,000 VND`, original title) remained 100% uncorrupted.

- **Full Regression Suite After Fixes:** **Passed: 17 / 17 · Failed: 0 · Skipped: 0 · 0 Warnings · 0 NuGet CVEs**.

---

## 9. Final Verdict

**`READY FOR UI`** — The backend (`v0.2.2-empty-store-verified`) passes all 17 automated real-PostgreSQL acceptance suites (including the full 9-step Empty Store Operational test, concurrency, security, state-transition, mocked live-provider contract, restart recovery, and `NFR-03` performance), passes a real PostgreSQL backup/restore drill, has **0 build warnings** and **0 NuGet CVEs**, and generates clean TypeScript types from `openapi/openapi.v1.json`. A Frontend AI agent can begin building the Next.js/React/TypeScript application immediately.
