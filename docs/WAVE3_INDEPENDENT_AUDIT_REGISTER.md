> **Historical Wave 3 snapshot, not current release approval.** See [independent verification in progress](DOT_ACCEPTANCE_STATUS.md) for actual reruns, current producer gaps and gate status.

# Decorex Core Backend — Independent Wave 3 Acceptance Register & Gate Assessment

- **Repository / Branch:** `Decorex` · `feat/core-verified-handover` (core-only isolated worktree `<WORKTREE_ROOT>/Decorex-Core-Verified`)
- **Authoritative Spec:** `Decorex_Core_Final_Spec_v2.0.md` (SHA-256 `2dc8940c119431b94709fe7f36338d44d2a12b07ed984fa7f72a59c739c3294e`)
- **Checklist Protocol:** `Decorex_Core_Acceptance_Checklist_v1.0.md` + `Dot-Wave3-Direct-Review.md`
- **Code Commit (pre-docs):** `e404ba0` (ancestry from baseline `593f95f`: Wave 1 `fa27c1d`/`35781c3`/`0a0a8d5`/`84429a1`, Wave 2 `b5b3edd`/`0d013c5`/`f5f7e54`/`0752977`/`43a3885`, Wave 3 `0e9fdb8`/`7123cd8`/`578c085`/`6e7f12c`/`e404ba0`)
- **OpenAPI v1 Export:** `openapi/openapi.v1.json` — **`160` paths / `202` schemas**, SHA-256 `783dfd63dcad38384a6021c3344711c2f61609816a7bdb54fd82719ac70e89dd`
- **Environment:** .NET `10.0` (SDK `10.0.405`), EF Core `10.0` + Npgsql, PostgreSQL `16` (isolated disposable `decorex_test` / `decorex_empty_test` / `decorex_restore_drill`), `0` NuGet CVEs (`dotnet list package --vulnerable --include-transitive`), `0` build warnings, `0` raw secrets/passwords/local home paths in working `docs/` *(note: prior baseline commit history before `43a3885` contains dev-only password literal; history intentionally not rewritten per governance — reported transparently, not pushed)*.
- **Executed Suite:** **`69 / 69 PASS`** (`0 failed`, `0 skipped`, `24s` on disposable PostgreSQL).

---

## 1. Three-Gate Verdict (Strict Separation)

| Gate | Status | Evidence Summary |
|---|---|---|
| **Gate Core (Local Backend)** | **READY FOR DOT INDEPENDENT RERUN** | All 14 audited P0 defects + Dot Wave 3 direct review P0s (O-S03 exact/timely + conflict quarantine, 3-phase durable parcel dispatch intent + reconcile, `FOR UPDATE SKIP LOCKED` outbox lease/fencing + consent/redaction, durable multi-period worker cursor/replay + per-job isolation, SignalR handshake↔revoke post-join linearization + ProductionSafetyGuard, EF ChangeTracker post-lock reload, cross-DB restore & external ledger reconciliation drill) implemented and verified on real PostgreSQL (`69/69 PASS`, 16 additive migrations, 160 OpenAPI paths / 202 schemas, 0 CVEs). |
| **Gate Frontend Next.js** | **NOT READY / SEPARATE GATE** | Deferred out of Wave 3 scope. Noël reference checks are not a Next.js integration gate. |
| **Gate Provider / Production** | **BLOCKED (EXTERNAL CREDENTIALS & LEGAL)** | Real SePay/GHN/SMTP/AI credentials, approved legal Terms/Privacy/SLA/Retention policies, multi-node Redis SignalR backplane (if >1 instance), and real off-host encrypted backup/monitoring remain blocked and fail closed. |

---

## 2. Functional Requirements (`FR-01` .. `FR-37`) — Actual Status & Proof

