# 10 · UI/UX Specification, Route Inventory & Review Parity

Version 1.1 — 2026-12-27. Status: **Deferred Frontend Reference (`[E]`)** — Visual UI design and frontend implementation are explicitly **deferred** to a separate **Next.js + React + TypeScript** frontend (no Blazor). This document serves as the behavioral and accessibility contract alongside `docs/FRONTEND_INTEGRATION.md` and the OpenAPI specification.

---

## 1. Visual Identity & Accessibility Baseline (`NFR-02`, `B01`, `B02`)

- **Tone:** Warm artisanal handmade wool/crochet storefront (clean editorial typography, high-contrast neutral canvas, soft tactile cards — **no fictional brand name or copyrighted assets hardcoded**; brand name, logo, favicon, and hero banners come from `StoreSettings` / `CmsBlocks`).
- **Accessibility (`WCAG 2.2 AA`):** Minimum `4.5:1` body text contrast, `3:1` UI component contrast, visible `:focus-visible` outlines, keyboard-navigable dropdowns/modals/tabs, and **never convey status by color alone** (every availability/order/payment badge pairs color + icon/dot + explicit localized text).
- **Availability Badges (`B02`, `FR-04`):**
  - `In Stock` (Green + text): `OnHandQty - ReservedQty > 0`
  - `Made to Order` (Amber + text + lead time): `Available == 0 && AllowBackorder && BackorderRemaining > 0`
  - `Unavailable` (Muted Gray + text): `Available == 0 && (!AllowBackorder || BackorderRemaining == 0)`
  - `Custom Design` (Accent/Plum + text): Entry CTA to `/custom/new`
- **Bilingual Support (`B01`):** Top header language toggle (`VI | EN`) persists preference in cookie/profile (`CustomerProfiles.PreferredLanguage`). All UI labels resolve from `.resx` keys; catalog/policy content falls back to `vi` if `en` translation is blank.
- **Responsive Breakpoints:** Desktop `1440px`, Classroom/Laptop `1280px` (single-row header), Tablet `768px` (2-col grid, scrollable tables), Mobile `375px` (1-col stack, sticky mobile bottom action bar on product/checkout pages, zero horizontal page overflow).

---

## 2. Complete Route & Screen Inventory

### 2.1 Public Storefront (`[AllowAnonymous]`, Static SSR for SEO + Interactive Islands)
| Route | Screen | Key Elements & States |
|---|---|---|
| `/` | Home | Dynamic Store brand/banners (`CmsBlocks`), Occasion-first quick navigation (`B02`), Featured & Seasonal collections, Custom Design banner CTA, Social contact links (`Messenger/Instagram/Facebook`). |
| `/occasions/{slug}` & `/products` | Catalog & Search | Filter by occasion, availability badge, price range, sort (`Newest`, `Price`, `Popular`), paginated grid, empty-search state with "Request Custom Design" CTA. |
| `/products/{slug}` | Product Detail | Gallery, variant selector (live price, stock/backorder lead time, shipping profile note), colored+text availability badge, `Add to Cart` / `Customize This Design` CTA, verified reviews section (`§5`). |
| `/policies/{slug}` | Public Policies | Renders active published `PolicyVersion` (`privacy`, `terms`, `shipping`, `returns`, `deposit`, `custom`) with effective date & version number. |
| `/faq` & AI Drawer | Help & Free AI Assistant | Searchable curated FAQ + feature-flagged AI drawer (`FR-31`). When AI disabled/quota hit -> seamless FAQ search + social links. |
| `/account/login`, `/register`, `/forgot-password`, `/reset-password` | Auth | Static SSR cookie login/logout, registration with mandatory policy acceptance snapshot, password visibility toggle, recovery flow. |

