using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Domain.Entities;

public class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public class Occasion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class PackingProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int WeightGrams { get; set; }
    public int LengthCm { get; set; }
    public int WidthCm { get; set; }
    public int HeightCm { get; set; }
    public bool CanShareParcel { get; set; } = true;
}

public class RecipientGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ProductImage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public Guid? MediaId { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string AltTextVi { get; set; } = string.Empty;
    public string AltTextEn { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsCover { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class ProductOccasion
{
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public Guid OccasionId { get; set; }
    public Occasion Occasion { get; set; } = null!;
}

public class ProductRecipient
{
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public Guid RecipientGroupId { get; set; }
    public RecipientGroup RecipientGroup { get; set; } = null!;
}

public class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string DescriptionVi { get; set; } = string.Empty;
    public string DescriptionEn { get; set; } = string.Empty;
    public string NormalizedSearchText { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public Guid? OccasionId { get; set; }
    public Occasion? Occasion { get; set; }
    public ProductKind Kind { get; set; } = ProductKind.Stocked;
    public bool IsPublished { get; set; } = true;
    public bool IsDiscontinued { get; set; }
    public string? PrimaryImageUrl { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ProductVariant> Variants { get; set; } = new();
    public List<ProductImage> Images { get; set; } = new();
    public List<ProductOccasion> ProductOccasions { get; set; } = new();
    public List<ProductRecipient> ProductRecipients { get; set; } = new();
}

public class ProductVariant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public string Sku { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? ColorCode { get; set; }
    public string? ColorNameVi { get; set; }
    public string? ColorNameEn { get; set; }
    public string? SizeCode { get; set; }
    public string? SizeNameVi { get; set; }
    public string? SizeNameEn { get; set; }
    public long PriceVnd { get; set; }
    public int OnHandQty { get; set; }
    public int ReservedQty { get; set; }
    public int CommittedQty { get; set; }
    public bool AllowBackorder { get; set; }
    public int BackorderCapacityLimit { get; set; }
    public int BackorderUsedQty { get; set; }
    public int EstimatedLeadTimeDays { get; set; } = 3;
    public int LowStockThreshold { get; set; } = 3;
    public long AvailabilityEpisode { get; set; }
    public long LowStockEpisode { get; set; }
    public DepositCalculationMode? DepositModeOverride { get; set; }
    public int? DepositPercentOverride { get; set; }
    public long? DepositFixedVndOverride { get; set; }
    public Guid? PackingProfileId { get; set; }
    public PackingProfile? PackingProfile { get; set; }
    public bool IsActive { get; set; } = true;

    public int AvailableQty => Math.Max(0, OnHandQty - ReservedQty - CommittedQty);

    public ProductAvailabilityStatus ComputeAvailability()
    {
        if (Product?.Kind == ProductKind.CustomTemplate)
        {
            return ProductAvailabilityStatus.CustomDesign;
        }
        if (AvailableQty > 0)
        {
            return ProductAvailabilityStatus.InStock;
        }
        if (AllowBackorder && BackorderCapacityLimit - BackorderUsedQty > 0)
        {
            return ProductAvailabilityStatus.MadeToOrder;
        }
        return ProductAvailabilityStatus.Unavailable;
    }
}

public class InventoryMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VariantId { get; set; }
    public InventoryMovementType MovementType { get; set; }
    public int QuantityDelta { get; set; }
    public int OnHandAfter { get; set; }
    public int ReservedAfter { get; set; }
    public int BackorderUsedAfter { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string ActorUserId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class LargeQuantityRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public Guid VariantId { get; set; }
    public int RequestedQty { get; set; }
    public DateOnly? DesiredDate { get; set; }
    public string CustomerNotes { get; set; } = string.Empty;
    public int ProposalVersion { get; set; }
    public string Status { get; set; } = "Pending"; // Pending, Proposed, Accepted, Rejected, Cancelled
    public long? ProposedUnitPriceVnd { get; set; }
    public long? ProposedDepositVnd { get; set; }
    public int? ProposedLeadTimeDays { get; set; }
    public string? SellerNotes { get; set; }
    public Guid? ConvertedOrderId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class LargeQuantityProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequestId { get; set; }
    public int Version { get; set; }
    public int Quantity { get; set; }
    public long UnitPriceVnd { get; set; }
    public long DepositVnd { get; set; }
    public int LeadTimeDays { get; set; }
    public string? Notes { get; set; }
    public string Status { get; set; } = "Proposed";
    public DateTimeOffset ProposedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RespondedAtUtc { get; set; }
}

public class WishlistItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public Guid VariantId { get; set; }
    public bool NotifyInAppOnRestock { get; set; } = true;
    public bool NotifyEmailOnRestock { get; set; } = false;
    public string? LastNotifiedEpisodeKey { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class StockReservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid VariantId { get; set; }
    public int Quantity { get; set; }
    public bool IsBackorderAllocation { get; set; }
    public bool IsCommitted { get; set; }
    public bool IsDispatched { get; set; }
    public bool IsReleased { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomDesignRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public Guid? ReferenceProductId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BriefDescription { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public string? ReferenceMediaIdsJson { get; set; }
    public long? TargetBudgetVnd { get; set; }
    public DateOnly? DesiredDate { get; set; }
    public CustomRequestStatus Status { get; set; } = CustomRequestStatus.Submitted;
    public Guid? ConvertedOrderId { get; set; }
    // Immutable commitment clock and separately version-adjustable deadline, distinct from the customer's requested date.
    public DateTimeOffset? CommitmentSatisfiedAtUtc { get; set; }
    public DateTimeOffset? CommittedDeadlineUtc { get; set; }
    public DateTimeOffset? ProductionStartedAtUtc { get; set; }
    public bool PausedForAmendment { get; set; }
    public DateTimeOffset? CustomerLastReadAtUtc { get; set; }
    public DateTimeOffset? SellerLastReadAtUtc { get; set; }
    public int ReminderCount { get; set; }
    public DateTimeOffset? LastReminderSentAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<CustomDesignMessage> Messages { get; set; } = new();
    public List<CustomDesignRevision> Revisions { get; set; } = new();
    public List<CustomQuote> Quotes { get; set; } = new();
    public List<FinishedProductProof> Proofs { get; set; } = new();
    public List<CustomChangeProposal> Amendments { get; set; } = new();
    public CommercializationConsent? CommercializationConsent { get; set; }
}

public class CustomDesignMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public string SenderUserId { get; set; } = string.Empty;
    public string SenderRole { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public Guid? AttachmentMediaId { get; set; }
    public string? AttachmentMediaIdsJson { get; set; }
    public string? ClientMessageId { get; set; }
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomDesignRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public string Summary { get; set; } = string.Empty;
    public Guid? PreviewMediaId { get; set; }
    public string? PreviewMediaIdsJson { get; set; }
    public bool IsApprovedByCustomer { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset? ChangesRequestedAtUtc { get; set; }
    public string? ChangeRequestReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomQuote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public Guid? ApprovedDesignRevisionId { get; set; }
    public int VersionNumber { get; set; }
    public long ItemPriceVnd { get; set; }
    public long EstimatedShippingVnd { get; set; }
    public long DepositRequiredVnd { get; set; }
    public int EstimatedLeadTimeDays { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public bool IsAcceptedByCustomer { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset? ChangesRequestedAtUtc { get; set; }
    public string? ChangeRequestReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomChangeProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public string Summary { get; set; } = string.Empty;
    public long PriceDeltaVnd { get; set; }
    public long DepositDeltaVnd { get; set; }
    public int? NewLeadTimeDays { get; set; }
    public DateOnly? NewTargetDeadline { get; set; }
    public AmendmentProposalStatus Status { get; set; } = AmendmentProposalStatus.PendingCustomerApproval;
    public string ProposedBySellerId { get; set; } = string.Empty;
    public string? CustomerNotes { get; set; }
    public DateTimeOffset? RespondedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class SupportConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public SupportThreadStatus Status { get; set; } = SupportThreadStatus.Open;
    public DateTimeOffset? CustomerLastReadAtUtc { get; set; }
    public DateTimeOffset? SellerLastReadAtUtc { get; set; }
    public DateTimeOffset LastMessageAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<SupportMessage> Messages { get; set; } = new();
}

public class SupportMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public string SenderUserId { get; set; } = string.Empty;
    public string SenderRole { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? AttachmentMediaIdsJson { get; set; }
    public string? ClientMessageId { get; set; }
    public Guid? RelatedOrderId { get; set; }
    public Guid? RelatedCustomRequestId { get; set; }
    public Guid? RelatedAfterSalesCaseId { get; set; }
    public bool IsFromAiEscalation { get; set; }
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class FinishedProductProof
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public string Notes { get; set; } = string.Empty;
    public Guid? ProofMediaId { get; set; }
    public string? ProofMediaIdsJson { get; set; }
    public bool IsApprovedByCustomer { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset? ChangesRequestedAtUtc { get; set; }
    public string? ChangeRequestReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CommercializationConsent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public bool SellerRequested { get; set; }
    public bool? CustomerGranted { get; set; }
    public string? ScopeNotes { get; set; }
    public DateTimeOffset? RespondedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class PrivateMediaAsset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public MediaAccessScope Scope { get; set; }
    public string OwnerUserId { get; set; } = string.Empty;
    public Guid? RelatedEntityId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public string StorageKey { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