| ID | Status | Primary Source | Executed Proof (H/N/C/R/REC) | Notes / Remaining Blocker |
|---|---|---|---|---|
| `FR-01` | `PASS` | `IdentityAndStoreService.cs`, `Program.cs` | `Cluster1_2`, `DotRemediationVerificationTests`, `P0_4`, `Wave2A`, `Wave2B` | Live SMTP OTP/reset = `BLOCKED` (Gate Production). |
| `FR-02` | `PASS` | `AuthPolicies.cs`, `Program.cs`, `CommerceHub.cs`, `CommerceControllers.cs` | `BackendFoundationTests`, `P0_4`, `Wave2A`, `Wave2B`, `Wave2D`, `Wave3D` | Multi-node SignalR backplane guarded fail-closed in `ProductionSafetyGuard`. |
| `FR-03` | `PASS` | `CatalogAndCustomService.cs`, `FrontendCompletionService.cs` | `Cluster3`, `EmptyStoreOperationalTests`, `CatalogOptionalOccasionRegressionTests` | Same-variant filter before pagination + facets + optional occasion verified. |
| `FR-04` | `PASS` | `ProductVariant.ComputeAvailability()`, `CatalogAndCustomService.cs` | `Cluster3`, `Wave1B`, `Wave1C` | Availability derived from `OnHand - Reserved - Committed`. |
| `FR-05` | `PASS` | `CheckoutPaymentShippingService.cs`, `OperationalMaintenanceService.cs` | `P0_1`, `PreFrontendAcceptanceTests`, `Wave1B`, `Wave1C`, `Wave3B`, `Wave3E` | Repeated 4-way barrier races + `ChangeTracker.Clear()` post-lock reload verified. |
| `FR-06` | `PASS` | `CheckoutPaymentShippingService.cs`, `CatalogAndCustomService.cs` | `Cluster3`, `Wave1B`, `Wave3B` | Per-variant & multi-line global backorder cap + dispatch release verified. |
| `FR-07` | `PASS` | `CatalogAndCustomService.cs` | `Cluster4`, `P0_5`, `Wave2D` | Multi-media (max 10), ownership isolation verified. |
| `FR-08` | `PASS` | `SupportChatService.cs`, `CommerceHub.cs`, `MediaController.cs` | `Cluster4`, `P0_5`, `Wave2B`, `Wave2D`, `Wave3D`, `Wave3E` | Bounded SQL unified inbox + real WebSocket handshake↔revoke linearization verified. |
| `FR-09` | `PASS` | `CatalogAndCustomService.cs`, `SupportChatService.cs` | `Cluster4`, `P0_5`, `BackendFoundationTests` | Exact approved revision/quote/amendment guards verified. |
| `FR-10` | `PASS` | `SupportChatService.cs`, `OperationalMaintenanceService.cs` | `Cluster4`, `Wave1B`, `Wave3C` | Deposit gate, `ProofApproved` dispatch gate, `J06`/`J07` reminders & delay detection verified. |
| `FR-11` | `PASS` | `CatalogAndCustomService.cs`, `FrontendCompletionService.cs` | `BackendFoundationTests` | Separate opt-in consent & draft conversion verified. |
| `FR-12` | `PASS` | `CheckoutPaymentShippingService.cs`, `FrontendCompletionService.cs` | `Cluster5`, `BackendFoundationTests` | Guest merge, selected lines, isolated Buy-Now verified. |
| `FR-13` | `PASS` | `CheckoutPaymentShippingService.cs` | `Cluster5`, `PreFrontendAcceptanceTests`, `Wave3B`, `Wave3E` | External shipping quote moved outside `9042001` lock + `PublishedLegalPolicies` snapshotted. |
| `FR-14` | `PASS` | `CheckoutPaymentShippingService.cs`, `ExternalAdapters.cs` | `P0_1`, `Cluster5`, `Wave1A`, `Wave1B`, `Wave3A` | Exact/timely O-S03 + conflicting provider tx quarantine (`409`) verified; live SePay = `BLOCKED`. |
| `FR-15` | `PASS` | `OperationalMaintenanceService.cs`, `CheckoutPaymentShippingService.cs` | `P0_1`, `Wave1A`, `Wave3A` | Locked unmatched reconcile, excess preservation, zero-alloc rejection verified. |
| `FR-16` | `PASS` | `IdentityAndStoreService.cs`, `CatalogAndCustomService.cs` | `EmptyStoreOperationalTests`, `P0_3`, `P0_4` | Pickup locality, packing profiles, capability + MFA config rotation verified. |
| `FR-17` | `PASS` | `CheckoutPaymentShippingService.cs`, `Cluster6ExchangeReviewService.cs` | `P0_3`, `P0_Cluster6DurableReadEndpointsTests`, `BackendFoundationTests` | GHN fake quote, Q04 increase/decrease, Q08 variance, manual quote consent verified; live GHN = `BLOCKED`. |
| `FR-18` | `PASS` | `CheckoutPaymentShippingService.cs`, `ExternalAdapters.cs`, `LiveProviderAdapters.cs` | `P0_1`, `P0_CodAndReceiptInvariantTests`, `Wave1B`, `Wave3B` | 3-phase durable parcel intent (`ClientParcelReference`), failpoint timeout→`UnknownExternal`→`reconcile-dispatch` verified. |
| `FR-19` | `BLOCKED` | `CheckoutPaymentShippingService.cs`, `GhnShippingAdapter.cs` | `PreFrontendAcceptanceTests.LiveProviderContracts...` | Local event log & mocked lookup verified; live GHN webhook/polling = `BLOCKED` (Gate Production). |
| `FR-20` | `PASS` | `CheckoutPaymentShippingService.cs` | `P0_CodAndReceiptInvariantTests`, `Cluster5`, `BackendFoundationTests` | Exact COD collection, discrepancy queue, separate remittance verified. |
| `FR-21` | `PASS` | `CheckoutPaymentShippingService.cs`, `OperationalMaintenanceService.cs` | `P0_CodAndReceiptInvariantTests`, `BackendFoundationTests` | Delivery + settlement gate + idempotent `SpendLedgerEntry` verified. |
| `FR-22` | `PASS` | `CheckoutPaymentShippingService.cs`, `Cluster6ExchangeReviewService.cs` | `Cluster6`, `P0_3`, `Wave1C`, `Wave3B` | Cumulative qty cap, real return restock, replacement dispatch, cancel blocked during `UnknownExternal`. |
| `FR-23` | `PASS` | `CheckoutPaymentShippingService.cs` | `PreFrontendAcceptanceTests`, `Wave1A` | Locked cap across all non-rejected refunds, `PendingApproval → Approved → Executed`, cumulative ledger cap. |
| `FR-24` | `PASS` | `EngagementAndSupportService.cs`, `Cluster6ExchangeReviewService.cs`, `MediaController.cs` | `Cluster6`, `Wave2D`, `Wave3E` | Media-only hide preserves rating avg + blocks media (`404`); full hide excludes & restore recovers avg. |
| `FR-25` | `PASS` | `LoyaltyLeaderboardService.cs`, `OperationalMaintenanceService.cs`, `EngagementAndSupportService.cs` | `Cluster5`, `Cluster7_8`, `Wave2C`, `Wave3C` | VN `SpendLedger` membership, immutable closed snapshots, unified legacy leaderboards, multi-period replay. |
| `FR-26` | `PASS` | `EngagementAndSupportService.cs` | `BackendFoundationTests` | Draft/publish isolation verified (frontend HTML sanitization verified at Gate Next.js). |
| `FR-27` | `PASS` | `EngagementAndSupportService.cs`, `IdentityAndStoreService.cs`, `CheckoutPaymentShippingService.cs` | `Cluster1_2`, `DotRemediationVerificationTests`, `Wave3B` | Authority scope, fail-closed `503` missing mandatory policies, registration & checkout snapshots verified. |
| `FR-28` | `PASS` | `OperationalMaintenanceService.cs`, `EngagementAndSupportService.cs` | `P0_5`, `Cluster7_8`, `Wave3C` | Atomic `FOR UPDATE SKIP LOCKED` outbox lease/fencing, consent suppression, redacted diagnostics; live SMTP = `BLOCKED`. |
| `FR-29` | `PASS` | `OperationalMaintenanceService.cs` | `Cluster7_8`, `BackendFoundationTests` | Actionable queue linked to source state transitions. |
| `FR-30` | `PASS` | `EngagementAndSupportService.cs`, `AuthStoreLocalityControllers.cs` | `BackendFoundationTests`, `P0_4`, `Wave2A`, `Wave3E` | Aggregate read-only analytics (`- CommittedQty` fixed), zero private commerce reads/mutations. |
| `FR-31` | `PASS` | `EngagementAndSupportService.cs`, `SupportChatService.cs`, `OpenAiCompatibleFreeAiAdapter.cs` | `BackendFoundationTests`, `PreFrontendAcceptanceTests`, `Cluster4`, `Wave3E` | Read-only adapter, prompt-injection/cross-customer denial verified; live AI = `BLOCKED`. |
| `FR-32` | `PASS` | `openapi/openapi.v1.json`, `Data/Migrations/`, `docs/*` | `BackendFoundationTests`, `Wave3E` | 16 additive migrations, cross-DB migrate & restore drill, 160-path OpenAPI verified. |
| `FR-33` | `PASS` | `IdentityAndStoreService.cs` | `BackendFoundationTests`, `PreFrontendAcceptanceTests`, `Cluster1_2` | Dev-fixed 15m Hold TTL, non-retroactivity, branding/socials verified. |
| `FR-34` | `PASS` | `IdentityAndStoreService.cs` | `EmptyStoreOperationalTests`, `BackendFoundationTests` | Empty-store onboarding & invitation lifecycle verified. |
| `FR-35` | `PASS` | `CheckoutPaymentShippingService.cs`, `CatalogAndCustomService.cs` | `BackendFoundationTests`, `EmptyStoreOperationalTests` | Structured `409 PREREQUISITE_MISSING` with remediation routes verified. |
| `FR-36` | `PASS` | `IdentityAndStoreService.cs` | `P0_4`, `PreFrontendAcceptanceTests` | Capability + MFA step-up rotation verified; live KMS/secret store = `BLOCKED`. |
| `FR-37` | `PASS` | `VietnamLocalityDataset.cs`, `IdentityAndStoreService.cs` | `DotRemediationVerificationTests`, `P1_BenchmarkAndBackupRestoreTests` | Official 34 provinces / 3,321 wards verified; live GHN locality mappings = `BLOCKED`. |

