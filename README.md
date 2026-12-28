# Decorex — Core-only backend handover

**Stack:** ASP.NET Core Web API (.NET 10) · PostgreSQL 16 · Entity Framework Core 10 · ASP.NET Core Identity · SignalR · xUnit · Modular Monolith  
**Future Frontend:** Next.js + React + TypeScript (visual UI intentionally deferred; **no Blazor**)  
**Status:** Local/simulation core handover: 91/91 PostgreSQL integration tests passed in the independent second-review Release suite (91/91 prior Debug run); see [independent acceptance evidence](docs/DOT_ACCEPTANCE_STATUS.md). This branch contains no visual frontend. Real external provider verification (GHN/SePay/SMTP/AI), production policy/retention approvals, hosting and off-host disaster recovery are separate blocked gates. Test counts alone do not establish complete specification coverage.

---

## Quick Start (Clean Clone)

```bash
# 1. Clone repository
git clone --branch feat/core-verified-handover https://github.com/minhquangt805-wq/Decorex.git
cd Decorex

# 2. Start PostgreSQL 16 locally
docker compose up -d

# 3. Copy configuration template (optional overrides via env or dotnet user-secrets)
cp .env.example .env

# 4. Run the Web API (auto-applies EF Core migrations & reproducible Development seed data)
dotnet run --project src/Decorex.Api
```

- **Swagger / OpenAPI UI:** `http://localhost:5188/swagger` (or the URL printed on startup)
- **OpenAPI JSON Snapshot:** `openapi/openapi.v1.json`
- **Health Checks:** `/health/live`, `/health/ready`
- **Frontend Integration Guide:** `docs/FRONTEND_INTEGRATION.md`

### Running Migrations & Automated Tests

```bash
# Apply EF Core migrations manually
dotnet ef database update --project src/Decorex.Api

# Run all xUnit + PostgreSQL integration & E2E tests
# (Override DECOREX_TEST_CONNECTION if your PostgreSQL runs on a custom port)
DECOREX_TEST_CONNECTION="Host=127.0.0.1;Port=5432;Database=decorex_test;Username=postgres;Password=postgres_dev_only" \
dotnet test Decorex.slnx
```

> **Production Safety:** `ProductionSafetyGuard` blocks startup if `ASPNETCORE_ENVIRONMENT=Production` is combined with `LocalSimulation` adapters, `DevSeed:Enabled=true`, or a weak `Jwt:SigningKey`.

---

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
