# 01 · Business Baseline & Decision Log

Version 0.1 — 2026-12-27. C = confirmed by user; E = engineering proposal/default, not a new commercial commitment; O = open/deferred. Source: project conversation, latest user corrections prevail.

## 1. Business scope

Single-vendor handmade wool/crochet retail site operated by one partner business. Customers browse, purchase public products, request arbitrary private designs and transact through the site. Vietnam domestic delivery and VND for first release. Language selector and extensible translations; Vietnamese first, English UI/catalog support is the proposed initial bilingual implementation, not international delivery. No public seller registration or marketplace payouts. Seller may have multiple accounts managed by Owner, all belonging to the same business.

Out of scope: staff/worker assignment, production scheduling at artisan level, raw materials, supplier management, printing labels, physical packaging operations, drivers/routing, multi-vendor marketplace, international shipping and full accounting. Keep only business-facing preparation progress, packed dimensions, shipment records and necessary external integrations. Gift ordering and detailed cost/profit accounting are optional backlog, not mandatory.

## 2. Confirmed business decisions

| ID | Decision | Status |
|---|---|---|
| B01 | Single vendor; Vietnam first; language selector; customer and seller interactions managed on site | C |
| B02 | Occasion-first catalog (not limited to sample occasions); distinguish product availability/type with colored text labels | C |
| B03 | Sell stock, accept orders for sold-out catalog items at listed prices, accept arbitrary designs or customization of existing designs through a unified private request | C |
| B04 | Internal request-specific discussion with images and versioned design approval targeted to the exact customer account; design approval plus accepted quote and verified required deposit before making | C |
| B05 | Customer approves finished custom product before final payment/shipment; nonresponse handled by Q10 | C |
| B06 | Seller may request explicit separate customer consent to commercialize custom design; create public product from approved scope, not expose private order | C |
| B07 | Mixed order, combined or split shipping; item-level preparation progress | C |
| B08 | Seller controls stock, replenishment capacity, lead times and alerts; owner receives out-of-stock alerts; system accepts within limits | C |
| B09 | Admin/Owner creates seller accounts; Owner observes sales, revenue and traffic but cannot set seller prices, deposits or other commercial settings; both may edit website policy within distinct authority | C |
| B10 | Login required for placing orders; customer can browse without account. Guest cart is proposed | C / E (guest cart) |
| B11 | Allow deposits including catalog goods; fixed deposit amount for in-stock items configurable by Seller; custom quote deposit default 50%, configurable per quote | C |
| B12 | Monthly membership assessment, Bronze/Silver/Gold/Platinum; previous month qualifying spend determines next month's tier; weekly/monthly leaderboard; Seller allocates vouchers and controls benefits | C |
| B13 | Product review functional benchmark Shopee, not copying brand/assets; detailed parity checklist still to validate | C |
| B14 | Seller manages CMS, occasions, marketing, policies; social links e.g. Messenger/Instagram/Facebook | C |
| B15 | AI basic customer support, no paid AI API in initial release; no autonomous price/payment changes | C |
| B16 | Seller declares packed weight and dimensions, reusable Shipping Profiles; GHN calculates fee, Vietnam only; self-service GHN credential connection accepted direction | C / E (connection implementation) |

| B17 | Seller can manage brand name, business/contact information and other business-facing settings via the website without developer edits. Seller and Customer receive first-login setup; missing prerequisites block only dependent actions, explain the reason and offer a direct remediation link. | C |

| B18 | Domestic address entry uses controlled dependent selection (province/city then ward/commune/special zone); users type only detailed street/house/locality and recipient details. Apply to Customer and Seller addresses. Administrative catalogue is updateable, not hardcoded. | C / E (two-tier implementation) |

## 3. Latest operational decisions

