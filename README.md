# Decorex — Noël local test handoff

**This branch contains the approved Noël interface and verified ASP.NET Core backend.** It is a local, synthetic software demonstration with checkout paused, not a production release.

**Start here: [Reproducible local setup, synthetic demo accounts and test instructions](handoff/README.md).** The repository is public; private merchant catalog data, actual photos, real credentials and runtime state are not included.

Core Release baseline: 129/129 tests. Backend: .NET 10 + PostgreSQL 16; current frontend: approved integrated HTML/CSS/JavaScript preview. No live email, money or shipping.

## Specification & Governance Reading Order

1. `docs/01-business-baseline.md` — confirmed scope (`B01–B18`, `Q01–Q11`), open decisions (`O01–O10`).
2. `docs/02-requirements.md` — functional (`FR-01–FR-37`) & non-functional (`NFR-01–NFR-09`) requirements.
3. `docs/03-workflows.md` — state transitions, financial & operational invariants.
4. `docs/04-data-and-api.md` — ERD, relational constraints, error contracts, and API inventory.
5. `docs/05-architecture-security.md` — Modular Monolith, 8 ADRs (`.NET 10` Web API + deferred Next.js), authz matrix.
6. `docs/06-validation.md` — traceability matrix, worked VND examples, acceptance scenarios, release gates.
7. `docs/07-implementation-plan.md` — phased roadmap and migration strategy.
8. `docs/08-operational-lifecycle.md` — onboarding, self-service settings, and operational handover.
9. `docs/09-readiness-audit.md` — cross-module audit (`A01–A14`) and Gates `G0–G4`.
10. `docs/10-ui-ux-specification.md` — deferred frontend behavioral & accessibility reference.
11. `docs/FRONTEND_INTEGRATION.md` — Next.js/React/TS integration guide, OpenAPI client generation, auth, CORS, SignalR.
12. `docs/IMPLEMENTATION_PROGRESS.md` — living progress, verified test results, and known limitations.
13. `AGENTS.md` & `CONTRIBUTING.md` — agent guardrails and Git governance.
