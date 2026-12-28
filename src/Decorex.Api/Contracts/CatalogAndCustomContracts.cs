using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Catalog, Occasions, Recipients, Gallery, Stock Ledger & Wishlist ---
public sealed record CategoryDto(Guid Id, string Slug, string NameVi, string NameEn);
public sealed record OccasionDto(Guid Id, string Slug, string NameVi, string NameEn, int DisplayOrder);
public sealed record RecipientGroupDto(Guid Id, string Slug, string NameVi, string NameEn, int DisplayOrder);

public sealed record UpsertRecipientGroupRequest(
    [Required, MaxLength(100)] string Slug,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    int DisplayOrder = 0,
    bool IsActive = true);

public sealed record ProductImageDto(
    Guid Id,
    Guid? MediaId,
    string ImageUrl,
    string AltTextVi,
    string AltTextEn,
    int DisplayOrder,
    bool IsCover);

public sealed record ProductImageInput(
    Guid? MediaId,
    [Required, MaxLength(500)] string ImageUrl,
    [MaxLength(200)] string AltTextVi = "",
    [MaxLength(200)] string AltTextEn = "",
    int DisplayOrder = 0,
    bool IsCover = false);

public sealed record UpdateProductGalleryRequest(
    [Required] List<ProductImageInput> Images);

public sealed record UpdateProductTagsRequest(
    List<Guid>? OccasionIds = null,
    List<Guid>? RecipientGroupIds = null);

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
    ProductAvailabilityStatus AvailabilityStatus,
    string? ColorCode = null,
    string? ColorNameVi = null,
    string? ColorNameEn = null,
    string? SizeCode = null,
    string? SizeNameVi = null,
    string? SizeNameEn = null,
    DepositCalculationMode? DepositModeOverride = null,
    int? DepositPercentOverride = null,
    long? DepositFixedVndOverride = null);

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
    ProductAvailabilityStatus AvailabilityStatus,
    IReadOnlyList<string>? OccasionSlugs = null,
    IReadOnlyList<string>? RecipientSlugs = null);

// Public lifetime ranking of actual retained delivered catalog units. No order/customer records.
public sealed record BestSellerDto(int Rank, long SoldQuantity, ProductSummaryDto Product);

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
    IReadOnlyList<ProductVariantDto> Variants,
    IReadOnlyList<ProductImageDto>? Images = null,
    IReadOnlyList<OccasionDto>? Occasions = null,
    IReadOnlyList<RecipientGroupDto>? Recipients = null);

public sealed record FacetOptionDto(string Code, string NameVi, string NameEn, int ProductCount);

public sealed record CatalogFacetsDto(
    IReadOnlyList<FacetOptionDto> Categories,
    IReadOnlyList<FacetOptionDto> Occasions,
    IReadOnlyList<FacetOptionDto> Recipients,
    IReadOnlyList<FacetOptionDto> Colors,
    IReadOnlyList<FacetOptionDto> Sizes,
    IReadOnlyList<string> Availabilities,
    long MinPriceVnd,
    long MaxPriceVnd);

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
    [Required, MinLength(1)] List<CreateProductVariantRequest> Variants,
    List<Guid>? OccasionIds = null,
    List<Guid>? RecipientGroupIds = null);

public sealed record CreateProductVariantRequest(
    [Required, MaxLength(64)] string Sku,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    [Range(1_000, 100_000_000)] long PriceVnd,
    [Range(0, 10_000)] int OnHandQty,
    bool AllowBackorder,
    [Range(0, 1_000)] int BackorderCapacityLimit,
    [Range(1, 90)] int EstimatedLeadTimeDays,
    Guid? PackingProfileId,
    string? ColorCode = null,
    string? ColorNameVi = null,
    string? ColorNameEn = null,
    string? SizeCode = null,
    string? SizeNameVi = null,
    string? SizeNameEn = null,
    DepositCalculationMode? DepositModeOverride = null,
    [Range(0, 100)] int? DepositPercentOverride = null,
    [Range(0, 50_000_000)] long? DepositFixedVndOverride = null);

