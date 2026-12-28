# Implementation Progress, Test Results & Known Issues

> Historical baseline report. For the current core-only handover, use `DOT_ACCEPTANCE_STATUS.md` and the committed OpenAPI snapshot. The counts and branch listed below predate the independent remediation.

**Last Updated:** 2026-12-28 (VN) · **Branch:** `feat/full-core-decorex` (base `main` `a952e5c` untouched) · **Gate Status:** **Gate I Candidate (Pending Dot Final Sign-Off)** — **NOT `READY FOR PRODUCTION`**  
**Verification Summary:** **0 NuGet CVEs**, **0 build warnings**, **39/39 real PostgreSQL integration tests PASS**, upgrade migration **`003_ProductLifecycle` → `015_P0_5_BoundedCustomChatMultiMedia`** verified, `NFR-03` local query benchmarks **`p95 < 10ms`** across catalog filter, facets, 3,321-ward search, leaderboard v2, and seller inbox, synthetic backup/restore/reconcile invariant drill **PASS**.

## 1. Gate Status

| Gate | Status | Verified Evidence |
|---|---|---|
| **G0–G2** Planning, Spec & Foundation | **Complete** | `main` (`a952e5c`) untouched; full `docs/01–10` + `AGENTS.md` + `CONTRIBUTING.md`. |
| **Gate S** Local Core Backend Specification | **Approved by Dot** | `Decorex_Core_Final_Spec_v2.0.md` + `Gate-S-Dot-Approval.md`. |
| **Gate I** Local Core Backend Implementation | **Candidate Ready for Dot Review** | All 8 Core Clusters + Dot Cluster 1–2 Remediation + All 6 Gate I P0 Blockers + P1 Benchmarks & Synthetic Backup/Restore/Reconcile implemented and verified against local PostgreSQL (`39/39 PASS`). |
| **Gate P** Live Production Readiness | **Not Started (Blocked on External Credentials & UI)** | Live SePay, GHN, SMTP, Free AI, S3/R2 storage, HTTPS deployment, and Post-UI E2E tracked honestly in `docs/PRODUCTION_READINESS_BACKLOG.md`. |

## 2. P0 Gate I Remediation Summary (Post-`edc854c`)

1. **P0 #1 (`576fc47`, Migration `011`):** Fixed overpay invariant (`order.PaidAmountVnd` increments only by `alloc`; excess saved as `Unmatched` receipt for Action Center); introduced canonical `CommittedQty` & `IsDispatched` so physical `OnHandQty` deducts **only at Dispatch**; implemented atomic **O-S03 late-payment expiry race** with advisory lock (`LatePaymentReacquiredAndConfirmed` vs `LatePaymentPreservedForActionCenter`).
2. **P0 #2 (`60e3f6b`, Migration `012`):** Removed arbitrary Seller spend ledger endpoint; wired automatic derived `SpendLedgerEntry` on Order Completion (net merchandise excluding shipping) and negative refund reversal into current VN period; added `LeaderboardPeriodHeader` + VN cutoff guard (`409 PERIOD_NOT_ENDED` for current/future periods) + automatic background worker finalization; eliminated legacy opt-out tier/name/spend leak across all v1/v2 leaderboard routes.
3. **P0 #3 (`dffc6a9`, Migration `013`):** Added versioned `AddressAmendmentRequest` customer consent (`AwaitingCustomerApproval`, `POST .../respond`, decline/expiry preservation, dispatch race guard, per-shipment undispatched allocation for split orders, negative delta credit/refund); implemented Q04 custom shipping fee **decrease**; added explicit **Manual Alternate Carrier Quote + Customer Consent** (`POST /api/v1/shipments/{id}/manual-quote` & `/respond`, zero-fee rejection, unapproved-quote dispatch guard).
4. **P0 #4 (`28bc9c3`, Migration `014`):** Added per-device `UserSession` tracking (`sid` claim checked in JWT & SignalR `CommerceHub`), `GET /auth/sessions`, `POST /auth/sessions/{id}/revoke`, `POST /auth/sessions/revoke-all`; added fail-closed Cookie CSRF middleware + `GET /auth/csrf-token`; added OTP-verified Email Change + `SecurityStamp` rotation; added safe Account Closure with pending-obligation fail-closed guard (`409`); added Owner-assigned `CanManageProviderIntegrations` capability + Seller `POST /store/integrations/rotate-config` with MFA step-up.
5. **P0 #5 & #6 (`ded12a5`, Migration `015`):** Removed unbounded `.Include(r => r.Messages)` from Custom Design queries; added bounded cursor `GET /api/v1/custom-requests/{id}/messages?beforeUtc=&limit=50`; added `Quantity` + multi-media lists (max 10) on Custom Request, Revision, Message, and Finished Proof; added Support Thread `resolve`/`reopen` and `POST /api/v1/notifications/read-all`; verified mandatory policy published pointer & transactional acceptance.

