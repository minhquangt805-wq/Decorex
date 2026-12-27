# Handmade Commerce — Engineering Specification v1.0 (Gate G1 Draft)

**Baseline:** 2026-12-27 · **Status:** Gate G1 Engineering Specification authored — awaiting user Gate G1 review before `WP-01` foundation coding; not implemented or production-approved.

Working repository name only; the commercial brand has not been selected. This package records the latest decisions from the project discussion, including the latest Q08 clarification that the Seller bears ordinary shipping-cost variance. The agreed customer shipping charge remains fixed after checkout; treatment of a lower actual carrier cost is a Seller-side accounting default, not an explicitly approved refund entitlement. No application source code has been generated yet, and no external provider integration (GHN, SePay, Email, Free AI) has been tested or verified.

## Reading order

1. `docs/01-business-baseline.md` — confirmed scope, decision log, open decisions (`O01–O10`).
2. `docs/02-requirements.md` — functional requirements (`FR-01–FR-37`), screens, NFRs (`NFR-01–NFR-09`).
3. `docs/03-workflows.md` — state transitions, financial and operational invariants.
4. `docs/04-data-and-api.md` — ERD, PostgreSQL 16 relational schema, constraints, error contracts, and API inventory.
5. `docs/05-architecture-security.md` — architecture, 8 ADRs, authentication/authorization matrix, private media, secrets, webhooks, and AI boundaries.
6. `docs/06-validation.md` — traceability matrix, worked integer-VND examples, `A01–A14` acceptance tests, provider spikes, and release gates.
7. `docs/07-implementation-plan.md` — dependency-ordered roadmap (`WP-01`–`WP-16`), migrations, rollback plan, and `WP-01` handoff.
8. `docs/08-operational-lifecycle.md` — self-service settings, onboarding, action gates and operational lifecycle.
9. `docs/09-readiness-audit.md` — cross-module audit (`A01–A14`), contradiction log, and Gate G0–G4 status.
10. `docs/10-ui-ux-specification.md` — route/screen inventory, WCAG 2.2 AA accessibility, VI/EN localization, two-tier Vietnam address combobox, Shopee review parity, and UI states.
11. `AGENTS.md` — planning-agent instructions and implementation guardrails.

## Decision precedence

Confirmed user decisions in `01` override engineering proposals and old drafts. Explicit latest user correction overrides an older answer. An open decision (`O01–O10`) must remain open. The technical designs in `04–07` and `10` are proposed defaults `[E]` within the delegated engineering scope; validate against real account capabilities and update the decision log before changing business behavior.

## Package completeness

This repository now contains the preserved v0.1 baseline (`01–03`, `08`, `AGENTS.md`) plus the complete Gate G1 Engineering Specification (`04–07`, `10`) and updated audit (`09`, `README.md`). Original baseline documents `01–03`, `08`, and `AGENTS.md` are preserved unchanged. Application coding (`WP-01` onwards) has **not** started and remains gated on Gate G1 user approval.

## Start

Review Gate G1 in `docs/09-readiness-audit.md` and `docs/04–07`, `10`. Once Gate G1 is approved, execute **only** Work Package `WP-01` in `docs/07-implementation-plan.md`. Do not instruct agents to implement the entire store in one pass. No external credentials are needed for initial foundation; use clearly labeled test adapters. No real customer payments, orders or shipments until the relevant release gates pass.
