using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Cart & Checkout ---
public sealed record AddCartItemRequest(
    [Required] Guid VariantId,
    [Range(1, 100)] int Quantity);

public sealed record CartItemDto(
    Guid ItemId,
    Guid VariantId,
    string Sku,
    string ProductNameVi,
    string ProductNameEn,
    int Quantity,
    long UnitPriceVnd,
    long LineSubtotalVnd,
    ProductAvailabilityStatus AvailabilityStatus, int MaxAvailableQuantity = 100);

public sealed record CartDto(
    Guid CartId,
    IReadOnlyList<CartItemDto> Items,
    long SubtotalVnd,
    bool ContainsMixedAvailability);

public sealed record BuyNowItemInput(
    [Required] Guid VariantId,
    [Range(1, 100)] int Quantity);

public sealed record CheckoutPreviewRequest(
    [Required] Guid AddressId,
    DeliveryMode DeliveryMode = DeliveryMode.Combined,
    string? VoucherCode = null,
    bool PreferCodForRemainingBalance = false,
    Guid? AcceptedCustomRequestId = null,
    List<Guid>? SelectedCartItemIds = null,
    BuyNowItemInput? BuyNowItem = null,
    List<string>? VoucherCodes = null, Guid? AcceptedLargeQuantityRequestId = null, int? ExpectedLargeQuantityProposalVersion = null);

public sealed record CheckoutPreviewResponse(
    long SubtotalVnd,
    long VoucherDiscountVnd,
    long EstimatedShippingFeeVnd,
    long TotalAmountVnd,
    long ImmediateOnlinePaymentVnd,
    long CodBalanceVnd,
    bool HasEstimatedCustomShipping,
    string ShippingProviderName,
    bool IsShippingSimulated,
    DateTimeOffset ShippingQuoteExpiresAtUtc,
    long ShippingVoucherDiscountVnd = 0,
    IReadOnlyList<string>? AppliedVoucherCodes = null, long ConfirmedShippingFeeVnd = 0, long UnconfirmedShippingEstimateVnd = 0);

public sealed record SuggestedVoucherComboDto(
    IReadOnlyList<string> SuggestedVoucherCodes,
    long ProductDiscountVnd,
    long ShippingDiscountVnd,
    long TotalSavingsVnd);

public sealed record PlaceOrderRequest(
    [Required] Guid AddressId,
    DeliveryMode DeliveryMode = DeliveryMode.Combined,
    string? VoucherCode = null,
    bool PreferCodForRemainingBalance = false,
    Guid? AcceptedCustomRequestId = null,
    List<Guid>? SelectedCartItemIds = null,
    BuyNowItemInput? BuyNowItem = null,
    List<string>? VoucherCodes = null,
    [MaxLength(100)] string? IdempotencyKey = null, Guid? AcceptedLargeQuantityRequestId = null, int? ExpectedLargeQuantityProposalVersion = null);

public sealed record OrderItemDto(
    Guid Id,
    Guid? VariantId,
    Guid? CustomRequestId,
    string SkuSnapshot,
    string ProductNameSnapshot,
    bool IsBackorder,
    bool IsCustom,
    int Quantity,
    long UnitPriceVnd,
    long AllocatedDiscountVnd,
    long NetLineTotalVnd);

public sealed record PaymentObligationDto(
    Guid Id,
    ObligationType Type,
    ObligationStatus Status,
    int RevisionNumber,
    long AmountVnd,
    long PaidAmountVnd,
    bool IsEstimateOnly,
    string PaymentReference,
    string? QrCodePayload,
    DateTimeOffset? ExpiresAtUtc);

public sealed record PaymentInstructionsDto(
    Guid OrderId, Guid ObligationId, string ProviderName, bool IsSimulated, string PaymentReference,
    long AmountDueVnd, string QrCodePayload, DateTimeOffset? ExpiresAtUtc);

public sealed record ReportShipmentExceptionRequest(ShipmentStatus Status, [Required, MaxLength(120)] string EvidenceReference, [Required, MaxLength(500)] string Reason);

public sealed record ShipmentDto(
    Guid Id,
    string ShipmentGroupLabel,
    CarrierMode CarrierMode,
    string CarrierName,
    string? TrackingCode,
    ShipmentStatus Status,
    long AgreedCustomerFeeVnd,
    long? ActualCarrierFeeVnd,
    long? SellerVarianceVnd,
    long CodExpectedVnd,
    CodStatus CodStatus,
    bool CustomerConfirmedReceipt,
    DateTimeOffset? DispatchedAtUtc,
    DateTimeOffset? DeliveredAtUtc);

