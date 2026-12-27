# 05 · System Architecture, Technology Decisions & Security Design

Version 1.0 — 2026-12-27. Status: **Engineering Proposal (`[E]`)** fulfilling `docs/01`–`04`, `08`, and resolving `A07`, `A08`, `A10`, `A12`, `A14` from `docs/09-readiness-audit.md`.

---

## 1. Architectural Style & Module Boundaries (`[C]` updated 2026-12-27)

The backend is designed as an independently runnable **ASP.NET Core Web API (.NET 10) Modular Monolith** (single deployable API project `src/Decorex.Api` + single xUnit test project `tests/Decorex.Tests`). Visual frontend implementation is **deferred** to a separate **Next.js + React + TypeScript** application (do **not** introduce Blazor).

```mermaid
flowchart TD
    Frontend["Future Frontend<br/>Next.js + React + TypeScript (Deferred)"]
    Ext["External Providers (GHN, Payment/SePay, Free AI, Email)"]

    subgraph ApiApp["Decorex.Api (.NET 10 Web API Modular Monolith)"]
        API["HTTP & Realtime Layer<br/>REST Controllers (v1 DTOs) + OpenAPI/Swagger<br/>SignalR Hub (Notifications / Custom Chat) + Webhooks"]
        App["Application Services (Bounded Modules)<br/>Identity | Onboarding & StoreConfig | Locality | Catalog & Inventory<br/>CustomDesign | Cart & Checkout | Payments | Shipping & COD<br/>AfterSales | Reviews | Loyalty & Vouchers | Notifications | CmsAnalytics | AiSupport"]
        Adapters["External Adapter Layer (Interfaces)<br/>IShippingProvider | IPaymentProvider | ILocalitySource | IEmailSender | IAiProvider"]
        Data["Persistence Layer<br/>EF Core 10 + AppDbContext (Scoped per HTTP request)<br/>Outbox & Reservation Expiry Support"]
    end

    PG[("PostgreSQL 16<br/>Transactional ACID + Partial Unique Indexes")]
    Media[("Private Media Storage<br/>Authorized Stream Endpoint")]

    Frontend -->|"REST JSON + Auth Cookie/Bearer + SignalR"| API
    Ext -->|"Signed Webhooks"| API
    API --> App
    App --> Adapters
    App --> Data
    Adapters -->|"TLS / Idempotency Keys"| Ext
    Data --> PG
    App --> Media
```

### Dependency Direction Rules
1. `Controllers` and `Hubs` accept and return **strict DTOs only** — never expose EF Core domain entities directly as public API contracts, and never mutate `AppDbContext` directly from controllers.
2. `Application Services` enforce **authorization (Layer 2)**, **prerequisite gates (`FR-35` -> `PREREQUISITE_MISSING`)**, and **transactional boundaries**.
3. Cross-module calls occur through explicit service methods inside a shared transaction when atomicity is required.
4. Optional modules (`Loyalty`, `Reviews`, `AiSupport`, `Email`) fail independently and never block core checkout, order tracking, or payment reconciliation (`NFR-04`).

---

## 2. Architecture Decision Records (ADRs)

