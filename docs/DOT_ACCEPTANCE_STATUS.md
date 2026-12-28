# Independent core handover — verification in progress

The approved normative specification and independent acceptance checklist are authoritative. Earlier Wave 3 PASS labels are historical agent reports, not release authorization. This is independent local acceptance evidence; GitHub publication and production operation are separate gates. The separate Noël preview, remote main, and provider production settings are unchanged.

## Evidence checkpoints

- `a730ea2`: independent full suite 55/69, 14 failures; shared test seed/order dependency exposed.
- `ecd8576`: test isolation, deterministic catalog fixtures and signed-ledger fixture. Three independent runs 69/69.
- `208d030`: durable notification source IDs, channel/role/consent, provider event recheck under transaction lock. 71/71.
- `6feaea7`: verified notifications on amendment, shipping, completion and COD. Full 71/71, targeted 4/4 with recipient assertions.
- `6841be5`: exact manual quote version, address/quote lock and provider-unknown handoff guard. Full 71/71, targeted 4/4.
- `6c15b4f`: security/session revocation and due-event reminder producer. Full 73/73.
- Subsequent work: canonical custom relationships, explicit version rejection/change decisions and proof gate. Migration drill proves zero-key legacy backfill and refusal of conflicting non-zero relationships. 75/75 full.
- Inventory projection: actual availability transition, threshold episode, wishlist consent at delivery. Full 76/76 with real hold expiry and opt-out test.
- Final membership, voucher grant/restoration, scheduled policy effective pointer with exact hash reacceptance before new order. Targeted 4/4; full 78/78.
- OTP protected delivery via outbox, retries and target email are verified with 10/10 focused tests; full 79/79 PASS (63 seconds).

- `e1514b6`: 85/85 full PASS. Provider payment lineage and refund evidence, permission-scoped media, large quantity proposal/version conversion, effective CMS history, exact concurrent checkout replay.
- `84f69e1`: 85/85 full PASS. Exact cumulative return/exchange quantity, stale version rejection, verified review media and moderation, additive migration 024.
- Current working revision: 86/86 full PASS after fixing a genuine grace-window regression; shared delay cancellation/stock/voucher/refund-review, finalized tier reads, observed local payment and carrier status reconciliation (J03/J04). Subsequent migration 025 preserves actual recorded-at timestamps for new ledger records, late-event assignment to open periods and zero-score inheritance: 88/88 full Debug tests PASS; 88/88 full Release tests PASS independently (69 seconds, no build warnings printed).

Counts are test method counts, not checklist-coverage counts. Test databases use explicit local allowlists and do not touch preview data.

## Notification acceptance inventory (source evidence and remaining qualifications)

| ID | Current evidence / remaining qualification |
|---|---|
| N01 | Registration/resend/email-change protected challenge outbox; `N01_OtpDelivery*` proves failure/retry, protected storage, correct email destination. Stale resend/current challenge test needed. |
| N02 | Session/password/reset/MFA/security change and account lock notices; `N02_SecurityRevocation*` and identity suite. |
| N03 | Protected invitation/reissue outbox and current-token validation tested; live SMTP blocked. |
| N04, N05, N06, N07 | Explicit transaction-staged support/custom message and revision; recipient isolation and idempotency tests in `DurableNotificationAcceptanceTests`. |
| N08 | Explicit revision/quote change request version and seller notification; `N08_ChangeRequests*`. |
| N09, N10 | Quote proposal/acceptance durable; stale version guard. Dedicated exact recipient assertion still needed. |
| N11 | Effective active quote expiring/expired sweep; `Jobs_DueQuoteProofAndPayment*`. |
| N12–N14 | Matched/partial/excess/unmatched webhook and conflict review. Explicit parent/excess lineage and reconciliation notice in e1514b6; provider-conflict guarded. |
| N15 | Current payable near-due, no estimates or paid obligations; `Jobs_DueQuoteProofAndPayment*`. |
| N16, N17 | Custom amendments; `Cluster4_CustomDesign_StrictGuards*` checks two proposals and two decisions with correct audience. |
| N18 | Deadline proposal/response and overdue detector. Shared locked pre-dispatch cancellation; pending refund review preserves paid funds. Dedicated overdue detector coverage remains limited. |
| N19–N21 | Proof submitted/reminder/approve/reject, no early proof; `Cluster4_CustomDesign_StrictGuards*`, `Jobs_DueQuoteProofAndPayment*`. |
| N22–N24 | Shipping adjustment, carrier quote, address amendment, parcel dispatch. Exact quote version and unknown-dispatch test. |
| N25 | Delivery-failed/returned canonical transitions with seller/customer durable notices; verified local carrier simulation, live blocked. |
| N26, N27 | Order completion and COD collection/discrepancy. Concurrent receipt/COD evidence `P0_CodAndReceiptInvariantTests`. |
| N28, N29 | After-sales and exchange open/versioned decisions, exact return quantity and review moderation implemented; individual variants not all independently exercised. |
| N30 | Actual executed refund only, not approval. Needs direct notice assertion. |
| N31 | Failure/unknown payout and reconciliation notice implemented; manual confirmation and duplicate payout regression tested. |
| N32, N33 | Threshold and availability episode, per-variant route, email consent recheck. `N32_N33_ExpiryRestock*`; direct return test pending. |
| N34 | Private grant and restored redemption notices. Direct grant/recovery assertions pending. |
| N35 | Provisional vs finalized assignment with immutable closed result; `N35_PreCutoffProjection*`. Fixed two-hour grace and finalized-tier resolver tested. Recorded-at audit is the final change. |
| N36, N37 | Private leaderboard reward notice & isolated failed period alert. Direct failure-path test pending. |
| N38 | Scheduled effective legal version, no draft leak, version/hash reacceptance for new order; `N38_J16*`. CMS schedule and draft/withdrawal history independently tested. |
| N39, N40 | Provider readiness fail-closed and episodic redacted operational incidents tested. |
| N41, N42 | Commercialization consent request/decision notices. Exact repeat and revocation tests pending. |
| N43, N44 | Large quantity request/proposal/decision notices. Versioned proposals and capacity revalidated at checkout; accepted bulk request conversion tested. |

