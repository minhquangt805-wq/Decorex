# 07 · Phased Implementation Plan & Agent Handoff

Version 1.1 — 2026-12-27. Status: **Backend Foundation Execution Plan (`[E]`)** — Updated for **ASP.NET Core Web API (.NET 10) + PostgreSQL 16 + EF Core + ASP.NET Core Identity** Modular Monolith, with visual frontend deferred to **Next.js + React + TypeScript** (no Blazor).

> **Execution Rule (`AGENTS.md`):** Build the complete, independently runnable Backend Foundation (`Decorex.slnx` -> `src/Decorex.Api`, `tests/Decorex.Tests`) with OpenAPI contracts, DTOs, Docker Compose, migrations, reproducible dev seed data, test adapters (blocked in Production), and automated xUnit + PostgreSQL integration tests. Visual UI remains deferred.

---

## 1. Milestone & Work Package Roadmap

| Phase | WP ID | Bounded Work Package | Depends On | Key Deliverables & Exit Criteria |
|---|---|---|---|---|
| **P0** | `WP-01` | **Solution & CI Foundation** | G1 Approval | Create `HandmadeCommerce.sln` (`.NET 10`: `HandmadeCommerce.Web` + `HandmadeCommerce.Tests`), PostgreSQL 16 connection config, EF Core `AppDbContext`, `AuditEvents`, `/health/live`, `/health/ready`, redacting logger, localization `.resx` (`vi`/`en`). `dotnet test` green. |
| **P1** | `WP-02` | **Identity, Roles & Authorization Matrix** | `WP-01` | ASP.NET Core Identity (`Owner`, `Seller`, `Customer`), Static SSR Login/Logout with Antiforgery, Owner Seller-invite & lock/unlock (`SecurityStamp` 10s revocation), Customer register/recovery, Policy definitions + negative API tests (`AT-SEC-01`, `AT-SEC-02`). |
| **P1** | `WP-03` | **Vietnam Two-Tier Locality & Prerequisite Engine** | `WP-02` | `LocalityCatalog` (`Province` -> `Ward`), `ProviderLocalityMappings`, `CustomerAddresses`, shared searchable combobox component, `PREREQUISITE_MISSING` error contract + safe `returnUrl` remediation flow (`AT-ADR-01`, `AT-ONB-02`). |
| **P1** | `WP-04` | **Store Settings, Onboarding & Policy Versioning** | `WP-03` | `StoreSettings` (Seller-only commercial fields), Seller & Customer first-login resumable checklists, `IntegrationConnections` encrypted secret store, `PolicyDocuments`/`PolicyVersions` with `AuthorityScope` enforcement (`AT-ONB-01`, `AT-POL-01`). **Exit Gate: G2.** |
| **P2** | `WP-05` | **Catalog, Occasions, Shipping Profiles & CMS** | `WP-04` | `Products`, `ProductTranslations` (`vi`/`en`), `ProductVariants`, `Occasions`, `ShippingProfiles`, sanitized `CmsBlocks`, availability badge derivation, public storefront SSR pages (`AT-CAT-01`, `AT-CMS-01`). |
| **P2** | `WP-06` | **Inventory, Backorder & Global Capacity Engine** | `WP-05` | `StockReservations`, `InventoryMovements`, atomic lock-ordered reserve/commit/release, background hold-expiry worker, FIFO restock allocation, Seller/Owner low-stock alerts (`AT-INV-01`). |
| **P3** | `WP-07` | **Custom Design Workspace & Private Media** | `WP-05` | Private media gateway (`/api/media/{id}`), `CustomRequests`, `CustomMessages`, immutable `DesignRevisions` & `CustomQuotes`, finished-product approval, Q10 reminder/escalation worker, `CommercializationConsents` (`AT-CUS-01..04`). |
| **P4** | `WP-08` | **Cart, Checkout Quote, Orders & Payment Ledger** | `WP-06`, `WP-07` | Mixed `Carts` (guest merge + server revalidation), `CheckoutQuotes`, atomic `Orders` + `OrderItems` (largest-remainder discount allocation), `PaymentObligations`, `PaymentTransactions`, `PaymentAllocations`, `LocalSimulationPaymentAdapter` (blocked in Prod) + SePay webhook adapter (`AT-CHK-01..02`, `AT-PAY-01`). |
| **P4** | `WP-09` | **Shipping Quote, GHN Adapter, Manual Carrier & COD** | `WP-08` | `IShippingProvider` (`TestGhnAdapter` + `GhnLiveAdapter` + `ManualCarrierAdapter`), parcel estimator, Q08 Seller-side variance ledger, Q04 custom shipping revision flow, `Shipments`/`ShipmentEvents`, `CodCollections`/`CodRemittances`, Q05 auto-completion, Q09 dual confirmation (`AT-SHP-01..03`, `AT-COD-01`). |
| **P5** | `WP-10` | **After-Sales Cases, Returns & Refund Engine** | `WP-09` | `AfterSalesCases` (`Cancellation`, `Return`, `Complaint`, `DeliveryDispute`, `DeadlineDelay` Q06), post-inspection restocking, `RefundRecords` (approve -> execute -> reconcile, refundable cap, Q11 capability-based auto vs manual) (`AT-REF-01`). |
| **P6** | `WP-11` | **Verified Reviews (Shopee Parity)** | `WP-09` | `ProductReviews`, verified delivery gate, star/media/anonymous display, custom photo privacy opt-in, seller reply, report/moderation (`AT-REV-01`). |
| **P6** | `WP-12` | **Monthly Membership, Leaderboard & Vouchers** | `WP-10` | `MembershipTiers`, `MembershipSnapshots` (Asia/Ho_Chi_Minh monthly job), weekly/monthly privacy-safe leaderboard, `Vouchers`/`VoucherGrants`/`VoucherRedemptions` (feature-flagged pending `O05`) (`AT-LOY-01`). |
| **P6** | `WP-13` | **Dashboards (Seller Action Center & Owner Analytics)** | `WP-10`, `WP-12` | Prioritized Seller Action Center (deadlines, Q10 escalations, unmatched payments, pending refunds, low stock) & Owner read-only analytics dashboard (`FR-29`, `FR-30`). |
| **P7** | `WP-14` | **Free-Only AI Support Adapter & FAQ Fallback** | `WP-05`, `WP-08` | Feature-flagged `IAiProvider` with read-only allowlisted tools, daily free-tier quota guard, FAQ + social link fallback (`AT-AI-01`). |
| **P7** | `WP-15` | **Full E2E, Negative Security & Performance Suite** | `WP-10`–`WP-14` | Browser E2E suite across all roles, concurrency stress tests, `NFR-03` read benchmark (`p95 < 500ms`), WCAG 2.2 AA audit. **Exit Gate: G3.** |
| **P8** | `WP-16` | **Provider Sandbox Spikes, Backup Drill & Handover** | `WP-15` + `O01–O10` | Real GHN staging/live verification, selected payment provider sandbox/live verification, legal policy publication, `pg_dump`/restore drill + webhook reconciliation (`AT-OPS-01`), Seller handover runbook. **Exit Gate: G4.** |