| ADR | Decision | Rationale & Trade-offs |
|---|---|---|
| **ADR-01** | **Backend Runtime & Stack (`[C]` confirmed 2026-12-27):** `.NET 10`, **ASP.NET Core Web API** (no Blazor), **EF Core 10**, **PostgreSQL 16**, **ASP.NET Core Identity**, **SignalR** (realtime contracts), **OpenAPI/Swagger**, and **xUnit**. Future frontend: **Next.js + React + TypeScript** (deferred). | Decouples backend business invariants, financial ledger, and security from visual UI design; allows an independent frontend developer to integrate via OpenAPI + TypeScript client generation. |
| **ADR-02** | **Transactional Concurrency & Lock Ordering (`[E]`):** Scoped `AppDbContext` per HTTP request with explicit PostgreSQL transactions and deterministic lock ordering (`Variant -> StoreSettings(GlobalCap) -> Order -> Shipment -> Refund`) to prevent deadlocks and overselling (`A06`). | Guarantees atomic stock/capacity holds and clean financial allocation without circuit-state leaks. |
| **ADR-03** | **Adapter Pattern for External Providers (`[E]`):** `IPaymentProvider` (`LocalSimulationPaymentAdapter` + SePay contract), `IShippingProvider` (`LocalSimulationGhnAdapter` + `ManualCarrierAdapter`), `IEmailSender` (`LocalSimulationEmailAdapter`), `IAiProvider` (`LocalSimulationReadOnlyAiAdapter` + `DisabledAiAdapter`). | Isolates unconfirmed commercial providers (`O01`, `O03`, `O07`). Test/simulation adapters and demo seed accounts are explicitly labelled and **hard-blocked at startup when `ASPNETCORE_ENVIRONMENT == Production`**. |
| **ADR-04** | **Transactional Outbox for Notifications & Webhooks (`[E]`):** Persist incoming webhook payloads (`WebhookEvents`) and outgoing notifications (`Notifications` / `OutboxMessages`) inside PostgreSQL before acknowledging (`200 OK`). | Prevents lost webhook receipts or phantom notifications if an email server or downstream handler fails (`FR-28`, `A10`). |
| **ADR-05** | **Strict Two-Tier Vietnam Locality Catalogue (`B18`, `FR-37`):** Store canonical `LocalityCatalog` (`Province` + `Ward`) separately from `ProviderLocalityMappings` (GHN IDs/names). | Allows updating official administrative units or GHN mappings without code redeploy and without mutating historical order snapshots (`A09`). |
| **ADR-06** | **Private Media Gateway (`[E]`):** Store custom design uploads, finished-product proofs, manual delivery proofs, and refund receipts outside public static root; serve exclusively via `GET /api/v1/media/{mediaId}` after server-side resource authorization. | Prevents unauthenticated URL guessing or cross-customer private photo leakage (`FR-02`, `FR-08`, `A11`). |
| **ADR-07** | **Bilingual Localization (`B01`):** API accepts `Accept-Language` (`vi` default, `en` secondary) and stores bilingual content (`NameVi`/`NameEn`, `DescriptionVi`/`DescriptionEn`, localized `PolicyVersions` and `CmsBlocks`). | Allows Next.js frontend to render localized content seamlessly with automatic fallback to `vi` if `en` is blank. |
| **ADR-08** | **Owner vs Seller Authority Separation (`B09`, `A07`):** Separate Identity roles (`Owner`, `Seller`, `Customer`) with **zero role inheritance** from `Owner` to `Seller`. Policy documents carry `AuthorityScope` enforced in backend commands. | Guarantees Owner cannot mutate Seller prices, deposits, COD, stock, or commercial rules even via direct API calls. |

---

## 3. Authentication, Sessions & Account Lifecycle (`FR-01`, `A08`)

- **Dual SPA-Ready Auth Scheme (`[E]`):** Supports **JWT Bearer** (`Authorization: Bearer <token>`) for OpenAPI/Swagger, automated tests, and Next.js server/client calls, **plus** ASP.NET Core Identity **HttpOnly Cookie** (`SameSite=Lax`, `Secure=Always` in Production) via a smart policy scheme so Next.js can integrate with either BFF cookies or Bearer tokens.
- **Development CORS:** Explicit configurable `Cors:AllowedOrigins` (default `http://localhost:3000` in Development with `AllowCredentials()`), never wildcard `*` with credentials.
- **Password Policy:** Minimum 8 characters in Dev / 12 characters recommended in Prod, PBKDF2 hashing via ASP.NET Core Identity, account lockout after 5 failed attempts (15 min cooldown).
- **Session Revocation:** Locking a Seller/Customer account or changing password rotates `SecurityStamp`, invalidating active sessions and JWTs stamped with the old security stamp.
- **Seller Provisioning:** Owner generates an expiring (24h) invitation token (`POST /api/v1/owner/sellers/invite`) without storing plaintext reusable passwords.
- **Customer Recovery:** Self-service password reset token endpoint (`POST /api/v1/auth/forgot-password` & `/reset-password`) dispatched via `IEmailSender` (captured in simulation adapter in Development).

---

## 4. Field & Command-Level Authorization Matrix (`FR-02`, `B09`, `A07`)

> **Zero UI-only Security:** Every command checks authorization in BOTH the presentation gate (`[Authorize(Policy = ...)]`) AND inside the Application Service (`IAuthorizationService.AuthorizeAsync` + resource ownership check).