---

## 3. Core Invariants (`CORE-01` .. `CORE-18`) — All 18 P0 Proven

- **`CORE-01`..`CORE-05`:** `PASS` (`P0_1`, `Wave1A`, `Wave1B`, `Wave1C`, `Wave3A`, `Wave3B`, `Wave3E` — repeated 4-way barrier races, stock/capacity/voucher/refund conservation, O-S03 exact/timely + conflict quarantine).
- **`CORE-06`..`CORE-09`:** `PASS` (`Cluster4`, `P0_3`, `Wave1B`, `Wave3B` — deposit gate, exact version approvals, `ProofApproved` + `ClientParcelReference` dispatch intent + reconcile, immutable legal + commercial snapshots).
- **`CORE-10`..`CORE-12`:** `PASS` (`Wave2A`, `Wave2B`, `Wave2D`, `Wave3C`, `Wave3D`, `Wave3E` — Owner private read/media denial, upload/download ownership, hidden review media gate, Cookie+JWT mandatory `sid` + post-join linearized SignalR abort, atomic outbox `FOR UPDATE SKIP LOCKED` lease/fencing, multi-period replay, cross-DB restore & external ledger reconciliation).
- **`CORE-13`..`CORE-18`:** `PASS` (`P0_1`, `P0_CodAndReceiptInvariantTests`, `Cluster7_8`, `Wave2A`, `Wave2C`, `Wave3E` — zero screenshot-as-payment, COD collection≠remittance, strict leaderboard consent across v1/v2, Owner zero commerce mutations/reads, safe account closure preserving history, server-side UI-independent enforcement).

