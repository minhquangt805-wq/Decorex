using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

/// <summary>Stages C50 commitment clock only in the actual agreement/payment transaction. No backdating legacy agreements.</summary>
public static class CustomCommitmentDeadline
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <summary>Exclusive next VN midnight after the promised calendar date; suitable for overdue &gt;= comparison.</summary>
    public static DateTimeOffset EndOfVietnamDayUtc(DateOnly date) =>
        new DateTimeOffset(date.AddDays(1).ToDateTime(TimeOnly.MinValue), VietnamOffset).ToUniversalTime();

    public static async Task StageAsync(AppDbContext db, Order order, DateTimeOffset recordedAtUtc, CancellationToken ct)
    {
        if (!order.HasCustomItems || order.Status != OrderStatus.Confirmed) return;
        var customItems = order.Items.Where(i => i.IsCustom && i.CustomRequestId.HasValue).ToList();
        if (customItems.Count == 0)
            customItems = await db.OrderItems.Where(i => i.OrderId == order.Id && i.IsCustom && i.CustomRequestId.HasValue).ToListAsync(ct);
        var newOrder = db.Entry(order).State == EntityState.Added;
        foreach (var line in customItems)
        {
            var requestId = line.CustomRequestId!.Value;
            var request = db.CustomDesignRequests.Local.SingleOrDefault(r => r.Id == requestId)
                ?? await db.CustomDesignRequests.SingleOrDefaultAsync(r => r.Id == requestId, ct);
            if (request is null || request.CommitmentSatisfiedAtUtc.HasValue || request.CommittedDeadlineUtc.HasValue ||
                request.ConvertedOrderId != order.Id || request.CustomerId != order.CustomerId ||
                request.Status != CustomRequestStatus.ConvertedToOrder) continue;
            // Checkout initially loads quotes but not revisions. Query canonical records explicitly.
            var quote = await db.CustomQuotes.Where(q => q.CustomRequestId == requestId).OrderByDescending(q => q.VersionNumber).FirstOrDefaultAsync(ct);
            var revision = await db.CustomDesignRevisions.Where(r => r.CustomRequestId == requestId).OrderByDescending(r => r.VersionNumber).FirstOrDefaultAsync(ct);
            if (quote is null || revision is null || quote.ApprovedDesignRevisionId != revision.Id ||
                !quote.IsAcceptedByCustomer || !quote.AcceptedAtUtc.HasValue || quote.ChangesRequestedAtUtc.HasValue ||
                !revision.IsApprovedByCustomer || !revision.ApprovedAtUtc.HasValue || revision.ChangesRequestedAtUtc.HasValue ||
                quote.EstimatedLeadTimeDays is < 1 or > 180) continue;
            var required = Math.Min(quote.DepositRequiredVnd, line.NetLineTotalVnd);
            if (required < 0) continue;
            // Explicitly agreed zero custom deposit needs no fabricated allocation. Start clock at new agreement commit.
            if (quote.DepositRequiredVnd == 0 && newOrder)
            {
                SetClock(request, quote, revision, recordedAtUtc);
                continue;
            }
            // Initial checkout aggregates custom + catalog required online amounts into MadeToOrderDeposit.
            // Ignore later amendment deposits; never establish a missing legacy clock from unrelated payment.
            var deposits = order.Obligations.Where(o => !o.IsEstimateOnly &&
                (o.Type == ObligationType.FixedDeposit || o.Type == ObligationType.MadeToOrderDeposit) &&
                !o.PaymentReference.StartsWith("DEC-AMD-", StringComparison.Ordinal)).ToList();
            if (deposits.Count == 0 || deposits.Sum(o => o.AmountVnd) < required ||
                deposits.Any(o => o.Status != ObligationStatus.Paid || o.PaidAmountVnd < o.AmountVnd)) continue;
            var ids = deposits.Select(o => o.Id).ToArray();
            var added = db.ChangeTracker.Entries<PaymentAllocation>().Where(e => e.State == EntityState.Added &&
                ids.Contains(e.Entity.PaymentObligationId)).Select(e => e.Entity).ToList();
            if (added.Count == 0) continue; // No historic payment time guessed for migrated legacy rows.
            var allocations = await db.PaymentAllocations.Where(a => ids.Contains(a.PaymentObligationId)).ToListAsync(ct);
            allocations.AddRange(added.Where(a => allocations.All(x => x.Id != a.Id)));
            var transactionIds = allocations.Select(a => a.PaymentTransactionId).Distinct().ToArray();
            var transactions = await db.PaymentTransactions.Where(p => transactionIds.Contains(p.Id)).ToListAsync(ct);
            transactions.AddRange(db.PaymentTransactions.Local.Where(p => transactionIds.Contains(p.Id) && transactions.All(x => x.Id != p.Id)));
            var verified = transactions.Where(p => p.OrderId == order.Id && p.Status == PaymentTransactionStatus.Verified).Select(p => p.Id).ToHashSet();
            if (deposits.Any(o => allocations.Where(a => a.PaymentObligationId == o.Id && verified.Contains(a.PaymentTransactionId))
                .Sum(a => a.AllocatedAmountVnd) < o.AmountVnd)) continue;
            SetClock(request, quote, revision, recordedAtUtc);
        }
    }

    private static void SetClock(CustomDesignRequest request, CustomQuote quote, CustomDesignRevision revision, DateTimeOffset recordedAtUtc)
    {
        var baseline = new[] { recordedAtUtc, quote.AcceptedAtUtc!.Value, revision.ApprovedAtUtc!.Value }.Max().ToUniversalTime();
        request.CommitmentSatisfiedAtUtc = baseline;
        var localDate = DateOnly.FromDateTime(baseline.ToOffset(VietnamOffset).DateTime);
        request.CommittedDeadlineUtc = EndOfVietnamDayUtc(localDate.AddDays(quote.EstimatedLeadTimeDays));
    }
}