## Current contract and migrations

- OpenAPI 3.0.4, 168 paths / 209 schemas; current second-review SHA-256 `7612add6739cab5565b694d3200a54da44cd534a5a340d666579b73bf4315af8`. Exported from an actual local API instance (no migration or seed on that temporary server); verified membership pending, checkout idempotency, exchange quote version, and review media fields.
- EF migration model has no pending changes at migration 026. Migration 025 adds a nullable recorded timestamp rather than fabricating historical receipt times; migration 026 adds exact exchange reservation linkage, leaving ambiguous legacy linkage unproven. Integration tests use PostgreSQL and independently reset isolated fixture data.
- Core branch contains no UI, runtime database/media, or live credential configuration. Local history is retained; publication is a clean snapshot rooted at the existing remote main, not a merge or force-push.

## Known boundaries and limitations

- Local tests run on an isolated PostgreSQL database using synthetic data and adapter feeds. They prove implemented paths, not live services, exhaustive per-notification/template cases, or a complete formal proof of every acceptance combination.
- J03/J04 observed reconciliation is implemented for local simulated events and confirmed carrier dispatch lookup. Authenticated live transaction/status polling and live webhook verification require the actual provider contracts and credentials before production. No simulation is permitted to assert a verified live payment or carrier status.
- J15 initial official locality dataset is in-repo; operational refresh and live carrier locality mappings require real provider setup. J17 local restore is tested; off-host encrypted storage and production disaster-recovery drill remain unverified. J18 destructive retention actions remain blocked pending approved policy.
- Production readiness, legal/business approval, and frontend accessibility and contract hydration remain separate. Keep production adapters and sample credentials/data separate; do not activate live checkout from this handover.

Local core handover is suitable for API integration based on the verified suite and listed evidence; this does not certify every untested requirement combination or grant production approval. Production integration gates (live AI/email/payment/carrier, provider credentials, off-host backups/restore, production data retention/policy approvals, deployment topology) remain separate and must not be marked verified by simulation.


## Second independent review, requested 2026-12-28

The first GitHub snapshot (66e06d5) passed 88 tests, but the second source-level audit found cases not covered by that green suite. The following corrective changes are not cosmetic:

