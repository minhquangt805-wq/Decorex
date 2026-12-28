# Production Readiness Backlog (Gate P & Post-UI Completion)

**Branch:** `feat/full-core-decorex` (Local Core Backend — Gate I Candidate)  
**Verdict:** **Local Core Complete (Pending Dot Gate I Sign-Off)** — **NOT `READY FOR PRODUCTION`**  
**Last Updated:** 2026-12-28 (VN)

> **Rule (`AGENTS.md`):** Do **NOT** declare this project production-ready until every mandatory Gate P / Post-UI item in this backlog has been verified with real credentials, live sandboxes, deployed infrastructure, and full-system browser E2E after UI integration.

---

## Explicit Scope Boundaries (Preserved)

- **NO bulk product import feature** in website UI or API.
- **NO AI image-processing features** in the website.
- **NO marketplace, staff/worker management, production scheduling, raw materials, label printing, or driver dispatch**.

---

## Complete PRB-01 .. PRB-25 Accurate Status Mapping

| ID | Requirement / Task | Current Verified State (2026-12-28) | Gate / Owner Input |
|---|---|---|---|
| `PRB-01` | Registration Email Verification (6-digit keyed-HMAC OTP, atomic single-use `pg_advisory_xact_lock`, 15m TTL, 60s resend cooldown, activation gate) | **Implemented & Verified Locally** (`Cluster1_2`, `DotRemediationVerificationTests`, `P0_4`) | Gate I Done (live SMTP in `PRB-02`/`PRB-12`) |
| `PRB-02` | Real Password Recovery & Verification Emails via live SMTP/Brevo/Resend | **Adapter Implemented (`SmtpEmailAdapter`); Unverified Live** (`LocalSimulation` active locally) | Gate P — SMTP credentials |
| `PRB-03` | Privileged MFA (TOTP encrypted at rest via `IDataProtector`, isolated pending secret, re-auth, 8 one-time recovery codes, `SecurityStamp` + per-device `UserSession` revocation, fail-closed Cookie CSRF) | **Implemented & Verified Locally** (`DotRemediationVerificationTests`, `P0_4`) | Gate I Done |
| `PRB-04` | Live SePay Sandbox & Production Verification (dynamic VietQR, live webhook, IP allowlist) | **Adapter Implemented (`SePayPaymentAdapter`); Unverified Live** | Gate P — SePay account & webhook API key |
| `PRB-05` | Overpayment Credit / Refund Exception & Canonical Stock Invariants (`OnHand` vs `Reserved` vs `Committed`, deduct `OnHand` at Dispatch only, O-S03 late-payment race) | **Implemented & Verified Locally** (`P0_1_PaymentStockOverpayRaceTests`) | Gate I Done |
| `PRB-06` | Per-Product-Type COD (`Stocked`/`MadeToOrder`/`Custom`) & Fixed-VND / Percentage Deposit + Variant Override | **Implemented & Verified Locally** (`Cluster5_CartVouchersDepositsTests`) | Gate I Done (Seller commercial config at onboarding) |
| `PRB-07` | Policy Version Snapshot on Orders (`A07`) & Mandatory Registration Policy Gate (fail-closed `503` if missing) | **Implemented & Verified Locally** (`Cluster1_2`, `DotRemediationVerificationTests`) | Gate I Done |
| `PRB-08` | Live GHN Staging & Production Verification (`/shipping-order/fee`, `/shipping-order/create`) | **Adapter Implemented (`GhnShippingAdapter`); Unverified Live** | Gate P — GHN `Token` & `ShopId` |
| `PRB-09` | Live GHN Tracking Webhook / Polling & Return Shipments | **Deferred to Gate P** (manual/simulated status updates active locally) | Gate P — GHN webhook/callback URL |
| `PRB-10` | Actual Packed Parcel Weight from `PackingProfile` at Dispatch (no hardcoded 500g fallback) | **Implemented & Verified Locally** (`Cluster6_ShippingExchangeReviewsTests`) | Gate I Done |
| `PRB-11` | Q04 Custom Shipping Increase & Decrease Adjustment + Pre-Handoff Address Amendment Consent + Manual Alternate Carrier Explicit Quote & Consent (no fake 0 fee) | **Implemented & Verified Locally** (`P0_3_AddressAmendmentManualQuoteTests`) | Gate I Done |
| `PRB-12` | Live Transactional Email Notifications & Outbox Templates via live SMTP | **Outbox + Per-Recipient Routing + Dead-Letter Implemented; Live SMTP Unverified** | Gate P — SMTP credentials |
| `PRB-13` | Live Free-Tier / Local Read-Only AI Verification (`OpenAiCompatibleFreeAiAdapter`) | **Adapter Implemented (mocked-HTTP tested); Unverified Live** | Gate P — free-tier/local AI endpoint |
| `PRB-14` | Official Vietnam Two-Tier Locality Dataset (**34 provinces / 3,321 wards** — 2,599 `Xã`, 709 `Phường`, 13 `Đặc khu`, SHA-256 `82928729...`) + Live GHN `ProviderLocalityMappings` | **Official 34/3,321 MoF/NSO Dataset Imported & Verified Locally (0 fake GHN mappings); Live GHN Mapping Pending Gate P** | Gate P — live GHN master-data sync |
| `PRB-15` | Real Product Catalog & Photos Imported via Existing Seller APIs | **Pending Real Seller Data** (dev seed only in non-Production) | Gate P — real product copy & photos |
| `PRB-16` | Custom Design Strict Guards (approved revision before quote, verified deposit before production, approved proof before dispatch, post-deposit immutable amendments, bounded cursor chat & multi-media) | **Implemented & Verified Locally** (`Cluster4`, `P0_5`) | Gate I Done |
| `PRB-17` | Multi-Occasion & RecipientGroup M:N Tagging, Gallery, Same-Variant Filter Before Pagination, Facets & Wishlist | **Implemented & Verified Locally** (`Cluster3_CatalogLedgerWishlistTests`) | Gate I Done |
| `PRB-18` | Immutable Verified Review + 90-Day Supplement (max 1) + Media-Only Moderation & Appeal | **Implemented & Verified Locally** (`Cluster6_ShippingExchangeReviewsTests`) | Gate I Done |
| `PRB-19` | Derived-Only Signed Spend Ledger, Weekly/Monthly Leaderboard Cutoff Finalization, Zero Opt-Out Leak, Refund Reversal & Idempotent Private Auto-Rewards | **Implemented & Verified Locally** (`Cluster7_8_LoyaltyActionCenterTests`) | Gate I Done |
| `PRB-20` | Owner-Assigned Privileged Integration Capability, Separate Owner/Seller Roles, Extended Store Branding & Actionable Seller Action Center Queue | **Implemented & Verified Locally** (`Cluster7_8`, `P0_4`) | Gate I Done |
| `PRB-21` | Persistent External Media Storage (S3/R2/GCS or persistent volume behind `MediaController`) | **Local Disk Only** | Gate P — hosting/storage account |
| `PRB-22` | Production KMS / Encrypted Integration Credential Store & Live Secret Rotation | **Config Rotation Guard (`CanManageProviderIntegrations` + MFA step-up) Implemented; Live KMS Pending Deployment** | Gate P — deployment environment |
| `PRB-23` | Production Deployment, TLS/HTTPS, HSTS, CSP, Production CORS, Private GitHub Repo & `main` Branch Protection | **Not Deployed** | Gate P — hosting, domain, GitHub Settings UI |
| `PRB-24` | Production Monitoring, Centralized Logging, Scheduled Off-Host `pg_dump` Backups & Staging Restore Drill | **Synthetic Local Backup/Restore/Reconcile Verified (`P1_BenchmarkAndBackupRestoreTests`); Production Automation Pending** | Gate P — hosting/backup destination |
| `PRB-25` | Full-System Post-UI Browser E2E, WCAG 2.2 AA Accessibility & Responsive Acceptance | **Deferred Until Noël V10 UI Integration** | Post-UI Gate |
