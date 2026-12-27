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

public class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string DescriptionVi { get; set; } = string.Empty;
    public string DescriptionEn { get; set; } = string.Empty;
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
}

public class ProductVariant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public string Sku { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public long PriceVnd { get; set; }
    public int OnHandQty { get; set; }
    public int ReservedQty { get; set; }
    public bool AllowBackorder { get; set; }
    public int BackorderCapacityLimit { get; set; }
    public int BackorderUsedQty { get; set; }
    public int EstimatedLeadTimeDays { get; set; } = 3;
    public int LowStockThreshold { get; set; } = 3;
    public Guid? PackingProfileId { get; set; }
    public PackingProfile? PackingProfile { get; set; }
    public bool IsActive { get; set; } = true;

    public ProductAvailabilityStatus ComputeAvailability()
    {
        if (Product?.Kind == ProductKind.CustomTemplate)
        {
            return ProductAvailabilityStatus.CustomDesign;
        }
        if (OnHandQty - ReservedQty > 0)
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

public class StockReservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid VariantId { get; set; }
    public int Quantity { get; set; }
    public bool IsBackorderAllocation { get; set; }
    public bool IsCommitted { get; set; }
    public bool IsReleased { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomDesignRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string BriefDescription { get; set; } = string.Empty;
    public long? TargetBudgetVnd { get; set; }
    public DateOnly? DesiredDate { get; set; }
    public CustomRequestStatus Status { get; set; } = CustomRequestStatus.Submitted;
    public Guid? ConvertedOrderId { get; set; }
    public int ReminderCount { get; set; }
    public DateTimeOffset? LastReminderSentAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<CustomDesignMessage> Messages { get; set; } = new();
    public List<CustomDesignRevision> Revisions { get; set; } = new();
    public List<CustomQuote> Quotes { get; set; } = new();
    public List<FinishedProductProof> Proofs { get; set; } = new();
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
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomDesignRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public string Summary { get; set; } = string.Empty;
    public Guid? PreviewMediaId { get; set; }
    public bool IsApprovedByCustomer { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomQuote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public long ItemPriceVnd { get; set; }
    public long EstimatedShippingVnd { get; set; }
    public long DepositRequiredVnd { get; set; }
    public int EstimatedLeadTimeDays { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public bool IsAcceptedByCustomer { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class FinishedProductProof
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomRequestId { get; set; }
    public int VersionNumber { get; set; }
    public string Notes { get; set; } = string.Empty;
    public Guid? ProofMediaId { get; set; }
    public bool IsApprovedByCustomer { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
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
