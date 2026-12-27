# AGENTS.md — Handmade Wool/Crochet Commerce (`Decorex`)

## 1. Current Status & Collaboration Model

- **Architecture (`ADR-01`):** Independently runnable **ASP.NET Core Web API (.NET 10) + PostgreSQL 16 + EF Core 10 + ASP.NET Core Identity + SignalR** Modular Monolith (`Decorex.slnx` → `src/Decorex.Api`, `tests/Decorex.Tests`). **Do not introduce Blazor.**
- **Current Milestone & Final Backend Completion Objective:** Deliver a **feature-complete, UI-independent backend** (`v0.2.0-backend-complete`) implementing every confirmed functional requirement, business rule, API contract, authorization boundary, background job, notification, and exception flow — NOT a minimal skeleton.
- **Acceptance Litmus Test:** A subsequent Frontend AI agent must be able to clone this repository and build the entire **Next.js + React + TypeScript** website solely by building UI and connecting to existing APIs — without inventing core business logic, redesigning the database, or creating missing core APIs.
- **Deferred UI & External-Credential Exceptions:** Visual UI design and frontend implementation remain intentionally deferred. Only tasks that genuinely require real external service accounts/credentials (GHN, SePay, SMTP, Free AI), real Seller commercial onboarding inputs (`O01–O10`), live integration verification, or full post-UI UAT remain outside `v0.2.0-backend-complete` and are explicitly documented as such.

---

## 2. Autonomous Development Mandate

This project follows an **AI-driven autonomous development model**. The human project owner is responsible for business decisions, product direction, and final acceptance — **not** routine software engineering tasks.

### Autonomous AI Responsibilities
AI agents own the full software development lifecycle:
- Requirements analysis and proactive discovery of missing requirements or contradictions.
- Architecture and database design (`docs/04–07`, `docs/10`, ADRs).
- Implementation, migrations, OpenAPI contracts, and integration.
- Automated testing (unit, PostgreSQL integration, E2E, security negative tests) and debugging.
- Independent code review and security assessment.
- GitHub repository management (branches, small commits, CI workflows, release tags, PRs).
- Documentation, `docs/FRONTEND_INTEGRATION.md`, and `docs/IMPLEMENTATION_PROGRESS.md`.
- Development environment setup (`docker-compose.yml`, `.env.example`, reproducible dev seed data).
- Deployment preparation and operational handover runbooks.

Make ordinary technical decisions independently. Continue autonomously through the approved implementation roadmap without stopping after every work package merely to ask routine permission. Build, run, and test every change before declaring completion.

### When to Consult the Human Project Owner
Consult the project owner **only** when:
1. A consequential business requirement remains genuinely unresolved (`O01–O10` or new commercial ambiguity).
2. Existing confirmed requirements contradict one another.
3. A decision changes customer rights, financial obligations, business ownership, or authorization boundaries.
4. External credentials, account access, or human authorization are required (e.g., GHN/SePay/SMTP tokens, GitHub repo visibility/branch protection).
5. An irreversible or potentially destructive operation requires approval (e.g., force-push, production data deletion, live deployment).

When multiple business decisions need clarification, consolidate them into **one structured questionnaire** with descriptions, alternatives, implications, and recommended choices. Do **not** ask the owner to perform routine coding, debugging, migrations, testing, config edits, or Git operations.

---

## 3. Single Source of Truth & Continuity

GitHub (`https://github.com/minhquangt805-wq/Decorex`) is the **single source of truth**. Do not rely on chat history as the sole record of important decisions.

Before acting, read `README.md`, `CONTRIBUTING.md`, `docs/IMPLEMENTATION_PROGRESS.md`, and the relevant specification files in `docs/01`–`10`. Treat `docs/01-business-baseline.md` confirmed decisions (`[C]`) as authoritative; the latest explicit user correction wins. Never convert engineering proposals (`[E]`) or open decisions (`[O]`) into `[C]`.

Before ending any session, update `docs/IMPLEMENTATION_PROGRESS.md` (and `openapi/openapi.v1.json` + `docs/FRONTEND_INTEGRATION.md` whenever API contracts change) so another developer or AI agent can continue immediately from GitHub.

---

## 4. Non-Negotiable Boundaries

- **Scope:** Single-vendor Vietnam-first handmade wool/crochet store. No marketplace/multi-vendor payouts, staff/worker management, artisan production scheduling, raw materials, physical packing/label printing, or driver dispatch systems.
- **Authorization & Privacy (`ADR-08`, `ADR-06`):** Strict Owner vs Seller separation (zero role inheritance from Owner to Seller), customer resource-level isolation, private account-scoped design/finished-product approvals, and separate commercialization consent. All guards enforced server-side. Zero secret or private media leakage.
- **Self-Service & Structured Addresses:** Configurable business settings via Seller self-service APIs, first-login onboarding checklists, prerequisite gates (`PREREQUISITE_MISSING`), and strict two-tier Vietnam locality (`Province` → `Ward`, no arbitrary text).
- **Financial & Shipping Invariants:** Integer VND (`long`/`BIGINT`), immutable accepted snapshots & allocations, idempotent webhooks & refunds, atomic stock/capacity reservations, COD collection distinct from remittance, Seller-absorbed ordinary shipping variance (`Q08`), and customer approval required before collecting `Q04` custom shipping increases.
- **External Providers & Production Safety (`ADR-03`):** GHN primary, manual alternate carrier feature-flagged and evidence-gated; test/simulation adapters and dev seed accounts clearly labelled and **hard-blocked in `Production`**. Free-only read-only AI (no paid AI tiers). Optional features fail independently.
- **Zero Secrets in Repo:** Never commit API tokens, webhook secrets, real `.env` files, DB passwords, customer PII, or production backups.
