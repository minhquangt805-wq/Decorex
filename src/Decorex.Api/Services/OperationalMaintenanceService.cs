using System.Text.Json;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed record UnmatchedPaymentDto(
    Guid Id,
    string ProviderName,
    string ProviderTransactionId,
    string PaymentReference,
    long AmountVnd,
    bool IsSimulated,
    DateTimeOffset ReceivedAtUtc);

public sealed record ReconcilePaymentRequest(Guid OrderId, string? Notes);

public sealed record SellerActionCenterDto(
    int UnmatchedPaymentsCount,
    int PendingCustomRequestsCount,
    int OpenAfterSalesCasesCount,
    int PendingCodRemittancesCount,
    int LowStockVariantsCount,
    int ExpiredReservationsPendingRelease);

public sealed record MaintenanceRunSummaryDto(
    int ReservationsReleased,
    int OrdersAutoCompleted,
    int OutboxMessagesDispatched,
    int MembershipSnapshotsUpdated);

public sealed class OperationalMaintenanceService
{
    private readonly AppDbContext _db;
    private readonly IEmailSender _email;
    private readonly ILogger<OperationalMaintenanceService> _logger;

    public OperationalMaintenanceService(
        AppDbContext db,
        IEmailSender email,
        ILogger<OperationalMaintenanceService> logger)
    {
        _db = db;
        _email = email;
        _logger = logger;
    }

    public async Task<SellerActionCenterDto> GetSellerActionCenterAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var unmatched = await _db.PaymentTransactions.CountAsync(t => t.Status == PaymentTransactionStatus.Unmatched, ct);
        var pendingCustom = await _db.CustomDesignRequests.CountAsync(r =>
            r.Status == CustomRequestStatus.Submitted || r.Status == CustomRequestStatus.InDiscussion || r.Status == CustomRequestStatus.DesignApproved, ct);
        var openCases = await _db.AfterSalesCases.CountAsync(c => c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview, ct);
        var pendingCod = await _db.Shipments.CountAsync(s => s.CodStatus == CodStatus.CollectedPendingRemittance, ct);
        var lowStock = await _db.ProductVariants.CountAsync(v => v.IsActive && (v.OnHandQty - v.ReservedQty) <= v.LowStockThreshold, ct);
        var expiredRes = await _db.StockReservations.CountAsync(r => !r.IsCommitted && !r.IsReleased && r.ExpiresAtUtc <= now, ct);