public sealed record OrderDetailDto(
    Guid Id,
    string OrderNumber,
    string CustomerId,
    OrderStatus Status,
    DeliveryMode DeliveryMode,
    bool HasCustomItems,
    bool HasBackorderItems,
    string RecipientName,
    string RecipientPhone,
    string FullAddressSnapshot,
    long SubtotalVnd,
    long VoucherDiscountVnd,
    string? AppliedVoucherCode,
    long AgreedShippingFeeVnd,
    long TotalAmountVnd,
    long PaidAmountVnd,
    long RefundedAmountVnd,
    long OutstandingAmountVnd,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<OrderItemDto> Items,
    IReadOnlyList<PaymentObligationDto> Obligations,
    IReadOnlyList<ShipmentDto> Shipments, Guid? LargeQuantityRequestId = null, int? LargeQuantityProposalVersion = null, int? AgreedBulkLeadTimeDays = null, long? UnconfirmedShippingEstimateVnd = null);

// --- Payments, SePay Webhook & Q04 Shipping Adjustment ---
public sealed record SePayWebhookPayload(
    [property: System.Text.Json.Serialization.JsonConverter(typeof(SePayTransactionIdConverter))] [Required, MaxLength(120)] string Id,
    [Required] string TransferType,
    [Range(1, 500_000_000)] long TransferAmount,
    [Required] string Content,
    string? Gateway,
    string? AccountNumber,
    string? TransactionDate = null,
    string? Code = null,
    string? ReferenceCode = null);

public sealed record WebhookProcessingResult(
    bool Accepted,
    bool DuplicateIgnored,
    string Status,
    Guid? MatchedOrderId,
    long AllocatedAmountVnd)
{
    // SePay additionally requires a success acknowledgement after durable processing.
    public bool Success => Accepted;
}

public sealed record ProposeCustomShippingAdjustmentRequest(
    [Range(1_000, 10_000_000)] long NewShippingFeeVnd,
    [Required, MaxLength(400)] string Reason);

// --- Shipping & COD ---
public sealed record DispatchShipmentRequest(
    CarrierMode CarrierMode = CarrierMode.Ghn,
    string? ManualCarrierName = null,
    string? ManualTrackingCode = null,
    long? ActualCarrierFeeVnd = null);

public sealed record RecordCodCollectionRequest(
    [Range(1, 100_000_000)] long CollectedAmountVnd,
    [Required, MaxLength(200)] string EvidenceReference);

public sealed record RecordCodRemittanceRequest(
    [Range(1, 100_000_000)] long RemittedAmountVnd,
    [Required, MaxLength(200)] string BankReference);

// --- After-Sales & Refunds ---
public sealed record OpenAfterSalesCaseRequest(
    [Required] Guid OrderId,
    AfterSalesType Type,
    [Required, MaxLength(1000)] string Reason, Guid? OrderItemId = null, [Range(1, 10000)] int? AffectedQty = null);

public sealed record ResolveAfterSalesCaseRequest(
    AfterSalesStatus NewStatus,
    bool InspectionPassed,
    bool RestoreStockIfEligible,
    string? ResolutionNotes);

public sealed record CreateRefundRequest(
    [Required] Guid OrderId,
    Guid? AfterSalesCaseId,
    [Required, MaxLength(100)] string IdempotencyKey,
    [Range(1, 500_000_000)] long AmountVnd,
    string ExecutionMode = "Manual");

public sealed record AfterSalesCaseDto(
    Guid Id,
    Guid OrderId,
    string OpenedByUserId,
    AfterSalesType Type,
    AfterSalesStatus Status,
    string Reason,
    bool InspectionPassed,
    bool StockRestored,
    string? ResolutionNotes,
    DateTimeOffset CreatedAtUtc, Guid? OrderItemId = null, int AffectedQty = 0, DateOnly? ProposedNewDeadline = null, bool? CustomerAcceptedDelay = null);

public sealed record RefundRecordDto(
    Guid Id,
    Guid OrderId,
    Guid? AfterSalesCaseId,
    string IdempotencyKey,
    long AmountVnd,
    RefundStatus Status,
    string ExecutionMode,
    string? ExternalReference,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExecutedAtUtc, int ExecutionAttempt = 1, string? LastFailureReason = null);

public sealed record ReportRefundExecutionFailureRequest(bool OutcomeUnknown, [Required, MaxLength(500), MinLength(1)] string EvidenceReason);
public sealed record ResolveUnknownRefundRequest(bool VerifiedNotExecuted, [Required, MaxLength(500), MinLength(1)] string EvidenceReason);

// --- Reviews ---
public sealed record CreateReviewRequest(
    [Required] Guid ProductId,
    [Required] Guid OrderId,
    [Range(1, 5)] int Rating,
    [Required, MaxLength(1500)] string Comment,
    bool IsAnonymous,
    bool AllowPublicCustomPhoto, List<Guid>? MediaIds = null);

