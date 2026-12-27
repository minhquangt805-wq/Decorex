# 08 · Operational Lifecycle & Self-service Configuration

2026-12-27. B17 confirms seller-editable business identity/contact, first-login setup for both roles, action-specific blocking with a remediation prompt and navigation. The details below are delegated engineering proposals; provider-specific behavior and legal requirements require verification before launch.

## 0. Structured domestic address management (B18 / FR-37)

- Use searchable, selection-only dependent comboboxes for province/centrally governed city and ward/commune/special zone. Changing province clears the previous lower-level selection. Vietnam is fixed for initial release. New addresses follow the current two-tier structure; do not require district for new addresses. Recipient name, phone, street/house number, hamlet/building and other detailed directions remain text inputs. Apply the same component to customer onboarding/address book/checkout and Seller pickup, return and contact address setup.
- Store normalized locality IDs, canonical labels and catalogue version; maintain GHN-specific IDs/names separately in a mapping. Validate the pair on the server, never trust arbitrary IDs or names. Use current official administrative data, synchronized/cached provider master data; Seller cannot invent province/ward entries. Allow cached verified catalogue for address entry when provider is temporarily offline; shipping quotes still require an eligible verified carrier response. Refresh catalogue without redeploy, retain old records and require confirmation/correction if a legacy address cannot be mapped reliably. Never silently migrate the delivery destination of an accepted order.
- GHN documentation checked 2026-12-27: [Province catalogue (new)](https://developer.ghn.vn/en/docs/master-data/get-province-new), [Ward catalogue (new)](https://developer.ghn.vn/vi/docs/master-data/get-ward-new), [fee API](https://developer.ghn.dev/vi/docs/order/calculate-fee), [create order](https://developer.ghn.vn/vi/docs/order/create). New address mapping uses provider-specific IDs for fee calculation and names for order creation as documented. Confirm exact fields, routing, address completeness and credentials in staging/live acceptance; no real API calls tested here.
- Acceptance cases: select a province then see only its valid wards; reject mismatched IDs even through direct API; reset dependent selection on province change; support search with Vietnamese accents; preserve draft and return from address editor; re-quote after a checkout address changes; retain historical order address; if no valid mapping or quote, block dependent checkout/dispatch with a remediation message rather than guess.

## 1. Roles and onboarding

- Owner deploys infrastructure, provisions/invites Seller accounts, manages technical permissions and monitors system health. Seller operates a single business. A new Seller account sets up its own credentials/profile; do not overwrite existing shared store configuration when another Seller joins. No public seller signup. Initial credential activation/reset must not expose reusable passwords; privileged MFA is proposed.
- First authorized Seller for an unconfigured store sees a resumable store setup checklist: business identity and public contact -> pickup address -> payment and shipping connection -> commercial policies -> catalog -> readiness. Save validated partial work as draft. Seller may create products before completing integrations. Store-wide readiness is derived from actual checks rather than a user-ticked checkbox.
- Customer first login/register completion: guide through display/recipient name, contact phone, delivery address and optional preferences. Separate account identity from shipping details: recipient can be another person. Allow skip for nonessential browsing/account actions; block only actions that require missing data. Multiple addresses, default address, edit/delete; do not rewrite historical orders. Do not collect unrelated personal data. Phone format validation does not prove ownership; OTP verification is not assumed or required without a separate need and provider.
- Customer account recovery, change of login email/password, privacy requests and sign-out/session revocation need a self-service flow. Confirm sensitive changes via reauthentication; handle existing orders and retention before account deletion. Owner-created accounts have activation, suspension/recovery and revocation paths; suspension does not erase order history.

## 2. Settings ownership and scope

| Settings area | Editable by | Inputs / behavior | When needed |
|---|---|---|---|
| Store identity | Seller | Brand name, logo, favicon, description, business identity/disclosures as applicable | Before public launch; draft previews before launch |
| Customer contact | Seller | Public phone/email, social URLs, support hours, FAQ, contact address; public and private contact details separated | Before accepting orders; only publish intended public fields |
| Storefront | Seller | Banners, occasions, collections, featured products, translations, SEO text and permitted branding assets; validated preview/publish | Before publishing relevant content; no arbitrary executable code |
| Fulfillment | Seller | Pickup address, packed grams/cm profiles, per-variant overrides, preparation time, availability, capacity, temporary closure | Before relevant product purchase/shipment |
| Payment | Seller | Merchant account/reference and provider credentials, allowed modes by item type, deposit/balance settings | Before offering each mode; test provider/account and reconciliation |
| Shipping | Seller | GHN token, Shop ID, pickup location, supported options; manual other-carrier path with verified fee/receipt/collection evidence | Before GHN-dependent quote/create; manual path must satisfy O04 |
| Policies | Seller and Owner within B09 | Versioned public text; operational monetary parameters Seller-only; consistency checks | Before affected transactions |
| Membership & campaigns | Seller | Tier thresholds, voucher eligibility, campaign schedules and limits | Before activating the corresponding program; not required for core checkout |
| Communications | Seller business content; Owner infrastructure | Templates/links, notification preferences, configured email delivery; in-app notices remain core | For enabled channel; identity verification/recovery require working delivery method |
| AI | Seller enabled flag; technical configuration according to authorized access | FAQ/data sources, free-only model/provider, credentials and quota handling | Optional; FAQ/manual support fallback; no paid auto-upgrade |
| Customer profile | Customer | Account name, contact phone, delivery addresses and default, preferences | Action-specific |
| Infrastructure | Owner / authorized deployment operator | Domain, DNS/TLS, hosting, database/backups, system credentials, monitoring, deployment | Before live release; not arbitrary Seller code editing |

Seller does not need a developer to update ordinary business content or supported commercial configurations. New functionality, new provider adapters and infrastructure changes are not automatically editable via CMS. Public legal disclosures and privacy policies require real business information and applicable review; no sample identities published as genuine.

## 3. Prerequisite and remediation matrix

| Attempted action | Required data/readiness | If missing |
|---|---|---|
| Browse/search/read policy | None beyond published content | Continue without account |
| Save cart/prepare checkout | Valid items; authenticated account at checkout/placement per B10 | Preserve cart and navigate to login when required |
| Request custom design | Customer session, required design description and quantity | Focus missing fields; address not mandatory just to discuss design |
| Quote domestic delivery | Valid delivery address (carrier-resolved codes where needed), recipient contact as needed, valid pickup/parcel, working eligible shipping source | Customer adds/edits address or Seller fixes configuration; no fabricated quote |
| Submit order | Authenticated customer, recipient name/phone/address, accepted current price/fee/policy, valid availability, eligible payment mode | Show missing prerequisites; no order/financial commitment until all pass |
| Pay online/deposit | Eligible order/payment obligation, verified active receiving configuration | Explain temporary unavailable mode, retain order state; no fabricated QR/paid flag |
| Publish purchasable variant | Valid content, price, availability, packed shipping data, commercial rules | Save draft, link directly to missing fields |
| Enable store sales | Required business identity/contact, published applicable policies, at least one validated usable checkout/payment/shipping combination, release gates | Catalog preview/browsing as appropriate; disable affected purchase actions |
| Dispatch | Eligible ready items, current approvals/payment conditions, validated recipient/pickup/parcel, carrier connection or eligible manual flow | Keep ready status; route Seller to relevant fix or exception |
| Request refund | Authenticated owner of eligible order, case details; payout details only if needed for approved method | Route to case form, avoid collecting bank details unnecessarily |
| Activate voucher/AI | Valid program config or tested free provider respectively | Keep that feature disabled; core commerce unaffected |

### UX and backend contract

Example: “Bạn chưa thêm địa chỉ nhận hàng. Bạn có muốn thêm bây giờ không?” [Thêm địa chỉ] [Để sau]. If accepted, navigate to address editor; on success return to checkout, restore cart and selections, revalidate/requote. User confirms any changed terms. No automatic order placement or payment. On cancel, leave draft unchanged. For seller-owned failures, tell customer which action is unavailable without exposing credentials; alert Seller with a settings link.

Backend returns stable error codes and field identifiers (proposed `ADDRESS_REQUIRED`, `RECIPIENT_PHONE_REQUIRED`, `SHIPPING_NOT_READY`, `PAYMENT_NOT_READY`) with authorized remediation destinations. Validate at mutation boundary, not only UI. Multiple missing fields may be presented together. Avoid open redirects, cross-account draft access and storing secrets in browser URLs. Preserve unsaved state through safe draft IDs/local non-sensitive state; expire checkout quotes and revalidate on return. Support accessible field focus, localized text and keyboard/mobile usage.

## 4. Configuration lifecycle and readiness

Proposed connection states: NotConfigured / Unverified / Verified / Degraded / Disabled. Verification covers credentials, permitted operations, correct account/Shop ID, required pickup/bank data, test quote/payment and callback capability as relevant. Production activation requires real provider acceptance tests; a successful read-only ping is not proof of all capabilities. Seller enters credentials during setup or later in Settings; tokens encrypted at rest or secret-managed, masked in UI, never logged or returned. Separate staging and live. Expose last successful check, clear actionable error, test/replace/disconnect. Never request secrets via public chat or customer fields.

- Publish/store availability is separate from provider health. A failed GHN quote blocks dependent checkout or invokes only an explicitly configured verified alternative. Payment integration failure blocks affected payment initiation and retains pending orders; no fake success. AI/marketing failure does not block purchases. Existing order history, support, tracking and refunds remain accessible subject to genuine capability and permissions.
- Seller can pause new sales, custom requests or backorders separately (proposed). Existing commitments remain visible and actionable. Schedule or apply commercial changes prospectively, with confirmation when impact is material. No silent cancellation.
- Maintain effective-dated configuration and audit where needed: who, when, old/new nonsecret values. Order snapshots retain price, delivery address/recipient, policy, fee, quote version and merchant/carrier account references. Changes to current customer addresses or branding do not alter prior transaction facts. A requested change to an active shipment is a separate guarded workflow.
- When rotating credentials for same account, reverify; when switching account, preserve old pending obligations and shipment associations. Retain access to legacy integration only if authorized; otherwise explicit reconciliation/manual exception plan. Never claim continued synchronization without valid credentials. Secret versions must not be included in customer-facing history or logs.
- Prevent unsafe disconnection: show affected pending payments/shipments, require confirmation and remediation plan; retain data and provide alerts. Reconnection performs reconciliation for missed events. Do not duplicate shipments or payment allocations.

## 5. Additional lifecycle audit and acceptance scenarios

These are not new user decisions unless marked C in baseline. Implement as acceptance checks for the related module:

| Scenario | Expected outcome |
|---|---|
| Empty database; Owner provisions Seller | Setup starts without sample products, fake prices or credentials being published |
| Second Seller first login | Personal setup only; no reset of shared store or credentials |
| Seller changes brand/contact | Validated changes appear in storefront without deployment; historic financial facts preserved |
| Customer skips initial address | Can browse/discuss; cannot place delivery order; direct remediation returns to original context |
| Customer adds address from checkout then quote expires | Cart retained; recalculated quote shown for acceptance; no automatic payment |
| Customer edits default address after checkout | Existing shipment address unchanged unless guarded change explicitly approved |
| Caller bypasses UI gate | Backend denies invalid action; no partial order or money obligation |
| GHN not configured or token revoked | Relevant actions blocked; Seller receives remediation, existing orders retained |
| Payment account changed with pending QR | Old obligation/account reference retained; unmatched late payment enters reconciliation |
| Store temporarily stops accepting orders | Existing order progress, after-sales and payment/support functions remain available as applicable |
| AI quota exhausted or no provider configured | FAQ/search/social contact fallback; no paid service activation |
| Logo/phone/social URL invalid or unsafe | Validation and safe rendering; no arbitrary script execution |
| Seller account suspended/recovered or integration handed over | Revoked access blocked; history/audit retained; new authorized access explicitly provisioned |
| Failed email/notification | In-app message retained, retry/correct contact; no assumed delivery or automatic customer approval |
| Backup restoration / provider outage recovery | Reconcile external events and resume without duplicate money or shipment records |

## 6. Remaining launch inputs and engineering gaps

Real brand/identity/contact, addresses, provider account rights/fees and credentials, legal policies, supported non-GHN fee/collection workflow, receiving/balance rules and refund capability still need Seller input/verification before live activation (baseline O01–O10). Tier/voucher and AI settings can remain disabled until configured. Hosting/domain/access transfer, recovery and support responsibilities must be decided before launch. No new mandatory business decision inferred from this lifecycle design. ERD, API contracts, architecture/security, validation plan, implementation plan and AGENTS.md are not yet complete in this draft package. This document is a specification, not evidence of implementation, real API tests or production readiness.
