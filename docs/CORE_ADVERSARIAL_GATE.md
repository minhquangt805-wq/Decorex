# Decorex — adversarial backend acceptance gate

Scope: standalone API and PostgreSQL, no UI or deployment. The approved spec v2.0 and independent checklist FR01–37, CORE01–18, E2E01–24, N01–44, J01–18 and X01–20 are authoritative. A green test count is not a proof of exhaustive coverage.

## How defects are surfaced before handover

1. Derive invariants from the approved specification rather than derive all test cases from the implementation. For every lifecycle, enumerate forbidden/terminal transitions, stale and wrong-version inputs, resource ownership, and missing prerequisites.
2. Exercise the public API with synthetic accounts and isolated real PostgreSQL. Verify durable state as well as HTTP responses. Direct DB fixture changes model legitimate changes, e.g. an unpublished product or expired hold; do not use them to fake payment confirmation.
3. Use two distinct customers, concurrent requests and stable idempotency keys, provider transaction identities, original reference, duplicate/mismatched payloads and actual ledger sums. Separate verified money from allocation; reject invalid operations but retain unmatched receipts.
4. Test expiry vs callback, revocation vs pending connections, provider timeout recovery, archive/restore, and malformed or incomplete provider results. Synthetic/provider-hosted staging evidence is distinct from production settlement and delivery.
5. Use reproducible seeded state-machine stress sequences and assert inventory/capacity/receipt invariants after each phase. Record the seed on failure. Run on clean DB and Linux CI as well as developer hardware. Use exact storage precision and stable timestamps.
6. Report evidence, not optimism. For any failed invariant: reproduce, fix the business guard, add failing-before/passing-after regression, rerun full suite. Keep changes smaller than the whole feature and retain all rejected-path assertions. Do not suppress a failing test.

## Defects surfaced during this pass

| Spec / invariant | Problem discovered | Corrective evidence |
|---|---|---|
| CORE03/04/12, Q11 | Linux refund response used 100ns ticks but PostgreSQL stored microseconds; identical idempotent replay differed. CI 114/115. | Canonical persisted precision for initial and replayed refund DTO; exact equality and one refund amount still asserted. CI log retained separately, not in source. |
| CORE06/07/08, C50 | Paid cancelled/finished/proof-approved request could be restarted from a Seller endpoint; aggregate paid amount could stand in for verified deposit. | Locked state/quote/revision/deposit-allocation guards; direct API regression. |
| CORE07/09, O-S04 | Amendment acceptance could race; date-only changes ignored; negative balance could affect unrelated COD/shipping. | Versioned lock and exact-state revalidation, accepted deadline, unique QR and split obligations; unsupported/ambiguous allocations fail closed. Regression race and rejection. |
| CORE05/09, X02 | Same voucher code could have materially edited conditions after expiry; each goods voucher recorded combined discount. | Immutable terms fingerprint and exact per-voucher integer allocation; re-acquire original entitlement only; changed/legacy unknown terms preserve funds for review. |
| CORE01/02/08 | Revival checked each reservation independently, without cumulative SKU quantity or product publication checks. | Check exact original quantity/group ledgers, cumulative stock/capacity, active published product and variant. |
| CORE07/09, E2E03/06 | A stale/foreign selected cart ID could be silently dropped; unpublished item could still be checked out from cart; quote selection used highest accepted instead of current approved design. | Require all selected owned IDs, valid available catalog item and exact current quote/revision; API reject with unchanged cart/order. |
| CORE03/06/07, O-S03 | Custom-only expiry had no SKU hold timestamp, and mixed revival could orphan a converted request. | Original quote/revision snapshot, full exact timed payment, restore same unconverted request only; if reconverted or ambiguous, do not allocate. |
| C50/J07 | Deadline used customer DesiredDate/start click rather than verified commitment, and historical case blocked a later deadline episode. | Additive migration 028, persisted server commitment/deadline; zero-deposit confirmed agreement and verified allocation; approved changes only; one delay case per exact missed deadline. |
| CORE07/08, C43 | Paid split custom wave could be stranded after stocked wave dispatch; accepted proof could be dispatched while an amendment was still pending. | Scope production/amendment guards to undelivered custom parcel, preserve parent PartiallyShipped, block pending amendment and missing exact linked proof; regression tests reject pause and verify dispatch after rejection. |
| CORE01–05/10/12 | Individually green happy paths can miss interactions between limited stock/capacity, idempotency replay, repeated payments, and cross-account access. | Two seeded adverse scenarios, nine simultaneous orders for five available commitments, same-body retries and conflicting keys, duplicate callbacks with partial/exact/excess receipts, cross-account denial, expiry and PostgreSQL inventory/financial assertions. |

## Boundary

This is a backend handover candidate, not production certification. The currently approved specification intentionally leaves exact official legal/commercial fee rules, processing windows and data-retention decisions to authorized humans. The generic started-production cancellation route refuses to apply an unapproved resolution; the full commercial-policy matrix and policy-backed fee/consent workflow are not established by the safe refusal. Unsupported amendment allocation combinations and delay-rejection cancellation after a stocked parcel has already shipped also fail closed rather than invent a charge or cancel a dispatched parcel; explicit parcel-level remedy policy is required. Exact real carrier geography and settlement, SePay production read scope, off-host encrypted restore/retention and live activation remain separate gates. No actual sale or money transfer is part of the automated suite.

Do not mark individual FR/CORE/E2E/N/J/X assertions as proven unless the corresponding outcome was exercised; historical traceability matrices are historical evidence. Keep UI development on the separate branch after backend acceptance; never treat frontend-only validation as a backend guard.

## Fresh database startup proof
- Isolated Development backend applied migration 028 to a fresh synthetic database using all LocalSimulation providers. `/health/live`, `/health/ready`, public catalog categories, swagger and a synthetic customer login returned HTTP 200. Swagger 3.0.4 lists 168 paths / 209 schemas and the two nullable commitment clock properties. No public endpoint or external provider request was made.
- EF design-time model matches migration 028 (no pending model change). Historical migration 017 upgrade fixture now inserts the correct historical columns, verifies refusal/rollback for conflicting history, and confirms 028 leaves unknown historic deadlines null.
- Current NuGet vulnerability audit reports no known vulnerable direct or transitive packages from nuget.org. This is a dependency check, not a guarantee of zero security defects.

**Final local execution:** Release 123/123 and Debug 123/123 passed, zero skipped. Linux CI is a separate required gate; old 4f631df CI failure is documented rather than hidden.
