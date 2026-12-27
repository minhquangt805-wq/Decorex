# Implementation Progress, Test Results & Known Issues

Last updated: 2026-12-27 · Active Spec Branch: `docs/engineering-spec` · Stable Branch: `main`

## 1. Gate Status

| Gate | Status | Evidence |
|---|---|---|
| **G0** Planning Handoff & Repo Governance | **Complete** | Baseline v0.1 committed (`fbfec8b`); `.gitignore`, `.gitattributes`, `.editorconfig`, `.env.example`, `CONTRIBUTING.md` added on `docs/engineering-spec`. |
| **G1** Engineering Specification | **Draft complete — awaiting User G1 approval** | `docs/04–07`, `10` authored (`09a16f6`); `A01–A14` mapped in `docs/09-readiness-audit.md`; `O01–O10` fenced. **No application code generated.** |
| **G2** Foundation (`WP-01`–`WP-03`) | Not started | Blocked on Gate G1 user approval. |
| **G3** End-to-End Commerce (`WP-04`–`WP-14`) | Not started | Blocked on Gate G2. |
| **G4** Live Readiness & Handover (`WP-15`–`WP-16`) | Not verified | Blocked on Gate G3 and real provider staging verification. |

## 2. Work Package Checklist (`docs/07-implementation-plan.md`)

- [ ] `WP-01`: Solution skeleton, PostgreSQL 16 baseline migration, CI, Identity + Owner/Seller/Customer separation, test adapters
- [ ] `WP-02`: StoreSettings, Onboarding wizard, Prerequisite Gate (`PREREQUISITE_MISSING`), Readiness checks
- [ ] `WP-03`: Two-tier Vietnam `LocalityCatalog` + `ProviderLocalityMappings` + shared address combobox
- [ ] `WP-04`: Bilingual VI/EN Catalog (Occasion-first, Stocked / Backorder / Custom) + PackingProfiles
- [ ] `WP-05`: Inventory `StockReservations` + `CapacityLimits` + lock ordering (`ADR-02`)
- [ ] `WP-06`: Mixed Cart, Packing estimator, Shipping Quote (`GHN` adapter + `LocalSimulation`)
- [ ] `WP-07`: Checkout, `PaymentObligations` (`Fixed` / `PendingEstimate`), `PaymentAllocations`, Order snapshots
- [ ] `WP-08`: Custom Order private design/finished-product approval + separate commercialization consent + private media gateway
- [ ] `WP-09`: SePay payment intent, VietQR, idempotent webhook processing, partial/late receipt reconciliation
- [ ] `WP-10`: Split/Combined Shipments, GHN tracking, COD collection & remittance, Manual alternate carrier (feature-flagged)
- [ ] `WP-11`: After-Sales Cases (cancel/return/refund), inspection-gated restock, proportional refund cap
- [ ] `WP-12`: Verified Product Reviews (Shopee functional parity), anonymous display, media moderation, Seller replies
- [ ] `WP-13`: Monthly Membership Tiers, Weekly/Monthly Ranking, Seller Vouchers (largest-remainder integer VND)
- [ ] `WP-14`: Content/Policy editor (conflict-guarded), Notifications + Outbox, Read-only Free AI assistant (disabled by default)
- [ ] `WP-15`: Authorized External Provider Verification Spikes (GHN staging, SePay sandbox, SMTP, Free AI)
- [ ] `WP-16`: Performance benchmark (`NFR-03`), Backup/Restore drill (`AT-17`), Legal/Handover runbook (Gate G4)

## 3. Automated & Manual Test Results

- **Unit / Integration / E2E Tests:** None executed yet (no application project exists before Gate G1 approval).
- **External Provider Verification (GHN, SePay, SMTP, Free AI):** **Not verified** — zero live/staging credentials configured or tested.

## 4. Known Issues, Restrictions & Open Items

1. **GitHub Repository Visibility (`public`):** Verified via GitHub API (`https://api.github.com/repos/minhquangt805-wq/Decorex`) that the repository is currently **`public`**. `gh` CLI is not installed in this environment, so switching visibility to **`private`** requires the repository owner to update **Settings → General → Danger Zone → Change visibility** on GitHub.
2. **GitHub Branch Protection on `main`:** Not yet verifiable/configurable via CLI because `gh` CLI and a GitHub admin API token are not available in this environment. Owner should enable **Settings → Branches → Add branch protection rule (`main`)** (require pull request before merging, block force pushes).
3. **Open Business Decisions (`O01–O10`):** Preserved as `[O]` in `docs/01-business-baseline.md`; fenced behind Seller self-service settings until Gate G4.
4. **External Provider Contracts:** GHN, SePay, Email, and Free AI capabilities are documented only; real staging tests are scheduled in `WP-15`.