| Finding | Revised business rule and evidence |
|---|---|
| AI order privacy / quota | Own-order lookup explicitly selects by authenticated CustomerId and OrderId; never transmits private facts to external AI. Guest/Owner/other Customer denied. AI fallback uses effective published FAQ/policies, does not claim execution, and real model requires explicit external consent. Selected escalation links/media use same ownership/consent/replay path as customer chat. New AI_OrderFactsOwnAccountOnly test. |
| Dispatch with unpaid online balance | Lock the order and check actual non-COD obligations, agreed remaining COD, blocking cancellation/delay/dispute, manual carrier approval and exact approved carrier before handoff. Tests now reject dispatch before paying actual accepted additional fee; then pay and dispatch. |
| C23 custom estimated shipping | Estimate remains a non-payable, QR-free PendingEstimateShipping obligation, not part of confirmed total. Seller finalizes cost at/below accepted ceiling; above requires customer approval before QR. Checkout preview reports confirmed and unconfirmed separately; only agreed amounts are payable. Existing legacy confirmed amounts are not retroactively reclassified. |
| Mixed stocked/made-to-order SKU | Actual separate order sublines and stock reservations; allocation/deposit calculation uses same deterministic integer voucher allocation and both fulfillment-type COD rules. |
| Exchange failed inspection | Exact linked replacement reservation rather than infer by SKU/quantity. Release only that reservation; reverse unpaid liability, preserve verified payments and reserve review for exact paid delta; reject unexecuted negative-price refund on rejected exchange. No fake payout or reversal of original qualifying spend. |
| Refund eligibility / privacy | Explicit same-order approved case; case-specific net line or exchange credit cap in addition to order paid balance. Customer DTOs no seller-only actual carrier fee or variance. |
| Support links | Reject resources belonging to another customer, require selected media consent, conflict-check replay, reopen resolved conversation on new message. |

The second review includes 91 full Debug test methods (previous revision before final per-case credit assertion); Final Release regression passed 91/91 (72 seconds, no build warnings printed), including the per-case refund credit assertion. Migration 026 and current OpenAPI verified. These checks substantiate the specific implemented paths above, not every theoretical corner of the 2,834-line specification. Live model credentials, live provider verification, legal/retention and hosted operations remain expressly blocked. The prior published snapshot remains recoverable.

## Third independent provider/business review — 2026-12-28

- Additional business fixes: exact return line and canonical shipment delivery checks, preserve refund evidence after restock/refund, paid pre-dispatch cancellation refund review, prevent production-started reversal without approved policy, exact unique transfer-reference matching; unmatched/ambiguous payment remains auditable rather than allocated by substring.
- Cloudflare Workers AI Free: actual model response and usage verified; local quota reservation/concurrency, consent, FAQ and authenticated own-order path tested. SMTP sent and mailbox confirmed. SePay sandbox received and persisted two genuine provider-generated synthetic webhooks. GHN actual staging quote, preview, one create, lookup, fee breakdown and status verified; omitted total handled only with complete non-discounted components; local quote packing and COD contract corrected and tested. See [provider verification](LIVE_PROVIDER_VERIFICATION.md) for exact evidence and limits.
- Latest full Debug and Release 115/115 PASS each after final GHN fee correction. Counts are methods, not proof of full formal spec; historical coverage matrices above are not release claims. Core is for teammate frontend customisation. Real provider production credentials, legal/operational controls, actual shipment/settlement, external read-only payment poll scope, verified locality mapping, and deployment UAT remain separate. No production flags enabled.

## Fourth independent adversarial review — 2026-12-28

- GitHub CI on historical snapshot 4f631df failed one of 115 tests (114 passed): exact refund idempotency timestamp differed by two 100ns ticks after PostgreSQL microsecond persistence. Corrected the response precision while keeping the strict equality assertion.
- Additional P0 guards and new regressions cover voucher version/entitlement and per-voucher allocations, exact stock and cap reacquisition, published cart eligibility and complete selected-line IDs, exact current custom agreement, cancelled production resurrection, verified deposit evidence, concurrent amendment decisions and pause blocking shipment, exact split parcel handling, custom O-S03 same-agreement recovery, persisted C50 commitment clock, repeated deadline episodes, and migration from old schema. Seeded aggregate adversarial tests assert payment/stock/ownership invariants after competing API actions. See [adversarial gate](CORE_ADVERSARIAL_GATE.md).
- Latest independent full Debug and Release: **123/123 passed each**, zero skipped; fresh synthetic database bootstrap, readiness, catalog, Swagger and sample account login returned HTTP 200. EF migration 028 matches current model; OpenAPI 168 paths / 209 schemas, SHA256 `4b3c1a23b391337e00ccd83a1f8029bb1be232914b6b77cc9db8561c769e0104`. CI candidate verifies Linux clean checkout separately; do not claim completion until it is green.
- Still not production: exact official policy/cancellation fee/window/retention decisions and policy-backed resolution for already-started or partly-dispatched custom orders; unsupported monetary amendment combinations fail closed, not silently allocated. Real provider activation and external settlement remain separate. No hosting or UI changes.
