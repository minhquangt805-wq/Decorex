# Implementation Progress, Test Results & Known Issues

Last updated: 2026-12-27 · Milestone: **`v0.2.0-backend-hardened`** · Architecture: **ASP.NET Core Web API (.NET 10) + PostgreSQL 16 + EF Core + ASP.NET Core Identity + SignalR** (UI deferred to Next.js/React/TS; no Blazor) · Security: **0 NuGet CVEs (`NU1902`/`NU1903` resolved)**, JWT revocation, SignalR authz, magic-byte upload checks, rate limiting, and real GHN/SePay/SMTP/Free-AI provider adapters implemented.

## 1. Gate Status

| Gate | Status | Verified Evidence |
|---|---|---|
| **G0** Planning Handoff & Repo Governance | **Complete** | Baseline v0.1 (`fbfec8b`), `.gitignore`, `.gitattributes`, `.editorconfig`, `.env.example`, `CONTRIBUTING.md` merged to `main` (`14713bd`). |
| **G1** Engineering Specification | **Complete** | `docs/04–07`, `10` aligned to `.NET 10` Web API + deferred Next.js frontend (`ADR-01`), `A01–A14` mapped, `O01–O10` fenced. |
| **G2** Backend Foundation | **Complete (Verified)** | `Decorex.slnx` (`src/Decorex.Api`, `tests/Decorex.Tests`), `docker-compose.yml`, EF Core migration `001_InitialBackendFoundation`, reproducible `DevelopmentDataSeeder`, OpenAPI snapshot `openapi/openapi.v1.json`, `docs/FRONTEND_INTEGRATION.md`, `/health/live`, `/health/ready`. |
| **G3** End-to-End API Commerce (Test Adapters) | **Complete (Verified)** | 7/7 xUnit + real PostgreSQL integration & E2E tests passed covering all core workflows, authorization boundaries, SePay webhook idempotency, Q04/Q08 shipping rules, COD, verified reviews, refunds, and 503 provider failure simulation. |
| **G4** Live Readiness & External Providers | **Not verified** | Real GHN, SePay, SMTP, and Free AI credentials have NOT been configured or tested in staging/production yet. |

## 2. Implemented Backend Modules (`src/Decorex.Api`)

- [x] Identity, Authentication (JWT Bearer + HttpOnly Cookie), Customer registration, Owner Seller-invitation & lock/unlock (`AuthController`, `OwnerSellersController`)
- [x] Strict `ADR-08` Authorization Policies (zero role inheritance from `Owner` to `Seller`)
- [x] Customer, Seller & Owner Onboarding Checklists + Seller-only `StoreSettings` (`StoreConfigController`)
- [x] Two-Tier Vietnam Locality (`LocalityProvince` → `LocalityWard` + `ProviderLocalityMapping`) & Customer Address Book (`LocalitiesAndAddressesController`)
- [x] Catalog, Occasions, Packing Profiles, Stocked / Backorder / Custom variants, Seller inventory adjustment (`CatalogController`)
- [x] Private Custom Design Requests, Messages (+ SignalR push), Design Revisions, Quotes, Finished Proofs, separate Commercialization Consent (`CustomRequestsController`)
- [x] Mixed Cart, Prerequisite Gate (`PREREQUISITE_MISSING` 409), Checkout Preview, Split/Combined Orders, Largest-Remainder Integer-VND Vouchers, Atomic Stock/Backorder Reservations (`CartController`, `CheckoutAndOrdersController`)
- [x] SePay VietQR Intent (`LocalSimulation`) & Idempotent Webhook Processing + Unmatched Fund Preservation (`WebhooksController`)
- [x] Q04 Custom Shipping Adjustment (Customer Approval Required), GHN Dispatch (`LocalSimulation`), Manual Alternate Carrier (feature-flagged), Q08 Seller-Absorbed Variance, Q09 Receipt Confirmation, COD Collection & Remittance (`ShipmentsAndAfterSalesController`)
- [x] After-Sales Cases, Inspection-Gated Restock, Refund Cap & Idempotency (`ShipmentsAndAfterSalesController`)
- [x] Verified Product Reviews (Shopee functional parity, anonymous masking, Seller reply, reporting) (`ReviewsController`)
- [x] Monthly Membership Tiers, Seller Vouchers, Privacy-Masked Leaderboard (`LoyaltyAndVouchersController`)
- [x] Notifications + SignalR `/hubs/commerce` (`NotificationsController`, `CommerceHub`)
- [x] CMS Blocks, Policy Versioning with `PolicyAuthorityScope`, Analytics Summary, Owner Audit Trail, Read-Only Free AI Support (`CmsPoliciesAnalyticsAiController`)
- [x] Private Media Gateway (`ADR-06`) upload (magic-byte verified) & authorized stream with strict Customer/Seller isolation (`MediaController`)
- [x] Seller Action Center, Unmatched Payment Reconciliation, Expired Reservation Release, Q05 Auto-Completion, Outbox Dispatcher & Monthly Membership Snapshot Calculation (`OperationsController`, `OperationalMaintenanceService`, `OperationalBackgroundWorker`)
- [x] Real External Provider Adapters implemented per official docs (`SePayPaymentAdapter`, `GhnShippingAdapter`, `SmtpEmailAdapter`, `OpenAiCompatibleFreeAiAdapter`, `DisabledAiAdapter`) alongside `LocalSimulation*` adapters
- [x] Security Hardening: 0 NuGet CVEs (`10.0.16` / `10.0.4` / `10.3.1`), immediate JWT `SecurityStamp` revocation on lock, SignalR `CommerceHub` ownership check, and ASP.NET Core Rate Limiting (`auth-limit`, `webhook-limit`, `ai-limit`)
- [x] Automated GitHub Actions CI (`.github/workflows/backend-ci.yml`) running `.NET 10` build + PostgreSQL 16 xUnit suite

