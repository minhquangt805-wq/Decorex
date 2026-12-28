using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Cluster 7 & 8: Derived Signed Spend Ledger, Consent-Aware Weekly/Monthly Leaderboard & Actionable Queue ---
public sealed record LeaderboardPublicEntryDto(
    int RankPosition,
    bool IsOptedOut,
    string? DisplayName,
    string? AvatarUrl,
    long? ClampedSpendVnd,
    string? TierCode);

public sealed record MyLeaderboardRankDto(
    LeaderboardPeriodType PeriodType,
    string PeriodKey,
    int? RankPosition,
    long RawSignedSpendVnd,
    long ClampedSpendVnd,
    bool PublicConsentEnabled,
    bool EligibleForReward,
    bool RewardGranted);

public sealed record UpsertLeaderboardRewardRuleRequest(
    LeaderboardPeriodType PeriodType,
    [Range(1, 50)] int RankPosition,
    VoucherDiscountType DiscountType,
    [Range(1, 50_000_000)] long DiscountValue,
    long? MaxDiscountVnd,
    [Range(0, 100_000_000)] long MinOrderSubtotalVnd,
    [Range(1, 365)] int ValidDays = 30,
    bool IsActive = true);

public sealed record LeaderboardRewardRuleDto(
    Guid Id,
    LeaderboardPeriodType PeriodType,
    int RankPosition,
    VoucherDiscountType DiscountType,
    long DiscountValue,
    long? MaxDiscountVnd,
    long MinOrderSubtotalVnd,
    int ValidDays,
    bool IsActive);

public sealed record FinalizeLeaderboardPeriodRequest(
    LeaderboardPeriodType PeriodType,
    string? PeriodKey = null);

public sealed record FinalizeLeaderboardPeriodResponse(
    LeaderboardPeriodType PeriodType,
    string PeriodKey,
    int RankedCustomersCount,
    int RewardsGrantedCount,
    bool AlreadyFinalized);

public sealed record ActionCenterItemDto(
    string Category,
    string ResourceType,
    Guid ResourceId,
    string Title,
    string Urgency, // High | Medium | Normal
    string TargetRoute,
    DateTimeOffset CreatedAtUtc);