## 3. Verified Local PostgreSQL Benchmarks (`P1_BenchmarkAndBackupRestoreTests`)

| Workload | p50 | p95 | Target (`NFR-03`) |
|---|---|---|---|
| Catalog same-variant filter + sort | `4.0 ms` | `6.8 ms` | `< 500 ms` |
| Catalog dynamic facets | `2.9 ms` | `3.6 ms` | `< 500 ms` |
| Official 3,321-ward diacritic-insensitive search | `1.2 ms` | `8.6 ms` | `< 500 ms` |
| Leaderboard v2 (consent-filtered) | `2.1 ms` | `3.1 ms` | `< 500 ms` |
| Seller Unified Inbox | `3.5 ms` | `6.1 ms` | `< 500 ms` |

## 4. Additive Migrations Chain (`001` → `015`)

All 15 additive migrations apply cleanly on both fresh install (`decorex_empty_test`) and upgrade from `003_ProductLifecycle` (`decorex_upgrade_test`) with **0 warnings, 0 errors**.

## Current local follow-up: numeric password recovery OTP

Added a separate three-step password reset flow (request/resend, verify, complete) on the local core handover branch for the Noël UI. Registration verification and TOTP authenticator login remain separate. The older Identity opaque-token recovery routes remain backward compatible.

- Existing purpose-scoped EmailVerificationToken storage: secure random six digits, per-challenge salt and HMAC bound to current security stamp, ten-minute expiry, five failed attempts, sixty-second server resend cooldown and invalidation of previous challenge. The verification grant is protected, account-bound, latest-challenge-bound, five-minute-valid, and backed by the Identity password reset token. Verification consumes the code; a successful reset invalidates the grant and revokes existing sessions (including active hub connections). Legacy reset uses the same per-user security lock.
- Request or resend is generically acknowledged for unknown, inactive or cooling-down accounts, without reporting account existence or promising that a message was delivered. The rate-limited outbox uses encrypted challenge material, rechecks the current address and eliminates sent challenge payloads. A code is returned as `devOtp` only in Development with the simulated email adapter. No live SMTP or other production provider was called.
- Local verification: focused Debug suite `PasswordResetOtpTests` **2/2 PASS**, complete Release suite **125/125 PASS**, zero failed or skipped. The tests cover max attempts, expiry, replay, cooldown, prior-grant invalidation, wrong account, encrypted challenge persistence/mail sink and session/token revocation. EF reports no pending model changes (migration 028 remains current). OpenAPI regenerated from a temporary loopback simulation API: **172 paths / 214 schemas**, all four routes present. This does not authorize live production operation.

## Current local follow-up: showroom physical stock filter

Added optional query parameter `showroomStock=all|inStock|outOfStock` to `GET /api/v1/catalog/products` without changing existing `availability` filtering. All modes exclude CustomTemplate and require active regular variants. Positive-stock mode requires the same qualifying active variant as color/size/price/availability; out-of-stock mode excludes the entire product if any active variant has physical available stock and includes both made-to-order and unavailable products. Unknown nonempty values return 400 `INVALID_SHOWROOM_STOCK`. The filter is applied before pagination/count and does not modify stock, checkout, fulfillment or custom-quote business behavior.

Verified focused Debug Cluster3 PostgreSQL **3/3 PASS**, full Release **126/126 PASS**, zero failed/skipped; mixed stock/zero variants, inactive stocked variants, reserved/committed stock, made-to-order, custom exclusion, combinations and pagination tested. EF reports no pending model changes. OpenAPI re-exported from isolated loopback simulation API (**172 paths / 214 schemas**), with both `showroomStock` and legacy `availability` verified. No live provider calls or production activation.

## Local follow-up: cart safety while purchase remains paused

User decision: purchasing/checkout/payment/fulfilment remain off pending verified shipping carrier; local non-shipping development only. No ManualTariff/GHN bypass or new carrier implemented. Cart operations remain independent of provider availability, with no order, payment, stock reservation or shipping side effects.

Corrected guest merge to skip draft/hidden/discontinued products (same visibility intent as direct add), enforce the existing 100-unit SKU limit cumulatively for direct add and grouped guest merge, and return unavailable status for stale previously-added hidden/inactive products while allowing removal/reduction. Concurrent cart creation and mutation now use existing transaction-scoped PostgreSQL commerce advisory lock, coordinated with selected-line checkout; no duplicate/cart lost increments. API routes and DTOs unchanged; no migrations or schema contract changes.

