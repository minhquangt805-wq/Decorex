# 04 · Data Model, ERD & API Contracts

Version 1.0 — 2026-12-27. Status: **Engineering Proposal (`[E]`)** implementing confirmed business decisions `B01–B18` and `Q01–Q11` from `docs/01-business-baseline.md`, while fencing open decisions `O01–O10` behind Seller-configurable settings and release gates.

> **Monetary Convention (`NFR-06`):** Every monetary column is stored as a **64-bit signed integer (`BIGINT` / C# `long`) in VND** (0 decimal places). Floating-point types (`float`, `double`) are prohibited for money. All timestamps are stored as `TIMESTAMPTZ` (UTC); calendar boundaries (membership month, weekly leaderboard) are evaluated in `Asia/Ho_Chi_Minh`.

---

## 1. Conceptual Entity-Relationship Diagram (ERD)

```mermaid
erDiagram
    AspNetUsers ||--o| CustomerProfiles : "has (Customer)"
    AspNetUsers ||--o| SellerProfiles : "has (Seller)"
    CustomerProfiles ||--o{ CustomerAddresses : "owns"
    LocalityCatalog ||--o{ LocalityCatalog : "parent province -> ward"
    LocalityCatalog ||--o{ ProviderLocalityMappings : "maps to GHN"

    StoreSettings ||--o{ IntegrationConnections : "has provider configs"
    StoreSettings ||--o{ PolicyDocuments : "publishes"
    PolicyDocuments ||--o{ PolicyVersions : "versions"

    ShippingProfiles ||--o{ ProductVariants : "default packing"
    Products ||--o{ ProductVariants : "has SKUs"
    Products ||--o{ ProductTranslations : "i18n"
    Products }o--o{ Occasions : "ProductOccasions"
    ProductVariants ||--o{ InventoryMovements : "ledger"
    ProductVariants ||--o{ StockReservations : "holds"

    CustomerProfiles ||--o{ CustomRequests : "submits"
    CustomRequests ||--o{ CustomMessages : "thread"
    CustomRequests ||--o{ DesignRevisions : "immutable versions"
    CustomRequests ||--o{ CustomQuotes : "immutable versions"
    CustomRequests ||--o{ CommercializationConsents : "opt-in consent"

    CustomerProfiles ||--o{ Carts : "active cart"
    Carts ||--o{ CartItems : "catalog + accepted custom"
    Carts ||--o{ CheckoutQuotes : "expiring quote"

    CustomerProfiles ||--o{ Orders : "places"
    Orders ||--o{ OrderItems : "immutable snapshots"
    Orders ||--o{ PaymentObligations : "deposit / balance / fee adj"
    PaymentObligations ||--o{ PaymentIntents : "unique reference / QR"
    PaymentTransactions ||--o{ PaymentAllocations : "allocates funds"
    PaymentObligations ||--o{ PaymentAllocations : "satisfied by"

    Orders ||--o{ Shipments : "1..N parcels (split/combined)"
    Shipments ||--o{ ShipmentItems : "item qty allocation"
    Shipments ||--o{ ShipmentEvents : "tracking timeline"
    Shipments ||--o| CodCollections : "customer collection"
    CodCollections ||--o{ CodRemittances : "carrier payout"

    Orders ||--o{ AfterSalesCases : "cancel / return / complaint"
    AfterSalesCases ||--o{ RefundRecords : "approve -> execute -> reconcile"
    OrderItems ||--o{ ProductReviews : "verified purchase"

    CustomerProfiles ||--o{ MembershipSnapshots : "monthly tier"
    Vouchers ||--o{ VoucherGrants : "wallet"
    VoucherGrants ||--o{ VoucherRedemptions : "order usage"
```

---

## 2. Relational Schema & Constraints (PostgreSQL 16)

### 2.1 Identity, Profiles & Structured Domestic Addresses (`FR-01`, `FR-34`, `FR-37`, `A08`, `A09`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `AspNetUsers` | `Id (PK)`, `Email`, `UserName`, `PasswordHash`, `IsActive`, `RoleGroup (Customer\|Seller\|Owner)`, `MfaEnabled`, `SecurityStamp`, `CreatedAtUtc` | Unique normalized email; suspension updates `SecurityStamp` to revoke active sessions within 10s (`FR-01`). |
| `CustomerProfiles` | `CustomerId (PK)`, `UserId (FK, UNIQUE)`, `DisplayName`, `ContactPhone`, `ContactEmail`, `PreferredLanguage (vi\|en)`, `OnboardingStep`, `OnboardingCompletedAtUtc` | Separate from identity email (`FR-34`). Skipping onboarding never locks browsing or custom discussion. |
| `SellerProfiles` | `SellerProfileId (PK)`, `UserId (FK, UNIQUE)`, `DisplayName`, `ContactPhone`, `PersonalSetupCompletedAtUtc`, `InvitedByOwnerId` | Second Seller login completes only personal profile; never resets shared `StoreSettings` (`A08`). |
| `LocalityCatalog` | `LocalityId (PK)`, `CatalogVersion`, `Level (Province\|Ward)`, `ParentLocalityId (FK nullable)`, `OfficialCode`, `NameVi`, `NameEn`, `SearchNormalized`, `IsActive` | Unique `(CatalogVersion, Level, OfficialCode)`. Two-tier Vietnam structure (`B18`): `Ward.ParentLocalityId` MUST reference an active `Province`. |
| `ProviderLocalityMappings` | `MappingId (PK)`, `LocalityId (FK)`, `Provider (GHN)`, `ProviderProvinceId`, `ProviderDistrictId (nullable)`, `ProviderWardCode`, `ProviderNameSnapshot`, `CatalogVersion`, `VerifiedAtUtc`, `IsActive` | Separates canonical Vietnam localities from GHN-specific identifiers (`A09`). Unmapped/obsolete entries block live quote with remediation code `ADDRESS_MAPPING_REQUIRED`. |
| `CustomerAddresses` | `AddressId (PK)`, `CustomerId (FK)`, `RecipientName`, `RecipientPhone`, `ProvinceLocalityId (FK)`, `WardLocalityId (FK)`, `StreetDetail`, `CatalogVersion`, `IsDefault`, `IsArchived`, `UpdatedAtUtc` | Partial unique index: at most one `IsDefault = true` per active `CustomerId`. Server validates `Ward.ParentLocalityId == ProvinceLocalityId`. Editing never alters existing `Orders.ShippingAddressSnapshotJson`. |

### 2.2 Store Configuration, Integrations & Policies (`FR-16`, `FR-26`, `FR-27`, `FR-33`, `FR-36`, `A07`, `A12`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `StoreSettings` | `StoreId (PK, fixed=1)`, `BrandName`, `LogoMediaId`, `FaviconMediaId`, `DescriptionVi`, `DescriptionEn`, `PublicPhone`, `PublicEmail`, `SocialLinksJson`, `SupportHoursJson`, `PickupProvinceId`, `PickupWardId`, `PickupStreetDetail`, `ReturnAddressJson`, `SalesPaused`, `CustomRequestsPaused`, `BackordersPaused`, `GlobalDailyCapacityCap (nullable)`, `CodAllowedInStock`, `CodAllowedMadeToOrder`, `CodAllowedCustom`, `InStockFixedDepositVnd (nullable)`, `MadeToOrderDepositMode`, `MadeToOrderDepositValue`, `CustomDefaultDepositPercent (default 50)`, `OnlineBalanceDueTrigger`, `UpdatedByUserId`, `UpdatedAtUtc` | **Single-row store table (`CHECK (StoreId = 1)`).** All commercial fields (`CodAllowed*`, `*Deposit*`, `GlobalDailyCapacityCap`, `*Paused`) are **Seller-only** (`B09`, `A07`). Owner read-only. |
| `IntegrationConnections` | `ConnectionId (PK)`, `Provider (GHN\|SePay\|Email\|FreeAI)`, `Environment (Staging\|Live)`, `State (NotConfigured\|Unverified\|Verified\|Degraded\|Disabled)`, `EncryptedSecretsBlob`, `SecretKeyVersion`, `MaskedDisplayHint`, `AccountMetadataJson (ShopId, BankAccount, etc.)`, `LastVerifiedAtUtc`, `LastErrorSummary`, `UpdatedByUserId` | Unique `(Provider, Environment)`. Secrets encrypted via ASP.NET Core Data Protection / KMS; never returned in API responses or logs (`FR-36`, `A10`). |
| `PolicyDocuments` | `PolicyId (PK)`, `Slug (privacy\|terms\|shipping\|returns\|deposit\|custom)`, `AuthorityScope (SellerCommercial\|SharedSitePolicy\|OwnerLegal)`, `ActiveVersionId (FK nullable)` | Separates Owner-permitted policy text from Seller-only commercial rule authority (`A07`). |
| `PolicyVersions` | `PolicyVersionId (PK)`, `PolicyId (FK)`, `VersionNumber`, `TitleVi`, `TitleEn`, `BodyMarkdownVi`, `BodyMarkdownEn`, `Status (Draft\|Published\|Superseded)`, `EffectiveFromUtc`, `PublishedByUserId`, `PublishedByRole`, `ConsistencyCheckPassed`, `CreatedAtUtc` | Unique `(PolicyId, VersionNumber)`. Published versions are immutable; checkout snapshots `PolicyVersionId`s accepted by customer (`FR-27`). |
| `CmsBlocks` | `BlockId (PK)`, `BlockType (Banner\|Collection\|Faq\|Campaign)`, `Slug`, `ContentJson (sanitized plain/markdown, NO raw HTML/JS)`, `PublishStatus`, `PublishAtUtc`, `ExpireAtUtc`, `SortOrder` | Strict server sanitization prevents XSS/script injection (`FR-26`, `A12`). |

### 2.3 Catalog, Inventory & Capacity (`FR-03`, `FR-04`, `FR-05`, `FR-06`, `A06`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `ShippingProfiles` | `ProfileId (PK)`, `Name`, `PackedWeightGrams (CHECK > 0)`, `LengthCm (>0)`, `WidthCm (>0)`, `HeightCm (>0)`, `MaxUnitsPerParcel (default 1)`, `StackableVolumeFactor (decimal 0.5..1.0)`, `IsActive` | Reusable packing profiles (`B16`, `A03`). |
| `Products` | `ProductId (PK)`, `Slug (UNIQUE)`, `VisibilityStatus (Draft\|Published\|Hidden\|Archived)`, `AllowCustomVariantRequest`, `PrimaryImageMediaId`, `CreatedAtUtc`, `ArchivedAtUtc` | Archiving hides from public catalog while preserving historical `OrderItems` (`FR-03`). |
| `ProductTranslations` | `ProductId (FK)`, `LanguageCode (vi\|en)`, `Name`, `ShortDescription`, `FullDescription`, `SeoTitle`, `SeoDescription` | Composite PK `(ProductId, LanguageCode)`. |
| `Occasions` & `ProductOccasions` | `OccasionId (PK)`, `Slug (UNIQUE)`, `NameVi`, `NameEn`, `SortOrder`, `IsActive`; join `(ProductId, OccasionId)` | Many-to-many occasion-first catalog (`B02`). |
| `ProductVariants` | `VariantId (PK)`, `ProductId (FK)`, `Sku (UNIQUE)`, `VariantNameVi`, `VariantNameEn`, `PriceVnd (BIGINT >= 0)`, `OnHandQty (INT >= 0)`, `ReservedQty (INT >= 0)`, `LowStockThreshold (INT >= 0)`, `AllowBackorder (BOOL)`, `BackorderLeadTimeDays (INT nullable)`, `BackorderCapQty (INT nullable)`, `BackorderCommittedQty (INT >= 0)`, `ShippingProfileId (FK nullable)`, `OverrideWeightGrams (nullable)`, `OverrideLengthCm/WidthCm/HeightCm (nullable)`, `IsActive`, `RowVersion (xmin)` | `CHECK (OnHandQty >= ReservedQty)` and `CHECK (BackorderCapQty IS NULL OR BackorderCommittedQty <= BackorderCapQty)`. Publishing purchasable variant requires valid `PriceVnd > 0` and valid shipping dimensions (`FR-16`). |
| `StockReservations` | `ReservationId (PK)`, `VariantId (FK nullable)`, `OrderId (FK nullable)`, `CheckoutQuoteId (FK nullable)`, `ReservationType (InStock\|BackorderCap\|GlobalCap)`, `Quantity (INT > 0)`, `Status (Held\|Committed\|Released\|Expired)`, `ExpiresAtUtc`, `CreatedAtUtc` | Atomic transactional holds (`FR-05`, `FR-06`, `A06`). Expiry job only transitions `Held -> Expired`; never touches `Committed`. |
| `InventoryMovements` | `MovementId (PK)`, `VariantId (FK)`, `MovementType (Restock\|Reserve\|Commit\|Release\|ShipOut\|ReturnInspectRestock\|ManualAdjust)`, `DeltaQty`, `ReferenceType`, `ReferenceId`, `Reason`, `ActorUserId`, `CreatedAtUtc` | Append-only audit ledger. Restock allocation to waiting backorders is FIFO by `CommittedAtUtc` unless Seller records explicit override reason (`docs/01 §5`). |

### 2.4 Custom Design Requests, Private Thread & Commercialization (`FR-07`–`FR-11`, `A01`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `CustomRequests` | `RequestId (PK)`, `RequestCode (UNIQUE)`, `CustomerId (FK)`, `BaseProductId (FK nullable)`, `Status (Submitted\|UnderReview\|Discussion\|DesignProposed\|DesignApproved\|QuoteAccepted\|InOrder\|Closed\|Declined\|Expired)`, `Description`, `Quantity (INT > 0)`, `DesiredSize`, `DesiredColor`, `BudgetVnd (nullable)`, `DesiredDate (nullable)`, `CurrentDesignRevisionId (FK nullable)`, `CurrentQuoteId (FK nullable)`, `CreatedAtUtc` | Scoped strictly to `CustomerId` (`FR-02`). |
| `CustomMessages` | `MessageId (PK)`, `RequestId (FK)`, `SenderUserId (FK)`, `SenderRole (Customer\|Seller)`, `Body`, `AttachmentMediaIdsJson`, `ReadByCustomerAtUtc`, `ReadBySellerAtUtc`, `CreatedAtUtc` | All attachments stored as private media (`FR-08`). |
| `DesignRevisions` | `RevisionId (PK)`, `RequestId (FK)`, `VersionNumber`, `Summary`, `MediaIdsJson`, `Status (Proposed\|Approved\|Superseded\|Declined)`, `ApprovedByCustomerId (nullable)`, `ApprovedAtUtc`, `CreatedBySellerId`, `CreatedAtUtc` | Unique `(RequestId, VersionNumber)`. Immutable after creation; new version marks prior `Proposed/Approved` as `Superseded` (`FR-09`). |
| `CustomQuotes` | `QuoteId (PK)`, `RequestId (FK)`, `DesignRevisionId (FK)`, `VersionNumber`, `Quantity`, `UnitPriceVnd`, `TotalMerchandiseVnd`, `DepositPercent`, `DepositAmountVnd`, `EstimatedLeadDays`, `EstimatedShippingFeeVnd`, `ShippingEstimateNote`, `ExpiresAtUtc`, `Status (Offered\|Accepted\|Expired\|Declined\|Superseded)`, `AcceptedAtUtc`, `CreatedAtUtc` | Unique `(RequestId, VersionNumber)`. Customer may only accept when `DesignRevision.Status == Approved` AND `ExpiresAtUtc > NOW()`. `EstimatedShippingFeeVnd` is explicitly flagged as estimate (`Q04`, `A01`). |
| `CommercializationConsents` | `ConsentId (PK)`, `RequestId (FK)`, `CustomerId (FK)`, `ConsentVersion`, `AllowedScope (PublicProductListing\|ShowcaseGallery)`, `Status (Requested\|Granted\|Declined\|Withdrawn)`, `RespondedAtUtc`, `DerivedProductId (FK nullable)` | Independent of order fulfillment (`B06`, `FR-11`). Withdrawal blocks new publication and flags existing listing for Seller review. |

### 2.5 Cart, Checkout Quote, Orders & Monetary Ledger (`FR-12`–`FR-15`, `FR-23`, `A01`, `A02`, `A05`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `Carts` & `CartItems` | `CartId (PK)`, `CustomerId (FK nullable)`, `GuestTokenHash (nullable)`, `ExpiresAtUtc`; `CartItemId (PK)`, `CartId (FK)`, `ItemKind (CatalogInStock\|CatalogBackorder\|AcceptedCustomQuote)`, `VariantId (FK nullable)`, `CustomQuoteId (FK nullable)`, `Quantity` | Unique `(CartId, CustomQuoteId)` where not null. Guest cart merges on login with full server revalidation (`B10`, `FR-12`). |
| `CheckoutQuotes` | `CheckoutQuoteId (PK)`, `CustomerId (FK)`, `AddressId (FK)`, `ShippingMode (Combined\|Split)`, `VoucherCode (nullable)`, `ParcelPlanJson (parcels, weight/dims, GHN response, serviceId)`, `PaymentPlanJson (fixed vs pending obligations, COD eligibility)`, `MerchandiseGrossVnd`, `DiscountVnd`, `EstimatedOrFixedShippingVnd`, `ShippingFeeType (FixedCatalog\|EstimatedCustomPendingQ04\|Mixed)`, `RequiredDepositNowVnd`, `ExpiresAtUtc (default +15m)`, `Status (Active\|Consumed\|Expired)` | Server-generated immutable quote snapshot; browser totals are NEVER trusted (`FR-13`, `A01`, `A03`). |
| `Orders` | `OrderId (PK)`, `OrderCode (UNIQUE)`, `CustomerId (FK)`, `DerivedSummaryStatus`, `ShippingMode (Combined\|Split)`, `ShippingAddressSnapshotJson (immutable)`, `PickupAddressSnapshotJson (immutable)`, `PolicySnapshotsJson (immutable)`, `MerchandiseGrossVnd`, `MerchandiseDiscountVnd`, `CustomerShippingChargeVnd`, `ShippingDiscountVnd`, `CustomShippingAdjustmentVnd (default 0)`, `OrderTotalVnd`, `CreatedAtUtc`, `CompletedAtUtc` | Immutable financial & address snapshots (`FR-13`, `FR-37`). `OrderTotalVnd = MerchandiseGrossVnd - MerchandiseDiscountVnd + CustomerShippingChargeVnd + CustomShippingAdjustmentVnd - ShippingDiscountVnd`. |
| `OrderItems` | `OrderItemId (PK)`, `OrderId (FK)`, `ItemKind (InStock\|Backorder\|Custom)`, `VariantId (FK nullable)`, `CustomRequestId (FK nullable)`, `CustomDesignRevisionId (FK nullable)`, `CustomQuoteId (FK nullable)`, `TitleSnapshot`, `SkuSnapshot`, `Quantity`, `UnitPriceVnd`, `LineGrossVnd`, `AllocatedDiscountVnd`, `LineNetVnd`, `RequiredDepositVnd`, `CodEligibleSnapshot (BOOL)`, `PromisedReadyByUtc (nullable)`, `FulfillmentStatus`, `FinishedProofMediaIdsJson`, `FinishedApprovedAtUtc`, `ReminderCount`, `EscalatedAtUtc` | `SUM(AllocatedDiscountVnd) == Orders.MerchandiseDiscountVnd` via deterministic largest-remainder allocation (`docs/03 §4`). Custom items require `FinishedApprovedAtUtc != NULL` before dispatch (`B05`, `Q10`). |
| `PaymentObligations` | `ObligationId (PK)`, `OrderId (FK)`, `OrderItemId (FK nullable)`, `ObligationType (Deposit\|OnlineBalance\|CodBalance\|CustomShippingAdjustment)`, `DueTrigger (Checkout\|BeforeProduction\|BeforeDispatch\|OnDelivery)`, `AmountVnd (BIGINT > 0)`, `AllocatedVnd (BIGINT >= 0)`, `Status (Pending\|PartiallySatisfied\|Satisfied\|Expired\|Exception\|Cancelled)`, `PaymentReference (UNIQUE)`, `ExpiresAtUtc (nullable)`, `VersionNumber` | Explicit separation of fixed vs pending obligations (`A01`, `A02`). `CustomShippingAdjustment` created only after customer explicitly approves Q04 increase. |
| `PaymentTransactions` | `TransactionId (PK)`, `Provider (SePay\|ManualCash\|OtherAdapter)`, `ProviderTransactionId (UNIQUE per Provider)`, `AccountNumberSnapshot`, `Direction (In\|Out)`, `AmountVnd`, `PaymentReferenceRaw`, `RawPayloadJson`, `IsSimulated (BOOL)`, `ReconciliationStatus (Matched\|Unmatched\|Duplicate\|Overpaid\|Resolved)`, `ReceivedAtUtc` | Unique `(Provider, ProviderTransactionId)` guarantees webhook idempotency (`FR-15`). `IsSimulated = true` strictly blocked in `Production` environment. |
| `PaymentAllocations` | `AllocationId (PK)`, `TransactionId (FK)`, `ObligationId (FK)`, `OrderId (FK)`, `AllocatedAmountVnd (>0)`, `ExcessAmountVnd (>=0)`, `AllocatedByUserId (nullable)`, `CreatedAtUtc` | Append-only financial ledger. `SUM(AllocatedAmountVnd)` per obligation drives `Obligation.Status`. Overpayments stay in `ExcessAmountVnd` for refund/reconciliation review (`FR-15`). |

### 2.6 Shipments, COD, Carrier Variance & After-Sales (`FR-17`–`FR-23`, `A03`, `A04`, `A05`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `Shipments` | `ShipmentId (PK)`, `OrderId (FK)`, `CarrierType (GHN\|ManualCarrier)`, `CarrierName`, `TrackingCode`, `IdempotencyKey (UNIQUE)`, `CanonicalStatus`, `RawCarrierStatus`, `ParcelWeightGrams`, `ParcelDimsJson`, `CustomerShippingAllocatedVnd`, `ActualCarrierCostVnd (nullable)`, `SellerShippingVarianceVnd (nullable = CustomerShippingAllocatedVnd - ActualCarrierCostVnd)`, `CodExpectedVnd (BIGINT >= 0)`, `ManualDeliveryProofJson`, `CustomerReceiptConfirmedAtUtc`, `SellerReceiptVerifiedAtUtc`, `CreatedAtUtc`, `DeliveredAtUtc` | `Q08`: `ActualCarrierCostVnd` & `SellerShippingVarianceVnd` are Seller-side accounting records; never mutate `Orders.CustomerShippingChargeVnd`. `Q09`: conflicting Customer vs Seller receipt confirmation creates `AfterSalesCase`. |
| `ShipmentItems` | `ShipmentItemId (PK)`, `ShipmentId (FK)`, `OrderItemId (FK)`, `Quantity (INT > 0)` | `SUM(Quantity)` across non-cancelled shipments per `OrderItemId` `<= OrderItem.Quantity`. |
| `ShipmentEvents` | `EventId (PK)`, `ShipmentId (FK)`, `ProviderEventId (nullable)`, `CanonicalStatus`, `RawStatus`, `Source (Webhook\|Polling\|SellerManual\|CustomerManual)`, `EventOccurredAtUtc`, `ReceivedAtUtc`, `PayloadJson` | Unique `(ShipmentId, ProviderEventId)` where not null. Append-only timeline (`FR-19`). |
| `CodCollections` & `CodRemittances` | `CodCollectionId (PK)`, `ShipmentId (FK, UNIQUE)`, `ExpectedVnd`, `CollectedVnd`, `CollectionStatus`, `EvidenceSource`, `CollectedAtUtc`; `RemittanceId (PK)`, `CodCollectionId (FK)`, `RemittedVnd`, `BankRef`, `SettlementStatus`, `ReconciledAtUtc` | Separates customer COD satisfaction (`Q05` completion gate) from carrier bank remittance (`FR-20`). |
| `AfterSalesCases` | `CaseId (PK)`, `OrderId (FK)`, `OrderItemId (FK nullable)`, `CaseType (Cancellation\|Return\|Complaint\|DeliveryDispute\|DeadlineDelay)`, `OpenedByUserId`, `Reason`, `EvidenceMediaIdsJson`, `Status (Open\|UnderReview\|Approved\|Rejected\|Executing\|Resolved\|Disputed)`, `ReturnReceivedAtUtc`, `InspectionOutcome (Restockable\|Damaged\|NA)`, `ResolutionSummary`, `CreatedAtUtc` | Restocking allowed ONLY when `ReturnReceivedAtUtc != NULL` AND `InspectionOutcome == Restockable` (`A05`, `FR-22`). |
| `RefundRecords` | `RefundId (PK)`, `OrderId (FK)`, `CaseId (FK nullable)`, `IdempotencyKey (UNIQUE)`, `ApprovedAmountVnd (>0)`, `ExecutionMode (ProviderAuto\|ManualBankTransfer)`, `Status (Requested\|Approved\|Processing\|SentUnverified\|Reconciled\|Failed)`, `ProviderRefundId`, `ManualBankRef`, `EvidenceMediaId`, `ApprovedBySellerId`, `ReconciledAtUtc` | Server enforces `SUM(ApprovedAmountVnd where Status not in (Failed)) <= VerifiedNetPaidVnd` (`FR-23`, `A05`). |

### 2.7 Reviews, Loyalty, Vouchers, Notifications & Audit (`FR-24`, `FR-25`, `FR-28`, `A11`, `A13`)

| Table | Key Columns & Types | Constraints & Invariants |
|---|---|---|
| `ProductReviews` | `ReviewId (PK)`, `OrderItemId (FK, UNIQUE)`, `ProductId (FK)`, `CustomerId (FK)`, `Rating (1..5)`, `Body`, `MediaIdsJson`, `IsAnonymousDisplay (BOOL)`, `CustomImagePublicConsent (BOOL)`, `ModerationStatus (Visible\|Hidden\|Reported)`, `SellerReplyBody`, `SellerRepliedAtUtc`, `EditCount (<= 1)`, `CreatedAtUtc` | Verified purchase only (`OrderItem.FulfillmentStatus == Delivered`). Custom item photos hidden publicly unless `CustomImagePublicConsent == true` (`A11`). |
| `MembershipTiers` & `MembershipSnapshots` | `TierId (PK)`, `Code (Bronze\|Silver\|Gold\|Platinum)`, `MinMonthlyNetSpendVnd`, `BenefitsJson`, `IsEnabled`; `SnapshotId (PK)`, `CustomerId (FK)`, `AssessmentMonth (YYYY-MM)`, `QualifyingNetSpendVnd`, `AssignedTierCode`, `ComputedAtUtc` | Unique `(CustomerId, AssessmentMonth)`. Evaluated on 1st of month in `Asia/Ho_Chi_Minh` from prior month completed net spend (`B12`, `A13`). |
| `Vouchers`, `VoucherGrants`, `VoucherRedemptions` | `VoucherId (PK)`, `Code (UNIQUE)`, `DiscountType (FixedVnd\|Percent)`, `DiscountValue`, `MaxDiscountVnd`, `MinOrderVnd`, `Stackable (BOOL, default false)`, `ValidFromUtc`, `ValidToUtc`, `TotalUsageCap`, `PerCustomerCap`; `VoucherGrants (UNIQUE (VoucherId, CustomerId, CampaignPeriodKey))`; `VoucherRedemptions (UNIQUE (GrantId, OrderId))` | Atomic reserve/redeem/release prevents duplicate grant or double spend (`A13`). |
| `Notifications` & `OutboxMessages` | `NotificationId (PK)`, `RecipientUserId (FK)`, `Category`, `Title`, `Body`, `DeepLinkUrl`, `IsRead`, `CreatedAtUtc`; `OutboxMessages (Id, EventType, PayloadJson, Status, RetryCount, NextAttemptAtUtc)` | Deep links verified against `RecipientUserId`; outbox guarantees post-commit delivery (`FR-28`). |
| `AuditEvents` | `AuditEventId (PK)`, `EntityType`, `EntityId`, `Action`, `ActorUserId`, `ActorRole`, `CorrelationId`, `BeforeJson (redacted)`, `AfterJson (redacted)`, `CreatedAtUtc` | Append-only, secrets stripped before persistence (`NFR-05`). |

---

## 3. Data Lifecycle & Retention Policy (`NFR-07`)

- **Immutable Financial & Order History:** `Orders`, `OrderItems`, `PaymentTransactions`, `PaymentAllocations`, `Shipments`, `RefundRecords`, `AuditEvents` are **never hard-deleted**. Customer account deletion/anonymization masks PII (`DisplayName`, `ContactPhone`, `StreetDetail`) only after all open orders/cases/refunds close and statutory retention windows pass (`O06`).
- **Abandoned Holds & Quotes:** Background worker expires `CheckoutQuotes` (default 15 min) and `StockReservations` (`Held` past `ExpiresAtUtc`) every 60 seconds; `Carts` for guests purge after 30 days of inactivity.
- **Private Media:** Stored outside `wwwroot` (object storage or private disk root), referenced by `MediaId` GUID, served only via authorized streaming endpoint `/api/media/{mediaId}` after ownership/role verification (`FR-02`, `NFR-05`).

---

## 4. Prerequisite Error Contract (`FR-35`, `A08`)

Every state-changing endpoint enforces prerequisites server-side and returns HTTP `422 Unprocessable Entity` (or `409 Conflict` for stale versions/capacity) with a uniform machine-readable payload:

```json
{
  "errorCode": "PREREQUISITE_MISSING",
  "correlationId": "01J...",
  "messageKey": "errors.checkout.prerequisites_missing",
  "missingPrerequisites": [
    {
      "code": "ADDRESS_REQUIRED",
      "field": "shippingAddressId",
      "owner": "Customer",
      "remediationRoute": "/account/addresses/new?returnUrl=%2Fcheckout",
      "message": "Please add a Vietnam delivery address before calculating shipping."
    }
  ]
}
```

Standard prerequisite codes: `ADDRESS_REQUIRED`, `ADDRESS_MAPPING_REQUIRED`, `RECIPIENT_PHONE_REQUIRED`, `SHIPPING_NOT_READY`, `PAYMENT_NOT_READY`, `VARIANT_SHIPPING_INCOMPLETE`, `POLICY_NOT_PUBLISHED`, `QUOTE_EXPIRED`, `DESIGN_APPROVAL_STALE`, `DEPOSIT_NOT_VERIFIED`, `CAPACITY_EXCEEDED`, `COD_NOT_ELIGIBLE`.

---

## 5. REST & Command API Contract Summary

*(All mutations require CSRF antiforgery token for cookie sessions; webhooks use provider signature verification. `Idempotency-Key` header required on order submit, shipment create, and refund execution.)*

### Public & Storefront (`[AllowAnonymous]`)
- `GET /api/store/public-config` — brand name, logo, public contact, social links, active languages, store pause flags (zero secrets).
- `GET /api/catalog/products?occasion=&q=&availability=&sort=&page=&lang=` — paginated published products with availability badges.
- `GET /api/catalog/products/{slug}?lang=` — product details, variants, lead time, reviews summary.
- `GET /api/localities/provinces` & `GET /api/localities/provinces/{provinceId}/wards?q=` — cached two-tier Vietnam locality search (`FR-37`).
- `GET /api/policies/{slug}?lang=` — active published policy version.
- `POST /api/ai/ask` *(feature-flagged, rate-limited)* — read-only FAQ/policy/catalog assistant (`FR-31`).

### Customer (`[Authorize(Roles = "Customer")]`, scoped by `CustomerId`)
- `GET/PUT /api/customer/profile` & `GET/POST/PUT/DELETE /api/customer/addresses` — onboarding & structured address book (`FR-34`, `FR-37`).
- `GET/POST/PATCH/DELETE /api/cart/items` & `POST /api/cart/merge` — mixed cart (`FR-12`).
- `POST /api/checkout/quote` — computes parcel plan, live GHN fee, payment modes, deposit breakdown; returns `CheckoutQuoteId` (`FR-13`, `FR-17`, `A01`–`A03`).
- `POST /api/checkout/orders` *(header `Idempotency-Key`)* — atomic transaction: revalidates quote/stock/capacity/voucher -> creates `Order`, `OrderItems`, `StockReservations(Committed)`, `PaymentObligations` (`FR-13`).
- `POST /api/orders/{orderId}/payments/intents` — generates unique payment reference/QR for an eligible `Pending` obligation (`FR-14`).
- `POST /api/orders/{orderId}/shipping-adjustments/{obligationId}/decision` — approve/decline Q04 custom shipping fee increase (`A01`).
- `POST /api/orders/{orderId}/shipments/{shipmentId}/confirm-receipt` — Q09 customer receipt confirmation for manual carriers.
- `GET/POST /api/custom-requests`, `POST /api/custom-requests/{id}/messages`, `POST /api/custom-requests/{id}/designs/{revId}/decision`, `POST /api/custom-requests/{id}/quotes/{quoteId}/decision`, `POST /api/custom-requests/{id}/finished-approval`, `POST /api/custom-requests/{id}/commercialization-consent` (`FR-07`–`FR-11`).
- `POST /api/orders/{orderId}/cases` — cancellation, return, complaint (`FR-22`).
- `POST/PUT /api/reviews` — verified purchase review (`FR-24`).
- `GET /api/customer/loyalty` & `GET /api/notifications` (`FR-25`, `FR-28`).

### Seller (`[Authorize(Policy = SellerOperations)]`)
- `GET/PUT /api/seller/store-settings` & `GET /api/seller/readiness` — brand, contact, commercial deposit/COD/capacity settings, readiness checklist (`FR-33`, `FR-36`).
- `POST /api/seller/integrations/{provider}/credentials`, `POST /api/seller/integrations/{provider}/test`, `POST /api/seller/integrations/{provider}/disconnect` — masked secret lifecycle (`FR-36`, `A10`).
- `CRUD /api/seller/products`, `/api/seller/variants/{id}/stock`, `/api/seller/shipping-profiles`, `/api/seller/occasions`, `/api/seller/cms` (`FR-03`–`FR-06`, `FR-16`, `FR-26`).
- `POST /api/seller/custom-requests/{id}/designs`, `/quotes`, `/finished-proof`, `/commercialization-request` (`FR-07`–`FR-11`).
- `POST /api/seller/orders/{orderId}/items/{itemId}/milestone`, `POST /api/seller/orders/{orderId}/deadline-proposal` (`Q06`), `POST /api/seller/orders/{orderId}/custom-shipping-finalize` (`Q04`).
- `POST /api/seller/orders/{orderId}/shipments` *(header `Idempotency-Key`)* — creates GHN or manual shipment (`FR-18`, `A03`, `A04`).
- `POST /api/seller/shipments/{id}/manual-delivery-evidence` (`Q09`) & `POST /api/seller/cod/{collectionId}/remittance` (`FR-20`).
- `POST /api/seller/payments/reconcile`, `POST /api/seller/cases/{caseId}/resolve`, `POST /api/seller/refunds/{refundId}/approve`, `/execute`, `/reconcile` (`FR-15`, `FR-22`, `FR-23`).
- `CRUD /api/seller/vouchers`, `PUT /api/seller/loyalty/config`, `POST /api/seller/reviews/{id}/reply` (`FR-24`, `FR-25`).

### Owner (`[Authorize(Policy = OwnerAdministration)]` — NO Seller commercial mutations!)
- `GET /api/owner/dashboard` — sales, traffic, cash receipts, outstanding COD, refunds, low-stock alerts (`FR-30`).
- `GET/POST /api/owner/seller-accounts`, `POST /api/owner/seller-accounts/{id}/lock`, `/unlock`, `/reset-invite` (`FR-01`, `B09`).
- `GET /api/owner/audit-events` & `GET /api/owner/system-health` (`FR-30`, `FR-32`).
- `POST /api/policies/{slug}/versions` *(Shared with Seller, strictly scoped by `PolicyDocument.AuthorityScope` — `A07`)*.

### External Webhooks (`[AllowAnonymous]`, signature-verified, idempotent)
- `POST /api/webhooks/payments/{provider}` — verifies HMAC/API key, persists raw event before `200 OK`, enqueues async allocation (`FR-14`, `FR-15`).
- `POST /api/webhooks/shipping/ghn` — verifies token/shop match, persists raw event, updates canonical shipment status, triggers Q05 auto-completion when eligible (`FR-19`, `FR-21`).