// Seller-only catalog variant management. Physical inventory is modified via the ledger endpoint.
public sealed record VariantManagementDto(
    ProductVariantDto Variant, bool IsActive, int OnHandQty, int ReservedQty, int CommittedQty,
    int BackorderUsedQty, int BackorderCapacityLimit, int LowStockThreshold, Guid? PackingProfileId, string StateFingerprint);
public sealed record UpdateVariantManagementRequest(
    [Required, StringLength(64, MinimumLength = 64)] string ExpectedFingerprint,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    [Range(1_000,100_000_000)] long PriceVnd,
    bool AllowBackorder,
    [Range(0,1_000)] int BackorderCapacityLimit,
    [Range(1,90)] int EstimatedLeadTimeDays,
    [Range(0,10_000)] int LowStockThreshold,
    Guid? PackingProfileId,
    bool IsActive,
    [MaxLength(64)] string? ColorCode = null,
    [MaxLength(120)] string? ColorNameVi = null,
    [MaxLength(120)] string? ColorNameEn = null,
    [MaxLength(64)] string? SizeCode = null,
    [MaxLength(120)] string? SizeNameVi = null,
    [MaxLength(120)] string? SizeNameEn = null,
    DepositCalculationMode? DepositModeOverride = null,
    [Range(0,100)] int? DepositPercentOverride = null,
    [Range(0,50_000_000)] long? DepositFixedVndOverride = null);

public sealed record AdjustInventoryRequest(
    [Range(-10_000, 10_000)] int OnHandDelta,
    bool? AllowBackorder,
    [Range(0, 1_000)] int? BackorderCapacityLimit,
    [Range(1_000, 100_000_000)] long? PriceVnd,
    [Required, MaxLength(240)] string Reason);