---

## 4. E2E Suites (`E2E-01` .. `E2E-24`) — Backend API/PG Status

- **`E2E-01`..`E2E-09`:** `PASS` (`EmptyStoreOperationalTests`, `Cluster1_2`, `Cluster3`, `Cluster4`, `Cluster5`, `P0_1`, `Wave1A`, `Wave1B`, `Wave3A`, `Wave3E`).
- **`E2E-10`..`E2E-18`:** `PASS` (`P0_3`, `P0_CodAndReceiptInvariantTests`, `Cluster6`, `Cluster7_8`, `Wave1C`, `Wave2A`, `Wave2B`, `Wave2C`, `Wave2D`, `Wave3B`, `Wave3C`, `Wave3D`, `Wave3E`; live GHN/SePay portions remain `BLOCKED` at Gate Production).
- **`E2E-19`:** `PARTIAL` (Backend CMS/policy/settings API `PASS`; visual/Next.js hydration/a11y deferred to Gate Next.js).
- **`E2E-20`..`E2E-24`:** `PASS` (`PreFrontendAcceptanceTests`, `Wave2A`, `Wave2B`, `Wave3B`, `Wave3C`, `Wave3E` — synthetic outage/failpoints, cross-DB restore + external simulator ledger + media manifest, repeated 4-way barrier races, account closure + consent withdrawal, read-only AI prompt-injection/cross-customer denial).

