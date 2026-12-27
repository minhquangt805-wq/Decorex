# AGENTS.md — Handmade Commerce (planning handoff)

## Current task and status

This is a draft specification bundle, not a codebase. First task: complete and review the engineering specification (G0–G1 in docs/09-readiness-audit.md). Do not begin full application implementation until the plan and affected rules are specified. A separate explicit request may authorize a bounded foundation task. No real payments, shipments, external account changes or deployment are authorized by these files.

## Read before acting

Read README.md and all existing docs/01, 02, 03, 08 and 09 in full. Treat 01's confirmed decisions as authoritative; latest explicit user correction wins. Engineering proposals and unresolved items are not confirmed decisions. Do not rely on filenames alone or claim missing docs already exist. Maintain traceability from decisions to requirements, workflows, APIs, UI and tests. Ask only for genuinely blocking business choices; do not ask for seller's future brand, account credentials or configurable prices during design.

## Deliverables for the first task

Author docs/04-data-and-api.md, docs/05-architecture-security.md, docs/06-validation.md, docs/07-implementation-plan.md and a concrete UI/UX screen/route specification (separate file or referenced section). Resolve or explicitly fence A01–A14 in 09. Update README and decision log with actual status; report inconsistencies and remaining blockers, not invented completion. Use diagrams/schema and concrete money/state examples where useful. Distinguish developer decisions from approved commercial rules and seller-configurable inputs.

## Non-negotiable boundaries

- Single-vendor Vietnam-first store; no marketplace, production/staff management, raw materials, physical packing/label printing or driver dispatch systems.
- Preserve Owner/Seller separation, customer resource authorization, private design approval and consent; all state-changing guards enforced server-side. No secret or private media leakage.
- Configurable business content/settings via self-service UI; first-login setup, dependent-action prerequisites, safe remediation and return to previous context. Structured Vietnam address selector; no arbitrary province/ward text.
- Use integer VND, immutable accepted terms and allocations, idempotent events and atomic reservations. No payment or delivery success based on unverified evidence; COD collection distinct from remittance. No change of confirmed customer shipping fee solely due to ordinary carrier-cost variance. Q04 custom fee adjustment requires approval if increased.
- GHN primary, manual alternative bounded by evidence; payment provider capability and commercial plan not confirmed. Test adapters must be labeled and blocked in production. No paid AI API or automatic paid upgrade. Optional features fail independently.
- Do not invent refund/deposit/discount entitlements, provider capability, actual fee or legal compliance. Preserve O01–O10 and Q08's lower-cost treatment as stated. No external credentials in source, test fixtures, documents or logs.

## Implementation (only after authorization and design gate)

Inspect the actual repository before choosing commands or paths. Work in bounded tasks from 07; keep migrations, API contracts, tests and docs consistent. Use safe test data and sandbox adapters. Run relevant unit/integration/E2E and authorization tests; report exact commands and observed results, failures and remaining limitations. Never present a stub, mock, unverified integration or UI-only control as complete. Do not overwrite unrelated user work, expand scope, deploy or use real credentials without explicit authorization. Update the decision log when requirements change.