| Capability / Resource | Guest | Customer (Own) | Customer (Other) | Seller | Owner |
|---|:---:|:---:|:---:|:---:|:---:|
| Browse published catalog, occasions, public policies, `/Guide` | Allow | Allow | Allow | Allow | Allow |
| Manage own profile & Vietnam address book | Deny | Allow | **Deny (403)** | Deny | Deny |
| Cart, checkout quote, place order | Guest cart `[E]` only; Checkout **Deny (401)** | Allow | **Deny (403)** | Deny | Deny |
| Custom request, private messages, design/quote/finished approval, commercialization consent | Deny | Allow | **Deny (403)** | Seller side (reply, propose, proof, request consent) | **Deny (403)** |
| Manage catalog, variants, prices, stock, backorder caps, shipping profiles, CMS, vouchers, loyalty rules | Deny | Deny | Deny | **Allow** | **Deny (403)** |
| Edit `StoreSettings` (brand, contact, pickup, COD eligibility, deposit amounts, store pause) | Deny | Deny | Deny | **Allow** | **Deny (403)** |
| Manage integration credentials (GHN, Payment) | Deny | Deny | Deny | **Allow** (masked) | Read status only (no secret view) |
| Edit `PolicyVersions` (`SellerCommercial` scope) | Deny | Deny | Deny | **Allow** | **Deny (403)** |
| Edit `PolicyVersions` (`SharedSitePolicy` / `OwnerLegal` scope) | Deny | Deny | Deny | Allow (`SharedSitePolicy` only, cannot override commercial params) | Allow (text only; server blocks commercial override) |
| Dispatch shipments, manual carrier proof, COD remittance, payment reconciliation, after-sales resolution, refunds | Deny | Confirm Q09 receipt / open case only | **Deny (403)** | **Allow** | Read-only observation |
| View sales, revenue, traffic, COD/refund metrics & low-stock alerts | Deny | Deny | Deny | Allow (Store Dashboard) | **Allow (Owner Dashboard)** |
| Create/lock/unlock/invite Seller accounts, view full `AuditEvents`, system health/backups | Deny | Deny | Deny | **Deny (403)** | **Allow** |

### Policy Text vs Commercial Rule Consistency Guard (`A07`)
- Executable commercial rules (deposit amounts, COD flags, lead times, capacity caps) live strictly in `StoreSettings` (Seller-owned).
- Before publishing a `PolicyVersion`, a server-side validation check flags if referenced policy placeholders (e.g., `{{InStockDeposit}}`, `{{CustomDepositPercent}}`) are missing or if a policy contradicts disabled commercial modes, logging actor/role/diff in `AuditEvents`.

---

## 5. Secrets Management & Webhook Security (`NFR-05`, `A10`)

- **Secrets at Rest:** Infrastructure secrets (DB connection string, Data Protection master key, SMTP/AI keys) come from environment variables / `.NET User Secrets` (dev) or host secret manager (prod). Seller-entered GHN/Payment tokens are encrypted with ASP.NET Core `IDataProtector` (purpose-scoped per provider) before writing to `IntegrationConnections.EncryptedSecretsBlob`.
- **UI & Log Redaction:** Only last 4 characters (`****a9f2`) are returned to Seller UI. Structured logging uses a redaction filter stripping `Authorization`, `Token`, `ApiKey`, `Secret`, `Password`, and `Cookie`.
- **Webhook Verification:**
  - **Payment Webhook (SePay candidate):** Verify HMAC-SHA256 signature (or configured `Apikey` header per verified provider contract) + timestamp anti-replay window (300s) + receiving bank account match + `transferType == "in"` + unique `(Provider, ProviderTransactionId)`.
  - **GHN Webhook:** Verify shared secret token / `ShopID` match; on unknown or out-of-order status, trigger authoritative `GET order detail` reconciliation before updating canonical shipment state.
  - **Fail-Closed:** Unauthenticated webhooks return `401 Unauthorized` and write a security audit event without mutating any order or ledger row.

---

## 6. AI Support Security Boundary (`B15`, `FR-31`, `O07`)

- Feature-flagged (`AiSupport:Enabled`, default `false` until free provider verified).
- **Read-Only Tool Allowlist:** AI may ONLY call read-only functions: `SearchPublicCatalog`, `GetPublishedPolicies`, `SearchFaq`, and (when authenticated) `GetMyOrderSummary(authenticatedCustomerId)`.
- **Hard Prohibitions:** Zero write tools; cannot quote custom prices, modify deposits, confirm payments, issue refunds, or read other customers' data.
- **No Paid Auto-Upgrade:** Adapter enforces configured free-tier provider & daily request quota; when exhausted or offline, gracefully falls back to curated FAQ search + Seller social links (Messenger/Instagram/Facebook).

---

## 7. Deployment, Observability & Recovery (`NFR-08`, `NFR-09`, `A14`)

- **Environments:** Strictly separated `LocalDev`, `Staging` (sandbox GHN/SePay), and `Production` (live credentials only after Gate G4).
- **Observability:** Correlation ID (`X-Correlation-Id`) propagated across HTTP requests, Blazor circuits, background workers, and `AuditEvents`; `/health/live` and `/health/ready` (DB connectivity) endpoints restricted to internal/Owner monitoring.
- **Backup & Restore (`NFR-08` target: RPO 24h / RTO 4h):** Automated daily encrypted `pg_dump` + private media snapshot to off-host storage; quarterly (and pre-G4) restore drill into staging followed by webhook/provider reconciliation (`FR-19`, `FR-15`) to confirm zero duplicate payments or shipments.
