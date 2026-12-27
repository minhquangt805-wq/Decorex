# 09 · Readiness audit and implementation gates

Review date: 2026-12-27. Basis: current project conversation and the five existing files (README, 01, 02, 03, 08). This audit is not a claim that any code, provider integration, legal review or production test has been completed. C = confirmed in baseline, E = engineering recommendation, O = unresolved/requires validation. Do not convert E/O to C.

## 1. Coverage and precedence

The baseline records B01–B18 and Q01–Q11; requirements record FR-01–FR-37 and NFR-01–NFR-09. Preserve the latest user decisions: single vendor; Vietnam-only delivery; language selector; occasion-first catalog; stocked, backorder and custom items; private account-scoped design and finished-product approvals; separate commercialization consent; mixed orders and split/combined delivery; Seller-owned commercial controls with Owner observation/account administration; seller-configurable COD; monthly tiers, weekly/monthly ranking and Seller vouchers; free-only AI; Shopee review functional benchmark; GHN-first with manual alternate carrier; Seller bears ordinary shipping variance; first-login onboarding and editable store configuration; prerequisite gates and structured Vietnamese address input. Do not import DecoreX marketplace scope, production/staff/raw material management, label printing or physical delivery operations. Gift ordering and cost/profit accounting remain deferred. The Q08 lower-actual-cost accounting treatment is an engineering default, not a separate explicitly approved refund entitlement.

## 2. Cross-module findings (resolve in 04–07 before affected implementation)

| ID | Finding | Required design / acceptance evidence |
|---|---|---|
| A01 | Mixed cart contains a custom item whose shipping fee is only an estimate; full online payment may conflict with Q04. | Explicit fixed versus pending obligations, quote/adjustment version and customer approval. Do not call an estimated amount a final liability or charge again without consent. Define checkout payment options and allocation per item and shipment; test both combined and split delivery. |
| A02 | Fixed catalog deposits, made-to-order deposits, COD and online balance timing need a precise executable contract (O10). | Seller settings with documented units/basis, allowed modes, amount caps, due events, eligibility and policy snapshots. No arbitrary defaults. Define expiry, partial payment, late receipt and balance reminder; test mixed quantities and modes. |
| A03 | Estimating a multi-item parcel is not a carrier rate formula. | Define packing profile/quantity rules, shared versus separate parcel conditions, weight/dimension limits, unknown-profile fallback, quote expiry. GHN quote supplies rate. Compare actual packed samples and final charge; Q08 seller-side variance, Q04 custom exception. No fake zero fee. |
| A04 | Manual carrier fee and COD evidence still open (O04). | Specify seller quote/acceptance before commitment and manual evidence of delivery AND collection; no automatic claim of payment or delivery from tracking code alone. Default GHN flow can proceed independently; do not enable undefined alternative checkout. |
| A05 | Multiple kinds of cancellation/return/refund overlap payment, shipments, stock, vouchers and tier calculations. | Case scope and actor, refundable balance, proportional allocation, restocking only after inspection, duplicate-refund guard, late refund/loyalty rule, notifications; Seller policy and applicable legal rights (O02/O05/O09). |
| A06 | Capacity limit must have a well-defined unit and release lifecycle. | Define per-variant and optional global cap basis, hold/commit/release points, custom capacity policy, replenishment allocation, concurrent checkout, delay acceptance. No cancellation of prior commitments just because cap changes. |
| A07 | Owner and Seller may edit policy content; Owner cannot change commercial settings. Multiple Seller accounts belong to one business. | Field/command-level permission matrix (including secrets, account recovery and readiness), audit; prevent policy prose from overriding executable seller rules; block conflicting publication and route to authorized resolution. Negative API tests. |
| A08 | Onboarding must be usable from an empty database and recoverable after changes. | Screen/action/readiness matrix for first Seller, subsequent Seller, Customer, Owner; skip/resume, secure redirect back to pending action, actual connection verification; optional features disabled independently; customer-facing degraded states. Test full fresh-install scenario. |
| A09 | Locality catalogue and GHN mapping can evolve. | Versioned internal locality IDs and provider mapping, selection-only dependent comboboxes, cache, migration/remediation for obsolete entries, address snapshots and provider validation. Verify live contract before release; never guess address or demand obsolete district. |
| A10 | Payment and shipping integrations are only documented; no real credentials or verified capabilities. | Adapter contracts and contract tests, authorized staging tests, verified webhook security, deduplication, recovery/reconciliation, refund capability and COD settlement evidence. Provider fee/plan remains O01/O03. No mock success in production. |
| A11 | Review benchmark and public/private visibility are not an exhaustive spec. | Produce current feature parity matrix against Shopee (official sources where possible); verified review eligibility, per item quantity/order handling, editing/reporting, seller response, media moderation, anonymous public display, private custom images. Do not copy brand/assets or assert exact parity without evidence. |
| A12 | General settings, notifications and content editing need concrete UI/data contracts. | Route inventory, editable fields, validation, draft/publish, preview, error/empty/loading states, accessible mobile UX, deep links, retry and per-recipient authorization; no arbitrary script or secret exposure. |
| A13 | Membership/voucher policy can create financial effects across month boundaries. | Define configured thresholds, net qualifying spend, refund correction timing, voucher stacking/rounding/expiry, grant and redemption uniqueness, leaderboard privacy; pending O05, keep optional until validated. |
| A14 | Release and handover responsibility needs actual operational proof. | Separate test/live, migration, initial admin recovery, health dashboard, backups/restore, legal disclosures, seller service accounts, recurring charges, domain/hosting/credential transfer. Document who owns/pays/operates; no unapproved paid AI. |

