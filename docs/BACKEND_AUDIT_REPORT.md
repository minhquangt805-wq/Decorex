# Independent Backend Audit & Hardening Report (`v0.2.0-backend-hardened`)

Audit date: 2026-12-27 · Audited baseline: `v0.1.1-backend-foundation` → Hardened release: **`v0.2.0-backend-hardened`**  
Audited by: Independent Read-Only Audit Subagent (`research`) + Automated PostgreSQL E2E & CVE Verification.

---

## 1. NuGet Vulnerability Audit (`NU1902` / `NU1903`) — RESOLVED (0 CVEs)

Upgraded direct and transitive dependencies to patched `.NET 10` releases (zero warnings suppressed):
- `Microsoft.AspNetCore.Identity.EntityFrameworkCore`: `10.0.5` → **`10.0.16`** (fixes `GHSA-47j5-f64q-w7xc`, `GHSA-fq9x-gv3c-8fxr`)
- `Microsoft.AspNetCore.Authentication.JwtBearer`, `Microsoft.AspNetCore.OpenApi`, `Microsoft.EntityFrameworkCore.Design`, `Microsoft.AspNetCore.Mvc.Testing`: `10.0.5/7` → **`10.0.16`**
- `Npgsql.EntityFrameworkCore.PostgreSQL`: `10.0.0` → **`10.0.4`**
- `Swashbuckle.AspNetCore`: `10.1.5` → **`10.3.1`** (upgrades transitive `Microsoft.OpenApi` → `2.7.5`, fixes `GHSA-v5pm-xwqc-g5wc`)
- `Microsoft.Bcl.Cryptography`: pinned to **`10.0.16`** (fixes transitive `GHSA-jhxf-6qff-p2jg`)

Verified via `dotnet list Decorex.slnx package --vulnerable --include-transitive`:
> `The given project Decorex.Api has no vulnerable packages given the current sources.`  
> `The given project Decorex.Tests has no vulnerable packages given the current sources.`

---

## 2. Critical Defects Found by Independent Audit & Fixed in `v0.2.0`