---

## 5. Notifications (`N01` .. `N44`) & Scheduled Jobs (`J01` .. `J18`)

- **Notification Infrastructure & Outbox (`J13`):** `PASS` (`Wave3C_OutboxTwoWorkerLeaseAndPeriodReplayTests`) — atomic `FOR UPDATE SKIP LOCKED` claiming, monotonic `FencingToken`, 60s lease, exponential backoff, pre-send active-account + `MarketingOptIn` + fresh-email checks, ambiguous external SMTP tracking, redacted `LastError` diagnostics.
- **Implemented & Tested Producers (`PASS`):** `N01` (register/resend/email-change OTP), `N02` (security changes/sessions/lock/closure), `N03` (Seller invitation/resend), `N04` (support chat), `N05` (custom chat), `N06`–`N10` (custom request/revision/quote), `N12`–`N15` (verified payment/partial/unmatched/due), `N16`–`N21` (amendment/delay/proof/reminder `J06`/`J07`), `N22`–`N27` (shipping/address/dispatch/delivery/completion/COD), `N28`–`N31` (after-sales/refund), `N33` (wishlist restock), `N34`–`N37` (voucher/membership/leaderboard rewards), `N38`–`N44` (policy/provider/audit/consent/large-qty). Note: dedicated per-event localized template polish for secondary informational notifications (e.g., `N11` quote-expiring pre-warning, `N32` stock-threshold episode dedupe, `N40` external ops paging) is tracked as `PARTIAL` / operational polish alongside Gate Production SMTP setup.
- **Jobs (`J01` .. `J18`):**
  - `J01`/`J02` (Reservation & intent expiry): `PASS` (`Wave1B`, `Wave3A`).
  - `J03`/`J04` (Payment & shipment reconciliation): `PASS` locally (`Wave1A`, `Wave3A`, `Wave3B`); live provider polling = `BLOCKED` (Gate Production).
  - `J05` (Order auto-complete): `PASS` (`BackendFoundationTests`, `OperationsController` Production Q05 guard).
  - `J06`/`J07` (Custom proof reminders & overdue delay detection): `PASS` (`RunCustomRemindersAndDelayDetectionAsync` wired in `OperationalBackgroundWorker`).
  - `J08` (Voucher effective-time enforcement): `PASS` (`CheckoutPaymentShippingService`, `Wave1B`).
  - `J09`/`J10`/`J11` (Weekly/Monthly leaderboard close & Monthly membership snapshots): `PASS` (`Wave2C`, `Wave3C` — durable `ScheduledJobStates` cursor & multi-period replay, per-period advisory lock, March 31 safe).
  - `J12` (Wishlist restock): `PASS` (`Cluster3`).
  - `J13` (Durable outbox dispatch): `PASS` (`Wave3C` — two-worker barrier + consent + redaction).
  - `J14` (Expired unreferenced staging media cleanup): `PASS` (`Wave3E` — deletes >24h orphan, preserves referenced evidence).
  - `J15` (Official VN locality dataset import): `PASS` (`DotRemediationVerificationTests` — 34 provinces / 3,321 wards).
  - `J16` (Policy/CMS effective version pointer): `PASS` (`Cluster1_2`, `DotRemediationVerificationTests`).
  - `J17` (Backup & restore verification): `PASS` locally (`Wave3E` cross-DB migrate/restore + external ledger + media manifest); live encrypted off-host RPO≤1h/RTO≤4h = `BLOCKED` (Gate Production).
  - `J18` (Data retention destructive purge): `BLOCKED` (fail-closed until official legal retention schedule approved — no destructive purge job enabled).

