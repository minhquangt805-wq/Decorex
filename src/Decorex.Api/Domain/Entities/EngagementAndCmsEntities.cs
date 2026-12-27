using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Domain.Entities;

public class ProductReview
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Guid OrderId { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public int Rating { get; set; }
    public string Comment { get; set; } = string.Empty;
    public bool IsAnonymous { get; set; }
    public bool AllowPublicCustomPhoto { get; set; }
    public string? SellerReply { get; set; }
    public DateTimeOffset? SellerRepliedAtUtc { get; set; }
    public bool IsHidden { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class ReviewReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReviewId { get; set; }
    public string ReportedByUserId { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public bool Resolved { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class MembershipTierRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public long MinMonthlySpendVnd { get; set; }
    public int DisplayOrder { get; set; }
}

public class MembershipSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public string YearMonth { get; set; } = string.Empty;
    public long QualifyingNetSpendVnd { get; set; }
    public string TierCode { get; set; } = "BRONZE";
    public DateTimeOffset CalculatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class Voucher
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public VoucherDiscountType DiscountType { get; set; } = VoucherDiscountType.FixedVnd;
    public long DiscountValue { get; set; }
    public long? MaxDiscountVnd { get; set; }
    public long MinOrderSubtotalVnd { get; set; }
    public int UsageLimit { get; set; } = 100;
    public int UsedCount { get; set; }
    public string? RequiredTierCode { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset StartsAtUtc { get; set; } = DateTimeOffset.UtcNow.AddDays(-1);
    public DateTimeOffset ExpiresAtUtc { get; set; } = DateTimeOffset.UtcNow.AddDays(30);
}

public class VoucherRedemption
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VoucherId { get; set; }
    public Guid OrderId { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public long DiscountAppliedVnd { get; set; }
    public DateTimeOffset RedeemedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string RecipientUserId { get; set; } = string.Empty;
    public string Category { get; set; } = "System";
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string BodyVi { get; set; } = string.Empty;
    public string BodyEn { get; set; } = string.Empty;
    public string? ActionUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public bool Dispatched { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DispatchedAtUtc { get; set; }
}

public class CmsBlock
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Key { get; set; } = string.Empty;
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string BodyVi { get; set; } = string.Empty;
    public string BodyEn { get; set; } = string.Empty;
    public bool IsPublished { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }
}

public class PolicyDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public PolicyAuthorityScope AuthorityScope { get; set; } = PolicyAuthorityScope.SharedSitePolicy;
    public int CurrentVersionNumber { get; set; } = 1;
    public List<PolicyVersion> Versions { get; set; } = new();
}

public class PolicyVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PolicyDocumentId { get; set; }
    public int VersionNumber { get; set; }
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string ContentVi { get; set; } = string.Empty;
    public string ContentEn { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public string EditedByUserId { get; set; } = string.Empty;
    public string EditedByRole { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
