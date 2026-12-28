using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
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
    DateTimeOffset ReceivedAtUtc, Guid? ParentPaymentTransactionId = null);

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
    private readonly LoyaltyLeaderboardService _loyalty;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<OperationalMaintenanceService> _logger;
    private readonly IDataProtector _otpDeliveryProtector;
    private readonly IDataProtector _inviteDeliveryProtector;
    private readonly IDataProtector _passwordResetProtector;
    private readonly UserManager<ApplicationUser> _users;
    private readonly CheckoutPaymentShippingService _checkout;
    private readonly IPaymentProvider _payments;
    private readonly ISePayTransactionPoller _sePayPoller;
    private readonly IShippingProvider _shipping;
    private readonly ExternalSimulatorStore _externalSimulation;
    private readonly IConfiguration _configuration;
    private static int _carrierPollOffset;

    public OperationalMaintenanceService(
        AppDbContext db,
        IEmailSender email,
        LoyaltyLeaderboardService loyalty,
        IWebHostEnvironment env,
        ILogger<OperationalMaintenanceService> logger, IDataProtectionProvider dataProtection, UserManager<ApplicationUser> users, CheckoutPaymentShippingService checkout, IPaymentProvider payments, IShippingProvider shipping, ExternalSimulatorStore externalSimulation, IConfiguration configuration, ISePayTransactionPoller sePayPoller)
    {
        _db = db;
        _email = email;
        _loyalty = loyalty;
        _env = env;
        _logger = logger;
        _otpDeliveryProtector = dataProtection.CreateProtector(OtpDeliveryPayload.ProtectorPurpose);
        _inviteDeliveryProtector = dataProtection.CreateProtector(InvitationDeliveryPayload.ProtectorPurpose);
        _passwordResetProtector = dataProtection.CreateProtector(PasswordResetDeliveryPayload.ProtectorPurpose);
        _users = users;
        _checkout = checkout;
        _payments = payments;
        _sePayPoller = sePayPoller;
        _shipping = shipping;
        _externalSimulation = externalSimulation;
        _configuration = configuration;
    }

    public async Task<int> ReconcileObservedPaymentsAsync(CancellationToken ct)
    {
        // Never merge simulator receipts with the real provider. Live polling uses the scoped authenticated adapter.
        if (!_payments.IsSimulated) return await ReconcileSePayOAuthDayAsync(ct);
        var candidates = _externalSimulation.VerifiedPaymentEvents.Values.OrderBy(e => e.Id).ToList();
        var ids = candidates.Select(e => e.Id).ToArray();
        var seen = (await _db.WebhookEvents.AsNoTracking().Where(w => w.ProviderName == _payments.ProviderName && ids.Contains(w.ExternalEventId))
            .Select(w => w.ExternalEventId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        int processed = 0;
        foreach (var payload in candidates.Where(e => !seen.Contains(e.Id)).Take(100))
        {
            if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase)) continue;
            await _checkout.ProcessVerifiedTransferAsync(payload, ct);
            _db.ChangeTracker.Clear();
            processed++;
        }
        return processed;
    }

    private async Task<int> ReconcileSePayOAuthDayAsync(CancellationToken ct)
    {
        if (!_sePayPoller.Enabled) return 0;
        var settings = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (_payments.ProviderName != "SePay" || settings is null || !settings.PaymentProviderVerified || settings.PaymentProviderMode != "SePay")
            throw new ExternalProviderException("SePay", "Live payment adapter and store activation must be verified before polling.");
        var todayVietnam = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var start = _sePayPoller.StartDateVietnam;
        if (start > todayVietnam) throw new ExternalProviderException("SePay", "Polling start date is in the future.");
        var key = _sePayPoller.CursorKey;
        var owner = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        // A single persisted lease per receiving account across processes. No database lock is held during HTTP calls.
        var acquired = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "ScheduledJobStates" ("JobKey", "LeaseOwner", "LeaseExpiresAtUtc", "RunCount")
            VALUES ({key}, {owner}, {now.AddMinutes(5)}, 0)
            ON CONFLICT ("JobKey") DO UPDATE SET "LeaseOwner" = {owner}, "LeaseExpiresAtUtc" = {now.AddMinutes(5)}
            WHERE "ScheduledJobStates"."LeaseExpiresAtUtc" IS NULL OR "ScheduledJobStates"."LeaseExpiresAtUtc" <= {now}
            """, ct);
        if (acquired != 1) return 0;
        try
        {
            var state = await _db.ScheduledJobStates.AsNoTracking().SingleAsync(x => x.JobKey == key, ct);
            DateOnly? lastCompleted = null;
            if (state.LastProcessedPeriodKey is not null)
            {
                if (!DateOnly.TryParseExact(state.LastProcessedPeriodKey, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var parsed) || parsed >= todayVietnam)
                    throw new ExternalProviderException("SePay", "Stored reconciliation checkpoint is invalid; review before polling.");
                lastCompleted = parsed;
            }
            var next = lastCompleted.HasValue ? lastCompleted.Value.AddDays(1) : start;
            if (next < start) next = start;
            // One complete date window per run (bounded to 5 pages). Catch up closed dates first.
            // Once caught up, re-scan yesterday every fifth run because providers may post delayed transactions.
            var day = next < todayVietnam ? next :
                (state.RunCount > 0 && state.RunCount % 5 == 0 && todayVietnam.AddDays(-1) >= start ? todayVietnam.AddDays(-1) : todayVietnam);
            var transfers = await _sePayPoller.ReadDayAsync(day, ct);
            int processed = 0;
            foreach (var payload in transfers)
            {
                // Defense in depth at the trust boundary, even for DI-supplied adapter implementations.
                var effective = _payments.NormalizeEffectiveTransferTimeUtc(payload.TransactionDate);
                if (!_payments.VerifyRecipientAccount(payload.AccountNumber) || payload.TransferType != "in" ||
                    payload.TransferAmount <= 0 || payload.TransferAmount > 500_000_000 ||
                    !long.TryParse(payload.Id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var numericId) || numericId <= 0 ||
                    numericId.ToString(System.Globalization.CultureInfo.InvariantCulture) != payload.Id ||
                    !effective.HasValue || DateOnly.FromDateTime(effective.Value.UtcDateTime.AddHours(7)) != day || effective.Value > DateTimeOffset.UtcNow.AddMinutes(2))
                    throw new ExternalProviderException("SePay", "A polled transaction failed recipient, amount, identity or timestamp verification.");
                // Canonical numeric webhook ID + provider name is the existing durable deduplication identity.
                var result = await _checkout.ProcessVerifiedTransferAsync(payload, ct);
                if (!result.Accepted) throw new ExternalProviderException("SePay", "A polled transfer was not durably accepted.");
                if (!result.DuplicateIgnored) processed++;
                _db.ChangeTracker.Clear();
            }
            var checkpoint = day < todayVietnam && (!lastCompleted.HasValue || day > lastCompleted.Value)
                ? day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : state.LastProcessedPeriodKey;
            // Advance only after the entire date window was verified and all transactions committed; stale lease cannot advance cursor.
            var saved = await _db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "ScheduledJobStates" SET "LastProcessedPeriodKey" = {checkpoint}, "LastSucceededAtUtc" = {DateTimeOffset.UtcNow}, "RunCount" = "RunCount" + 1
                WHERE "JobKey" = {key} AND "LeaseOwner" = {owner}
                """, ct);
            if (saved != 1) throw new ExternalProviderException("SePay", "Polling lease lost before checkpoint; next run will reconcile again idempotently.");
            return processed;
        }
        finally
        {
            // A dead process leaves the lease to expire. Failures never advance the cursor or discard verified receipts.
            await _db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "ScheduledJobStates" SET "LeaseOwner" = NULL, "LeaseExpiresAtUtc" = NULL WHERE "JobKey" = {key} AND "LeaseOwner" = {owner}
                """, CancellationToken.None);
        }
    }

    public async Task<int> ReconcileObservedShipmentsAsync(CancellationToken ct)
    {
        var stale = DateTimeOffset.UtcNow.AddMinutes(-5);
        var ids = await _db.Shipments.AsNoTracking().Where(s => s.CarrierMode == CarrierMode.Ghn &&
            (s.DispatchIntentState == DispatchIntentState.UnknownExternal || (s.DispatchIntentState == DispatchIntentState.PendingExternal && s.DispatchInitiatedAtUtc <= stale)))
            .OrderBy(s => s.DispatchInitiatedAtUtc).Select(s => s.Id).Take(50).ToListAsync(ct);
        int processed = 0;
        foreach (var id in ids)
        {
            try
            {
                if (await _checkout.TryReconcileObservedDispatchAsync(id, ct)) processed++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) when (!_shipping.IsSimulated)
            {
                _logger.LogWarning("Authenticated carrier reconciliation failed for shipment {ShipmentId}; intent remains unresolved.", id);
            }
            finally { _db.ChangeTracker.Clear(); }
        }
        if (_shipping.IsSimulated)
        {
            var statusEvents = _externalSimulation.VerifiedCarrierEvents.Values.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id).ToList();
            var eventIds = statusEvents.Select(e => e.Id).ToArray();
            var known = (await _db.WebhookEvents.AsNoTracking().Where(w => w.ProviderName == _shipping.ProviderName && eventIds.Contains(w.ExternalEventId))
                .Select(w => w.ExternalEventId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
            foreach (var status in statusEvents.Where(e => !known.Contains(e.Id)).Take(100))
            {
                if (await _checkout.ProcessObservedCarrierStatusAsync(status, ct)) processed++;
                _db.ChangeTracker.Clear();
            }
        }
        else
        {
            // Poll only existing confirmed GHN parcels, never create/charge/publish anything.
            // Rotate bounded batches to avoid starving later parcels on a large store.
            const int batchSize = 20;
            var eligible = _db.Shipments.AsNoTracking().Where(s => s.CarrierMode == CarrierMode.Ghn &&
                s.DispatchIntentState == DispatchIntentState.Confirmed && s.TrackingCode != null && s.ClientParcelReference != null &&
                (s.Status == ShipmentStatus.Dispatched || s.Status == ShipmentStatus.InTransit || s.Status == ShipmentStatus.DeliveryFailed));
            var count = await eligible.CountAsync(ct);
            if (count > 0)
            {
                var offset = Math.Max(0, Volatile.Read(ref _carrierPollOffset)) % count;
                var parcels = await eligible.OrderBy(s => s.Id).Skip(offset).Take(batchSize)
                    .Select(s => new { s.Id, s.TrackingCode, s.ClientParcelReference }).ToListAsync(ct);
                Volatile.Write(ref _carrierPollOffset, offset + parcels.Count >= count ? 0 : offset + parcels.Count);
                foreach (var parcel in parcels)
                {
                    try
                    {
                        var observed = await _shipping.ObserveShipmentStatusAsync(parcel.TrackingCode!, parcel.ClientParcelReference!, ct);
                        if (observed is not null && await _checkout.ProcessObservedCarrierStatusAsync(observed, ct)) processed++;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception)
                    {
                        // Do not write provider response payload, contact details, or credentials to logs.
                        _logger.LogWarning("Authenticated carrier status poll failed for shipment {ShipmentId}; no change applied.", parcel.Id);
                    }
                    finally { _db.ChangeTracker.Clear(); }
                }
            }
        }
        return processed;
    }

    public async Task<IReadOnlyList<Decorex.Api.Contracts.ActionCenterItemDto>> GetSellerActionCenterQueueAsync(CancellationToken ct)
    {
        var items = new List<Decorex.Api.Contracts.ActionCenterItemDto>();

        var uncertainEmail = await _db.OutboxMessages.AsNoTracking().Where(m => m.Status == OutboxStatus.AmbiguousExternal)
            .OrderByDescending(m => m.CreatedAtUtc).Take(20).Select(m => new { m.Id, m.CreatedAtUtc }).ToListAsync(ct);
        foreach (var m in uncertainEmail)
            items.Add(new("EmailDeliveryReview", "OutboxMessage", m.Id, "Email delivery result uncertain; check provider logs before retrying.", "High", "/seller/settings/integrations", m.CreatedAtUtc));

        var unmatched = await _db.PaymentTransactions
            .Where(t => t.Status == PaymentTransactionStatus.Unmatched)
            .OrderByDescending(t => t.ReceivedAtUtc).Take(20).ToListAsync(ct);
        foreach (var t in unmatched)
            items.Add(new("PaymentException", "PaymentTransaction", t.Id, $"Unmatched transfer {t.AmountVnd:N0} VND ({t.PaymentReference})", "High", "/seller/payments/unmatched", t.ReceivedAtUtc));

        var expiredPartialOrders = await _db.Orders.Where(o => o.Status == OrderStatus.PendingPayment && o.PaidAmountVnd > 0 && o.Obligations.Any(p => p.Status == ObligationStatus.Expired))
            .OrderByDescending(o => o.UpdatedAtUtc).Take(20).ToListAsync(ct);
        foreach (var order in expiredPartialOrders)
            items.Add(new("PaymentException", "Order", order.Id, "Partially paid order expired; funds require reconciliation", "High", $"/seller/orders/{order.Id}", order.UpdatedAtUtc));

        var pendingCustoms = await _db.CustomDesignRequests
            .Where(r => r.Status == CustomRequestStatus.Submitted || r.Status == CustomRequestStatus.DesignApproved)
            .OrderByDescending(r => r.UpdatedAtUtc).Take(20).ToListAsync(ct);
        foreach (var r in pendingCustoms)
            items.Add(new("CustomDesign", "CustomDesignRequest", r.Id, $"Custom request needs action: {r.Title} ({r.Status})", "Medium", $"/seller/custom-requests/{r.Id}", r.UpdatedAtUtc));

        var pendingAddr = await _db.AddressAmendmentRequests
            .Where(a => a.Status == "PendingSellerReview")
            .OrderByDescending(a => a.CreatedAtUtc).Take(20).ToListAsync(ct);
        foreach (var a in pendingAddr)
            items.Add(new("AddressAmendment", "AddressAmendmentRequest", a.Id, $"Pre-handoff address change requested for order {a.OrderId}", "High", $"/seller/orders/{a.OrderId}", a.CreatedAtUtc));

        var openCases = await _db.AfterSalesCases
            .Where(c => c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview || c.Status == AfterSalesStatus.InspectionPending)
            .OrderByDescending(c => c.UpdatedAtUtc).Take(20).ToListAsync(ct);
        foreach (var c in openCases)
            items.Add(new("AfterSales", "AfterSalesCase", c.Id, $"{c.Type} case ({c.Status}): {c.Reason}", "High", $"/seller/after-sales/{c.Id}", c.UpdatedAtUtc));

        var pendingCod = await _db.Shipments
            .Where(s => s.CodStatus == CodStatus.CollectedPendingRemittance)
            .OrderByDescending(s => s.DeliveredAtUtc).Take(20).ToListAsync(ct);
        foreach (var s in pendingCod)
            items.Add(new("CodRemittance", "Shipment", s.Id, $"COD {s.CodExpectedVnd:N0} VND awaiting remittance ({s.TrackingCode})", "Medium", $"/seller/orders/{s.OrderId}", s.DeliveredAtUtc ?? s.CreatedAtUtc));

        var lowStock = await _db.ProductVariants.Include(v => v.Product)
            .Where(v => v.IsActive && !v.Product.IsDiscontinued && (v.OnHandQty - v.ReservedQty - v.CommittedQty) <= v.LowStockThreshold)
            .Take(20).ToListAsync(ct);
        foreach (var v in lowStock)
            items.Add(new("LowStock", "ProductVariant", v.Id, $"Low stock: {v.Sku} ({Math.Max(0, v.OnHandQty - v.ReservedQty - v.CommittedQty)} available)", "Normal", $"/seller/catalog/{v.ProductId}", DateTimeOffset.UtcNow));

        return items.OrderByDescending(i => i.Urgency == "High").ThenByDescending(i => i.CreatedAtUtc).ToList();
    }

    public async Task<SellerActionCenterDto> GetSellerActionCenterAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var unmatched = await _db.PaymentTransactions.CountAsync(t => t.Status == PaymentTransactionStatus.Unmatched, ct);
        var pendingCustom = await _db.CustomDesignRequests.CountAsync(r =>
            r.Status == CustomRequestStatus.Submitted || r.Status == CustomRequestStatus.InDiscussion || r.Status == CustomRequestStatus.DesignApproved, ct);
        var openCases = await _db.AfterSalesCases.CountAsync(c => c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview, ct);
        var pendingCod = await _db.Shipments.CountAsync(s => s.CodStatus == CodStatus.CollectedPendingRemittance, ct);
        var lowStock = await _db.ProductVariants.CountAsync(v => v.IsActive && (v.OnHandQty - v.ReservedQty - v.CommittedQty) <= v.LowStockThreshold, ct);
        var expiredRes = await _db.StockReservations.CountAsync(r => !r.IsCommitted && !r.IsReleased && r.ExpiresAtUtc <= now, ct);

        return new SellerActionCenterDto(unmatched, pendingCustom, openCases, pendingCod, lowStock, expiredRes);
    }

    public async Task<IReadOnlyList<UnmatchedPaymentDto>> ListUnmatchedPaymentsAsync(CancellationToken ct) =>
        await _db.PaymentTransactions
            .Where(t => t.Status == PaymentTransactionStatus.Unmatched)
            .OrderByDescending(t => t.ReceivedAtUtc)
            .Select(t => new UnmatchedPaymentDto(t.Id, t.ProviderName, t.ProviderTransactionId, t.PaymentReference, t.AmountVnd, t.IsSimulated, t.ReceivedAtUtc, t.ParentPaymentTransactionId))
            .ToListAsync(ct);

    public async Task<UnmatchedPaymentDto> ReconcileUnmatchedPaymentAsync(
        Guid transactionId,
        string sellerId,
        ReconcilePaymentRequest req,
        CancellationToken ct)
    {
        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);
        // Consistent lock ordering: global stock lock FIRST, then per-order lock
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var orderBytes = req.OrderId.ToByteArray();
        var orderLockKey = BitConverter.ToInt64(orderBytes, 0) ^ BitConverter.ToInt64(orderBytes, 8);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({orderLockKey});", ct);

        // Re-read AFTER acquiring locks
        var txRecord = await _db.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, ct)
            ?? throw new KeyNotFoundException("Payment transaction not found.");
        if (_env.IsProduction() && txRecord.IsSimulated)
            throw new DomainException("SIMULATED_PAYMENT_FORBIDDEN", "A simulated transaction cannot be reconciled to a production order.", StatusCodes.Status409Conflict);
        if (_env.IsProduction() && string.IsNullOrWhiteSpace(req.Notes))
            throw new DomainException("RECONCILIATION_EVIDENCE_REQUIRED", "Record the verified transfer evidence before reconciliation.");
        if (txRecord.Status != PaymentTransactionStatus.Unmatched)
        {
            throw new DomainException("ALREADY_RECONCILED", "This payment transaction is not in Unmatched status.", StatusCodes.Status409Conflict);
        }

        var order = await _db.Orders
            .Include(o => o.Obligations)
            .FirstOrDefaultAsync(o => o.Id == req.OrderId, ct)
            ?? throw new KeyNotFoundException("Target order not found.");

        if (order.Status == OrderStatus.Cancelled)
        {
            throw new DomainException("ORDER_CANCELLED", "Cannot reconcile unmatched payment onto a cancelled order.", StatusCodes.Status409Conflict);
        }

        // Derived excess originally tied to an order must not be silently allocated to another customer's order.
        if (txRecord.ParentPaymentTransactionId.HasValue)
        {
            var parent = await _db.PaymentTransactions.AsNoTracking().SingleAsync(t => t.Id == txRecord.ParentPaymentTransactionId.Value, ct);
            if (parent.OrderId.HasValue && !await _db.Orders.AnyAsync(o => o.Id == parent.OrderId && o.CustomerId == order.CustomerId, ct))
                throw new DomainException("PAYMENT_CUSTOMER_MISMATCH", "A linked excess cannot be allocated to another account without separate verified reconciliation.", StatusCodes.Status409Conflict);
        }
        var targetOb = order.Obligations
            .Where(o => !o.IsEstimateOnly && o.Type != ObligationType.CodBalance && (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid))
            .OrderBy(o => o.CreatedAtUtc)
            .FirstOrDefault();

        if (targetOb is null)
        {
            throw new DomainException("NO_PENDING_OBLIGATION",
                "Target order has no pending or partially-paid obligation; unmatched funds remain preserved in Action Center.",
                StatusCodes.Status409Conflict);
        }

        var remaining = Math.Max(0, targetOb.AmountVnd - targetOb.PaidAmountVnd);
        var alloc = Math.Min(txRecord.AmountVnd, remaining);
        if (alloc <= 0)
        {
            throw new DomainException("NO_PENDING_OBLIGATION",
                "Target obligation has zero remaining unpaid balance; unmatched funds remain preserved in Action Center.",
                StatusCodes.Status409Conflict);
        }

        txRecord.OrderId = order.Id;
        txRecord.Status = PaymentTransactionStatus.Verified;

        _db.PaymentAllocations.Add(new PaymentAllocation
        {
            PaymentTransactionId = txRecord.Id,
            PaymentObligationId = targetOb.Id,
            AllocatedAmountVnd = alloc
        });
        targetOb.PaidAmountVnd += alloc;
        targetOb.Status = targetOb.PaidAmountVnd >= targetOb.AmountVnd ? ObligationStatus.Paid : ObligationStatus.PartiallyPaid;

        // Preserve any overpayment excess as a separate Unmatched receipt in Action Center (never silently drop funds!)
        var excessVnd = txRecord.AmountVnd - alloc;
        if (excessVnd > 0)
        {
            _db.PaymentTransactions.Add(new PaymentTransaction
            {
                OrderId = null,
                ProviderName = txRecord.ProviderName,
                ProviderTransactionId = $"derived:{txRecord.Id:N}",
                ParentPaymentTransactionId = txRecord.Id,
                PaymentReference = $"EXCESS:{order.OrderNumber}:{txRecord.PaymentReference}",
                AmountVnd = excessVnd,
                Status = PaymentTransactionStatus.Unmatched,
                IsSimulated = txRecord.IsSimulated,
                RawPayloadJson = JsonSerializer.Serialize(new { SourceTransactionId = txRecord.Id, order.OrderNumber, AllocatedVnd = alloc, ExcessVnd = excessVnd })
            });
        }

        // Financial invariant: increment order.PaidAmountVnd ONLY by allocated amount
        order.PaidAmountVnd += alloc;
        if (order.Status == OrderStatus.PendingPayment && targetOb.Status == ObligationStatus.Paid &&
            order.Obligations.Where(o => !o.IsEstimateOnly && (o.Type is ObligationType.FixedDeposit or ObligationType.MadeToOrderDeposit or ObligationType.FixedBalance)).All(o => o.Status == ObligationStatus.Paid))
        {
            order.Status = OrderStatus.Confirmed;
            var resList = await _db.StockReservations.Where(r => r.OrderId == order.Id && !r.IsCommitted && !r.IsReleased).ToListAsync(ct);
            foreach (var r in resList)
            {
                r.IsCommitted = true;
                if (!r.IsBackorderAllocation)
                {
                    var variant = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
                    if (variant is not null)
                    {
                        variant.ReservedQty = Math.Max(0, variant.ReservedQty - r.Quantity);
                        variant.CommittedQty += r.Quantity;
                        _db.InventoryMovements.Add(new InventoryMovement
                        {
                            VariantId = variant.Id,
                            MovementType = InventoryMovementType.Commit,
                            QuantityDelta = 0,
                            OnHandAfter = variant.OnHandQty,
                            ReservedAfter = variant.ReservedQty,
                            BackorderUsedAfter = variant.BackorderUsedQty,
                            ReferenceType = "Order",
                            ReferenceId = order.OrderNumber,
                            Reason = "Unmatched payment reconciled: hold promoted to committed unshipped",
                            ActorUserId = sellerId
                        });
                    }
                }
            }
        }
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "PaymentTransaction",
            EntityId = txRecord.Id.ToString(),
            Action = "ReconcileUnmatchedPayment",
            DetailsJson = JsonSerializer.Serialize(new { req.OrderId, txRecord.AmountVnd, AllocatedVnd = alloc, ExcessVnd = excessVnd, req.Notes })
        });

        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N12", txRecord.Id.ToString(), "Order", order.Id.ToString(),
            $"/account/orders/{order.Id}", "Thanh toán đã được đối soát", "Payment reconciled", CommerceNotifications.EmailMode.Essential, ct);
        if (excessVnd > 0 || targetOb.Status == ObligationStatus.PartiallyPaid)
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N13", txRecord.Id.ToString(), "Order", order.Id.ToString(),
                $"/seller/orders/{order.Id}", "Thanh toán cần đối soát thêm", "Payment has outstanding reconciliation", CommerceNotifications.EmailMode.None, ct);
        await CustomCommitmentDeadline.StageAsync(_db, order, DateTimeOffset.UtcNow, ct);
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);

        await _db.SaveChangesAsync(ct);
        await dbTx.CommitAsync(ct);

        return new UnmatchedPaymentDto(txRecord.Id, txRecord.ProviderName, txRecord.ProviderTransactionId,
            txRecord.PaymentReference, txRecord.AmountVnd, txRecord.IsSimulated, txRecord.ReceivedAtUtc, txRecord.ParentPaymentTransactionId);
    }

    public async Task<int> ReleaseExpiredReservationsAsync(CancellationToken ct)
    {
        await using var dbTx = await _db.Database.BeginTransactionAsync(ct);
        // Acquire global stock lock FIRST so expiry never races with PlaceOrderAsync or ProcessSePayWebhookAsync (X16)!
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);

        var now = DateTimeOffset.UtcNow;
        var affectedOrderIds = await _db.StockReservations.Where(r => !r.IsCommitted && !r.IsReleased && r.ExpiresAtUtc <= now)
            .Select(r => r.OrderId).Union(_db.PaymentObligations.Where(o => !o.IsEstimateOnly && (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid)
                && o.ExpiresAtUtc.HasValue && o.ExpiresAtUtc <= now).Select(o => o.OrderId))
            .OrderBy(id => id).Take(100).ToListAsync(ct);
        if (affectedOrderIds.Count == 0) { await dbTx.CommitAsync(ct); return 0; }
        var ordersById = await _db.Orders.Include(o => o.Obligations).Where(o => affectedOrderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        var expiringInitialOrders = ordersById.Values.Where(o => o.Status == OrderStatus.PendingPayment).Select(o => o.Id).ToList();
        var expired = await _db.StockReservations.Where(r => affectedOrderIds.Contains(r.OrderId) && !r.IsCommitted && !r.IsReleased &&
            (r.ExpiresAtUtc <= now || expiringInitialOrders.Contains(r.OrderId))).ToListAsync(ct);

        int releasedCount = 0;
        foreach (var affectedId in affectedOrderIds)
        {
            ordersById.TryGetValue(affectedId, out var order);
            var orderRef = order?.OrderNumber ?? affectedId.ToString();
            var group = expired.Where(r => r.OrderId == affectedId);

            // Bounded reservation (Spec §G / C24): release expired uncommitted holds ONCE (no indefinite hold!)
            foreach (var r in group)
            {
                var variant = await _db.ProductVariants.FindAsync(new object[] { r.VariantId }, ct);
                if (variant is not null)
                {
                    if (r.IsBackorderAllocation)
                        variant.BackorderUsedQty = Math.Max(0, variant.BackorderUsedQty - r.Quantity);
                    else
                        variant.ReservedQty = Math.Max(0, variant.ReservedQty - r.Quantity);

                    _db.InventoryMovements.Add(new InventoryMovement
                    {
                        VariantId = variant.Id,
                        MovementType = InventoryMovementType.Release,
                        QuantityDelta = r.Quantity,
                        OnHandAfter = variant.OnHandQty,
                        ReservedAfter = variant.ReservedQty,
                        BackorderUsedAfter = variant.BackorderUsedQty,
                        ReferenceType = "OrderExpiry",
                        ReferenceId = orderRef,
                        Reason = order is not null && order.PaidAmountVnd > 0
                            ? "Expired hold released for partially-paid order (exception logged for Action Center)"
                            : "Expired hold released for unpaid order",
                        ActorUserId = "system:expiry-worker"
                    });
                }
                r.IsReleased = true;
                releasedCount++;
            }

            if (order is null) continue;

            if (order.Status == OrderStatus.PendingPayment && order.PaidAmountVnd == 0)
            {
                // Fully unpaid expiry -> cancel order, expire pending obligations, restore vouchers ONCE, revert custom link
                order.Status = OrderStatus.Cancelled;
                order.UpdatedAtUtc = now;
                await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N15", $"{order.Id}:expired", "Order", order.Id.ToString(),
                    $"/account/orders/{order.Id}", "Đơn hàng đã hết hạn thanh toán", "Order payment period expired", CommerceNotifications.EmailMode.Optional, ct);
                foreach (var ob in order.Obligations.Where(o => o.Status == ObligationStatus.Pending))
                {
                    ob.Status = ObligationStatus.Expired;
                }

                // Restore voucher usage & redemptions ONCE (X02 / CORE-05)
                var redemptions = await _db.VoucherRedemptions.Where(vr => vr.OrderId == order.Id).ToListAsync(ct);
                if (redemptions.Count > 0)
                {
                    var voucherIds = redemptions.Select(vr => vr.VoucherId).Distinct().ToList();
                    var vouchers = await _db.Vouchers.Where(v => voucherIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
                    foreach (var vr in redemptions)
                    {
                        if (vouchers.TryGetValue(vr.VoucherId, out var vch))
                        {
                            vch.UsedCount = Math.Max(0, vch.UsedCount - 1);
                        }
                    }
                    _db.VoucherRedemptions.RemoveRange(redemptions);
                    foreach (var redemption in redemptions)
                        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N34", $"{redemption.Id}:restored",
                            "Voucher", redemption.VoucherId.ToString(), "/account/vouchers", "Lượt dùng voucher đã được hoàn lại", "Voucher use restored", CommerceNotifications.EmailMode.Optional, ct);
                }

                if (order.LargeQuantityRequestId.HasValue)
                {
                    var bulk = await _db.LargeQuantityRequests.SingleOrDefaultAsync(r => r.Id == order.LargeQuantityRequestId && r.ConvertedOrderId == order.Id, ct);
                    if (bulk is not null) bulk.ConvertedOrderId = null;
                }

                // Revert custom design ConvertedOrderId so customer is not permanently locked out
                var linkedCustom = await _db.CustomDesignRequests.FirstOrDefaultAsync(c => c.ConvertedOrderId == order.Id, ct);
                if (linkedCustom is not null)
                {
                    linkedCustom.ConvertedOrderId = null;
                    linkedCustom.Status = CustomRequestStatus.QuoteAccepted;
                    linkedCustom.UpdatedAtUtc = now;
                }
            }
            else if (order.Status == OrderStatus.PendingPayment && order.PaidAmountVnd > 0)
            {
                // Partially-paid expiry (Spec §G / C24): retain verified PaidAmountVnd, expire unpaid obligations,
                // do NOT silently cancel or forfeit money, and log explicit actionable exception for Seller Action Center!
                foreach (var ob in order.Obligations.Where(o => o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid))
                {
                    ob.Status = ObligationStatus.Expired;
                }
                order.UpdatedAtUtc = now;
                await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N13", $"{order.Id}:partial-expiry", "Order", order.Id.ToString(),
                    $"/account/orders/{order.Id}", "Thanh toán một phần cần đối soát", "Partial payment expired; reconciliation required", CommerceNotifications.EmailMode.None, ct);
                await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N13", $"{order.Id}:partial-expiry", "Order", order.Id.ToString(),
                    $"/seller/orders/{order.Id}", "Thanh toán một phần đã hết hạn", "Partial payment deadline expired", CommerceNotifications.EmailMode.None, ct);

                _db.AuditEvents.Add(new AuditEvent
                {
                    ActorUserId = "system:expiry-worker",
                    ActorRole = "System",
                    EntityType = "Order",
                    EntityId = order.Id.ToString(),
                    Action = "PartialPaymentExpiredException",
                    DetailsJson = JsonSerializer.Serialize(new
                    {
                        order.OrderNumber,
                        order.PaidAmountVnd,
                        order.TotalAmountVnd,
                        Reason = "Payment hold expired after partial payment; verified funds retained for Seller re-quote or refund."
                    })
                });
            }
            else
            {
                // Later confirmed obligations also expire even if no stock hold exists; never cancel a fulfilled/confirmed order or erase receipts.
                foreach (var ob in order.Obligations.Where(o => !o.IsEstimateOnly && (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid) && o.ExpiresAtUtc <= now))
                {
                    ob.Status = ObligationStatus.Expired;
                    var family = ob.PaidAmountVnd > 0 ? "N13" : "N15";
                    await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, family, $"{ob.Id}:expired", "PaymentObligation", ob.Id.ToString(),
                        $"/account/orders/{order.Id}", "Khoản thanh toán đã hết hạn", "Payment obligation expired", CommerceNotifications.EmailMode.Optional, ct);
                    if (ob.PaidAmountVnd > 0)
                        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N13", $"{ob.Id}:expired", "PaymentObligation", ob.Id.ToString(),
                            $"/seller/orders/{order.Id}", "Khoản thanh toán hết hạn cần đối soát", "Expired partial obligation requires reconciliation", CommerceNotifications.EmailMode.None, ct);
                }
            }
        }

        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);

        await _db.SaveChangesAsync(ct);
        await dbTx.CommitAsync(ct);
        return releasedCount;
    }

    public async Task<int> AutoCompleteDeliveredOrdersAsync(int autoCompleteDays, CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(0, autoCompleteDays));
        var deliveredOrders = await _db.Orders
            .Include(o => o.Shipments)
            .Include(o => o.Obligations)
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
            if (order.Shipments.Count == 0 || order.Shipments.Any(s => s.Status != ShipmentStatus.Delivered || !s.DeliveredAtUtc.HasValue || s.DeliveredAtUtc.Value > cutoff ||
                (s.CarrierMode == CarrierMode.ManualAlternate && !s.CustomerConfirmedReceipt)))
                continue;
            // Require all customer obligations settled & COD collected before auto-completing and writing SpendLedger!
            if (order.PaidAmountVnd < order.TotalAmountVnd ||
                order.Obligations.Any(o => o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid or ObligationStatus.AwaitingCustomerApproval) ||
                order.Shipments.Any(s => s.CodExpectedVnd > 0 && s.CodStatus == CodStatus.PendingCollection))
                continue;

            order.Status = OrderStatus.Completed;
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;

            // Record positive net merchandise spend (EXCLUDING shipping!) into signed SpendLedger (C26 / O-S05)
            var netGoodsVnd = Math.Max(0, order.SubtotalVnd - order.VoucherDiscountVnd);
            var (weekKey, monthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(order.UpdatedAtUtc);
            var ledgerKey = $"order-complete:{order.Id:N}";
            if (netGoodsVnd > 0 && !await _db.SpendLedgerEntries.AnyAsync(e => e.IdempotencyKey == ledgerKey, ct))
            {
                _db.SpendLedgerEntries.Add(new SpendLedgerEntry
                {
                    CustomerId = order.CustomerId,
                    OrderId = order.Id,
                    SignedAmountVnd = netGoodsVnd,
                    PeriodWeekKey = weekKey,
                    PeriodMonthKey = monthKey,
                    Reason = $"Completed order {order.OrderNumber} net merchandise",
                    IdempotencyKey = ledgerKey,
                    OccurredAtUtc = order.UpdatedAtUtc,
                RecordedAtUtc = DateTimeOffset.UtcNow
                });
            }

            await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N26", order.Id.ToString(),
                "Order", order.Id.ToString(), $"/account/orders/{order.Id}", "Đơn hàng đã hoàn tất", "Order completed", CommerceNotifications.EmailMode.Optional, ct);
            completedCount++;
        }

        if (completedCount > 0) await _db.SaveChangesAsync(ct);
        return completedCount;
    }

    public async Task RecordOperationalIncidentAsync(string jobName, string? errorType, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"operational-incident:{jobName}"));
        var lockKey = BitConverter.ToInt64(bytes, 0);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
        var key = $"incident:{jobName}";
        var existing = await _db.ScheduledJobStates.FindAsync(new object[] { key }, ct);
        if (errorType is null)
        {
            if (existing is not null && existing.LastFailedAtUtc.HasValue && (!existing.LastSucceededAtUtc.HasValue || existing.LastFailedAtUtc > existing.LastSucceededAtUtc))
            {
                existing.LastSucceededAtUtc = DateTimeOffset.UtcNow;
                existing.LastError = null;
                await _db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return;
        }
        if (existing is null) { existing = new ScheduledJobState { JobKey = key }; _db.ScheduledJobStates.Add(existing); }
        var newEpisode = existing.LastFailedAtUtc is null || (existing.LastSucceededAtUtc.HasValue && existing.LastSucceededAtUtc >= existing.LastFailedAtUtc);
        existing.LastFailedAtUtc = DateTimeOffset.UtcNow;
        existing.LastError = errorType; // exception type only, no provider response, secret or customer payload
        if (newEpisode)
        {
            existing.RunCount++;
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Owner, "N40", $"{key}:{existing.RunCount}", "ScheduledJob", key,
                "/owner/dashboard", "Tác vụ vận hành cần kiểm tra", "Operational job requires attention", CommerceNotifications.EmailMode.None, ct);
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> PublishDuePoliciesAsync(DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var docs = await _db.PolicyDocuments.Include(d => d.Versions)
            .Where(d => d.Versions.Any(v => !v.IsPublished && v.VersionNumber > d.PublishedVersionNumber && v.EffectiveAtUtc.HasValue && v.EffectiveAtUtc <= now))
            .OrderBy(d => d.Id).Take(30).ToListAsync(ct);
        var count = 0;
        foreach (var doc in docs)
        {
            var current = doc.Versions.Where(v => !v.IsPublished && v.VersionNumber > doc.PublishedVersionNumber && v.EffectiveAtUtc.HasValue && v.EffectiveAtUtc <= now)
                .OrderByDescending(v => v.VersionNumber).First();
            await PolicyPublication.ActivateAsync(_db, doc, current, now, ct);
            count++;
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }

    public async Task<int> PublishDueCmsAsync(DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var due = await (from block in _db.CmsBlocks join version in _db.CmsBlockVersions on block.Id equals version.CmsBlockId
            where !version.IsPublished && version.VersionNumber > block.PublishedVersionNumber && version.EffectiveAtUtc.HasValue && version.EffectiveAtUtc <= now
                && !_db.CmsBlockVersions.Any(v => v.CmsBlockId == block.Id && v.VersionNumber > version.VersionNumber && v.EffectiveAtUtc.HasValue && v.EffectiveAtUtc <= now)
            select new { block, version }).OrderBy(x => x.version.EffectiveAtUtc).Take(30).ToListAsync(ct);
        foreach (var item in due) EngagementAndSupportService.ApplyCmsVersion(item.block, item.version, now);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return due.Count;
    }

    public Task<int> DispatchPendingOutboxMessagesAsync(CancellationToken ct) =>
        DispatchPendingOutboxMessagesAsync(workerId: null, nowOverrideUtc: null, ct: ct);

    /// <summary>
    /// Wave 3C / J13: Durable outbox dispatcher with atomic PostgreSQL FOR UPDATE SKIP LOCKED claiming,
    /// per-row lease + monotonic fencing token, pre-send authorization/consent/fresh-email verification,
    /// redacted diagnostics, exponential backoff, and ambiguous external delivery tracking.
    /// </summary>
    public async Task<int> DispatchPendingOutboxMessagesAsync(string? workerId, DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        var resolvedWorker = string.IsNullOrWhiteSpace(workerId) ? $"worker-{Guid.NewGuid():N}"[..18] : workerId.Trim();
        var requiredEmailMode = _email.IsSimulated ? "LocalSimulation" : "Smtp";
        if (!_email.IsSimulated && !_configuration.GetValue<bool>("LiveProviders:SmtpIntegrationVerified")) return 0;
        if (!await _db.StoreSettings.AsNoTracking().AnyAsync(s => s.EmailProviderMode == requiredEmailMode, ct))
            return 0; // Leave queued essential deliveries intact; don't send to a disabled provider.


        // PHASE 1 (Atomic claim inside short DB transaction with FOR UPDATE SKIP LOCKED)
        var claimed = new List<(Guid Id, long FencingToken, int AttemptCount, string EventType, string? RecipientUserId, string? RecipientEmail, string? Subject, string? BodyText, bool IsMarketing, bool RequiresTransactionalEmailConsent, string? RequiredRole, Guid? WishlistVariantId, string PayloadJson)>();
        await using (var claimTx = await _db.Database.BeginTransactionAsync(ct))
        {
            var rows = await _db.OutboxMessages
                .FromSqlInterpolated($@"
                    SELECT * FROM ""OutboxMessages""
                    WHERE NOT ""Dispatched"" AND NOT ""DeadLettered""
                      AND ""Status"" IN (0, 1)
                      AND ""AttemptCount"" < 5
                      AND (""NextAttemptAtUtc"" IS NULL OR ""NextAttemptAtUtc"" <= {now})
                      AND (""Status"" <> 1 OR ""LeaseExpiresAtUtc"" IS NULL OR ""LeaseExpiresAtUtc"" <= {now})
                    ORDER BY ""CreatedAtUtc"" ASC
                    LIMIT 25
                    FOR UPDATE SKIP LOCKED")
                .ToListAsync(ct);

            if (rows.Count == 0)
            {
                await claimTx.CommitAsync(ct);
                return 0;
            }

            foreach (var msg in rows)
            {
                msg.Status = OutboxStatus.Claimed;
                msg.ClaimedByWorkerId = resolvedWorker;
                msg.LeaseExpiresAtUtc = now.AddSeconds(60);
                msg.FencingToken += 1;
                msg.AttemptCount += 1;
                claimed.Add((msg.Id, msg.FencingToken, msg.AttemptCount, msg.EventType, msg.RecipientUserId, msg.RecipientEmail, msg.Subject, msg.BodyText, msg.IsMarketing, msg.RequiresTransactionalEmailConsent, msg.RequiredRole, msg.WishlistVariantId, msg.PayloadJson));
            }
            await _db.SaveChangesAsync(ct);
            await claimTx.CommitAsync(ct);
        }

        // PHASE 2 & 3 (Pre-send re-authorization/consent check + send OUTSIDE lock + fenced update)
        int dispatched = 0;
        foreach (var item in claimed)
        {
            var targetEmail = item.RecipientEmail;
            if (!string.IsNullOrWhiteSpace(item.RecipientUserId))
            {
                var user = await _db.Users.AsNoTracking()
                    .Where(u => u.Id == item.RecipientUserId)
                    .Select(u => new { u.IsActive, u.ClosedAtUtc, u.Email, u.EmailConfirmed, u.MarketingOptIn, u.TransactionalEmailOptIn })
                    .FirstOrDefaultAsync(ct);

                if (user is null || (!user.IsActive && !(item.EventType == "N02" && user.ClosedAtUtc == null)))
                {
                    await _db.OutboxMessages
                        .Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(m => m.Status, OutboxStatus.Suppressed)
                            .SetProperty(m => m.DeadLettered, true)
                            .SetProperty(m => m.LastError, "Suppressed: recipient account inactive or revoked."), ct);
                    continue;
                }

                if ((item.IsMarketing && !user.MarketingOptIn) ||
                    (item.RequiresTransactionalEmailConsent && (!user.TransactionalEmailOptIn || !user.EmailConfirmed)) ||
                    (item.RequiredRole is not null && !await (from assignment in _db.UserRoles
                        join role in _db.Roles on assignment.RoleId equals role.Id
                        where assignment.UserId == item.RecipientUserId && role.Name == item.RequiredRole
                        select assignment).AnyAsync(ct)))
                {
                    await _db.OutboxMessages
                        .Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(m => m.Status, OutboxStatus.Suppressed)
                            .SetProperty(m => m.DeadLettered, true)
                            .SetProperty(m => m.LastError, "Suppressed: current recipient role or channel consent does not permit delivery."), ct);
                    continue;
                }

                if (item.WishlistVariantId.HasValue && !await (from wish in _db.WishlistItems
                    join variant in _db.ProductVariants on wish.VariantId equals variant.Id
                    join product in _db.Products on variant.ProductId equals product.Id
                    where wish.CustomerId == item.RecipientUserId && wish.VariantId == item.WishlistVariantId.Value && wish.NotifyEmailOnRestock
                        && variant.IsActive && product.IsPublished && !product.IsDiscontinued && product.Kind != ProductKind.CustomTemplate
                        && (variant.OnHandQty - variant.ReservedQty - variant.CommittedQty > 0 || (variant.AllowBackorder && variant.BackorderCapacityLimit > variant.BackorderUsedQty))
                    select wish.Id).AnyAsync(ct))
                {
                    await _db.OutboxMessages.Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(updates => updates.SetProperty(m => m.Status, OutboxStatus.Suppressed)
                            .SetProperty(m => m.DeadLettered, true).SetProperty(m => m.LastError, "Suppressed: wishlist subscription or availability changed."), ct);
                    continue;
                }

                if (item.EventType != "EmailVerificationOtp" && !string.IsNullOrWhiteSpace(user.Email))
                {
                    targetEmail = user.Email; // Honor updated email address!
                }
            }

            OtpDeliveryPayload? otpPayload = null;
            if (item.EventType == "EmailVerificationOtp")
            {
                try { otpPayload = JsonSerializer.Deserialize<OtpDeliveryPayload>(item.PayloadJson); }
                catch (JsonException) { }
                var challenge = otpPayload is null || otpPayload.TokenId == Guid.Empty || string.IsNullOrWhiteSpace(otpPayload.ProtectedCode) ? null :
                    await _db.EmailVerificationTokens.AsNoTracking().SingleOrDefaultAsync(t => t.Id == otpPayload.TokenId && t.UserId == item.RecipientUserId &&
                        t.ConsumedAtUtc == null && t.ExpiresAtUtc > now && t.AttemptCount < t.MaxAttempts, ct);
                if (challenge is null || !string.Equals(challenge.Email, item.RecipientEmail, StringComparison.OrdinalIgnoreCase) ||
                    (challenge.Purpose == "PasswordReset" && !await _db.Users.AnyAsync(u => u.Id == challenge.UserId && u.IsActive && u.Email == challenge.Email, ct)))
                {
                    await _db.OutboxMessages.Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, OutboxStatus.Suppressed).SetProperty(m => m.DeadLettered, true)
                            .SetProperty(m => m.LastError, "Suppressed: no current deliverable verification challenge.")
                            .SetProperty(m => m.PayloadJson, "{}"), ct);
                    continue;
                }
                targetEmail = challenge.Email; // Email changes go to the new verified challenge destination, not the old account email.
            }

            string? invitationSecret = null;
            string? resetSecret = null;
            if (item.EventType == "SellerInvitation")
            {
                InvitationDeliveryPayload? invite = null;
                try { invite = JsonSerializer.Deserialize<InvitationDeliveryPayload>(item.PayloadJson); } catch (JsonException) { }
                var row = invite is null || string.IsNullOrWhiteSpace(invite.ProtectedToken) ? null : await _db.SellerInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == invite.InvitationId && i.RevokedAtUtc == null && i.AcceptedAtUtc == null && i.ExpiresAtUtc > now, ct);
                if (row is null || !string.Equals(row.Email, targetEmail, StringComparison.OrdinalIgnoreCase))
                {
                    await _db.OutboxMessages.Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, OutboxStatus.Suppressed).SetProperty(m => m.DeadLettered, true).SetProperty(m => m.PayloadJson, "{}").SetProperty(m => m.LastError, "Suppressed: invitation no longer active."), ct);
                    continue;
                }
                invitationSecret = invite!.ProtectedToken;
            }
            if (item.EventType == "PasswordResetChallenge")
            {
                PasswordResetDeliveryPayload? reset = null;
                try { reset = JsonSerializer.Deserialize<PasswordResetDeliveryPayload>(item.PayloadJson); } catch (JsonException) { }
                var resetUser = await _users.FindByIdAsync(item.RecipientUserId ?? "");
                if (reset is not null && !string.IsNullOrWhiteSpace(reset.ProtectedToken) && resetUser is not null && resetUser.IsActive && string.Equals(resetUser.Email, item.RecipientEmail, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var token = _passwordResetProtector.Unprotect(reset.ProtectedToken);
                        if (await _users.VerifyUserTokenAsync(resetUser, _users.Options.Tokens.PasswordResetTokenProvider, "ResetPassword", token)) resetSecret = reset.ProtectedToken;
                    }
                    catch (System.Security.Cryptography.CryptographicException) { }
                }
                if (resetSecret is null)
                {
                    await _db.OutboxMessages.Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                        .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, OutboxStatus.Suppressed).SetProperty(m => m.DeadLettered, true).SetProperty(m => m.PayloadJson, "{}").SetProperty(m => m.LastError, "Suppressed: password reset token no longer valid."), ct);
                    continue;
                }
            }

            if (string.IsNullOrWhiteSpace(targetEmail))
            {
                await _db.OutboxMessages
                    .Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, OutboxStatus.DeadLettered)
                        .SetProperty(m => m.DeadLettered, true)
                        .SetProperty(m => m.LastError, "Missing recipient email address."), ct);
                continue;
            }

            try
            {
                var subject = string.IsNullOrWhiteSpace(item.Subject) ? $"Decorex Notification: {item.EventType}" : item.Subject;
                var body = string.IsNullOrWhiteSpace(item.BodyText) ? $"Event {item.EventType} recorded." : item.BodyText;
                if (otpPayload is not null)
                    body = $"Your six-digit verification code is: {_otpDeliveryProtector.Unprotect(otpPayload.ProtectedCode)}. Do not share this code.";
                if (invitationSecret is not null) body = $"Bạn được mời làm người bán Decorex. Mở website của cửa hàng, chọn Đăng nhập > Đã được mời làm người bán, nhập email nhận thư và mã mời: {_inviteDeliveryProtector.Unprotect(invitationSecret)}. Mã có hạn 24 giờ, chỉ dùng một lần. Không chia sẻ mã.";
                if (resetSecret is not null) body = $"Password reset token: {_passwordResetProtector.Unprotect(resetSecret)}. Do not share it.";
                await _email.SendAsync(targetEmail, subject, body, ct);

                var updated = await _db.OutboxMessages
                    .Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, OutboxStatus.Dispatched)
                        .SetProperty(m => m.Dispatched, true)
                        .SetProperty(m => m.DispatchedAtUtc, DateTimeOffset.UtcNow)
                        .SetProperty(m => m.LeaseExpiresAtUtc, (DateTimeOffset?)null)
                        .SetProperty(m => m.LastError, (string?)null)
                        .SetProperty(m => m.PayloadJson, m => (item.EventType == "EmailVerificationOtp" || item.EventType == "SellerInvitation" || item.EventType == "PasswordResetChallenge") ? "{}" : m.PayloadJson), ct);
                if (updated > 0) dispatched++;
            }
            catch (Exception ex)
            {
                var isAmbiguous = ex is EmailDeliveryUnknownException || ex.Message.Contains("after sink accept", StringComparison.OrdinalIgnoreCase);
                var nextStatus = isAmbiguous ? OutboxStatus.AmbiguousExternal : (item.AttemptCount >= 5 ? OutboxStatus.DeadLettered : OutboxStatus.Pending);
                var isDead = !isAmbiguous && item.AttemptCount >= 5;
                var backoffMinutes = Math.Pow(2, Math.Min(item.AttemptCount, 4));
                var nextAttempt = now.AddMinutes(backoffMinutes);
                // Redacted error diagnostic (NEVER persist raw exception message that might contain PII/emails/tokens!)
                var redactedError = isAmbiguous
                    ? $"{ex.GetType().Name}: Ambiguous external delivery outcome (redacted)"
                    : $"{ex.GetType().Name}: Delivery attempt failed (redacted)";

                await _db.OutboxMessages
                    .Where(m => m.Id == item.Id && m.FencingToken == item.FencingToken)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, nextStatus)
                        .SetProperty(m => m.DeadLettered, isDead)
                        .SetProperty(m => m.NextAttemptAtUtc, nextAttempt)
                        .SetProperty(m => m.LeaseExpiresAtUtc, (DateTimeOffset?)null)
                        .SetProperty(m => m.LastError, redactedError), ct.IsCancellationRequested ? CancellationToken.None : ct);

                _logger.LogWarning("Outbox dispatch failed for {MessageId} (attempt {Attempt}, status {Status}, errorType {ErrorType})",
                    item.Id, item.AttemptCount, nextStatus, ex.GetType().Name);
            }
        }

        return dispatched;
    }

    /// <summary>
    /// Wave 3C / J09, J10, J11: Durable multi-period cutoff cursor & bounded replay across offline downtime
    /// so missed ended VN weeks/months are finalized in chronological order without mutating already-finalized periods.
    /// </summary>
    public async Task<int> ReplayEndedPeriodsAsync(DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        int totalProcessed = 0;

        // J09: Weekly leaderboard
        totalProcessed += await ReplayPeriodJobAsync(
            "J09:WeeklyLeaderboard",
            LeaderboardPeriodType.Weekly,
            now,
            async (periodKey, token) =>
            {
                await _loyalty.FinalizePeriodAndGrantRewardsAsync(
                    new Decorex.Api.Contracts.FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, periodKey), token, now);
            }, ct);

        // J10: Monthly leaderboard
        totalProcessed += await ReplayPeriodJobAsync(
            "J10:MonthlyLeaderboard",
            LeaderboardPeriodType.Monthly,
            now,
            async (periodKey, token) =>
            {
                await _loyalty.FinalizePeriodAndGrantRewardsAsync(
                    new Decorex.Api.Contracts.FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Monthly, periodKey), token, now);
            }, ct);

        // J11: Monthly membership snapshots
        totalProcessed += await ReplayPeriodJobAsync(
            "J11:MonthlyMembership",
            LeaderboardPeriodType.Monthly,
            now,
            async (periodKey, token) =>
            {
                await RecalculateMonthlyMembershipSnapshotsAsync(periodKey, token, now);
            }, ct);

        return totalProcessed;
    }

    private async Task<int> ReplayPeriodJobAsync(
        string jobKey,
        LeaderboardPeriodType periodType,
        DateTimeOffset now,
        Func<string, CancellationToken, Task> handler,
        CancellationToken ct)
    {
        var eligibleNow = now - LoyaltyLeaderboardService.ReconciliationGrace;
        var latestEndedKey = periodType == LeaderboardPeriodType.Weekly
            ? LoyaltyLeaderboardService.GetVietnamPeriodKeys(eligibleNow.AddDays(-7)).WeekKey
            : LoyaltyLeaderboardService.GetPreviousVietnamMonthKey(eligibleNow);

        var state = await _db.ScheduledJobStates.FindAsync(new object[] { jobKey }, ct);
        if (state is null)
        {
            state = new ScheduledJobState { JobKey = jobKey };
            _db.ScheduledJobStates.Add(state);
            await _db.SaveChangesAsync(ct);
        }

        // Build chronological list of ended periods after LastProcessedPeriodKey up to latestEndedKey (bounded to 12/tick)
        var toProcess = new List<string>();
        if (string.IsNullOrWhiteSpace(state.LastProcessedPeriodKey))
        {
            toProcess.Add(latestEndedKey);
        }
        else if (!string.Equals(state.LastProcessedPeriodKey, latestEndedKey, StringComparison.Ordinal))
        {
            var cursor = LoyaltyLeaderboardService.GetNextPeriodKey(periodType, state.LastProcessedPeriodKey);
            var guard = 0;
            while (guard < 12)
            {
                var endUtc = LoyaltyLeaderboardService.GetPeriodEndUtc(periodType, cursor);
                if (endUtc + LoyaltyLeaderboardService.ReconciliationGrace > now) break;
                toProcess.Add(cursor);
                if (string.Equals(cursor, latestEndedKey, StringComparison.Ordinal)) break;
                cursor = LoyaltyLeaderboardService.GetNextPeriodKey(periodType, cursor);
                guard++;
            }
        }

        int processed = 0;
        foreach (var periodKey in toProcess)
        {
            try
            {
                await handler(periodKey, ct);
                state.LastProcessedPeriodKey = periodKey;
                state.LastSucceededAtUtc = now;
                state.LastError = null;
                state.RunCount += 1;
                await _db.SaveChangesAsync(ct);
                processed++;
            }
            catch (Exception ex)
            {
                _db.ChangeTracker.Clear();
                state = await _db.ScheduledJobStates.SingleAsync(x => x.JobKey == jobKey, ct);
                state.LastFailedAtUtc = now;
                state.LastError = $"{ex.GetType().Name}: Period {periodKey} failed";
                if (periodType is LeaderboardPeriodType.Weekly or LeaderboardPeriodType.Monthly && !jobKey.StartsWith("J11", StringComparison.Ordinal))
                    await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N37", $"{jobKey}:{periodKey}", "ScheduledJob", jobKey,
                        "/seller/action-center", "Không thể chốt phần thưởng bảng xếp hạng", "Leaderboard reward processing requires attention", CommerceNotifications.EmailMode.None, ct);
                await _db.SaveChangesAsync(ct);
                _logger.LogWarning("Isolated scheduled job {JobKey} failed on period {PeriodKey}: {ErrorType}", jobKey, periodKey, ex.GetType().Name);
                break;
            }
        }

        return processed;
    }

    /// <summary>
    /// Wave 3C / J06 & J07: Bounded custom proof reminders (no auto-approve/forfeit!) and overdue commitment deadline detection.
    /// </summary>
    public async Task<(int RemindersSent, int DelayCasesOpened)> RunCustomRemindersAndDelayDetectionAsync(DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        // Match commerce proposal/response lock so a changed deadline is never observed mid-decision.
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042010);", ct);
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        int reminders = 0;
        int delays = 0;

        // J06: ProofSubmitted awaiting customer response > 48h, max 3 reminders, 24h cooldown
        var awaitingProof = await _db.CustomDesignRequests
            .Where(r => r.Status == CustomRequestStatus.ProofSubmitted && r.ReminderCount < 3 && r.UpdatedAtUtc <= now.AddHours(-48)
                && (!r.LastReminderSentAtUtc.HasValue || r.LastReminderSentAtUtc <= now.AddHours(-24)))
            .OrderBy(r => r.UpdatedAtUtc).Take(100).ToListAsync(ct);
        foreach (var req in awaitingProof)
        {
            var proof = await _db.FinishedProductProofs.Where(p => p.CustomRequestId == req.Id)
                .OrderByDescending(p => p.VersionNumber).FirstOrDefaultAsync(ct);
            if (proof is null || proof.IsApprovedByCustomer) continue;
            req.ReminderCount += 1;
            req.LastReminderSentAtUtc = now;
            var eventId = $"{proof.Id}:reminder:{req.ReminderCount}";
            await CommerceNotifications.ToAccountAsync(_db, req.CustomerId, AppRoles.Customer, "N20", eventId,
                "FinishedProductProof", proof.Id.ToString(), $"/account/custom-requests/{req.Id}?proof={proof.Id}",
                "Nhắc duyệt ảnh thành phẩm", "Finished proof awaits review", CommerceNotifications.EmailMode.Optional, ct);
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N20", eventId,
                "FinishedProductProof", proof.Id.ToString(), $"/seller/custom-requests/{req.Id}?proof={proof.Id}",
                "Ảnh thành phẩm chờ duyệt", "Finished proof awaits customer review", CommerceNotifications.EmailMode.Optional, ct);
            reminders++;
        }

        // N11: current, unaccepted quote expiry notifications, one per immutable quote version (no auto acceptance).
        var quoteCandidates = await (from quote in _db.CustomQuotes
            join req in _db.CustomDesignRequests on quote.CustomRequestId equals req.Id
            where req.Status == CustomRequestStatus.Quoted && !quote.IsAcceptedByCustomer && quote.ExpiresAtUtc <= now.AddHours(24)
                && !_db.CustomQuotes.Any(q => q.CustomRequestId == quote.CustomRequestId && q.VersionNumber > quote.VersionNumber)
                && !_db.Notifications.Any(n => n.Category == "N11" && n.RecipientUserId == req.CustomerId &&
                    n.SourceEventId == quote.Id.ToString() + (quote.ExpiresAtUtc <= now ? ":expired" : ":expiring"))
            select new { quote, req.CustomerId }).OrderBy(x => x.quote.ExpiresAtUtc).Take(100).ToListAsync(ct);
        foreach (var q in quoteCandidates)
        {
            var expired = q.quote.ExpiresAtUtc <= now;
            var eventId = $"{q.quote.Id}:{(expired ? "expired" : "expiring")}";
            await CommerceNotifications.ToAccountAsync(_db, q.CustomerId, AppRoles.Customer, "N11", eventId,
                "CustomQuote", q.quote.Id.ToString(), $"/account/custom-requests/{q.quote.CustomRequestId}?quote={q.quote.Id}",
                expired ? "Báo giá thiết kế đã hết hạn" : "Báo giá thiết kế sắp hết hạn",
                expired ? "Custom quote expired" : "Custom quote expires soon", CommerceNotifications.EmailMode.Optional, ct);
        }

        // N15: only confirmed payable amounts; estimates, cancelled/paid obligations excluded.
        var due = await (from ob in _db.PaymentObligations join order in _db.Orders on ob.OrderId equals order.Id
            where (ob.Status == ObligationStatus.Pending || ob.Status == ObligationStatus.PartiallyPaid)
                && !ob.IsEstimateOnly && ob.AmountVnd > ob.PaidAmountVnd && ob.ExpiresAtUtc.HasValue
                && ob.ExpiresAtUtc > now && ob.ExpiresAtUtc <= now.AddHours(24) && order.Status != OrderStatus.Cancelled
                && !_db.Notifications.Any(n => n.Category == "N15" && n.RecipientUserId == order.CustomerId && n.SourceEventId == ob.Id.ToString() + ":due")
            select new { ob, order.CustomerId }).OrderBy(x => x.ob.ExpiresAtUtc).Take(100).ToListAsync(ct);
        foreach (var item in due)
            await CommerceNotifications.ToAccountAsync(_db, item.CustomerId, AppRoles.Customer, "N15", $"{item.ob.Id}:due",
                "PaymentObligation", item.ob.Id.ToString(), $"/account/orders/{item.ob.OrderId}", "Khoản thanh toán sắp đến hạn",
                "Payment obligation due soon", CommerceNotifications.EmailMode.Optional, ct);

        // J07: Open once per exact agreed deadline, not once per order lifetime.
        var overdue = await _db.CustomDesignRequests
            .Where(r => (r.Status == CustomRequestStatus.ConvertedToOrder || r.Status == CustomRequestStatus.InProduction ||
                r.Status == CustomRequestStatus.ProofSubmitted) && r.CommittedDeadlineUtc.HasValue && r.CommittedDeadlineUtc.Value <= now &&
                r.CommitmentSatisfiedAtUtc.HasValue && r.ConvertedOrderId.HasValue)
            .ToListAsync(ct);
        foreach (var req in overdue)
        {
            var orderId = req.ConvertedOrderId!.Value;
            var episode = $"{req.Id:N}:{req.CommittedDeadlineUtc!.Value.UtcTicks}";
            var sameEpisode = await _db.AuditEvents.AnyAsync(a => a.EntityType == "CustomCommitmentDeadlineEpisode" &&
                a.EntityId == episode && a.Action == "DeadlineMissed", ct);
            var openCase = await _db.AfterSalesCases.AnyAsync(c => c.OrderId == orderId && c.Type == AfterSalesType.DeadlineDelay &&
                (c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview || c.Status == AfterSalesStatus.InspectionPending), ct);
            if (!sameEpisode && !openCase)
            {
                var delayCase = new AfterSalesCase
                {
                    OrderId = orderId,
                    OpenedByUserId = "system:j07-delay-detector",
                    Type = AfterSalesType.DeadlineDelay,
                    Status = AfterSalesStatus.Open,
                    Reason = $"Agreed commitment deadline ({req.CommittedDeadlineUtc:O}) exceeded before confirmed proof."
                };
                _db.AfterSalesCases.Add(delayCase);
                _db.AuditEvents.Add(new AuditEvent
                {
                    ActorUserId = "system:j07-delay-detector", ActorRole = "System",
                    EntityType = "CustomCommitmentDeadlineEpisode", EntityId = episode, Action = "DeadlineMissed",
                    DetailsJson = JsonSerializer.Serialize(new { RequestId = req.Id, OrderId = orderId, CaseId = delayCase.Id, req.CommittedDeadlineUtc }),
                    OccurredAtUtc = now
                });
                await CommerceNotifications.ToAccountAsync(_db, req.CustomerId, AppRoles.Customer, "N18", delayCase.Id.ToString(),
                    "AfterSalesCase", delayCase.Id.ToString(), $"/account/orders/{orderId}", "Đơn hàng đang chậm tiến độ", "Order deadline missed", CommerceNotifications.EmailMode.Optional, ct);
                await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N18", delayCase.Id.ToString(),
                    "AfterSalesCase", delayCase.Id.ToString(), $"/seller/orders/{orderId}", "Cần xử lý đơn chậm tiến độ", "Order deadline requires attention", CommerceNotifications.EmailMode.Optional, ct);
                delays++;
            }
        }


        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (reminders, delays);
    }

    /// <summary>
    /// Wave 3C / J14: Cleanup unreferenced expired staging media (>24h old with RelatedEntityId == null),
    /// strictly preserving all referenced catalog, review, avatar, custom, and support evidence!
    /// </summary>
    public async Task<int> CleanupExpiredStagingMediaAsync(DateTimeOffset? nowOverrideUtc, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042030);", ct);
        var cutoff = (nowOverrideUtc ?? DateTimeOffset.UtcNow).AddHours(-24);
        var candidates = await _db.PrivateMediaAssets
            .Where(m => m.RelatedEntityId == null && m.UploadedAtUtc <= cutoff)
            .Take(50)
            .ToListAsync(ct);
        if (candidates.Count == 0) return 0;

        var filesToDelete = new List<string>();
        int deleted = 0;
        foreach (var asset in candidates)
        {
            var idStr = asset.Id.ToString();
            var isReferenced =
                await _db.ProductImages.AnyAsync(x => x.MediaId == asset.Id, ct) ||
                await _db.Users.AnyAsync(x => x.AvatarMediaId == asset.Id, ct) ||
                await _db.CustomDesignRevisions.AnyAsync(x => x.PreviewMediaId == asset.Id || (x.PreviewMediaIdsJson != null && x.PreviewMediaIdsJson.Contains(idStr)), ct) ||
                await _db.FinishedProductProofs.AnyAsync(x => x.ProofMediaId == asset.Id || (x.ProofMediaIdsJson != null && x.ProofMediaIdsJson.Contains(idStr)), ct) ||
                await _db.CustomDesignMessages.AnyAsync(x => x.AttachmentMediaId == asset.Id || (x.AttachmentMediaIdsJson != null && x.AttachmentMediaIdsJson.Contains(idStr)), ct) ||
                await _db.SupportMessages.AnyAsync(x => x.AttachmentMediaIdsJson != null && x.AttachmentMediaIdsJson.Contains(idStr), ct) ||
                await _db.ProductReviews.AnyAsync(x => (x.MediaIdsJson != null && x.MediaIdsJson.Contains(idStr)) || (x.SupplementMediaIdsJson != null && x.SupplementMediaIdsJson.Contains(idStr)), ct);

            if (isReferenced) continue;

            _db.PrivateMediaAssets.Remove(asset);
            var mediaRoot = _configuration["Storage:MediaRoot"] is { Length: > 0 } root ? Path.GetFullPath(root) : Path.Combine(_env.ContentRootPath, "private-media");
            var fullPath = Path.Combine(mediaRoot, asset.StorageKey);
            filesToDelete.Add(fullPath);
            deleted++;
        }

        if (deleted > 0) await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // Remove bytes only once metadata deletion committed; no live DB reference to a deleted file after rollback.
        foreach (var path in filesToDelete)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { _logger.LogWarning("Unreferenced media file cleanup requires retry; path redacted."); }
            catch (UnauthorizedAccessException) { _logger.LogWarning("Unreferenced media file cleanup denied; path redacted."); }
        }
        return deleted;
    }

    public Task<int> RecalculateMonthlyMembershipSnapshotsAsync(string? yearMonth, CancellationToken ct) =>
        RecalculateMonthlyMembershipSnapshotsAsync(yearMonth, ct, nowOverrideUtc: null);

    public async Task<int> RecalculateMonthlyMembershipSnapshotsAsync(string? yearMonth, CancellationToken ct, DateTimeOffset? nowOverrideUtc)
    {
        var now = nowOverrideUtc ?? DateTimeOffset.UtcNow;
        var (_, currentVnMonth) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(now);
        var ym = string.IsNullOrWhiteSpace(yearMonth) ? currentVnMonth : yearMonth.Trim();
        var periodEndUtc = LoyaltyLeaderboardService.GetPeriodEndUtc(LeaderboardPeriodType.Monthly, ym);
        var isClosedHistoricalMonth = periodEndUtc + LoyaltyLeaderboardService.ReconciliationGrace <= now;
        // A historical period remains provisional throughout the fixed window. Do not write a
        // post-cutoff timestamp that could masquerade as a finalized snapshot.
        if (now >= periodEndUtc && !isClosedHistoricalMonth) return 0;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var lockBytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"membership-final:{ym}"));
        var monthLock = BitConverter.ToInt64(lockBytes, 0);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({monthLock});", ct);

        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);

        // A-P0-8: Compute strictly from signed SpendLedgerEntries by VN PeriodMonthKey (net merchandise excl. shipping/deposits),
        // clamped at 0 with zero negative carry-over!
        var customerTotals = await _db.SpendLedgerEntries
            .Where(e => e.PeriodMonthKey == ym)
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, NetSpend = g.Sum(x => x.SignedAmountVnd) })
            .ToListAsync(ct);

        var totals = customerTotals.ToDictionary(row => row.CustomerId, row => row.NetSpend);
        if (isClosedHistoricalMonth)
        {
            var eligible = await (from u in _db.Users join ur in _db.UserRoles on u.Id equals ur.UserId join r in _db.Roles on ur.RoleId equals r.Id
                where u.IsActive && u.CreatedAtUtc <= periodEndUtc && r.Name == AppRoles.Customer select u.Id).Distinct().ToListAsync(ct);
            foreach (var id in eligible) totals.TryAdd(id, 0);
        }
        int updated = 0;
        foreach (var row in totals)
        {
            var net = Math.Max(0, row.Value);
            var tier = rules.LastOrDefault(r => net >= r.MinMonthlySpendVnd)?.Code ?? "BRONZE";
            var snap = await _db.MembershipSnapshots.FirstOrDefaultAsync(s => s.CustomerId == row.Key && s.YearMonth == ym, ct);
            // A projection created before cutoff is NOT a finalized assignment. Closed final assignments are immutable.
            if (snap is not null && isClosedHistoricalMonth && snap.CalculatedAtUtc >= periodEndUtc) continue;
            if (snap is null)
            {
                snap = new MembershipSnapshot { CustomerId = row.Key, YearMonth = ym };
                _db.MembershipSnapshots.Add(snap);
            }
            snap.QualifyingNetSpendVnd = net;
            snap.TierCode = tier;
            snap.CalculatedAtUtc = now;
            updated++;
            if (isClosedHistoricalMonth)
                await CommerceNotifications.ToAccountAsync(_db, row.Key, AppRoles.Customer, "N35", $"{ym}:{row.Key}",
                    "MembershipSnapshot", snap.Id.ToString(), "/account/membership", "Hạng thành viên kỳ trước đã được xác nhận",
                    "Your membership tier has been finalized", CommerceNotifications.EmailMode.Optional, ct);
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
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
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            // Wave 3C: Per-job exception isolation — one failing job NEVER blocks unrelated jobs!
            await RunIsolatedAsync("J03:ObservedPaymentReconciliation", (ops, ct) => ops.ReconcileObservedPaymentsAsync(ct), stoppingToken);
            await RunIsolatedAsync("J04:ObservedDispatchReconciliation", (ops, ct) => ops.ReconcileObservedShipmentsAsync(ct), stoppingToken);
            await RunIsolatedAsync("J01:ReleaseExpiredReservations", (ops, ct) => ops.ReleaseExpiredReservationsAsync(ct), stoppingToken);
            await RunIsolatedAsync("J05:AutoCompleteDeliveredOrders", (ops, ct) => ops.AutoCompleteDeliveredOrdersAsync(autoCompleteDays: 7, ct), stoppingToken);
            await RunIsolatedAsync("J06_J07:CustomRemindersAndDelay", (ops, ct) => ops.RunCustomRemindersAndDelayDetectionAsync(null, ct), stoppingToken);
            await RunIsolatedAsync("J09_J10_J11:ReplayEndedPeriods", (ops, ct) => ops.ReplayEndedPeriodsAsync(null, ct), stoppingToken);
            await RunIsolatedAsync("J16:EffectivePolicies", (ops, ct) => ops.PublishDuePoliciesAsync(null, ct), stoppingToken);
            await RunIsolatedAsync("J16:EffectiveCms", (ops, ct) => ops.PublishDueCmsAsync(null, ct), stoppingToken);
            await RunIsolatedAsync("J13:OutboxDispatch", (ops, ct) => ops.DispatchPendingOutboxMessagesAsync("bg-worker", null, ct), stoppingToken);
            await RunIsolatedAsync("J14:MediaCleanup", (ops, ct) => ops.CleanupExpiredStagingMediaAsync(null, ct), stoppingToken);
        }
    }

    private async Task RunIsolatedAsync(string jobName, Func<OperationalMaintenanceService, CancellationToken, Task> action, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await action(ops, ct);
            await ops.RecordOperationalIncidentAsync(jobName, null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Isolated background job {JobName} encountered {ErrorType}.", jobName, ex.GetType().Name);
            try
            {
                using var incidentScope = _scopeFactory.CreateScope();
                await incidentScope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().RecordOperationalIncidentAsync(jobName, ex.GetType().Name, ct);
            }
            catch (Exception incidentError) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning("Could not persist operational incident for {JobName}: {ErrorType}.", jobName, incidentError.GetType().Name);
            }
        }
    }
}