### 2.2 Customer Workspace (`[Authorize(Roles = "Customer")]`)
| Route | Screen | Key Elements & States |
|---|---|---|
| `/account/onboarding` | First-Login Setup | Resumable 3-step checklist: Display Name & Phone -> First Vietnam Delivery Address -> Preferences. Explicit `Skip for now` allowed (`FR-34`). |
| `/account/profile` & `/account/addresses` | Profile & Address Book | Edit contact info (separate from login email), manage multiple Vietnam addresses with default star, shared two-tier selector (`§3`). |
| `/cart` | Mixed Shopping Cart | Groups In-Stock, Backorder, and Accepted Custom Quotes; displays server-validated prices, stock warnings, voucher input, and `Proceed to Checkout`. |
| `/checkout` | Checkout & Payment | Address selector (with inline prerequisite gate if missing -> `§4`), Combined vs Split shipping toggle, live GHN fee breakdown (clearly marking Fixed vs Custom Q04 Estimate), eligible payment modes (Online Deposit / Online Full / COD where allowed), policy acceptance checkbox, `Place Order`. |
| `/orders` & `/orders/{id}` | Orders & Tracking | Item-level fulfillment progress, shipment timeline (`GHN` events + `Q09` manual confirm-receipt button), Payment Obligations & VietQR card, Q04 shipping-increase approval banner, Q06 deadline-change banner, After-sales case & Refund status, Review trigger. |
| `/custom`, `/custom/new`, `/custom/{id}` | Custom Design Studio | Upload private reference photos, threaded discussion with attachments, immutable Design Version viewer (`Approve / Request Changes`), Quote Version card (`Accept / Decline`), Finished Product Proof approval (`Approve / Report Issue`), separate Commercialization Consent toggle (`FR-11`). |
| `/account/loyalty` & `/account/notifications` | Membership, Vouchers & Inbox | Current monthly tier, qualifying spend progress, privacy-safe weekly/monthly leaderboard (alias/opt-in), voucher wallet, unread/read notification list with authorized deep links. |

### 2.3 Seller Workspace (`[Authorize(Policy = SellerOperations)]`)
| Route | Screen | Key Elements & States |
|---|---|---|
| `/seller/onboarding` | Store Setup Checklist | Resumable readiness wizard: Brand/Contact -> Pickup Address -> GHN & Payment Setup -> Commercial Policies -> First Product. Live derived readiness badges (`A08`). |
| `/seller/dashboard` | Action Center (`FR-29`) | Priority queues: Overdue/Upcoming Deadlines, Q10 Unresponsive Custom Approvals, Unmatched/Overpaid Payments, Pending After-Sales/Refunds, Low/Out-of-Stock Alerts. |
| `/seller/catalog`, `/seller/inventory`, `/seller/shipping-profiles` | Products, Stock & Packing | Draft/Publish/Archive products (blocks publish if shipping profile missing with direct link), stock adjustments, backorder caps, global daily cap (`Q07`), reusable `ShippingProfiles`. |
| `/seller/custom` & `/seller/custom/{id}` | Custom Workspace | Review requests, chat, upload design versions, issue quotes, upload finished proof, request commercialization consent, draft public product from approved scope (zero PII copied). |
| `/seller/orders` & `/seller/orders/{id}` | Orders & Dispatch | Update item milestones, finalize Q04 custom shipping, propose Q06 revised deadlines, initiate GHN shipment (1-click, idempotent) or record manual carrier + evidence (`Q09`), track COD collection vs remittance (`FR-20`). |
| `/seller/finance` | Reconciliation & Refunds | Unmatched/overpaid payment queue, manual reconciliation with evidence, refund approval/execution/reconciliation (`Q11`), carrier shipping variance report (`Q08`). |
| `/seller/settings/*`, `/seller/cms`, `/seller/policies`, `/seller/loyalty` | Self-Service Config | Store identity/contact/pause toggles, masked GHN/Payment credentials + `Test Connection` + guarded `Disconnect`, CMS blocks, policy editor (`SellerCommercial` + `SharedSitePolicy`), vouchers/tiers/reviews moderation. |