## 3. Verified Automated Test Results (Real PostgreSQL)

Command: `dotnet test Decorex.slnx` against isolated PostgreSQL (`decorex_test`, clean `EnsureDeleted` → `Migrate` → `Seed` per fixture):
- **Passed: 9 / 9 · Failed: 0 · Skipped: 0 · Build Warnings: 0 · NuGet CVEs: 0**
  1. `HealthChecks_And_OpenApiDocument_Work` — PASS
  2. `AuthorizationBoundaries_OwnerSellerCustomer_AreEnforcedServerSide` — PASS
  3. `Localities_Validation_And_PrerequisiteMissing_Contract_Work` — PASS
  4. `EndToEnd_MixedOrder_SePayWebhook_Q08ShippingVariance_Cod_Review_And_RefundCap` — PASS
  5. `CustomDesignFlow_CommercializationConsent_And_Q04ShippingAdjustment_Work` — PASS
  6. `ExternalProviderFailure_Returns503_And_AiIsReadOnly_And_ProductionGuardBlocksMocks` — PASS
  7. `Onboarding_SellerInvite_LockUnlock_Cms_Notifications_Membership_And_Leaderboard_Work` — PASS
  8. `PrivateMediaGateway_EnforcesResourceIsolation_PerAdr06` — PASS
  9. `SecurityAndOperations_JwtRevocation_UnmatchedReconciliation_VoucherTier_ConfigNonRetroactivity_And_Maintenance` — PASS

See `docs/BACKEND_AUDIT_REPORT.md` for full requirement-by-requirement audit evidence.

## 4. Known Limitations & Remaining Items

1. **External Providers (`GHN`, `SePay`, `SMTP`, `Free AI`):** Currently backed by `LocalSimulation` adapters (hard-blocked in `Production`). Real staging/live verification requires credentials in Gate G4.
2. **GitHub Visibility & Branch Protection:** Repository is currently `public` and `main` branch protection must be configured in GitHub Settings UI (`gh` CLI not installed on this machine).
3. **Open Business Decisions (`O01–O10`):** Remain `[O]` and fenced inside Seller self-service `StoreSettings`.
4. **NuGet Advisory Warnings (`NU1902`/`NU1903`):** Reported on transitive `Microsoft.OpenApi` 2.4.1 / `Microsoft.AspNetCore.Identity` 10.0.5 packages; monitor upstream patch releases.
5. **Visual Frontend:** Intentionally deferred to separate Next.js/React/TypeScript development using `docs/FRONTEND_INTEGRATION.md` and `openapi/openapi.v1.json`.