        return new SellerActionCenterDto(unmatched, pendingCustom, openCases, pendingCod, lowStock, expiredRes);
    }

    public async Task<IReadOnlyList<UnmatchedPaymentDto>> ListUnmatchedPaymentsAsync(CancellationToken ct) =>
        await _db.PaymentTransactions
            .Where(t => t.Status == PaymentTransactionStatus.Unmatched)
            .OrderByDescending(t => t.ReceivedAtUtc)
            .Select(t => new UnmatchedPaymentDto(t.Id, t.ProviderName, t.ProviderTransactionId, t.PaymentReference, t.AmountVnd, t.IsSimulated, t.ReceivedAtUtc))
            .ToListAsync(ct);

    public async Task<UnmatchedPaymentDto> ReconcileUnmatchedPaymentAsync(
        Guid transactionId,
        string sellerId,
        ReconcilePaymentRequest req,
        CancellationToken ct)
    {
        var txRecord = await _db.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct)
            ?? throw new KeyNotFoundException("Payment transaction not found.");
        if (txRecord.Status != PaymentTransactionStatus.Unmatched)
        {
            throw new DomainException("ALREADY_RECONCILED", "This payment transaction is not in Unmatched status.");
        }

        var order = await _db.Orders
            .Include(o => o.Obligations)
            .FirstOrDefaultAsync(o => o.Id == req.OrderId, ct)
            ?? throw new KeyNotFoundException("Target order not found.");

        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);

        txRecord.OrderId = order.Id;
        txRecord.Status = PaymentTransactionStatus.Verified;

        var targetOb = order.Obligations
            .Where(o => o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid)
            .OrderBy(o => o.CreatedAtUtc)
            .FirstOrDefault();

        if (targetOb is not null)
        {
            var remaining = Math.Max(0, targetOb.AmountVnd - targetOb.PaidAmountVnd);
            var alloc = Math.Min(txRecord.AmountVnd, remaining);
            _db.PaymentAllocations.Add(new PaymentAllocation
            {
                PaymentTransactionId = txRecord.Id,
                PaymentObligationId = targetOb.Id,
                AllocatedAmountVnd = alloc
            });
            targetOb.PaidAmountVnd += alloc;
            targetOb.Status = targetOb.PaidAmountVnd >= targetOb.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;
        }

        order.PaidAmountVnd += txRecord.AmountVnd;
        if (order.Status == OrderStatus.PendingPayment && targetOb?.Status == ObligationStatus.Paid)
        {
            order.Status = OrderStatus.Confirmed;
            var resList = await _db.StockReservations.Where(r => r.OrderId == order.Id && !r.IsCommitted && !r.IsReleased).ToListAsync(ct);
            foreach (var r in resList) r.IsCommitted = true;
        }
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "PaymentTransaction",
            EntityId = txRecord.Id.ToString(),
            Action = "ReconcileUnmatchedPayment",
            DetailsJson = JsonSerializer.Serialize(new { req.OrderId, txRecord.AmountVnd, req.Notes })
        });

        await _db.SaveChangesAsync(ct);
        await dbTx.CommitAsync(ct);

        return new UnmatchedPaymentDto(txRecord.Id, txRecord.ProviderName, txRecord.ProviderTransactionId,
            txRecord.PaymentReference, txRecord.AmountVnd, txRecord.IsSimulated, txRecord.ReceivedAtUtc);
    }

    public async Task<int> ReleaseExpiredReservationsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var expired = await _db.StockReservations
            .Where(r => !r.IsCommitted && !r.IsReleased && r.ExpiresAtUtc <= now)
            .ToListAsync(ct);

        if (expired.Count == 0) return 0;

        var affectedOrderIds = new HashSet<Guid>();
        foreach (var r in expired)
        {
            var variant = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
            if (variant is not null)
            {
                if (r.IsBackorderAllocation)
                    variant.BackorderUsedQty = Math.Max(0, variant.BackorderUsedQty - r.Quantity);
                else
                    variant.ReservedQty = Math.Max(0, variant.ReservedQty - r.Quantity);
            }
            r.IsReleased = true;
            affectedOrderIds.Add(r.OrderId);
        }

        var orders = await _db.Orders.Include(o => o.Obligations)
            .Where(o => affectedOrderIds.Contains(o.Id) && o.Status == OrderStatus.PendingPayment && o.PaidAmountVnd == 0)
            .ToListAsync(ct);

        foreach (var order in orders)
        {
            order.Status = OrderStatus.Cancelled;
            order.UpdatedAtUtc = now;
            foreach (var ob in order.Obligations.Where(o => o.Status == ObligationStatus.Pending))
            {
                ob.Status = ObligationStatus.Expired;
            }
        }

        await _db.SaveChangesAsync(ct);
        return expired.Count;
    }

    public async Task<int> AutoCompleteDeliveredOrdersAsync(int autoCompleteDays, CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(0, autoCompleteDays));
        var deliveredOrders = await _db.Orders
            .Include(o => o.Shipments)
            .Where(o => o.Status == OrderStatus.Delivered)
            .ToListAsync(ct);

        var openCaseOrderIds = await _db.AfterSalesCases
            .Where(c => c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview || c.Status == AfterSalesStatus.InspectionPending)
            .Select(c => c.OrderId)
            .Distinct()
            .ToListAsync(ct);

        int completedCount = 0;
        foreach (var order in deliveredOrders)
        {
            if (openCaseOrderIds.Contains(order.Id)) continue;
            if (order.Shipments.Count == 0 || order.Shipments.Any(s => !s.DeliveredAtUtc.HasValue || s.DeliveredAtUtc.Value > cutoff))
                continue;

            order.Status = OrderStatus.Completed;
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _db.OutboxMessages.Add(new OutboxMessage
            {
                EventType = "OrderAutoCompleted",
                PayloadJson = JsonSerializer.Serialize(new { order.Id, order.OrderNumber, order.CustomerId })
            });
            completedCount++;
        }

        if (completedCount > 0) await _db.SaveChangesAsync(ct);
        return completedCount;
    }

    public async Task<int> DispatchPendingOutboxMessagesAsync(CancellationToken ct)
    {
        var pending = await _db.OutboxMessages
            .Where(m => !m.Dispatched && m.AttemptCount < 5)
            .OrderBy(m => m.CreatedAtUtc)
            .Take(25)
            .ToListAsync(ct);

        int dispatched = 0;
        foreach (var msg in pending)
        {
            msg.AttemptCount++;
            try
            {
                await _email.SendAsync("ops-outbox@decorex.local", $"[Decorex Outbox] {msg.EventType}", msg.PayloadJson, ct);
                msg.Dispatched = true;
                msg.DispatchedAtUtc = DateTimeOffset.UtcNow;
                dispatched++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Outbox dispatch failed for {MessageId} (attempt {Attempt})", msg.Id, msg.AttemptCount);
            }
        }

        if (pending.Count > 0) await _db.SaveChangesAsync(ct);
        return dispatched;
    }

    public async Task<int> RecalculateMonthlyMembershipSnapshotsAsync(string? yearMonth, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var ym = string.IsNullOrWhiteSpace(yearMonth) ? now.ToString("yyyy-MM") : yearMonth.Trim();
        var parts = ym.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var year) || !int.TryParse(parts[1], out var month))
        {
            throw new DomainException("INVALID_YEAR_MONTH", "YearMonth must follow yyyy-MM format.");
        }

        var start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        var end = start.AddMonths(1);
        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);

        var customerTotals = await _db.Orders
            .Where(o => o.CreatedAtUtc >= start && o.CreatedAtUtc < end && o.Status != OrderStatus.Cancelled)
            .GroupBy(o => o.CustomerId)
            .Select(g => new { CustomerId = g.Key, NetSpend = g.Sum(x => x.PaidAmountVnd - x.RefundedAmountVnd) })
            .ToListAsync(ct);

        int updated = 0;
        foreach (var row in customerTotals)
        {
            var net = Math.Max(0, row.NetSpend);
            var tier = rules.LastOrDefault(r => net >= r.MinMonthlySpendVnd)?.Code ?? "BRONZE";
            var snap = await _db.MembershipSnapshots.FirstOrDefaultAsync(s => s.CustomerId == row.CustomerId && s.YearMonth == ym, ct);
            if (snap is null)
            {
                _db.MembershipSnapshots.Add(new MembershipSnapshot
                {
                    CustomerId = row.CustomerId,
                    YearMonth = ym,
                    QualifyingNetSpendVnd = net,
                    TierCode = tier,
                    CalculatedAtUtc = now
                });
            }
            else
            {
                snap.QualifyingNetSpendVnd = net;
                snap.TierCode = tier;
                snap.CalculatedAtUtc = now;
            }
            updated++;
        }

        await _db.SaveChangesAsync(ct);
        return updated;
    }
}

public sealed class OperationalBackgroundWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OperationalBackgroundWorker> _logger;

    public OperationalBackgroundWorker(IServiceScopeFactory scopeFactory, ILogger<OperationalBackgroundWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                using var scope = _scopeFactory.CreateScope();
                var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
                await ops.ReleaseExpiredReservationsAsync(stoppingToken);
                await ops.AutoCompleteDeliveredOrdersAsync(autoCompleteDays: 7, stoppingToken);
                await ops.DispatchPendingOutboxMessagesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OperationalBackgroundWorker tick encountered an error.");
            }
        }
    }
}
