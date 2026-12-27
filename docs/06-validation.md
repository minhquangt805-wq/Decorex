# 06 · Validation Strategy, Traceability Matrix & Numeric Examples

Version 1.0 — 2026-12-27. Status: **Engineering Proposal (`[E]`)** providing verifiable acceptance criteria for `FR-01–FR-37`, `NFR-01–NFR-09`, and cross-module audit items `A01–A14`.

> **Honesty Rule:** No test listed here has been executed yet (this is Gate G1 specification). No external provider integration may be marked verified until authorized staging/live acceptance evidence is recorded.

---

## 1. End-to-End Traceability Matrix

| Business / Op ID | Functional / NFR | Data / API Contract (`04`) | Security / Arch (`05`) | UI Screen (`10`) | Acceptance Test IDs |
|---|---|---|---|---|---|
| B01, B14, B17 | FR-26, FR-33, FR-36 | `StoreSettings`, `CmsBlocks`, `IntegrationConnections` | ADR-03, ADR-07, §4 | `/seller/settings/*`, `/seller/cms` | AT-ONB-01, AT-CFG-01, AT-SEC-01 |
| B02, B03, B08 | FR-03, FR-04, FR-05, FR-06, Q06, Q07 | `Products`, `ProductVariants`, `StockReservations`, `InventoryMovements` | ADR-02 (Lock Order) | `/products`, `/seller/catalog`, `/seller/inventory` | AT-CAT-01, AT-INV-01..03 |
| B04, B05, B06, Q10 | FR-07, FR-08, FR-09, FR-10, FR-11 | `CustomRequests`, `DesignRevisions`, `CustomQuotes`, `CommercializationConsents` | ADR-06 (Private Media) | `/custom`, `/seller/custom/*` | AT-CUS-01..04, AT-SEC-02 |
| B07, B10, B11, Q03, Q04 | FR-12, FR-13, FR-14, FR-15 | `Carts`, `CheckoutQuotes`, `Orders`, `OrderItems`, `PaymentObligations`, `PaymentAllocations` | ADR-02, ADR-03, §5 | `/cart`, `/checkout`, `/orders/{id}` | AT-CHK-01..04, AT-PAY-01..04 |
| B09 | FR-01, FR-02, FR-27, FR-30 | `AspNetUsers`, `PolicyDocuments`, `PolicyVersions`, `AuditEvents` | ADR-08, §3, §4 | `/owner/*`, `/seller/policies` | AT-SEC-01, AT-SEC-03, AT-POL-01 |
| B12 | FR-25 | `MembershipTiers`, `MembershipSnapshots`, `Vouchers`, `VoucherGrants`, `VoucherRedemptions` | §1 (Optional Isolation) | `/account/loyalty`, `/seller/loyalty` | AT-LOY-01..02 |
| B13 | FR-24 | `ProductReviews` | ADR-06 (Custom Photo Privacy) | `/products/{slug}`, `/orders/{id}/review` | AT-REV-01..02 |
| B15 | FR-31 | `/api/ai/ask` | §6 (Read-Only Allowlist) | Floating FAQ/AI Drawer | AT-AI-01 |
| B16, Q01, Q05, Q08, Q09 | FR-16, FR-17, FR-18, FR-19, FR-20, FR-21 | `ShippingProfiles`, `Shipments`, `ShipmentEvents`, `CodCollections`, `CodRemittances` | ADR-03, ADR-04, §5 | `/seller/shipping`, `/seller/orders/{id}` | AT-SHP-01..05, AT-COD-01..02 |
| B18 | FR-34, FR-35, FR-37 | `LocalityCatalog`, `ProviderLocalityMappings`, `CustomerAddresses`, `PREREQUISITE_MISSING` | ADR-05 | Shared Address Selector, Onboarding | AT-ADR-01..03, AT-ONB-02..03 |
| Q11, O02, O09 | FR-22, FR-23 | `AfterSalesCases`, `RefundRecords` | ADR-03, §5 | `/orders/{id}/cases`, `/seller/refunds` | AT-REF-01..03 |
| NFR-01..NFR-09 | Performance, WCAG, Backup, Security | Integer VND, UTC, Redacted `AuditEvents` | §5, §7 | All routes | AT-NFR-01..04 |

---

## 2. Representative Numeric Monetary Examples (Integer VND)

### Example 1 — Mixed Cart (In-Stock + Custom) with Split Shipping & Partial COD (`A01`, `A02`, `B11`, `Q03`)
- **Seller Config:** `InStockFixedDepositVnd = 100,000`; `CustomDefaultDepositPercent = 50%`; `CodAllowedInStock = true`; `CodAllowedCustom = false`.
- **Items:**
  - Item A (In-Stock Bouquet): `1 × 300,000 = 300,000 VND`, fixed deposit `100,000`, `CodEligible = true`.
  - Item B (Accepted Custom Bear): `1 × 800,000 = 800,000 VND`, 50% deposit `400,000`, `CodEligible = false`.
