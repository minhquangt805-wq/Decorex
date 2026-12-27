# Production Readiness Backlog (Gate G4 & Post-UI Completion)

**Current Milestone:** `v0.2.2-empty-store-verified`  
**Current Verdict:** **`READY FOR UI`** — **NOT `READY FOR PRODUCTION`**  
**Last Updated:** 2026-12-27

> **Rule (`AGENTS.md`):** Do **NOT** declare this project production-ready until every mandatory item in this backlog and Gate G4 (`docs/09-readiness-audit.md`) has been implemented, tested, and verified with real evidence. After visual UI integration (Next.js + React + TypeScript), AI agents must autonomously complete all remaining technical items here and consult the project owner **only** for external credentials, unresolved commercial decisions (`O01–O10`), financial commitments, or explicit authorization.

---

## Explicit Scope Boundaries (Preserved)

- **NO bulk product import feature** in the website UI or API. Initial real product data and images will be imported once by an AI agent calling the **existing Seller APIs** (`POST /api/v1/media`, `POST /api/v1/catalog/products`, `POST /api/v1/catalog/products/{id}/publish`). Subsequent products are managed individually by the Seller.
- **NO AI image-processing features** in the website.
- **NO marketplace, staff/worker management, production scheduling, raw materials, label printing, or driver dispatch** (per `docs/01-business-baseline.md`).

---

## 1. Authentication, Email Verification & Account Security (`FR-01`, `FR-02`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-01` | **Registration Email Verification:** Generate expiring 6-digit OTP / verification token on `POST /api/v1/auth/register`, dispatch via `IEmailSender`, add `POST /api/v1/auth/verify-email` and `POST /api/v1/auth/resend-verification`, enforce unverified-account activation gate before login/checkout. | Missing (`EmailConfirmed = true` hardcoded for Dev speed) | No (use `LocalSimulation` in Dev, real SMTP in Staging/Prod) |
| `PRB-02` | **Real Password Recovery Emails:** Connect `POST /api/v1/auth/forgot-password` to live SMTP/Brevo/Resend with bilingual VI/EN templates and verify inbox delivery (disable `DevResetToken` response in Production — already guarded). | Simulated only (`LocalSimulationEmailAdapter`) | Yes — SMTP / email provider credentials |
| `PRB-03` | **Privileged MFA (TOTP) & Production Password Policy:** Add TOTP authenticator app MFA for `Owner` and `Seller` accounts and raise production minimum password length to 12 characters (`docs/05-architecture-security.md`). | Missing | No |

---

## 2. SePay Payment & Financial Completeness (`FR-14`, `FR-15`, `B11`, `Q03`, `O01`, `O10`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-04` | **Live SePay Sandbox & Production Verification:** Configure `Providers:PaymentMode=SePay`, verify dynamic VietQR scan (`qr.sepay.vn/img`), live `Authorization: Apikey` webhook delivery, retry/idempotency, and IP allowlisting. | Adapter implemented (`SePayPaymentAdapter`); **unverified live** | Yes — SePay account, bank account, webhook API key |
| `PRB-05` | **Overpayment Credit / Refund Exception Flow:** Handle transfers exceeding remaining obligation without inflating `Order.PaidAmountVnd` beyond net due; record explicit excess/credit balance for Seller reconciliation or refund. | Partially implemented | No (technical invariant) |
| `PRB-06` | **Per-Product-Type COD (`Q03`) & Fixed-VND Catalog Deposit (`B11`, `O10`):** Extend `StoreSettings` and `ComputePaymentSplit` to support per-product-type COD eligibility (Stocked vs Made-to-Order vs Custom) and Seller-configurable fixed-VND deposit option in addition to percentage. | Partially implemented (global `CodEnabled` + percentage deposits) | Seller config at onboarding (`O10`) |
| `PRB-07` | **Policy Version Snapshot on Orders (`A07`):** Record exact published `PolicyVersion` IDs accepted at checkout inside `Order.PolicySnapshotJson` alongside `StoreSettings` commercial rules. | Partially implemented (currently snapshots `StoreSettings` only) | No |

---

## 3. GHN Shipping, Tracking, COD & Returns (`FR-16`–`FR-21`, `Q01`, `Q04`, `O03`, `O04`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-08` | **Live GHN Staging & Production Verification:** Configure `Providers:ShippingMode=Ghn`, verify real `/shipping-order/fee` & `/shipping-order/create` against GHN Staging/Live, and validate actual parcel fee reconciliation (`Q08`). | Adapter implemented (`GhnShippingAdapter` mocked-HTTP tested); **unverified live** | Yes — GHN `Token` & `ShopId` |
| `PRB-09` | **GHN Tracking Webhook / Polling & Return Shipments:** Receive live GHN status callbacks (or scheduled polling) to advance `Shipments` (`InTransit` → `Delivered` / `DeliveryFailed` / `Returned`) and trigger `Q05` auto-completion. | Missing (currently Seller manual status updates) | Yes — GHN webhook/callback URL setup |
| `PRB-10` | **Actual Packed Parcel Weight/Dimensions at Dispatch:** Replace the 500g fallback in `DispatchShipmentAsync` with summed `PackingProfile` weights/dimensions from the shipment's items. | Partially implemented | No |
| `PRB-11` | **Q04 Custom Shipping Decrease & Manual Carrier Quote Flow (`O04`):** Support Q04 shipping fee decrease adjustment when custom parcel costs less than estimate, plus explicit Seller fee-quote + Customer acceptance workflow when `ManualAlternateCarrierEnabled = true`. | Partially implemented (`ManualAlternate` feature-flagged off) | Seller policy confirmation (`O04`) |

---

