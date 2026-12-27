# Development & Git Governance

GitHub (`https://github.com/minhquangt805-wq/Decorex`) is the **single source of truth** for this project. Do not rely on chat history as the sole record of any business, architectural, or operational decision.

## 1. Branching Strategy

| Branch pattern | Purpose | Rules |
|---|---|---|
| `main` | Stable, reviewed baseline | Protected branch (enable in GitHub Settings). No direct uncontrolled pushes; merge via reviewed PR only. |
| `docs/engineering-spec` | Engineering specification updates (`docs/*`, `AGENTS.md`, `README.md`) | Used for Gate G0–G1 specification work and spec revisions. |
| `feature/<wp-or-topic>` | New bounded work packages (e.g., `feature/wp-01-foundation`) | Branch from `main`; keep scoped to one Work Package from `docs/07-implementation-plan.md`. |
| `fix/<issue>` | Bug fixes | Include a regression test proving the fix. |
| `refactor/<scope>` | Non-behavioral code cleanup | Must preserve existing tests and contracts. |
| `test/<scope>` | Test coverage, contract tests, spikes | Never commit real credentials or production data. |

## 2. Commit & History Rules

- Make small, meaningful commits (e.g., `docs: ...`, `feat(wp-01): ...`, `fix(payments): ...`, `test(inventory): ...`).
- **Never** force-push (`git push --force`) or rewrite shared history on `main` or shared branches without explicit user authorization.
- Review changes and run automated verification before merging into `main`.

## 3. Parallel Agent Coordination

- Run parallel agents in **isolated branches or Git worktrees** (`git worktree add ...`).
- Assign **explicit file and module ownership** per work package so two agents never edit the same domain aggregate, migration sequence, or shared UI layout simultaneously.
- Every agent must read `AGENTS.md` and the relevant `docs/*.md` files before modifying any file.

## 4. Sensitive Information Protection

Never commit:
- API tokens or webhook secrets (GHN, SePay, SMTP, AI).
- Real `.env` files or `appsettings.Production.json` / `appsettings.*.local.json`.
- Database passwords, connection strings with credentials, or DataProtection keys.
- Real customer data, transaction records, or production backups.
- Build artifacts (`bin/`, `obj/`, `node_modules/`).

Use `.env.example` (placeholders only) or `dotnet user-secrets` for local development.

## 5. Single-Source-of-Truth Registry

| Artifact | Location |
|---|---|
| Business Decision Log & Open Decisions (`B01–B18`, `Q01–Q11`, `O01–O10`) | `docs/01-business-baseline.md` |
| Functional & Non-Functional Requirements (`FR-01–FR-37`, `NFR-01–NFR-09`) | `docs/02-requirements.md` |
| Workflows & Financial/Operational Invariants | `docs/03-workflows.md` |
| Data Model, ERD, Constraints & API Contracts | `docs/04-data-and-api.md` |
| Architecture Decision Records (`ADR-01`–`ADR-08`) & Security Matrix | `docs/05-architecture-security.md` |
| Requirements Traceability, Worked Examples & Test Plan | `docs/06-validation.md` |
| Implementation Roadmap & Work Packages (`WP-01`–`WP-16`) | `docs/07-implementation-plan.md` |
| Operational Lifecycle, Onboarding & Deployment Handover | `docs/08-operational-lifecycle.md` |
| Cross-Module Readiness Audit (`A01–A14`) & Gate Status (`G0–G4`) | `docs/09-readiness-audit.md` |
| UI/UX, Accessibility & Responsive Specification | `docs/10-ui-ux-specification.md` |
| Living Progress, Test Results & Known Issues Tracker | `docs/IMPLEMENTATION_PROGRESS.md` |