- **Order-level Voucher:** `100,000 VND` merchandise discount.
  - **Deterministic Largest-Remainder Allocation (`docs/03 §4`):**
    - Item A share: `floor(100,000 × 300,000 / 1,100,000) = 27,272` (rem `8/11`)
    - Item B share: `floor(100,000 × 800,000 / 1,100,000) = 72,727` (rem `3/11`)
    - Remaining `1 VND` goes to Item A (higher remainder `8/11 > 3/11`) → **Item A discount = `27,273` (`LineNet = 272,727`), Item B discount = `72,727` (`LineNet = 727,273`)**. Sum = `100,000 VND` exact!
- **Split Shipping:**
  - Parcel 1 (Item A, fixed GHN quote): `25,000 VND` (`FixedCatalog`).
  - Parcel 2 (Item B, estimated GHN quote at custom quote): `35,000 VND` (`EstimatedCustomPendingQ04`).
- **Obligations Created at Checkout:**
  - `OBL-1 (Deposit, Due: Checkout)`: `100,000 + 400,000 = 500,000 VND` (online VietQR).
  - `OBL-2 (CodBalance for Parcel 1, Due: OnDelivery)`: `(272,727 - 100,000) + 25,000 = 197,727 VND` (COD allowed for Item A).
  - `OBL-3 (OnlineBalance for Parcel 2, Due: BeforeDispatch)`: `(727,273 - 400,000) + 35,000 = 362,273 VND` (online-only because `CodAllowedCustom = false`).
  - **Invariant Check:** `500,000 + 197,727 + 362,273 = 1,060,000 VND == (1,100,000 - 100,000 + 25,000 + 35,000)`.

### Example 2 — Q04 Custom Shipping Revision vs Q08 Ordinary Carrier Variance (`A01`, `A03`)
- **Case 2a (Q04 Custom Increase):** Before Parcel 2 dispatches, actual packed custom box quotes `45,000 VND` (up `+10,000` from `35,000` estimate).
  - Seller submits `CustomShippingFinalize(45,000)` → creates pending `OBL-4 (CustomShippingAdjustment, +10,000 VND)` requiring **explicit Customer approval**. Parcel 2 dispatch is **blocked** until Customer approves and pays `OBL-3 + OBL-4` (`372,273 VND`).
- **Case 2b (Q08 Ordinary Catalog Variance):** Parcel 1 (Item A) had fixed customer shipping `25,000 VND`. At GHN dispatch, actual carrier fee is `32,000 VND` (`+7,000`).
  - **Customer shipping charge stays `25,000 VND` (`CodExpectedVnd` unchanged at `197,727`)**.
  - `Shipments.ActualCarrierCostVnd = 32,000`, `SellerShippingVarianceVnd = -7,000` (Seller absorbs variance).
  - If actual carrier fee is lower (`20,000 VND`), `SellerShippingVarianceVnd = +5,000` recorded as Seller-side accounting variance (`[E]`, no automatic customer refund inferred).

### Example 3 — Partial Refund Cap Enforcement (`A05`, `FR-23`)
- Suppose Customer paid `500,000` deposit + `362,273` online balance = `862,273 VND` verified online.
- Item B is cancelled/returned under approved policy for `500,000 VND` refund → `RefundRecord #1` (`Status = Approved`, `500,000`) reserves `500,000` of refundable pool (remaining refundable = `362,273`).
- A concurrent/second refund request for `400,000 VND` MUST be **rejected (`409 Conflict`)** because `500,000 + 400,000 > 862,273`.

---

## 3. Cross-Module Acceptance Test Scenarios (Covering `A01–A14`)

