using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Catalog, Occasions & Inventory ---
public sealed record CategoryDto(Guid Id, string Slug, string NameVi, string NameEn);
public sealed record OccasionDto(Guid Id, string Slug, string NameVi, string NameEn, int DisplayOrder);

public sealed record ProductVariantDto(
    Guid Id,
    string Sku,
    string NameVi,
    string NameEn,
    long PriceVnd,
    int AvailableStock,
    bool AllowBackorder,
    int RemainingBackorderCapacity,
    int EstimatedLeadTimeDays,
    ProductAvailabilityStatus AvailabilityStatus);

public sealed record ProductSummaryDto(
    Guid Id,
    string Slug,
    string NameVi,
    string NameEn,
    string CategorySlug,
    string? OccasionSlug,
    ProductKind Kind,
    bool IsPublished,
    string? PrimaryImageUrl,
    long MinPriceVnd,
    ProductAvailabilityStatus AvailabilityStatus);

public sealed record ProductDetailDto(
    Guid Id,
    string Slug,
    string NameVi,
    string NameEn,
    string DescriptionVi,
    string DescriptionEn,
    CategoryDto Category,
    OccasionDto? Occasion,
    ProductKind Kind,
    bool IsPublished,
    string? PrimaryImageUrl,
    IReadOnlyList<ProductVariantDto> Variants);

public sealed record CreateProductRequest(
    [Required, MaxLength(120)] string Slug,
    [Required, MaxLength(200)] string NameVi,
    [Required, MaxLength(200)] string NameEn,
    [Required] string DescriptionVi,
    [Required] string DescriptionEn,
    [Required] Guid CategoryId,
    Guid? OccasionId,
    ProductKind Kind,
    bool IsPublished,
    [Required, MinLength(1)] List<CreateProductVariantRequest> Variants);

public sealed record CreateProductVariantRequest(
    [Required, MaxLength(64)] string Sku,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    [Range(1_000, 100_000_000)] long PriceVnd,
    [Range(0, 10_000)] int OnHandQty,
    bool AllowBackorder,
    [Range(0, 1_000)] int BackorderCapacityLimit,
    [Range(1, 90)] int EstimatedLeadTimeDays,
    Guid? PackingProfileId);

public sealed record AdjustInventoryRequest(
    [Range(-10_000, 10_000)] int OnHandDelta,
    bool? AllowBackorder,
    [Range(0, 1_000)] int? BackorderCapacityLimit,
    [Range(1_000, 100_000_000)] long? PriceVnd,
    [Required, MaxLength(240)] string Reason);

// --- Custom Design Requests, Approvals & Quotations ---
public sealed record CreateCustomRequestDto(
    [Required, MaxLength(160)] string Title,
    [Required, MaxLength(2000)] string BriefDescription,
    [Range(10_000, 100_000_000)] long? TargetBudgetVnd,
    DateOnly? DesiredDate);

public sealed record SendCustomMessageRequest(
    [Required, MaxLength(2000)] string Body,
    Guid? AttachmentMediaId);

public sealed record ProposeDesignRevisionRequest(
    [Required, MaxLength(1000)] string Summary,
    Guid? PreviewMediaId);

public sealed record CreateCustomQuoteRequest(
    [Range(10_000, 100_000_000)] long ItemPriceVnd,
    [Range(0, 10_000_000)] long EstimatedShippingVnd,
    [Range(0, 100_000_000)] long DepositRequiredVnd,
    [Range(1, 90)] int EstimatedLeadTimeDays,
    [Range(1, 30)] int ValidDays = 7);

public sealed record SubmitFinishedProofRequest(
    [Required, MaxLength(1000)] string Notes,
    Guid? ProofMediaId);

public sealed record CommercializationConsentRequest(
    bool Granted,
    string? ScopeNotes);

public sealed record CustomDesignMessageDto(
    Guid Id,
    string SenderUserId,
    string SenderRole,
    string Body,
    Guid? AttachmentMediaId,
    DateTimeOffset SentAtUtc);

public sealed record CustomDesignRevisionDto(
    Guid Id,
    int VersionNumber,
    string Summary,
    Guid? PreviewMediaId,
    bool IsApprovedByCustomer,
    DateTimeOffset? ApprovedAtUtc);

public sealed record CustomQuoteDto(
    Guid Id,
    int VersionNumber,
    long ItemPriceVnd,
    long EstimatedShippingVnd,
    long DepositRequiredVnd,
    int EstimatedLeadTimeDays,
    DateTimeOffset ExpiresAtUtc,
    bool IsAcceptedByCustomer,
    DateTimeOffset? AcceptedAtUtc);

public sealed record FinishedProofDto(
    Guid Id,
    int VersionNumber,
    string Notes,
    Guid? ProofMediaId,
    bool IsApprovedByCustomer,
    DateTimeOffset? ApprovedAtUtc);

public sealed record CustomRequestDetailDto(
    Guid Id,
    string CustomerId,
    string Title,
    string BriefDescription,
    long? TargetBudgetVnd,
    DateOnly? DesiredDate,
    CustomRequestStatus Status,
    Guid? ConvertedOrderId,
    bool SellerRequestedCommercialization,
    bool? CustomerGrantedCommercialization,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<CustomDesignMessageDto> Messages,
    IReadOnlyList<CustomDesignRevisionDto> Revisions,
    IReadOnlyList<CustomQuoteDto> Quotes,
    IReadOnlyList<FinishedProofDto> Proofs);