---

## 2. Database Migration Strategy & Rollback Plan

- **Additive Migrations Only:** Each WP introducing tables generates a named EF Core migration (`001_FoundationIdentity`, `002_LocalityAndStoreConfig`, `003_CatalogInventory`, `004_CustomDesign`, `005_OrdersPayments`, `006_ShipmentsCodAfterSales`, `007_ReviewsLoyalty`).
- **Pre-Deploy Safety:** Never drop/rename live financial columns; verify `dotnet ef database update` on both an empty DB and an upgraded DB in CI.
- **Rollback:** Before any Staging/Prod migration, take a verified `pg_dump` snapshot. Application deploys use blue/green or versioned release directory so code rollback pairs cleanly with additive backward-compatible migrations.

---

## 3. Handoff Instructions for Phase 1 (`WP-01`)

When Gate **G1** is approved by the user, start with **`WP-01` ONLY**:
1. Create solution `HandmadeCommerce.sln` at the root of `Decorex` with `HandmadeCommerce.Web` and `HandmadeCommerce.Tests`.
2. Configure PostgreSQL 16 via `IDbContextFactory<AppDbContext>` (connection string from User Secrets / env var — never committed).
3. Implement `AuditEvents`, correlation ID middleware, secret-redacting logging, `/health/live`, `/health/ready`, and bilingual `.resx` scaffolding.
4. Run `dotnet build -c Release` and `dotnet test -c Release`, then report exact observed output before requesting `WP-02`.
