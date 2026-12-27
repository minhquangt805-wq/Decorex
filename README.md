# Handmade Commerce — Engineering Specification v0.1

**Baseline:** 2026-12-27 · **Status:** Draft engineering baseline, ready for Phase 1 foundation; not production-approved.

Working repository name only; the commercial brand has not been selected. This package records the latest decisions from the project discussion, including the latest Q08 clarification that the Seller bears ordinary shipping-cost variance. The agreed customer shipping charge remains fixed after checkout; treatment of a lower actual carrier cost is a Seller-side accounting default, not an explicitly approved refund entitlement. It is not a source-code repository or evidence of completed integration tests.

## Reading order

1. `docs/01-business-baseline.md` — confirmed scope, decision log, open decisions.
2. `docs/02-requirements.md` — functional requirements, screens, NFRs.
3. `docs/03-workflows.md` — state transitions, financial and operational invariants.
4. `docs/04-data-and-api.md` — conceptual relational model and API design contracts.
5. `docs/05-architecture-security.md` — architecture, authorization and provider constraints.
6. `docs/06-validation.md` — acceptance scenarios, integration spikes and release gates.
7. `docs/07-implementation-plan.md` — execution sequence, first task and handoff.
8. `docs/08-operational-lifecycle.md` — self-service settings, onboarding, action gates and operational lifecycle.
9. `docs/09-readiness-audit.md` — cross-module audit and gates.
10. `AGENTS.md` — planning-agent instructions and implementation guardrails.

## Decision precedence

Confirmed user decisions in 01 override engineering proposals and old drafts. Explicit latest user correction overrides an older answer. An open decision must remain open. The technical designs here are proposed defaults within the delegated engineering scope; validate against real account capabilities and update the decision log before changing business behavior.

## Package completeness

This reviewed copy contains README, documents 01–03, 08, 09 and AGENTS.md. Documents 04–07 and detailed UI/UX contracts remain to be authored. The original baseline documents are preserved unchanged. This is a planning handoff, not a complete implementation specification.

## Start

Place this reviewed bundle at the root of the intended repository. Give the first agent `AGENTS.md` and the G0–G1 task in `docs/09-readiness-audit.md`. Once the missing documents are authored and reviewed, use the Phase 1 task in `docs/07-implementation-plan.md`. Do not instruct agents to implement the entire store in one pass. No external credentials are needed for initial foundation; use test adapters, clearly labeled. No real customer payments, orders or shipments until the relevant release gates pass.