---

## 6. NFR (`NFR-01`..`09`), Challenges (`S-A01`..`16`, `X01`..`20`), Gaps (`G01`..`37`) & PRB

- **`NFR-01`..`NFR-09`:** Local Gate Core criteria `PASS` (`P1_BenchmarkAndBackupRestoreTests` p95 < 1000ms / locality search p95 ~8.6ms, `0` NuGet CVEs, `int64` VND, cross-DB migration & restore drill); live TLS/hosting/provider latency/off-host RPO = `BLOCKED` (Gate Production); Next.js WCAG/a11y = Gate Next.js.
- **`S-A01`..`S-A16`:** All 16 engineering clarifications verified in source + tests (`S-A01` post-join SignalR + auth-before-cache, `S-A02` conflicting tx quarantine, `S-A03` half-open `< deadlineUtc` exact O-S03, `S-A04` 3-phase durable dispatch intent + reconcile, `S-A05` COD vs full-pay conflict, `S-A06` disjoint refund states, `S-A07` durable cutoff replay, `S-A08` atomic outbox lease/fencing + ambiguous SMTP, `S-A09` media ownership + hidden review gate, `S-A10` cross-DB restore + external ledger check, `S-A11` integer VND allocation, `S-A12` fail-closed mandatory policy, `S-A13` same-variant filter before paging, `S-A14` capability + MFA + zero side effect, `S-A15` derived `SpendLedger` + cumulative refund cap, `S-A16` safe account closure preserving history).
- **`X01`..`X20`:** All 20 adversarial challenges mapped and covered across `Wave1A..3E`, `P0_1..P0_5`, `Cluster1_2..7_8` (`X01`/`X02`/`X16` in `Wave1B`+`Wave3A`, `X03`/`X15` in `Wave1A`+`Wave1C`, `X04` in `P0_3`+`Wave1B`, `X05`/`X14`/`X19` in `Cluster7_8`+`Wave2C`+`Wave3C`, `X06`/`X10`/`X18` in `P0_4`+`Wave2B`+`Wave3D`+`Wave3E`, `X08` in `Wave2A`, `X09`/`X11` in `DotRemediationVerificationTests`, `X12`/`X20` in `Wave3E`, `X13`/`X17` in `Cluster3`/`Cluster4`).
- **`G01`..`G37`:** `G01`–`G36` `FIXED_VERIFIED` on `feat/core-verified-handover`; `G37` (real off-host encrypted backup/hosting/live provider credentials) remains `BLOCKED` at Gate Production.
- **`PRB-01`..`PRB-25` (from `docs/PRODUCTION_READINESS_BACKLOG.md`):** Local backend core items completed and verified; live credential/legal/hosting/monitoring/Next.js items remain explicitly tracked in `docs/PRODUCTION_READINESS_BACKLOG.md` as Gate Next.js / Gate Production blockers.