Verification on disposable localhost `decorex_test` with simulation adapters: focused `PausedStoreCartSafetyTests` **2/2 PASS** and full Release **128/128 PASS**, zero failed/skipped. Includes hidden merge, cumulative overflow and atomic error, stale item guard, StorePaused order rejection (no order/payment obligation), concurrent first cart/line creation and exact increment up to limit. Existing checkout, shipping and payment services outside cart implementation unchanged. No live provider calls, catalog DB reset or hosting change.

## Local follow-up: displayed-price sorting and verified preview restart

Corrected catalog `price_desc` to use the displayed `minPriceVnd` (minimum price across active variants), matching ascending and UI cards. Both directions sort equal prices by stable product ID before pagination; inactive option prices excluded, legacy no-active min zero matches summary DTO, variant eligibility/filter semantics unchanged. Focused `CatalogDisplayedPriceSortTests` **1/1 PASS** (wide price range, inactive, unpublished and no-active variants, tie pagination, minimum-price filter); complete Release **129/129 PASS**, zero failed/skipped, isolated disposable `decorex_test`, no live providers. No API shape/migration change.

After browser agent QA clearance, restarted only isolated localhost 5099 preview against integrated Release DLL, preserving 280 products/2944 variants, 256 public/2697 variants, 11 occasions, all product/variant/gallery/taxonomy/keyring/config hashes, no orders/payment records. Store remains paused and both payment/shipping verification false. Anonymous actual sort smoke across all 256 public products: both directions monotonic displayed price (15,010→800,000 VND and reverse), all unique IDs. UI agent final broad interactions 52/52 PASS. No host, GitHub, real provider, or customer data mutation.

### Noël local test handoff (public-safe)

- Local reviewed core Release 129/129 PASS; no shipping activation. New public-safe handoff includes deterministic synthetic 280 products / 2,944 variants / 256 published / 11 occasions, not actual merchant data, media or stock. Three separated synthetic accounts, isolated loopback API and fresh dedicated PostgreSQL, all providers simulated, store paused. Verified fresh synthetic runtime via Seller APIs. Setup and testing: [handoff/README.md](../handoff/README.md). No remote hosting changes.


## 2026-12-28 overnight production completion
Owner asked to finish non-shipping functions and test real user flows. See [production completion register](PRODUCTION_COMPLETION_REGISTER.md) for external comparison, evidence and remaining gates. Local changes only; public site/main untouched; checkout remains disabled.


## Local follow-up: public best-seller ranking

Added anonymous `GET /api/v1/catalog/best-sellers` (up to 3 public catalog products). Rank uses actual lifetime retained units across variants from delivered/completed non-custom order lines. Confirmed returned/exchanged quantities and settled return refunds are deducted (never below zero per line); pending/rejected claims are not deducted, replacements do not create new sales. Verified simulated receipts linked directly or by allocation are excluded. Published, non-discontinued normal catalog products with an active variant are eligible; zero quantities never receive a rank. Equal counts are ordered by product GUID. No order, customer or transaction details are returned. Empty store returns `[]`; editorial recommendations must not be presented as best sellers.

Focused PostgreSQL Release `CatalogBestSellerTests` **2/2 PASS** on the disposable `decorex_test` database; includes zero sales, mixed variants/statuses, real partial/full returns, exchange, pending/rejected claims, simulated allocations, hidden/discontinued/custom/no-active products, top-three limit and deterministic ties. No migration, checkout, shipping, hosting or live provider change.

### 2026-12-29 — Noël local visual acceptance follow-up
- Santa and deer use one connected original sleigh artwork; the hero yarn uses the same wool-ball artwork as custom design with the gold path drawn up to its exact transformed endpoint. Text transitions no longer overlap. Tested at 1440, 1024 and 390 widths; 39 forward/reverse samples, 14/14 motion assertions.
- Replaced the redundant homepage category story and gift-index with a bounded Noël gift window: one featured piece, two supporting pieces, uncropped catalog photographs, direct product links, responsive layout. Real best-seller ranking comes exclusively from the new endpoint; before any valid delivered sales, the gift window is explicitly editorial and has no numerical ranks. References: Baymard DTC UX benchmark (https://baymard.com/research-articles/dtc-benchmark); Pentagram Cartier exhibition graphics (https://www.pentagram.com/work/cartier?rel=discipline&rel-id=4).
- 17/17 isolated browser checks, 2/2 focused PostgreSQL ranking tests. Actual local API startup passed (256 published products, 11 occasions, no orders/payments). No hosted change or real checkout enabled.
