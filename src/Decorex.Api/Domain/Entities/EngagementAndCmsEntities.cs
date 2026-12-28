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
    public string? MediaIdsJson { get; set; }
    public string? SupplementComment { get; set; }
    public string? SupplementMediaIdsJson { get; set; }
    public DateTimeOffset? SupplementedAtUtc { get; set; }
    public bool IsAnonymous { get; set; }
    public bool AllowPublicCustomPhoto { get; set; }
    public string? SellerReply { get; set; }
    public DateTimeOffset? SellerRepliedAtUtc { get; set; }
    public bool IsHidden { get; set; }
    public bool IsMediaHidden { get; set; }
    public string? ModerationReason { get; set; }
    public string? AppealNotes { get; set; }
    public DateTimeOffset? AppealedAtUtc { get; set; }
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

public class SpendLedgerEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public Guid? OrderId { get; set; }
    public Guid? RefundRecordId { get; set; }
    public long SignedAmountVnd { get; set; } // Positive for completed merchandise (excl. shipping), negative for refunds
    public string PeriodWeekKey { get; set; } = string.Empty; // VN TZ ISO week e.g. 2026-W52
    public string PeriodMonthKey { get; set; } = string.Empty; // VN TZ yyyy-MM
    public string Reason { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
    // Null only for legacy rows whose recorded time is unknown; new events always set it.
    public DateTimeOffset? RecordedAtUtc { get; set; }
}

public class LeaderboardRewardRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LeaderboardPeriodType PeriodType { get; set; }
    public int RankPosition { get; set; }
    public VoucherDiscountType DiscountType { get; set; } = VoucherDiscountType.FixedVnd;
    public long DiscountValue { get; set; }
    public long? MaxDiscountVnd { get; set; }
    public long MinOrderSubtotalVnd { get; set; }
    public int ValidDays { get; set; } = 30;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class LeaderboardPeriodHeader
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LeaderboardPeriodType PeriodType { get; set; }
    public string PeriodKey { get; set; } = string.Empty;
    public bool IsFinalized { get; set; }
    public int RankedCustomersCount { get; set; }
    public int RewardsGrantedCount { get; set; }
    public string RuleVersionSnapshotJson { get; set; } = "[]";
    public DateTimeOffset FinalizedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class LeaderboardPeriodSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LeaderboardPeriodType PeriodType { get; set; }
    public string PeriodKey { get; set; } = string.Empty;
    public string CustomerId { get; set; } = string.Empty;
    public int RankPosition { get; set; }
    public long ClampedSpendVnd { get; set; }
    public DateTimeOffset AttainedAtUtc { get; set; }
    public bool IsFinalized { get; set; }
    public DateTimeOffset? FinalizedAtUtc { get; set; }
}

public class LeaderboardRewardGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LeaderboardPeriodType PeriodType { get; set; }
    public string PeriodKey { get; set; } = string.Empty;
    public int RankPosition { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public Guid VoucherId { get; set; }
    public DateTimeOffset GrantedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class Voucher
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public VoucherGroup Group { get; set; } = VoucherGroup.ProductPromotion;
    public VoucherDiscountType DiscountType { get; set; } = VoucherDiscountType.FixedVnd;
    public long DiscountValue { get; set; }
    public long? MaxDiscountVnd { get; set; }
    public long MinOrderSubtotalVnd { get; set; }
    public int UsageLimit { get; set; } = 100;
    public int UsedCount { get; set; }
    public int PerCustomerLimit { get; set; } = 1;
    public bool AllowCustomItems { get; set; } = false;
    public bool IsPrivate { get; set; } = false;
    public string? AssignedCustomerId { get; set; }
    public string? IncompatibleWithGroupsCsv { get; set; }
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
    public string? SourceEventId { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public string? RequiredRole { get; set; }
    public int TemplateVersion { get; set; } = 1;
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string BodyVi { get; set; } = string.Empty;
    public string BodyEn { get; set; } = string.Empty;
    public string? ActionUrl { get; set; }
    public bool IsRead { get; set; }
    public bool IsWebVisible { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventType { get; set; } = string.Empty;
    public string? RecipientUserId { get; set; }
    public string? RecipientEmail { get; set; }
    public string? Subject { get; set; }
    public string? BodyText { get; set; }
    public string? DedupeKey { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public bool Dispatched { get; set; }
    public bool DeadLettered { get; set; }
    public int AttemptCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DispatchedAtUtc { get; set; }
    // Wave 3C: Atomic lease/fencing + channel/consent governance
    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;
    public string Channel { get; set; } = "Email";
    public bool IsMarketing { get; set; }
    public bool RequiresTransactionalEmailConsent { get; set; }
    public Guid? WishlistVariantId { get; set; }
    public string? RequiredRole { get; set; }
    public Guid? NotificationId { get; set; }
    public int TemplateVersion { get; set; } = 1;
    public string? ClaimedByWorkerId { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public long FencingToken { get; set; }
}

public class ScheduledJobState
{
    public string JobKey { get; set; } = string.Empty;
    public string? LastProcessedPeriodKey { get; set; }
    public DateTimeOffset? LastSucceededAtUtc { get; set; }
    public DateTimeOffset? LastFailedAtUtc { get; set; }
    public string? LastError { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public long RunCount { get; set; }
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
    public int CurrentVersionNumber { get; set; }
    public int PublishedVersionNumber { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }
}

public class CmsBlockVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CmsBlockId { get; set; }
    public int VersionNumber { get; set; }
    public string TitleVi { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string BodyVi { get; set; } = string.Empty;
    public string BodyEn { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public DateTimeOffset? EffectiveAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string EditedByUserId { get; set; } = string.Empty;
}

public class PolicyDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Slug { get; set; } = string.Empty;
    public PolicyAuthorityScope AuthorityScope { get; set; } = PolicyAuthorityScope.SharedSitePolicy;
    public int CurrentVersionNumber { get; set; } = 1;
    public int PublishedVersionNumber { get; set; } = 1;
    public bool RequiredForRegistration { get; set; }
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
    public string ContentHashSha256 { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public DateTimeOffset? EffectiveAtUtc { get; set; }
    public bool RequiresReacceptance { get; set; }
    public string EditedByUserId { get; set; } = string.Empty;
    public string EditedByRole { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