| Test ID | Audit Ref | Scenario & Expected Outcome |
|---|---|---|
| `AT-CHK-01` | A01 | Mixed cart (In-Stock + Accepted Custom) quotes both fixed & pending Q04 shipping; Q04 fee increase blocks dispatch until customer approves. |
| `AT-CHK-02` | A02 | Checkout rejects COD when mixed parcel includes a non-COD custom item; fixed catalog deposit caps at line net price; expired hold releases stock cleanly. |
| `AT-SHP-01` | A03 | Multi-unit parcel uses `ShippingProfile` weight/dims + `MaxUnitsPerParcel` split; GHN API outage returns `SHIPPING_NOT_READY` (never `0 VND`). |
| `AT-SHP-02` | A03, Q08 | Ordinary catalog shipment with higher GHN actual cost keeps customer charge fixed and logs negative `SellerShippingVarianceVnd`. |
| `AT-SHP-03` | A04, Q09 | Manual carrier requires explicit delivery proof + COD collection proof before marking COD satisfied; conflicting customer claim opens `DeliveryDispute` case. |
| `AT-REF-01` | A05 | Return item cannot restock until `ReturnReceivedAtUtc` set AND `InspectionOutcome == Restockable`; duplicate refund blocked by `IdempotencyKey` and refundable cap. |
| `AT-INV-01` | A06 | 10 concurrent checkouts for last 2 units (or last 2 backorder/global cap slots) commit exactly 2 and return `CAPACITY_EXCEEDED` for the other 8; cap reduction never cancels prior committed orders. |
| `AT-SEC-01` | A07 | **Negative API Test:** Owner token calling `PUT /api/seller/store-settings`, `POST /api/seller/products`, or `POST /api/policies/deposit/versions` (`SellerCommercial`) returns **HTTP 403 Forbidden**; Seller calling `POST /api/owner/seller-accounts` returns **403**. |
| `AT-SEC-02` | FR-02, A11 | **IDOR Negative Test:** Customer B requesting Customer A's order, custom request, messages, or private media `/api/media/{id}` returns **403/404**. |
| `AT-ONB-01` | A08 | Empty DB -> Owner creates Seller 1 -> Seller 1 completes setup -> Owner creates Seller 2 -> Seller 2 personal setup does NOT reset `StoreSettings` or `IntegrationConnections`. |
| `AT-ONB-02` | A08, FR-35 | Customer skips onboarding address -> attempts checkout -> receives `ADDRESS_REQUIRED` with remediation link -> adds Vietnam address -> returns to checkout with cart preserved -> quote recalculates -> explicit confirm required. |
| `AT-ADR-01` | A09, B18 | Selecting Province filters Wards strictly to children; direct API `POST /api/customer/addresses` with mismatched `(ProvinceId, WardId)` returns **422**; obsolete unmapped ward blocks GHN quote with `ADDRESS_MAPPING_REQUIRED`. |
| `AT-PAY-01` | A10 | Forged/replayed (>300s) payment webhook returns **401**; duplicate `ProviderTransactionId` returns **200** idempotently with zero double allocation; overpayment records `ExcessAmountVnd`; `LocalSimulationPaymentAdapter` fails fast if enabled in `Production`. |
| `AT-REV-01` | A11 | Unpurchased customer cannot review; verified buyer can review once (+1 edit); custom order review hides private custom photos publicly unless `CustomImagePublicConsent == true`. |
| `AT-CMS-01` | A12 | Attempting `<script>` injection in CMS/store description is stripped/rejected; masked secrets never leak in UI or logs. |
| `AT-LOY-01` | A13 | Monthly tier job runs in `Asia/Ho_Chi_Minh`, computes prior month net spend excluding shipping & unfinished deposits; duplicate voucher grant/redemption prevented by unique index. |
| `AT-OPS-01` | A14 | Backup `pg_dump` -> restore to clean staging DB -> run webhook/shipment reconciliation -> zero duplicate payments or shipments. |

---

## 4. Provider Verification Spikes & Performance Benchmark (`NFR-03`, `A10`)

- **GHN Staging Spike (WP-09):** Using Seller-authorized staging token & Shop ID, verify live calls to `get-province-new`, `get-ward-new`, `calculate-fee`, `create-order`, and webhook callback delivery. Record exact field mappings before Gate G3.
- **Payment Provider Spike (WP-08):** Using authorized SePay sandbox (or selected `O01` provider), verify QR generation, HMAC/API Key webhook delivery, partial/excess/unmatched handling, and whether automated outbound refund API exists (`Q11`).
- **Performance Benchmark (`NFR-03`):** Seed 500 products, 2,000 variants, 5,000 orders; run k6/NBomber read load (20 concurrent users) against `GET /api/catalog/products` and `GET /api/orders`; verify `p95 < 500ms` with PostgreSQL `EXPLAIN ANALYZE` index verification.

---

## 5. Implementation & Release Gates (`G2–G4`)

- **Gate G2 (Foundation):** CI green, EF Core migrations up/down clean on PostgreSQL 16, Identity + Owner/Seller/Customer authorization negative tests PASS, two-tier Vietnam locality selector & prerequisite gate framework PASS.
- **Gate G3 (End-to-End Commerce):** All `AT-*` automated xUnit + PostgreSQL integration tests and Playwright/browser E2E flows PASS (catalog, backorder, custom, mixed, split/combined shipping, COD, Q04/Q08, cancellations, refunds, onboarding).
- **Gate G4 (Live Readiness — Launch Gate):** Real Seller brand/contact/pickup configured; `O01–O10` commercial & legal policies approved and published; real GHN & Payment provider staging/live acceptance verified; backup/restore drill verified (`AT-OPS-01`); `LocalSimulation` adapters disabled in Production.