public sealed record InventoryMovementDto(
    Guid Id,
    Guid VariantId,
    InventoryMovementType MovementType,
    int QuantityDelta,
    int OnHandAfter,
    int ReservedAfter,
    int BackorderUsedAfter,
    string? ReferenceType,
    string? ReferenceId,
    string Reason,
    string ActorUserId,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateLargeQuantityRequest(
    [Required] Guid VariantId,
    [Range(1, 10_000)] int RequestedQty,
    DateOnly? DesiredDate,
    [Required, MaxLength(1000)] string CustomerNotes);

public sealed record ProposeLargeQuantityRequest(
    [Range(1_000, 100_000_000)] long ProposedUnitPriceVnd,
    [Range(0, 100_000_000)] long ProposedDepositVnd,
    [Range(1, 180)] int ProposedLeadTimeDays,
    [MaxLength(1000)] string? SellerNotes);

public sealed record RespondLargeQuantityRequest(bool Accept, [Range(1, int.MaxValue)] int ExpectedProposalVersion);

public sealed record LargeQuantityRequestDto(
    Guid Id,
    string CustomerId,
    Guid VariantId,
    string VariantSku,
    int RequestedQty,
    DateOnly? DesiredDate,
    string CustomerNotes,
    string Status,
    long? ProposedUnitPriceVnd,
    long? ProposedDepositVnd,
    int? ProposedLeadTimeDays,
    string? SellerNotes,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc, int ProposalVersion = 0, Guid? ConvertedOrderId = null);

public sealed record LargeQuantityProposalDto(Guid Id, int Version, int Quantity, long UnitPriceVnd, long DepositVnd, int LeadTimeDays,
    string? Notes, string Status, DateTimeOffset ProposedAtUtc, DateTimeOffset? RespondedAtUtc);

public sealed record UpsertWishlistItemRequest(
    [Required] Guid VariantId,
    bool NotifyInAppOnRestock = true,
    bool NotifyEmailOnRestock = false);

public sealed record WishlistItemDto(
    Guid Id,
    Guid VariantId,
    Guid ProductId,
    string ProductSlug,
    string ProductNameVi,
    string ProductNameEn,
    string VariantSku,
    string VariantNameVi,
    string VariantNameEn,
    long PriceVnd,
    ProductAvailabilityStatus AvailabilityStatus,
    bool NotifyInAppOnRestock,
    bool NotifyEmailOnRestock,
    DateTimeOffset CreatedAtUtc);

// --- Custom Design Requests, Approvals & Quotations ---
public sealed record CreateCustomRequestDto(
    [Required, MaxLength(160)] string Title,
    [Required, MaxLength(2000)] string BriefDescription,
    [Range(10_000, 100_000_000)] long? TargetBudgetVnd,
    DateOnly? DesiredDate,
    Guid? ReferenceProductId = null,
    [Range(1, 500)] int Quantity = 1,
    List<Guid>? ReferenceMediaIds = null);

public sealed record SendCustomMessageRequest(
    [Required, MaxLength(2000)] string Body,
    Guid? AttachmentMediaId,
    [MaxLength(100)] string? ClientMessageId = null,
    List<Guid>? AttachmentMediaIds = null);

public sealed record ProposeDesignRevisionRequest(
    [Required, MaxLength(1000)] string Summary,
    Guid? PreviewMediaId,
    List<Guid>? PreviewMediaIds = null);

public sealed record CreateCustomQuoteRequest(
    [Range(10_000, 100_000_000)] long ItemPriceVnd,
    [Range(0, 10_000_000)] long EstimatedShippingVnd,
    [Range(0, 100_000_000)] long DepositRequiredVnd,
    [Range(1, 90)] int EstimatedLeadTimeDays,
    [Range(1, 30)] int ValidDays = 7);

public sealed record SubmitFinishedProofRequest(
    [Required, MaxLength(1000)] string Notes,
    Guid? ProofMediaId,
    List<Guid>? ProofMediaIds = null);

public sealed record CommercializationConsentRequest(
    bool Granted,
    string? ScopeNotes);

public sealed record CustomDesignMessageDto(
    Guid Id,
    string SenderUserId,
    string SenderRole,
    string Body,
    Guid? AttachmentMediaId,
    DateTimeOffset SentAtUtc,
    IReadOnlyList<Guid>? AttachmentMediaIds = null);

public sealed record CustomDesignMessagePageDto(
    IReadOnlyList<CustomDesignMessageDto> Messages,
    bool HasMore,
    DateTimeOffset? NextBeforeUtc);

public sealed record RequestCustomVersionChanges([Required, MaxLength(1000), MinLength(1)] string Reason);

public sealed record CustomDesignRevisionDto(
    Guid Id,
    int VersionNumber,
    string Summary,
    Guid? PreviewMediaId,
    bool IsApprovedByCustomer,
    DateTimeOffset? ApprovedAtUtc,
    IReadOnlyList<Guid>? PreviewMediaIds = null,
    DateTimeOffset? ChangesRequestedAtUtc = null,
    string? ChangeRequestReason = null);

public sealed record CustomQuoteDto(
    Guid Id,
    int VersionNumber,
    long ItemPriceVnd,
    long EstimatedShippingVnd,
    long DepositRequiredVnd,
    int EstimatedLeadTimeDays,
    DateTimeOffset ExpiresAtUtc,
    bool IsAcceptedByCustomer,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset? ChangesRequestedAtUtc = null,
    string? ChangeRequestReason = null);

public sealed record FinishedProofDto(
    Guid Id,
    int VersionNumber,
    string Notes,
    Guid? ProofMediaId,
    bool IsApprovedByCustomer,
    DateTimeOffset? ApprovedAtUtc,
    IReadOnlyList<Guid>? ProofMediaIds = null,
    DateTimeOffset? ChangesRequestedAtUtc = null,
    string? ChangeRequestReason = null);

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
    IReadOnlyList<FinishedProofDto> Proofs,
    int Quantity = 1,
    IReadOnlyList<Guid>? ReferenceMediaIds = null,
    DateTimeOffset? CommitmentSatisfiedAtUtc = null,
    DateTimeOffset? CommittedDeadlineUtc = null);