### 2.4 Owner Workspace (`[Authorize(Policy = OwnerAdministration)]`)
| Route | Screen | Key Elements & States |
|---|---|---|
| `/owner/dashboard` | Executive Observation (`FR-30`) | Read-only sales, revenue, traffic, conversion, cash receipts, outstanding COD, refunds, low-stock alerts. **Zero commercial edit controls.** |
| `/owner/sellers` | Seller Account Admin | Invite new Seller (expiring link), lock/unlock accounts, reset invite, view MFA status. |
| `/owner/audit`, `/owner/policies`, `/owner/health` | Governance & Ops | Filterable redacted `AuditEvents`, Owner-permitted policy text editor (`SharedSitePolicy`/`OwnerLegal` only), system health & backup status. |

---

## 3. Shared Two-Tier Vietnam Address Selector (`B18`, `FR-37`, `A09`)

Used identically across Customer onboarding, Address Book, Checkout, and Seller Pickup/Return/Contact settings:
1. **Province / Centrally Governed City Combobox:** Searchable (Vietnamese diacritic-insensitive, e.g., `"ho chi minh"` matches `"Thành phố Hồ Chí Minh"`), selection-only from cached `LocalityCatalog (Level = Province)`.
2. **Ward / Commune / Special Zone Combobox:** Disabled until Province selected; loads only active children of selected Province; changing Province **immediately clears** Ward selection. No legacy District input required for new addresses.
3. **Detailed Street/House Input + Recipient Name & Phone:** Standard validated text fields.
4. **Degraded & Legacy Handling:** If GHN API is offline, address entry still works from cached `LocalityCatalog`; checkout/dispatch displays `SHIPPING_NOT_READY` if live quote fails. If a saved legacy address cannot map to current GHN IDs, UI displays an inline warning with `Update Address` remediation button.

---

## 4. Prerequisite Remediation UX Pattern (`FR-35`, `A08`)

1. User triggers a gated action (e.g., `Place Order` without address, or `Publish Product` without shipping dimensions).
2. Backend returns `422` with `missingPrerequisites[]`.
3. UI displays an accessible inline alert/dialog listing every missing item with two clear buttons: **`Fix / Add Now`** (navigates to `remediationRoute` with validated local `returnUrl`) and **`Later / Cancel`** (keeps current draft untouched).
4. After saving the missing data, user returns automatically to the original page, draft state is restored, checkout quote/eligibility is **revalidated on the server**, and the user explicitly confirms any updated total before committing.

---

## 5. Product Review Parity Checklist (Shopee Benchmark — `B13`, `FR-24`, `A11`)

*(Functional parity only — no Shopee branding, colors, or assets copied.)*

| Feature | Included in Release | Guard / Privacy Rule |
|---|:---:|---|
| Verified buyer eligibility (only after `Delivered`) | Yes | Checked against `OrderItem.FulfillmentStatus == Delivered` |
| 1–5 star rating + text review + multi-image upload | Yes | Max 5 images, validated MIME/size |
| Anonymous public display toggle (masks name as `n***g`) | Yes | `IsAnonymousDisplay` flag |
| Custom item photo privacy protection | Yes | Custom photos hidden publicly unless `CustomImagePublicConsent == true` |
| One-time customer review edit within configured window | Yes | `EditCount <= 1` |
| Seller public reply (1 reply per review) | Yes | Seller-only; audited |
| Star distribution bar + filter by star / "Has media" | Yes | Indexed query on `(ProductId, Rating)` |
| Report abusive review & Seller/Owner moderation hide | Yes | Soft-hide with audit log; never alters purchase history |
| Video upload & coin rewards | Deferred `[E]` | Optional backlog (avoids heavy video transcoding & unapproved coin economics `O05`) |

---

## 6. Standard UI States (`A12`)
Every data-driven screen implements 4 explicit states: **Loading** (dark/warm neutral skeleton matching layout height to prevent CLS), **Empty** (clear explanation + primary next-step CTA), **Error** (human-readable localized message + correlation ID + Retry), and **Degraded** (when optional AI/GHN/Payment is unavailable, disable only the dependent button with clear banner while keeping browsing/history/support working).
