using Decorex.Api.Shared.Security;
using System.Globalization;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class LoyaltyLeaderboardService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private readonly AppDbContext _db;

    public LoyaltyLeaderboardService(AppDbContext db) => _db = db;

    public static (string WeekKey, string MonthKey) GetVietnamPeriodKeys(DateTimeOffset utc)
    {
        var vn = utc.ToOffset(VietnamOffset);
        var isoYear = ISOWeek.GetYear(vn.DateTime);
        var isoWeek = ISOWeek.GetWeekOfYear(vn.DateTime);
        return ($"{isoYear}-W{isoWeek:D2}", $"{vn.Year:D4}-{vn.Month:D2}");
    }

    /// <summary>
    /// Computes the immediately preceding VN-timezone month (yyyy-MM) safely on month-end dates such as March 31.
    /// </summary>
    public static string GetPreviousVietnamMonthKey(DateTimeOffset utc)
    {
        var vn = utc.ToOffset(VietnamOffset);
        var firstOfMonth = new DateTimeOffset(vn.Year, vn.Month, 1, 0, 0, 0, VietnamOffset);
        var prev = firstOfMonth.AddMonths(-1);
        return $"{prev.Year:D4}-{prev.Month:D2}";
    }

    public static readonly TimeSpan ReconciliationGrace = TimeSpan.FromHours(2);

    internal static (string WeekKey, string MonthKey) GetReconciledPeriodKeys(DateTimeOffset effective, DateTimeOffset recorded)
    {
        var original = GetVietnamPeriodKeys(effective);
        var current = GetVietnamPeriodKeys(recorded);
        return (recorded >= GetPeriodEndUtc(LeaderboardPeriodType.Weekly, original.WeekKey) + ReconciliationGrace ? current.WeekKey : original.WeekKey,
            recorded >= GetPeriodEndUtc(LeaderboardPeriodType.Monthly, original.MonthKey) + ReconciliationGrace ? current.MonthKey : original.MonthKey);
    }

    internal static async Task<(string TierCode, bool Pending)> ResolveFinalizedTierAsync(AppDbContext db, string customerId, DateTimeOffset now, CancellationToken ct)
    {
        var prior = GetPreviousVietnamMonthKey(now);
        var (_, current) = GetVietnamPeriodKeys(now);
        var snapshots = await db.MembershipSnapshots.Where(s => s.CustomerId == customerId && s.YearMonth != current)
            .OrderByDescending(s => s.YearMonth).ToListAsync(ct);
        var finalized = snapshots.FirstOrDefault(s => s.YearMonth == prior &&
            s.CalculatedAtUtc >= GetPeriodEndUtc(LeaderboardPeriodType.Monthly, s.YearMonth) && s.CalculatedAtUtc <= now);
        return (finalized?.TierCode ?? "BRONZE", finalized?.YearMonth != prior);
    }

    public static string GetNextPeriodKey(LeaderboardPeriodType periodType, string periodKey)
    {
        if (periodType == LeaderboardPeriodType.Monthly)
        {
            var parts = periodKey.Split('-');
            var dt = new DateTimeOffset(int.Parse(parts[0]), int.Parse(parts[1]), 1, 0, 0, 0, VietnamOffset).AddMonths(1);
            return $"{dt.Year:D4}-{dt.Month:D2}";
        }
        else
        {
            var parts = periodKey.Split("-W", StringSplitOptions.RemoveEmptyEntries);
            var monday = ISOWeek.ToDateTime(int.Parse(parts[0]), int.Parse(parts[1]), DayOfWeek.Monday).AddDays(7);
            var isoYear = ISOWeek.GetYear(monday);
            var isoWeek = ISOWeek.GetWeekOfYear(monday);
            return $"{isoYear}-W{isoWeek:D2}";
        }
    }

    private static long ComputePeriodLockKey(LeaderboardPeriodType periodType, string periodKey)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"lb-fin:{periodType}:{periodKey}"));
        return BitConverter.ToInt64(hash, 0);
    }

    /// <summary>
    /// Computes the exact UTC end boundary of a VN-timezone Weekly (yyyy-Www) or Monthly (yyyy-MM) period.
    /// </summary>
    public static DateTimeOffset GetPeriodEndUtc(LeaderboardPeriodType periodType, string periodKey)
    {
        if (periodType == LeaderboardPeriodType.Monthly)
        {
            var parts = periodKey.Split('-');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || m < 1 || m > 12)
                throw new DomainException("INVALID_PERIOD_KEY", "Monthly periodKey must follow yyyy-MM format.");
            var startVn = new DateTimeOffset(y, m, 1, 0, 0, 0, VietnamOffset);
            return startVn.AddMonths(1).ToUniversalTime();
        }
        else
        {
            var parts = periodKey.Split("-W", StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var w) || w < 1 || w > 53)
                throw new DomainException("INVALID_PERIOD_KEY", "Weekly periodKey must follow yyyy-Www format.");
            var monday = ISOWeek.ToDateTime(y, w, DayOfWeek.Monday);
            var startVn = new DateTimeOffset(monday.Year, monday.Month, monday.Day, 0, 0, 0, VietnamOffset);
            return startVn.AddDays(7).ToUniversalTime();
        }
    }

    /// <summary>
    /// Derived-only spend ledger reconciliation from a verified Completed order (merchandise subtotal minus voucher discount, EXCLUDING shipping).
    /// Arbitrary caller-provided spend amounts are strictly prohibited (P0 #2).
    /// </summary>
    public async Task ReconcileCompletedOrderToLedgerAsync(Guid orderId, string actorUserId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var bytes = orderId.ToByteArray();
        var lockKey = BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
        var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order not found.");
        if (order.Status != OrderStatus.Completed)
        {
            throw new DomainException("ORDER_NOT_COMPLETED", "Only Completed orders qualify for spend ledger reconciliation.", StatusCodes.Status409Conflict);
        }

        var key = $"order-complete:{order.Id:N}";
        if (await _db.SpendLedgerEntries.AnyAsync(e => e.IdempotencyKey == key, ct))
        {
            return; // Strictly idempotent
        }

        var netMerchandiseVnd = Math.Max(0, order.SubtotalVnd - order.VoucherDiscountVnd);
        if (netMerchandiseVnd <= 0) return;

        var occurred = order.UpdatedAtUtc;
        var recorded = DateTimeOffset.UtcNow;
        var (weekKey, monthKey) = GetReconciledPeriodKeys(occurred, recorded);
        _db.SpendLedgerEntries.Add(new SpendLedgerEntry
        {
            CustomerId = order.CustomerId,
            OrderId = order.Id,
            SignedAmountVnd = netMerchandiseVnd,
            PeriodWeekKey = weekKey,
            PeriodMonthKey = monthKey,
            Reason = $"Derived from completed order {order.OrderNumber} (reconciled by {actorUserId})",
            IdempotencyKey = key,
            OccurredAtUtc = occurred,
            RecordedAtUtc = recorded
        });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<LeaderboardRewardRuleDto?> GetMonthlyWinnerRuleAsync(CancellationToken ct) =>
        await _db.LeaderboardRewardRules.Where(r=>r.PeriodType==LeaderboardPeriodType.Monthly&&r.RankPosition==1)
            .Select(r=>new LeaderboardRewardRuleDto(r.Id,r.PeriodType,r.RankPosition,r.DiscountType,r.DiscountValue,r.MaxDiscountVnd,r.MinOrderSubtotalVnd,r.ValidDays,r.IsActive)).SingleOrDefaultAsync(ct);

    public async Task<LeaderboardRewardRuleDto> UpsertRewardRuleAsync(UpsertLeaderboardRewardRuleRequest req, CancellationToken ct)
    {
        if (req.IsActive && (req.PeriodType != LeaderboardPeriodType.Monthly || req.RankPosition != 1 || req.ValidDays > 31))
            throw new DomainException("MONTHLY_WINNER_ONLY", "Ranking benefits are limited to the monthly first-place winner and at most the following calendar month.");
        if (req.DiscountType == VoucherDiscountType.Percentage && req.DiscountValue > 100 || req.MaxDiscountVnd is <= 0)
            throw new DomainException("INVALID_VOUCHER_DISCOUNT", "Invalid discount percentage or cap.");
        var rule = await _db.LeaderboardRewardRules.FirstOrDefaultAsync(
            r => r.PeriodType == req.PeriodType && r.RankPosition == req.RankPosition, ct);
        if (rule is null)
        {
            rule = new LeaderboardRewardRule { PeriodType = req.PeriodType, RankPosition = req.RankPosition };
            _db.LeaderboardRewardRules.Add(rule);
        }
        rule.DiscountType = req.DiscountType;
        rule.DiscountValue = req.DiscountValue;
        rule.MaxDiscountVnd = req.MaxDiscountVnd;
        rule.MinOrderSubtotalVnd = req.MinOrderSubtotalVnd;
        rule.ValidDays = req.ValidDays;
        rule.IsActive = req.IsActive;
        rule.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new LeaderboardRewardRuleDto(rule.Id, rule.PeriodType, rule.RankPosition, rule.DiscountType,
            rule.DiscountValue, rule.MaxDiscountVnd, rule.MinOrderSubtotalVnd, rule.ValidDays, rule.IsActive);
    }

    public async Task<IReadOnlyList<LeaderboardPublicEntryDto>> GetPublicLeaderboardAsync(
        LeaderboardPeriodType periodType, string? periodKey, int topN, CancellationToken ct)
    {
        var resolvedKey = ResolvePeriodKey(periodType, periodKey);
        var ranked = await ComputeRankedPeriodAsync(periodType, resolvedKey, ct);
        var sliced = ranked.Take(Math.Clamp(topN <= 0 ? 10 : topN, 1, 50)).ToList();

        var ids = sliced.Select(x => x.CustomerId).ToList();
        var users = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var tierRules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);

        // Strict consent projection (C38 / P0 #2): opted-out slots NEVER expose name, avatar, spend, OR tier!
        return sliced.Select(entry =>
        {
            var user = users.GetValueOrDefault(entry.CustomerId);
            if (user is null || !user.IsActive || !user.LeaderboardPublicConsent)
            {
                return new LeaderboardPublicEntryDto(entry.RankPosition, IsOptedOut: true, null, null, null, null);
            }
            var tier = tierRules.LastOrDefault(r => entry.ClampedSpendVnd >= r.MinMonthlySpendVnd)?.Code ?? "BRONZE";
            var displayName = string.IsNullOrWhiteSpace(user.LeaderboardDisplayName) ? user.FullName : user.LeaderboardDisplayName;
            var avatarUrl = user.AvatarMediaId.HasValue ? $"/api/v1/media/{user.AvatarMediaId.Value}" : null;
            return new LeaderboardPublicEntryDto(entry.RankPosition, IsOptedOut: false, displayName, avatarUrl, entry.ClampedSpendVnd, tier);
        }).ToList();
    }

    public async Task<MyLeaderboardRankDto> GetMyLeaderboardRankAsync(
        string customerId, LeaderboardPeriodType periodType, string? periodKey, CancellationToken ct)
    {
        var resolvedKey = ResolvePeriodKey(periodType, periodKey);
        var ranked = await ComputeRankedPeriodAsync(periodType, resolvedKey, ct);
        var mine = ranked.FirstOrDefault(x => x.CustomerId == customerId);
        var user = await _db.Users.FindAsync(new object[] { customerId }, ct);

        var rawSigned = periodType == LeaderboardPeriodType.Weekly
            ? await _db.SpendLedgerEntries.Where(e => e.CustomerId == customerId && e.PeriodWeekKey == resolvedKey).SumAsync(e => (long?)e.SignedAmountVnd, ct) ?? 0
            : await _db.SpendLedgerEntries.Where(e => e.CustomerId == customerId && e.PeriodMonthKey == resolvedKey).SumAsync(e => (long?)e.SignedAmountVnd, ct) ?? 0;
        var clamped = Math.Max(0, rawSigned);

        var granted = await _db.LeaderboardRewardGrants.AnyAsync(
            g => g.PeriodType == periodType && g.PeriodKey == resolvedKey && g.CustomerId == customerId, ct);

        return new MyLeaderboardRankDto(
            periodType, resolvedKey, mine?.RankPosition, rawSigned, clamped,
            user?.LeaderboardPublicConsent ?? false,
            EligibleForReward: periodType == LeaderboardPeriodType.Monthly && clamped > 0 && mine?.RankPosition == 1,
            RewardGranted: granted);
    }

    /// <summary>
    /// Finalizes an ENDED weekly or monthly period atomically with an immutable LeaderboardPeriodHeader (even when empty!)
    /// and idempotently auto-grants private AccountBenefit vouchers to winners with ClampedSpendVnd > 0.
    /// Strictly rejects current or future periods (409 PERIOD_NOT_ENDED).
    /// </summary>
    public async Task<FinalizeLeaderboardPeriodResponse> FinalizePeriodAndGrantRewardsAsync(
        FinalizeLeaderboardPeriodRequest req, CancellationToken ct, DateTimeOffset? nowOverrideUtc = null)
    {
        var resolvedKey = ResolvePeriodKey(req.PeriodType, req.PeriodKey);
        var periodEndUtc = GetPeriodEndUtc(req.PeriodType, resolvedKey);
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;

        if (now < periodEndUtc)
        {
            throw new DomainException(
                "PERIOD_NOT_ENDED",
                $"Cannot finalize {req.PeriodType} period '{resolvedKey}' before its end cutoff ({periodEndUtc:O}).",
                StatusCodes.Status409Conflict);
        }

        if (now < periodEndUtc + ReconciliationGrace)
            throw new DomainException("PERIOD_RECONCILIATION_PENDING", "Wait for the fixed reconciliation window to end.", StatusCodes.Status409Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // A-P1-2 / J09-J10: Per-period transaction-scoped advisory lock preventing two concurrent workers from racing!
        var lockKey = ComputePeriodLockKey(req.PeriodType, resolvedKey);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

        var existingHeader = await _db.LeaderboardPeriodHeaders.FirstOrDefaultAsync(
            h => h.PeriodType == req.PeriodType && h.PeriodKey == resolvedKey && h.IsFinalized, ct);
        if (existingHeader is not null)
        {
            await tx.CommitAsync(ct);
            return new FinalizeLeaderboardPeriodResponse(
                req.PeriodType, resolvedKey, existingHeader.RankedCustomersCount, existingHeader.RewardsGrantedCount, AlreadyFinalized: true);
        }

        var ranked = await ComputeRankedPeriodAsync(req.PeriodType, resolvedKey, ct);
        foreach (var entry in ranked)
        {
            _db.LeaderboardPeriodSnapshots.Add(new LeaderboardPeriodSnapshot
            {
                PeriodType = req.PeriodType,
                PeriodKey = resolvedKey,
                CustomerId = entry.CustomerId,
                RankPosition = entry.RankPosition,
                ClampedSpendVnd = entry.ClampedSpendVnd,
                AttainedAtUtc = entry.AttainedAtUtc,
                IsFinalized = true,
                FinalizedAtUtc = now
            });
        }

        // Weekly ranking is informational only. Never grant for an old closed month after its next-month benefit window.
        var benefitEndUtc = req.PeriodType == LeaderboardPeriodType.Monthly
            ? periodEndUtc.ToOffset(VietnamOffset).AddMonths(1).ToUniversalTime() : periodEndUtc;
        var rules = req.PeriodType == LeaderboardPeriodType.Monthly && now < benefitEndUtc
            ? await _db.LeaderboardRewardRules.Where(r => r.PeriodType == LeaderboardPeriodType.Monthly && r.RankPosition == 1 && r.IsActive)
                .ToListAsync(ct)
            : new List<LeaderboardRewardRule>();

        int grantedCount = 0;
        foreach (var rule in rules)
        {
            var winner = ranked.FirstOrDefault(x => x.RankPosition == rule.RankPosition && x.ClampedSpendVnd > 0);
            if (winner is null) continue;

            var code = $"LB{(req.PeriodType == LeaderboardPeriodType.Weekly ? "W" : "M")}-{resolvedKey.Replace("-", "")}-R{rule.RankPosition}-{winner.CustomerId[..4].ToUpperInvariant()}";
            var voucher = new Voucher
            {
                Code = code,
                TitleVi = $"Phần thưởng BXH {resolvedKey} Hạng #{rule.RankPosition}",
                TitleEn = $"Leaderboard {resolvedKey} Rank #{rule.RankPosition} Reward",
                Group = VoucherGroup.AccountBenefit,
                DiscountType = rule.DiscountType,
                DiscountValue = rule.DiscountValue,
                MaxDiscountVnd = rule.MaxDiscountVnd,
                MinOrderSubtotalVnd = rule.MinOrderSubtotalVnd,
                UsageLimit = 1,
                PerCustomerLimit = 1,
                IsPrivate = true,
                AssignedCustomerId = winner.CustomerId,
                IsActive = true,
                StartsAtUtc = now,
                ExpiresAtUtc = new[] { now.AddDays(Math.Clamp(rule.ValidDays, 1, 31)), benefitEndUtc }.Min()
            };
            _db.Vouchers.Add(voucher);
            _db.LeaderboardRewardGrants.Add(new LeaderboardRewardGrant
            {
                PeriodType = req.PeriodType,
                PeriodKey = resolvedKey,
                RankPosition = rule.RankPosition,
                CustomerId = winner.CustomerId,
                VoucherId = voucher.Id,
                GrantedAtUtc = now
            });
            await CommerceNotifications.ToAccountAsync(_db, winner.CustomerId, AppRoles.Customer, "N36", voucher.Id.ToString(),
                "Voucher", voucher.Id.ToString(), "/account/vouchers", "Bạn nhận được phần thưởng bảng xếp hạng", "You earned a leaderboard reward", CommerceNotifications.EmailMode.Optional, ct);
            grantedCount++;
        }

        // Persist immutable finalized header EVEN FOR EMPTY PERIODS!
        _db.LeaderboardPeriodHeaders.Add(new LeaderboardPeriodHeader
        {
            PeriodType = req.PeriodType,
            PeriodKey = resolvedKey,
            IsFinalized = true,
            RankedCustomersCount = ranked.Count,
            RewardsGrantedCount = grantedCount,
            RuleVersionSnapshotJson = JsonSerializer.Serialize(rules.Select(r => new { r.RankPosition, r.DiscountType, r.DiscountValue, r.MaxDiscountVnd, r.MinOrderSubtotalVnd, r.ValidDays })),
            FinalizedAtUtc = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new FinalizeLeaderboardPeriodResponse(req.PeriodType, resolvedKey, ranked.Count, grantedCount, AlreadyFinalized: false);
    }

    private sealed record RankedRow(string CustomerId, int RankPosition, long ClampedSpendVnd, DateTimeOffset AttainedAtUtc);

    private async Task<List<RankedRow>> ComputeRankedPeriodAsync(LeaderboardPeriodType periodType, string periodKey, CancellationToken ct, bool inheritPrior = true)
    {
        var finalizedHeader = await _db.LeaderboardPeriodHeaders
            .FirstOrDefaultAsync(h => h.PeriodType == periodType && h.PeriodKey == periodKey && h.IsFinalized, ct);
        if (finalizedHeader is not null)
        {
            var finalized = await _db.LeaderboardPeriodSnapshots
                .Where(s => s.PeriodType == periodType && s.PeriodKey == periodKey && s.IsFinalized)
                .OrderBy(s => s.RankPosition)
                .ToListAsync(ct);
            return finalized.Select(s => new RankedRow(s.CustomerId, s.RankPosition, s.ClampedSpendVnd, s.AttainedAtUtc)).ToList();
        }

        var entries = periodType == LeaderboardPeriodType.Weekly
            ? await _db.SpendLedgerEntries.Where(e => e.PeriodWeekKey == periodKey).OrderBy(e => e.OccurredAtUtc).ToListAsync(ct)
            : await _db.SpendLedgerEntries.Where(e => e.PeriodMonthKey == periodKey).OrderBy(e => e.OccurredAtUtc).ToListAsync(ct);

        var aggregated = entries
            .GroupBy(e => e.CustomerId)
            .Select(g =>
            {
                var signedTotal = g.Sum(x => x.SignedAmountVnd);
                var clamped = Math.Max(0, signedTotal);
                long running = 0;
                DateTimeOffset attained = g.Max(x => x.OccurredAtUtc);
                if (clamped > 0)
                {
                    foreach (var item in g.OrderBy(x => x.OccurredAtUtc))
                    {
                        running += item.SignedAmountVnd;
                        if (running >= clamped)
                        {
                            attained = item.OccurredAtUtc;
                            break;
                        }
                    }
                }
                return new { CustomerId = g.Key, Clamped = clamped, AttainedAt = attained };
            })
            .Where(x => x.Clamped > 0)
            .OrderByDescending(x => x.Clamped)
            .ThenBy(x => x.AttainedAt)
            .ThenBy(x => x.CustomerId, StringComparer.Ordinal)
            .ToList();

        var result = aggregated.Select((x, idx) => new RankedRow(x.CustomerId, idx + 1, x.Clamped, x.AttainedAt)).ToList();
        if (inheritPrior)
        {
            // At the new period boundary, prior rank order is retained for zero-score members;
            // positive scores always outrank inherited zeroes. Finalization still awards only positive scores.
            var end = GetPeriodEndUtc(periodType, periodKey);
            var lastBeforeStart = periodType == LeaderboardPeriodType.Weekly ? end.AddDays(-7).AddTicks(-1)
                : end.ToOffset(VietnamOffset).AddMonths(-1).AddTicks(-1);
            var previous = GetVietnamPeriodKeys(lastBeforeStart);
            var priorKey = periodType == LeaderboardPeriodType.Weekly ? previous.WeekKey : previous.MonthKey;
            var prior = await ComputeRankedPeriodAsync(periodType, priorKey, ct, inheritPrior: false);
            var known = result.Select(r => r.CustomerId).ToHashSet(StringComparer.Ordinal);
            foreach (var entry in prior)
                if (known.Add(entry.CustomerId)) result.Add(new RankedRow(entry.CustomerId, result.Count + 1, 0, entry.AttainedAtUtc));
        }
        return result;
    }

    private static string ResolvePeriodKey(LeaderboardPeriodType periodType, string? supplied)
    {
        if (!string.IsNullOrWhiteSpace(supplied)) return supplied.Trim();
        var (w, m) = GetVietnamPeriodKeys(DateTimeOffset.UtcNow);
        return periodType == LeaderboardPeriodType.Weekly ? w : m;
    }
}