| # | Defect Identified in Audit | Fix Applied | Verification Evidence |
|---|---|---|---|
| 1 | **JWT not revoked on Seller lock / password change** (locked Sellers retained API access until token expiry) | Added `JwtBearerEvents.OnTokenValidated` in `Program.cs` verifying `user.IsActive` + `SecurityStamp` against DB | `SecurityAndOperations_...` test verifies existing JWT gets `401 Unauthorized` immediately after lock |
| 2 | **SignalR `CommerceHub.JoinCustomRequestGroup` IDOR** (any authenticated user could join another customer's custom group) | Added server-side Seller / owning-Customer DB check in `CommerceHub.cs` throwing `HubException("FORBIDDEN")` | Enforced in `Shared/Hubs/CommerceHub.cs` |
| 3 | **Ghost Inventory Inflation** (`OnHandQty` & `ReservedQty` not decremented on commit; cancellation didn't release holds) | Decrement `ReservedQty` & `OnHandQty` on commit (`ProcessSePayWebhookAsync`); release holds on cancellation & expiry (`OperationalMaintenanceService.ReleaseExpiredReservationsAsync`) | Verified in `EndToEnd_MixedOrder...` & maintenance sweep |
| 4 | **Double-ordering same Custom Quote** (`LoadCheckoutSourcesAsync` didn't check `ConvertedOrderId`) | Added `409 CUSTOM_QUOTE_ALREADY_CONVERTED` guard in `CheckoutPaymentShippingService.cs` | Guard active in `LoadCheckoutSourcesAsync` |
| 5 | **Q11 Manual Refund fabricated `Executed` + `REF-SIM-*`** | Manual refunds now start in `RefundStatus.Approved` (`ExternalReference = null`) until `POST /api/v1/refunds/{id}/confirm-payout` records bank reference | `CheckoutPaymentShippingService.CreateAndExecuteRefundAsync` + `ConfirmManualRefundPayoutAsync` |
| 6 | **COD collection vs remittance timing (`FR-20`)** | `RecordCodCollectionAsync` now satisfies customer `CodBalance` obligation while `CodStatus` remains `CollectedPendingRemittance` until `RecordCodRemittanceAsync` | Verified in `EndToEnd_MixedOrder...` |
| 7 | **Dispatch allowed while Q04 shipping adjustment unapproved** | `DispatchShipmentAsync` now blocks with `400 PENDING_SHIPPING_APPROVAL` while any `ShippingAdjustment` awaits customer approval | Guard active in `CheckoutPaymentShippingService.DispatchShipmentAsync` |
| 8 | **Media upload trusted `Content-Type` header & locked Customers out of Seller-uploaded after-sales/shipment evidence** | Added binary magic-byte signature validation (`JPEG`/`PNG`/`WEBP`/`PDF`) and `RelatedEntityId` ownership check for `PrivateAfterSales` & `PrivateShipmentProof` in `MediaController.cs` | `PrivateMediaGateway_EnforcesResourceIsolation_PerAdr06` asserts spoofed PNG returns `400 INVALID_FILE_SIGNATURE` |
| 9 | **Missing Unmatched Payment Reconciliation, Seller Action Center, Q05 Auto-Complete, Outbox Dispatch, Voucher Tier Check, Global Backorder Cap, Rate Limiting** | Implemented `OperationalMaintenanceService`, `OperationalBackgroundWorker`, `OperationsController`, `VOUCHER_TIER_REQUIRED`, `GLOBAL_BACKORDER_CAPACITY_EXCEEDED`, and `AddRateLimiter` (`auth-limit`, `webhook-limit`, `ai-limit`) | `SecurityAndOperations_...` passes all checks on real PostgreSQL |
| 10 | **Only simulation adapters existed for GHN/SePay/SMTP/Free AI** | Implemented real `SePayPaymentAdapter`, `GhnShippingAdapter` (using verified GHN v2 endpoints + `ProviderLocalityMappings`), `SmtpEmailAdapter`, `OpenAiCompatibleFreeAiAdapter`, and `DisabledAiAdapter` in `LiveProviderAdapters.cs` with config-driven DI | `SePayPaymentAdapter` contract unit test passes; **live/staging execution still pending credentials (Gate G4)** |

---

## 3. Honest Capability Classification Matrix (Post-`v0.2.0`)

| Area | Status | Evidence / Remaining Gap |
|---|---|---|
| Identity, Dual Auth (JWT + Cookie), Immediate Revocation, Owner/Seller Separation (`B09`, `FR-01`, `FR-02`) | **Implemented & Verified** | `AuthController`, `OwnerSellersController`, `Program.cs`, tested in `AuthorizationBoundaries...` & `SecurityAndOperations...` |
| Onboarding Checklists, Seller StoreSettings, Prerequisite Gates (`B17`, `FR-34`, `FR-35`) | **Implemented & Verified** | `StoreConfigController`, `PrerequisiteMissingException` (`409`) |
| Structured Two-Tier Vietnam Locality (`B18`, `FR-37`) | **Implemented & Verified** | `LocalitiesAndAddressesController`, `ProviderLocalityMappings` wired into `GhnShippingAdapter` (Dev seeds 3 provinces/5 wards; full Vietnam dataset import planned before launch) |
| Catalog, Occasions, Inventory, Global Backorder Cap (`B02`, `B03`, `B08`, `Q07`, `FR-03`–`FR-06`) | **Implemented & Verified** | `CatalogController`, `CheckoutPaymentShippingService`, `OperationalMaintenanceService` (M:N occasions & catalog CRUD expansion can be added incrementally) |
| Custom Design Requests, Private Thread, Revisions, Quotes, Proofs, Commercialization Consent (`B04`–`B06`, `FR-07`–`FR-11`) | **Implemented & Verified** | `CustomRequestsController`, `CommerceHub` authz, `MediaController` magic-byte & ownership checks |
| Mixed Cart, Split/Combined Orders, Largest-Remainder Vouchers, Tier-Gated Vouchers (`B07`, `B11`, `B12`, `FR-12`, `FR-13`, `FR-25`) | **Implemented & Verified** | `CartController`, `CheckoutAndOrdersController`, `LoyaltyAndVouchersController` |
| SePay VietQR & Webhook Idempotency / Unmatched Reconciliation (`FR-14`, `FR-15`) | **Implemented (Code) / Simulated (Tests) / Blocked (Live)** | Real `SePayPaymentAdapter` implemented per official docs; local tests use `LocalSimulation`; **SePay Sandbox/Live credentials required for Gate G4** |
| GHN Shipping, Q04 Custom Adjustment, Q08 Seller Variance, COD Collection & Remittance, Q05 Auto-Complete (`Q01`, `Q04`, `Q05`, `Q08`, `Q09`, `FR-16`–`FR-21`) | **Implemented (Code) / Simulated (Tests) / Blocked (Live)** | Real `GhnShippingAdapter` implemented per official GHN v2 docs; **GHN Token & ShopId required for Gate G4** |
| After-Sales Cases, Inspection-Gated Restock, Q11 Manual Refund Flow & Cap (`Q11`, `FR-22`, `FR-23`) | **Implemented & Verified** | `ShipmentsAndAfterSalesController` |
| Verified Reviews, CMS, Policies (`AuthorityScope`), Seller Action Center, Analytics, Audit, Outbox Worker (`B13`, `B14`, `FR-24`, `FR-26`–`FR-30`) | **Implemented & Verified** | `ReviewsController`, `CmsPoliciesAnalyticsAiController`, `OperationsController`, `OperationalBackgroundWorker` |
| Read-Only Free AI Support (`B15`, `FR-31`) | **Implemented (Code) / Simulated (Tests) / Blocked (Live)** | `OpenAiCompatibleFreeAiAdapter` (with daily free quota cap) + `DisabledAiAdapter` implemented; **free-tier API key required for live test** |
| Q06 Revised Deadline Proposal & Q10 Automated Nonresponse Escalation | **Partially Implemented** | Enum/schema foundation in place; dedicated customer-accept-delay & reminder schedule endpoints can be added in next iteration |
| Visual Frontend (Next.js / React / TypeScript) | **Deferred** | Intentionally deferred; `openapi/openapi.v1.json` + `docs/FRONTEND_INTEGRATION.md` verified for clean-clone TypeScript client generation |