## 3. Required documents before commerce coding

- 04-data-and-api.md: aggregate/ERD with keys, ownership, versioned snapshots, monetary allocation/ledger, state transition commands, DTOs, error codes, transaction boundaries, constraints and API endpoints. Include data lifecycle/retention and provider IDs.
- 05-architecture-security.md: module boundaries and dependency direction, concrete tech/runtime version choices, ADRs, authentication/session strategy, full permissions matrix, private media, secrets, webhook verification, AI boundaries, deployment architecture.
- 06-validation.md: traceability FR/NFR -> acceptance test, cross-module scenarios A01–A14, sandbox/provider verification, security negative tests, performance benchmark, production gates. Include representative numeric examples for deposits, mixed shipments/COD, Q04/Q08 and partial refunds.
- 07-implementation-plan.md: dependency-ordered milestones with bounded work packages, acceptance conditions, commands, migrations, integration spikes, rollback and release plan. UI route/screen specification may be a separate file or a section referenced by 04–07, including responsive states and navigation.

## 4. Decision handling

No additional immediate user decision blocks Phase 0 or neutral foundation. Do not interpret that as a final closed business scope. Preserve O01–O10 in 01. Resolve delegated technical details in design; present only consequential commercial choices that cannot safely be delegated/configured, using concrete examples and a recommended option. Seller-specific values and service credentials belong to onboarding, not developer source. Do not collect actual tokens in documents. If a required commercial rule is still open, keep affected feature disabled or stop at the relevant release gate rather than silently invent policy. Record any new question and impact in the decision log.

## 5. Readiness gates

| Gate | Evidence required | Current status |
|---|---|---|
| G0 planning handoff | Read baseline, requirements, workflows, operational lifecycle and audit; identify contradictions | Ready as input |
| G1 engineering design | 04–07 authored, traceable to FRs, review findings covered and open decisions fenced | Not complete |
| G2 foundation | Repository, CI, DB migrations, identity/authorization and test adapters validated against bounded task | Not started |
| G3 end-to-end commerce | Automated and manual acceptance tests for ordinary/backorder/custom/mixed flows, payment/stock/shipping and exception paths | Not started |
| G4 live readiness | Real seller setup, authorized provider tests, legal/policy approval, backup/restore and operational handover | Not verified |

The first agent should perform G0–G1 only (or separately authorized bounded foundation work), not generate an entire application and label it complete. Subsequent agents execute one work package at a time; preserve decisions, run tests and report actual evidence and blockers.
