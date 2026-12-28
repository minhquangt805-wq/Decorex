using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Pre-Handoff Address Amendments (C16 / P0 #3) ---
public sealed record CreateAddressAmendmentRequest(
    [Required, MaxLength(120)] string NewRecipientName,
    [Required, MaxLength(20)] string NewRecipientPhone,
    [Required] string NewProvinceCode,
    [Required] string NewWardCode,
    [Required, MaxLength(240)] string NewStreetLine,
    Guid? TargetShipmentId = null);

public sealed record ReviewAddressAmendmentRequest(
    bool Approve,
    [Range(-10_000_000, 10_000_000)] long ShippingFeeDeltaVnd = 0,
    [MaxLength(500)] string? SellerNotes = null);

public sealed record RespondAddressAmendmentRequest(bool Accept);

public sealed record AddressAmendmentDto(
    Guid Id,
    Guid OrderId,
    Guid? TargetShipmentId,
    int VersionNumber,
    IReadOnlyList<Guid> AffectedShipmentIds,
    string NewRecipientName,
    string NewRecipientPhone,
    string NewProvinceCode,
    string NewWardCode,
    string NewStreetLine,
    long ShippingFeeDeltaVnd,
    string Status,
    string? SellerNotes,
    DateTimeOffset? ReviewedAtUtc,
    DateTimeOffset? CustomerResponseDeadlineUtc,
    bool? CustomerAccepted,
    DateTimeOffset? CustomerRespondedAtUtc,
    Guid? DeltaObligationId,
    Guid? DecreaseRefundId,
    DateTimeOffset CreatedAtUtc);

// --- Manual Alternate Carrier Explicit Quote + Consent (P0 #3) ---
public sealed record ProposeManualCarrierQuoteRequest(
    [Required, MaxLength(120)] string CarrierName,
    [Range(1, 50_000_000)] long QuotedFeeVnd,
    [MaxLength(500)] string? Notes = null);

public sealed record RespondManualCarrierQuoteRequest(bool Accept, [Required] DateTimeOffset? ExpectedProposedAtUtc);

public sealed record ManualCarrierQuoteDto(
    Guid ShipmentId,
    Guid OrderId,
    string? CarrierName,
    long? QuotedFeeVnd,
    long PreviousAgreedFeeVnd,
    long FeeDeltaVnd,
    bool CustomerApproved,
    string? Notes,
    DateTimeOffset? ProposedAtUtc,
    DateTimeOffset? ApprovedAtUtc);

// --- Line+Qty Exchange Cases (C09 / C34 / C36-C37) ---
public sealed record OpenExchangeCaseRequest(
    [Required] Guid OrderId,
    [Required] Guid OrderItemId,
    [Range(1, 100)] int AffectedQty,
    FeeResponsibility FeeResponsibility,
    [Required, MaxLength(1000)] string Reason);

public sealed record ProposeExchangeQuoteRequest(
    [Required] Guid ReplacementVariantId,
    [Range(0, 50_000_000)] long SellerDiscountVnd,
    FeeResponsibility FeeResponsibility,
    [MaxLength(1000)] string? Notes = null);

public sealed record RespondExchangeQuoteRequest(bool Accept, [Range(1, int.MaxValue)] int ExpectedQuoteVersion);

public sealed record ExchangeQuoteHistoryItem(int Version, Guid ReplacementVariantId, long UnitPriceVnd, long SellerDiscountVnd, long PriceDeltaVnd, FeeResponsibility FeeResponsibility, DateTimeOffset ProposedAtUtc, bool? Accepted = null);

public sealed record ReceiveExchangeReturnRequest(
    bool InspectionPassed,
    bool RestoreStock,
    [MaxLength(1000)] string? InspectionNotes = null);

public sealed record ExchangeCaseDto(
    Guid Id,
    Guid OrderId,
    Guid? OrderItemId,
    int AffectedQty,
    AfterSalesStatus Status,
    FeeResponsibility FeeResponsibility,
    string Reason,
    long OldItemCreditVnd,
    Guid? ReplacementVariantId,
    long? ReplacementUnitPriceVnd,
    long SellerDiscountVnd,
    long PriceDeltaVnd,
    Guid? DeltaObligationId,
    bool? CustomerAcceptedExchangeQuote,
    bool InspectionPassed,
    DateTimeOffset? ReturnReceivedAtUtc,
    DateTimeOffset? ReplacementDispatchedAtUtc,
    DateTimeOffset CreatedAtUtc, int QuoteVersion = 0, IReadOnlyList<ExchangeQuoteHistoryItem>? QuoteHistory = null);

// --- Immutable Review Supplement (max 1 within 90 days) & Media-Only vs Full Moderation (C25 / C40) ---
public sealed record AddReviewSupplementRequest(
    [Required, MaxLength(2000)] string SupplementComment,
    List<Guid>? SupplementMediaIds = null);

public sealed record ModerateReviewRequest(
    bool HideEntireReview,
    bool HideMediaOnly,
    [Required, MaxLength(500)] string Reason, string? ReasonCode = null);

public sealed record AppealReviewModerationRequest(
    [Required, MaxLength(1000)] string AppealNotes);

public sealed record ReviewDetailExtendedDto(
    Guid Id,
    Guid ProductId,
    Guid OrderId,
    int Rating,
    string Comment,
    string? SupplementComment,
    DateTimeOffset? SupplementedAtUtc,
    bool IsHidden,
    bool IsMediaHidden,
    string? ModerationReason,
    string? AppealNotes,
    DateTimeOffset? AppealedAtUtc,
    DateTimeOffset CreatedAtUtc);
