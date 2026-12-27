# 03 · Workflows, State Machines & Business Invariants

These are proposed implementation state models, not a single combined order enum. State transitions must be guarded server-side and logged. Customer-facing summaries are derived from item, shipment and financial records; never accept arbitrary status values from the browser.

## 1. Normal catalog purchase

1. Seller publishes variant with price, stock/backorder policy, packed data, valid pickup location and shipping profile.
2. Customer selects quantity/address/shipping arrangement. For new or edited Vietnam addresses, use the shared dependent province/city -> ward/commune/special-zone selector plus detailed address; validate codes and carrier mapping before quoting. See FR-37 and 08. Backend groups by fulfillment schedule and estimated parcel, calls GHN, validates voucher and eligible payment modes, builds expiring checkout quote. Recalculate when inputs change. Non-GHN fee source is pending O04.
3. At submit, revalidate quote/policy/design versions, stock/capacity/voucher and price; transaction creates order, snapshots, reservations and payment obligations; never trust browser totals. If changed, return fresh quote for explicit consent, not silent repricing.
4. Generate unique reference/QR for required online payment; accept verified provider receipt. If eligible COD with no deposit, confirm against configured commitment rules. Expired hold releases safely. Late receipt cannot resurrect unavailable stock; exception queue.
5. Seller prepares, marks ready. For backorder, system tracks promised date, capacity and item milestones; restock allocation cannot allocate same stock twice. Seller can batch ready items; actual prep is external.
6. Seller requests dispatch; system checks all allocated items ready, approvals and payment requirements, valid address, carrier data, COD allocation, and creates one shipment record per parcel. Physical packing/handover external.
7. Carrier events update shipment. Customer and seller see timeline. Delivered + customer liability satisfied -> automatic completion per Q05. For COD, verified collection satisfies customer liability even if remittance pending. Keep separate refund/complaint processes.
8. Review eligible purchased items; monthly loyalty calculations and reports derive from verified transactions/completed order data.

## 2. Custom design

Request -> UnderReview -> Discussion -> DesignProposed -> DesignApproved -> QuoteAccepted -> AwaitingDeposit -> Committed -> Preparing -> AwaitingFinishedApproval -> FinishedApproved -> AwaitingBalance / EligibleCOD -> ReadyForDispatch.

Design and quote may be presented together but have distinct approvals linked to immutable versions. Quote includes a price, deposit, quantity, expected preparation and shipping estimate, expiry and terms. A change requiring approval creates new version; old acceptance cannot authorize new terms. Once accepted/paid, revisions require a change request, incremental quote and approval, not editing historical price. Customer actions always restricted by CustomerId and version. Seller sends finished photos privately; customer may request correction or open dispute. Q04 final shipping fee revised before final payment, increase requires customer consent; proposed rule: lower finalized fee reduces remaining balance (verify in money examples). Q03 COD allowed only if Seller config permits custom and all prior gates satisfied, even if balance collected at delivery. Q10 nonresponse -> reminders -> held item -> Seller action queue, no auto approval or forfeiture. Q06 delay -> proposed deadline -> accepted or cancellation/refund case. Rejected/unfeasible or expired request can close without generating an order. Commercialization is independent opt-in and never gates delivery.

For mixed orders the accepted design enters checkout before commitment; request ID and approved design/quote are snapshotted in order item. Work starts only after order commitment and verified required deposit. Do not model an unapproved request as a purchased item. Reserve custom capacity per agreed rule, no phantom catalog stock.

## 3. Canonical states

| Aggregate | States (initial proposal) | Important guards |
|---|---|---|
| Catalog visibility | Draft / Published / Hidden / Archived | Purchasability derived separately. |
| Reservation | Held / Committed / Released / Expired | Atomic; expiry cannot remove committed stock; late payment exception. |
| Item fulfillment | PendingCommitment / AwaitingPreparation / Preparing / AwaitingApproval / Ready / Dispatched / Delivered / Cancelled | Custom approval required; quantities support splits; returns tracked separately. |
| Design revision | Proposed / Approved / Superseded / Declined | Owner of request only approves current version. |
| Quote | Offered / Accepted / Expired / Declined / Superseded | Versions immutable; payment references bind accepted terms. |
| Payment obligation | Pending / PartiallySatisfied / Satisfied / Expired / Exception | Derived from verified allocations, not user action. |
| Shipment | Planned / CreatePending / Created / PickedUp / InTransit / Delivered / DeliveryFailed / Returning / Returned / Cancelled / Unknown | Raw carrier mapping; do not assume every event valid; unknown -> reconcile. |
| COD collection | NotApplicable / Expected / Collected / Failed / Disputed | Separate from actual remittance. |
| COD settlement | NotApplicable / AwaitingRemittance / ReportedTransferred / Reconciled / Variance | Carrier transfer report is not bank receipt. |
| After-sales case | Open / UnderReview / Approved / Rejected / Executing / Resolved / Disputed | Case approval not a monetary transaction. |
| Refund | Requested / Approved / Processing / SentUnverified / Reconciled / Failed | Do not mark refunded until reliable confirmation. |
| Consent | Requested / Granted / Declined / Withdrawn | Separate scope/version; withdrawal stops new publication pending policy/legal review. |

Order summary derives from quantities and obligations: PendingPayment, Confirmed, InProgress, PartiallyShipped, Shipped, Completed, Cancelled, Exception. May also expose complaint/return overlay; do not overwrite delivery history. Completed when all noncancelled items delivered with customer liability satisfied and cancelled items handled; open disputes are surfaced separately (no invented waiting period for GHN completion). Partial delivery may be recorded; never infer entire order from one shipment. Customer receipt claims conflicting with carrier/Seller evidence become exception; history retained.