## 4. Transactional Email Notifications (`FR-28`, `O07`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-12` | **Live Email Notifications & Outbox Templates:** Wire bilingual VI/EN email templates into `OutboxMessages` for order confirmation, payment received, deposit expiry reminder, Q10 custom design reminder, shipment dispatched, and after-sales resolution; verify delivery via live SMTP and add dead-letter alerting after max retries. | Simulated (`OutboxMessages` dispatches to `LocalSimulationEmailAdapter`) | Yes — SMTP / Brevo / Resend credentials |

---

## 5. Free-Tier or Local AI Integration (`FR-31`, `B15`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-13` | **Live Free-Tier / Local Read-Only AI Verification:** Configure an approved free-tier or local OpenAI-compatible endpoint (`Providers:AiMode=OpenAiCompatibleFree`), verify read-only responses, daily quota cap enforcement, and graceful FAQ fallback (strictly zero paid tiers). | Adapter implemented (`OpenAiCompatibleFreeAiAdapter` mocked-HTTP tested); **unverified live** | Yes — approved free-tier API key or local model host |

---

## 6. Complete Vietnamese Administrative Locality Data (`FR-37`, `B18`, `A09`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-14` | **Full Official Vietnam Two-Tier Locality Dataset & GHN Mappings:** Import the complete official Vietnam Province → Ward dataset (replacing the 3-province / 5-ward Dev seed) and verified `ProviderLocalityMappings` for GHN, plus an admin/maintenance refresh & obsolete-ward remediation flow. | Partially implemented (schema & APIs complete; Dev reference subset only) | No (official public dataset + GHN master-data API) |

---

## 7. Real Product Data & Media (Via Existing Seller APIs Only)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-15` | **Initial Real Catalog Seeding via Seller APIs:** Once Seller provides real handmade wool/crochet product details and photos, an AI agent will import them via existing Seller APIs (`POST /api/v1/media`, `POST /api/v1/catalog/products`, `/publish`). **No bulk import UI/API or AI image processing will be added to the website.** | Pending real product catalog & images from Seller | Yes — real product copy, prices, and photos |

---

## 8. Remaining Partial Functional Workflows (From Independent Audit)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-16` | **Custom Design Strict State Guards & Automated Q10 Escalation:** Require approved `DesignRevision` before quote acceptance (when revisions exist), supersede prior approvals on new revision, require approved `FinishedProductProof` before dispatching custom orders (`B05`), and schedule automated Q10 nonresponse reminders + Seller escalation view. | Partially implemented | No |
| `PRB-17` | **Multi-Occasion M:N Product Tagging & Curated Collections (`B03`):** Allow one product to belong to multiple occasions and Seller-curated collections. | Partially implemented (single `OccasionId`) | No |
| `PRB-18` | **Review Media Attachments & Moderation Polish (`FR-24`, `A11`):** Allow Customers to attach verified review photos (`PublicReview` scope) and expose Seller moderation resolution actions. | Partially implemented | No |
| `PRB-19` | **Membership Previous-Month `Asia/Ho_Chi_Minh` Boundary & Leaderboard Opt-In (`B12`, `O05`):** Align monthly tier calculation strictly to previous completed calendar month in `Asia/Ho_Chi_Minh` (excluding shipping fee) and add customer privacy opt-in toggle for leaderboard display. | Partially implemented | Seller tier thresholds confirmation (`O05`) |
| `PRB-20` | **Owner Traffic/Conversion Metrics & Extended Store Branding (`FR-30`, `FR-33`):** Add Owner traffic/conversion analytics, COD/refund drilldowns, and Seller store branding/social/FAQ/SEO fields in `StoreSettings`. | Partially implemented | No |

---

## 9. Production Security, Deployment, Storage, Monitoring & Recovery (`NFR-04`–`NFR-09`, `A14`)

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-21` | **Persistent External Media Storage:** Move `private-media` / public product images from local container filesystem to durable object storage (e.g., S3/R2/GCS or persistent mounted volume) while preserving `MediaController` authorization gateway. | Local disk only | Yes — hosting/storage account |
| `PRB-22` | **Encrypted Integration Credential Store & Secret Rotation (`FR-36`):** Store Seller-entered provider tokens encrypted at rest (ASP.NET Core Data Protection / KMS) with masked read and disconnect guards. | Env vars / user-secrets only | Yes — deployment environment |
| `PRB-23` | **Production Deployment, TLS/HTTPS, HSTS, CSP & GitHub Governance:** Deploy behind HTTPS reverse proxy with HSTS/CSP headers, configure production CORS origins, set GitHub repo visibility to `Private`, and enable `main` Branch Protection. | Not deployed; GitHub repo currently `public` without branch protection | Yes — domain, hosting, GitHub Settings UI |
| `PRB-24` | **Monitoring, Structured Logging, Scheduled `pg_dump` Backups & Restore Runbook:** Configure centralized log aggregation (with secret redaction), uptime/health alerting (`/health/live`, `/health/ready`), automated daily PostgreSQL `pg_dump` backups to off-host storage, and execute a staging restore drill. | Local cold backup/restore drill passed; production automation pending | Yes — hosting/backup destination |

---

## 10. Full-System Post-UI Testing & Final Gate G4 Acceptance

| ID | Task | Current State | Owner Input Required? |
|---|---|---|---|
| `PRB-25` | **Full-System E2E & Accessibility Acceptance (Post-UI):** After Next.js frontend integration, execute browser E2E across all 4 actors (Guest, Customer, Seller, Owner), Cookie + CORS + SignalR realtime flows, WCAG 2.2 AA contrast/keyboard checks, responsive breakpoints (`1440`/`1280`/`768`/`375`), and live sandbox verification for SePay, GHN, SMTP, and Free AI. | Deferred until visual UI is built & Gate G4 credentials provided | Yes — final human acceptance sign-off |