| ID | Status | Rule |
|---|---|---|
| Q01 | C | GHN primary; support manually recording other carrier tracking codes. |
| Q02 | C | Prefer automated payment verification; accept reasonable service fees as volume rises. No specific provider plan approved. |
| Q03 | C | Seller controls COD eligibility by product type; mixed shipments must not violate individual eligibility. |
| Q04 | C | Custom shipping fee estimated at quote; finalize before final payment, customer must approve increase. |
| Q05 | C | GHN successful delivery + customer payment obligation satisfied => automatic completion; complaints remain available under policy. |
| Q06 | C | Missed commitment: propose revised deadline; customer can accept or request cancellation/refund under policy. |
| Q07 | C | Seller can enable store-wide supply capacity limit in addition to per-product limit. |
| Q08 | C / E | Seller bears ordinary catalog shipping-cost variance (latest user clarification). Hold the accepted customer shipping charge fixed; no automatic extra customer payment caused solely by carrier-cost variance. Record a lower actual cost separately as a Seller-side variance by default (E; no automatic refund or separate entitlement inferred). Customer-requested changes and custom-design Q04 are separate. |
| Q09 | C | Non-integrated carriers: both Seller verification and Customer receipt confirmation supported; retain evidence/source; disputes enter exception flow. |
| Q10 | C | Finished custom item awaiting customer response: automatic reminders, hold item, escalate to Seller under policy. No auto-approval or automatic forfeiture. |
| Q11 | C | Refund automatically if provider actually supports it; otherwise Seller executes manually and records reconciliation. Approval is not proof of payment. |

## 4. Open decisions and release dependencies

| ID | Pending | Effect / safe development behavior |
|---|---|---|
| O01 | Specific payment service/account/plan, eligible bank and refund capability | SePay is first adapter candidate, not selected commercial plan. Sandbox first; no live activation without verification. |
| O02 | Exact cancellation/return/refund conditions, time windows, deposit treatment and complaint handling | Seller policy configuration + case workflow; no automatic forfeiture or invented entitlements. Publish legally reviewed policy before sales. |
| O03 | Actual GHN account rights, address, tariff, callback and COD data | Verify staging + live acceptance with Seller; do not infer partner relationship. |
| O04 | Non-GHN shipping fee input and timing; actual COD proof with manual carrier | Proposed case-based quote and explicit evidence; no invented fee or automatic payment confirmation. |
| O05 | Thresholds, voucher limits, discount stacking, eligible spend details, late refunds, tier visibility | Configurable; proposed defaults in 03. Set before activation; do not invent monetary values for production. |
| O06 | Tax/invoices, privacy/legal disclosures and business identity, hosting/domain/ownership and service billing | Launch gate; review current applicable Vietnamese requirements with seller. No claim of legal compliance. |
| O07 | AI free provider and hosting resources; email provider; brand/visual assets | Adapters and feature flags, FAQ fallback. No paid auto-upgrade. |
| O08 | Gift ordering and cost/profit module | Deferred; not part of mandatory scope. |
| O09 | Exact refund allocation rules for order-level discounts / cancellations, deadline handling when seller cannot fulfill | Proposed deterministic allocation and case workflow; monetary policies must be approved/published before live use. |
| O10 | Payment timing for remaining catalog balances without COD; deposit definition for made-to-order; whether COD/no deposit offered | Seller-configurable modes with explicit validation; no default commercial entitlement. |

## 5. Delegated engineering defaults

Single Owner/Admin permission group initially, no role inheritance to Seller; least privilege and backend resource checks. Multiple seller accounts in one store. Owner policy text editing may not bypass Seller's commercial controls; rule/text consistency checks and audit required. Draft/publish versioning for policies; snapshot accepted terms. Seller account invitations, MFA for privileged roles, customer account recovery; Google OAuth optional, not required for core. System holds capacity/stock transactionally during checkout, expires abandoned holds safely, uses notifications and exception queues. Default sequential allocation of replenished stock by paid/confirmed commitment time, unless explicit seller action with recorded reason. No production quotas or arbitrary monetary defaults invented.