public sealed record SellerReplyReviewRequest([Required, MaxLength(1000)] string Reply);
public sealed record ReportReviewRequest([Required, MaxLength(500)] string Reason);

public sealed record ProductReviewDto(
    Guid Id,
    Guid ProductId,
    Guid? OrderId,
    string AuthorDisplayName,
    bool IsAnonymous,
    int Rating,
    string Comment,
    string? SellerReply,
    DateTimeOffset? SellerRepliedAtUtc,
    DateTimeOffset CreatedAtUtc, IReadOnlyList<Guid>? MediaIds = null, string? SupplementComment = null, IReadOnlyList<Guid>? SupplementMediaIds = null);

public sealed record ReviewEligibleOrderDto(Guid OrderId, string OrderNumber, bool HasCustomItems);
public sealed record ManagedReviewDto(Guid Id, Guid ProductId, Guid OrderId, string ProductNameVi, int Rating, string Comment,
    string? SupplementComment, bool IsHidden, bool IsMediaHidden, string? ModerationReason, string? AppealNotes,
    bool AllowPublicCustomPhoto, string? SellerReply, DateTimeOffset CreatedAtUtc, IReadOnlyList<Guid> MediaIds,
    IReadOnlyList<Guid> SupplementMediaIds);

// --- Membership, Vouchers & Leaderboards ---
public sealed record CreateVoucherRequest(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(160)] string TitleVi,
    [Required, MaxLength(160)] string TitleEn,
    VoucherDiscountType DiscountType,
    [Range(1, 50_000_000)] long DiscountValue,
    long? MaxDiscountVnd,
    [Range(0, 100_000_000)] long MinOrderSubtotalVnd,
    [Range(1, 100_000)] int UsageLimit,
    string? RequiredTierCode,
    DateTimeOffset StartsAtUtc,
    DateTimeOffset ExpiresAtUtc,
    VoucherGroup Group = VoucherGroup.ProductPromotion,
    bool AllowCustomItems = false,
    [Range(1, 1000)] int PerCustomerLimit = 1,
    bool IsPrivate = false,
    string? AssignedCustomerId = null,
    string? IncompatibleWithGroupsCsv = null);

public sealed record VoucherDto(
    Guid Id,
    string Code,
    string TitleVi,
    string TitleEn,
    VoucherDiscountType DiscountType,
    long DiscountValue,
    long? MaxDiscountVnd,
    long MinOrderSubtotalVnd,
    int UsageLimit,
    int UsedCount,
    string? RequiredTierCode,
    bool IsActive,
    DateTimeOffset ExpiresAtUtc,
    VoucherGroup Group = VoucherGroup.ProductPromotion,
    bool AllowCustomItems = false,
    int PerCustomerLimit = 1,
    bool IsPrivate = false,
    string? IncompatibleWithGroupsCsv = null,
    DateTimeOffset? StartsAtUtc = null, string? AssignedCustomerId = null);

public sealed record MembershipSummaryDto(
    string CustomerId,
    string YearMonth,
    long QualifyingNetSpendVnd,
    string CurrentTierCode,
    string NextTierCode,
    long SpendNeededForNextTierVnd,
    bool TierAssessmentPending = false);

public sealed record LeaderboardEntryDto(
    int Rank,
    string MaskedCustomerName,
    long QualifyingSpendVnd,
    string TierCode);

// --- Notifications ---
public sealed record NotificationDto(
    Guid Id,
    string Category,
    string TitleVi,
    string TitleEn,
    string BodyVi,
    string BodyEn,
    string? ActionUrl,
    bool IsRead,
    DateTimeOffset CreatedAtUtc);

// --- Analytics & AI ---
public sealed record AnalyticsSummaryDto(
    int TotalOrders,
    int PendingPaymentOrders,
    int ActiveCustomRequests,
    long GrossOrderVolumeVnd,
    long VerifiedPaymentsVnd,
    long TotalRefundedVnd,
    long SellerShippingVarianceVnd,
    int LowStockVariantCount,
    int PendingCodShipmentsCount);

public sealed record AiSupportQueryRequest(
    [Required, MaxLength(600)] string Question,
    string Language = "vi",
    Guid? OrderId = null,
    bool ConsentToExternalAi = false,
    Guid? ProductId = null,
    [MaxLength(120)] string? FaqKey = null);

public sealed record AiSupportQueryResponse(
    bool Enabled,
    string ProviderName,
    bool IsSimulated,
    bool IsReadOnly,
    string Answer,
    IReadOnlyList<string> CitedSources);