## 4. Monetary model

All amounts VND integer (64-bit storage); nonnegative prices/fees, signed ledger movements where appropriate. `OrderTotal = merchandise gross - merchandise discounts + customer shipping charge - shipping discounts + applicable tax if configured`. Avoid discount twice; define tax and shipping fee base before production. Deposit is part of order liability, not extra revenue. Calculate fixed per-item deposit or quote percentage using net eligible price, cap at remaining liability; exact basis for seller config documented before launch. Round deterministically, allocate order-level discount/fee to items with largest remainder and stable tie-break; store allocations immutable, handle changes via adjustments. No automatic deduction for unapproved policy changes.

Example (illustrative only): product A 300,000; B custom 800,000; item discount 0; shipping 30,000; A fixed deposit 100,000; B quote 50%=400,000. Total 1,130,000; online deposits 500,000; remaining 630,000. If both items permit COD and dispatch gates met, total COD 630,000 allocated across shipments exactly once. If B requires online balance, collect B's remaining amount (plus assigned fees as configured) before B dispatch; do not assign B's online-only obligation to COD. Fully paid order COD = 0. A customer's payment allocation satisfies only intended obligations, never another order. Distinguish gross sales, fulfilled/net sales, online receipts, verified COD collection, remittance and refunds; no assumption that these all match at a moment.

## 5. Shipping and cost variance

Use actual packed grams and cm as input. Indicative volume conversion (if provider/service uses divisor 5000): `volumetric_kg=L*W*H/5000`; `chargeable_kg=max(actual_g/1000,volumetric_kg)`. GHN quote is authoritative for customer calculation input, not a locally hardcoded monetary rate; provider-specific rounding/service limits apply. Estimate multi-item parcels conservatively using declared profiles; fallback when unknown to seller quote/no final checkout, not fabricated fee. Store per-parcel quote response, service/account version, address, parameters and expiry; actual dimensions may differ. Q08: Seller bears ordinary carrier-cost variance. After customer acceptance, freeze the customer shipping charge; if actual carrier cost is higher, Seller absorbs the excess, with no additional customer payment for that reason. If actual cost is lower, record the difference separately on the Seller side (engineering default; no automatic refund entitlement inferred). Report the variance without changing customer liability. A customer-requested change to address/service requires a new quote and explicit approval, rather than being classified as carrier-cost variance. Publish clear fixed-charge terms before live checkout. Custom Q04 independent; if increase, customer approves before final payment; if rejected, Seller resolves under applicable policy. Quote refresh before commitment; never silently change accepted amount.

## 6. External events and exceptions

Webhook: authenticate per provider contract or independently verify with provider detail API if authentication unavailable, persist receipt before acknowledgment, dedupe via stable event identity, process asynchronously, validate monotonic transitions where valid; carrier may legitimately transition from failed to reattempt, so no simplistic enum ordering. Out-of-order/unknown status -> reconcile authoritative detail. Scheduled recovery for missing events with rate-limit/backoff. Outgoing create/refund requests use persistent operation keys and query status after ambiguous timeout before retry; if provider lacks idempotency do not blindly retry. Seller exception center groups action items (reason, impacted order, owner, deadline, evidence, next action). Batch operations evaluate each item independently and report partial failures.

Payment exact match -> allocate once; underpay -> outstanding; overpay -> unallocated credit/refund review; unknown reference, expired intent, currency/account mismatch -> reconciliation. Customer evidence alone never verified. COD carrier collection evidence and remittance reports separately mapped; manual carrier requires evidence of both delivery and collection if COD. Q09 Seller/customer confirmation stores actor/time/source; conflicting claims -> case, no destructive edits. Failed delivery: record reason, follow retry or return. Return physically received + inspected before restock; cancel shipment != cancel order != refund. Refund idempotent and capped to verified refundable funds, pending refunds reserve refundable balance; no auto debit without provider rights and Seller approval. For provider timeout, reconcile before retry. For manual refund save bank reference and restricted evidence, distinguish submitted vs confirmed.

## 7. Membership, policy and notification

Monthly calendar Asia/Ho_Chi_Minh; proposed eligibility completed and fully satisfied merchandise net after refunds, excluding shipping/unfinished deposits; prior month determines tier next month. Weekly leaderboard proposed ISO Monday start; monthly calendar. Late refund handling, tie rules, stacking and thresholds O05, no production default invented. Preserve grant/benefit snapshots, do not silently revoke spent vouchers; seller allocates; once per account/campaign/period via unique key. Public leaderboard privacy by alias/opt-in; no personal spend publicly. Voucher reserve/redeem/release atomic; no duplicate grants or usage.

Policy content and operational settings independent; validate no contradictory published terms, record version/actor/time and effective start; open returns processed under accepted terms and mandatory legal rights. Notifications persist by recipient; outbox delivers after commit; reminder schedule configurable, retries, no auto confirmation. No sensitive order details in public messages. Owner can see reports and alerts but not change commercial rules.

## 8. Setup and prerequisite workflow

See [Operational Lifecycle](08-operational-lifecycle.md). First login -> role-specific setup -> ready for eligible actions, not a global forced profile lock. Every dependent command checks current prerequisites on the server. Missing prerequisites -> explain -> user chooses remediation -> validated save -> return to originating screen with draft/context -> revalidate current quote and action eligibility -> explicit confirmation if required. Never auto-submit an order, payment, approval or shipment after remediation. Existing transactions remain accessible when new commerce actions are blocked.
